// Zero-Python Single-Folder Local AI Engine & Non-Default Port Inspector (C# 5.0 / .NET Framework 4.x).
// Inspects ONLY the user-selected folder (max depth 3). Never scans whole disk.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LoomC
{
    public class FolderInspectResult
    {
        public bool Found;
        public string Id;
        public string DisplayName;
        public string Engine;
        public string BaseUrl;
        public int Port;
        public string PortSource; // "config" | "script" | "default"
        public string ModelAlias;
        public string StartCmd;
        public string StopCmd;
        public string ConfigPath;
        public string ApiKeyFile;
        public bool SupportsReasoning;
        public string FolderPath;
        public string Summary;

        public FolderInspectResult()
        {
            Id = ""; DisplayName = ""; Engine = ""; BaseUrl = "";
            PortSource = "default"; ModelAlias = "auto";
            StartCmd = ""; StopCmd = ""; ConfigPath = ""; ApiKeyFile = "";
            FolderPath = ""; Summary = "";
        }
    }

    public static class FolderBackendInspector
    {
        private static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".svn", ".hg", "node_modules", "__pycache__",
            ".venv", "venv", "env", ".mypy_cache", ".pytest_cache"
        };

        private static readonly HashSet<string> ConfigJsonNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "basalt_config.json", "config.json", "settings.json",
            "server.json", "server-config.json", "api-server.json"
        };

        private static readonly Regex[] JsonPortPatterns = new Regex[]
        {
            new Regex("\"(?:listen_|server_|api_|http_)?port\"\\s*:\\s*\"?(\\d{2,5})\"?", RegexOptions.IgnoreCase),
            new Regex("\"(?:host|listen|url|base_url|endpoint|bind)\"\\s*:\\s*\"[^\"\\r\\n]*:(\\d{2,5})\\b", RegexOptions.IgnoreCase)
        };

        private static readonly Regex[] TextCfgPortPatterns = new Regex[]
        {
            new Regex("(?im)^\\s*(?:listen_|server_|api_|http_)?port\\s*[:=]\\s*[\"']?(\\d{2,5})[\"']?\\b"),
            new Regex("(?im)^\\s*OLLAMA_HOST\\s*=\\s*[\"']?[^ \\r\\n\"']*:(\\d{2,5})\\b"),
            new Regex("(?im)^\\s*(?:BASE_URL|HOST|LISTEN)\\s*[:=]\\s*[\"']?[^ \\r\\n\"']*:(\\d{2,5})\\b")
        };

        private static readonly Regex[] ScriptPortPatterns = new Regex[]
        {
            new Regex("--port(?:=|\\s+)(\\d{2,5})\\b", RegexOptions.IgnoreCase),
            new Regex("(?:^|\\s)-p\\s+(\\d{2,5})\\b"),
            new Regex("OLLAMA_HOST\\s*=\\s*[\"']?[^ \\r\\n\"']*:(\\d{2,5})\\b", RegexOptions.IgnoreCase),
            new Regex("(?:127\\.0\\.0\\.1|localhost|0\\.0\\.0\\.0):(\\d{2,5})\\b", RegexOptions.IgnoreCase)
        };

        private static readonly Regex JsonAliasRe = new Regex("\"(?:model_alias|alias)\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);

        private struct FileEntry
        {
            public string FullPath;
            public string LowerName;
            public int Depth;
        }

        private const int MaxScannedFiles = 2000;

        private static bool IsReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return true; }
        }

        private static void CollectFiles(string dir, int depth, int maxDepth, List<FileEntry> acc)
        {
            if (acc.Count >= MaxScannedFiles) return;
            try
            {
                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    if (acc.Count >= MaxScannedFiles) return;
                    if (IsReparsePoint(files[i])) continue;
                    FileEntry fe = new FileEntry();
                    fe.FullPath = files[i];
                    fe.LowerName = Path.GetFileName(files[i]).ToLowerInvariant();
                    fe.Depth = depth;
                    acc.Add(fe);
                }
            }
            catch { }

            if (depth >= maxDepth) return;
            try
            {
                string[] subDirs = Directory.GetDirectories(dir);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    if (acc.Count >= MaxScannedFiles) return;
                    string name = Path.GetFileName(subDirs[i]);
                    if (SkipDirs.Contains(name)) continue;
                    if (IsReparsePoint(subDirs[i])) continue;
                    CollectFiles(subDirs[i], depth + 1, maxDepth, acc);
                }
            }
            catch { }
        }

        private static string PickFirst(List<FileEntry> files, Func<string, bool> pred)
        {
            string best = "";
            int bestDepth = int.MaxValue;
            for (int i = 0; i < files.Count; i++)
            {
                if (!pred(files[i].LowerName)) continue;
                if (files[i].Depth < bestDepth || (files[i].Depth == bestDepth && (best.Length == 0 || files[i].FullPath.Length < best.Length)))
                {
                    best = files[i].FullPath;
                    bestDepth = files[i].Depth;
                }
            }
            return best;
        }

        private static string ReadTextLimited(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int toRead = (int)Math.Min(fs.Length, 65536);
                    byte[] buf = new byte[toRead];
                    int offset = 0;
                    while (offset < toRead)
                    {
                        int n = fs.Read(buf, offset, toRead - offset);
                        if (n <= 0) break;
                        offset += n;
                    }
                    try { return new UTF8Encoding(false, true).GetString(buf, 0, offset); }
                    catch
                    {
                        try { return Encoding.GetEncoding(936).GetString(buf, 0, offset); }
                        catch { return Encoding.UTF8.GetString(buf, 0, offset); }
                    }
                }
            }
            catch { return ""; }
        }

        private static int ValidPort(string s)
        {
            int p;
            if (int.TryParse((s ?? "").Trim(), out p) && p >= 1 && p <= 65535) return p;
            return 0;
        }

        private static int ExtractPortFromConfigs(List<FileEntry> files, string preferredCfg, out string modelAlias)
        {
            modelAlias = "";
            List<string> jsonFiles = new List<string>();
            List<string> textFiles = new List<string>();
            if (!string.IsNullOrEmpty(preferredCfg) && File.Exists(preferredCfg)) jsonFiles.Add(preferredCfg);

            for (int i = 0; i < files.Count; i++)
            {
                string fp = files[i].FullPath;
                string ln = files[i].LowerName;
                if (string.Equals(fp, preferredCfg, StringComparison.OrdinalIgnoreCase)) continue;
                if (ConfigJsonNames.Contains(ln)) jsonFiles.Add(fp);
                else if (ln == ".env" || ln.EndsWith(".yml") || ln.EndsWith(".yaml") || ln.EndsWith(".toml")) textFiles.Add(fp);
            }

            for (int i = 0; i < jsonFiles.Count; i++)
            {
                string txt = ReadTextLimited(jsonFiles[i]);
                if (txt.Length == 0) continue;
                if (modelAlias.Length == 0)
                {
                    Match am = JsonAliasRe.Match(txt);
                    if (am.Success) modelAlias = am.Groups[1].Value.Trim();
                }
                for (int pi = 0; pi < JsonPortPatterns.Length; pi++)
                {
                    Match m = JsonPortPatterns[pi].Match(txt);
                    if (m.Success)
                    {
                        int p = ValidPort(m.Groups[1].Value);
                        if (p > 0) return p;
                    }
                }
            }

            for (int i = 0; i < textFiles.Count; i++)
            {
                string txt = ReadTextLimited(textFiles[i]);
                for (int pi = 0; pi < TextCfgPortPatterns.Length; pi++)
                {
                    Match m = TextCfgPortPatterns[pi].Match(txt);
                    if (m.Success)
                    {
                        int p = ValidPort(m.Groups[1].Value);
                        if (p > 0) return p;
                    }
                }
            }
            return 0;
        }

        private static int ExtractPortFromScripts(List<FileEntry> files, string preferredScript)
        {
            List<string> scripts = new List<string>();
            if (!string.IsNullOrEmpty(preferredScript) && File.Exists(preferredScript)) scripts.Add(preferredScript);
            for (int i = 0; i < files.Count; i++)
            {
                string fp = files[i].FullPath;
                string ln = files[i].LowerName;
                if (string.Equals(fp, preferredScript, StringComparison.OrdinalIgnoreCase)) continue;
                if (ln.EndsWith(".cmd") || ln.EndsWith(".bat") || ln.EndsWith(".ps1") || ln.EndsWith(".sh"))
                    scripts.Add(fp);
            }
            for (int i = 0; i < scripts.Count; i++)
            {
                string txt = ReadTextLimited(scripts[i]);
                for (int pi = 0; pi < ScriptPortPatterns.Length; pi++)
                {
                    Match m = ScriptPortPatterns[pi].Match(txt);
                    if (m.Success)
                    {
                        int p = ValidPort(m.Groups[1].Value);
                        if (p > 0) return p;
                    }
                }
            }
            return 0;
        }

        private static int DefaultPortFor(string engine)
        {
            switch (engine)
            {
                case "basalt": return 8001;
                case "ollama": return 11434;
                case "lmstudio": return 1234;
                case "jan": return 1337;
                case "llama.cpp": return 8080;
                default: return 8000;
            }
        }

        private static string EngineLabelFor(string engine)
        {
            switch (engine)
            {
                case "basalt": return "Basalt";
                case "ollama": return "Ollama";
                case "lmstudio": return "LM Studio";
                case "jan": return "Jan";
                case "llama.cpp": return "llama.cpp";
                default: return "Local AI";
            }
        }

        private static bool HasUnsafeCmdChars(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            for (int i = 0; i < path.Length; i++)
            {
                char c = path[i];
                if (c < 0x20 || c == '"' || c == '&' || c == '|' || c == '^' || c == '%' || c == '<' || c == '>')
                    return true;
            }
            return false;
        }

        private static string QuoteSafeCmdPath(string path)
        {
            if (string.IsNullOrEmpty(path) || HasUnsafeCmdChars(path)) return "";
            return "\"" + path + "\"";
        }

        private static string Slug(string s)
        {
            string low = (s ?? "").ToLowerInvariant();
            string cleaned = Regex.Replace(low, "[^a-z0-9]+", "-").Trim('-');
            if (cleaned.Length > 28) cleaned = cleaned.Substring(0, 28).Trim('-');
            return cleaned.Length > 0 ? cleaned : "local";
        }

        public static FolderInspectResult Inspect(string folderPath)
        {
            FolderInspectResult res = new FolderInspectResult();
            string norm = (folderPath ?? "").Trim().Trim('"');
            if (norm.Length == 0 || !Directory.Exists(norm))
            {
                res.Summary = "文件夹不存在：" + norm;
                return res;
            }
            norm = Path.GetFullPath(norm);
            string pathRoot = Path.GetPathRoot(norm);
            if (!string.IsNullOrEmpty(pathRoot) &&
                string.Equals(norm.TrimEnd('\\', '/'), pathRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                res.Summary = "出于安全考虑，禁止扫描盘符根目录：" + norm;
                return res;
            }
            res.FolderPath = norm;

            List<FileEntry> files = new List<FileEntry>();
            CollectFiles(norm, 0, 3, files);

            string folderName = Path.GetFileName(norm.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(folderName)) folderName = "local";

            string startBasalt = PickFirst(files, delegate(string ln) { return ln == "start_basalt.cmd"; });
            string stopBasalt = PickFirst(files, delegate(string ln) { return ln == "stop_basalt.cmd"; });
            string basaltExe = PickFirst(files, delegate(string ln) { return ln == "basalt.exe"; });
            string basaltCfg = PickFirst(files, delegate(string ln) { return ln == "basalt_config.json"; });
            string apiKeyTxt = PickFirst(files, delegate(string ln) { return ln == "api_key.txt"; });

            string ollamaExe = PickFirst(files, delegate(string ln) { return ln == "ollama.exe" || ln == "ollama app.exe"; });
            string lmsExe = PickFirst(files, delegate(string ln) { return ln == "lms.exe"; });
            string lmStudioExe = PickFirst(files, delegate(string ln) { return ln == "lm studio.exe"; });
            string janExe = PickFirst(files, delegate(string ln) { return ln == "jan.exe"; });
            string llamaSrv = PickFirst(files, delegate(string ln) { return ln == "llama-server.exe"; });
            string firstGguf = PickFirst(files, delegate(string ln) { return ln.EndsWith(".gguf"); });

            string genericStart = PickFirst(files, delegate(string ln)
            {
                return ln.StartsWith("start") && (ln.EndsWith(".cmd") || ln.EndsWith(".bat") || ln.EndsWith(".ps1"));
            });
            string genericStop = PickFirst(files, delegate(string ln)
            {
                return ln.StartsWith("stop") && (ln.EndsWith(".cmd") || ln.EndsWith(".bat") || ln.EndsWith(".ps1"));
            });

            string preferredScript = "";
            res.ApiKeyFile = apiKeyTxt;

            if (startBasalt.Length > 0 || basaltExe.Length > 0 || basaltCfg.Length > 0)
            {
                res.Engine = "basalt";
                res.SupportsReasoning = true;
                res.ConfigPath = basaltCfg;
                string rawStop = stopBasalt.Length > 0 ? stopBasalt : genericStop;
                res.StopCmd = QuoteSafeCmdPath(rawStop);
                if (startBasalt.Length > 0)
                {
                    res.StartCmd = QuoteSafeCmdPath(startBasalt);
                    preferredScript = startBasalt;
                }
                else if (basaltExe.Length > 0 && basaltCfg.Length > 0)
                {
                    if (HasUnsafeCmdChars(basaltExe) || HasUnsafeCmdChars(basaltCfg) || HasUnsafeCmdChars(apiKeyTxt))
                    {
                        res.Found = false;
                        res.Summary = "目录或文件名包含不安全命令字符（\" / 控制字符），请重命名后重试";
                        return res;
                    }
                    string keyPart = apiKeyTxt.Length > 0 ? (" --api-key-file \"" + apiKeyTxt + "\"") : "";
                    res.StartCmd = "\"" + basaltExe + "\" serve --config \"" + basaltCfg + "\"" + keyPart;
                }
                else if (basaltExe.Length > 0)
                {
                    if (HasUnsafeCmdChars(basaltExe))
                    {
                        res.Found = false;
                        res.Summary = "目录或文件名包含不安全命令字符（\" / 控制字符），请重命名后重试";
                        return res;
                    }
                    res.StartCmd = "\"" + basaltExe + "\" serve";
                }
            }
            else if (ollamaExe.Length > 0)
            {
                res.Engine = "ollama";
                if (HasUnsafeCmdChars(ollamaExe))
                {
                    res.Found = false;
                    res.Summary = "目录或文件名包含不安全命令字符（\" / 控制字符），请重命名后重试";
                    return res;
                }
                res.StartCmd = Path.GetFileName(ollamaExe).Equals("ollama.exe", StringComparison.OrdinalIgnoreCase)
                    ? ("\"" + ollamaExe + "\" serve")
                    : ("\"" + ollamaExe + "\"");
                preferredScript = genericStart;
            }
            else if (lmsExe.Length > 0 || lmStudioExe.Length > 0)
            {
                res.Engine = "lmstudio";
                string chosen = lmsExe.Length > 0 ? lmsExe : lmStudioExe;
                if (HasUnsafeCmdChars(chosen))
                {
                    res.Found = false;
                    res.Summary = "目录或文件名包含不安全命令字符（\" / 控制字符），请重命名后重试";
                    return res;
                }
                res.StartCmd = lmsExe.Length > 0 ? ("\"" + lmsExe + "\" server start") : ("\"" + lmStudioExe + "\"");
                preferredScript = genericStart;
            }
            else if (janExe.Length > 0)
            {
                res.Engine = "jan";
                if (HasUnsafeCmdChars(janExe))
                {
                    res.Found = false;
                    res.Summary = "目录或文件名包含不安全命令字符（\" / 控制字符），请重命名后重试";
                    return res;
                }
                res.StartCmd = "\"" + janExe + "\"";
                preferredScript = genericStart;
            }
            else if (llamaSrv.Length > 0)
            {
                res.Engine = "llama.cpp";
                res.StopCmd = QuoteSafeCmdPath(genericStop);
                if (genericStart.Length > 0)
                {
                    res.StartCmd = QuoteSafeCmdPath(genericStart);
                    preferredScript = genericStart;
                }
            }
            else if (genericStart.Length > 0)
            {
                res.Engine = "openai";
                res.StartCmd = QuoteSafeCmdPath(genericStart);
                res.StopCmd = QuoteSafeCmdPath(genericStop);
                preferredScript = genericStart;
            }
            else
            {
                res.Found = false;
                res.Summary = "未识别到已知本地 AI 引擎或启动脚本（支持 Basalt / Ollama / LM Studio / Jan / llama.cpp / start*.cmd）";
                return res;
            }

            string cfgModel;
            int cfgPort = ExtractPortFromConfigs(files, res.ConfigPath, out cfgModel);
            if (cfgPort > 0)
            {
                res.Port = cfgPort;
                res.PortSource = "config";
            }
            else
            {
                int scrPort = ExtractPortFromScripts(files, preferredScript);
                if (scrPort > 0)
                {
                    res.Port = scrPort;
                    res.PortSource = "script";
                }
                else
                {
                    res.Port = DefaultPortFor(res.Engine);
                    res.PortSource = "default";
                }
            }

            if (res.Engine == "llama.cpp" && res.StartCmd.Length == 0)
            {
                res.StartCmd = firstGguf.Length > 0
                    ? ("\"" + llamaSrv + "\" -m \"" + firstGguf + "\" --port " + res.Port.ToString())
                    : ("\"" + llamaSrv + "\" --port " + res.Port.ToString());
            }

            res.Found = true;
            res.BaseUrl = "http://127.0.0.1:" + res.Port.ToString();
            res.ModelAlias = string.IsNullOrEmpty(cfgModel) ? "auto" : cfgModel;
            string engLabel = EngineLabelFor(res.Engine);
            res.DisplayName = folderName.Equals(res.Engine, StringComparison.OrdinalIgnoreCase)
                ? engLabel
                : (engLabel + " (" + folderName + ")");
            string sEng = Slug(res.Engine);
            string sDir = Slug(folderName);
            res.Id = (sEng == sDir) ? sEng : (sEng + "-" + sDir);

            string srcZh = res.PortSource == "config" ? "来自配置" : (res.PortSource == "script" ? "来自脚本" : "默认端口");
            string startZh = res.StartCmd.Length > 0 ? "，含启动命令" : "";
            res.Summary = string.Format("已识别 {0}（端口 {1} · {2}{3}）", engLabel, res.Port, srcZh, startZh);
            return res;
        }

        public static string SaveAndActivate(FolderInspectResult res, int overridePort)
        {
            if (res == null || !res.Found) throw new InvalidOperationException("invalid inspect result");
            int finalPort = (overridePort >= 1 && overridePort <= 65535) ? overridePort : res.Port;
            string finalUrl = "http://127.0.0.1:" + finalPort.ToString();

            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 8 * 1024 * 1024;
            Dictionary<string, object> root = null;
            if (File.Exists(AppPaths.BackendJsonPath))
            {
                try { root = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(AppPaths.BackendJsonPath, Encoding.UTF8)); }
                catch { root = null; }
            }
            if (root == null) root = new Dictionary<string, object>();
            if (!root.ContainsKey("version")) root["version"] = 1;
            Dictionary<string, object> backends = (root.ContainsKey("backends") ? root["backends"] as Dictionary<string, object> : null);
            if (backends == null) { backends = new Dictionary<string, object>(); root["backends"] = backends; }

            Dictionary<string, object> profile = (backends.ContainsKey(res.Id) ? backends[res.Id] as Dictionary<string, object> : null);
            if (profile == null) profile = new Dictionary<string, object>();

            string model = string.IsNullOrEmpty(res.ModelAlias) ? "auto" : res.ModelAlias;
            profile["display_name"] = res.DisplayName;
            profile["subtitle"] = (model != "auto") ? (res.Engine + " · " + model) : res.Engine;
            profile["engine"] = res.Engine;
            profile["base_url"] = finalUrl;
            profile["model_alias"] = model;
            if (!profile.ContainsKey("api_key")) profile["api_key"] = "";
            if (!string.IsNullOrEmpty(res.ApiKeyFile)) profile["api_key_file"] = res.ApiKeyFile;
            else if (!profile.ContainsKey("api_key_file")) profile["api_key_file"] = "";
            profile["start_cmd"] = res.StartCmd ?? "";
            profile["stop_cmd"] = res.StopCmd ?? "";
            profile["config_path"] = res.ConfigPath ?? "";
            profile["supports_reasoning_effort"] = res.SupportsReasoning;
            if (!profile.ContainsKey("default_temperature")) profile["default_temperature"] = 0.3;

            backends[res.Id] = profile;
            root["active"] = res.Id;
            AppPaths.AtomicWriteText(AppPaths.BackendJsonPath, js.Serialize(root));
            return res.Id;
        }
    }
}
