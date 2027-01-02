// -*- coding: utf-8 -*-
// McpCore.cs — LoomC 原生 MCP 服务端基础模块（C# 5.0 / .NET Framework 4.x，零第三方依赖）
// 与 Python worker_bus.py / local_worker.py 保持同构：工单总线、省流账本、围栏提取、OpenAI 兼容 SSE。
// 严禁引用 System.Windows.Forms / System.Drawing（--mcp 模式不得加载 WinForms/GDI+）。

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LoomC
{
    // -----------------------------------------------------------------------
    // 1. JSON 工具
    // -----------------------------------------------------------------------
    public static class McpJson
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return s;
        }

        public static string Serialize(object obj)
        {
            return CreateSerializer().Serialize(obj);
        }

        public static object DeserializeObject(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }
            return CreateSerializer().DeserializeObject(json);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            object o = DeserializeObject(json);
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null)
            {
                d = new Dictionary<string, object>();
            }
            return d;
        }

        public static string GetString(Dictionary<string, object> d, string key, string defVal)
        {
            if (d == null || key == null || !d.ContainsKey(key))
            {
                return defVal;
            }
            object v = d[key];
            if (v == null)
            {
                return defVal;
            }
            if (v is string)
            {
                return (string)v;
            }
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static int GetInt(Dictionary<string, object> d, string key, int defVal)
        {
            if (d == null || key == null || !d.ContainsKey(key))
            {
                return defVal;
            }
            object v = d[key];
            if (v is int)
            {
                return (int)v;
            }
            if (v is long)
            {
                return (int)(long)v;
            }
            if (v is decimal)
            {
                return (int)Math.Round((decimal)v, MidpointRounding.AwayFromZero);
            }
            if (v is double)
            {
                return (int)Math.Round((double)v, MidpointRounding.AwayFromZero);
            }
            if (v is string)
            {
                int parsed;
                if (int.TryParse((string)v, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    return parsed;
                }
            }
            return defVal;
        }

        public static bool GetBool(Dictionary<string, object> d, string key, bool defVal)
        {
            if (d == null || key == null || !d.ContainsKey(key))
            {
                return defVal;
            }
            object v = d[key];
            if (v is bool)
            {
                return (bool)v;
            }
            if (v is string)
            {
                string s = ((string)v).Trim().ToLowerInvariant();
                if (s == "true" || s == "1" || s == "yes" || s == "on")
                {
                    return true;
                }
                if (s == "false" || s == "0" || s == "no" || s == "off")
                {
                    return false;
                }
                return defVal;
            }
            if (v is double)
            {
                return (double)v != 0.0;
            }
            return defVal;
        }

        public static double GetDouble(Dictionary<string, object> d, string key, double defVal)
        {
            if (d == null || key == null || !d.ContainsKey(key))
            {
                return defVal;
            }
            object v = d[key];
            if (v is double)
            {
                return (double)v;
            }
            if (v is decimal)
            {
                return (double)(decimal)v;
            }
            if (v is float)
            {
                return (double)(float)v;
            }
            if (v is long)
            {
                return (double)(long)v;
            }
            if (v is int)
            {
                return (int)v;
            }
            if (v is string)
            {
                double parsed;
                if (double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                {
                    return parsed;
                }
            }
            return defVal;
        }
    }

    // -----------------------------------------------------------------------
    // 2. 路径 / 工单总线 / 原子写
    // -----------------------------------------------------------------------
    public static class McpPaths
    {
        public static bool ForcePortable;

        public const string MutexName = @"Local\LoomC_SingleInstance";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Regex SafeJobIdRegex = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.Compiled);
        private static readonly int[] RetryDelaysMs = new int[] { 15, 30, 50, 80, 120 };
        private static readonly HashSet<string> GenericDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tmp", "temp", "scratch", "jobs", "live", "src", "source",
            "tests", "test", "scripts", "worker", "plugins", "docs", "dist", "data",
            "bin", "obj", "lib", "app", "core", "utils", "common", "."
        };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenMutexW(uint dwDesiredAccess, bool bInheritHandle, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private static string _appDir;

        public static string AppDir
        {
            get
            {
                if (string.IsNullOrEmpty(_appDir))
                {
                    string loc = "";
                    try
                    {
                        loc = typeof(McpPaths).Assembly.Location;
                    }
                    catch
                    {
                        loc = "";
                    }
                    if (string.IsNullOrEmpty(loc))
                    {
                        loc = AppDomain.CurrentDomain.BaseDirectory;
                    }
                    _appDir = Path.GetDirectoryName(Path.GetFullPath(loc));
                }
                return _appDir;
            }
        }

        public static string WorkerDir
        {
            get
            {
                string app = AppDir;
                string[] candidates = new string[]
                {
                    Path.Combine(app, "worker"),
                    Path.Combine(app, "src", "worker"),
                    Path.GetFullPath(Path.Combine(app, "..", "src", "worker")),
                    Path.GetFullPath(Path.Combine(app, "..", "..", "src", "worker")),
                };
                foreach (string cand in candidates)
                {
                    if (File.Exists(Path.Combine(cand, "local_worker_mcp.py")) ||
                        File.Exists(Path.Combine(cand, "worker_bus.py")))
                    {
                        return cand;
                    }
                }
                return Path.Combine(app, "worker");
            }
        }

        public static bool HasPortableFlag(string dir)
        {
            try
            {
                return File.Exists(Path.Combine(dir, "portable.flag"));
            }
            catch
            {
                return false;
            }
        }

        private static bool IsDirWritable(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                string probe = Path.Combine(path, ".write_probe_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(probe, "ok", Utf8NoBom);
                File.Delete(probe);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static string DataDir
        {
            get
            {
                string env = FirstNonEmptyEnv("LOOMC_DATA", "LOOM_CONSOLE_DATA", "LOCAL_AI_CONSOLE_DATA");
                if (!string.IsNullOrEmpty(env))
                {
                    return Path.GetFullPath(ExpandUser(env));
                }
                string app = AppDir;
                if (ForcePortable || HasPortableFlag(app))
                {
                    string candidate = Path.Combine(app, "data");
                    if (IsDirWritable(candidate))
                    {
                        return candidate;
                    }
                }
                string localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(localAppData))
                {
                    localAppData = Path.Combine(ExpandUser("~"), "AppData", "Local");
                }
                return Path.Combine(localAppData, "LoomC");
            }
        }

        public static string BackendJsonPath
        {
            get { return Path.Combine(DataDir, "backend.json"); }
        }

        public static string PrefsPath
        {
            get { return Path.Combine(DataDir, "console_prefs.json"); }
        }

        public static string LiveJobsDir
        {
            get { return Path.Combine(DataDir, "live", "jobs"); }
        }

        public static string FocusSignalPath
        {
            get { return Path.Combine(DataDir, "live", "console_focus.json"); }
        }

        private static string FirstNonEmptyEnv(params string[] names)
        {
            foreach (string name in names)
            {
                string v = Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrEmpty(v) && v.Trim().Length > 0)
                {
                    return v.Trim();
                }
            }
            return "";
        }

        public static string ExpandUser(string path)
        {
            if (path == "~" || path.StartsWith("~/") || path.StartsWith("~\\"))
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path.Substring(1).TrimStart('\\', '/'));
            }
            return path;
        }

        public static string SafeJobFile(string liveDir, string jobId, string suffix)
        {
            string jid = (jobId ?? "").Trim();
            if (!SafeJobIdRegex.IsMatch(jid) || jid.Contains(".."))
            {
                throw new ArgumentException("invalid job_id: " + jobId);
            }
            string baseDir = Path.GetFullPath(liveDir);
            string basePrefix = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Path.Combine(baseDir, jid + suffix));
            if (!target.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(Path.GetDirectoryName(target), baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("job_id escapes live_dir: " + jobId);
            }
            return target;
        }

        public static string GenerateJobId(string prefix)
        {
            if (string.IsNullOrEmpty(prefix))
            {
                prefix = "J";
            }
            DateTime now = DateTime.Now;
            string rand = Guid.NewGuid().ToString("N").Substring(0, 4);
            return string.Format(CultureInfo.InvariantCulture, "{0}-{1}-{2}-{3}",
                prefix, now.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                now.ToString("HHmmss", CultureInfo.InvariantCulture), rand);
        }

        public static void AtomicWriteText(string path, string content)
        {
            path = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }
            string tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                File.WriteAllText(tmpPath, content ?? "", Utf8NoBom);
                ReplaceWithRetry(tmpPath, path);
            }
            catch
            {
                try
                {
                    if (File.Exists(tmpPath))
                    {
                        File.Delete(tmpPath);
                    }
                }
                catch
                {
                }
                throw;
            }
        }

        private static void ReplaceWithRetry(string src, string dst)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Replace(src, dst, null);
                    return;
                }
                catch (FileNotFoundException)
                {
                    try
                    {
                        File.Move(src, dst);
                        return;
                    }
                    catch (Exception exc)
                    {
                        if (!IsTransient(exc) || attempt >= RetryDelaysMs.Length)
                        {
                            throw;
                        }
                        Thread.Sleep(RetryDelaysMs[attempt]);
                    }
                }
                catch (Exception exc)
                {
                    if (!IsTransient(exc) || attempt >= RetryDelaysMs.Length)
                    {
                        throw;
                    }
                    Thread.Sleep(RetryDelaysMs[attempt]);
                }
            }
        }

        private static bool IsTransient(Exception exc)
        {
            if (exc is IOException || exc is UnauthorizedAccessException)
            {
                return true;
            }
            return false;
        }

        public static void AtomicWriteJson(string path, object data)
        {
            AtomicWriteText(path, McpJson.Serialize(data));
        }

        public static string InferProjectName(string explicitProject, IList<string> paths)
        {
            if (!string.IsNullOrEmpty(explicitProject) && explicitProject.Trim().Length > 0)
            {
                return explicitProject.Trim();
            }
            if (paths != null)
            {
                foreach (string raw in paths)
                {
                    if (string.IsNullOrEmpty(raw))
                    {
                        continue;
                    }
                    string norm;
                    try
                    {
                        norm = Path.GetFullPath(ExpandUser(raw));
                    }
                    catch
                    {
                        continue;
                    }
                    string startDir = Directory.Exists(norm) ? norm : Path.GetDirectoryName(norm);
                    string cur = startDir;
                    for (int i = 0; i < 6 && !string.IsNullOrEmpty(cur); i++)
                    {
                        if (Directory.Exists(Path.Combine(cur, ".git")))
                        {
                            string name = Path.GetFileName(cur.TrimEnd('\\', '/'));
                            if (!string.IsNullOrEmpty(name) && !GenericDirs.Contains(name))
                            {
                                return name;
                            }
                        }
                        string parent = Path.GetDirectoryName(cur);
                        if (parent == cur)
                        {
                            break;
                        }
                        cur = parent;
                    }
                    cur = startDir;
                    for (int i = 0; i < 3 && !string.IsNullOrEmpty(cur); i++)
                    {
                        string baseName = Path.GetFileName(cur.TrimEnd('\\', '/'));
                        if (!string.IsNullOrEmpty(baseName) && !GenericDirs.Contains(baseName) &&
                            !baseName.StartsWith(".") && baseName.Length <= 48)
                        {
                            return baseName;
                        }
                        string parent = Path.GetDirectoryName(cur);
                        if (parent == cur)
                        {
                            break;
                        }
                        cur = parent;
                    }
                }
            }
            return "";
        }

        public static string ResolveConsoleExe()
        {
            string envExe = FirstNonEmptyEnv("LOOMC_EXE", "LOOM_CONSOLE_EXE", "LOCAL_AI_CONSOLE_EXE");
            if (!string.IsNullOrEmpty(envExe) && File.Exists(envExe))
            {
                return Path.GetFullPath(envExe);
            }
            string app = AppDir;
            string[] rels = new string[]
            {
                Path.Combine(app, "LoomC.exe"),
                Path.Combine(app, "dist", "LoomC", "LoomC.exe"),
            };
            foreach (string cand in rels)
            {
                if (File.Exists(cand))
                {
                    return Path.GetFullPath(cand);
                }
            }
            return "";
        }

        public static void NotifyConsoleDispatch(string jobId, string dataDir)
        {
            try
            {
                string envOff = FirstNonEmptyEnv("LOOMC_NO_AUTO_OPEN", "LOOM_CONSOLE_NO_AUTO_OPEN", "LOCAL_AI_CONSOLE_NO_AUTO_OPEN");
                if (!string.IsNullOrEmpty(envOff))
                {
                    string lower = envOff.ToLowerInvariant();
                    if (lower == "1" || lower == "true" || lower == "yes" || lower == "on")
                    {
                        return;
                    }
                }

                string targetData = string.IsNullOrEmpty(dataDir) ? DataDir : dataDir;

                try
                {
                    string prefsPath = Path.Combine(targetData, "console_prefs.json");
                    if (File.Exists(prefsPath))
                    {
                        Dictionary<string, object> prefs = McpJson.DeserializeDict(File.ReadAllText(prefsPath, Encoding.UTF8));
                        if (prefs.ContainsKey("auto_open_on_dispatch"))
                        {
                            object v = prefs["auto_open_on_dispatch"];
                            if (v is bool && !(bool)v)
                            {
                                return;
                            }
                            if (v is string && ((string)v).Trim().ToLowerInvariant() == "false")
                            {
                                return;
                            }
                        }
                    }
                }
                catch
                {
                }

                try
                {
                    double ts = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                    Dictionary<string, object> focus = new Dictionary<string, object>();
                    focus["job_id"] = jobId ?? "";
                    focus["tab"] = "jobs";
                    focus["no_activate"] = true;
                    focus["ts"] = ts;
                    AtomicWriteJson(Path.Combine(targetData, "live", "console_focus.json"), focus);
                }
                catch
                {
                    return;
                }

                if (IsConsoleRunning())
                {
                    return;
                }

                string exe = ResolveConsoleExe();
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                {
                    return;
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = "--tab=jobs --job=" + (jobId ?? "");
                psi.UseShellExecute = false;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                psi.EnvironmentVariables["LOOMC_DATA"] = Path.GetFullPath(targetData);
                Process proc = Process.Start(psi);
                if (proc != null)
                {
                    try { proc.StandardInput.Close(); } catch { }
                    proc.Dispose();
                }
            }
            catch
            {
                // 绝不抛异常
            }
        }

        private static bool IsConsoleRunning()
        {
            try
            {
                uint SYNCHRONIZE = 0x00100000;
                IntPtr handle = OpenMutexW(SYNCHRONIZE, false, MutexName);
                if (handle != IntPtr.Zero)
                {
                    CloseHandle(handle);
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public static int LoadWorkerTimeoutSec(string dataDir)
        {
            int timeout = 300;
            try
            {
                string prefsPath = Path.Combine(string.IsNullOrEmpty(dataDir) ? DataDir : dataDir, "console_prefs.json");
                if (File.Exists(prefsPath))
                {
                    Dictionary<string, object> prefs = McpJson.DeserializeDict(File.ReadAllText(prefsPath, Encoding.UTF8));
                    timeout = McpJson.GetInt(prefs, "worker_timeout_sec", 300);
                }
            }
            catch
            {
                timeout = 300;
            }
            if (timeout < 30)
            {
                timeout = 30;
            }
            if (timeout > 3600)
            {
                timeout = 3600;
            }
            return timeout;
        }

        public static string LoadWorkerReasoningEffort(string dataDir)
        {
            string effort = "low";
            try
            {
                string prefsPath = Path.Combine(string.IsNullOrEmpty(dataDir) ? DataDir : dataDir, "console_prefs.json");
                if (File.Exists(prefsPath))
                {
                    Dictionary<string, object> prefs = McpJson.DeserializeDict(File.ReadAllText(prefsPath, Encoding.UTF8));
                    string raw = McpJson.GetString(prefs, "worker_reasoning_effort", "low").Trim().ToLowerInvariant();
                    if (raw == "none" || raw == "low" || raw == "medium" || raw == "high" || raw == "xhigh")
                    {
                        effort = raw;
                    }
                }
            }
            catch
            {
                effort = "low";
            }
            return effort;
        }

        public static string LoadParticipationLevel(string dataDir)
        {
            string level = "balanced";
            try
            {
                string prefsPath = Path.Combine(string.IsNullOrEmpty(dataDir) ? DataDir : dataDir, "console_prefs.json");
                if (File.Exists(prefsPath))
                {
                    Dictionary<string, object> prefs = McpJson.DeserializeDict(File.ReadAllText(prefsPath, Encoding.UTF8));
                    string raw = McpJson.GetString(prefs, "participation_level", "balanced").Trim().ToLowerInvariant();
                    if (raw == "light" || raw == "balanced" || raw == "heavy")
                    {
                        level = raw;
                    }
                }
            }
            catch
            {
                level = "balanced";
            }
            return level;
        }
    }

    // -----------------------------------------------------------------------
    // 3. 围栏提取 / 回执解析
    // -----------------------------------------------------------------------
    public class CodeFenceResult
    {
        public string Code;
        public bool UnclosedFence;
        public bool HasFencedBlock;
    }

    public static class McpCodeFence
    {
        private static readonly Regex StatusRegex = new Regex(
            @"(?im)^\s*[\*#>\-\s]*STATUS\s*\**\s*[:：]\s*\**\s*(DONE|BLOCKED|NEED_INPUT)\b",
            RegexOptions.Compiled);

        private static readonly string[] FieldKeys = new string[] { "SUMMARY", "CHANGES", "CHECKS", "UNCERTAINTY" };

        public static CodeFenceResult Extract(string text)
        {
            CodeFenceResult result = new CodeFenceResult();
            result.Code = "";
            result.UnclosedFence = false;
            result.HasFencedBlock = false;

            string src = text ?? "";
            string[] lines = src.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            List<string> blocks = new List<string>();
            List<string> curLines = new List<string>();
            bool inBlock = false;
            char fenceChar = '`';
            int fenceLen = 0;

            foreach (string line in lines)
            {
                if (!inBlock)
                {
                    string trimmed = line.TrimStart();
                    if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
                    {
                        char c = trimmed[0];
                        int len = 0;
                        while (len < trimmed.Length && trimmed[len] == c)
                        {
                            len++;
                        }
                        inBlock = true;
                        fenceChar = c;
                        fenceLen = len;
                        curLines.Clear();
                        result.HasFencedBlock = true;
                    }
                }
                else
                {
                    string trimmed = line.Trim();
                    bool isClose = trimmed.Length >= fenceLen;
                    if (isClose)
                    {
                        for (int i = 0; i < trimmed.Length && isClose; i++)
                        {
                            if (trimmed[i] != fenceChar)
                            {
                                isClose = false;
                            }
                        }
                        if (isClose)
                        {
                            blocks.Add(string.Join("\n", curLines.ToArray()));
                            curLines.Clear();
                            inBlock = false;
                            continue;
                        }
                    }
                    curLines.Add(line);
                }
            }

            if (inBlock)
            {
                result.UnclosedFence = true;
                blocks.Add(string.Join("\n", curLines.ToArray()));
            }

            if (result.HasFencedBlock)
            {
                string best = "";
                for (int i = 0; i < blocks.Count; i++)
                {
                    if (blocks[i].Length > best.Length)
                    {
                        best = blocks[i];
                    }
                }
                result.Code = best;
            }
            else
            {
                // 无围栏：返回到 STATUS: 之前的正文
                List<string> body = new List<string>();
                foreach (string line in lines)
                {
                    if (Regex.IsMatch(line, @"^\s*[\*#>\-\s]*STATUS\s*\**\s*[:：]", RegexOptions.IgnoreCase))
                    {
                        break;
                    }
                    body.Add(line);
                }
                result.Code = string.Join("\n", body.ToArray()).TrimEnd();
            }
            return result;
        }

        public static string StripFencedBlocks(string text)
        {
            string src = text ?? "";
            string[] lines = src.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            List<string> outLines = new List<string>();
            bool inBlock = false;
            char fenceChar = '`';
            int fenceLen = 0;
            foreach (string line in lines)
            {
                if (!inBlock)
                {
                    string trimmed = line.TrimStart();
                    if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
                    {
                        inBlock = true;
                        fenceChar = trimmed[0];
                        fenceLen = 0;
                        while (fenceLen < trimmed.Length && trimmed[fenceLen] == fenceChar)
                        {
                            fenceLen++;
                        }
                    }
                    else
                    {
                        outLines.Add(line);
                    }
                }
                else
                {
                    string trimmed = line.Trim();
                    bool isClose = trimmed.Length >= fenceLen;
                    if (isClose)
                    {
                        for (int i = 0; i < trimmed.Length && isClose; i++)
                        {
                            if (trimmed[i] != fenceChar)
                            {
                                isClose = false;
                            }
                        }
                        if (isClose)
                        {
                            inBlock = false;
                        }
                    }
                }
            }
            return string.Join("\n", outLines.ToArray());
        }

        public static void ParseReceipt(string text, out string status, out Dictionary<string, string> fields)
        {
            status = null;
            fields = new Dictionary<string, string>();
            foreach (string key in FieldKeys)
            {
                fields[key.ToLowerInvariant()] = "";
            }

            string cleaned = StripFencedBlocks(text ?? "");
            MatchCollection matches = StatusRegex.Matches(cleaned);
            if (matches.Count == 0)
            {
                return;
            }
            Match last = matches[matches.Count - 1];
            status = last.Groups[1].Value.ToUpperInvariant();
            string tail = cleaned.Substring(last.Index);
            foreach (string key in FieldKeys)
            {
                Regex fieldRegex = new Regex(@"(?im)^\s*[\*#>\-\s]*" + key + @"\s*\**\s*[:：]\s*(.*)$");
                Match fm = fieldRegex.Match(tail);
                if (fm.Success)
                {
                    string val = fm.Groups[1].Value.Trim().TrimEnd('*').Trim();
                    fields[key.ToLowerInvariant()] = val;
                }
            }
        }
    }

    // -----------------------------------------------------------------------
    // 4. 后端配置 / SSE 客户端 / 工单执行
    // -----------------------------------------------------------------------
    public class McpBackendConfig
    {
        public string Id = "default";
        public string DisplayName = "Local AI";
        public string Subtitle = "OpenAI Compatible";
        public string Engine = "openai";
        public string BaseUrl = "http://127.0.0.1:11434";
        public string ModelAlias = "auto";
        public string ApiKey = "";
        public string ApiKeyFile = "";
        public string StartCmd = "";
        public string StopCmd = "";
        public string ConfigPath = "";
        public bool SupportsReasoningEffort = false;
        public int DefaultMaxTokens = 0;
        public double DefaultTemperature = 0.3;
        public string LiveJobsDir = "";
        public Dictionary<string, object> ExtraBody = null;
    }

    public class McpWorkerResult
    {
        public int ReturnCode;
        public string JobId = "";
        public string Content = "";
        public string Reasoning = "";
        public string Status = null;
        public Dictionary<string, string> Receipt = new Dictionary<string, string>();
        public string Error = null;
        public Dictionary<string, object> Metrics = new Dictionary<string, object>();
    }

    public static class McpBackendClient
    {
        static McpBackendClient()
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; } catch { }
            try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)12288; } catch { }
        }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static readonly Regex StatusRegex = new Regex(
            @"(?im)^\s*[\*#>\-\s]*STATUS\s*\**\s*[:：]\s*\**\s*(DONE|BLOCKED|NEED_INPUT)\b",
            RegexOptions.Compiled);

        private const string SystemPrompt =
            "You are a local worker (coding / QA contractor) executing ONE bounded work order assigned by a supervising AI orchestrator (or a human orchestrator). " +
            "Follow the work order strictly: goal, inputs, constraints, acceptance criteria, output format, and failure policy. Do not expand scope or chat casually. " +
            "Deliverables go first: if the task asks for code, output the complete code or unified diff in a fenced block.\n\n" +
            "RESPONSE PROTOCOL (mandatory unless the task explicitly says otherwise): after the deliverable, end with a short structured receipt using these exact labels on separate lines:\n" +
            "STATUS: DONE | BLOCKED | NEED_INPUT\n" +
            "SUMMARY: one or two sentences on what you delivered, or what blocks you.\n" +
            "CHANGES: files or sections changed, or 'none'.\n" +
            "CHECKS: self-checks you verified against the acceptance criteria; write 'not run' for runtime checks you cannot execute.\n" +
            "UNCERTAINTY: assumptions made or open questions, or 'none'.\n" +
            "When to use which status: DONE when you fulfilled all acceptance criteria (state minor assumptions in UNCERTAINTY and proceed rather than stalling); " +
            "BLOCKED when the task cannot be completed with the given inputs (state the exact blocker); " +
            "NEED_INPUT only when critical requirements are genuinely missing — ask all questions at once with concrete options.\n" +
            "If the user only greets you or makes small talk, reply briefly and naturally like a friendly assistant; no receipt is needed. " +
            "Reply in the language of the task.";

        private const string PlanSuffix =
            "\n\nPLAN STAGE (current request): Do NOT produce the final deliverable yet. " +
            "Restate your understanding of the goal, list the concrete steps you would take, note assumptions and risks, " +
            "and finish with a structured receipt whose STATUS is NEED_INPUT asking the orchestrator to approve the plan.";

        // ----- 配置加载 -----

        public static McpBackendConfig LoadBackendConfig(string backendFile, string backendId)
        {
            string cfgPath = string.IsNullOrEmpty(backendFile) ? McpPaths.BackendJsonPath : backendFile;
            McpBackendConfig cfg = new McpBackendConfig();
            cfg.LiveJobsDir = McpPaths.LiveJobsDir;

            if (string.IsNullOrEmpty(cfgPath) || !File.Exists(cfgPath))
            {
                return cfg;
            }

            Dictionary<string, object> data;
            try
            {
                data = McpJson.DeserializeDict(File.ReadAllText(cfgPath, Encoding.UTF8));
            }
            catch
            {
                return cfg;
            }

            object backendsObj = null;
            data.TryGetValue("backends", out backendsObj);
            Dictionary<string, object> backends = backendsObj as Dictionary<string, object>;
            if (backends == null)
            {
                backends = new Dictionary<string, object>();
            }

            string chosenId = backendId;
            if (string.IsNullOrEmpty(chosenId))
            {
                object activeObj = null;
                data.TryGetValue("active", out activeObj);
                chosenId = activeObj as string;
            }

            if (string.IsNullOrEmpty(chosenId) || !backends.ContainsKey(chosenId))
            {
                if (!string.IsNullOrEmpty(backendId))
                {
                    throw new KeyNotFoundException("backend not found: " + backendId);
                }
                if (backends.Count > 0)
                {
                    foreach (KeyValuePair<string, object> kv in backends)
                    {
                        chosenId = kv.Key;
                        break;
                    }
                }
                else
                {
                    object ljd = null;
                    data.TryGetValue("live_jobs_dir", out ljd);
                    if (ljd is string && !string.IsNullOrEmpty((string)ljd))
                    {
                        cfg.LiveJobsDir = (string)ljd;
                    }
                    return cfg;
                }
            }

            object chosenObj = null;
            backends.TryGetValue(chosenId, out chosenObj);
            Dictionary<string, object> chosen = chosenObj as Dictionary<string, object>;
            if (chosen == null)
            {
                chosen = new Dictionary<string, object>();
            }

            cfg.Id = chosenId;
            cfg.DisplayName = McpJson.GetString(chosen, "display_name", cfg.DisplayName);
            cfg.Subtitle = McpJson.GetString(chosen, "subtitle", cfg.Subtitle);
            cfg.Engine = McpJson.GetString(chosen, "engine", cfg.Engine);
            cfg.BaseUrl = McpJson.GetString(chosen, "base_url", cfg.BaseUrl);
            cfg.ModelAlias = McpJson.GetString(chosen, "model_alias", cfg.ModelAlias);
            cfg.ApiKey = McpJson.GetString(chosen, "api_key", cfg.ApiKey);
            cfg.ApiKeyFile = McpJson.GetString(chosen, "api_key_file", cfg.ApiKeyFile);
            cfg.StartCmd = McpJson.GetString(chosen, "start_cmd", cfg.StartCmd);
            cfg.StopCmd = McpJson.GetString(chosen, "stop_cmd", cfg.StopCmd);
            cfg.ConfigPath = McpJson.GetString(chosen, "config_path", cfg.ConfigPath);
            cfg.SupportsReasoningEffort = McpJson.GetBool(chosen, "supports_reasoning_effort", cfg.SupportsReasoningEffort);
            cfg.DefaultMaxTokens = McpJson.GetInt(chosen, "default_max_tokens", cfg.DefaultMaxTokens);
            cfg.DefaultTemperature = McpJson.GetDouble(chosen, "default_temperature", cfg.DefaultTemperature);
            object extraObj = null;
            if (chosen.TryGetValue("extra_body", out extraObj) && extraObj is Dictionary<string, object>)
            {
                cfg.ExtraBody = (Dictionary<string, object>)extraObj;
            }

            object ljd2 = null;
            data.TryGetValue("live_jobs_dir", out ljd2);
            if (ljd2 is string && !string.IsNullOrEmpty((string)ljd2))
            {
                cfg.LiveJobsDir = (string)ljd2;
            }
            return cfg;
        }

        public static string LoadApiKey(McpBackendConfig cfg)
        {
            string envKey = Environment.GetEnvironmentVariable("LOCAL_WORKER_API_KEY");
            if (!string.IsNullOrEmpty(envKey) && envKey.Trim().Length > 0)
            {
                return envKey.Trim();
            }
            if (cfg == null)
            {
                return "";
            }
            if (!string.IsNullOrEmpty(cfg.ApiKey) && cfg.ApiKey.Trim().Length > 0)
            {
                return cfg.ApiKey.Trim();
            }
            string keyFile = (cfg.ApiKeyFile ?? "").Trim();
            if (keyFile.Length == 0)
            {
                return "";
            }
            if (!Path.IsPathRooted(keyFile))
            {
                keyFile = Path.Combine(McpPaths.DataDir, keyFile);
            }
            try
            {
                if (!File.Exists(keyFile))
                {
                    return "";
                }
                return File.ReadAllText(keyFile, Encoding.UTF8).Trim();
            }
            catch
            {
                return "";
            }
        }

        private static HttpClient NewLocalHttpClient()
        {
            HttpClientHandler handler = new HttpClientHandler();
            handler.AllowAutoRedirect = false;
            handler.UseProxy = false;
            return new HttpClient(handler, true);
        }

        // ----- 健康探测 -----

        public static Dictionary<string, object> ProbeHealth(McpBackendConfig cfg, int timeoutMs)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["reachable"] = false;
            result["loaded"] = false;
            result["models"] = new List<string>();
            result["active_model"] = "";

            string baseUrl = (cfg == null || string.IsNullOrEmpty(cfg.BaseUrl)) ? "http://127.0.0.1:11434" : cfg.BaseUrl.Trim().TrimEnd('/');
            string apiKey = LoadApiKey(cfg);
            string[] endpoints = new string[] { "/v1/models", "/api/tags", "/v1/status", "/health" };

            using (HttpClient client = NewLocalHttpClient())
            {
                client.Timeout = TimeSpan.FromMilliseconds(timeoutMs <= 0 ? 1500 : timeoutMs);
                foreach (string ep in endpoints)
                {
                    try
                    {
                        using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, baseUrl + ep))
                        {
                            if (!string.IsNullOrEmpty(apiKey))
                            {
                                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                            }
                            using (HttpResponseMessage resp = client.SendAsync(req).GetAwaiter().GetResult())
                            {
                                if (!resp.IsSuccessStatusCode)
                                {
                                    continue;
                                }
                                result["reachable"] = true;
                                string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                                object parsed = null;
                                try
                                {
                                    parsed = McpJson.DeserializeObject(body);
                                }
                                catch
                                {
                                    parsed = null;
                                }
                                List<string> models = ExtractModels(parsed, ep);
                                if (models.Count > 0)
                                {
                                    result["loaded"] = true;
                                    List<string> existing = result["models"] as List<string>;
                                    if (existing == null)
                                    {
                                        existing = new List<string>();
                                    }
                                    foreach (string m in models)
                                    {
                                        if (!existing.Contains(m))
                                        {
                                            existing.Add(m);
                                        }
                                    }
                                    result["models"] = existing;
                                    if (string.IsNullOrEmpty(McpJson.GetString(result, "active_model", "")))
                                    {
                                        result["active_model"] = models[0];
                                    }
                                }
                                else if (ep == "/v1/status" || ep == "/health")
                                {
                                    result["loaded"] = true;
                                }
                            }
                        }
                    }
                    catch
                    {
                        // 继续尝试下一个端点
                    }
                }
            }
            return result;
        }

        private static List<string> ExtractModels(object parsed, string endpoint)
        {
            List<string> models = new List<string>();
            if (parsed == null)
            {
                return models;
            }
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict == null)
            {
                return models;
            }
            if (endpoint == "/api/tags")
            {
                object modelsObj = null;
                dict.TryGetValue("models", out modelsObj);
                AppendModelNames(modelsObj, models);
            }
            else
            {
                object dataObj = null;
                dict.TryGetValue("data", out dataObj);
                AppendModelIds(dataObj, models);
            }
            return models;
        }

        private static void AppendModelNames(object arr, List<string> models)
        {
            IList list = arr as IList;
            if (list == null)
            {
                return;
            }
            foreach (object item in list)
            {
                Dictionary<string, object> d = item as Dictionary<string, object>;
                if (d != null)
                {
                    string name = McpJson.GetString(d, "name", "");
                    if (!string.IsNullOrEmpty(name))
                    {
                        models.Add(name);
                    }
                }
            }
        }

        private static void AppendModelIds(object arr, List<string> models)
        {
            IList list = arr as IList;
            if (list == null)
            {
                return;
            }
            foreach (object item in list)
            {
                Dictionary<string, object> d = item as Dictionary<string, object>;
                if (d != null)
                {
                    string id = McpJson.GetString(d, "id", "");
                    if (!string.IsNullOrEmpty(id))
                    {
                        models.Add(id);
                    }
                }
            }
        }

        private static readonly object _startLock = new object();
        private static readonly Dictionary<string, int> _startGenByUrl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public static bool EnsureBackendReady(McpBackendConfig cfg, int timeoutSec, out string reason)
        {
            reason = "";
            Dictionary<string, object> health = ProbeHealth(cfg, 1500);
            bool reachable = McpJson.GetBool(health, "reachable", false);
            bool loaded = McpJson.GetBool(health, "loaded", false);
            if (reachable && loaded)
            {
                return true;
            }
            if (!reachable)
            {
                reason = "backend unreachable";
            }
            else
            {
                reason = "backend reachable but no models loaded";
            }

            if (cfg == null || string.IsNullOrEmpty(cfg.StartCmd) || cfg.StartCmd.Trim().Length == 0)
            {
                return false;
            }

            string urlKey = (cfg.BaseUrl ?? "").Trim().TrimEnd('/').ToLowerInvariant();
            int seenGen = 0;
            lock (_startLock)
            {
                _startGenByUrl.TryGetValue(urlKey, out seenGen);
            }

            lock (_startLock)
            {
                // Double-check after acquiring lock in case another concurrent request already started it
                health = ProbeHealth(cfg, 1500);
                if (McpJson.GetBool(health, "reachable", false) && McpJson.GetBool(health, "loaded", false))
                {
                    return true;
                }

                int curGen = 0;
                _startGenByUrl.TryGetValue(urlKey, out curGen);
                if (curGen == seenGen)
                {
                    try
                    {
                        string startCmd = cfg.StartCmd.Trim();
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = "cmd.exe";
                        // Redirect inside cmd to NUL and also redirect ProcessStartInfo stdio so MCP JSON-RPC pipes are never inherited
                        psi.Arguments = "/c " + startCmd + " <nul >nul 2>&1";
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        psi.WindowStyle = ProcessWindowStyle.Hidden;
                        psi.RedirectStandardInput = true;
                        psi.RedirectStandardOutput = true;
                        psi.RedirectStandardError = true;
                        using (Process p = Process.Start(psi))
                        {
                            if (p != null)
                            {
                                try { p.StandardInput.Close(); } catch { }
                                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                                try { p.BeginOutputReadLine(); } catch { }
                                try { p.BeginErrorReadLine(); } catch { }
                            }
                        }
                        _startGenByUrl[urlKey] = curGen + 1;
                    }
                    catch (Exception exc)
                    {
                        reason = reason + "; start_cmd failed: " + exc.Message;
                        return false;
                    }
                }
            }

            int deadlineSec = timeoutSec <= 0 ? 60 : timeoutSec;
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < deadlineSec)
            {
                Thread.Sleep(1000);
                health = ProbeHealth(cfg, 1500);
                if (McpJson.GetBool(health, "reachable", false) && McpJson.GetBool(health, "loaded", false))
                {
                    return true;
                }
            }
            reason = reason + "; start_cmd launched but backend not ready within " + deadlineSec + "s";
            return false;
        }

        // ----- SSE 工单执行 -----

        private static string NormalizeCompletionsUrl(string rawUrl)
        {
            string url = (string.IsNullOrEmpty(rawUrl) ? "http://127.0.0.1:11434" : rawUrl).Trim().TrimEnd('/');
            if (url.EndsWith("/v1/chat/completions", StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }
            if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            {
                return url + "/chat/completions";
            }
            return url + "/v1/chat/completions";
        }

        private static string ResolveModelName(McpBackendConfig cfg, string apiKey)
        {
            string alias = (cfg.ModelAlias ?? "").Trim();
            if (alias.Length > 0 && !alias.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                return alias;
            }
            Dictionary<string, object> health = ProbeHealth(cfg, 1500);
            string active = McpJson.GetString(health, "active_model", "");
            if (!string.IsNullOrEmpty(active))
            {
                return active;
            }
            return alias.Length > 0 ? alias : "default";
        }

        private const long MaxContextFileBytes = 8 * 1024 * 1024;
        private const long MaxContextTotalBytes = 32 * 1024 * 1024;

        private static string BuildContextBlock(IList<string> paths)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("\n\nREFERENCE CONTEXT (read-only; cached across retries/subtasks):\n\n");
            long totalBytes = 0;
            foreach (string rawPath in paths)
            {
                string expanded = McpPaths.ExpandUser(rawPath);
                PathGuardResult check = WorkspacePathGuard.ValidateStaticPathOnly(expanded, false);
                if (!check.Allowed)
                {
                    throw new UnauthorizedAccessException("context file blocked: " + check.Reason);
                }
                string norm = Path.GetFullPath(expanded);
                FileInfo fi = new FileInfo(norm);
                if (!fi.Exists)
                {
                    throw new FileNotFoundException("context file not found: " + rawPath);
                }
                if (fi.Length > MaxContextFileBytes)
                {
                    throw new IOException("context file exceeds 8 MiB limit: " + rawPath);
                }
                totalBytes += fi.Length;
                if (totalBytes > MaxContextTotalBytes)
                {
                    throw new IOException("total context files exceed 32 MiB limit");
                }
                FileEncodingInfo encInfo;
                string content = IncrementalPatchEngine.ReadFilePreservingEncoding(norm, out encInfo);
                sb.Append("--- FILE: ").Append(rawPath).Append(" ---\n").Append(content).Append("\n--- END FILE: ").Append(rawPath).Append(" ---\n\n");
            }
            return sb.ToString();
        }

        private static string CoerceTextPiece(object val)
        {
            if (val is string)
            {
                return (string)val;
            }
            if (val is IList)
            {
                StringBuilder sb = new StringBuilder();
                foreach (object item in (IList)val)
                {
                    Dictionary<string, object> d = item as Dictionary<string, object>;
                    if (d != null)
                    {
                        object t = null;
                        d.TryGetValue("text", out t);
                        if (t != null)
                        {
                            sb.Append(t);
                        }
                    }
                }
                return sb.ToString();
            }
            return "";
        }

        private static string NowIso()
        {
            return DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static string CleanPreview(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        public static McpWorkerResult RunCompletion(
            McpBackendConfig cfg,
            string task,
            IList<string> contextFiles,
            string caller,
            string project,
            string title,
            string conversationId,
            string conversationTitle,
            string stage,
            string reasoningEffort,
            double temperature,
            int maxTokens,
            int timeoutSec,
            bool openConsole,
            string liveDir)
        {
            return RunCompletion(cfg, task, contextFiles, caller, project, title,
                conversationId, conversationTitle, stage, reasoningEffort,
                temperature, maxTokens, timeoutSec, openConsole, liveDir, "");
        }

        public static McpWorkerResult RunCompletion(
            McpBackendConfig cfg,
            string task,
            IList<string> contextFiles,
            string caller,
            string project,
            string title,
            string conversationId,
            string conversationTitle,
            string stage,
            string reasoningEffort,
            double temperature,
            int maxTokens,
            int timeoutSec,
            bool openConsole,
            string liveDir,
            string sessionId)
        {
            McpWorkerResult result = new McpWorkerResult();
            string jobsDir = string.IsNullOrEmpty(liveDir) ? McpPaths.LiveJobsDir : liveDir;
            Directory.CreateDirectory(jobsDir);

            string jobId = McpPaths.GenerateJobId("J");
            string jobPath = McpPaths.SafeJobFile(jobsDir, jobId, ".json");
            string cancelPath = McpPaths.SafeJobFile(jobsDir, jobId, ".cancel");

            string preview = CleanPreview(task);
            string resolvedTitle = (!string.IsNullOrEmpty(title) ? title.Trim() : "");
            if (resolvedTitle.Length == 0)
            {
                resolvedTitle = preview.Length > 40 ? preview.Substring(0, 40) : preview;
            }
            if (resolvedTitle.Length == 0)
            {
                resolvedTitle = jobId;
            }

            List<string> contextFileNames = new List<string>();
            if (contextFiles != null)
            {
                foreach (string cf in contextFiles)
                {
                    if (!string.IsNullOrEmpty(cf))
                    {
                        contextFileNames.Add(Path.GetFileName(cf));
                    }
                }
            }

            string now = NowIso();
            Dictionary<string, object> job = new Dictionary<string, object>();
            job["job_id"] = jobId;
            job["caller"] = caller ?? "manual";
            job["project"] = project ?? "";
            job["conversation_id"] = conversationId ?? "";
            job["conversation_title"] = conversationTitle ?? "";
            job["title"] = resolvedTitle;
            job["backend_id"] = cfg.Id ?? "default";
            job["stage"] = stage ?? "execute";
            job["state"] = "queued";
            List<Dictionary<string, object>> initSteps = new List<Dictionary<string, object>>();
            initSteps.Add(NewStep("accept", "接收工单", "done", ""));
            initSteps.Add(NewStep("context", "上下文缓存", "pending", ""));
            initSteps.Add(NewStep("generate", "流式生成", "pending", ""));
            initSteps.Add(NewStep("verify", "编排验收", "pending", ""));
            job["steps"] = initSteps;
            job["context_files"] = contextFileNames;
            job["prompt_preview"] = (task ?? "").Length > 500 ? (task ?? "").Substring(0, 500) : (task ?? "");
            job["reasoning"] = "";
            job["content"] = "";
            job["status_badge"] = null;
            job["receipt"] = new Dictionary<string, object>();
            job["metrics"] = new Dictionary<string, object>();
            job["verify"] = null;
            job["error"] = null;
            job["started_at"] = now;
            job["updated_at"] = now;

            string modelName = ResolveModelName(cfg, LoadApiKey(cfg));
            job["model"] = modelName;

            if (openConsole)
            {
                McpPaths.NotifyConsoleDispatch(jobId, null);
            }

            SetStep(job, "context", "in_progress", "加载 " + contextFileNames.Count + " 个参考文件");
            McpPaths.AtomicWriteJson(jobPath, job);

            string systemPrompt = SystemPrompt;
            string userContent = task ?? "";
            try
            {
                if (contextFiles != null && contextFiles.Count > 0)
                {
                    systemPrompt += BuildContextBlock(contextFiles);
                }
                if (string.Equals(stage, "plan", StringComparison.OrdinalIgnoreCase))
                {
                    systemPrompt += PlanSuffix;
                }
            }
            catch (Exception exc)
            {
                SetStep(job, "context", "failed", exc.Message);
                job["state"] = "failed";
                job["error"] = exc.GetType().Name + ": " + exc.Message;
                job["updated_at"] = NowIso();
                McpPaths.AtomicWriteJson(jobPath, job);
                result.ReturnCode = 1;
                result.JobId = jobId;
                result.Error = exc.Message;
                return result;
            }

            SetStep(job, "context", "done", "参考文件 " + contextFileNames.Count + " 个已就绪", false);
            SetStep(job, "generate", "in_progress", "等待首字响应…");
            McpPaths.AtomicWriteJson(jobPath, job);

            string endpointUrl = NormalizeCompletionsUrl(cfg.BaseUrl);
            string apiKey = LoadApiKey(cfg);
            double temp = temperature;
            if (temp < 0.0 && cfg.DefaultTemperature >= 0.0)
            {
                temp = cfg.DefaultTemperature;
            }

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["model"] = modelName;
            List<Dictionary<string, object>> messages = new List<Dictionary<string, object>>();
            messages.Add(NewMessage("system", systemPrompt));
            messages.Add(NewMessage("user", userContent));
            payload["messages"] = messages;
            payload["temperature"] = temp;
            payload["stream"] = true;
            if (maxTokens > 0)
            {
                payload["max_tokens"] = maxTokens;
            }
            payload["stream_options"] = NewDict("include_usage", true);
            if (!string.IsNullOrEmpty(reasoningEffort) && cfg.SupportsReasoningEffort)
            {
                payload["reasoning_effort"] = reasoningEffort;
            }
            if (cfg.ExtraBody != null)
            {
                foreach (KeyValuePair<string, object> ekv in cfg.ExtraBody)
                {
                    if (!payload.ContainsKey(ekv.Key))
                    {
                        payload[ekv.Key] = ekv.Value;
                    }
                }
            }

            string payloadJson = McpJson.Serialize(payload);

            Stopwatch sw = Stopwatch.StartNew();
            double? ttft = null;
            StringBuilder contentSb = new StringBuilder();
            StringBuilder reasoningSb = new StringBuilder();
            Dictionary<string, object> usage = new Dictionary<string, object>();
            Dictionary<string, object> timings = new Dictionary<string, object>();
            string finishReason = null;
            bool cancelled = false;
            bool timedOut = false;
            string httpError = null;
            double lastFlush = 0.0;

            using (CancellationTokenSource cts = new CancellationTokenSource())
            {
                if (timeoutSec > 0)
                {
                    cts.CancelAfter(timeoutSec * 1000);
                }
                // 控制台取消只写 .cancel 文件；模型停滞时流式读取不会返回新行，
                // 因此用定时器轮询并触发取消，让取消与超时一样能立即打断阻塞读取。
                Timer cancelWatcher = new Timer(delegate
                {
                    try
                    {
                        if (File.Exists(cancelPath))
                        {
                            cts.Cancel();
                        }
                    }
                    catch
                    {
                    }
                }, null, 250, 250);
                try
                {
                using (HttpClient client = NewLocalHttpClient())
                {
                    client.Timeout = Timeout.InfiniteTimeSpan;
                    bool includeStreamOpts = true;
                    for (int tryIdx = 0; tryIdx < 2; tryIdx++)
                    {
                    if (!includeStreamOpts)
                    {
                        payload.Remove("stream_options");
                        payloadJson = McpJson.Serialize(payload);
                    }
                    bool retryWithoutStreamOpts = false;
                    try
                    {
                        using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, endpointUrl))
                        {
                        req.Content = new StringContent(payloadJson, Utf8NoBom, "application/json");
                        req.Headers.Accept.ParseAdd("text/event-stream");
                        if (!string.IsNullOrEmpty(apiKey))
                        {
                            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                        }
                        if (!string.IsNullOrEmpty(sessionId))
                        {
                            req.Headers.TryAddWithoutValidation("x-session-id", sessionId);
                        }

                        HttpResponseMessage resp = client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult();
                        // SendAsync 的取消令牌只约束到响应头返回；之后 reader.ReadLine() 不会感知取消。
                        // 无论是否设置了 timeoutSec，均注册回调在超时或控制台 .cancel 触发时释放响应，让阻塞的流读取立即解除。
                        CancellationTokenRegistration cancelReg = cts.Token.Register(delegate
                        {
                            try
                            {
                                resp.Dispose();
                            }
                            catch
                            {
                            }
                        });
                        try
                        {
                        if (!resp.IsSuccessStatusCode)
                        {
                            string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                            if (body != null && body.Length > 2000)
                            {
                                body = body.Substring(0, 2000);
                            }
                            int code = (int)resp.StatusCode;
                            if (tryIdx == 0 && includeStreamOpts && (code == 400 || code == 422) &&
                                body != null && body.IndexOf("stream_options", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                includeStreamOpts = false;
                                retryWithoutStreamOpts = true;
                            }
                            else
                            {
                                httpError = "HTTP " + code + ": " + body;
                            }
                        }
                        else
                        {
                            using (Stream stream = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                            using (StreamReader reader = new StreamReader(stream, Utf8NoBom))
                            {
                                string line;
                                bool streamDone = false;
                                while (!cts.IsCancellationRequested && (line = reader.ReadLine()) != null)
                                {
                                    if (File.Exists(cancelPath))
                                    {
                                        cancelled = true;
                                        break;
                                    }
                                    line = line.Trim();
                                    if (!line.StartsWith("data:"))
                                    {
                                        continue;
                                    }
                                    string dataStr = line.Substring(5).Trim();
                                    if (dataStr.Length == 0)
                                    {
                                        continue;
                                    }
                                    if (dataStr == "[DONE]")
                                    {
                                        streamDone = true;
                                        break;
                                    }
                                    Dictionary<string, object> chunk;
                                    try
                                    {
                                        object parsed = McpJson.DeserializeObject(dataStr);
                                        chunk = parsed as Dictionary<string, object>;
                                    }
                                    catch
                                    {
                                        chunk = null;
                                    }
                                    if (chunk == null)
                                    {
                                        continue;
                                    }
                                    object errObj = null;
                                    chunk.TryGetValue("error", out errObj);
                                    if (errObj != null)
                                    {
                                        httpError = "SSE stream error: " + McpJson.Serialize(errObj);
                                        break;
                                    }
                                    object usageObj = null;
                                    chunk.TryGetValue("usage", out usageObj);
                                    Dictionary<string, object> usageDict = usageObj as Dictionary<string, object>;
                                    if (usageDict != null)
                                    {
                                        usage = usageDict;
                                    }
                                    object timingsObj = null;
                                    chunk.TryGetValue("timings", out timingsObj);
                                    Dictionary<string, object> timingsDict = timingsObj as Dictionary<string, object>;
                                    if (timingsDict != null)
                                    {
                                        timings = timingsDict;
                                    }
                                    object choicesObj = null;
                                    chunk.TryGetValue("choices", out choicesObj);
                                    IList choices = choicesObj as IList;
                                    if (choices != null && choices.Count > 0)
                                    {
                                        Dictionary<string, object> choice = choices[0] as Dictionary<string, object>;
                                        if (choice != null)
                                        {
                                            object frObj = null;
                                            choice.TryGetValue("finish_reason", out frObj);
                                            if (frObj is string && !string.IsNullOrEmpty((string)frObj))
                                            {
                                                finishReason = (string)frObj;
                                            }
                                            object deltaObj = null;
                                            choice.TryGetValue("delta", out deltaObj);
                                            Dictionary<string, object> delta = deltaObj as Dictionary<string, object>;
                                            if (delta != null)
                                            {
                                                object rcObj = null;
                                                delta.TryGetValue("reasoning_content", out rcObj);
                                                string rPart = CoerceTextPiece(rcObj);
                                                if (string.IsNullOrEmpty(rPart))
                                                {
                                                    delta.TryGetValue("reasoning", out rcObj);
                                                    rPart = CoerceTextPiece(rcObj);
                                                }
                                                object cObj = null;
                                                delta.TryGetValue("content", out cObj);
                                                string cPart = CoerceTextPiece(cObj);
                                                if (!string.IsNullOrEmpty(rPart))
                                                {
                                                    if (ttft == null)
                                                    {
                                                        ttft = sw.Elapsed.TotalSeconds;
                                                    }
                                                    reasoningSb.Append(rPart);
                                                }
                                                if (!string.IsNullOrEmpty(cPart))
                                                {
                                                    if (ttft == null)
                                                    {
                                                        ttft = sw.Elapsed.TotalSeconds;
                                                    }
                                                    contentSb.Append(cPart);
                                                }
                                            }
                                        }
                                    }
                                    double nowMono = sw.Elapsed.TotalMilliseconds;
                                    if (nowMono - lastFlush >= 120.0)
                                    {
                                        lastFlush = nowMono;
                                        job["content"] = contentSb.ToString();
                                        job["reasoning"] = reasoningSb.ToString();
                                        job["state"] = "running";
                                        job["metrics"] = BuildMetrics(jobId, caller, cfg, sw.Elapsed.TotalSeconds, ttft, usage, timings, stage, reasoningEffort, null, finishReason, null, reasoningSb.Length);
                                        job["updated_at"] = NowIso();
                                        try
                                        {
                                            McpPaths.AtomicWriteJson(jobPath, job);
                                        }
                                        catch
                                        {
                                        }
                                    }
                                }
                                // 取消/超时后流可能以 ReadLine()==null 正常收尾（而非抛异常），
                                // 此时必须按取消令牌状态归类，不能把半截内容当成完成。
                                if (!cancelled && cts.IsCancellationRequested)
                                {
                                    if (File.Exists(cancelPath))
                                    {
                                        cancelled = true;
                                    }
                                    else
                                    {
                                        timedOut = true;
                                    }
                                }
                                if (!cancelled && !timedOut && httpError == null && !streamDone && finishReason == null && contentSb.Length == 0)
                                {
                                    httpError = "SSE stream closed prematurely without content or [DONE]";
                                }
                            }
                        }
                        }
                        finally
                        {
                            cancelReg.Dispose();
                            try { resp.Dispose(); } catch { }
                        }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        if (File.Exists(cancelPath))
                        {
                            cancelled = true;
                        }
                        else
                        {
                            timedOut = true;
                        }
                    }
                    catch (Exception exc)
                    {
                        // 超时回调释放 resp 后，流读取会抛出 ObjectDisposedException / IOException 等；
                        // 此时必须按取消令牌状态归类为 timeout 或用户取消，而不是当成 HTTP 错误。
                        if (cts.IsCancellationRequested)
                        {
                            if (File.Exists(cancelPath))
                            {
                                cancelled = true;
                            }
                            else
                            {
                                timedOut = true;
                            }
                        }
                        else if (File.Exists(cancelPath))
                        {
                            cancelled = true;
                        }
                        else
                        {
                            httpError = exc.GetType().Name + ": " + exc.Message;
                        }
                    }
                    if (!retryWithoutStreamOpts)
                    {
                        break;
                    }
                    }
                }
                }
                finally
                {
                    cancelWatcher.Dispose();
                }
            }

            double elapsed = sw.Elapsed.TotalSeconds;
            string content = contentSb.ToString();
            string reasoning = reasoningSb.ToString();

            string status;
            Dictionary<string, string> receiptFields;
            McpCodeFence.ParseReceipt(content, out status, out receiptFields);

            Dictionary<string, object> metrics = BuildMetrics(jobId, caller, cfg, elapsed, ttft, usage, timings, stage, reasoningEffort, status, finishReason, receiptFields, reasoning.Length);

            result.JobId = jobId;
            result.Content = content;
            result.Reasoning = reasoning;
            result.Status = status;
            if (receiptFields != null)
            {
                result.Receipt = receiptFields;
            }

            if (cancelled)
            {
                try
                {
                    if (File.Exists(cancelPath))
                    {
                        File.Delete(cancelPath);
                    }
                }
                catch
                {
                }
                job["content"] = content;
                job["reasoning"] = reasoning;
                job["state"] = "cancelled";
                job["status_badge"] = "BLOCKED";
                job["receipt"] = ReceiptToDict(receiptFields);
                job["metrics"] = metrics;
                job["error"] = "Cancelled by user in console";
                SetStep(job, "generate", "failed", "cancelled", false);
                job["updated_at"] = NowIso();
                try
                {
                    McpPaths.AtomicWriteJson(jobPath, job);
                }
                catch
                {
                }
                result.ReturnCode = 130;
                result.Error = "Cancelled by user in console";
                result.Metrics = metrics;
                return result;
            }

            if (timedOut)
            {
                job["content"] = content;
                job["reasoning"] = reasoning;
                job["state"] = "failed";
                job["status_badge"] = "BLOCKED";
                job["metrics"] = metrics;
                job["error"] = "Timeout after " + timeoutSec + "s";
                SetStep(job, "generate", "failed", "timeout " + timeoutSec + "s", false);
                job["updated_at"] = NowIso();
                try
                {
                    McpPaths.AtomicWriteJson(jobPath, job);
                }
                catch
                {
                }
                result.ReturnCode = 124;
                result.Error = "Timeout after " + timeoutSec + "s";
                result.Metrics = metrics;
                return result;
            }

            if (httpError != null)
            {
                job["content"] = content;
                job["reasoning"] = reasoning;
                job["state"] = "failed";
                job["status_badge"] = "BLOCKED";
                job["metrics"] = metrics;
                job["error"] = httpError;
                SetStep(job, "generate", "failed", httpError, false);
                job["updated_at"] = NowIso();
                try
                {
                    McpPaths.AtomicWriteJson(jobPath, job);
                }
                catch
                {
                }
                result.ReturnCode = 1;
                result.Error = httpError;
                result.Metrics = metrics;
                return result;
            }

            try
            {
                if (File.Exists(cancelPath))
                {
                    File.Delete(cancelPath);
                }
            }
            catch
            {
            }

            job["content"] = content;
            job["reasoning"] = reasoning;
            job["state"] = "done";
            job["status_badge"] = status;
            job["receipt"] = ReceiptToDict(receiptFields);
            job["metrics"] = metrics;
            SetStep(job, "generate", "done", string.Format(CultureInfo.InvariantCulture, "{0}s", Math.Round(elapsed, 1)), false);
            job["updated_at"] = NowIso();
            try
            {
                McpPaths.AtomicWriteJson(jobPath, job);
            }
            catch
            {
            }

            result.ReturnCode = 0;
            result.Metrics = metrics;
            return result;
        }

        private static Dictionary<string, object> NewStep(string id, string label, string status, string detail)
        {
            Dictionary<string, object> step = new Dictionary<string, object>();
            step["id"] = id;
            step["label"] = label;
            step["status"] = status;
            step["detail"] = detail;
            return step;
        }

        private static Dictionary<string, object> NewMessage(string role, string content)
        {
            Dictionary<string, object> msg = new Dictionary<string, object>();
            msg["role"] = role;
            msg["content"] = content;
            return msg;
        }

        private static Dictionary<string, object> NewDict(params object[] kvPairs)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kvPairs.Length; i += 2)
            {
                d[(string)kvPairs[i]] = kvPairs[i + 1];
            }
            return d;
        }

        private static Dictionary<string, object> ReceiptToDict(Dictionary<string, string> receipt)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            if (receipt != null)
            {
                foreach (KeyValuePair<string, string> kv in receipt)
                {
                    d[kv.Key] = kv.Value;
                }
            }
            return d;
        }

        private static void SetStep(Dictionary<string, object> job, string stepId, string status, string detail)
        {
            SetStep(job, stepId, status, detail, false);
        }

        private static void SetStep(Dictionary<string, object> job, string stepId, string status, string detail, bool unusedWriteNow)
        {
            List<Dictionary<string, object>> steps = job["steps"] as List<Dictionary<string, object>>;
            if (steps == null)
            {
                steps = new List<Dictionary<string, object>>();
                job["steps"] = steps;
            }
            Dictionary<string, object> target = null;
            foreach (Dictionary<string, object> step in steps)
            {
                if (McpJson.GetString(step, "id", "") == stepId)
                {
                    target = step;
                    break;
                }
            }
            if (target == null)
            {
                target = NewStep(stepId, stepId, "pending", "");
                steps.Add(target);
            }
            target["status"] = status;
            if (detail != null)
            {
                target["detail"] = detail;
            }
            job["updated_at"] = NowIso();
        }

        private static Dictionary<string, object> BuildMetrics(
            string jobId, string caller, McpBackendConfig cfg, double elapsed, double? ttft,
            Dictionary<string, object> usage, Dictionary<string, object> timings,
            string stage, string reasoningEffort, string status, string finishReason,
            Dictionary<string, string> receipt, int reasoningChars)
        {
            Dictionary<string, object> metrics = new Dictionary<string, object>();
            metrics["job_id"] = jobId;
            metrics["caller"] = caller ?? "manual";
            metrics["backend"] = cfg != null ? cfg.Id : "default";
            metrics["elapsed_sec"] = Math.Round(elapsed, 2);
            metrics["ttft_sec"] = ttft;
            metrics["prompt_tokens"] = usage != null ? GetObj(usage, "prompt_tokens") : null;
            object cached = null;
            object reasoningTokens = null;
            if (usage != null)
            {
                object detailsObj = null;
                usage.TryGetValue("prompt_tokens_details", out detailsObj);
                Dictionary<string, object> details = detailsObj as Dictionary<string, object>;
                if (details != null)
                {
                    detailsObj = null;
                    details.TryGetValue("cached_tokens", out detailsObj);
                    cached = detailsObj;
                }
                object compDetObj = null;
                usage.TryGetValue("completion_tokens_details", out compDetObj);
                Dictionary<string, object> compDet = compDetObj as Dictionary<string, object>;
                if (compDet != null)
                {
                    compDet.TryGetValue("reasoning_tokens", out reasoningTokens);
                }
            }
            if (cached == null && timings != null)
            {
                timings.TryGetValue("cache_n", out cached);
            }
            metrics["cached_tokens"] = cached;
            metrics["completion_tokens"] = usage != null ? GetObj(usage, "completion_tokens") : null;
            metrics["reasoning_tokens"] = reasoningTokens;
            metrics["reasoning_chars"] = reasoningChars;
            object tps = null;
            if (timings != null)
            {
                timings.TryGetValue("predicted_per_second", out tps);
            }
            if (tps == null && usage != null)
            {
                object ct = GetObj(usage, "completion_tokens");
                long ctVal = 0;
                if (ct != null)
                {
                    try { ctVal = Convert.ToInt64(ct, CultureInfo.InvariantCulture); } catch { ctVal = 0; }
                }
                if (ctVal > 0 && elapsed > 0)
                {
                    double ttftSec = ttft ?? 0.0;
                    double denom = Math.Max(0.05, elapsed - ttftSec);
                    tps = Math.Round(ctVal / denom, 1);
                }
            }
            metrics["predicted_per_second"] = tps;
            object pps = null;
            if (timings != null)
            {
                timings.TryGetValue("prompt_per_second", out pps);
            }
            metrics["prompt_per_second"] = pps;
            metrics["stage"] = stage ?? "execute";
            metrics["reasoning_effort"] = reasoningEffort;
            metrics["status"] = status;
            metrics["finish_reason"] = finishReason;
            metrics["receipt"] = ReceiptToDict(receipt);
            metrics["timings"] = timings ?? new Dictionary<string, object>();
            return metrics;
        }

        private static object GetObj(Dictionary<string, object> d, string key)
        {
            object v = null;
            if (d != null && d.TryGetValue(key, out v))
            {
                return v;
            }
            return null;
        }

        // ----- 验收 / 列表 / 省流账本 -----

        private static readonly object _ledgerRevokeLock = new object();

        private static string GetLedgerMutexName(string ledgerPath)
        {
            string norm = Path.GetFullPath(ledgerPath).ToLowerInvariant();
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(norm));
                StringBuilder sb = new StringBuilder("Local\\LoomC_Ledger_");
                for (int i = 0; i < 12; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static void RevokeJobFromLedger(string liveDir, Dictionary<string, object> jobData)
        {
            if (string.IsNullOrEmpty(liveDir) || jobData == null)
            {
                return;
            }
            string jid = McpJson.GetString(jobData, "job_id", "").Trim();
            if (jid.Length == 0)
            {
                return;
            }
            try
            {
                DirectoryInfo d1 = Directory.GetParent(Path.GetFullPath(liveDir));
                DirectoryInfo d2 = d1 != null ? d1.Parent : null;
                if (d2 == null)
                {
                    return;
                }
                string ledgerPath = Path.Combine(d2.FullName, "savings_ledger.json");
                if (!File.Exists(ledgerPath))
                {
                    return;
                }
                lock (_ledgerRevokeLock)
                {
                    using (Mutex mtx = new Mutex(false, GetLedgerMutexName(ledgerPath)))
                    {
                        bool held = false;
                        try
                        {
                            try { held = mtx.WaitOne(3000); }
                            catch (AbandonedMutexException) { held = true; }
                            if (!held) return;

                            Dictionary<string, object> ledger = McpJson.DeserializeDict(File.ReadAllText(ledgerPath, Encoding.UTF8));
                            if (ledger == null)
                            {
                                return;
                            }
                            IList recIds = GetObj(ledger, "recorded_job_ids") as IList;
                            if (recIds == null)
                            {
                                return;
                            }
                            List<object> kept = new List<object>();
                            bool found = false;
                            foreach (object item in recIds)
                            {
                                string s = item != null ? item.ToString() : "";
                                if (string.Equals(s, jid, StringComparison.OrdinalIgnoreCase))
                                {
                                    found = true;
                                    continue;
                                }
                                if (s.Length > 0)
                                {
                                    kept.Add(s);
                                }
                            }
                            if (!found)
                            {
                                return;
                            }
                            ledger["recorded_job_ids"] = kept;
                            Dictionary<string, object> days = GetObj(ledger, "days") as Dictionary<string, object>;
                            string started = McpJson.GetString(jobData, "started_at", "");
                            string dayKey = started.Length >= 10 ? started.Substring(0, 10) : DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            if (days != null && days.ContainsKey(dayKey))
                            {
                                Dictionary<string, object> bucket = days[dayKey] as Dictionary<string, object>;
                                if (bucket != null)
                                {
                                    Dictionary<string, object> metrics = GetObj(jobData, "metrics") as Dictionary<string, object>;
                                    long inTok = metrics != null ? Math.Max(0L, ToLong(GetObj(metrics, "prompt_tokens"))) : 0L;
                                    long outTok = metrics != null ? Math.Max(0L, ToLong(GetObj(metrics, "completion_tokens"))) : 0L;
                                    long cacheTok = metrics != null ? Math.Max(0L, ToLong(GetObj(metrics, "cached_tokens"))) : 0L;
                                    bucket["jobs"] = Math.Max(0L, ToLong(GetObj(bucket, "jobs")) - 1L);
                                    bucket["input_tokens"] = Math.Max(0L, ToLong(GetObj(bucket, "input_tokens")) - inTok);
                                    bucket["output_tokens"] = Math.Max(0L, ToLong(GetObj(bucket, "output_tokens")) - outTok);
                                    bucket["cached_tokens"] = Math.Max(0L, ToLong(GetObj(bucket, "cached_tokens")) - cacheTok);
                                }
                            }
                            McpPaths.AtomicWriteJson(ledgerPath, ledger);
                        }
                        finally
                        {
                            if (held)
                            {
                                try { mtx.ReleaseMutex(); } catch { }
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        public static Dictionary<string, object> RecordVerify(string liveDir, string jobId, string result, string note)
        {
            string[] valid = new string[] { "pass", "retry", "fail" };
            bool ok = false;
            foreach (string v in valid)
            {
                if (v == result)
                {
                    ok = true;
                    break;
                }
            }
            if (!ok)
            {
                throw new ArgumentException("invalid verify result: " + result + ", expected one of pass/retry/fail");
            }

            string jobPath = McpPaths.SafeJobFile(liveDir, jobId, ".json");
            if (!File.Exists(jobPath))
            {
                throw new FileNotFoundException(jobPath);
            }
            Dictionary<string, object> data = McpJson.DeserializeDict(File.ReadAllText(jobPath, Encoding.UTF8));

            Dictionary<string, object> verify = new Dictionary<string, object>();
            verify["result"] = result;
            verify["note"] = note ?? "";
            verify["at"] = NowIso();
            data["verify"] = verify;

            List<Dictionary<string, object>> steps = new List<Dictionary<string, object>>();
            object stepsObj = null;
            if (data.TryGetValue("steps", out stepsObj) && stepsObj is IEnumerable && !(stepsObj is string))
            {
                foreach (object item in (IEnumerable)stepsObj)
                {
                    Dictionary<string, object> sd = item as Dictionary<string, object>;
                    if (sd != null)
                    {
                        steps.Add(sd);
                    }
                }
            }
            data["steps"] = steps;
            string detail = !string.IsNullOrEmpty(note) ? result + ": " + note : result;
            Dictionary<string, object> target = null;
            foreach (Dictionary<string, object> step in steps)
            {
                if (McpJson.GetString(step, "id", "") == "verify")
                {
                    target = step;
                    break;
                }
            }
            if (target == null)
            {
                target = NewStep("verify", "编排验收", "pending", "");
                steps.Add(target);
            }
            target["status"] = result == "pass" ? "done" : "failed";
            target["detail"] = detail;
            data["updated_at"] = NowIso();

            McpPaths.AtomicWriteJson(jobPath, data);
            if (result == "fail")
            {
                RevokeJobFromLedger(liveDir, data);
            }
            return data;
        }

        public static List<Dictionary<string, object>> ListJobs(string liveDir, int limit)
        {
            List<Dictionary<string, object>> jobs = new List<Dictionary<string, object>>();
            string target = string.IsNullOrEmpty(liveDir) ? McpPaths.LiveJobsDir : liveDir;
            if (!Directory.Exists(target))
            {
                return jobs;
            }
            string[] names;
            try
            {
                names = Directory.GetFiles(target, "*.json");
            }
            catch
            {
                return jobs;
            }
            foreach (string path in names)
            {
                string name = Path.GetFileName(path);
                if (name.Contains(".tmp."))
                {
                    continue;
                }
                try
                {
                    Dictionary<string, object> data = McpJson.DeserializeDict(File.ReadAllText(path, Encoding.UTF8));
                    if (data.Count > 0)
                    {
                        jobs.Add(data);
                    }
                }
                catch
                {
                    continue;
                }
            }
            jobs.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare(McpJson.GetString(b, "updated_at", ""), McpJson.GetString(a, "updated_at", ""), StringComparison.Ordinal);
            });
            if (limit <= 0)
            {
                return jobs;
            }
            if (jobs.Count > limit)
            {
                return jobs.GetRange(0, limit);
            }
            return jobs;
        }

        public static List<Dictionary<string, object>> DiscoverLocalBackends(int timeoutMs)
        {
            string[][] candidates = new string[][]
            {
                new string[] { "ollama", "Ollama", "http://127.0.0.1:11434" },
                new string[] { "lmstudio", "LM Studio", "http://127.0.0.1:1234" },
                new string[] { "basalt", "Basalt", "http://127.0.0.1:8001" },
                new string[] { "llamacpp", "llama.cpp", "http://127.0.0.1:8080" },
                new string[] { "vllm", "vLLM", "http://127.0.0.1:8000" }
            };
            List<Dictionary<string, object>> found = new List<Dictionary<string, object>>();
            for (int i = 0; i < candidates.Length; i++)
            {
                McpBackendConfig probeCfg = new McpBackendConfig();
                probeCfg.Id = candidates[i][0];
                probeCfg.Engine = candidates[i][0];
                probeCfg.DisplayName = candidates[i][1];
                probeCfg.BaseUrl = candidates[i][2];
                Dictionary<string, object> h = ProbeHealth(probeCfg, timeoutMs);
                if (McpJson.GetBool(h, "reachable", false))
                {
                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["id"] = probeCfg.Id;
                    item["display_name"] = probeCfg.DisplayName;
                    item["engine"] = probeCfg.Engine;
                    item["base_url"] = probeCfg.BaseUrl;
                    item["reachable"] = true;
                    item["models"] = GetObj(h, "models");
                    found.Add(item);
                }
            }
            return found;
        }

        public static Dictionary<string, object> SummarizeTokenSavings(string liveDir)
        {
            List<Dictionary<string, object>> jobs = ListJobs(liveDir, 0);
            string todayStr = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            long promptTokens = 0;
            long cachedTokens = 0;
            long completionTokens = 0;
            int totalJobs = 0;
            int todayJobs = 0;
            HashSet<string> recordedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (!string.IsNullOrEmpty(liveDir))
                {
                    DirectoryInfo d1 = Directory.GetParent(Path.GetFullPath(liveDir));
                    DirectoryInfo d2 = d1 != null ? d1.Parent : null;
                    if (d2 != null)
                    {
                        string ledgerPath = Path.Combine(d2.FullName, "savings_ledger.json");
                        if (File.Exists(ledgerPath))
                        {
                            Dictionary<string, object> ledger = McpJson.DeserializeDict(File.ReadAllText(ledgerPath, Encoding.UTF8));
                            if (ledger != null)
                            {
                                object idsObj = GetObj(ledger, "recorded_job_ids");
                                System.Collections.IList ids = idsObj as System.Collections.IList;
                                if (ids != null)
                                    foreach (object id in ids)
                                        if (id != null && !string.IsNullOrEmpty(id.ToString())) recordedIds.Add(id.ToString());
                                Dictionary<string, object> days = GetObj(ledger, "days") as Dictionary<string, object>;
                                if (days != null)
                                {
                                    foreach (KeyValuePair<string, object> kv in days)
                                    {
                                        Dictionary<string, object> b = kv.Value as Dictionary<string, object>;
                                        if (b == null) continue;
                                        int jc = (int)ToLong(GetObj(b, "jobs"));
                                        totalJobs += jc;
                                        if (string.Equals(kv.Key, todayStr, StringComparison.OrdinalIgnoreCase)) todayJobs += jc;
                                        promptTokens += ToLong(GetObj(b, "input_tokens"));
                                        cachedTokens += ToLong(GetObj(b, "cached_tokens"));
                                        completionTokens += ToLong(GetObj(b, "output_tokens"));
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            foreach (Dictionary<string, object> job in jobs)
            {
                string jid = GetObj(job, "job_id") != null ? GetObj(job, "job_id").ToString() : "";
                if (!string.IsNullOrEmpty(jid) && recordedIds.Contains(jid)) continue;
                string state = (GetObj(job, "state") != null ? GetObj(job, "state").ToString() : "").Trim().ToLowerInvariant();
                Dictionary<string, object> ver = GetObj(job, "verify") as Dictionary<string, object>;
                string verRes = (ver != null && GetObj(ver, "result") != null ? GetObj(ver, "result").ToString() : "").Trim().ToLowerInvariant();
                if (state == "failed" || state == "cancelled" || state == "error" || verRes == "fail") continue;

                object metricsObj = null;
                job.TryGetValue("metrics", out metricsObj);
                Dictionary<string, object> metrics = metricsObj as Dictionary<string, object>;
                totalJobs++;
                string started = GetObj(job, "started_at") != null ? GetObj(job, "started_at").ToString() : "";
                if (started.Length >= 10 && string.Equals(started.Substring(0, 10), todayStr, StringComparison.Ordinal))
                {
                    todayJobs++;
                }
                if (metrics == null)
                {
                    continue;
                }
                promptTokens += ToLong(GetObj(metrics, "prompt_tokens"));
                cachedTokens += ToLong(GetObj(metrics, "cached_tokens"));
                completionTokens += ToLong(GetObj(metrics, "completion_tokens"));
            }
            double estUsdSaved = Math.Round(promptTokens * 3.0 / 1000000.0 + completionTokens * 15.0 / 1000000.0, 4);
            Dictionary<string, object> summary = new Dictionary<string, object>();
            summary["total_jobs"] = totalJobs;
            summary["today_jobs"] = todayJobs;
            summary["saved_output_tokens"] = completionTokens;
            summary["saved_input_tokens"] = promptTokens;
            summary["cached_kv_tokens"] = cachedTokens;
            summary["est_usd_saved"] = estUsdSaved;
            return summary;
        }

        private static long ToLong(object v)
        {
            if (v is int)
            {
                return (int)v;
            }
            if (v is long)
            {
                return (long)v;
            }
            if (v is decimal)
            {
                return (long)(decimal)v;
            }
            if (v is double)
            {
                return (long)(double)v;
            }
            return 0;
        }
    }
}
