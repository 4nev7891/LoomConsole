// -*- coding: utf-8 -*-
// AgentLoopHelper.cs — LoomC Agent 循环辅助模块
// （C# 5.0 / .NET Framework 4.x，零第三方依赖，严禁 C# 6+ 语法）
// 职责：文件精确编辑、目录递归搜索、旧工具消息压缩、
//       XML 工具调用标签清理、重复调用卡死检测。

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LoomC
{
    public static class AgentLoopHelper
    {
        // ===================================================================
        // 1. EditFileContent — 精确文本替换编辑
        // ===================================================================
        public static string EditFileContent(string filePath, string target, string replacement, bool replaceAll)
        {
            if (string.IsNullOrEmpty(filePath) || filePath.Trim().Length == 0)
            {
                return "错误: filePath 不能为空";
            }
            if (!File.Exists(filePath))
            {
                return "错误: 文件不存在: " + filePath;
            }
            if (string.IsNullOrEmpty(target) || target.Length == 0)
            {
                return "错误: target 不能为空";
            }

            string content;
            Encoding sourceEncoding;
            try
            {
                content = ReadFileWithEncodingFallback(filePath, out sourceEncoding);
            }
            catch (Exception exc)
            {
                return "错误: 读取文件失败 - " + exc.Message;
            }

            bool hasCrlf = content.Contains("\r\n");

            // 优先精确匹配
            int count = CountOccurrences(content, target);
            string working = content;
            string workTarget = target;
            bool normalized = false;

            if (count == 0)
            {
                // 回退：文件与 target 统一为 \n 后匹配
                working = content.Replace("\r\n", "\n");
                workTarget = target.Replace("\r\n", "\n");
                count = CountOccurrences(working, workTarget);
                normalized = count > 0;
            }

            if (count == 0)
            {
                return "错误: 未在文件中找到目标文本，请先使用 read_file 核对精确内容";
            }
            if (count > 1 && !replaceAll)
            {
                return "错误: 目标文本在文件中出现 " + count + " 处，请提供更多上下文行使其唯一，或设置 replace_all=true";
            }

            int replaceCount = replaceAll ? count : 1;
            string workReplacement = normalized ? (replacement ?? "").Replace("\r\n", "\n") : (replacement ?? "");
            string result = ReplaceNth(working, workTarget, workReplacement, replaceCount);

            // 归一化命中时按原文件换行风格写回
            if (normalized && hasCrlf)
            {
                result = result.Replace("\n", "\r\n");
            }

            try
            {
                // 保持原文件编码（UTF-8 有/无 BOM、UTF-16 LE/BE、GBK），只改目标文本
                File.WriteAllText(filePath, result, sourceEncoding);
            }
            catch (Exception exc)
            {
                return "错误: 写入文件失败 - " + exc.Message;
            }

            int lines = CountLines(result);
            return "成功修改文件: " + filePath + "（替换 " + replaceCount + " 处，当前共 " + lines + " 行）";
        }

        private const long MaxEditFileBytes = 16 * 1024 * 1024; // 16MB

        private static string ReadFileWithEncodingFallback(string path, out Encoding detectedEncoding)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length;
                if (len > MaxEditFileBytes)
                {
                    throw new IOException("文件超过 16 MB 限制，拒绝整文件编辑");
                }
                byte[] buf = new byte[len];
                int read = 0;
                while (read < buf.Length)
                {
                    int n = fs.Read(buf, read, buf.Length - read);
                    if (n <= 0)
                    {
                        break;
                    }
                    read += n;
                }

                // 1) BOM 优先：UTF-8 with BOM / UTF-16 LE / UTF-16 BE
                if (read >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF)
                {
                    detectedEncoding = new UTF8Encoding(true);
                    return Encoding.UTF8.GetString(buf, 3, read - 3);
                }
                if (read >= 2 && buf[0] == 0xFF && buf[1] == 0xFE)
                {
                    detectedEncoding = new UnicodeEncoding(false, true);
                    return Encoding.Unicode.GetString(buf, 2, read - 2);
                }
                if (read >= 2 && buf[0] == 0xFE && buf[1] == 0xFF)
                {
                    detectedEncoding = new UnicodeEncoding(true, true);
                    return Encoding.BigEndianUnicode.GetString(buf, 2, read - 2);
                }

                try
                {
                    // 严格 UTF-8（非法字节序列抛异常）
                    UTF8Encoding strict = new UTF8Encoding(false, true);
                    detectedEncoding = new UTF8Encoding(false);
                    return strict.GetString(buf, 0, read);
                }
                catch (DecoderFallbackException)
                {
                    // 回退 GBK（codepage 936）
                    Encoding gbk = Encoding.GetEncoding(936);
                    detectedEncoding = gbk;
                    return gbk.GetString(buf, 0, read);
                }
            }
        }

        private static int CountOccurrences(string source, string value)
        {
            if (source == null || value == null || value.Length == 0)
            {
                return 0;
            }
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = source.IndexOf(value, idx, StringComparison.Ordinal);
                if (idx < 0)
                {
                    break;
                }
                count++;
                idx += value.Length;
            }
            return count;
        }

        private static string ReplaceNth(string source, string value, string replacement, int n)
        {
            StringBuilder sb = new StringBuilder(source.Length);
            int idx = 0;
            int done = 0;
            while (done < n)
            {
                int pos = source.IndexOf(value, idx, StringComparison.Ordinal);
                if (pos < 0)
                {
                    break;
                }
                sb.Append(source.Substring(idx, pos - idx));
                sb.Append(replacement);
                idx = pos + value.Length;
                done++;
            }
            sb.Append(source.Substring(idx));
            return sb.ToString();
        }

        private static int CountLines(string text)
        {
            if (text == null || text.Length == 0)
            {
                return 0;
            }
            string[] parts = text.Split('\n');
            int m = parts.Length;
            if (m > 0 && parts[m - 1].Length == 0)
            {
                m--;
            }
            return m;
        }

        // ===================================================================
        // 2. GrepSearchDir — 目录递归搜索
        // ===================================================================
        private static readonly HashSet<string> GrepSkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", "node_modules", "bin", "obj", ".vs", "__pycache__", "dist", ".venv", "venv"
        };

        private const long GrepMaxFileSize = 2 * 1024 * 1024; // 2MB
        private const int GrepMaxDepth = 12;

        public static string GrepSearchDir(string root, string query, string filePattern, bool isRegex, int maxResults)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return "错误: 目录不存在: " + root;
            }
            if (string.IsNullOrEmpty(query))
            {
                return "错误: query 不能为空";
            }
            if (maxResults <= 0)
            {
                maxResults = 50;
            }
            if (maxResults > 200)
            {
                maxResults = 200;
            }

            Regex regex = null;
            if (isRegex)
            {
                try
                {
                    regex = new Regex(query, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                }
                catch (ArgumentException exc)
                {
                    return "错误: 正则表达式无效 - " + exc.Message;
                }
            }

            string rootFull;
            try
            {
                rootFull = Path.GetFullPath(root);
            }
            catch (Exception exc)
            {
                return "错误: 无效目录路径 - " + exc.Message;
            }
            if (!rootFull.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                rootFull += Path.DirectorySeparatorChar;
            }

            List<string> hits = new List<string>();
            bool truncated = false;
            SearchDirRecursive(rootFull, rootFull, query, filePattern, isRegex, regex, maxResults, hits, 0, ref truncated);

            if (hits.Count == 0)
            {
                return "未找到匹配内容";
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < hits.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append('\n');
                }
                sb.Append(hits[i]);
            }
            if (truncated)
            {
                sb.Append('\n');
                sb.Append("... (已达最大结果数 " + maxResults + " 条，可缩小目录或关键词)");
            }
            return sb.ToString();
        }

        private static void SearchDirRecursive(
            string dir, string rootFull, string query, string filePattern,
            bool isRegex, Regex regex, int maxResults, List<string> hits, int depth, ref bool truncated)
        {
            if (depth >= GrepMaxDepth)
            {
                return;
            }

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(dir);
            }
            catch
            {
                return;
            }
            foreach (string sub in subDirs)
            {
                string name = Path.GetFileName(sub);
                if (name.Length == 0 || GrepSkipDirs.Contains(name))
                {
                    continue;
                }
                // 跳过符号链接/NTFS Junction，防止 grep_search 穿透工作区边界
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }
                SearchDirRecursive(sub, rootFull, query, filePattern, isRegex, regex, maxResults, hits, depth + 1, ref truncated);
                if (truncated)
                {
                    return;
                }
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch
            {
                return;
            }
            foreach (string file in files)
            {
                if (truncated)
                {
                    return;
                }
                string fileName = Path.GetFileName(file);
                if (!MatchFilePattern(fileName, filePattern))
                {
                    continue;
                }

                long size;
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                    size = new FileInfo(file).Length;
                }
                catch
                {
                    continue;
                }
                if (size > GrepMaxFileSize)
                {
                    continue;
                }
                if (IsBinaryFile(file))
                {
                    continue;
                }

                int lineNo = 0;
                try
                {
                    using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            lineNo++;
                            bool matched;
                            if (isRegex && regex != null)
                            {
                                try
                                {
                                    matched = regex.IsMatch(line);
                                }
                                catch (RegexMatchTimeoutException)
                                {
                                    matched = false;
                                }
                                catch
                                {
                                    matched = false;
                                }
                            }
                            else
                            {
                                matched = line.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                            }

                            if (matched)
                            {
                                string rel = file;
                                if (file.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                                {
                                    rel = file.Substring(rootFull.Length);
                                }
                                string show = line.Length > 200 ? line.Substring(0, 200) : line;
                                hits.Add(rel + ":" + lineNo + ": " + show);
                                if (hits.Count >= maxResults)
                                {
                                    truncated = true;
                                    return;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // 读取失败的文件静默跳过
                }
            }
        }

        private static bool MatchFilePattern(string fileName, string pattern)
        {
            if (string.IsNullOrEmpty(pattern) || pattern.Trim().Length == 0)
            {
                return true;
            }
            if (pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0)
            {
                // 子串匹配（不区分大小写）
                return fileName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            // 通配符匹配（* / ?）
            return WildcardMatch(fileName.ToUpperInvariant(), pattern.ToUpperInvariant());
        }

        private static bool WildcardMatch(string s, string p)
        {
            int si = 0, pi = 0;
            int starP = -1, starS = 0;
            while (si < s.Length)
            {
                if (pi < p.Length && (p[pi] == '?' || p[pi] == s[si]))
                {
                    si++;
                    pi++;
                }
                else if (pi < p.Length && p[pi] == '*')
                {
                    starP = pi;
                    starS = si;
                    pi++;
                }
                else if (starP >= 0)
                {
                    pi = starP + 1;
                    starS++;
                    si = starS;
                }
                else
                {
                    return false;
                }
            }
            while (pi < p.Length && p[pi] == '*')
            {
                pi++;
            }
            return pi == p.Length;
        }

        private static bool IsBinaryFile(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int cap = 4096;
                    byte[] buf = new byte[cap];
                    int read = 0;
                    while (read < cap)
                    {
                        int n = fs.Read(buf, read, cap - read);
                        if (n <= 0)
                        {
                            break;
                        }
                        read += n;
                    }
                    for (int i = 0; i < read; i++)
                    {
                        if (buf[i] == 0)
                        {
                            return true;
                        }
                    }
                    return false;
                }
            }
            catch
            {
                return true;
            }
        }

        // ===================================================================
        // 3. CompactOldToolMessages — 旧工具消息压缩
        // ===================================================================
        public static int CompactOldToolMessages(List<Dictionary<string, object>> messages, int keepRecentToolCount, int maxTotalToolChars)
        {
            if (messages == null || messages.Count == 0)
            {
                return 0;
            }
            if (keepRecentToolCount < 0)
            {
                keepRecentToolCount = 0;
            }

            List<int> toolIdx = new List<int>();
            long totalChars = 0;
            for (int i = 0; i < messages.Count; i++)
            {
                Dictionary<string, object> msg = messages[i];
                if (msg == null)
                {
                    continue;
                }
                object roleObj;
                if (!msg.TryGetValue("role", out roleObj) || roleObj == null)
                {
                    continue;
                }
                if (!string.Equals(Convert.ToString(roleObj), "tool", StringComparison.Ordinal))
                {
                    continue;
                }
                object contentObj;
                if (!msg.TryGetValue("content", out contentObj) || !(contentObj is string))
                {
                    continue;
                }
                toolIdx.Add(i);
                totalChars += ((string)contentObj).Length;
            }

            if (totalChars <= maxTotalToolChars || toolIdx.Count <= keepRecentToolCount)
            {
                return 0;
            }

            int compacted = 0;
            int keepFrom = toolIdx.Count - keepRecentToolCount;
            for (int i = 0; i < keepFrom; i++)
            {
                int idx = toolIdx[i];
                string c = (string)messages[idx]["content"];
                if (c.Length > 600 && c.IndexOf("早期工具输出已自动压缩", StringComparison.Ordinal) < 0)
                {
                    string compact = c.Substring(0, 260)
                        + "\n... [早期工具输出已自动压缩，原长 " + c.Length + " 字符；如需完整内容请重新调用工具] ...\n"
                        + c.Substring(c.Length - 140);
                    messages[idx]["content"] = compact;
                    compacted++;
                }
            }
            return compacted;
        }

        // ===================================================================
        // 4. StripXmlToolCallTags — 清理 XML 工具调用标签
        // ===================================================================
        public static string StripXmlToolCallTags(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text ?? "";
            }

            // 移除闭合块（跨行、不区分大小写）
            string s = Regex.Replace(text, @"<tool_call>[\s\S]*?</tool_call>", "", RegexOptions.IgnoreCase);
            // 移除流式输出末尾尚未闭合的尾部
            s = Regex.Replace(s, @"<tool_call>[\s\S]*$", "", RegexOptions.IgnoreCase);
            // 仅 Trim 首尾多余空行，保留正常换行
            return s.Trim('\r', '\n');
        }
    }

    // =======================================================================
    // 5. ToolLoopStuckDetector — 重复调用卡死检测
    // =======================================================================
    public sealed class ToolLoopStuckDetector
    {
        private string _lastName;
        private string _lastArgs;
        private int _repeatCount;

        public int RecordCall(string name, string argsJson)
        {
            string n = NormalizeWhitespace(name);
            string a = NormalizeWhitespace(argsJson);

            lock (_lock)
            {
                if (_repeatCount > 0
                    && string.Equals(_lastName, n, StringComparison.Ordinal)
                    && string.Equals(_lastArgs, a, StringComparison.Ordinal))
                {
                    _repeatCount++;
                }
                else
                {
                    _lastName = n;
                    _lastArgs = a;
                    _repeatCount = 1;
                }
                return _repeatCount;
            }
        }

        private readonly object _lock = new object();

        public void Reset()
        {
            lock (_lock)
            {
                _lastName = null;
                _lastArgs = null;
                _repeatCount = 0;
            }
        }

        public static string BuildRepeatNudge(string name, int count)
        {
            return "\n[系统提示：你已连续 " + count + " 次以完全相同参数调用 " + name
                + "，请勿重复相同调用；请换用其他方法、检查错误原因，或直接整理当前结果回复用户。]";
        }

        private static string NormalizeWhitespace(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }
            StringBuilder sb = new StringBuilder(s.Length);
            bool inQuotes = false;
            bool escaped = false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (inQuotes)
                {
                    sb.Append(ch);
                    if (escaped) { escaped = false; }
                    else if (ch == '\\') { escaped = true; }
                    else if (ch == '"') { inQuotes = false; }
                }
                else
                {
                    if (ch == '"')
                    {
                        inQuotes = true;
                        sb.Append(ch);
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
            }
            return sb.ToString();
        }
    }
}
