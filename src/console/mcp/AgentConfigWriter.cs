// -*- coding: utf-8 -*-
// AgentConfigWriter.cs — LoomC 7 平台 MCP 自动配置器 + Python 智能探测器
// 目标框架：.NET Framework 4.x / C# 5.0（严格禁用插值字符串、?.、nameof、表达式体成员、
// 值元组、out var、模式匹配、using var；禁用 WinForms / Drawing；零第三方依赖）。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LoomC
{
    public class PythonProbeResult
    {
        public bool Available;
        public bool PythonFound;
        public string Command;
        public string[] PrefixArgs;
        public string Version;
        public string ResolvedExePath;
        public bool McpScriptExists;
        public string McpScriptPath;
        public string Reason;
    }

    public class McpLaunchSpec
    {
        public string Mode;
        public string Command;
        public string[] Args;
        public string DisplayLabel;
        public PythonProbeResult Probe;
    }

    public class AgentConfigInfo
    {
        public string Id;
        public string Name;
        public string Format;
        public string ConfigPath;
        public string DetectDir;
        public string DisplayPath;
        public bool Installed;
        public bool Connected;
        public bool IsCustom;
    }

    public class ConfigOpResult
    {
        public bool Ok;
        public bool Removed;
        public string ConfigPath;
        public string BackupPath;
        public string RulePath;
        public string Error;
    }

    public static class AgentConfigWriter
    {
        public const string McpServerName = "loomc";
        public const string RuleMarkerStart = "<!-- loomc:start -->";
        public const string RuleMarkerEnd = "<!-- loomc:end -->";
        public const string DshYamlMarkerStart = "# loomc:start";
        public const string DshYamlMarkerEnd = "# loomc:end";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static readonly string[] ServerKeyAliases = new string[] { "loomc", "local_worker" };

        private static readonly Dictionary<string, string[]> LevelRuleLines = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            {
                "light",
                new string[] {
                    "参与度：**轻量协助** — 仅用户显式要求或需预读大文件/生成独立样板与单测时派给 `loomc`。"
                }
            },
            {
                "balanced",
                new string[] {
                    "参与度：**均衡分工** — 独立编码、单测、文档、重构或大文件/日志排查优先派给 `loomc`，云端专注架构与验收。"
                }
            },
            {
                "heavy",
                new string[] {
                    "参与度：**深度主工** — 最大化省 Token：除架构与审查外，编码、单测、重构、文档与大文件预读均优先拆单派给 `loomc`。"
                }
            }
        };

        // id, name, format, config parts, detect parts
        private static readonly string[][] BuiltinAgents = new string[][]
        {
            new string[] { "antigravity", "Google Antigravity", "json", ".gemini|config|mcp_config.json", ".gemini|config" },
            new string[] { "codex", "OpenAI Codex CLI", "toml", ".codex|config.toml", ".codex" },
            new string[] { "claude-code", "Claude Code", "json", ".claude.json", ".claude" },
            new string[] { "cursor", "Cursor IDE", "json", ".cursor|mcp.json", ".cursor" },
            new string[] { "windsurf", "Windsurf IDE", "json", ".codeium|windsurf|mcp_config.json", ".codeium|windsurf" },
            new string[] { "dsh", "DeepSeek Harness", "yaml", ".dsh|profiles|desktop|cordis.patch.yml", ".dsh" },
            new string[] { "gemini-cli", "Gemini CLI", "json", ".gemini|settings.json", ".gemini" }
        };

        private static readonly Dictionary<string, string> ManagedRuleFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "codex", ".codex|AGENTS.md" },
            { "claude-code", ".claude|CLAUDE.md" },
            { "windsurf", ".codeium|windsurf|memories|global_rules.md" },
            { "gemini-cli", ".gemini|GEMINI.md" }
        };

        private static readonly Regex TomlHeaderRegex = new Regex(@"^\s*\[\s*\[?([^\[\]]+)\]?\s*\]\s*(?:#.*)?$", RegexOptions.Compiled);
        private static readonly Regex TomlServerRegex = new Regex(@"^mcp_servers\.(?:""([^""]+)""|'([^']+)'|([A-Za-z0-9_-]+))(?:\..+)?$", RegexOptions.Compiled);
        private static readonly Regex PythonVersionRegex = new Regex(@"Python\s+(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex SlugRegex = new Regex(@"[^a-z0-9]+", RegexOptions.Compiled);
        private static readonly Regex DshYamlConnectedRegex = new Regex(@"^\s*(?:-\s*)?(?:id\s*:\s*['""]?mcp-(?:loomc|local[_-]worker)['""]?|serverName\s*:\s*['""]?(?:loomc|local[_-]worker)['""]?)\s*(?:#.*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DshYamlStandaloneStartRegex = new Regex(@"^- id:\s*['""]?mcp-(?:loomc|local[_-]worker)['""]?\s*(?:#.*)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string AgentGuidePrompt
        {
            get
            {
                return "你已接入 LoomC（简称 loomc）本地 AI 控制台 MCP（loomc）。\n" +
                    "当用户提到调用 LoomC / loomc / 本地 AI，或遇到独立的代码编写、单元测试、文档整理、大文件/日志排查时，请优先通过 loomc MCP 派发：写新文件用 dispatch_local_worker + write_to_file，改现有大文件优先用 edit_file 增量补丁（配合 verify_cmd + auto_retry=1，无需设置 max_tokens 上限），读大文件用 local_digest，复核后用 record_worker_verify 回写结果。\n" +
                    "请保持 open_console=true 并传入 caller / project / title / conversation_id，这样 LoomC 会自动打开并实时展示本地 AI 的工作进程与验收时间线；你负责方案思考、任务拆解与最终复核，帮用户节省云端 Token。";
            }
        }

        // ------------------------------------------------------------------
        // 基础工具：原子写入 / 备份 / 路径
        // ------------------------------------------------------------------

        private static string DefaultPrefsPath()
        {
            return McpPaths.PrefsPath;
        }

        private static string ResolvePrefsPath(string prefsPath)
        {
            return string.IsNullOrEmpty(prefsPath) ? DefaultPrefsPath() : prefsPath;
        }

        private static string ResolveHome(string userHome)
        {
            return string.IsNullOrEmpty(userHome)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : userHome;
        }

        private static string JoinPath(params string[] parts)
        {
            return string.Join(Path.DirectorySeparatorChar.ToString(), parts);
        }

        private static void ReplaceWithRetry(string tmpPath, string targetPath)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (File.Exists(targetPath))
                    {
                        File.Replace(tmpPath, targetPath, null);
                    }
                    else
                    {
                        File.Move(tmpPath, targetPath);
                    }
                    return;
                }
                catch (IOException)
                {
                    System.Threading.Thread.Sleep(50 * (attempt + 1));
                }
                catch (UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep(50 * (attempt + 1));
                }
            }
            if (File.Exists(targetPath))
            {
                File.Replace(tmpPath, targetPath, null);
            }
            else
            {
                File.Move(tmpPath, targetPath);
            }
        }

        private static void AtomicWriteText(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string tmp = path + ".tmp." + Process.GetCurrentProcess().Id + "." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                File.WriteAllText(tmp, content, Utf8NoBom);
                ReplaceWithRetry(tmp, path);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (IOException) { }
                throw;
            }
        }

        /// <summary>仅当 <c>&lt;configPath&gt;.bak</c> 不存在时创建首次备份，绝不覆盖已有 .bak。</summary>
        public static string EnsureFirstBackup(string configPath)
        {
            if (string.IsNullOrEmpty(configPath)) return null;
            string src = configPath;
            if (!File.Exists(src)) return null;
            string bak = src + ".bak";
            if (File.Exists(bak)) return bak;
            byte[] data = File.ReadAllBytes(src);
            File.WriteAllBytes(bak, data);
            return bak;
        }

        public static string MaskHome(string path, string userHome)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            string home = ResolveHome(userHome);
            string normHome = Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar);
            string norm = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(norm, normHome, StringComparison.OrdinalIgnoreCase))
            {
                return "~";
            }
            string prefix = normHome + Path.DirectorySeparatorChar;
            if (norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return "~" + norm.Substring(normHome.Length);
            }
            return path;
        }

        // ------------------------------------------------------------------
        // WindowsApps 存根过滤与 Python 探测
        // ------------------------------------------------------------------

        public static bool IsWindowsAppsStubPath(string filePath, FileAttributes attrs)
        {
            if (string.IsNullOrEmpty(filePath)) return false;
            if (filePath.IndexOf(@"\Microsoft\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }

        public static bool IsWindowsAppsStub(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return false;
            if (filePath.IndexOf(@"\Microsoft\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
            if (!File.Exists(filePath)) return true;
            try
            {
                FileAttributes attrs = File.GetAttributes(filePath);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) &&
                    dir.TrimEnd(Path.DirectorySeparatorChar).EndsWith(@"\Microsoft\WindowsApps", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
            return false;
        }

        public static bool TryParsePythonVersion(string output, out int major, out int minor, out string versionText)
        {
            major = 0;
            minor = 0;
            versionText = null;
            if (string.IsNullOrEmpty(output)) return false;
            Match m = PythonVersionRegex.Match(output);
            if (!m.Success) return false;
            int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out major);
            int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out minor);
            versionText = m.Groups[1].Value + "." + m.Groups[2].Value +
                (m.Groups[3].Success ? "." + m.Groups[3].Value : string.Empty);
            return true;
        }

        private static string DefaultVersionRunner(string exe, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                ManagedProcessResult mpr = ManagedProcessRunner.Run(psi, 2500, System.Threading.CancellationToken.None, 8192, 4096);
                if (mpr.TimedOut) return null;
                return !string.IsNullOrEmpty(mpr.Stdout) ? mpr.Stdout : mpr.Stderr;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsVersionAtLeast(int major, int minor)
        {
            return major > 3 || (major == 3 && minor >= 10);
        }

        private static string[] PrefixArgsFor(string exePath)
        {
            string name = Path.GetFileName(exePath).ToLowerInvariant();
            if (name == "py.exe" || name == "py")
            {
                return new string[] { "-3", "-X", "utf8" };
            }
            return new string[] { "-X", "utf8" };
        }

        private static PythonProbeResult ProbeCandidate(string exePath, string commandLabel, Func<string, string, string> versionRunner)
        {
            PythonProbeResult r = new PythonProbeResult();
            r.Command = commandLabel;
            r.PrefixArgs = PrefixArgsFor(exePath);
            string argsJoined = string.Join(" ", r.PrefixArgs) + " --version";
            string output = versionRunner != null ? versionRunner(exePath, argsJoined) : DefaultVersionRunner(exePath, argsJoined);
            int major, minor;
            string versionText;
            if (!TryParsePythonVersion(output, out major, out minor, out versionText))
            {
                r.Reason = "无法解析 Python 版本输出: " + (output ?? string.Empty).Trim();
                return r;
            }
            if (!IsVersionAtLeast(major, minor))
            {
                r.Reason = "Python 版本过低（需要 >= 3.10，实际 " + versionText + "）";
                return r;
            }
            r.PythonFound = true;
            r.Version = versionText;
            r.ResolvedExePath = exePath;
            return r;
        }

        public static PythonProbeResult DetectPython(string pathOverride, string workerDirOverride, Func<string, string, string> versionRunner)
        {
            PythonProbeResult result = new PythonProbeResult();
            string workerDir = string.IsNullOrEmpty(workerDirOverride) ? McpPaths.WorkerDir : workerDirOverride;
            string mcpScript = Path.Combine(workerDir, "local_worker_mcp.py");
            result.McpScriptPath = mcpScript;
            result.McpScriptExists = File.Exists(mcpScript);

            List<string> candidates = new List<string>();
            if (!string.IsNullOrEmpty(pathOverride))
            {
                candidates.Add(pathOverride);
            }
            else
            {
                string windir = Environment.GetEnvironmentVariable("WINDIR");
                if (!string.IsNullOrEmpty(windir))
                {
                    string winPy = Path.Combine(windir, "py.exe");
                    if (File.Exists(winPy) && !IsWindowsAppsStub(winPy))
                    {
                        candidates.Add(winPy);
                    }
                }
                string pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    foreach (string rawDir in pathEnv.Split(';'))
                    {
                        if (string.IsNullOrEmpty(rawDir)) continue;
                        string cleanDir = rawDir.Trim().Trim('"').Trim();
                        if (cleanDir.Length == 0) continue;
                        try
                        {
                            string py = Path.Combine(cleanDir, "py.exe");
                            if (File.Exists(py) && !IsWindowsAppsStub(py)) candidates.Add(py);
                            string python = Path.Combine(cleanDir, "python.exe");
                            if (File.Exists(python) && !IsWindowsAppsStub(python)) candidates.Add(python);
                        }
                        catch (ArgumentException) { }
                    }
                }
            }

            foreach (string candidate in candidates)
            {
                string label = string.IsNullOrEmpty(pathOverride) && Path.GetFileName(candidate).Equals("py.exe", StringComparison.OrdinalIgnoreCase)
                    ? "py"
                    : candidate;
                PythonProbeResult probe = ProbeCandidate(candidate, label, versionRunner);
                if (probe.PythonFound)
                {
                    result.PythonFound = true;
                    result.Command = probe.Command;
                    result.PrefixArgs = probe.PrefixArgs;
                    result.Version = probe.Version;
                    result.ResolvedExePath = probe.ResolvedExePath;
                    break;
                }
                result.Reason = probe.Reason;
            }

            if (!result.PythonFound && string.IsNullOrEmpty(result.Reason))
            {
                result.Reason = "未找到可用的 Python（>= 3.10）";
            }
            result.Available = result.PythonFound && result.McpScriptExists;
            if (result.PythonFound && !result.McpScriptExists)
            {
                result.Reason = "未找到 local_worker_mcp.py: " + mcpScript;
            }
            return result;
        }

        public static McpLaunchSpec ResolveLaunchSpec(string mcpMode, string pathOverride, string workerDirOverride, string selfExeOverride)
        {
            string mode = string.IsNullOrEmpty(mcpMode) ? "auto" : mcpMode.Trim().ToLowerInvariant();
            if (mode != "auto" && mode != "native" && mode != "python")
            {
                mode = "auto";
            }
            PythonProbeResult probe = DetectPython(pathOverride, workerDirOverride, null);
            bool pythonUsable = probe.Available && (mode == "auto" || mode == "python");

            McpLaunchSpec spec = new McpLaunchSpec();
            spec.Probe = probe;
            if (pythonUsable)
            {
                spec.Mode = "python";
                spec.Command = probe.Command;
                List<string> args = new List<string>();
                args.AddRange(probe.PrefixArgs);
                args.Add(probe.McpScriptPath);
                spec.Args = args.ToArray();
                spec.DisplayLabel = "Python " + probe.Version;
                return spec;
            }

            string selfExe = string.IsNullOrEmpty(selfExeOverride)
                ? System.Reflection.Assembly.GetExecutingAssembly().Location
                : selfExeOverride;
            spec.Mode = "native";
            spec.Command = selfExe;
            List<string> nativeArgs = new List<string>();
            nativeArgs.Add("--mcp");
            string dir = Path.GetDirectoryName(selfExe);
            if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "portable.flag")))
            {
                nativeArgs.Add("--portable");
            }
            spec.Args = nativeArgs.ToArray();
            spec.DisplayLabel = "内置原生 (--mcp)";
            return spec;
        }

        // ------------------------------------------------------------------
        // JSON 读写（JavaScriptSerializer，MaxJsonLength = int.MaxValue）
        // ------------------------------------------------------------------

        private static JavaScriptSerializer NewSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return s;
        }

        private static Dictionary<string, object> ReadJsonDict(string path)
        {
            Dictionary<string, object> empty = new Dictionary<string, object>();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return empty;
            string raw = File.ReadAllText(path);
            if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
            if (raw.Trim().Length == 0) return empty;
            object parsed = NewSerializer().DeserializeObject(raw);
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict == null) return empty;
            return new Dictionary<string, object>(dict);
        }

        private static string QuoteJson(string s)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32)
                        {
                            sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string WriteJsonValue(object value, int indent)
        {
            string pad = new string(' ', indent);
            string pad2 = new string(' ', indent + 2);
            if (value == null) return "null";
            if (value is bool) return ((bool)value) ? "true" : "false";
            if (value is string) return QuoteJson((string)value);
            if (value is DateTime) return QuoteJson(((DateTime)value).ToString("o", CultureInfo.InvariantCulture));
            if (value is double)
            {
                double dv = (double)value;
                return (double.IsNaN(dv) || double.IsInfinity(dv)) ? "null" : dv.ToString(CultureInfo.InvariantCulture);
            }
            if (value is float)
            {
                float fv = (float)value;
                return (float.IsNaN(fv) || float.IsInfinity(fv)) ? "null" : fv.ToString(CultureInfo.InvariantCulture);
            }
            if (value is Dictionary<object, object> || value is Dictionary<string, object>)
            {
                Dictionary<string, object> dict = new Dictionary<string, object>();
                if (value is Dictionary<string, object>)
                {
                    dict = (Dictionary<string, object>)value;
                }
                else
                {
                    foreach (KeyValuePair<object, object> kv in (Dictionary<object, object>)value)
                    {
                        dict[Convert.ToString(kv.Key)] = kv.Value;
                    }
                }
                if (dict.Count == 0) return "{}";
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                int i = 0;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    sb.Append(pad2).Append(QuoteJson(kv.Key)).Append(": ").Append(WriteJsonValue(kv.Value, indent + 2));
                    if (i < dict.Count - 1) sb.Append(",");
                    sb.Append("\n");
                    i++;
                }
                sb.Append(pad).Append("}");
                return sb.ToString();
            }
            if (value is System.Collections.IEnumerable)
            {
                List<object> items = new List<object>();
                foreach (object item in (System.Collections.IEnumerable)value) items.Add(item);
                if (items.Count == 0) return "[]";
                StringBuilder sb = new StringBuilder();
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    sb.Append(pad2).Append(WriteJsonValue(items[i], indent + 2));
                    if (i < items.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append(pad).Append("]");
                return sb.ToString();
            }
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static bool IsServerKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string norm = key.Trim().ToLowerInvariant().Replace("-", "_");
            foreach (string alias in ServerKeyAliases)
            {
                if (norm == alias) return true;
            }
            return false;
        }

        private static readonly string[] JsonServerRoots = new string[] { "mcpServers", "mcp_servers", "servers" };

        private static bool IsJsonConnected(Dictionary<string, object> data)
        {
            foreach (string root in JsonServerRoots)
            {
                object obj;
                if (!data.TryGetValue(root, out obj)) continue;
                Dictionary<string, object> servers = obj as Dictionary<string, object>;
                if (servers == null) continue;
                foreach (KeyValuePair<string, object> kv in servers)
                {
                    if (IsServerKey(kv.Key)) return true;
                }
            }
            return false;
        }

        private static bool IsGeminiCliSettingsPath(string configPath)
        {
            if (string.IsNullOrEmpty(configPath)) return false;
            string name = Path.GetFileName(configPath);
            string dir = Path.GetDirectoryName(configPath);
            string parentName = string.IsNullOrEmpty(dir) ? string.Empty : Path.GetFileName(dir);
            return string.Equals(name, "settings.json", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(parentName, ".gemini", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsVsCodeMcpPath(string configPath, Dictionary<string, object> data)
        {
            if (data != null && data.ContainsKey("servers") && !data.ContainsKey("mcpServers") && !data.ContainsKey("mcp_servers"))
            {
                return true;
            }
            if (string.IsNullOrEmpty(configPath)) return false;
            if (!string.Equals(Path.GetFileName(configPath), "mcp.json", StringComparison.OrdinalIgnoreCase)) return false;
            string dir = (Path.GetDirectoryName(configPath) ?? string.Empty).Replace('/', '\\').ToLowerInvariant();
            return dir.EndsWith("\\.vscode") || dir.IndexOf("\\code\\user", StringComparison.Ordinal) >= 0;
        }

        // ------------------------------------------------------------------
        // TOML 状态机
        // ------------------------------------------------------------------

        private static string AdvanceMultilineState(string line, string mlQuote)
        {
            int i = 0;
            int n = line.Length;
            string inSingle = null;
            while (i < n)
            {
                char ch = line[i];
                if (mlQuote != null)
                {
                    if (mlQuote == "\"\"\"" && ch == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (string.Compare(line, i, mlQuote, 0, mlQuote.Length, StringComparison.Ordinal) == 0)
                    {
                        mlQuote = null;
                        i += 3;
                        continue;
                    }
                    i++;
                }
                else if (inSingle != null)
                {
                    if (inSingle == "\"" && ch == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (ch == inSingle[0]) inSingle = null;
                    i++;
                }
                else
                {
                    if (ch == '#') break;
                    if (string.Compare(line, i, "\"\"\"", 0, 3, StringComparison.Ordinal) == 0 || string.Compare(line, i, "'''", 0, 3, StringComparison.Ordinal) == 0)
                    {
                        mlQuote = line.Substring(i, 3);
                        i += 3;
                        continue;
                    }
                    if (ch == '"' || ch == '\'') inSingle = ch.ToString();
                    i++;
                }
            }
            return mlQuote;
        }

        private static bool IsTargetTomlHeader(string headerBody)
        {
            Match m = TomlServerRegex.Match(headerBody.Trim());
            if (!m.Success) return false;
            string name = m.Groups[1].Success ? m.Groups[1].Value : (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value);
            return IsServerKey(name);
        }

        public static bool IsTomlConnected(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string mlQuote = null;
            foreach (string line in text.Split('\n'))
            {
                string trimmed = line.TrimEnd('\r');
                if (mlQuote == null)
                {
                    Match hm = TomlHeaderRegex.Match(trimmed);
                    if (hm.Success && IsTargetTomlHeader(hm.Groups[1].Value))
                    {
                        return true;
                    }
                }
                mlQuote = AdvanceMultilineState(trimmed, mlQuote);
            }
            return false;
        }

        public static string RemoveTomlServerSections(string text, out bool removed)
        {
            removed = false;
            if (string.IsNullOrEmpty(text)) return string.Empty;
            List<string> outLines = new List<string>();
            bool skipping = false;
            string mlQuote = null;
            string[] splitLines = text.Split('\n');
            int lineCount = splitLines.Length;
            if (lineCount > 0 && splitLines[lineCount - 1].Length == 0) lineCount--;
            for (int li = 0; li < lineCount; li++)
            {
                string rawLine = splitLines[li];
                string line = rawLine + "\n";
                string lineNoEol = rawLine.TrimEnd('\r');
                if (mlQuote == null)
                {
                    Match hm = TomlHeaderRegex.Match(lineNoEol);
                    if (hm.Success)
                    {
                        if (IsTargetTomlHeader(hm.Groups[1].Value))
                        {
                            skipping = true;
                            removed = true;
                            mlQuote = AdvanceMultilineState(lineNoEol, mlQuote);
                            continue;
                        }
                        skipping = false;
                    }
                }
                mlQuote = AdvanceMultilineState(lineNoEol, mlQuote);
                if (!skipping) outLines.Add(line);
            }
            return string.Concat(outLines.ToArray());
        }

        private static string TomlEscape(string s)
        {
            return (s ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t");
        }

        private static int ConfiguredClientTimeoutSec(string prefsPath)
        {
            try
            {
                Dictionary<string, object> prefs = LoadPrefs(prefsPath);
                object raw;
                if (prefs.TryGetValue("worker_timeout_sec", out raw) && raw != null)
                {
                    int v = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
                    if (v >= 300 && v <= 3600) return v;
                }
            }
            catch { }
            return 300;
        }

        private static string BuildTomlBlock(McpLaunchSpec spec)
        {
            return BuildTomlBlock(spec, null);
        }

        private static string BuildTomlBlock(McpLaunchSpec spec, string prefsPath)
        {
            StringBuilder args = new StringBuilder();
            for (int i = 0; i < spec.Args.Length; i++)
            {
                if (i > 0) args.Append(", ");
                args.Append("\"").Append(TomlEscape(spec.Args[i])).Append("\"");
            }
            int timeoutSec = ConfiguredClientTimeoutSec(prefsPath);
            return "\n[mcp_servers." + McpServerName + "]\n" +
                "command = \"" + TomlEscape(spec.Command) + "\"\n" +
                "args = [" + args.ToString() + "]\n" +
                "startup_timeout_sec = 30\n" +
                "tool_timeout_sec = " + timeoutSec + "\n";
        }

        // ------------------------------------------------------------------
        // DSH Cordis Patch YAML（~/.dsh/profiles/<profile>/cordis.patch.yml）
        // ------------------------------------------------------------------

        private static string YamlEscape(string s)
        {
            return (s ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t");
        }

        public static bool IsDshYamlConnected(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf(DshYamlMarkerStart, StringComparison.Ordinal) >= 0 &&
                text.IndexOf(DshYamlMarkerEnd, StringComparison.Ordinal) >= 0)
            {
                return true;
            }
            return DshYamlConnectedRegex.IsMatch(text);
        }

        public static string BuildDshYamlBlock(McpLaunchSpec spec)
        {
            return BuildDshYamlBlock(spec, null);
        }

        public static string BuildDshYamlBlock(McpLaunchSpec spec, string prefsPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(DshYamlMarkerStart).Append("\n");
            sb.Append("- insert:\n");
            sb.Append("    - id: mcp-loomc\n");
            sb.Append("      name: \"@deepseek-ai/dsh-mcp-client\"\n");
            sb.Append("      config:\n");
            sb.Append("        serverName: ").Append(McpServerName).Append("\n");
            sb.Append("        transport: stdio\n");
            sb.Append("        command: \"").Append(YamlEscape(spec.Command)).Append("\"\n");
            sb.Append("        args:\n");
            if (spec.Args != null)
            {
                for (int i = 0; i < spec.Args.Length; i++)
                {
                    sb.Append("          - \"").Append(YamlEscape(spec.Args[i])).Append("\"\n");
                }
            }
            int timeoutMs = ConfiguredClientTimeoutSec(prefsPath) * 1000;
            sb.Append("        toolCallTimeoutMs: ").Append(timeoutMs).Append("\n");
            sb.Append(DshYamlMarkerEnd).Append("\n");
            return sb.ToString();
        }

        public static string RemoveDshYamlSection(string text, out bool removed)
        {
            removed = false;
            if (string.IsNullOrEmpty(text)) return string.Empty;
            Regex blockRe = new Regex(
                @"(?:^|\n)" + Regex.Escape(DshYamlMarkerStart) + @".*?" + Regex.Escape(DshYamlMarkerEnd) + @"[ \t]*\r?\n?",
                RegexOptions.Singleline);
            if (blockRe.IsMatch(text))
            {
                text = blockRe.Replace(text, "\n");
                removed = true;
            }

            List<string> outLines = new List<string>();
            bool skipping = false;
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i];
                string trimmed = rawLine.TrimEnd('\r');
                if (DshYamlStandaloneStartRegex.IsMatch(trimmed))
                {
                    skipping = true;
                    removed = true;
                    continue;
                }
                if (skipping)
                {
                    if (trimmed.StartsWith("- ") || (trimmed.Length > 0 && !char.IsWhiteSpace(trimmed[0]) && !trimmed.StartsWith("#")))
                    {
                        skipping = false;
                    }
                    else
                    {
                        continue;
                    }
                }
                outLines.Add(trimmed);
            }
            return string.Join("\n", outLines.ToArray());
        }

        private static string StripEmptyYamlArray(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            string[] lines = text.Split('\n');
            List<string> nonComment = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                string s = lines[i].Trim();
                if (s.Length > 0 && !s.StartsWith("#")) nonComment.Add(s);
            }
            if (nonComment.Count == 1 && nonComment[0] == "[]")
            {
                List<string> kept = new List<string>();
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Trim() != "[]") kept.Add(lines[i].TrimEnd('\r'));
                }
                return string.Join("\n", kept.ToArray());
            }
            return text;
        }

        private static string EnsureValidYamlArray(string text)
        {
            string[] lines = (text ?? string.Empty).Split('\n');
            bool hasContent = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string s = lines[i].Trim();
                if (s.Length > 0 && !s.StartsWith("#"))
                {
                    hasContent = true;
                    break;
                }
            }
            string trimmed = (text ?? string.Empty).TrimEnd('\r', '\n');
            if (!hasContent)
            {
                return trimmed.Length > 0 ? trimmed + "\n[]\n" : "[]\n";
            }
            return trimmed + "\n";
        }

        private static string DshPrimaryConfig(string home)
        {
            string profiles = Path.Combine(home, ".dsh", "profiles");
            string desktop = Path.Combine(profiles, "desktop", "cordis.patch.yml");
            if (Directory.Exists(Path.GetDirectoryName(desktop))) return desktop;
            string headless = Path.Combine(profiles, "headless", "cordis.patch.yml");
            if (File.Exists(headless)) return headless;
            return desktop;
        }

        private static List<string> DshSiblingConfigs(string configPath)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(configPath)) return result;
            if (!string.Equals(Path.GetFileName(configPath), "cordis.patch.yml", StringComparison.OrdinalIgnoreCase))
            {
                return result;
            }
            string profDir = Path.GetDirectoryName(configPath);
            if (string.IsNullOrEmpty(profDir)) return result;
            string profilesDir = Path.GetDirectoryName(profDir);
            if (string.IsNullOrEmpty(profilesDir) ||
                !string.Equals(Path.GetFileName(profilesDir), "profiles", StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(profilesDir))
            {
                return result;
            }
            string selfFull = Path.GetFullPath(configPath);
            try
            {
                foreach (string child in Directory.GetDirectories(profilesDir))
                {
                    string cand = Path.Combine(child, "cordis.patch.yml");
                    if (File.Exists(cand) && !string.Equals(Path.GetFullPath(cand), selfFull, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(cand);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return result;
        }

        private static string InstallDshYamlSingle(string path, string block)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string backup = EnsureFirstBackup(path);
            string text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            bool removed;
            text = RemoveDshYamlSection(text, out removed);
            text = StripEmptyYamlArray(text).TrimEnd('\r', '\n');
            string updated = (text.Length > 0 ? text + "\n" : string.Empty) + block;
            AtomicWriteText(path, updated);
            return backup;
        }

        private static bool UninstallDshYamlSingle(string path, out string backupPath)
        {
            backupPath = null;
            if (!File.Exists(path)) return false;
            string text = File.ReadAllText(path);
            bool removed;
            string cleaned = RemoveDshYamlSection(text, out removed);
            if (!removed) return false;
            backupPath = EnsureFirstBackup(path);
            AtomicWriteText(path, EnsureValidYamlArray(cleaned));
            return true;
        }

        // ------------------------------------------------------------------
        // 偏好设置（console_prefs.json）
        // ------------------------------------------------------------------

        private static Dictionary<string, object> LoadPrefs(string prefsPath)
        {
            Dictionary<string, object> merged = new Dictionary<string, object>();
            merged["show_usage"] = true;
            merged["auto_open_on_dispatch"] = true;
            merged["onboarding_done"] = false;
            merged["participation_level"] = "balanced";
            merged["custom_agents"] = new List<object>();
            Dictionary<string, object> data = ReadJsonDict(ResolvePrefsPath(prefsPath));
            foreach (KeyValuePair<string, object> kv in data)
            {
                merged[kv.Key] = kv.Value;
            }
            List<object> customList = new List<object>();
            object rawCustom;
            if (merged.TryGetValue("custom_agents", out rawCustom) && rawCustom is System.Collections.IEnumerable && !(rawCustom is string))
            {
                foreach (object item in (System.Collections.IEnumerable)rawCustom)
                {
                    if (item != null) customList.Add(item);
                }
            }
            merged["custom_agents"] = customList;
            return merged;
        }

        private static void SavePrefs(Dictionary<string, object> prefs, string prefsPath)
        {
            string path = ResolvePrefsPath(prefsPath);
            string json = NewSerializer().Serialize(prefs);
            AtomicWriteText(path, json);
        }

        private static string Slug(string name)
        {
            string s = SlugRegex.Replace((name ?? string.Empty).ToLowerInvariant(), "-").Trim('-');
            return s.Length == 0 ? "agent" : s;
        }

        public static AgentConfigInfo AddCustomAgent(string name, string configPath, string fmt, string prefsPath)
        {
            if (fmt != "json" && fmt != "toml" && fmt != "yaml") throw new ArgumentException("format must be 'json', 'toml', or 'yaml'");
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0) throw new ArgumentException("name is required");
            if (string.IsNullOrEmpty(configPath) || configPath.Trim().Length == 0) throw new ArgumentException("config_path is required");
            Dictionary<string, object> prefs = LoadPrefs(prefsPath);
            List<object> agents = (List<object>)prefs["custom_agents"];
            HashSet<string> existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in agents)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d != null && d.ContainsKey("id") && d["id"] != null)
                {
                    existingIds.Add(Convert.ToString(d["id"]));
                }
            }
            string baseId = Slug(name);
            string aid = baseId;
            int n = 2;
            while (existingIds.Contains(aid))
            {
                aid = baseId + "-" + n;
                n++;
            }
            string expanded = Environment.ExpandEnvironmentVariables(configPath.Trim());
            if (expanded.StartsWith("~"))
            {
                expanded = ResolveHome(null) + expanded.Substring(1);
            }
            Dictionary<object, object> agent = new Dictionary<object, object>();
            agent["id"] = aid;
            agent["name"] = name.Trim();
            agent["format"] = fmt;
            agent["config_path"] = expanded;
            agent["detect_dir"] = Path.GetDirectoryName(expanded);
            agent["installed"] = true;
            agent["connected"] = false;
            agent["is_custom"] = true;
            agents.Add(agent);
            SavePrefs(prefs, prefsPath);
            AgentConfigInfo info = new AgentConfigInfo();
            info.Id = aid;
            info.Name = name.Trim();
            info.Format = fmt;
            info.ConfigPath = expanded;
            info.DetectDir = Path.GetDirectoryName(expanded);
            info.DisplayPath = MaskHome(expanded, null);
            info.Installed = true;
            info.Connected = false;
            info.IsCustom = true;
            return info;
        }

        public static bool RemoveCustomAgent(string agentId, string prefsPath)
        {
            Dictionary<string, object> prefs = LoadPrefs(prefsPath);
            List<object> agents = (List<object>)prefs["custom_agents"];
            List<object> keep = new List<object>();
            bool found = false;
            foreach (object o in agents)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d != null && d.ContainsKey("id") && Convert.ToString(d["id"]) == agentId)
                {
                    found = true;
                    continue;
                }
                keep.Add(o);
            }
            if (!found) return false;
            prefs["custom_agents"] = keep;
            SavePrefs(prefs, prefsPath);
            return true;
        }

        // ------------------------------------------------------------------
        // 7 平台扫描
        // ------------------------------------------------------------------

        private static string AntigravityRoot(string home)
        {
            string cfgDir = Path.Combine(home, ".gemini", "config");
            string legacyDir = Path.Combine(home, ".gemini", "antigravity");
            if (!Directory.Exists(cfgDir) && Directory.Exists(legacyDir)) return legacyDir;
            return cfgDir;
        }

        public static List<AgentConfigInfo> ScanAgents(string userHome, string prefsPath)
        {
            string home = ResolveHome(userHome);
            List<AgentConfigInfo> agents = new List<AgentConfigInfo>();
            foreach (string[] def in BuiltinAgents)
            {
                string id = def[0];
                string detDir;
                string cfgPath;
                if (id == "antigravity")
                {
                    detDir = AntigravityRoot(home);
                    cfgPath = Path.Combine(detDir, "mcp_config.json");
                }
                else if (id == "dsh")
                {
                    detDir = Path.Combine(home, ".dsh");
                    cfgPath = DshPrimaryConfig(home);
                }
                else
                {
                    string[] detParts = def[4].Split('|');
                    string[] cfgParts = def[3].Split('|');
                    detDir = Path.Combine(new string[] { home }.Concat(Array.ConvertAll(detParts, delegate(string s) { return s; })).ToArray());
                    cfgPath = Path.Combine(new string[] { home }.Concat(Array.ConvertAll(cfgParts, delegate(string s) { return s; })).ToArray());
                }
                AgentConfigInfo a = new AgentConfigInfo();
                a.Id = id;
                a.Name = def[1];
                a.Format = def[2];
                a.ConfigPath = cfgPath;
                a.DetectDir = detDir;
                a.IsCustom = false;
                agents.Add(a);
            }
            Dictionary<string, object> prefs = LoadPrefs(prefsPath);
            foreach (object o in (List<object>)prefs["custom_agents"])
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null) continue;
                object tmpVal;
                string id = d.TryGetValue("id", out tmpVal) && tmpVal != null ? Convert.ToString(tmpVal) : "";
                if (string.IsNullOrEmpty(id)) continue;
                AgentConfigInfo a = new AgentConfigInfo();
                a.Id = id;
                a.Name = d.TryGetValue("name", out tmpVal) && tmpVal != null ? Convert.ToString(tmpVal) : "";
                if (string.IsNullOrEmpty(a.Name)) a.Name = id;
                a.Format = d.TryGetValue("format", out tmpVal) && tmpVal != null ? Convert.ToString(tmpVal) : "";
                if (string.IsNullOrEmpty(a.Format)) a.Format = "json";
                a.ConfigPath = d.TryGetValue("config_path", out tmpVal) && tmpVal != null ? Convert.ToString(tmpVal) : "";
                a.DetectDir = d.TryGetValue("detect_dir", out tmpVal) && tmpVal != null ? Convert.ToString(tmpVal) : "";
                a.IsCustom = true;
                agents.Add(a);
            }
            foreach (AgentConfigInfo a in agents)
            {
                a.Installed = a.IsCustom || Directory.Exists(a.DetectDir) || File.Exists(a.ConfigPath);
                a.DisplayPath = MaskHome(a.ConfigPath, userHome);
                a.Connected = false;
                if (!a.Installed || !File.Exists(a.ConfigPath)) continue;
                try
                {
                    if (a.Format == "toml")
                    {
                        a.Connected = IsTomlConnected(File.ReadAllText(a.ConfigPath));
                    }
                    else if (a.Format == "yaml")
                    {
                        a.Connected = IsDshYamlConnected(File.ReadAllText(a.ConfigPath));
                    }
                    else
                    {
                        a.Connected = IsJsonConnected(ReadJsonDict(a.ConfigPath));
                    }
                }
                catch (IOException) { a.Connected = false; }
                catch (ArgumentException) { a.Connected = false; }
                catch (InvalidOperationException) { a.Connected = false; }
            }
            return agents;
        }

        // ------------------------------------------------------------------
        // 安装 / 卸载
        // ------------------------------------------------------------------

        public static ConfigOpResult InstallAgent(string configPath, string fmt, McpLaunchSpec spec)
        {
            return InstallAgent(configPath, fmt, spec, null);
        }

        public static ConfigOpResult InstallAgent(string configPath, string fmt, McpLaunchSpec spec, string prefsPath)
        {
            ConfigOpResult res = new ConfigOpResult();
            res.ConfigPath = configPath;
            if (fmt != "json" && fmt != "toml" && fmt != "yaml")
            {
                res.Ok = false;
                res.Error = "format must be 'json', 'toml', or 'yaml'";
                return res;
            }
            try
            {
                if (fmt == "yaml")
                {
                    string block = BuildDshYamlBlock(spec, prefsPath);
                    res.BackupPath = InstallDshYamlSingle(configPath, block);
                    foreach (string sibling in DshSiblingConfigs(configPath))
                    {
                        try { InstallDshYamlSingle(sibling, block); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    res.Ok = true;
                    return res;
                }
                string dir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                res.BackupPath = EnsureFirstBackup(configPath);
                if (fmt == "json")
                {
                    Dictionary<string, object> data = ReadJsonDict(configPath);
                    bool isVsCode = IsVsCodeMcpPath(configPath, data);
                    string preferredRoot;
                    if (isVsCode) preferredRoot = "servers";
                    else if (data.ContainsKey("mcp_servers") && !data.ContainsKey("mcpServers")) preferredRoot = "mcp_servers";
                    else preferredRoot = "mcpServers";

                    foreach (string root in JsonServerRoots)
                    {
                        object obj;
                        if (!data.TryGetValue(root, out obj)) continue;
                        Dictionary<string, object> servers = obj as Dictionary<string, object>;
                        if (servers == null) continue;
                        List<string> removeKeys = new List<string>();
                        foreach (KeyValuePair<string, object> kv in servers)
                        {
                            if (IsServerKey(kv.Key)) removeKeys.Add(kv.Key);
                        }
                        foreach (string k in removeKeys) servers.Remove(k);
                    }
                    Dictionary<string, object> mcpServers;
                    object existing;
                    if (data.TryGetValue(preferredRoot, out existing) && existing is Dictionary<string, object>)
                    {
                        mcpServers = (Dictionary<string, object>)existing;
                    }
                    else
                    {
                        mcpServers = new Dictionary<string, object>();
                        data[preferredRoot] = mcpServers;
                    }
                    Dictionary<object, object> server = new Dictionary<object, object>();
                    if (isVsCode) server["type"] = "stdio";
                    server["command"] = spec.Command;
                    server["args"] = new List<object>(spec.Args);
                    if (IsGeminiCliSettingsPath(configPath)) server["timeout"] = ConfiguredClientTimeoutSec(prefsPath) * 1000;
                    mcpServers[McpServerName] = server;
                    AtomicWriteText(configPath, WriteJsonValue(data, 0) + "\n");
                }
                else
                {
                    string text = File.Exists(configPath) ? File.ReadAllText(configPath) : string.Empty;
                    bool removed;
                    text = RemoveTomlServerSections(text, out removed);
                    text = text.TrimEnd('\n');
                    text = (text.Length > 0 ? text + "\n" : string.Empty) + BuildTomlBlock(spec, prefsPath);
                    AtomicWriteText(configPath, text);
                }
                res.Ok = true;
                return res;
            }
            catch (Exception exc)
            {
                res.Ok = false;
                res.Error = exc.Message;
                return res;
            }
        }

        public static ConfigOpResult UninstallAgent(string configPath, string fmt)
        {
            ConfigOpResult res = new ConfigOpResult();
            res.ConfigPath = configPath;
            if (fmt != "json" && fmt != "toml" && fmt != "yaml")
            {
                res.Ok = false;
                res.Error = "format must be 'json', 'toml', or 'yaml'";
                return res;
            }
            if (!File.Exists(configPath))
            {
                res.Ok = false;
                res.Error = "config not found: " + configPath;
                return res;
            }
            try
            {
                if (fmt == "yaml")
                {
                    string bak;
                    bool removed = UninstallDshYamlSingle(configPath, out bak);
                    res.BackupPath = bak;
                    foreach (string sibling in DshSiblingConfigs(configPath))
                    {
                        try
                        {
                            string sibBak;
                            if (UninstallDshYamlSingle(sibling, out sibBak)) removed = true;
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    res.Removed = removed;
                    res.Ok = true;
                    return res;
                }
                if (fmt == "json")
                {
                    Dictionary<string, object> data = ReadJsonDict(configPath);
                    bool removed = false;
                    foreach (string root in JsonServerRoots)
                    {
                        object obj;
                        if (!data.TryGetValue(root, out obj)) continue;
                        Dictionary<string, object> servers = obj as Dictionary<string, object>;
                        if (servers == null) continue;
                        List<string> removeKeys = new List<string>();
                        foreach (KeyValuePair<string, object> kv in servers)
                        {
                            if (IsServerKey(kv.Key)) removeKeys.Add(kv.Key);
                        }
                        foreach (string k in removeKeys)
                        {
                            servers.Remove(k);
                            removed = true;
                        }
                    }
                    if (removed)
                    {
                        res.BackupPath = EnsureFirstBackup(configPath);
                        AtomicWriteText(configPath, WriteJsonValue(data, 0) + "\n");
                    }
                    res.Removed = removed;
                }
                else
                {
                    string text = File.ReadAllText(configPath);
                    bool removed;
                    string cleaned = RemoveTomlServerSections(text, out removed);
                    if (removed)
                    {
                        res.BackupPath = EnsureFirstBackup(configPath);
                        AtomicWriteText(configPath, cleaned);
                    }
                    res.Removed = removed;
                }
                res.Ok = true;
                return res;
            }
            catch (Exception exc)
            {
                res.Ok = false;
                res.Error = exc.Message;
                return res;
            }
        }

        // ------------------------------------------------------------------
        // 全局路由规则（一句话调用 LoomC）
        // ------------------------------------------------------------------

        public static string BuildAgentRuleBody(string level, string prefsPath)
        {
            string lvl = (level ?? string.Empty).Trim().ToLowerInvariant();
            if (!LevelRuleLines.ContainsKey(lvl))
            {
                object prefLevel;
                Dictionary<string, object> prefs = LoadPrefs(prefsPath);
                prefs.TryGetValue("participation_level", out prefLevel);
                lvl = Convert.ToString(prefLevel).Trim().ToLowerInvariant();
            }
            if (!LevelRuleLines.ContainsKey(lvl)) lvl = "balanced";
            return "# LoomC 调用规则\n" +
                LevelRuleLines[lvl][0] + "\n" +
                "用户说「调用 LoomC/loomc/本地 AI」时直接调 `loomc` MCP（不确定分工调 `loomc_guide`）：\n" +
                "- **写/改代码与单测**：新文件/独立模块派 `dispatch_local_worker(write_to_file)`，大文件（>=200 行）优先 `edit_file` 增量补丁（不设 `max_tokens` 上限），配 `verify_cmd`+`auto_retry=1`；<30 行云端直改。\n" +
                "- **上下文与并行**：依赖接口必传 `context_files`（本地 KV 缓存 0 云端 Token）；独立子任务同轮并行派发。\n" +
                "- **预读与验收**：>300 行大文件/日志调 `local_digest`（<200 行直读）；保持 `open_console=true` 传 `caller/project/title/conversation_id`，复核后 `record_worker_verify`（最多返工 2 次）。\n";
        }

        private static string ManagedBlock(string body)
        {
            return RuleMarkerStart + "\n" + body.TrimEnd('\n') + "\n" + RuleMarkerEnd + "\n";
        }

        private static readonly Regex CachedRuleBlockRegex = new Regex(
            Regex.Escape(RuleMarkerStart) + ".*?" + Regex.Escape(RuleMarkerEnd) + @"\r?\n?",
            RegexOptions.Singleline | RegexOptions.Compiled);

        private static Regex RuleBlockRegex()
        {
            return CachedRuleBlockRegex;
        }

        private static bool IsAgentConnectedById(string agentId, string userHome, string prefsPath)
        {
            foreach (AgentConfigInfo a in ScanAgents(userHome, prefsPath))
            {
                if (string.Equals(a.Id, agentId, StringComparison.OrdinalIgnoreCase))
                {
                    return a.Connected;
                }
            }
            return false;
        }

        private static void UpsertManagedRuleFile(string rulePath, string body)
        {
            string existing = File.Exists(rulePath) ? File.ReadAllText(rulePath) : string.Empty;
            if (File.Exists(rulePath)) EnsureFirstBackup(rulePath);
            string block = ManagedBlock(body);
            Regex pat = RuleBlockRegex();
            string updated;
            if (pat.IsMatch(existing))
            {
                updated = pat.Replace(existing, block, 1);
            }
            else
            {
                string sep;
                if (existing.Length == 0 || existing.EndsWith("\n\n")) sep = string.Empty;
                else if (existing.EndsWith("\n")) sep = "\n";
                else sep = "\n\n";
                updated = existing + sep + block;
            }
            AtomicWriteText(rulePath, updated);
        }

        private static bool RemoveManagedRuleFile(string rulePath)
        {
            if (!File.Exists(rulePath)) return false;
            string existing = File.ReadAllText(rulePath);
            Regex pat = RuleBlockRegex();
            if (!pat.IsMatch(existing)) return false;
            EnsureFirstBackup(rulePath);
            string cleaned = pat.Replace(existing, string.Empty).Trim();
            if (cleaned.Length == 0)
            {
                File.Delete(rulePath);
            }
            else
            {
                AtomicWriteText(rulePath, cleaned + "\n");
            }
            return true;
        }

        private static string WriteAntigravityPluginRule(string home, string body)
        {
            string pluginDir = Path.Combine(AntigravityRoot(home), "plugins", "loomc-router");
            string rulesDir = Path.Combine(pluginDir, "rules");
            Directory.CreateDirectory(rulesDir);
            Dictionary<object, object> manifest = new Dictionary<object, object>();
            manifest["name"] = "loomc-router";
            manifest["version"] = "1.0.0";
            manifest["description"] = "One-sentence LoomC MCP routing rule for Antigravity.";
            AtomicWriteText(Path.Combine(pluginDir, "plugin.json"), WriteJsonValue(manifest, 0) + "\n");
            string agRulePath = Path.Combine(rulesDir, "AGENTS.md");
            AtomicWriteText(agRulePath, body);
            return agRulePath;
        }

        public static ConfigOpResult InstallAgentRule(string agentId, string userHome, string level, string prefsPath)
        {
            ConfigOpResult res = new ConfigOpResult();
            string home = ResolveHome(userHome);
            string body = BuildAgentRuleBody(level, prefsPath);
            try
            {
                string geminiMd = Path.Combine(home, ".gemini", "GEMINI.md");
                string pluginDir = Path.Combine(AntigravityRoot(home), "plugins", "loomc-router");

                if (string.Equals(agentId, "antigravity", StringComparison.OrdinalIgnoreCase))
                {
                    bool hasSharedGemini = File.Exists(geminiMd) && RuleBlockRegex().IsMatch(File.ReadAllText(geminiMd));
                    if (hasSharedGemini)
                    {
                        UpsertManagedRuleFile(geminiMd, body);
                        if (Directory.Exists(pluginDir)) Directory.Delete(pluginDir, true);
                        res.Ok = true;
                        res.RulePath = geminiMd;
                        return res;
                    }
                    res.Ok = true;
                    res.RulePath = WriteAntigravityPluginRule(home, body);
                    return res;
                }
                if (string.Equals(agentId, "gemini-cli", StringComparison.OrdinalIgnoreCase))
                {
                    UpsertManagedRuleFile(geminiMd, body);
                    if (Directory.Exists(pluginDir)) Directory.Delete(pluginDir, true);
                    res.Ok = true;
                    res.RulePath = geminiMd;
                    return res;
                }
                string rel;
                if (!ManagedRuleFiles.TryGetValue(agentId ?? string.Empty, out rel))
                {
                    res.Ok = true;
                    return res;
                }
                string[] parts = rel.Split('|');
                string rulePath = Path.Combine(new string[] { home }.Concat(parts).ToArray());
                UpsertManagedRuleFile(rulePath, body);
                res.Ok = true;
                res.RulePath = rulePath;
                return res;
            }
            catch (Exception exc)
            {
                res.Ok = false;
                res.Error = exc.Message;
                return res;
            }
        }

        public static ConfigOpResult UninstallAgentRule(string agentId, string userHome)
        {
            ConfigOpResult res = new ConfigOpResult();
            string home = ResolveHome(userHome);
            try
            {
                string geminiMd = Path.Combine(home, ".gemini", "GEMINI.md");
                string pluginDir = Path.Combine(AntigravityRoot(home), "plugins", "loomc-router");

                if (string.Equals(agentId, "antigravity", StringComparison.OrdinalIgnoreCase))
                {
                    bool removed = false;
                    if (Directory.Exists(pluginDir))
                    {
                        Directory.Delete(pluginDir, true);
                        removed = true;
                    }
                    if (!IsAgentConnectedById("gemini-cli", userHome, null))
                    {
                        if (RemoveManagedRuleFile(geminiMd)) removed = true;
                    }
                    res.Ok = true;
                    res.Removed = removed;
                    res.RulePath = pluginDir;
                    return res;
                }
                if (string.Equals(agentId, "gemini-cli", StringComparison.OrdinalIgnoreCase))
                {
                    bool removed = RemoveManagedRuleFile(geminiMd);
                    if (removed && IsAgentConnectedById("antigravity", userHome, null))
                    {
                        WriteAntigravityPluginRule(home, BuildAgentRuleBody(null, null));
                    }
                    res.Ok = true;
                    res.Removed = removed;
                    res.RulePath = geminiMd;
                    return res;
                }
                string rel;
                if (!ManagedRuleFiles.TryGetValue(agentId ?? string.Empty, out rel))
                {
                    res.Ok = true;
                    return res;
                }
                string[] parts = rel.Split('|');
                string rulePath = Path.Combine(new string[] { home }.Concat(parts).ToArray());
                res.Ok = true;
                res.Removed = RemoveManagedRuleFile(rulePath);
                res.RulePath = rulePath;
                return res;
            }
            catch (Exception exc)
            {
                res.Ok = false;
                res.Error = exc.Message;
                return res;
            }
        }

        // ------------------------------------------------------------------
        // 批量同步 / 重配置
        // ------------------------------------------------------------------

        public static void SyncAllConnectedRules(string userHome, string prefsPath, string level)
        {
            foreach (AgentConfigInfo a in ScanAgents(userHome, prefsPath))
            {
                if (a.Connected && !a.IsCustom)
                {
                    InstallAgentRule(a.Id, userHome, level, prefsPath);
                }
            }
        }

        public static int ReconfigureConnectedAgents(string mcpMode, string userHome, string prefsPath)
        {
            McpLaunchSpec spec = ResolveLaunchSpec(mcpMode, null, null, null);
            int count = 0;
            foreach (AgentConfigInfo a in ScanAgents(userHome, prefsPath))
            {
                if (!a.Connected || !File.Exists(a.ConfigPath)) continue;
                ConfigOpResult r = InstallAgent(a.ConfigPath, a.Format, spec, prefsPath);
                if (r.Ok) count++;
            }
            SyncAllConnectedRules(userHome, prefsPath, null);
            return count;
        }

        // ------------------------------------------------------------------
        // 配置片段
        // ------------------------------------------------------------------

        public static string BuildSnippet(string fmt, McpLaunchSpec spec)
        {
            if (fmt == "toml")
            {
                return BuildTomlBlock(spec).Trim('\n');
            }
            if (fmt == "yaml")
            {
                return BuildDshYamlBlock(spec).Trim('\n');
            }
            Dictionary<object, object> server = new Dictionary<object, object>();
            server["command"] = spec.Command;
            server["args"] = new List<object>(spec.Args);
            Dictionary<object, object> servers = new Dictionary<object, object>();
            servers[McpServerName] = server;
            Dictionary<object, object> root = new Dictionary<object, object>();
            root["mcpServers"] = servers;
            return WriteJsonValue(root, 0);
        }
    }
}