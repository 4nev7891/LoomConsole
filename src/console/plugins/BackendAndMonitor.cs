// Model-Agnostic Backend Registry + Incremental Job Cache + Flat 3-Level Workspace v7
// Hierarchy: Project [Agent badge + local date/time] -> Conversation -> Work Order.
// Target: .NET Framework 4.x / C# 5.0 compatible.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LoomC
{
    public static class AppPaths
    {
        public static string AppDir
        {
            get
            {
                try
                {
                    string loc = typeof(AppPaths).Assembly.Location;
                    if (!string.IsNullOrEmpty(loc))
                    {
                        string dir = Path.GetDirectoryName(loc);
                        if (!string.IsNullOrEmpty(dir)) return dir.TrimEnd('\\', '/');
                    }
                }
                catch { }
                string b = AppDomain.CurrentDomain.BaseDirectory;
                return string.IsNullOrEmpty(b) ? Environment.CurrentDirectory : b.TrimEnd('\\', '/');
            }
        }

        public static string WorkerDir
        {
            get
            {
                string[] candidates = new string[]
                {
                    Path.Combine(AppDir, "worker"),
                    Path.Combine(AppDir, "src", "worker"),
                    Path.GetFullPath(Path.Combine(AppDir, "..", "src", "worker")),
                    Path.GetFullPath(Path.Combine(AppDir, "..", "..", "src", "worker"))
                };
                for (int i = 0; i < candidates.Length; i++)
                {
                    if (File.Exists(Path.Combine(candidates[i], "worker_bus.py"))) return candidates[i];
                }
                return candidates[0];
            }
        }

        public static string DataDir
        {
            get
            {
                string envDir = Environment.GetEnvironmentVariable("LOOMC_DATA");
                if (string.IsNullOrEmpty(envDir) || envDir.Trim().Length == 0)
                    envDir = Environment.GetEnvironmentVariable("LOOM_CONSOLE_DATA");
                if (string.IsNullOrEmpty(envDir) || envDir.Trim().Length == 0)
                    envDir = Environment.GetEnvironmentVariable("LOCAL_AI_CONSOLE_DATA");
                if (!string.IsNullOrEmpty(envDir) && envDir.Trim().Length > 0)
                    return Path.GetFullPath(envDir.Trim());

                string portableFlag = Path.Combine(AppDir, "portable.flag");
                if (File.Exists(portableFlag))
                {
                    string cand = Path.Combine(AppDir, "data");
                    if (IsWritableDir(cand)) return cand;
                }

                string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(lad)) lad = AppDir;
                return Path.Combine(lad, "LoomC");
            }
        }

        private static bool IsWritableDir(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".wp_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(probe, "ok", Encoding.ASCII);
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        public static string BackendJsonPath { get { return Path.Combine(DataDir, "backend.json"); } }
        public static string PrefsPath { get { return Path.Combine(DataDir, "console_prefs.json"); } }
        public static string LiveDir { get { return Path.Combine(DataDir, "live"); } }
        public static string LiveJobsDir { get { return Path.Combine(DataDir, "live", "jobs"); } }
        public static string FocusSignalPath { get { return Path.Combine(DataDir, "live", "console_focus.json"); } }
        public static string HistoryDir { get { return Path.Combine(DataDir, "history"); } }
        public static string IconPath { get { return Path.Combine(AppDir, "loomc.ico"); } }

        public static void AtomicWriteText(string path, string content)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = full + ".tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                File.WriteAllText(tmp, content ?? "", new UTF8Encoding(false));
                int[] delays = new int[] { 15, 30, 50, 80, 120 };
                for (int i = 0; i <= delays.Length; i++)
                {
                    try
                    {
                        if (File.Exists(full)) File.Replace(tmp, full, null, true);
                        else File.Move(tmp, full);
                        return;
                    }
                    catch (IOException)
                    {
                        if (i >= delays.Length) throw;
                        System.Threading.Thread.Sleep(delays[i]);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        if (i >= delays.Length) throw;
                        System.Threading.Thread.Sleep(delays[i]);
                    }
                }
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        private static bool? _pythonAvailable;

        public static bool IsPythonAvailable()
        {
            if (_pythonAvailable.HasValue) return _pythonAvailable.Value;
            string exe, prefix;
            ResolvePythonCommand(out exe, out prefix);
            try
            {
                if (Path.IsPathRooted(exe) && !File.Exists(exe)) { _pythonAvailable = false; return false; }
                ProcessStartInfo psi = new ProcessStartInfo(exe, (prefix.Contains("-3") ? "-3 " : "") + "--version");
                psi.CreateNoWindow = true; psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                ManagedProcessResult mpr = ManagedProcessRunner.Run(psi, 3000, System.Threading.CancellationToken.None, 4096, 4096);
                if (!mpr.TimedOut && mpr.ExitCode == 0)
                {
                    _pythonAvailable = true;
                    return true;
                }
            }
            catch { }
            _pythonAvailable = false;
            return false;
        }

        public static void ResolvePythonCommand(out string exe, out string prefixArgs)
        {
            // Prefer py launcher if available and working
            string pyWin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "py.exe");
            if (File.Exists(pyWin))
            {
                exe = pyWin;
                prefixArgs = "-3 -X utf8";
                return;
            }
            // Check PATH for py or non-WindowsApps python
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = pathEnv.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string dir = parts[i].Trim().Trim('"');
                if (dir.Length == 0 || dir.ToLowerInvariant().Contains("windowsapps")) continue;
                try
                {
                    string candPy = Path.Combine(dir, "py.exe");
                    if (File.Exists(candPy)) { exe = candPy; prefixArgs = "-3 -X utf8"; return; }
                    string candPython = Path.Combine(dir, "python.exe");
                    if (File.Exists(candPython)) { exe = candPython; prefixArgs = "-X utf8"; return; }
                }
                catch { }
            }
            exe = "py";
            prefixArgs = "-3 -X utf8";
        }
    }

    public class BackendProfile
    {
        public string Id;
        public string DisplayName;
        public string Subtitle;
        public string Engine;
        public string BaseUrl;
        public string ModelAlias;
        public string ApiKey;
        public string ApiKeyFile;
        public string StartCmd;
        public string StopCmd;
        public string ConfigPath;
        public string ThemeColor;
        public bool SupportsReasoningEffort;

        public BackendProfile()
        {
            Id = "ollama";
            DisplayName = "Local AI";
            Subtitle = "OpenAI Compatible";
            Engine = "ollama";
            BaseUrl = "http://127.0.0.1:11434";
            ModelAlias = "auto";
            ApiKey = "";
            ApiKeyFile = "";
            StartCmd = "";
            StopCmd = "";
            ConfigPath = "";
            ThemeColor = "#18181B";
            SupportsReasoningEffort = false;
        }
    }

    public static class BackendRegistry
    {
        public static string RegistryPath { get { return AppPaths.BackendJsonPath; } }
        public static string DefaultLiveJobsDir { get { return AppPaths.LiveJobsDir; } }

        private static JavaScriptSerializer MakeJson()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 8 * 1024 * 1024;
            return js;
        }

        private static string Str(Dictionary<string, object> d, string k, string defVal)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return defVal;
            return d[k].ToString();
        }

        public static string GetLiveJobsDir()
        {
            try
            {
                if (!File.Exists(RegistryPath)) return DefaultLiveJobsDir;
                Dictionary<string, object> root = MakeJson().Deserialize<Dictionary<string, object>>(File.ReadAllText(RegistryPath, Encoding.UTF8));
                string dir = Str(root, "live_jobs_dir", DefaultLiveJobsDir);
                return string.IsNullOrEmpty(dir) ? DefaultLiveJobsDir : dir;
            }
            catch { return DefaultLiveJobsDir; }
        }

        public static List<BackendProfile> LoadAll(out string activeId)
        {
            activeId = "";
            List<BackendProfile> list = new List<BackendProfile>();
            try
            {
                if (!File.Exists(RegistryPath)) { list.Add(new BackendProfile()); activeId = list[0].Id; return list; }
                Dictionary<string, object> root = MakeJson().Deserialize<Dictionary<string, object>>(File.ReadAllText(RegistryPath, Encoding.UTF8));
                if (root == null) { list.Add(new BackendProfile()); activeId = list[0].Id; return list; }
                activeId = Str(root, "active", "");
                Dictionary<string, object> backends = root.ContainsKey("backends") ? root["backends"] as Dictionary<string, object> : null;
                if (backends != null)
                {
                    foreach (KeyValuePair<string, object> kv in backends)
                    {
                        Dictionary<string, object> b = kv.Value as Dictionary<string, object>;
                        if (b == null) continue;
                        BackendProfile p = new BackendProfile();
                        p.Id = kv.Key;
                        p.DisplayName = Str(b, "display_name", kv.Key);
                        p.Engine = Str(b, "engine", "openai");
                        p.Subtitle = Str(b, "subtitle", p.Engine);
                        p.BaseUrl = Str(b, "base_url", "http://127.0.0.1:11434").TrimEnd('/');
                        p.ModelAlias = Str(b, "model_alias", "auto");
                        p.ApiKey = Str(b, "api_key", "");
                        p.ApiKeyFile = Str(b, "api_key_file", "");
                        p.StartCmd = Str(b, "start_cmd", "");
                        p.StopCmd = Str(b, "stop_cmd", "");
                        p.ConfigPath = Str(b, "config_path", "");
                        p.ThemeColor = Str(b, "theme_color", "#18181B");
                        p.SupportsReasoningEffort = b.ContainsKey("supports_reasoning_effort") && b["supports_reasoning_effort"] is bool && (bool)b["supports_reasoning_effort"];
                        list.Add(p);
                    }
                }
            }
            catch { }
            if (list.Count == 0) { list.Add(new BackendProfile()); activeId = list[0].Id; }
            return list;
        }

        public static BackendProfile LoadActive()
        {
            string activeId;
            List<BackendProfile> all = LoadAll(out activeId);
            foreach (BackendProfile p in all) if (p.Id == activeId) return p;
            return all[0];
        }

        public static string ResolveApiKey(BackendProfile p)
        {
            string env = Environment.GetEnvironmentVariable("LOCAL_WORKER_API_KEY");
            if (!string.IsNullOrEmpty(env) && env.Trim().Length > 0) return env.Trim();
            if (p == null) return "";
            if (!string.IsNullOrEmpty(p.ApiKey) && p.ApiKey.Trim().Length > 0) return p.ApiKey.Trim();
            if (!string.IsNullOrEmpty(p.ApiKeyFile))
            {
                string kf = Path.IsPathRooted(p.ApiKeyFile) ? p.ApiKeyFile : Path.Combine(AppPaths.DataDir, p.ApiKeyFile);
                try { if (File.Exists(kf)) return File.ReadAllText(kf, Encoding.UTF8).Trim(); } catch { }
            }
            return "";
        }

        public static void SetActive(string backendId)
        {
            if (!File.Exists(RegistryPath)) return;
            JavaScriptSerializer js = MakeJson();
            Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(RegistryPath, Encoding.UTF8));
            if (root == null) return;
            root["active"] = backendId;
            AppPaths.AtomicWriteText(RegistryPath, js.Serialize(root));
        }

        public static void BootstrapIfMissing()
        {
            if (File.Exists(RegistryPath)) return;
            if (AppPaths.IsPythonAvailable())
            {
                try
                {
                    string pyExe, pyPrefix;
                    AppPaths.ResolvePythonCommand(out pyExe, out pyPrefix);
                    string script = Path.Combine(AppPaths.WorkerDir, "backend_discovery.py");
                    if (File.Exists(script))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(pyExe, pyPrefix + " \"" + script + "\" --backend-file \"" + RegistryPath + "\" bootstrap");
                        psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                        ManagedProcessRunner.Run(psi, 6000, System.Threading.CancellationToken.None, 8192, 8192);
                    }
                }
                catch { }
            }
            if (!File.Exists(RegistryPath)) NativeBootstrapBackends();
        }

        // Zero-Python pure .NET parallel probe for 7 common local AI engines on first launch
        private static void NativeBootstrapBackends()
        {
            try
            {
                string[][] known = new string[][]
                {
                    new string[] { "ollama",   "Ollama",           "http://127.0.0.1:11434", "/api/tags",  "0" },
                    new string[] { "lmstudio", "LM Studio",        "http://127.0.0.1:1234",  "/v1/models", "0" },
                    new string[] { "basalt",   "Basalt",           "http://127.0.0.1:8001",  "/v1/status", "1" },
                    new string[] { "llamacpp", "llama.cpp Server", "http://127.0.0.1:8080",  "/v1/models", "0" },
                    new string[] { "vllm",     "vLLM / SGLang",    "http://127.0.0.1:8000",  "/v1/models", "0" },
                    new string[] { "jan",      "Jan Local Server", "http://127.0.0.1:1337",  "/v1/models", "0" },
                    new string[] { "tabby",    "TabbyAPI",         "http://127.0.0.1:5000",  "/v1/models", "0" }
                };

                Dictionary<string, object> found = new Dictionary<string, object>();
                string firstId = "";
                object lockObj = new object();

                using (System.Threading.CancellationTokenSource cts = new System.Threading.CancellationTokenSource(1200))
                using (System.Net.Http.HttpClientHandler h = new System.Net.Http.HttpClientHandler())
                {
                    h.UseProxy = false; h.Proxy = null;
                    using (System.Net.Http.HttpClient hc = new System.Net.Http.HttpClient(h))
                    {
                        hc.Timeout = TimeSpan.FromMilliseconds(900);
                        System.Threading.Tasks.Task[] tasks = new System.Threading.Tasks.Task[known.Length];
                        for (int i = 0; i < known.Length; i++)
                        {
                            string[] spec = known[i];
                            tasks[i] = System.Threading.Tasks.Task.Run(delegate
                            {
                                try
                                {
                                    using (System.Net.Http.HttpResponseMessage r = hc.GetAsync(spec[2] + spec[3], cts.Token).GetAwaiter().GetResult())
                                    {
                                        int code = (int)r.StatusCode;
                                        if (code == 200 || code == 401 || code == 403)
                                        {
                                            Dictionary<string, object> entry = new Dictionary<string, object>();
                                            entry["display_name"] = spec[1];
                                            entry["subtitle"] = spec[0];
                                            entry["engine"] = spec[0];
                                            entry["base_url"] = spec[2];
                                            entry["model_alias"] = "auto";
                                            entry["supports_reasoning_effort"] = (spec[4] == "1");
                                            entry["default_temperature"] = 0.3;
                                            lock (lockObj)
                                            {
                                                found[spec[0]] = entry;
                                                if (string.IsNullOrEmpty(firstId)) firstId = spec[0];
                                            }
                                        }
                                    }
                                }
                                catch { }
                            });
                        }
                        try { System.Threading.Tasks.Task.WaitAll(tasks, 1600); } catch { }
                        try { cts.Cancel(); } catch { }
                        try { System.Threading.Tasks.Task.WaitAll(tasks, 400); } catch { }
                    }
                }

                Dictionary<string, object> foundSnapshot;
                string activeSnapshot;
                lock (lockObj)
                {
                    foundSnapshot = new Dictionary<string, object>(found);
                    activeSnapshot = firstId;
                }
                if (foundSnapshot.Count > 0)
                {
                    Dictionary<string, object> root = new Dictionary<string, object>();
                    root["version"] = 1;
                    root["active"] = activeSnapshot;
                    root["backends"] = foundSnapshot;
                    AppPaths.AtomicWriteText(RegistryPath, MakeJson().Serialize(root));
                }
            }
            catch { }
        }
    }

    public class JobStepInfo
    {
        public string Id;
        public string Label;
        public string Status;
        public string Detail;
    }

    public class JobSummary
    {
        public string JobId;
        public string FilePath;
        public string Caller;
        public string CallerDisplay;
        public string Project;
        public string ConversationId;
        public string ConversationTitle;
        public string Title;
        public string BackendId;
        public string Model;
        public string Stage;
        public string State;
        public string StatusBadge;
        public string VerifyResult;
        public string StartedAt;
        public string UpdatedAt;
        public DateTime LocalTime;
        public double ElapsedSec;
        public double Tps;
        public double Pps;
        public int PromptTokens;
        public int CompletionTokens;
        public int CachedTokens;
        public int ContextFileCount;

        public bool IsActive() { return State == "queued" || State == "running"; }
        public long TotalTokens { get { return (long)PromptTokens + (long)CompletionTokens; } }
    }

    public class AgentJobInfo
    {
        public string JobId;
        public string Caller;
        public string Project;
        public string ConversationId;
        public string ConversationTitle;
        public string Title;
        public string BackendId;
        public string Model;
        public string Stage;
        public string State;
        public string PromptPreview;
        public string Reasoning;
        public string Content;
        public string StatusBadge;
        public string Error;
        public string StartedAt;
        public string UpdatedAt;
        public string VerifyResult;
        public string VerifyNote;
        public double ElapsedSec;
        public double Tps;
        public double Pps;
        public int PromptTokens;
        public int CompletionTokens;
        public int CachedTokens;
        public List<string> ContextFiles;
        public List<JobStepInfo> Steps;

        public AgentJobInfo()
        {
            ContextFiles = new List<string>();
            Steps = new List<JobStepInfo>();
        }
        public bool IsActive() { return State == "queued" || State == "running"; }
    }

    public static class AgentJobStore
    {
        private class CacheEntry
        {
            public long LastWriteTicks;
            public long Length;
            public JobSummary Summary;
        }

        private static readonly object _cacheLock = new object();
        private static readonly Dictionary<string, CacheEntry> _cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private static JavaScriptSerializer MakeJson()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 16 * 1024 * 1024;
            return js;
        }

        private static string Str(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return "";
            return d[k].ToString();
        }

        private static double Num(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return 0;
            try { return Convert.ToDouble(d[k]); } catch { return 0; }
        }

        private static DateTime ParseLocalTime(string iso, DateTime fallbackLocal)
        {
            if (!string.IsNullOrEmpty(iso))
            {
                DateTime dt;
                if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt))
                {
                    if (dt.Kind == DateTimeKind.Utc) return dt.ToLocalTime();
                    return DateTime.SpecifyKind(dt, DateTimeKind.Local);
                }
            }
            return fallbackLocal;
        }

        private static string ReadSharedText(string path)
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
                catch { System.Threading.Thread.Sleep(15); }
            }
            return null;
        }

        public static string FormatCallerDisplay(string caller)
        {
            string k = (caller ?? "manual").Trim().ToLowerInvariant();
            if (k == "antigravity" || k == "agy") return "Antigravity";
            if (k == "codex") return "Codex";
            if (k == "dsh") return "DSH";
            if (k == "claude" || k == "claude-code") return "Claude";
            if (k == "mcp") return "MCP";
            if (k == "manual") return "手动";
            if (k.Length == 0) return "未知";
            return caller.Trim();
        }

        public static string InferProject(string explicitProj, string title, IList contextFiles)
        {
            if (!string.IsNullOrEmpty(explicitProj) && explicitProj.Trim().Length > 0)
                return explicitProj.Trim();
            return "通用项目";
        }

        private static JobSummary ParseSummary(string path, DateTime fileLocalMtime)
        {
            string raw = ReadSharedText(path);
            if (string.IsNullOrEmpty(raw)) return null;
            try
            {
                Dictionary<string, object> d = MakeJson().Deserialize<Dictionary<string, object>>(raw);
                if (d == null || !d.ContainsKey("job_id")) return null;
                JobSummary s = new JobSummary();
                s.FilePath = path;
                s.JobId = Str(d, "job_id");
                s.Caller = Str(d, "caller");
                if (string.IsNullOrEmpty(s.Caller)) s.Caller = "manual";
                s.CallerDisplay = FormatCallerDisplay(s.Caller);
                s.Title = Str(d, "title");
                if (string.IsNullOrEmpty(s.Title)) s.Title = s.JobId;
                IList cfiles = d.ContainsKey("context_files") ? d["context_files"] as IList : null;
                s.ContextFileCount = cfiles != null ? cfiles.Count : 0;
                s.Project = InferProject(Str(d, "project"), s.Title, cfiles);
                s.ConversationId = Str(d, "conversation_id");
                s.ConversationTitle = Str(d, "conversation_title");
                s.BackendId = Str(d, "backend_id");
                s.Model = Str(d, "model");
                s.Stage = Str(d, "stage");
                s.State = Str(d, "state");
                s.StatusBadge = Str(d, "status_badge");
                s.StartedAt = Str(d, "started_at");
                s.UpdatedAt = Str(d, "updated_at");
                s.LocalTime = ParseLocalTime(!string.IsNullOrEmpty(s.UpdatedAt) ? s.UpdatedAt : s.StartedAt, fileLocalMtime);

                Dictionary<string, object> m = d.ContainsKey("metrics") ? d["metrics"] as Dictionary<string, object> : null;
                if (m != null)
                {
                    s.ElapsedSec = Num(m, "elapsed_sec");
                    s.Tps = Num(m, "predicted_per_second");
                    s.Pps = Num(m, "prompt_per_second");
                    s.PromptTokens = (int)Num(m, "prompt_tokens");
                    s.CompletionTokens = (int)Num(m, "completion_tokens");
                    s.CachedTokens = (int)Num(m, "cached_tokens");
                }
                Dictionary<string, object> v = d.ContainsKey("verify") ? d["verify"] as Dictionary<string, object> : null;
                if (v != null) s.VerifyResult = Str(v, "result");
                return s;
            }
            catch { return null; }
        }

        public static List<JobSummary> RefreshSummaries(string liveDir, out bool changed)
        {
            changed = false;
            List<JobSummary> res = new List<JobSummary>();
            if (string.IsNullOrEmpty(liveDir) || !Directory.Exists(liveDir))
            {
                lock (_cacheLock) { if (_cache.Count > 0) { _cache.Clear(); changed = true; } }
                return res;
            }

            string[] files = Directory.GetFiles(liveDir, "*.json");
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            lock (_cacheLock)
            {
                for (int i = 0; i < files.Length; i++)
                {
                    string fp = files[i];
                    if (Path.GetFileName(fp).Contains(".tmp.")) continue;
                    try
                    {
                        FileInfo fi = new FileInfo(fp);
                        if (!fi.Exists) continue;
                        long ticks = fi.LastWriteTimeUtc.Ticks;
                        long len = fi.Length;
                        seen.Add(fp);

                        CacheEntry ce;
                        if (_cache.TryGetValue(fp, out ce) && ce.LastWriteTicks == ticks && ce.Length == len && ce.Summary != null)
                        {
                            res.Add(ce.Summary);
                            continue;
                        }

                        JobSummary parsed = ParseSummary(fp, fi.LastWriteTime);
                        if (parsed != null)
                        {
                            _cache[fp] = new CacheEntry { LastWriteTicks = ticks, Length = len, Summary = parsed };
                            res.Add(parsed);
                            changed = true;
                        }
                    }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                }

                List<string> stale = new List<string>();
                foreach (string k in _cache.Keys) if (!seen.Contains(k)) stale.Add(k);
                foreach (string k in stale) { _cache.Remove(k); changed = true; }
            }

            res.Sort(delegate(JobSummary a, JobSummary b)
            {
                return b.LocalTime.CompareTo(a.LocalTime);
            });
            return res;
        }

        public static AgentJobInfo LoadFullJob(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return ParseJobFile(path);
        }

        public static AgentJobInfo ParseJobFile(string path)
        {
            string raw = ReadSharedText(path);
            if (string.IsNullOrEmpty(raw)) return null;
            try
            {
                Dictionary<string, object> d = MakeJson().Deserialize<Dictionary<string, object>>(raw);
                if (d == null || !d.ContainsKey("job_id")) return null;
                AgentJobInfo j = new AgentJobInfo();
                j.JobId = Str(d, "job_id");
                j.Caller = Str(d, "caller"); if (string.IsNullOrEmpty(j.Caller)) j.Caller = "manual";
                j.Title = Str(d, "title"); if (string.IsNullOrEmpty(j.Title)) j.Title = j.JobId;
                IList cfiles = d.ContainsKey("context_files") ? d["context_files"] as IList : null;
                if (cfiles != null) foreach (object cf in cfiles) if (cf != null) j.ContextFiles.Add(cf.ToString());
                j.Project = InferProject(Str(d, "project"), j.Title, cfiles);
                j.ConversationId = Str(d, "conversation_id");
                j.ConversationTitle = Str(d, "conversation_title");
                j.BackendId = Str(d, "backend_id");
                j.Model = Str(d, "model");
                j.Stage = Str(d, "stage");
                j.State = Str(d, "state");
                j.PromptPreview = Str(d, "prompt_preview");
                j.Reasoning = Str(d, "reasoning");
                j.Content = Str(d, "content");
                j.StatusBadge = Str(d, "status_badge");
                j.Error = Str(d, "error");
                j.StartedAt = Str(d, "started_at");
                j.UpdatedAt = Str(d, "updated_at");

                IList steps = d.ContainsKey("steps") ? d["steps"] as IList : null;
                if (steps != null)
                {
                    foreach (object st in steps)
                    {
                        Dictionary<string, object> sd = st as Dictionary<string, object>;
                        if (sd == null) continue;
                        j.Steps.Add(new JobStepInfo
                        {
                            Id = Str(sd, "id"), Label = Str(sd, "label"),
                            Status = Str(sd, "status"), Detail = Str(sd, "detail")
                        });
                    }
                }
                Dictionary<string, object> m = d.ContainsKey("metrics") ? d["metrics"] as Dictionary<string, object> : null;
                if (m != null)
                {
                    j.ElapsedSec = Num(m, "elapsed_sec");
                    j.Tps = Num(m, "predicted_per_second");
                    j.Pps = Num(m, "prompt_per_second");
                    j.PromptTokens = (int)Num(m, "prompt_tokens");
                    j.CompletionTokens = (int)Num(m, "completion_tokens");
                    j.CachedTokens = (int)Num(m, "cached_tokens");
                }
                Dictionary<string, object> v = d.ContainsKey("verify") ? d["verify"] as Dictionary<string, object> : null;
                if (v != null) { j.VerifyResult = Str(v, "result"); j.VerifyNote = Str(v, "note"); }
                return j;
            }
            catch { return null; }
        }

        public static void RequestCancel(string liveDir, string jobId)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(jobId)) return;
                string safeId = jobId.Trim();
                if (safeId.Contains("..") || safeId.IndexOfAny(new char[] { '\\', '/', ':' }) >= 0 || Path.GetFileName(safeId) != safeId)
                    return;
                Directory.CreateDirectory(liveDir);
                File.WriteAllText(Path.Combine(liveDir, safeId + ".cancel"), "cancel\n", Encoding.ASCII);
            }
            catch { }
        }
    }

    // ---- 3-Level Hierarchy with Local Date/Time: Project [Agent Badge] -> Conversation -> Work Order ----
    public class ProjectGroupNode
    {
        public string Id;
        public string ProjectName;
        public string CallerKey;
        public string CallerDisplay;
        public List<ConversationGroupNode> Conversations;
        public int TotalJobs;
        public int ActiveJobs;
        public int PassJobs;
        public long PromptTokens;
        public long CompletionTokens;
        public long CachedTokens;
        public DateTime LatestLocalTime;

        public long TotalTokens { get { return PromptTokens + CompletionTokens; } }
        public string ShortDateTime
        {
            get
            {
                if (LatestLocalTime == DateTime.MinValue) return "";
                return LatestLocalTime.Year == DateTime.Now.Year
                    ? LatestLocalTime.ToString("MM-dd HH:mm")
                    : LatestLocalTime.ToString("yyyy-MM-dd HH:mm");
            }
        }
        public string FullDateTime
        {
            get
            {
                return LatestLocalTime == DateTime.MinValue ? "" : LatestLocalTime.ToString("yyyy-MM-dd HH:mm");
            }
        }

        public ProjectGroupNode() { Conversations = new List<ConversationGroupNode>(); LatestLocalTime = DateTime.MinValue; }
    }

    public class ConversationGroupNode
    {
        public string Id;
        public ProjectGroupNode Project;
        public string ConversationId;
        public string Title;
        public List<JobSummary> Jobs;
        public double TotalDurationSec;
        public int ActiveJobs;
        public int PassJobs;
        public long PromptTokens;
        public long CompletionTokens;
        public long CachedTokens;
        public DateTime LatestLocalTime;

        public long TotalTokens { get { return PromptTokens + CompletionTokens; } }
        public string ShortDateTime { get { return LatestLocalTime == DateTime.MinValue ? "" : LatestLocalTime.ToString("MM-dd HH:mm"); } }
        public string FullDateTime { get { return LatestLocalTime == DateTime.MinValue ? "" : LatestLocalTime.ToString("yyyy-MM-dd HH:mm"); } }

        public ConversationGroupNode() { Jobs = new List<JobSummary>(); LatestLocalTime = DateTime.MinValue; }
    }

    public static class JobHierarchyBuilder
    {
        private static string TrimShort(string s, int maxLen)
        {
            string t = (s ?? "").Trim();
            return t.Length > maxLen ? t.Substring(0, maxLen) + "…" : t;
        }

        public static List<ProjectGroupNode> BuildProjects(List<JobSummary> summaries)
        {
            List<ProjectGroupNode> projects = new List<ProjectGroupNode>();
            if (summaries == null || summaries.Count == 0) return projects;

            Dictionary<string, List<JobSummary>> byProj = new Dictionary<string, List<JobSummary>>(StringComparer.OrdinalIgnoreCase);
            foreach (JobSummary j in summaries)
            {
                if (j == null) continue;
                string ck = (j.Caller ?? "manual").Trim().ToLowerInvariant();
                string pn = string.IsNullOrEmpty(j.Project) ? "通用项目" : j.Project.Trim();
                string key = ck + "||" + pn;
                List<JobSummary> bucket;
                if (!byProj.TryGetValue(key, out bucket)) { bucket = new List<JobSummary>(); byProj[key] = bucket; }
                bucket.Add(j);
            }

            foreach (KeyValuePair<string, List<JobSummary>> kv in byProj)
            {
                List<JobSummary> list = kv.Value;
                list.Sort(delegate(JobSummary a, JobSummary b) { return a.LocalTime.CompareTo(b.LocalTime); });

                JobSummary first = list[0];
                ProjectGroupNode proj = new ProjectGroupNode();
                proj.CallerKey = (first.Caller ?? "manual").Trim().ToLowerInvariant();
                proj.CallerDisplay = first.CallerDisplay;
                proj.ProjectName = string.IsNullOrEmpty(first.Project) ? "通用项目" : first.Project.Trim();
                proj.Id = "proj:" + proj.CallerKey + ":" + proj.ProjectName;

                Dictionary<string, List<JobSummary>> explicitConvs = new Dictionary<string, List<JobSummary>>(StringComparer.OrdinalIgnoreCase);
                List<JobSummary> legacy = new List<JobSummary>();
                foreach (JobSummary j in list)
                {
                    if (!string.IsNullOrEmpty(j.ConversationId))
                    {
                        List<JobSummary> cb;
                        if (!explicitConvs.TryGetValue(j.ConversationId, out cb)) { cb = new List<JobSummary>(); explicitConvs[j.ConversationId] = cb; }
                        cb.Add(j);
                    }
                    else legacy.Add(j);
                }

                foreach (KeyValuePair<string, List<JobSummary>> ekv in explicitConvs)
                    proj.Conversations.Add(MakeConversationNode(proj, ekv.Key, ekv.Value));

                List<JobSummary> curCluster = new List<JobSummary>();
                DateTime prevDt = DateTime.MinValue;
                int clusterIdx = 0;
                foreach (JobSummary j in legacy)
                {
                    bool newCluster = (curCluster.Count == 0) ||
                        (prevDt != DateTime.MinValue && j.LocalTime != DateTime.MinValue && (j.LocalTime - prevDt).TotalMinutes > 30.0);
                    if (newCluster && curCluster.Count > 0)
                    {
                        clusterIdx++;
                        proj.Conversations.Add(MakeConversationNode(proj, "auto-" + clusterIdx + "-" + curCluster[0].StartedAt, curCluster));
                        curCluster = new List<JobSummary>();
                    }
                    curCluster.Add(j);
                    prevDt = j.LocalTime;
                }
                if (curCluster.Count > 0)
                {
                    clusterIdx++;
                    proj.Conversations.Add(MakeConversationNode(proj, "auto-" + clusterIdx + "-" + curCluster[0].StartedAt, curCluster));
                }

                proj.Conversations.Sort(delegate(ConversationGroupNode a, ConversationGroupNode b) { return b.LatestLocalTime.CompareTo(a.LatestLocalTime); });

                foreach (ConversationGroupNode c in proj.Conversations)
                {
                    proj.TotalJobs += c.Jobs.Count;
                    proj.ActiveJobs += c.ActiveJobs;
                    proj.PassJobs += c.PassJobs;
                    proj.PromptTokens += c.PromptTokens;
                    proj.CompletionTokens += c.CompletionTokens;
                    proj.CachedTokens += c.CachedTokens;
                    if (c.LatestLocalTime > proj.LatestLocalTime) proj.LatestLocalTime = c.LatestLocalTime;
                }
                projects.Add(proj);
            }

            projects.Sort(delegate(ProjectGroupNode a, ProjectGroupNode b) { return b.LatestLocalTime.CompareTo(a.LatestLocalTime); });
            return projects;
        }

        private static ConversationGroupNode MakeConversationNode(ProjectGroupNode proj, string convId, List<JobSummary> jobs)
        {
            ConversationGroupNode conv = new ConversationGroupNode();
            conv.Project = proj;
            conv.ConversationId = convId;
            conv.Id = "conv:" + proj.Id + ":" + convId;
            conv.Jobs = new List<JobSummary>(jobs);

            JobSummary first = jobs[0];
            string explicitTitle = "";
            foreach (JobSummary j in jobs) if (!string.IsNullOrEmpty(j.ConversationTitle)) { explicitTitle = j.ConversationTitle; break; }
            string shortTime = first.LocalTime != DateTime.MinValue ? first.LocalTime.ToString("MM-dd HH:mm") : "";
            conv.Title = !string.IsNullOrEmpty(explicitTitle)
                ? explicitTitle
                : (string.IsNullOrEmpty(shortTime) ? TrimShort(first.Title, 18) : (shortTime + " · " + TrimShort(first.Title, 12)));

            foreach (JobSummary j in jobs)
            {
                conv.TotalDurationSec += Math.Max(0, j.ElapsedSec);
                conv.PromptTokens += Math.Max(0, j.PromptTokens);
                conv.CompletionTokens += Math.Max(0, j.CompletionTokens);
                conv.CachedTokens += Math.Max(0, j.CachedTokens);
                if (j.IsActive()) conv.ActiveJobs++;
                if (j.VerifyResult == "pass" || j.State == "done") conv.PassJobs++;
                if (j.LocalTime > conv.LatestLocalTime) conv.LatestLocalTime = j.LocalTime;
            }
            return conv;
        }
    }

    // Ultra-flat step pipeline strip (soft fills, minimal hairline connectors)
    class StepPipelineStrip : Control
    {
        private List<JobStepInfo> _steps = new List<JobStepInfo>();

        public StepPipelineStrip()
        {
            Size = new Size(640, 28);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetSteps(List<JobStepInfo> steps) { _steps = steps ?? new List<JobStepInfo>(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));
            if (_steps.Count == 0) return;

            int n = _steps.Count;
            float gap = 12f;
            float availW = Math.Max(120f, Width - gap * (n - 1) - 2f);
            float[] chipWs = new float[n];
            string[] texts = new string[n];
            float totalWant = 0f;
            for (int i = 0; i < n; i++)
            {
                JobStepInfo st = _steps[i];
                texts[i] = string.IsNullOrEmpty(st.Detail) ? st.Label : (st.Label + " · " + st.Detail);
                chipWs[i] = Math.Max(68f, UiText.MeasureWidth(g, texts[i], UiFonts.Tiny) + 26f);
                totalWant += chipWs[i];
            }
            if (totalWant > availW)
            {
                float scale = availW / totalWant;
                for (int i = 0; i < n; i++)
                    chipWs[i] = Math.Max(Math.Max(60f, UiText.MeasureWidth(g, _steps[i].Label, UiFonts.Tiny) + 24f), chipWs[i] * scale);
                float sum = 0f; for (int i = 0; i < n; i++) sum += chipWs[i];
                if (sum > availW) { float s2 = availW / sum; for (int i = 0; i < n; i++) chipWs[i] *= s2; }
            }

            float x = 0f, cy = Height / 2f;
            for (int i = 0; i < n; i++)
            {
                JobStepInfo st = _steps[i];
                float chipW = chipWs[i];
                bool isDone = st.Status == "done", isRun = st.Status == "in_progress", isFail = st.Status == "failed";

                RectangleF chip = new RectangleF(x, cy - 11.5f, chipW, 23f);
                using (GraphicsPath cp = Gfx.RoundRect(chip, 11.5f))
                {
                    using (SolidBrush cb = new SolidBrush(isDone || isRun ? Palette.Surface : Palette.FlatSurface))
                        g.FillPath(cb, cp);
                    if (isRun) using (Pen pen = new Pen(Palette.BorderFocus, 1f)) g.DrawPath(pen, cp);
                }

                RectangleF iconR = new RectangleF(chip.X + 7f, cy - 5.5f, 11f, 11f);
                if (isDone)
                {
                    using (SolidBrush db = new SolidBrush(Palette.Primary)) g.FillEllipse(db, iconR);
                    UiIcons.Draw(g, UiIcon.Check, new RectangleF(iconR.X + 1.8f, iconR.Y + 1.8f, 7.4f, 7.4f), Palette.OnPrimary);
                }
                else if (isRun) UiIcons.Draw(g, UiIcon.Dot, new RectangleF(iconR.X + 1.5f, iconR.Y + 1.5f, 8f, 8f), Palette.AmberDot);
                else if (isFail) UiIcons.Draw(g, UiIcon.Dot, new RectangleF(iconR.X + 1.5f, iconR.Y + 1.5f, 8f, 8f), Palette.RedDot);
                else UiIcons.Draw(g, UiIcon.RingDot, new RectangleF(iconR.X + 1f, iconR.Y + 1f, 9f, 9f), Palette.BorderStrong);

                Color tc = (isDone || isRun) ? Palette.Ink : (isFail ? Palette.RedText : Palette.Muted);
                UiText.Draw(g, texts[i], isRun ? UiFonts.TinyBold : UiFonts.Tiny,
                    new RectangleF(chip.X + 22f, chip.Y, Math.Max(8, chipW - 28f), chip.Height),
                    tc, StringAlignment.Near, StringAlignment.Center, true);

                x += chipW;
                if (i < n - 1)
                {
                    using (Pen lp = new Pen(Palette.Border, 1f)) g.DrawLine(lp, x + 2f, cy, x + gap - 2f, cy);
                    x += gap;
                }
            }
        }
    }

    // Flat hairline-divided list (Linear/Notion style: ZERO per-row borders + kinetic smooth scroll)
    class WorkspaceRowItem
    {
        public UiIcon Icon;
        public Color DotColor;
        public string Title;
        public string Subtitle;
        public string RightText;
        public object Tag;
    }

    class WorkspaceCardList : Control
    {
        private List<WorkspaceRowItem> _rows = new List<WorkspaceRowItem>();
        private int _hoverIdx = -1;
        private float _scrollY = 0f;
        private float _targetScrollY = 0f;
        public int RowHeight { get; set; }
        public event Action<WorkspaceRowItem> RowClicked;

        public WorkspaceCardList()
        {
            RowHeight = 56;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetRows(List<WorkspaceRowItem> rows)
        {
            _rows = rows ?? new List<WorkspaceRowItem>();
            float max = MaxScroll();
            if (_targetScrollY > max) _targetScrollY = max;
            if (_scrollY > max) _scrollY = max;
            if (_hoverIdx >= _rows.Count) _hoverIdx = -1;
            Invalidate();
        }

        public void ScrollByWheel(int delta)
        {
            float max = MaxScroll();
            if (max > 0f)
            {
                _targetScrollY = Math.Max(0f, Math.Min(max, _targetScrollY - (delta / 120f) * RowHeight * 1.6f));
                StartScroll();
            }
        }

        private float MaxScroll() { return Math.Max(0f, _rows.Count * RowHeight - Height); }

        private void StartScroll()
        {
            AnimClock.RunContinuous(this, delegate
            {
                if (IsDisposed) return false;
                float diff = _targetScrollY - _scrollY;
                if (Math.Abs(diff) < 0.6f) { _scrollY = _targetScrollY; Invalidate(); return false; }
                _scrollY += diff * 0.28f; Invalidate(); return true;
            });
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            float max = MaxScroll();
            if (max > 0f)
            {
                _targetScrollY = Math.Max(0f, Math.Min(max, _targetScrollY - (e.Delta / 120f) * RowHeight * 1.6f));
                StartScroll();
            }
            base.OnMouseWheel(e);
        }

        private int HitTest(int y)
        {
            int idx = (int)(y + _scrollY) / RowHeight;
            return (idx >= 0 && idx < _rows.Count) ? idx : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitTest(e.Y);
            if (_hoverIdx != idx) { _hoverIdx = idx; Invalidate(); }
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { if (_hoverIdx != -1) { _hoverIdx = -1; Invalidate(); } base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTest(e.Y);
            if (idx >= 0) { Action<WorkspaceRowItem> h = RowClicked; if (h != null) h(_rows[idx]); }
            base.OnMouseDown(e);
        }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.CanvasBg);

            if (_rows.Count == 0)
            {
                UiText.Draw(g, "暂无记录", UiFonts.Small, new RectangleF(0, 20, Width, 30), Palette.Subtle, StringAlignment.Center, StringAlignment.Center, false);
                return;
            }

            bool hasScroll = MaxScroll() > 0f;
            float rw = hasScroll ? Width - 10f : Width;
            int first = Math.Max(0, (int)_scrollY / RowHeight);
            int last = Math.Min(_rows.Count - 1, ((int)_scrollY + Height) / RowHeight + 1);

            for (int i = first; i <= last; i++)
            {
                WorkspaceRowItem row = _rows[i];
                float ry = i * RowHeight - _scrollY;
                bool hov = (i == _hoverIdx);
                RectangleF rect = new RectangleF(0f, ry, rw, RowHeight);

                if (hov)
                {
                    using (GraphicsPath hp = Gfx.RoundRect(new RectangleF(rect.X, rect.Y + 2f, rect.Width, rect.Height - 4f), 9f))
                    using (SolidBrush hb = new SolidBrush(Palette.RowHover))
                        g.FillPath(hb, hp);
                }

                float lx = 10f;
                if (!row.DotColor.IsEmpty)
                {
                    UiIcons.Draw(g, UiIcon.Dot, new RectangleF(lx, rect.Y + (rect.Height - 7f) / 2f, 7f, 7f), row.DotColor);
                    lx += 18f;
                }
                else if (row.Icon != UiIcon.None)
                {
                    UiIcons.Draw(g, row.Icon, new RectangleF(lx, rect.Y + (rect.Height - 14f) / 2f, 14f, 14f), Palette.Muted);
                    lx += 24f;
                }

                float rightW = 0f;
                if (!string.IsNullOrEmpty(row.RightText))
                {
                    rightW = UiText.MeasureWidth(g, row.RightText, UiFonts.MonoSmall) + 8f;
                    UiText.Draw(g, row.RightText, UiFonts.MonoSmall, new RectangleF(rect.Right - 26f - rightW, rect.Y, rightW, rect.Height),
                        Palette.Muted, StringAlignment.Far, StringAlignment.Center, false);
                }
                UiIcons.Draw(g, UiIcon.ChevronRight, new RectangleF(rect.Right - 20f, rect.Y + (rect.Height - 12f) / 2f, 12f, 12f),
                    hov ? Palette.Muted : Palette.BorderStrong);

                float textW = Math.Max(40f, rect.Right - lx - rightW - 34f);
                if (!string.IsNullOrEmpty(row.Subtitle))
                {
                    UiText.Draw(g, row.Title, UiFonts.SmallBold, new RectangleF(lx, rect.Y + 9f, textW, 20f),
                        Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);
                    UiText.Draw(g, row.Subtitle, UiFonts.Tiny, new RectangleF(lx, rect.Y + 29f, textW, 17f),
                        Palette.Muted, StringAlignment.Near, StringAlignment.Center, true);
                }
                else
                {
                    UiText.Draw(g, row.Title, UiFonts.SmallBold, new RectangleF(lx, rect.Y, textW, rect.Height),
                        Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);
                }

                if (i < _rows.Count - 1)
                {
                    using (Pen dp = new Pen(Palette.BorderSubtle, 1f))
                        g.DrawLine(dp, 10f, rect.Bottom - 0.5f, rect.Right - 10f, rect.Bottom - 0.5f);
                }
            }

            if (hasScroll)
            {
                float total = _rows.Count * RowHeight;
                float trackH = Height - 8f;
                float thumbH = Math.Max(24f, trackH * (Height / total));
                float ratio = _scrollY / MaxScroll();
                RectangleF th = new RectangleF(Width - 4.5f, 4f + (trackH - thumbH) * ratio, 3.5f, thumbH);
                using (GraphicsPath tp = Gfx.RoundRect(th, 2f))
                using (SolidBrush tb = new SolidBrush(Palette.BorderStrong))
                    g.FillPath(tb, tp);
            }
        }
    }

    // Flat L3 Work Order Detail Panel (zero outer gray box!)
    class AgentJobViewPanel : Panel
    {
        private Panel _headerArea;
        private CapsuleBadge _callerPill;
        private CleanLabel _lblTitle;
        private CleanLabel _lblSub;
        private CleanLabel _lblState;
        private PillButton _btnCancel;
        private IconButton _btnCopy;
        private IconButton _btnExport;
        private IconButton _btnDelete;
        private StepPipelineStrip _stepStrip;
        private CleanLabel _lblPromptPreview;
        private PillButton _btnThinkToggle;
        private RoundPanel _thinkCard;
        private SeamlessRichTextHost _thinkHost;
        private RichTextBox _thinkBox;
        private SeamlessRichTextHost _outputHost;
        private RichTextBox _outputBox;
        private Panel _footerBar;
        private CleanLabel _lblFooter;
        private UsagePill _usagePill;
        private bool _showUsage = true;

        private string _liveDir;
        private AgentJobInfo _job;
        private bool _thinkOpen = false;
        private string _lastRenderSig = "";
        private System.Windows.Forms.Timer _copyResetTimer;
        private System.Windows.Forms.Timer _exportResetTimer;

        public event Action<AgentJobInfo> ExportRequested;
        public event Action<AgentJobInfo> DeleteRequested;

        public AgentJobViewPanel(string liveDir)
        {
            _liveDir = liveDir;
            Dock = DockStyle.Fill;
            BackColor = Palette.CanvasBg;

            _headerArea = new Panel();
            _headerArea.Dock = DockStyle.Top;
            _headerArea.Height = 122;
            _headerArea.BackColor = Palette.CanvasBg;
            _headerArea.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Palette.BorderSubtle, 1f))
                    e.Graphics.DrawLine(p, 0, _headerArea.Height - 1, _headerArea.Width, _headerArea.Height - 1);
            };
            Controls.Add(_headerArea);

            _callerPill = new CapsuleBadge();
            _callerPill.Font = UiFonts.TinyBold;
            _callerPill.FillColor = Palette.Surface;
            _callerPill.TextColor = Palette.InkBody;
            _callerPill.Location = new Point(0, 12);
            _callerPill.Size = new Size(78, 20);
            _headerArea.Controls.Add(_callerPill);

            _lblTitle = new CleanLabel();
            _lblTitle.Font = UiFonts.Title;
            _lblTitle.ForeColor = Palette.Ink;
            _lblTitle.Location = new Point(86, 10);
            _lblTitle.Size = new Size(420, 24);
            _headerArea.Controls.Add(_lblTitle);

            _lblState = new CleanLabel();
            _lblState.Font = UiFonts.Tiny;
            _lblState.ForeColor = Palette.Ink;
            _lblState.IconSize = 10;
            _lblState.IconGap = 5;
            _lblState.Size = new Size(64, 22);
            _lblState.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _headerArea.Controls.Add(_lblState);

            _btnCancel = new PillButton();
            _btnCancel.Text = "中止";
            _btnCancel.Font = UiFonts.Tiny;
            _btnCancel.Radius = 7;
            _btnCancel.FillColor = Palette.RedFill;
            _btnCancel.HoverColor = Palette.RedHover;
            _btnCancel.BorderColor = Palette.RedBorder;
            _btnCancel.TextColor = Palette.RedText;
            _btnCancel.Size = new Size(50, 24);
            _btnCancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCancel.Visible = false;
            _btnCancel.Click += delegate
            {
                if (_job != null && _job.IsActive()) { AgentJobStore.RequestCancel(_liveDir, _job.JobId); _lblFooter.Text = "已发送中止信号"; }
            };
            _headerArea.Controls.Add(_btnCancel);

            _btnCopy = new IconButton(UiIcon.Copy, 26);
            _btnCopy.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCopy.Click += delegate
            {
                if (_job != null && !string.IsNullOrEmpty(_job.Content))
                {
                    try { Clipboard.SetText(_job.Content); } catch { return; }
                    _btnCopy.LeftIcon = UiIcon.Check; _btnCopy.IconColor = Palette.Ink; _btnCopy.Invalidate();
                    _copyResetTimer.Stop(); _copyResetTimer.Start();
                }
            };
            _headerArea.Controls.Add(_btnCopy);

            _copyResetTimer = new System.Windows.Forms.Timer();
            _copyResetTimer.Interval = 1200;
            _copyResetTimer.Tick += delegate { _copyResetTimer.Stop(); _btnCopy.LeftIcon = UiIcon.Copy; _btnCopy.IconColor = Palette.Muted; _btnCopy.Invalidate(); };

            _btnExport = new IconButton(UiIcon.FileTask, 26);
            _btnExport.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnExport.Click += delegate
            {
                if (_job != null)
                {
                    Action<AgentJobInfo> h = ExportRequested;
                    if (h != null) h(_job);
                    _btnExport.LeftIcon = UiIcon.Check; _btnExport.IconColor = Palette.Ink; _btnExport.Invalidate();
                    _exportResetTimer.Stop(); _exportResetTimer.Start();
                }
            };
            _headerArea.Controls.Add(_btnExport);

            _exportResetTimer = new System.Windows.Forms.Timer();
            _exportResetTimer.Interval = 1200;
            _exportResetTimer.Tick += delegate { _exportResetTimer.Stop(); _btnExport.LeftIcon = UiIcon.FileTask; _btnExport.IconColor = Palette.Muted; _btnExport.Invalidate(); };

            _btnDelete = new IconButton(UiIcon.Trash, 26);
            _btnDelete.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnDelete.HoverColor = Palette.RedFill;
            _btnDelete.PressColor = Palette.RedHover;
            _btnDelete.Visible = false;
            _btnDelete.Click += delegate
            {
                if (_job != null && !_job.IsActive())
                {
                    Action<AgentJobInfo> h = DeleteRequested;
                    if (h != null) h(_job);
                }
            };
            _headerArea.Controls.Add(_btnDelete);

            _lblSub = new CleanLabel();
            _lblSub.Font = UiFonts.Tiny;
            _lblSub.ForeColor = Palette.Muted;
            _lblSub.Location = new Point(0, 38);
            _lblSub.Size = new Size(700, 18);
            _lblSub.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _headerArea.Controls.Add(_lblSub);

            _stepStrip = new StepPipelineStrip();
            _stepStrip.Location = new Point(0, 62);
            _stepStrip.Size = new Size(700, 28);
            _stepStrip.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _headerArea.Controls.Add(_stepStrip);

            _lblPromptPreview = new CleanLabel();
            _lblPromptPreview.Font = UiFonts.Tiny;
            _lblPromptPreview.ForeColor = Palette.Muted;
            _lblPromptPreview.Location = new Point(0, 95);
            _lblPromptPreview.Size = new Size(700, 18);
            _lblPromptPreview.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _headerArea.Controls.Add(_lblPromptPreview);

            _footerBar = new Panel();
            _footerBar.Dock = DockStyle.Bottom;
            _footerBar.Height = 32;
            _footerBar.BackColor = Palette.CanvasBg;
            _footerBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Palette.BorderSubtle, 1f))
                    e.Graphics.DrawLine(p, 0, 0, _footerBar.Width, 0);
            };
            Controls.Add(_footerBar);

            _lblFooter = new CleanLabel();
            _lblFooter.Font = UiFonts.Tiny;
            _lblFooter.ForeColor = Palette.Muted;
            _lblFooter.Location = new Point(0, 4);
            _lblFooter.Size = new Size(500, 24);
            _lblFooter.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _footerBar.Controls.Add(_lblFooter);

            _usagePill = new UsagePill();
            _usagePill.PreferAbove = true;
            _usagePill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _usagePill.Visible = false;
            _usagePill.DataProvider = BuildUsagePopoverData;
            _footerBar.Controls.Add(_usagePill);

            Panel bodyHost = new Panel();
            bodyHost.Dock = DockStyle.Fill;
            bodyHost.BackColor = Palette.CanvasBg;
            bodyHost.Padding = new Padding(0, 12, 0, 8);
            Controls.Add(bodyHost);
            bodyHost.BringToFront();

            _btnThinkToggle = new PillButton();
            _btnThinkToggle.Dock = DockStyle.Top;
            _btnThinkToggle.Height = 28;
            _btnThinkToggle.Radius = 8;
            _btnThinkToggle.Font = UiFonts.Tiny;
            _btnThinkToggle.FillColor = Palette.FlatSurface;
            _btnThinkToggle.HoverColor = Palette.Surface;
            _btnThinkToggle.BorderColor = Color.Transparent;
            _btnThinkToggle.TextColor = Palette.Muted;
            _btnThinkToggle.LeftIcon = UiIcon.ChevronRight;
            _btnThinkToggle.IconSize = 11;
            _btnThinkToggle.HAlign = StringAlignment.Near;
            _btnThinkToggle.Visible = false;

            Panel thinkSpacer = new Panel();
            thinkSpacer.Dock = DockStyle.Top;
            thinkSpacer.Height = 6;
            thinkSpacer.BackColor = Palette.CanvasBg;
            thinkSpacer.Visible = false;

            _thinkCard = new RoundPanel();
            _thinkCard.Dock = DockStyle.Top;
            _thinkCard.Height = 128;
            _thinkCard.Radius = 10;
            _thinkCard.FillColor = Palette.ThinkBg;
            _thinkCard.BorderColor = Palette.BorderSubtle;
            _thinkCard.BorderWidth = 1f;
            _thinkCard.Padding = new Padding(10, 8, 10, 8);
            _thinkCard.Visible = false;

            _thinkHost = new SeamlessRichTextHost();
            _thinkHost.Dock = DockStyle.Fill;
            _thinkHost.SetSurfaceColors(Palette.ThinkBg, Palette.Muted);
            _thinkBox = _thinkHost.InnerBox;
            _thinkBox.Font = UiFonts.Small;
            _thinkCard.Controls.Add(_thinkHost);

            _btnThinkToggle.Click += delegate
            {
                _thinkOpen = !_thinkOpen;
                if (_thinkOpen && _job != null) _thinkBox.Text = _job.Reasoning ?? "";
                _thinkCard.Visible = _thinkOpen;
                thinkSpacer.Visible = _thinkOpen;
                RefreshThinkLabel();
            };
            _thinkCard.VisibleChanged += delegate { thinkSpacer.Visible = _thinkCard.Visible; };

            bodyHost.Controls.Add(_thinkCard);
            bodyHost.Controls.Add(thinkSpacer);
            bodyHost.Controls.Add(_btnThinkToggle);

            _outputHost = new SeamlessRichTextHost();
            _outputHost.Dock = DockStyle.Fill;
            _outputHost.SetSurfaceColors(Palette.CanvasBg, Palette.InkBody);
            _outputBox = _outputHost.InnerBox;
            _outputBox.Font = UiFonts.Body;
            bodyHost.Controls.Add(_outputHost);
            _outputHost.BringToFront();

            DoubleBuffered = true;
            _headerArea.Resize += delegate { LayoutHeaderRight(); };
            _footerBar.Resize += delegate { LayoutFooter(); };
        }

        public RichTextBox OutputBox { get { return _outputBox; } }
        public RichTextBox ThinkBox { get { return _thinkBox; } }

        public void ApplyTheme()
        {
            BackColor = Palette.CanvasBg;
            _headerArea.BackColor = Palette.CanvasBg;
            _footerBar.BackColor = Palette.CanvasBg;
            foreach (Control c in Controls) if (c != _headerArea && c != _footerBar) c.BackColor = Palette.CanvasBg;
            _callerPill.FillColor = Palette.Surface; _callerPill.TextColor = Palette.InkBody;
            _lblTitle.ForeColor = Palette.Ink;
            _lblSub.ForeColor = Palette.Muted;
            _lblPromptPreview.ForeColor = Palette.Muted;
            _lblFooter.ForeColor = Palette.Muted;
            _btnCancel.FillColor = Palette.RedFill; _btnCancel.HoverColor = Palette.RedHover;
            _btnCancel.BorderColor = Palette.RedBorder; _btnCancel.TextColor = Palette.RedText;
            _btnCopy.HoverColor = Palette.SurfaceHover; _btnCopy.PressColor = Palette.SurfaceActive;
            _btnCopy.IconColor = Palette.Muted;
            _btnExport.HoverColor = Palette.SurfaceHover; _btnExport.PressColor = Palette.SurfaceActive;
            _btnExport.IconColor = Palette.Muted;
            _btnDelete.HoverColor = Palette.RedFill; _btnDelete.PressColor = Palette.RedHover;
            _btnDelete.IconColor = Palette.Muted;
            _btnThinkToggle.FillColor = Palette.FlatSurface; _btnThinkToggle.HoverColor = Palette.SurfaceHover;
            _btnThinkToggle.BorderColor = Palette.Border; _btnThinkToggle.TextColor = Palette.Muted;
            _thinkCard.FillColor = Palette.ThinkBg; _thinkCard.BorderColor = Palette.Border;
            if (_thinkHost != null) _thinkHost.SetSurfaceColors(Palette.ThinkBg, Palette.Muted);
            if (_outputHost != null) _outputHost.SetSurfaceColors(Palette.CanvasBg, Palette.InkBody);
            if (_job != null && !_job.IsActive())
            {
                string displayBody = string.IsNullOrEmpty(_job.Error) ? (_job.Content ?? "") : ("错误：" + _job.Error + "\r\n\r\n" + (_job.Content ?? ""));
                MarkdownRichRenderer.RenderDocument(_outputBox, displayBody, Palette.CanvasBg);
            }
            Invalidate(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _copyResetTimer != null)
            {
                _copyResetTimer.Stop();
                _copyResetTimer.Dispose();
                _copyResetTimer = null;
            }
            if (disposing && _exportResetTimer != null)
            {
                _exportResetTimer.Stop();
                _exportResetTimer.Dispose();
                _exportResetTimer = null;
            }
            base.Dispose(disposing);
        }

        public void SetUsageVisible(bool visible) { _showUsage = visible; UpdateUsagePill(); }

        private void LayoutHeaderRight()
        {
            int rx = _headerArea.Width;
            if (_btnDelete.Visible) { _btnDelete.Location = new Point(rx - _btnDelete.Width, 9); rx = _btnDelete.Left - 4; }
            _btnExport.Location = new Point(rx - _btnExport.Width, 9);
            rx = _btnExport.Left - 4;
            _btnCopy.Location = new Point(rx - _btnCopy.Width, 9);
            rx = _btnCopy.Left - 8;
            if (_btnCancel.Visible) { _btnCancel.Location = new Point(rx - _btnCancel.Width, 10); rx = _btnCancel.Left - 8; }
            _lblState.Location = new Point(rx - _lblState.Width, 11);
            _lblTitle.Width = Math.Max(120, _lblState.Left - _lblTitle.Left - 12);
        }

        private void LayoutFooter()
        {
            _usagePill.Location = new Point(_footerBar.Width - _usagePill.Width, 4);
            _lblFooter.Width = Math.Max(120, _usagePill.Visible ? _usagePill.Left - 10 : _footerBar.Width);
        }

        private void UpdateUsagePill()
        {
            if (_job == null) { _usagePill.Visible = false; return; }
            long total = (long)_job.PromptTokens + (long)_job.CompletionTokens;
            _usagePill.Visible = _showUsage && total > 0;
            if (_usagePill.Visible) _usagePill.Text = "用量 " + TokenSavingsSummary.FormatK(total) + " tok";
            LayoutFooter();
        }

        private Tuple<string, string, List<UsageRow>> BuildUsagePopoverData()
        {
            if (_job == null) return null;
            long total = (long)_job.PromptTokens + (long)_job.CompletionTokens;
            long uncached = Math.Max(0, (long)_job.PromptTokens - (long)_job.CachedTokens);
            double hit = _job.PromptTokens > 0 ? (_job.CachedTokens * 100.0 / _job.PromptTokens) : 0.0;
            List<UsageRow> rows = new List<UsageRow>();
            rows.Add(new UsageRow("模型", string.IsNullOrEmpty(_job.Model) ? _job.BackendId : _job.Model));
            rows.Add(new UsageRow("缓存命中", string.Format("{0:0.00}%", hit)));
            rows.Add(new UsageRow("未缓存输入", string.Format("{0:N0} tok", uncached)));
            rows.Add(new UsageRow("缓存读取", string.Format("{0:N0} tok", _job.CachedTokens)));
            rows.Add(new UsageRow("输出", string.Format("{0:N0} tok", _job.CompletionTokens)));
            if (_job.Tps > 0) rows.Add(new UsageRow("生成速度", string.Format("{0:0.0} tok/s", _job.Tps)));
            return Tuple.Create("工单用量", string.Format("{0:N0} tok", total), rows);
        }

        private void RefreshThinkLabel()
        {
            if (_job == null || string.IsNullOrEmpty(_job.Reasoning)) { _btnThinkToggle.Visible = false; return; }
            _btnThinkToggle.Visible = true;
            _btnThinkToggle.LeftIcon = _thinkOpen ? UiIcon.ChevronDown : UiIcon.ChevronRight;
            _btnThinkToggle.Text = string.Format("思考过程 · {0} 字", _job.Reasoning.Length);
        }

        public void ShowJob(AgentJobInfo job)
        {
            if (job == null) return;
            string sig = job.JobId + "|" + job.UpdatedAt + "|" + (job.Content != null ? job.Content.Length : 0) + "|" + (job.Reasoning != null ? job.Reasoning.Length : 0) + "|" + job.VerifyResult + "|" + job.State;
            bool sameJob = (_job != null && _job.JobId == job.JobId);
            _job = job;
            if (sig == _lastRenderSig) return;
            _lastRenderSig = sig;
            if (!sameJob) { _thinkOpen = false; _thinkCard.Visible = false; }

            string callerDisp = AgentJobStore.FormatCallerDisplay(job.Caller);
            _callerPill.Text = callerDisp;
            _callerPill.FitWidth(54, 10);
            _lblTitle.Text = job.Title;
            _lblTitle.Left = _callerPill.Right + 10;

            string timeStr = (job.UpdatedAt ?? "").Replace('T', ' ');
            string ctxText = (job.ContextFiles != null && job.ContextFiles.Count > 0)
                ? (" · 文件 " + string.Join(", ", job.ContextFiles.ToArray())) : "";
            _lblSub.Text = string.Format("{0} · {1} · {2}{3}",
                timeStr, job.JobId, string.IsNullOrEmpty(job.Model) ? job.BackendId : job.Model, ctxText);

            if (job.State == "running" || job.State == "queued")
            {
                _lblState.LeftIcon = UiIcon.Dot; _lblState.IconColor = Palette.AmberDot; _lblState.Text = "执行中"; _lblState.ForeColor = Palette.Ink; _btnCancel.Visible = true;
            }
            else if (job.VerifyResult == "pass")
            {
                _lblState.LeftIcon = UiIcon.Check; _lblState.IconColor = Palette.GreenDot; _lblState.Text = "已通过"; _lblState.ForeColor = Palette.Ink; _btnCancel.Visible = false;
            }
            else if (job.VerifyResult == "retry")
            {
                _lblState.LeftIcon = UiIcon.Dot; _lblState.IconColor = Palette.AmberDot; _lblState.Text = "需返工"; _lblState.ForeColor = Palette.AmberText; _btnCancel.Visible = false;
            }
            else if (job.State == "done")
            {
                _lblState.LeftIcon = UiIcon.Check; _lblState.IconColor = Palette.Ink; _lblState.Text = string.IsNullOrEmpty(job.StatusBadge) ? "已完成" : job.StatusBadge; _lblState.ForeColor = Palette.Ink; _btnCancel.Visible = false;
            }
            else
            {
                _lblState.LeftIcon = UiIcon.Close; _lblState.IconColor = Palette.RedDot; _lblState.Text = job.State == "cancelled" ? "已中止" : "失败"; _lblState.ForeColor = Palette.RedText; _btnCancel.Visible = false;
            }
            _btnDelete.Visible = !job.IsActive();
            LayoutHeaderRight();

            _stepStrip.SetSteps(job.Steps);
            _lblPromptPreview.Text = (job.PromptPreview ?? "").Replace("\r", " ").Replace("\n", " ");
            RefreshThinkLabel();
            if (_thinkOpen) ScrollNative.AppendStreamingTextSmart(_thinkBox, job.Reasoning ?? "", sameJob, !sameJob);

            string displayBody = string.IsNullOrEmpty(job.Error) ? (job.Content ?? "") : ("错误：" + job.Error + "\r\n\r\n" + (job.Content ?? ""));
            if (string.IsNullOrEmpty(displayBody) && job.IsActive()) displayBody = "等待输出…";
            if (job.IsActive())
            {
                ScrollNative.AppendStreamingTextSmart(_outputBox, displayBody, sameJob, !sameJob);
            }
            else
            {
                MarkdownRichRenderer.RenderDocument(_outputBox, displayBody, Palette.CanvasBg);
            }

            List<string> meta = new List<string>();
            if (job.Tps > 0) meta.Add(string.Format("{0:0.0} tok/s", job.Tps));
            if (job.Pps > 0) meta.Add(string.Format("读取 {0:0}/s", job.Pps));
            if (job.ElapsedSec > 0) meta.Add(string.Format("{0:0.0}s", job.ElapsedSec));
            if (!string.IsNullOrEmpty(job.VerifyResult)) meta.Add("验收 " + job.VerifyResult);
            _lblFooter.Text = string.Join(" · ", meta.ToArray());

            UpdateUsagePill();
        }
    }

    // ---- Flat 3-Level Workspace (Breadcrumb hosted cleanly in MainForm Sheet Header!) ----
    class AgentWorkspacePanel : Panel
    {
        private Panel _overviewHost;
        private Panel _ovHeaderArea;
        private CleanLabel _ovTitle;
        private CapsuleBadge _ovAgentPill;
        private CleanLabel _ovStats;
        private UsagePill _ovUsagePill;
        private Panel _filterBar;
        private PillButton[] _filterBtns;
        private string _statusFilter = "all";
        private ConversationGroupNode _currentConv;
        private WorkspaceCardList _ovList;
        private AgentJobViewPanel _detailPanel;
        private CleanLabel _emptyLabel;

        private bool _showUsage = true;
        private Tuple<string, string, List<UsageRow>> _curUsageData = null;

        public event Action<string> NodeSelected;
        public event Action<List<BreadcrumbSegment>> BreadcrumbChanged;
        public event Action<AgentJobInfo> JobExportRequested;
        public event Action<AgentJobInfo> JobDeleteRequested;

        public void HandleWheelFallback(Point screenPt, int delta)
        {
            if (_overviewHost != null && _overviewHost.Visible && _ovList != null)
            {
                _ovList.ScrollByWheel(delta);
            }
            else if (_detailPanel != null && _detailPanel.Visible && _detailPanel.OutputBox != null)
            {
                Control target = (_detailPanel.ThinkBox != null && _detailPanel.ThinkBox.Visible &&
                    _detailPanel.ThinkBox.RectangleToScreen(_detailPanel.ThinkBox.ClientRectangle).Contains(screenPt))
                    ? (Control)_detailPanel.ThinkBox
                    : (Control)_detailPanel.OutputBox;
                Native.SendMessage(target.Handle, 0x020A, (IntPtr)((delta << 16) & unchecked((int)0xFFFF0000)), IntPtr.Zero);
            }
        }

        public AgentWorkspacePanel(string liveDir)
        {
            Dock = DockStyle.Fill;
            BackColor = Palette.CanvasBg;
            Padding = new Padding(24, 2, 24, 4);

            _overviewHost = new Panel();
            _overviewHost.Dock = DockStyle.Fill;
            _overviewHost.BackColor = Palette.CanvasBg;
            Controls.Add(_overviewHost);

            _ovHeaderArea = new Panel();
            _ovHeaderArea.Dock = DockStyle.Top;
            _ovHeaderArea.Height = 64;
            _ovHeaderArea.BackColor = Palette.CanvasBg;
            _ovHeaderArea.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Palette.BorderSubtle, 1f))
                    e.Graphics.DrawLine(p, 0, _ovHeaderArea.Height - 1, _ovHeaderArea.Width, _ovHeaderArea.Height - 1);
            };
            _overviewHost.Controls.Add(_ovHeaderArea);

            _ovTitle = new CleanLabel();
            _ovTitle.Font = UiFonts.Title;
            _ovTitle.ForeColor = Palette.Ink;
            _ovTitle.Location = new Point(2, 10);
            _ovTitle.Size = new Size(300, 24);
            _ovHeaderArea.Controls.Add(_ovTitle);

            _ovAgentPill = new CapsuleBadge();
            _ovAgentPill.Font = UiFonts.TinyBold;
            _ovAgentPill.FillColor = Palette.Surface;
            _ovAgentPill.TextColor = Palette.InkBody;
            _ovAgentPill.Size = new Size(78, 20);
            _ovHeaderArea.Controls.Add(_ovAgentPill);

            _ovStats = new CleanLabel();
            _ovStats.Font = UiFonts.Tiny;
            _ovStats.ForeColor = Palette.Muted;
            _ovStats.Location = new Point(2, 37);
            _ovStats.Size = new Size(480, 18);
            _ovHeaderArea.Controls.Add(_ovStats);

            _ovUsagePill = new UsagePill();
            _ovUsagePill.PreferAbove = false;
            _ovUsagePill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _ovUsagePill.DataProvider = delegate { return _curUsageData; };
            _ovHeaderArea.Controls.Add(_ovUsagePill);

            _ovHeaderArea.Resize += delegate { LayoutOverviewHeader(); };

            _filterBar = new Panel();
            _filterBar.Dock = DockStyle.Top;
            _filterBar.Height = 32;
            _filterBar.BackColor = Palette.CanvasBg;
            _filterBar.Visible = false;
            string[] fKeys = new string[] { "all", "active", "fail", "pass" };
            string[] fLabels = new string[] { "全部", "执行中", "失败/返工", "已通过" };
            _filterBtns = new PillButton[fKeys.Length];
            int fx = 0;
            for (int fi = 0; fi < fKeys.Length; fi++)
            {
                string fk = fKeys[fi];
                PillButton fb = new PillButton();
                fb.Text = fLabels[fi];
                fb.Font = UiFonts.Tiny;
                fb.Radius = 7;
                fb.BorderColor = Color.Transparent;
                int fw = Math.Max(52, UiText.MeasureSize(fLabels[fi], UiFonts.TinyBold).Width + 28);
                fb.Size = new Size(fw, 22);
                fb.Location = new Point(fx, 6);
                fb.Click += delegate
                {
                    if (_statusFilter != fk)
                    {
                        _statusFilter = fk;
                        RefreshFilterStyles();
                        if (_currentConv != null) RenderConversationRows(_currentConv);
                    }
                };
                _filterBtns[fi] = fb;
                _filterBar.Controls.Add(fb);
                fx += fw + 6;
            }
            RefreshFilterStyles();

            Panel listSpacer = new Panel();
            listSpacer.Dock = DockStyle.Fill;
            listSpacer.BackColor = Palette.CanvasBg;
            listSpacer.Padding = new Padding(0, 6, 0, 0);
            _overviewHost.Controls.Add(listSpacer);
            _overviewHost.Controls.Add(_filterBar);
            _filterBar.BringToFront();
            listSpacer.BringToFront();

            _ovList = new WorkspaceCardList();
            _ovList.Dock = DockStyle.Fill;
            _ovList.RowClicked += delegate(WorkspaceRowItem row)
            {
                string targetId = row.Tag as string;
                if (!string.IsNullOrEmpty(targetId)) { Action<string> h = NodeSelected; if (h != null) h(targetId); }
            };
            listSpacer.Controls.Add(_ovList);

            _detailPanel = new AgentJobViewPanel(liveDir);
            _detailPanel.Visible = false;
            _detailPanel.ExportRequested += delegate(AgentJobInfo j) { Action<AgentJobInfo> h = JobExportRequested; if (h != null) h(j); };
            _detailPanel.DeleteRequested += delegate(AgentJobInfo j) { Action<AgentJobInfo> h = JobDeleteRequested; if (h != null) h(j); };
            Controls.Add(_detailPanel);
            _detailPanel.BringToFront();

            _emptyLabel = new CleanLabel();
            _emptyLabel.Dock = DockStyle.Fill;
            _emptyLabel.Text = "暂无工单";
            _emptyLabel.Font = UiFonts.Small;
            _emptyLabel.ForeColor = Palette.Subtle;
            _emptyLabel.HAlign = StringAlignment.Center;
            _emptyLabel.Visible = false;
            Controls.Add(_emptyLabel);
            _emptyLabel.BringToFront();
        }

        private void EmitBreadcrumb(List<BreadcrumbSegment> segs)
        {
            Action<List<BreadcrumbSegment>> h = BreadcrumbChanged;
            if (h != null) h(segs);
        }

        private void LayoutOverviewHeader()
        {
            _ovUsagePill.Location = new Point(_ovHeaderArea.Width - _ovUsagePill.Width, 18);
            int tw = Math.Min(Math.Max(80, _ovUsagePill.Left - 110), UiText.MeasureSize(_ovTitle.Text, UiFonts.Title).Width + 4);
            _ovTitle.Width = tw;
            _ovAgentPill.Location = new Point(_ovTitle.Right + 10, 12);
            _ovStats.Width = Math.Max(140, _ovUsagePill.Left - 16);
        }

        public void SetUsageVisible(bool visible)
        {
            _showUsage = visible;
            _ovUsagePill.Visible = visible && _curUsageData != null;
            _detailPanel.SetUsageVisible(visible);
        }

        private void RefreshFilterStyles()
        {
            if (_filterBtns == null) return;
            string[] fKeys = new string[] { "all", "active", "fail", "pass" };
            for (int i = 0; i < _filterBtns.Length && i < fKeys.Length; i++)
            {
                bool sel = (_statusFilter == fKeys[i]);
                _filterBtns[i].FillColor = sel ? Palette.Surface : Color.Transparent;
                _filterBtns[i].HoverColor = Palette.SurfaceHover;
                _filterBtns[i].PressColor = Palette.SurfaceActive;
                _filterBtns[i].TextColor = sel ? Palette.Ink : Palette.Muted;
                _filterBtns[i].Font = sel ? UiFonts.TinyBold : UiFonts.Tiny;
                _filterBtns[i].Invalidate();
            }
        }

        public void ApplyTheme()
        {
            BackColor = Palette.CanvasBg;
            _overviewHost.BackColor = Palette.CanvasBg;
            _ovHeaderArea.BackColor = Palette.CanvasBg;
            if (_filterBar != null) _filterBar.BackColor = Palette.CanvasBg;
            RefreshFilterStyles();
            foreach (Control c in _overviewHost.Controls) if (c != _ovHeaderArea) c.BackColor = Palette.CanvasBg;
            _ovTitle.ForeColor = Palette.Ink;
            _ovAgentPill.FillColor = Palette.Surface; _ovAgentPill.TextColor = Palette.InkBody;
            _ovStats.ForeColor = Palette.Muted;
            _emptyLabel.ForeColor = Palette.Subtle;
            _detailPanel.ApplyTheme();
            Invalidate(true);
        }

        public void ShowEmpty()
        {
            EmitBreadcrumb(new List<BreadcrumbSegment> { new BreadcrumbSegment("工单", "") });
            _overviewHost.Visible = false; _detailPanel.Visible = false; _emptyLabel.Visible = true;
        }

        public void ShowProject(ProjectGroupNode proj)
        {
            if (proj == null) { ShowEmpty(); return; }
            _currentConv = null;
            if (_filterBar != null) _filterBar.Visible = false;
            _emptyLabel.Visible = false; _detailPanel.Visible = false; _overviewHost.Visible = true;
            EmitBreadcrumb(new List<BreadcrumbSegment> { new BreadcrumbSegment(proj.ProjectName, proj.Id) });

            _ovTitle.Text = proj.ProjectName;
            _ovAgentPill.Text = proj.CallerDisplay;
            _ovAgentPill.FitWidth(54, 10);
            string dtPart = !string.IsNullOrEmpty(proj.FullDateTime) ? (proj.FullDateTime + " · ") : "";
            string statePart = proj.ActiveJobs > 0 ? string.Format(" · {0} 执行中", proj.ActiveJobs) : "";
            _ovStats.Text = string.Format("{0}{1} 个对话 · {2} 个工单{3}", dtPart, proj.Conversations.Count, proj.TotalJobs, statePart);

            long total = proj.TotalTokens;
            long uncached = Math.Max(0, proj.PromptTokens - proj.CachedTokens);
            double hit = proj.PromptTokens > 0 ? (proj.CachedTokens * 100.0 / proj.PromptTokens) : 0.0;
            List<UsageRow> urows = new List<UsageRow>();
            urows.Add(new UsageRow("来源 Agent", proj.CallerDisplay));
            urows.Add(new UsageRow("最近活动", proj.FullDateTime));
            urows.Add(new UsageRow("对话 / 工单", string.Format("{0} / {1}", proj.Conversations.Count, proj.TotalJobs)));
            urows.Add(new UsageRow("缓存命中", string.Format("{0:0.00}%", hit)));
            urows.Add(new UsageRow("未缓存输入", string.Format("{0:N0} tok", uncached)));
            urows.Add(new UsageRow("缓存读取", string.Format("{0:N0} tok", proj.CachedTokens)));
            urows.Add(new UsageRow("本地输出", string.Format("{0:N0} tok", proj.CompletionTokens)));
            _curUsageData = Tuple.Create("项目用量", string.Format("{0:N0} tok", total), urows);
            _ovUsagePill.Text = "用量 " + TokenSavingsSummary.FormatK(total) + " tok";
            _ovUsagePill.Visible = _showUsage;
            LayoutOverviewHeader();

            List<WorkspaceRowItem> rows = new List<WorkspaceRowItem>();
            foreach (ConversationGroupNode c in proj.Conversations)
            {
                string st = c.ActiveJobs > 0 ? "执行中" : string.Format("{0}/{1} 完成", c.PassJobs, c.Jobs.Count);
                rows.Add(new WorkspaceRowItem
                {
                    Icon = UiIcon.Message,
                    Title = c.Title,
                    Subtitle = string.Format("{0} · {1} 个工单 · {2} · {3:0.0}s", c.FullDateTime, c.Jobs.Count, st, c.TotalDurationSec),
                    RightText = TokenSavingsSummary.FormatK(c.TotalTokens) + " tok",
                    Tag = c.Id
                });
            }
            _ovList.RowHeight = 58;
            _ovList.SetRows(rows);
        }

        public void ShowConversation(ConversationGroupNode conv)
        {
            if (conv == null || conv.Project == null) { ShowEmpty(); return; }
            if (_currentConv == null || _currentConv.Id != conv.Id) { _statusFilter = "all"; RefreshFilterStyles(); }
            _currentConv = conv;
            if (_filterBar != null) _filterBar.Visible = (conv.Jobs != null && conv.Jobs.Count > 1);
            _emptyLabel.Visible = false; _detailPanel.Visible = false; _overviewHost.Visible = true;
            EmitBreadcrumb(new List<BreadcrumbSegment>
            {
                new BreadcrumbSegment(conv.Project.ProjectName, conv.Project.Id),
                new BreadcrumbSegment(conv.Title, conv.Id)
            });

            _ovTitle.Text = conv.Title;
            _ovAgentPill.Text = conv.Project.CallerDisplay;
            _ovAgentPill.FitWidth(54, 10);
            _ovStats.Text = string.Format("{0} · {1} 个工单 · {2:0.0}s", conv.FullDateTime, conv.Jobs.Count, conv.TotalDurationSec);

            long total = conv.TotalTokens;
            long uncached = Math.Max(0, conv.PromptTokens - conv.CachedTokens);
            double hit = conv.PromptTokens > 0 ? (conv.CachedTokens * 100.0 / conv.PromptTokens) : 0.0;
            List<UsageRow> urows = new List<UsageRow>();
            urows.Add(new UsageRow("项目", conv.Project.ProjectName));
            urows.Add(new UsageRow("来源 Agent", conv.Project.CallerDisplay));
            urows.Add(new UsageRow("时间", conv.FullDateTime));
            urows.Add(new UsageRow("缓存命中", string.Format("{0:0.00}%", hit)));
            urows.Add(new UsageRow("未缓存输入", string.Format("{0:N0} tok", uncached)));
            urows.Add(new UsageRow("缓存读取", string.Format("{0:N0} tok", conv.CachedTokens)));
            urows.Add(new UsageRow("本地输出", string.Format("{0:N0} tok", conv.CompletionTokens)));
            _curUsageData = Tuple.Create("对话用量", string.Format("{0:N0} tok", total), urows);
            _ovUsagePill.Text = "用量 " + TokenSavingsSummary.FormatK(total) + " tok";
            _ovUsagePill.Visible = _showUsage;
            LayoutOverviewHeader();

            RenderConversationRows(conv);
        }

        private void RenderConversationRows(ConversationGroupNode conv)
        {
            List<WorkspaceRowItem> rows = new List<WorkspaceRowItem>();
            foreach (JobSummary j in conv.Jobs)
            {
                bool isAct = j.IsActive();
                bool isPass = !isAct && (j.VerifyResult == "pass" || (string.IsNullOrEmpty(j.VerifyResult) && j.State == "done"));
                bool isFail = !isAct && !isPass;
                if (_statusFilter == "active" && !isAct) continue;
                if (_statusFilter == "pass" && !isPass) continue;
                if (_statusFilter == "fail" && !isFail) continue;

                Color dot = isAct ? Palette.AmberDot : (isPass ? Palette.GreenDot : (j.VerifyResult == "retry" ? Palette.AmberDot : Palette.RedDot));
                List<string> sub = new List<string>();
                if (j.LocalTime != DateTime.MinValue) sub.Add(j.LocalTime.ToString("HH:mm:ss"));
                if (j.Tps > 0) sub.Add(string.Format("{0:0} tok/s", j.Tps));
                if (j.ElapsedSec > 0) sub.Add(string.Format("{0:0.0}s", j.ElapsedSec));
                if (!string.IsNullOrEmpty(j.VerifyResult)) sub.Add(j.VerifyResult == "pass" ? "已通过" : j.VerifyResult);
                else if (j.State == "done") sub.Add("已完成");
                rows.Add(new WorkspaceRowItem
                {
                    DotColor = dot, Title = j.Title,
                    Subtitle = string.Join(" · ", sub.ToArray()),
                    RightText = TokenSavingsSummary.FormatK(j.TotalTokens) + " tok",
                    Tag = "job:" + j.JobId
                });
            }
            _ovList.RowHeight = 54;
            _ovList.SetRows(rows);
        }

        public void ShowJob(ConversationGroupNode conv, JobSummary summary)
        {
            if (summary == null) { ShowEmpty(); return; }
            _emptyLabel.Visible = false; _overviewHost.Visible = false; _detailPanel.Visible = true;

            List<BreadcrumbSegment> segs = new List<BreadcrumbSegment>();
            if (conv != null && conv.Project != null)
            {
                segs.Add(new BreadcrumbSegment(conv.Project.ProjectName, conv.Project.Id));
                segs.Add(new BreadcrumbSegment(conv.Title, conv.Id));
            }
            segs.Add(new BreadcrumbSegment(summary.Title, "job:" + summary.JobId));
            EmitBreadcrumb(segs);

            AgentJobInfo full = AgentJobStore.LoadFullJob(summary.FilePath);
            if (full != null)
            {
                _detailPanel.SetUsageVisible(_showUsage);
                _detailPanel.ShowJob(full);
            }
        }
    }
}
