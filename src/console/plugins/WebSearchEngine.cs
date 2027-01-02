using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LoomC
{
    public sealed class SearchHttpResponse
    {
        public int StatusCode;
        public string Body;
        public string Error;
        public bool TimedOut;
    }

    public sealed class SearchResultItem
    {
        public string Title;
        public string Url;
        public string Snippet;
    }

    public delegate Task<SearchHttpResponse> SearchFetchDelegate(string url, int timeoutMs, CancellationToken ct);

    public sealed class WebSearchEngine
    {
        public static readonly WebSearchEngine Default = new WebSearchEngine();

        private readonly SearchFetchDelegate _fetcher;
        private readonly Func<DateTime> _utcNow;
        private readonly int _perSourceTimeoutMs;
        private readonly int _totalBudgetMs;
        private readonly int _circuitFailureThreshold;
        private readonly int _circuitCooldownSeconds;
        private readonly int _cacheTtlSeconds;

        private readonly object _circuitLock = new object();
        private readonly Dictionary<string, SourceState> _sourceStates = new Dictionary<string, SourceState>();

        private readonly object _cacheLock = new object();
        private readonly Dictionary<string, CacheEntry> _cache = new Dictionary<string, CacheEntry>();
        private const int CacheMaxEntries = 64;

        private sealed class CacheEntry
        {
            public string Text;
            public DateTime ExpiresUtc;
        }

        private sealed class SourceState
        {
            public int ConsecutiveFailures;
            public DateTime CooldownUntilUtc;
        }

        private static readonly HttpClient SharedClient = CreateSharedClient();

        private static HttpClient CreateSharedClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch { }
            var handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            handler.AllowAutoRedirect = false;
            var client = new HttpClient(handler);
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml");
            client.DefaultRequestHeaders.Add("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
            client.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            return client;
        }

        public WebSearchEngine()
            : this(null, null, 8000, 20000, 2, 300, 180)
        {
        }

        public WebSearchEngine(
            SearchFetchDelegate fetcher,
            Func<DateTime> utcNowProvider,
            int perSourceTimeoutMs,
            int totalBudgetMs,
            int circuitFailureThreshold,
            int circuitCooldownSeconds,
            int cacheTtlSeconds)
        {
            _fetcher = fetcher ?? DefaultFetchAsync;
            _utcNow = utcNowProvider ?? delegate { return DateTime.UtcNow; };
            _perSourceTimeoutMs = perSourceTimeoutMs > 0 ? perSourceTimeoutMs : 8000;
            _totalBudgetMs = totalBudgetMs > 0 ? totalBudgetMs : 20000;
            _circuitFailureThreshold = circuitFailureThreshold > 0 ? circuitFailureThreshold : 2;
            _circuitCooldownSeconds = circuitCooldownSeconds > 0 ? circuitCooldownSeconds : 300;
            _cacheTtlSeconds = cacheTtlSeconds > 0 ? cacheTtlSeconds : 180;
        }

        private static async Task<SearchHttpResponse> DefaultFetchAsync(string url, int timeoutMs, CancellationToken ct)
        {
            var resp = new SearchHttpResponse();
            try
            {
                using (var linked = new CancellationTokenSource())
                {
                    linked.CancelAfter(timeoutMs);
                    using (var combined = CancellationTokenSource.CreateLinkedTokenSource(ct, linked.Token))
                    {
                        try
                        {
                            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                            using (var httpResp = await SharedClient
                                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, combined.Token)
                                .ConfigureAwait(false))
                            {
                                resp.StatusCode = (int)httpResp.StatusCode;
                                const int MaxBodyBytes = 512 * 1024;
                                using (Stream bodyStream = await httpResp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                using (MemoryStream ms = new MemoryStream())
                                {
                                    byte[] buf = new byte[16384];
                                    int total = 0;
                                    while (total < MaxBodyBytes)
                                    {
                                        int toRead = Math.Min(buf.Length, MaxBodyBytes - total);
                                        int n = await bodyStream.ReadAsync(buf, 0, toRead, combined.Token).ConfigureAwait(false);
                                        if (n <= 0) break;
                                        ms.Write(buf, 0, n);
                                        total += n;
                                    }
                                    resp.Body = Encoding.UTF8.GetString(ms.ToArray());
                                }
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            if (ct.IsCancellationRequested) throw;
                            resp.TimedOut = true;
                            resp.Error = "请求超时";
                        }
                        catch (Exception ex)
                        {
                            resp.Error = ex.Message;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                resp.Error = ex.Message;
            }
            return resp;
        }

        public bool IsSourceInCooldown(string sourceName)
        {
            lock (_circuitLock)
            {
                SourceState state;
                if (_sourceStates.TryGetValue(sourceName, out state))
                {
                    return _utcNow() < state.CooldownUntilUtc;
                }
                return false;
            }
        }

        private void RecordSuccess(string sourceName)
        {
            lock (_circuitLock)
            {
                SourceState state;
                if (!_sourceStates.TryGetValue(sourceName, out state))
                {
                    state = new SourceState();
                    _sourceStates[sourceName] = state;
                }
                state.ConsecutiveFailures = 0;
                state.CooldownUntilUtc = DateTime.MinValue;
            }
        }

        private void RecordFailure(string sourceName)
        {
            lock (_circuitLock)
            {
                SourceState state;
                if (!_sourceStates.TryGetValue(sourceName, out state))
                {
                    state = new SourceState();
                    _sourceStates[sourceName] = state;
                }
                state.ConsecutiveFailures++;
                if (state.ConsecutiveFailures >= _circuitFailureThreshold)
                {
                    state.CooldownUntilUtc = _utcNow().AddSeconds(_circuitCooldownSeconds);
                }
            }
        }

        private string GetCached(string key)
        {
            lock (_cacheLock)
            {
                CacheEntry entry;
                if (_cache.TryGetValue(key, out entry))
                {
                    if (_utcNow() < entry.ExpiresUtc)
                    {
                        return entry.Text;
                    }
                    _cache.Remove(key);
                }
            }
            return null;
        }

        private void SetCached(string key, string text)
        {
            lock (_cacheLock)
            {
                if (_cache.ContainsKey(key))
                {
                    _cache.Remove(key);
                }
                while (_cache.Count >= CacheMaxEntries)
                {
                    string oldestKey = null;
                    DateTime oldestTime = DateTime.MaxValue;
                    foreach (KeyValuePair<string, CacheEntry> kv in _cache)
                    {
                        if (kv.Value.ExpiresUtc < oldestTime)
                        {
                            oldestTime = kv.Value.ExpiresUtc;
                            oldestKey = kv.Key;
                        }
                    }
                    if (oldestKey == null) break;
                    _cache.Remove(oldestKey);
                }
                _cache[key] = new CacheEntry
                {
                    Text = text,
                    ExpiresUtc = _utcNow().AddSeconds(_cacheTtlSeconds)
                };
            }
        }

        public static bool IsAntiBotOrErrorPage(int statusCode, string body, out string reason)
        {
            reason = null;

            if (statusCode == 429)
            {
                reason = "HTTP 429 限流";
                return true;
            }
            if (statusCode == 202 || statusCode == 403 || statusCode >= 500 || statusCode < 200 || statusCode >= 400)
            {
                reason = "HTTP " + statusCode.ToString(CultureInfo.InvariantCulture);
                return true;
            }
            if (string.IsNullOrWhiteSpace(body))
            {
                reason = "空响应体";
                return true;
            }

            string lower = body.ToLowerInvariant();
            bool hasNormalResults = lower.Contains("b_algo") || lower.Contains("result__a");

            string[] markers = new string[]
            {
                "anomaly.js",
                "g-recaptcha",
                "hcaptcha",
                "cf-challenge",
                "challenge-platform",
                "verify you are human",
                "unusual traffic",
                "are you a robot",
                "人机验证",
                "验证您是人类",
                "请输入验证码",
                "安全验证"
            };

            foreach (string m in markers)
            {
                if (lower.Contains(m))
                {
                    reason = "命中反爬特征: " + m;
                    return true;
                }
            }

            if (lower.Contains("captcha") && !hasNormalResults)
            {
                reason = "命中反爬特征: captcha";
                return true;
            }

            return false;
        }

        public async Task<string> SearchAsync(string query, int maxResults, string searxngBaseUrl, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(query))
            {
                return "错误: 查询词为空。";
            }
            query = query.Trim();
            if (maxResults < 1) maxResults = 1;
            if (maxResults > 8) maxResults = 8;

            string cacheKey = query.ToLowerInvariant() + "|" + maxResults.ToString(CultureInfo.InvariantCulture)
                + "|" + (searxngBaseUrl ?? "").Trim().ToLowerInvariant();

            string cached = GetCached(cacheKey);
            if (cached != null)
            {
                return cached;
            }

            var sources = new List<string>();
            if (!string.IsNullOrWhiteSpace(searxngBaseUrl))
            {
                string trimmedUrl = searxngBaseUrl.Trim();
                Uri parsedSearx;
                if (Uri.TryCreate(trimmedUrl, UriKind.Absolute, out parsedSearx)
                    && (string.Equals(parsedSearx.Scheme, "http", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(parsedSearx.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                    && !string.IsNullOrEmpty(parsedSearx.Host))
                {
                    sources.Add("searxng");
                }
            }
            sources.Add("bing_cn");
            sources.Add("bing_intl");
            sources.Add("duckduckgo");

            var triedSources = new List<string>();
            var sw = Stopwatch.StartNew();

            var activeSources = new List<string>();
            foreach (string s in sources)
            {
                if (IsSourceInCooldown(s))
                {
                    triedSources.Add(s + ": 熔断冷却中");
                }
                else
                {
                    activeSources.Add(s);
                }
            }

            foreach (string sourceName in activeSources)
            {
                long elapsedMs = sw.ElapsedMilliseconds;
                int remainMs = _totalBudgetMs - (int)elapsedMs;
                if (remainMs <= 300)
                {
                    triedSources.Add("总预算耗尽");
                    break;
                }

                int timeout = Math.Min(_perSourceTimeoutMs, remainMs);
                string url;
                if (sourceName == "searxng")
                {
                    url = searxngBaseUrl.TrimEnd('/') + "/search?q=" + Uri.EscapeDataString(query) + "&format=json";
                }
                else if (sourceName == "bing_cn")
                {
                    url = "https://cn.bing.com/search?q=" + Uri.EscapeDataString(query) + "&ensearch=0";
                }
                else if (sourceName == "bing_intl")
                {
                    url = "https://www.bing.com/search?q=" + Uri.EscapeDataString(query);
                }
                else
                {
                    url = "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query);
                }

                triedSources.Add(sourceName);

                ct.ThrowIfCancellationRequested();
                SearchHttpResponse resp;
                try
                {
                    resp = await _fetcher(url, timeout, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    RecordFailure(sourceName);
                    continue;
                }
                catch (Exception)
                {
                    RecordFailure(sourceName);
                    continue;
                }

                if (resp == null || resp.TimedOut || !string.IsNullOrEmpty(resp.Error))
                {
                    RecordFailure(sourceName);
                    continue;
                }

                string antiBotReason;
                if (IsAntiBotOrErrorPage(resp.StatusCode, resp.Body, out antiBotReason))
                {
                    RecordFailure(sourceName);
                    continue;
                }

                List<SearchResultItem> items;
                if (sourceName == "searxng")
                {
                    items = ParseSearxngJson(resp.Body, maxResults);
                }
                else if (sourceName == "bing_cn" || sourceName == "bing_intl")
                {
                    items = ParseBingHtml(resp.Body, maxResults);
                }
                else
                {
                    items = ParseDuckDuckGoHtml(resp.Body, maxResults);
                }

                if (items != null && items.Count > 0)
                {
                    RecordSuccess(sourceName);
                    var sb = new StringBuilder();
                    sb.AppendLine("[搜索源: " + sourceName + "]");
                    for (int i = 0; i < items.Count; i++)
                    {
                        sb.AppendLine((i + 1).ToString(CultureInfo.InvariantCulture) + ". " + items[i].Title);
                        sb.AppendLine("   链接: " + items[i].Url);
                        sb.AppendLine("   摘要: " + items[i].Snippet);
                    }
                    string result = sb.ToString();
                    SetCached(cacheKey, result);
                    return result;
                }

                RecordFailure(sourceName);
            }

            return "错误: 联网搜索暂不可用（已尝试源: " + string.Join(", ", triedSources.ToArray())
                + "）。请勿反复重试同一查询，建议改用本地工具、直接提供目标 URL 使用 web_fetch，或向用户说明当前联网受限。";
        }

        public static List<SearchResultItem> ParseBingHtml(string html, int maxResults)
        {
            var results = new List<SearchResultItem>();
            if (string.IsNullOrEmpty(html)) return results;

            var blockRegex = new Regex(@"<li[^>]*class=""[^""]*b_algo[^""]*""[\s\S]*?</li>", RegexOptions.IgnoreCase);
            var linkRegex = new Regex(@"<h2[^>]*>[\s\S]*?<a[^>]*href=""([^""]+)""[^>]*>([\s\S]*?)</a>", RegexOptions.IgnoreCase);
            var snippetRegex = new Regex(@"<p[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase);
            var captionRegex = new Regex(@"class=""b_caption""[\s\S]*?<p[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase);

            MatchCollection blocks = blockRegex.Matches(html);
            foreach (Match block in blocks)
            {
                if (results.Count >= maxResults) break;
                string blockText = block.Value;

                Match linkMatch = linkRegex.Match(blockText);
                if (!linkMatch.Success) continue;

                string rawUrl = DecodeHtmlEntities(linkMatch.Groups[1].Value);
                string title = StripHtmlTags(DecodeHtmlEntities(linkMatch.Groups[2].Value));
                if (string.IsNullOrWhiteSpace(title)) continue;

                string url = DecodeBingRedirectUrl(rawUrl);

                string snippet = "";
                Match captionMatch = captionRegex.Match(blockText);
                if (captionMatch.Success)
                {
                    snippet = StripHtmlTags(DecodeHtmlEntities(captionMatch.Groups[1].Value));
                }
                else
                {
                    Match snippetMatch = snippetRegex.Match(blockText);
                    if (snippetMatch.Success)
                    {
                        snippet = StripHtmlTags(DecodeHtmlEntities(snippetMatch.Groups[1].Value));
                    }
                }

                results.Add(new SearchResultItem
                {
                    Title = title.Trim(),
                    Url = url,
                    Snippet = snippet.Trim()
                });
            }
            return results;
        }

        public static List<SearchResultItem> ParseDuckDuckGoHtml(string html, int maxResults)
        {
            var results = new List<SearchResultItem>();
            if (string.IsNullOrEmpty(html)) return results;

            var linkRegex = new Regex(@"<a[^>]*class=""result__a""[^>]*href=""([^""]+)""[^>]*>([\s\S]*?)</a>", RegexOptions.IgnoreCase);
            var snippetRegex = new Regex(@"<a[^>]*class=""result__snippet""[^>]*>([\s\S]*?)</a>", RegexOptions.IgnoreCase);

            MatchCollection linkMatches = linkRegex.Matches(html);
            MatchCollection snippetMatches = snippetRegex.Matches(html);

            for (int i = 0; i < linkMatches.Count && results.Count < maxResults; i++)
            {
                string rawUrl = DecodeHtmlEntities(linkMatches[i].Groups[1].Value);
                string title = StripHtmlTags(DecodeHtmlEntities(linkMatches[i].Groups[2].Value));
                if (string.IsNullOrWhiteSpace(title)) continue;

                string url = DecodeDdgRedirectUrl(rawUrl);

                string snippet = "";
                if (i < snippetMatches.Count)
                {
                    snippet = StripHtmlTags(DecodeHtmlEntities(snippetMatches[i].Groups[1].Value));
                }

                results.Add(new SearchResultItem
                {
                    Title = title.Trim(),
                    Url = url,
                    Snippet = snippet.Trim()
                });
            }
            return results;
        }

        public static List<SearchResultItem> ParseSearxngJson(string json, int maxResults)
        {
            var results = new List<SearchResultItem>();
            if (string.IsNullOrEmpty(json)) return results;

            try
            {
                var serializer = new JavaScriptSerializer();
                Dictionary<string, object> data = serializer.Deserialize<Dictionary<string, object>>(json);
                if (data != null)
                {
                    object resultsObj;
                    if (data.TryGetValue("results", out resultsObj))
                    {
                        System.Collections.IList list = resultsObj as System.Collections.IList;
                        if (list != null)
                        {
                            foreach (object item in list)
                            {
                                if (results.Count >= maxResults) break;
                                Dictionary<string, object> dict = item as Dictionary<string, object>;
                                if (dict == null) continue;

                                string title = GetDictString(dict, "title");
                                string url = GetDictString(dict, "url");
                                string snippet = GetDictString(dict, "content");
                                if (string.IsNullOrEmpty(snippet))
                                {
                                    snippet = GetDictString(dict, "snippet");
                                }

                                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url)) continue;

                                results.Add(new SearchResultItem
                                {
                                    Title = title.Trim(),
                                    Url = url.Trim(),
                                    Snippet = (snippet ?? "").Trim()
                                });
                            }
                        }
                    }
                }
            }
            catch { }
            return results;
        }

        private static string GetDictString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val != null)
            {
                return val.ToString();
            }
            return "";
        }

        private static string DecodeHtmlEntities(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            input = input.Replace("&amp;", "&");
            input = input.Replace("&lt;", "<");
            input = input.Replace("&gt;", ">");
            input = input.Replace("&quot;", "\"");
            input = input.Replace("&#39;", "'");
            input = input.Replace("&apos;", "'");
            input = input.Replace("&nbsp;", " ");

            var numRegex = new Regex(@"&#(\d+);");
            input = numRegex.Replace(input, delegate(Match m)
            {
                int code;
                if (int.TryParse(m.Groups[1].Value, out code) && code >= 0 && code <= 0x10FFFF)
                {
                    return char.ConvertFromUtf32(code);
                }
                return m.Value;
            });

            var hexRegex = new Regex(@"&#x([0-9a-fA-F]+);");
            input = hexRegex.Replace(input, delegate(Match m)
            {
                int code;
                if (int.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)
                    && code >= 0 && code <= 0x10FFFF)
                {
                    return char.ConvertFromUtf32(code);
                }
                return m.Value;
            });

            return input;
        }

        private static string StripHtmlTags(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            return Regex.Replace(input, @"<[^>]+>", "").Trim();
        }

        private static string DecodeBingRedirectUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            try
            {
                if (url.Contains("bing.com/ck/a") || url.Contains("bing.com/ck"))
                {
                    Uri uri = new Uri(url);
                    string query = uri.Query.TrimStart('?');
                    string[] pairs = query.Split('&');
                    foreach (string pair in pairs)
                    {
                        string[] kv = pair.Split(new char[] { '=' }, 2);
                        if (kv.Length == 2 && kv[0] == "u")
                        {
                            string uParam = kv[1];
                            string decoded = Uri.UnescapeDataString(uParam);
                            if (decoded.StartsWith("a1", StringComparison.Ordinal))
                            {
                                decoded = decoded.Substring(2).Replace('-', '+').Replace('_', '/');
                                int mod = decoded.Length % 4;
                                if (mod > 0) decoded = decoded + new string('=', 4 - mod);
                                try
                                {
                                    byte[] bytes = Convert.FromBase64String(decoded);
                                    return Encoding.UTF8.GetString(bytes);
                                }
                                catch { }
                            }
                            return decoded;
                        }
                    }
                }
            }
            catch { }
            return url;
        }

        private static string DecodeDdgRedirectUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            try
            {
                string norm = url.Trim();
                if (norm.StartsWith("//", StringComparison.Ordinal)) norm = "https:" + norm;
                if (norm.Contains("duckduckgo.com/l/") || norm.Contains("duckduckgo.com/y.js"))
                {
                    Uri uri = new Uri(norm);
                    string query = uri.Query.TrimStart('?');
                    string[] pairs = query.Split('&');
                    foreach (string pair in pairs)
                    {
                        string[] kv = pair.Split(new char[] { '=' }, 2);
                        if (kv.Length == 2 && kv[0] == "uddg")
                        {
                            return Uri.UnescapeDataString(kv[1]);
                        }
                    }
                }
            }
            catch { }
            return url;
        }
    }
}