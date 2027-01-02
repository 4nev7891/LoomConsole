using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LoomC
{
    public class ToolCallRecord
    {
        public string Id;
        public string Name;
        public string ArgsBrief;
        public string Summary;
        public string Output;
        public long ElapsedMs;
        public bool Ok;
        public bool Running;
        public FileCheckpointRecord FileChange;
        public TaskPlanState PlanState;
    }

    public class ToolExecutionPolicy
    {
        public string PermissionMode;
        public string WorkspaceRoot;
        public bool StrictWorkspaceNoShell;
        public string SearxngUrl;
        public string SessionId;

        public ToolExecutionPolicy()
        {
            PermissionMode = "workspace";
            WorkspaceRoot = "";
            StrictWorkspaceNoShell = false;
            SearxngUrl = "";
            SessionId = "default";
        }

        public bool IsWorkspaceMode
        {
            get { return !string.Equals(PermissionMode, "full", StringComparison.OrdinalIgnoreCase); }
        }

        public static ToolExecutionPolicy FromPrefs(ConsolePrefs prefs)
        {
            ToolExecutionPolicy p = new ToolExecutionPolicy();
            if (prefs != null)
            {
                p.PermissionMode = string.Equals(prefs.PermissionMode, "full", StringComparison.OrdinalIgnoreCase) ? "full" : "workspace";
                p.WorkspaceRoot = prefs.WorkspaceRoot ?? "";
                p.StrictWorkspaceNoShell = prefs.StrictWorkspaceNoShell;
                p.SearxngUrl = prefs.SearxngUrl ?? "";
            }
            return p;
        }
    }

    public static class AgentToolRegistry
    {
        private static readonly HttpClient _httpClient;

        static AgentToolRegistry()
        {
            // .NET Framework 4.x 无 app.config 时默认仅启用 Ssl3/TLS 1.0，必须显式启用 TLS 1.2/1.3
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { }
            var handler = new HttpClientHandler();
            handler.AllowAutoRedirect = false;
            try { handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; } catch { }
            _httpClient = new HttpClient(handler);
            _httpClient.Timeout = TimeSpan.FromSeconds(12);
            _httpClient.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            _httpClient.DefaultRequestHeaders.Add("Accept-Charset", "utf-8, gbk;q=0.8, *;q=0.5");
        }

        private static string FormatNetException(Exception ex)
        {
            if (ex == null) return "未知网络错误";
            Exception cur = ex;
            while (cur.InnerException != null) cur = cur.InnerException;
            if (!object.ReferenceEquals(cur, ex) && !string.IsNullOrEmpty(cur.Message))
            {
                return ex.Message + " (" + cur.GetType().Name + ": " + cur.Message + ")";
            }
            return ex.Message;
        }

        private static bool IsPrivateOrLoopbackIp(IPAddress ip)
        {
            if (ip == null) return true;
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            byte[] b = ip.GetAddressBytes();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && b.Length == 4)
            {
                if (b[0] == 0) return true;                                  // 0.0.0.0/8
                if (b[0] == 10) return true;                                 // 10.0.0.0/8
                if (b[0] == 127) return true;                                // 127.0.0.0/8
                if (b[0] == 169 && b[1] == 254) return true;                 // 169.254.0.0/16 (link-local / cloud metadata)
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;    // 172.16.0.0/12
                if (b[0] == 192 && b[1] == 168) return true;                 // 192.168.0.0/16
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;   // 100.64.0.0/10 (CGNAT)
                if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return true;  // 198.18.0.0/15 (benchmark)
                if (b[0] >= 224) return true;                                // 224.0.0.0/4 multicast + 240.0.0.0/4 reserved
                return false;
            }
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && b.Length == 16)
            {
                if (IPAddress.IPv6Any.Equals(ip)) return true;               // ::
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
                if ((b[0] & 0xFE) == 0xFC) return true;                      // fc00::/7 (ULA)
                if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B) return true; // 64:ff9b::/96 (NAT64)
                return false;
            }
            return true;
        }

        private static bool IsBlockedSsrfUrl(string url, out string reason)
        {
            reason = null;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                reason = "无效 URL";
                return true;
            }
            if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                reason = "仅允许 http:// 或 https:// 协议";
                return true;
            }
            string host = (uri.Host ?? "").Trim().Trim('[', ']');
            if (string.IsNullOrEmpty(host) ||
                string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            {
                reason = "出于安全策略，web_fetch 禁止访问本机/回环地址";
                return true;
            }
            IPAddress literalIp;
            if (IPAddress.TryParse(host, out literalIp))
            {
                if (IsPrivateOrLoopbackIp(literalIp))
                {
                    reason = "出于安全策略，web_fetch 禁止访问回环、私网或链路本地 IP";
                    return true;
                }
                return false;
            }
            try
            {
                IPAddress[] addrs = Dns.GetHostAddresses(host);
                if (addrs == null || addrs.Length == 0)
                {
                    reason = "DNS 无法解析目标主机";
                    return true;
                }
                for (int i = 0; i < addrs.Length; i++)
                {
                    if (IsPrivateOrLoopbackIp(addrs[i]))
                    {
                        reason = "出于安全策略，web_fetch 禁止访问解析到回环/私网 IP 的目标";
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = "DNS 解析失败: " + ex.Message;
                return true;
            }
            return false;
        }

        private static string DecodeBytesSmart(byte[] data, int count, string headerCharset)
        {
            if (data == null || count <= 0) return "";
            if (string.IsNullOrEmpty(headerCharset))
            {
                if (count >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                    return Encoding.UTF8.GetString(data, 3, count - 3);
                if (count >= 2 && data[0] == 0xFF && data[1] == 0xFE)
                    return Encoding.Unicode.GetString(data, 2, count - 2);
                if (count >= 2 && data[0] == 0xFE && data[1] == 0xFF)
                    return Encoding.BigEndianUnicode.GetString(data, 2, count - 2);
            }
            string cs = (headerCharset ?? "").Trim().Trim('"', '\'').ToLowerInvariant();
            if (string.IsNullOrEmpty(cs))
            {
                int headLen = Math.Min(count, 4096);
                string asciiHead = Encoding.ASCII.GetString(data, 0, headLen);
                Match m = Regex.Match(asciiHead, @"charset\s*=\s*[""']?([a-zA-Z0-9_\-]+)", RegexOptions.IgnoreCase);
                if (m.Success) cs = m.Groups[1].Value.Trim().ToLowerInvariant();
            }
            if (!string.IsNullOrEmpty(cs) && cs != "utf-8" && cs != "utf8")
            {
                try
                {
                    if (cs == "gb2312" || cs == "gbk" || cs == "gb18030")
                        return Encoding.GetEncoding(936).GetString(data, 0, count);
                    return Encoding.GetEncoding(cs).GetString(data, 0, count);
                }
                catch { }
            }
            try
            {
                return new UTF8Encoding(false, true).GetString(data, 0, count);
            }
            catch
            {
                try { return Encoding.GetEncoding(936).GetString(data, 0, count); }
                catch { return Encoding.UTF8.GetString(data, 0, count); }
            }
        }

        private static async Task<string> ReadResponseTextSmartAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
        {
            string charset = (response.Content.Headers.ContentType != null) ? response.Content.Headers.ContentType.CharSet : "";
            using (Stream stream = await response.Content.ReadAsStreamAsync())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] chunk = new byte[16384];
                int total = 0;
                while (total < maxBytes)
                {
                    int toRead = Math.Min(chunk.Length, maxBytes - total);
                    int n = await stream.ReadAsync(chunk, 0, toRead, ct);
                    if (n <= 0) break;
                    ms.Write(chunk, 0, n);
                    total += n;
                }
                byte[] all = ms.ToArray();
                return DecodeBytesSmart(all, all.Length, charset);
            }
        }

        public static List<Dictionary<string, object>> GetToolSchemas(bool webEnabled, bool computerEnabled)
        {
            var list = new List<Dictionary<string, object>>();

            if (webEnabled)
            {
                list.Add(BuildToolSchema("web_search",
                    "搜索互联网获取实时信息，返回标题、链接与摘要",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "query", new Dictionary<string, object> { { "type", "string" }, { "description", "搜索关键词" } } },
                                { "max_results", new Dictionary<string, object> { { "type", "integer" }, { "description", "最大结果数，默认5，上限8" } } }
                            }
                        },
                        { "required", new string[] { "query" } }
                    }));

                list.Add(BuildToolSchema("web_fetch",
                    "抓取指定网页正文纯文本内容",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "url", new Dictionary<string, object> { { "type", "string" }, { "description", "目标网页URL" } } },
                                { "max_chars", new Dictionary<string, object> { { "type", "integer" }, { "description", "最大字符数，默认8000" } } }
                            }
                        },
                        { "required", new string[] { "url" } }
                    }));
            }

            if (computerEnabled)
            {
                list.Add(BuildToolSchema("read_file",
                    "读取本地文件指定行范围内容",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "path", new Dictionary<string, object> { { "type", "string" }, { "description", "文件绝对路径" } } },
                                { "start_line", new Dictionary<string, object> { { "type", "integer" }, { "description", "起始行号（1-indexed）" } } },
                                { "end_line", new Dictionary<string, object> { { "type", "integer" }, { "description", "结束行号（1-indexed）" } } }
                            }
                        },
                        { "required", new string[] { "path" } }
                    }));

                list.Add(BuildToolSchema("list_dir",
                    "列出目录中的文件与子目录",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "path", new Dictionary<string, object> { { "type", "string" }, { "description", "目录绝对路径" } } },
                                { "max_entries", new Dictionary<string, object> { { "type", "integer" }, { "description", "最大条目数，默认60" } } }
                            }
                        },
                        { "required", new string[] { "path" } }
                    }));

                list.Add(BuildToolSchema("search_files",
                    "在目录下按文件名模糊查找文件（支持相对工作区路径，省略 root 默认搜索当前工作区）",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "root", new Dictionary<string, object> { { "type", "string" }, { "description", "搜索根目录（可为相对路径或 .）" } } },
                                { "pattern", new Dictionary<string, object> { { "type", "string" }, { "description", "文件名模式（支持通配符或子串）" } } },
                                { "max_results", new Dictionary<string, object> { { "type", "integer" }, { "description", "最大结果数，默认30" } } }
                            }
                        },
                        { "required", new string[] { "pattern" } }
                    }));

                list.Add(BuildToolSchema("grep_search",
                    "在目录内递归搜索文件内容（返回 相对路径:行号: 内容，自动跳过 .git/bin/obj/二进制文件）",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "root", new Dictionary<string, object> { { "type", "string" }, { "description", "搜索根目录（可省略或填 . 表示当前工作区）" } } },
                                { "query", new Dictionary<string, object> { { "type", "string" }, { "description", "要查找的关键字或正则表达式" } } },
                                { "file_pattern", new Dictionary<string, object> { { "type", "string" }, { "description", "可选文件名过滤（如 *.cs、*.py）" } } },
                                { "is_regex", new Dictionary<string, object> { { "type", "boolean" }, { "description", "是否按正则表达式匹配，默认false" } } },
                                { "max_results", new Dictionary<string, object> { { "type", "integer" }, { "description", "最大结果数，默认50，上限200" } } }
                            }
                        },
                        { "required", new string[] { "query" } }
                    }));

                list.Add(BuildToolSchema("system_info",
                    "查看本机系统、CPU、内存、磁盘剩余空间与当前本地时间",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>() },
                        { "required", new string[] { } }
                    }));

                list.Add(BuildToolSchema("write_file",
                    "新建、整文件覆写或追加本地文本文件（大文件局部修改请优先用 edit_file）",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "path", new Dictionary<string, object> { { "type", "string" }, { "description", "目标文件路径（支持相对工作区路径）" } } },
                                { "content", new Dictionary<string, object> { { "type", "string" }, { "description", "写入内容" } } },
                                { "append", new Dictionary<string, object> { { "type", "boolean" }, { "description", "是否追加模式，默认false" } } }
                            }
                        },
                        { "required", new string[] { "path", "content" } }
                    }));

                list.Add(BuildToolSchema("edit_file",
                    "局部精确替换已有文件中的文本片段（比整文件 write_file 更省 Token 且不易截断）",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "path", new Dictionary<string, object> { { "type", "string" }, { "description", "目标文件路径（支持相对工作区路径）" } } },
                                { "target", new Dictionary<string, object> { { "type", "string" }, { "description", "要被替换的原始精确文本片段" } } },
                                { "replacement", new Dictionary<string, object> { { "type", "string" }, { "description", "替换后的新文本" } } },
                                { "replace_all", new Dictionary<string, object> { { "type", "boolean" }, { "description", "是否替换全部命中，默认false（需唯一匹配）" } } }
                            }
                        },
                        { "required", new string[] { "path", "target", "replacement" } }
                    }));

                list.Add(BuildToolSchema("run_command",
                    "运行PowerShell命令并返回输出与退出码（默认在工作区目录执行，超时默认30s上限120s）",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "command", new Dictionary<string, object> { { "type", "string" }, { "description", "PowerShell命令" } } },
                                { "cwd", new Dictionary<string, object> { { "type", "string" }, { "description", "工作目录（可选）" } } },
                                { "timeout_sec", new Dictionary<string, object> { { "type", "integer" }, { "description", "超时秒数，默认30，上限120" } } }
                            }
                        },
                        { "required", new string[] { "command" } }
                    }));

                list.Add(BuildToolSchema("open_target",
                    "用系统默认程序打开本地文件、文件夹或网址（需用户确认）",
                    new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "target", new Dictionary<string, object> { { "type", "string" }, { "description", "文件路径、文件夹路径或URL" } } }
                            }
                        },
                        { "required", new string[] { "target" } }
                    }));
            }

            if (webEnabled || computerEnabled)
            {
                list.Add(TaskPlanTracker.BuildToolSchema());
            }

            return list;
        }

        private static Dictionary<string, object> BuildToolSchema(string name, string description, Dictionary<string, object> parameters)
        {
            var func = new Dictionary<string, object>
            {
                { "name", name },
                { "description", description },
                { "parameters", parameters }
            };
            return new Dictionary<string, object>
            {
                { "type", "function" },
                { "function", func }
            };
        }

        public static string BuildToolSystemHint(bool webEnabled, bool computerEnabled)
        {
            return BuildToolSystemHint(webEnabled, computerEnabled, null);
        }

        public static string BuildToolSystemHint(bool webEnabled, bool computerEnabled, ToolExecutionPolicy policy)
        {
            var sb = new StringBuilder();
            sb.AppendLine("你是一个具备自主规划与多步工具执行能力的本地 AI Agent（无工具调用轮次上限）。");
            if (policy != null)
            {
                if (policy.IsWorkspaceMode)
                {
                    if (!string.IsNullOrEmpty(policy.WorkspaceRoot))
                        sb.AppendLine("当前权限模式：工作区模式（WorkspaceRoot = " + policy.WorkspaceRoot + "）。文件类工具支持相对路径（自动基于工作区解析），禁止越界访问工作区外部路径。");
                    else
                        sb.AppendLine("当前权限模式：工作区模式（尚未绑定工作区目录；若需操作本地文件，请提示用户先在输入框上方权限胶囊中选择或拖入文件夹）。");
                    if (policy.StrictWorkspaceNoShell)
                        sb.AppendLine("注意：用户已开启严格工作区模式，run_command 已被禁用。");
                }
                else
                {
                    sb.AppendLine("当前权限模式：完全权限模式" + (!string.IsNullOrEmpty(policy.WorkspaceRoot) ? ("（默认工作目录 = " + policy.WorkspaceRoot + "）") : "") + "。");
                }
            }
            sb.AppendLine("已启用工具：");
            if (webEnabled)
            {
                sb.AppendLine("- web_search：搜索互联网获取实时信息");
                sb.AppendLine("- web_fetch：抓取网页正文内容");
            }
            if (computerEnabled)
            {
                sb.AppendLine("- list_dir / search_files / grep_search：列目录、按文件名搜索、按文件内容递归检索");
                sb.AppendLine("- read_file：读取本地文件指定行范围");
                sb.AppendLine("- edit_file / write_file：局部精确编辑已有文件（优先使用 edit_file）或新建/整文件写入");
                sb.AppendLine("- run_command：执行 PowerShell 命令进行编译、测试或排查");
                sb.AppendLine("- system_info / open_target：查看本机系统信息或打开文件/网址");
            }
            if (webEnabled || computerEnabled)
            {
                sb.AppendLine("- update_plan：在多步骤复杂任务（>=3步）中更新步骤清单与进度状态（pending/in_progress/completed），气泡顶部会以折叠进度条展示；简单问答无需调用");
            }
            sb.AppendLine("执行规范：");
            sb.AppendLine("1. 自主完成端到端闭环：先用只读工具探索定位 → 再用 edit_file/write_file 实施改动 → 再用 run_command 编译或跑测试验证 → 若失败则根据报错继续排查修复，直到全部验证通过再输出最终简洁总结。");
            sb.AppendLine("2. 启动桌面程序、游戏或打开文件/网页时必须使用 open_target（立即返回且不阻塞），不要用 run_command 启动常驻 GUI 进程。");
            sb.AppendLine("3. 不要执行一两步就中途停下让用户催促，也不要编造未读取或未验证的结果；只有在真正缺少用户决策或被权限拒绝时才停下询问。");
            return sb.ToString();
        }

        public static bool NeedsConfirmation(string toolName)
        {
            return toolName == "write_file" || toolName == "edit_file" || toolName == "run_command" || toolName == "open_target";
        }

        public static string FormatArgsBrief(string toolName, Dictionary<string, object> args)
        {
            if (args == null || args.Count == 0)
            {
                return toolName + "()";
            }

            var parts = new List<string>();
            foreach (var kv in args)
            {
                string val = "";
                if (kv.Value != null)
                {
                    val = kv.Value.ToString();
                    if (val.Length > 30)
                    {
                        val = val.Substring(0, 30) + "...";
                    }
                }
                parts.Add(kv.Key + "=" + val);
            }

            string result = toolName + "(" + string.Join(", ", parts.ToArray()) + ")";
            if (result.Length > 90)
            {
                result = result.Substring(0, 87) + "...";
            }
            return result;
        }

        public static string PrecheckPolicy(string name, Dictionary<string, object> args, ToolExecutionPolicy policy)
        {
            if (policy == null)
            {
                return PathGuardResult.Deny("缺少执行权限策略上下文，已按安全策略拒绝").ToAccessDeniedJson();
            }
            bool wsMode = policy.IsWorkspaceMode;

            if (name == "read_file" || name == "list_dir" || name == "search_files" || name == "grep_search" || name == "write_file" || name == "edit_file" || name == "open_target")
            {
                string key = (name == "search_files" || name == "grep_search") ? "root" : (name == "open_target" ? "target" : "path");
                string rawPath = GetArgString(args, key, "");
                if (string.IsNullOrEmpty(rawPath) && (name == "list_dir" || name == "search_files" || name == "grep_search") && !string.IsNullOrEmpty(policy.WorkspaceRoot))
                {
                    rawPath = policy.WorkspaceRoot;
                }
                if (name == "open_target" && (rawPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || rawPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }
                bool isWrite = (name == "write_file" || name == "edit_file");
                if (wsMode)
                {
                    if (string.IsNullOrEmpty(policy.WorkspaceRoot) || !Directory.Exists(policy.WorkspaceRoot))
                    {
                        return PathGuardResult.Deny("工作区模式未绑定有效目录，请先在权限胶囊选择或拖入工作区文件夹").ToAccessDeniedJson();
                    }
                    PathGuardResult pr = WorkspacePathGuard.ValidatePath(policy.WorkspaceRoot, rawPath, isWrite);
                    if (!pr.Allowed) return pr.ToAccessDeniedJson();
                }
                else
                {
                    string checkPath = rawPath;
                    if (!string.IsNullOrEmpty(checkPath) && !Path.IsPathRooted(checkPath) && !string.IsNullOrEmpty(policy.WorkspaceRoot))
                    {
                        checkPath = Path.Combine(policy.WorkspaceRoot, checkPath);
                    }
                    PathGuardResult pr = WorkspacePathGuard.ValidateStaticPathOnly(checkPath, isWrite);
                    if (!pr.Allowed) return pr.ToAccessDeniedJson();
                }
            }
            else if (name == "run_command")
            {
                string cmd = GetArgString(args, "command", "");
                if (wsMode && policy.StrictWorkspaceNoShell)
                {
                    return PathGuardResult.Deny("已开启严格工作区模式，禁止执行 run_command").ToAccessDeniedJson();
                }
                if (wsMode)
                {
                    if (string.IsNullOrEmpty(policy.WorkspaceRoot) || !Directory.Exists(policy.WorkspaceRoot))
                    {
                        return PathGuardResult.Deny("工作区模式未绑定有效目录，请先选择或拖入工作区文件夹").ToAccessDeniedJson();
                    }
                    CommandCheckResult cc = CommandSafetyGuard.CheckWorkspaceCommand(cmd, policy.WorkspaceRoot);
                    if (!cc.Allowed) return PathGuardResult.Deny(cc.Reason).ToAccessDeniedJson();
                }
                else
                {
                    CommandCheckResult cc = CommandSafetyGuard.CheckDisasterDeny(cmd);
                    if (!cc.Allowed) return PathGuardResult.Deny(cc.Reason).ToAccessDeniedJson();
                }
            }
            return null;
        }

        public static Task<ToolCallRecord> ExecuteToolAsync(string id, string name, Dictionary<string, object> args, CancellationToken ct)
        {
            return ExecuteToolAsync(id, name, args, null, ct);
        }

        public static async Task<ToolCallRecord> ExecuteToolAsync(string id, string name, Dictionary<string, object> args, ToolExecutionPolicy policy, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            var record = new ToolCallRecord();
            record.Id = id;
            record.Name = name;
            record.ArgsBrief = FormatArgsBrief(name, args);

            try
            {
                string preDeny = PrecheckPolicy(name, args, policy);
                if (preDeny != null)
                {
                    record.Output = preDeny;
                    record.Summary = preDeny.Length > 200 ? preDeny.Substring(0, 200) + "..." : preDeny;
                    record.Ok = false;
                    sw.Stop();
                    record.ElapsedMs = sw.ElapsedMilliseconds;
                    return record;
                }

                Dictionary<string, object> effArgs = args;
                if (policy != null && !string.IsNullOrEmpty(policy.WorkspaceRoot))
                {
                    if (name == "read_file" || name == "list_dir" || name == "search_files" || name == "grep_search" || name == "write_file" || name == "edit_file" || name == "open_target")
                    {
                        string key = (name == "search_files" || name == "grep_search") ? "root" : (name == "open_target" ? "target" : "path");
                        string rawPath = GetArgString(args, key, "");
                        if (string.IsNullOrEmpty(rawPath) && (name == "list_dir" || name == "search_files" || name == "grep_search"))
                        {
                            rawPath = policy.WorkspaceRoot;
                        }
                        bool isUrl = (name == "open_target" && (rawPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || rawPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)));
                        if (!isUrl && !string.IsNullOrEmpty(rawPath))
                        {
                            if (policy.IsWorkspaceMode)
                            {
                                PathGuardResult pr = WorkspacePathGuard.ValidatePath(policy.WorkspaceRoot, rawPath, name == "write_file" || name == "edit_file");
                                if (!pr.Allowed)
                                {
                                    record.Output = pr.ToAccessDeniedJson();
                                    record.Summary = record.Output;
                                    record.Ok = false;
                                    sw.Stop();
                                    record.ElapsedMs = sw.ElapsedMilliseconds;
                                    return record;
                                }
                                effArgs = new Dictionary<string, object>(args ?? new Dictionary<string, object>());
                                effArgs[key] = pr.ResolvedPath;
                            }
                            else if (!Path.IsPathRooted(rawPath))
                            {
                                effArgs = new Dictionary<string, object>(args ?? new Dictionary<string, object>());
                                effArgs[key] = Path.GetFullPath(Path.Combine(policy.WorkspaceRoot, rawPath));
                            }
                        }
                    }
                }

                bool unknownTool = false;
                string output;
                FileCheckpointRecord pendingCheckpoint = null;
                if (name == "write_file" || name == "edit_file")
                {
                    string cpPath = GetArgString(effArgs, "path", "");
                    if (!string.IsNullOrEmpty(cpPath))
                    {
                        try
                        {
                            string sid = (policy != null && !string.IsNullOrEmpty(policy.SessionId)) ? policy.SessionId : "default";
                            string pMode = (policy != null && !string.IsNullOrEmpty(policy.PermissionMode)) ? policy.PermissionMode : "workspace";
                            string wsRoot = (policy != null) ? (policy.WorkspaceRoot ?? "") : "";
                            pendingCheckpoint = FileCheckpointStore.CaptureBeforeWrite(
                                FileCheckpointStore.DefaultCheckpointRoot(), sid, id, cpPath, pMode, wsRoot);
                        }
                        catch { pendingCheckpoint = null; }
                    }
                }
                switch (name)
                {
                    case "web_search":
                        output = await WebSearchAsync(effArgs, policy, ct).ConfigureAwait(false);
                        break;
                    case "web_fetch":
                        output = await WebFetchAsync(effArgs, ct).ConfigureAwait(false);
                        break;
                    case "read_file":
                        output = ReadFile(effArgs);
                        break;
                    case "list_dir":
                        output = ListDir(effArgs);
                        break;
                    case "search_files":
                        output = SearchFiles(effArgs);
                        break;
                    case "grep_search":
                        output = AgentLoopHelper.GrepSearchDir(
                            GetArgString(effArgs, "root", ""),
                            GetArgString(effArgs, "query", ""),
                            GetArgString(effArgs, "file_pattern", ""),
                            GetArgBool(effArgs, "is_regex", false),
                            GetArgInt(effArgs, "max_results", 50));
                        break;
                    case "system_info":
                        output = GetSystemInfo();
                        break;
                    case "write_file":
                        output = WriteFile(effArgs);
                        break;
                    case "edit_file":
                        output = AgentLoopHelper.EditFileContent(
                            GetArgString(effArgs, "path", ""),
                            GetArgString(effArgs, "target", ""),
                            GetArgString(effArgs, "replacement", ""),
                            GetArgBool(effArgs, "replace_all", false));
                        break;
                    case "run_command":
                        output = await RunCommandAsync(effArgs, policy, ct).ConfigureAwait(false);
                        break;
                    case "open_target":
                        output = await Task.Run(delegate { return OpenTarget(effArgs); }, ct).ConfigureAwait(false);
                        break;
                    case "update_plan":
                        {
                            PlanValidationResult pvr = TaskPlanTracker.ParseAndValidate(effArgs);
                            if (pvr.Ok)
                            {
                                record.PlanState = pvr.Plan;
                                output = TaskPlanTracker.BuildToolResultJson(pvr);
                            }
                            else
                            {
                                output = "错误: " + pvr.Error;
                            }
                        }
                        break;
                    default:
                        output = "未知工具: " + name;
                        unknownTool = true;
                        break;
                }

                record.Output = output;
                record.Summary = output.Length > 200 ? output.Substring(0, 200) + "..." : output;
                bool isAccessDenied = record.Output != null &&
                    record.Output.StartsWith("{", StringComparison.Ordinal) &&
                    record.Output.IndexOf("\"ACCESS_DENIED\"", StringComparison.Ordinal) >= 0;
                bool isNonZeroExit = string.Equals(name, "run_command", StringComparison.Ordinal) &&
                    record.Output != null &&
                    record.Output.IndexOf("[EXIT CODE:", StringComparison.Ordinal) >= 0;
                record.Ok = !unknownTool && !isAccessDenied && !isNonZeroExit &&
                    (record.Output == null || !record.Output.StartsWith("错误", StringComparison.Ordinal));
                if (record.Ok && pendingCheckpoint != null)
                {
                    try
                    {
                        FileCheckpointStore.CompleteAfterWrite(
                            pendingCheckpoint, FileCheckpointStore.DefaultCheckpointRoot(), 30, 32L * 1024 * 1024, 7);
                        record.FileChange = pendingCheckpoint;
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                record.Output = "错误: " + ex.Message;
                record.Summary = record.Output;
                record.Ok = false;
            }

            sw.Stop();
            record.ElapsedMs = sw.ElapsedMilliseconds;
            return record;
        }

        private static async Task<string> WebSearchAsync(Dictionary<string, object> args, ToolExecutionPolicy policy, CancellationToken ct)
        {
            string query = GetArgString(args, "query", "");
            if (string.IsNullOrEmpty(query))
            {
                return "错误: query 参数为空";
            }

            int maxResults = GetArgInt(args, "max_results", 5);
            string searxngUrl = (policy != null && !string.IsNullOrEmpty(policy.SearxngUrl)) ? policy.SearxngUrl : "";
            return await WebSearchEngine.Default.SearchAsync(query, maxResults, searxngUrl, ct).ConfigureAwait(false);
        }

        private static async Task<string> WebFetchAsync(Dictionary<string, object> args, CancellationToken ct)
        {
            string url = GetArgString(args, "url", "");
            if (string.IsNullOrEmpty(url))
            {
                return "错误: url 参数为空";
            }

            string ssrfReason;
            if (IsBlockedSsrfUrl(url, out ssrfReason))
            {
                return "错误: " + ssrfReason;
            }

            int maxChars = GetArgInt(args, "max_chars", 8000);
            if (maxChars < 100) maxChars = 100;
            if (maxChars > 64000) maxChars = 64000;

            try
            {
                string html = "";
                string currentUrl = url;
                const int maxRedirects = 4;
                for (int hop = 0; hop <= maxRedirects; hop++)
                {
                    using (var response = await _httpClient.GetAsync(currentUrl, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        int statusCode = (int)response.StatusCode;
                        if ((statusCode == 301 || statusCode == 302 || statusCode == 303 || statusCode == 307 || statusCode == 308)
                            && response.Headers.Location != null)
                        {
                            if (hop >= maxRedirects)
                            {
                                return "错误: 重定向次数过多（超过 " + maxRedirects + " 次）";
                            }
                            Uri baseUri = new Uri(currentUrl, UriKind.Absolute);
                            Uri nextUri = response.Headers.Location.IsAbsoluteUri
                                ? response.Headers.Location
                                : new Uri(baseUri, response.Headers.Location);
                            string nextUrl = nextUri.AbsoluteUri;
                            string redirDeny;
                            if (IsBlockedSsrfUrl(nextUrl, out redirDeny))
                            {
                                return "错误: 重定向目标被安全策略拦截 - " + redirDeny;
                            }
                            currentUrl = nextUrl;
                            continue;
                        }
                        html = await ReadResponseTextSmartAsync(response, 512 * 1024, ct);
                        break;
                    }
                }

                html = Regex.Replace(html, @"<script[^>]*>[\s\S]*?</script>", "", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"<style[^>]*>[\s\S]*?</style>", "", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"<[^>]+>", " ");
                html = WebUtility.HtmlDecode(html);
                html = Regex.Replace(html, @"\s+", " ").Trim();

                if (html.Length > maxChars)
                {
                    html = html.Substring(0, maxChars) + "...";
                }

                return html;
            }
            catch (Exception ex)
            {
                return "错误: 抓取失败 - " + FormatNetException(ex);
            }
        }

        private static string UnwrapDuckDuckGoUrl(string rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl)) return "";
            string u = rawUrl.Trim();
            if (u.StartsWith("//")) u = "https:" + u;
            Match m = Regex.Match(u, @"[?&]uddg=([^&]+)", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                try { return Uri.UnescapeDataString(m.Groups[1].Value); } catch { }
            }
            return u;
        }

        private static string ReadFile(Dictionary<string, object> args)
        {
            string path = GetArgString(args, "path", "");
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return "错误: 文件不存在 - " + path;
            }

            int startLine = Math.Max(1, GetArgInt(args, "start_line", 1));
            int endLine = GetArgInt(args, "end_line", int.MaxValue);
            if (endLine < startLine) endLine = startLine;

            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                {
                    return "错误: 出于安全策略，禁止读取符号链接或联接点 - " + path;
                }
                const int maxReadBytes = 4 * 1024 * 1024;
                byte[] rawBytes;
                int bytesRead;
                bool fileTruncated = false;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fileTruncated = fs.Length > maxReadBytes;
                    int toRead = (int)Math.Min(fs.Length, maxReadBytes);
                    rawBytes = new byte[toRead];
                    bytesRead = 0;
                    while (bytesRead < toRead)
                    {
                        int n = fs.Read(rawBytes, bytesRead, toRead - bytesRead);
                        if (n <= 0) break;
                        bytesRead += n;
                    }
                }
                string textAll = DecodeBytesSmart(rawBytes, bytesRead, "");
                string[] lines = textAll.Replace("\r\n", "\n").Split('\n');
                var sb = new StringBuilder();
                int charCount = 0;
                const int maxChars = 16000;

                for (int i = startLine - 1; i < lines.Length && i < endLine; i++)
                {
                    string line = string.Format("{0,4}: {1}", i + 1, lines[i]);
                    if (charCount + line.Length > maxChars)
                    {
                        sb.AppendLine("... (内容截断)");
                        break;
                    }
                    sb.AppendLine(line);
                    charCount += line.Length;
                }
                if (fileTruncated && sb.Length < maxChars)
                    sb.AppendLine("... (文件超过 4 MB，仅读取前 4 MB)");

                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "错误: 读取失败 - " + ex.Message;
            }
        }

        private static string ListDir(Dictionary<string, object> args)
        {
            string path = GetArgString(args, "path", "");
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return "错误: 目录不存在 - " + path;
            }

            int maxEntries = GetArgInt(args, "max_entries", 60);
            if (maxEntries < 1) maxEntries = 1;
            if (maxEntries > 500) maxEntries = 500;
            var sb = new StringBuilder();
            int count = 0;

            try
            {
                foreach (var dir in Directory.GetDirectories(path))
                {
                    if (count >= maxEntries) break;
                    sb.AppendLine("[DIR]  " + Path.GetFileName(dir));
                    count++;
                }

                foreach (var file in Directory.GetFiles(path))
                {
                    if (count >= maxEntries) break;
                    var fi = new FileInfo(file);
                    sb.AppendLine(string.Format("[FILE] {0} ({1:N0} bytes)", Path.GetFileName(file), fi.Length));
                    count++;
                }

                if (count == 0)
                {
                    return "目录为空";
                }

                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "错误: 列出目录失败 - " + ex.Message;
            }
        }

        private static string SearchFiles(Dictionary<string, object> args)
        {
            string root = GetArgString(args, "root", "");
            string pattern = GetArgString(args, "pattern", "");
            int maxResults = GetArgInt(args, "max_results", 30);
            if (maxResults < 1) maxResults = 1;
            if (maxResults > 200) maxResults = 200;

            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return "错误: 根目录不存在 - " + root;
            }

            if (string.IsNullOrEmpty(pattern))
            {
                return "错误: pattern 参数为空";
            }

            var results = new List<string>();
            try
            {
                SearchFilesRecursive(root, pattern, maxResults, results, 0);
            }
            catch { }

            if (results.Count == 0)
            {
                return "未找到匹配文件";
            }

            return string.Join("\n", results.ToArray());
        }

        private static void SearchFilesRecursive(string dir, string pattern, int maxResults, List<string> results, int depth)
        {
            if (depth > 10 || results.Count >= maxResults) return;

            try
            {
                foreach (var file in Directory.GetFiles(dir))
                {
                    if (results.Count >= maxResults) return;
                    try { if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    string fileName = Path.GetFileName(file);
                    if (pattern.Contains("*") || pattern.Contains("?"))
                    {
                        if (MatchesWildcard(fileName, pattern))
                        {
                            results.Add(file);
                        }
                    }
                    else if (fileName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        results.Add(file);
                    }
                }

                foreach (var subDir in Directory.GetDirectories(dir))
                {
                    if (results.Count >= maxResults) return;
                    try
                    {
                        if ((File.GetAttributes(subDir) & FileAttributes.ReparsePoint) != 0) continue;
                        SearchFilesRecursive(subDir, pattern, maxResults, results, depth + 1);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static bool MatchesWildcard(string input, string pattern)
        {
            try
            {
                string regexPattern = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                return Regex.IsMatch(input, regexPattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(500));
            }
            catch
            {
                return false;
            }
        }

        private static string GetSystemInfo()
        {
            var sb = new StringBuilder();

            sb.AppendLine("=== 系统信息 ===");
            sb.AppendLine("操作系统: " + Environment.OSVersion.ToString());
            sb.AppendLine("CPU核数: " + Environment.ProcessorCount);
            sb.AppendLine("当前时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            try
            {
                Native.MEMORYSTATUSEX memStatus = new Native.MEMORYSTATUSEX();
                if (Native.GlobalMemoryStatusEx(memStatus))
                {
                    double totalMem = memStatus.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                    double availMem = memStatus.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                    double usedMem = totalMem - availMem;
                    sb.AppendLine(string.Format("内存: 总计 {0:N1} GB, 已用 {1:N1} GB ({2:N1}%), 可用 {3:N1} GB",
                        totalMem, usedMem, memStatus.dwMemoryLoad, availMem));
                }
            }
            catch { }

            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                    {
                        double total = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
                        double free = drive.TotalFreeSpace / (1024.0 * 1024.0 * 1024.0);
                        sb.AppendLine(string.Format("磁盘 {0}: 总计 {1:N1} GB, 剩余 {2:N1} GB",
                            drive.Name, total, free));
                    }
                }
            }
            catch { }

            return sb.ToString();
        }

        private static string WriteFile(Dictionary<string, object> args)
        {
            string path = GetArgString(args, "path", "");
            string content = GetArgString(args, "content", "");
            bool append = GetArgBool(args, "append", false);

            if (string.IsNullOrEmpty(path))
            {
                return "错误: path 参数为空";
            }

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var encoding = new UTF8Encoding(false);
                if (append)
                {
                    File.AppendAllText(path, content, encoding);
                }
                else
                {
                    File.WriteAllText(path, content, encoding);
                }

                return "成功写入文件: " + path;
            }
            catch (Exception ex)
            {
                return "错误: 写入失败 - " + ex.Message;
            }
        }

        private static async Task<string> RunCommandAsync(Dictionary<string, object> args, ToolExecutionPolicy policy, CancellationToken ct)
        {
            string command = GetArgString(args, "command", "");
            string cwd = GetArgString(args, "cwd", "");
            int timeoutSec = GetArgInt(args, "timeout_sec", 30);
            if (timeoutSec > 120) timeoutSec = 120;
            if (timeoutSec < 1) timeoutSec = 1;

            if (string.IsNullOrEmpty(command))
            {
                return "错误: command 参数为空";
            }

            if (policy != null && !string.IsNullOrEmpty(policy.WorkspaceRoot))
            {
                if (policy.IsWorkspaceMode || string.IsNullOrEmpty(cwd))
                {
                    cwd = WorkspacePathGuard.NormalizeWorkspaceRoot(policy.WorkspaceRoot).TrimEnd('\\');
                }
            }

            return await Task.Run(delegate
            {
                try
                {
                    string wrappedCmd = "$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8; " + command;
                    string encodedCmd = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrappedCmd));

                    var psi = new ProcessStartInfo();
                    psi.FileName = "powershell.exe";
                    psi.Arguments = "-NoProfile -NonInteractive -InputFormat None -OutputFormat Text -EncodedCommand " + encodedCmd;
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.RedirectStandardInput = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    psi.StandardOutputEncoding = Encoding.UTF8;
                    psi.StandardErrorEncoding = Encoding.UTF8;
                    if (!string.IsNullOrEmpty(cwd) && Directory.Exists(cwd))
                    {
                        psi.WorkingDirectory = cwd;
                    }

                    ManagedProcessResult mpr = ManagedProcessRunner.Run(psi, timeoutSec * 1000, ct, 14000, 6000);
                    if (mpr.Cancelled)
                    {
                        return "错误: 命令已中止（进程树已由 JobObject 回收）";
                    }
                    if (mpr.TimedOut)
                    {
                        return "错误: 命令超时 (" + timeoutSec + "秒，进程树已由 JobObject 回收)";
                    }

                    string output = (mpr.Stdout ?? "").TrimEnd();
                    string stderr = (mpr.Stderr ?? "").TrimEnd();
                    if (!string.IsNullOrEmpty(stderr))
                    {
                        output = string.IsNullOrEmpty(output) ? ("[STDERR]\n" + stderr) : (output + "\n[STDERR]\n" + stderr);
                    }

                    const int maxOutput = 12000;
                    if (output.Length > maxOutput)
                    {
                        output = output.Substring(0, maxOutput) + "\n... (输出截断)";
                    }

                    if (mpr.ExitCode != 0)
                    {
                        string exitTag = "[EXIT CODE: " + mpr.ExitCode + "]";
                        output = string.IsNullOrEmpty(output) ? exitTag : (output + "\n" + exitTag);
                    }

                    return string.IsNullOrEmpty(output) ? "(无输出)" : output;
                }
                catch (Exception ex)
                {
                    return "错误: 命令执行失败 - " + ex.Message;
                }
            }, ct).ConfigureAwait(false);
        }

        private static string OpenTarget(Dictionary<string, object> args)
        {
            string target = GetArgString(args, "target", "");
            if (string.IsNullOrEmpty(target))
            {
                return "错误: target 参数为空";
            }

            try
            {
                var psi = new ProcessStartInfo(target);
                psi.UseShellExecute = true;
                Process.Start(psi);
                return "已打开: " + target;
            }
            catch (Exception ex)
            {
                return "错误: 打开失败 - " + ex.Message;
            }
        }

        public static List<Dictionary<string, object>> ParseXmlToolCalls(string content)
        {
            var results = new List<Dictionary<string, object>>();
            if (string.IsNullOrEmpty(content)) return results;

            var regex = new Regex(@"<tool_call>\s*(\{[\s\S]*?\})\s*</tool_call>", RegexOptions.Singleline);
            var matches = regex.Matches(content);

            var serializer = new JavaScriptSerializer();
            int idx = 0;

            foreach (Match match in matches)
            {
                try
                {
                    string json = match.Groups[1].Value;
                    var parsed = serializer.Deserialize<Dictionary<string, object>>(json);

                    string name = "";
                    if (parsed.ContainsKey("name"))
                    {
                        name = parsed["name"] != null ? parsed["name"].ToString() : "";
                    }

                    object arguments = null;
                    if (parsed.ContainsKey("arguments"))
                    {
                        arguments = parsed["arguments"];
                    }

                    var toolCall = new Dictionary<string, object>
                    {
                        { "id", "call_" + idx.ToString() },
                        { "name", name },
                        { "arguments", arguments }
                    };

                    results.Add(toolCall);
                    idx++;
                }
                catch { }
            }

            return results;
        }

        private static string GetArgString(Dictionary<string, object> args, string key, string defaultValue)
        {
            if (args == null || !args.ContainsKey(key) || args[key] == null)
            {
                return defaultValue;
            }
            return args[key].ToString();
        }

        private static int GetArgInt(Dictionary<string, object> args, string key, int defaultValue)
        {
            if (args == null || !args.ContainsKey(key) || args[key] == null)
            {
                return defaultValue;
            }
            try
            {
                return Convert.ToInt32(args[key]);
            }
            catch
            {
                return defaultValue;
            }
        }

        private static bool GetArgBool(Dictionary<string, object> args, string key, bool defaultValue)
        {
            if (args == null || !args.ContainsKey(key) || args[key] == null)
            {
                return defaultValue;
            }
            try
            {
                return Convert.ToBoolean(args[key]);
            }
            catch
            {
                return defaultValue;
            }
        }
    }

    public class ToolConfirmDialog : Form
    {
        public bool Approved { get; private set; }
        public bool AutoApproveSession { get; private set; }
        public bool TrustWorkspaceTierSession { get; private set; }

        private ModernCheckBox _autoApproveCheck;
        private WorkspaceCommandTier _matchedTier;
        private bool _isWorkspaceShell;
        private PillButton _btnReject;
        private PillButton _btnAllow;

        public ToolConfirmDialog(string toolName, string argsDetail)
            : this(toolName, argsDetail, false, WorkspaceCommandTier.None)
        {
        }

        public ToolConfirmDialog(string toolName, string argsDetail, bool isWorkspaceMode)
            : this(toolName, argsDetail, isWorkspaceMode, WorkspaceCommandTier.None)
        {
        }

        public ToolConfirmDialog(string toolName, string argsDetail, bool isWorkspaceMode, WorkspaceCommandTier matchedTier)
        {
            this.Approved = false;
            this.AutoApproveSession = false;
            this.TrustWorkspaceTierSession = false;
            _matchedTier = matchedTier;

            bool isWorkspaceShell = isWorkspaceMode && string.Equals(toolName, "run_command", StringComparison.OrdinalIgnoreCase);
            _isWorkspaceShell = isWorkspaceShell;
            bool showTierTrust = isWorkspaceShell && matchedTier != WorkspaceCommandTier.None;

            this.Text = "操作确认";
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.ClientSize = new Size(440, showTierTrust ? 344 : (isWorkspaceShell ? 324 : 304));
            this.BackColor = Palette.CanvasBg;
            this.ShowInTaskbar = false;

            var titleLabel = new CleanLabel();
            titleLabel.Text = isWorkspaceShell ? "工作区 Shell 命令确认" : "电脑操作权限确认";
            titleLabel.Font = UiFonts.Heading;
            titleLabel.ForeColor = Palette.Ink;
            titleLabel.Location = new Point(22, 16);
            titleLabel.Size = new Size(390, 24);
            this.Controls.Add(titleLabel);

            var toolNameLabel = new CleanLabel();
            toolNameLabel.Text = "工具: " + toolName + (isWorkspaceMode ? "（工作区内模式）" : "（完全权限模式）");
            toolNameLabel.Font = UiFonts.Small;
            toolNameLabel.ForeColor = Palette.Muted;
            toolNameLabel.Location = new Point(22, 44);
            toolNameLabel.Size = new Size(390, 20);
            this.Controls.Add(toolNameLabel);

            var detailPanel = new RoundPanel();
            detailPanel.Location = new Point(22, 70);
            detailPanel.Size = new Size(396, 126);
            detailPanel.Radius = 10;
            detailPanel.FillColor = Palette.FlatSurface;
            detailPanel.BorderColor = Palette.Border;
            detailPanel.TopHighlight = true;
            this.Controls.Add(detailPanel);

            var detailTextBox = new ReadOnlyTextBox();
            detailTextBox.Multiline = true;
            detailTextBox.ScrollBars = ScrollBars.Vertical;
            detailTextBox.BackColor = Palette.FlatSurface;
            detailTextBox.ForeColor = Palette.Ink;
            detailTextBox.Font = UiFonts.Code;
            detailTextBox.Text = argsDetail;
            detailTextBox.Location = new Point(12, 10);
            detailTextBox.Size = new Size(372, 106);
            detailPanel.Controls.Add(detailTextBox);

            _autoApproveCheck = new ModernCheckBox();
            _autoApproveCheck.Location = new Point(22, 210);
            _autoApproveCheck.Size = new Size(18, 18);

            if (isWorkspaceShell)
            {
                var warnLbl = new CleanLabel();
                warnLbl.Text = "提示：Shell 不受内核级路径隔离，请确认安全（JobObject 托管）";
                warnLbl.Font = UiFonts.Tiny;
                warnLbl.ForeColor = Palette.AmberText;
                warnLbl.Location = new Point(22, 204);
                warnLbl.Size = new Size(396, showTierTrust ? 20 : 36);
                this.Controls.Add(warnLbl);

                if (showTierTrust)
                {
                    _autoApproveCheck.Location = new Point(22, 234);
                    this.Controls.Add(_autoApproveCheck);
                    var tierLbl = new CleanLabel();
                    tierLbl.Text = (matchedTier == WorkspaceCommandTier.ReadOnlyInfo)
                        ? "本会话信任只读 git 命令（仅内存有效，重启自动关闭）"
                        : "本会话信任此类测试命令（会执行仓库代码，重启自动关闭）";
                    tierLbl.Font = UiFonts.Tiny;
                    tierLbl.ForeColor = Palette.Muted;
                    tierLbl.Cursor = Cursors.Hand;
                    tierLbl.Location = new Point(46, 233);
                    tierLbl.Size = new Size(372, 22);
                    tierLbl.Click += delegate { _autoApproveCheck.Checked = !_autoApproveCheck.Checked; };
                    this.Controls.Add(tierLbl);
                }
                else
                {
                    _autoApproveCheck.Visible = false;
                }
            }
            else if (!isWorkspaceMode)
            {
                this.Controls.Add(_autoApproveCheck);
                var autoLbl = new CleanLabel();
                autoLbl.Text = "本会话免确认自动执行（仅本次运行有效，重启自动关闭）";
                autoLbl.Font = UiFonts.Tiny;
                autoLbl.ForeColor = Palette.Muted;
                autoLbl.Cursor = Cursors.Hand;
                autoLbl.Location = new Point(46, 209);
                autoLbl.Size = new Size(368, 22);
                autoLbl.Click += delegate { _autoApproveCheck.Checked = !_autoApproveCheck.Checked; };
                this.Controls.Add(autoLbl);
            }
            else
            {
                _autoApproveCheck.Visible = false;
            }

            int btnY = showTierTrust ? 286 : (isWorkspaceShell ? 268 : 250);
            _btnReject = new PillButton();
            _btnReject.Text = "拒绝";
            _btnReject.Font = UiFonts.Small;
            _btnReject.Radius = 9;
            _btnReject.Location = new Point(226, btnY);
            _btnReject.Size = new Size(88, 34);
            _btnReject.FillColor = Palette.FlatSurface;
            _btnReject.HoverColor = Palette.SurfaceHover;
            _btnReject.PressColor = Palette.SurfaceActive;
            _btnReject.BorderColor = Palette.Border;
            _btnReject.TextColor = Palette.Ink;
            _btnReject.Click += new EventHandler(BtnReject_Click);
            this.Controls.Add(_btnReject);

            _btnAllow = new PillButton();
            _btnAllow.Text = "允许一次";
            _btnAllow.Font = UiFonts.SmallBold;
            _btnAllow.Radius = 9;
            _btnAllow.Location = new Point(324, btnY);
            _btnAllow.Size = new Size(94, 34);
            _btnAllow.FillColor = Palette.Primary;
            _btnAllow.HoverColor = Palette.PrimaryHover;
            _btnAllow.PressColor = Palette.PrimaryPress;
            _btnAllow.BorderColor = Color.Transparent;
            _btnAllow.TextColor = Palette.OnPrimary;
            _btnAllow.Click += new EventHandler(BtnAllow_Click);
            this.Controls.Add(_btnAllow);

            this.KeyPreview = true;
            this.KeyDown += new KeyEventHandler(ToolConfirmDialog_KeyDown);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyDwmCaption(Handle, Palette.CanvasBg, Palette.Ink, Palette.Border);
        }

        private void BtnReject_Click(object sender, EventArgs e)
        {
            this.Approved = false;
            this.AutoApproveSession = false;
            this.Close();
        }

        private void BtnAllow_Click(object sender, EventArgs e)
        {
            this.Approved = true;
            if (_isWorkspaceShell && _matchedTier != WorkspaceCommandTier.None)
            {
                this.TrustWorkspaceTierSession = _autoApproveCheck.Checked;
                this.AutoApproveSession = false;
            }
            else
            {
                this.AutoApproveSession = _autoApproveCheck.Checked;
                this.TrustWorkspaceTierSession = false;
            }
            this.Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _autoApproveCheck != null && _autoApproveCheck.Parent == null)
            {
                _autoApproveCheck.Dispose();
                _autoApproveCheck = null;
            }
            base.Dispose(disposing);
        }

        private void ToolConfirmDialog_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                this.Approved = false;
                this.AutoApproveSession = false;
                this.TrustWorkspaceTierSession = false;
                this.Close();
            }
            else if (e.KeyCode == Keys.Enter && _btnAllow != null && _btnAllow.Focused)
            {
                BtnAllow_Click(sender, EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }
    }
}