// -*- coding: utf-8 -*-
// IncrementalPatchEngine.cs — P1-3 增量搜索替换补丁引擎（C# 5.0 / .NET Framework 4.x，零第三方依赖）
// 供 MCP dispatch_local_worker 使用：解析 worker 输出的 SEARCH/REPLACE 块或 JSON edits，
// 在内存中唯一匹配应用，并保留原文件编码 / BOM / 行尾原子写回。
// 严禁引用 System.Windows.Forms / System.Drawing。

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace LoomC
{
    public sealed class PatchHunk
    {
        public string FilePath;
        public string Search;
        public string Replace;
        public int Index;
    }

    public sealed class PatchParseResult
    {
        public bool Ok;
        public List<PatchHunk> Hunks;
        public bool Truncated;
        public string Error;
    }

    public sealed class PatchApplyResult
    {
        public bool Ok;
        public string PatchedText;
        public int HunksApplied;
        public int LinesAdded;
        public int LinesRemoved;
        public string Error;
    }

    public sealed class FileEncodingInfo
    {
        public Encoding Encoding;
        public bool HasBom;
        public string LineEnding;
    }

    public static class IncrementalPatchEngine
    {
        private static readonly int[] RetryDelaysMs = new int[] { 15, 30, 50, 80, 120 };

        // -------------------------------------------------------------------
        // 1. 提示词
        // -------------------------------------------------------------------
        public static string BuildPatchPromptHint(string targetFilePath)
        {
            string file = string.IsNullOrEmpty(targetFilePath) ? "<target file>" : targetFilePath;
            StringBuilder sb = new StringBuilder();
            sb.Append("Incremental edit required for: ").Append(file).Append('\n');
            sb.Append("Do NOT rewrite the whole file. Output ONLY SEARCH/REPLACE hunks inside a ```patch fence (or a JSON edits list), in this exact format:\n");
            sb.Append("<<<<<<< SEARCH\n<exact existing lines>\n=======\n<replacement lines>\n>>>>>>> REPLACE\n");
            sb.Append("Each SEARCH block must include enough surrounding lines to match the target file exactly once. ");
            sb.Append("JSON alternative: {\"edits\":[{\"search\":\"...\",\"replace\":\"...\",\"file_path\":\"...\"}]}.");
            return sb.ToString();
        }

        // -------------------------------------------------------------------
        // 2. 解析
        // -------------------------------------------------------------------
        public static PatchParseResult ParsePatches(string modelOutput, string expectedFilePath)
        {
            PatchParseResult result = new PatchParseResult();
            result.Hunks = new List<PatchHunk>();
            result.Ok = false;
            result.Truncated = false;
            result.Error = null;

            string text = modelOutput ?? "";

            // (b) 优先尝试 JSON（raw 或 ```json 围栏内）
            string jsonCandidate = ExtractJsonCandidate(text);
            if (jsonCandidate != null)
            {
                try
                {
                    PatchParseResult jsonResult = TryParseJsonPatches(jsonCandidate, expectedFilePath);
                    if (jsonResult != null)
                    {
                        return jsonResult;
                    }
                }
                catch
                {
                    // JSON 解析失败则回退到 SEARCH/REPLACE 块解析
                }
            }

            // (a) SEARCH / REPLACE 块解析（围栏内或独立出现均可；不额外附带尾随 \n，兼容无尾换行文件末行）
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            bool inSearch = false;
            bool inReplace = false;
            List<string> searchLines = new List<string>();
            List<string> replaceLines = new List<string>();

            foreach (string line in lines)
            {
                string t = line.Trim();

                if (!inSearch && !inReplace)
                {
                    if (t.StartsWith("<<<<<") && t.IndexOf("SEARCH", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        inSearch = true;
                        searchLines.Clear();
                    }
                    continue;
                }

                if (inSearch)
                {
                    if (IsSeparatorLine(t))
                    {
                        inSearch = false;
                        inReplace = true;
                        replaceLines.Clear();
                        continue;
                    }
                    if (t.StartsWith(">>>>>"))
                    {
                        // 缺少 ======= 分隔行
                        result.Truncated = true;
                        result.Ok = false;
                        result.Error = "Unclosed SEARCH/REPLACE block";
                        return result;
                    }
                    searchLines.Add(line);
                    continue;
                }

                // inReplace
                if (t.StartsWith("<<<<<") && t.IndexOf("SEARCH", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result.Truncated = true;
                    result.Ok = false;
                    result.Error = "Unclosed REPLACE block (nested SEARCH marker detected)";
                    return result;
                }
                if (IsSeparatorLine(t))
                {
                    result.Truncated = true;
                    result.Ok = false;
                    result.Error = "Unclosed REPLACE block (unexpected separator line)";
                    return result;
                }
                if (t.StartsWith(">>>>>") && t.IndexOf("REPLACE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    inReplace = false;
                    string searchStr = string.Join("\n", searchLines.ToArray());
                    string replaceStr = string.Join("\n", replaceLines.ToArray());
                    if (searchStr.Trim().Length == 0)
                    {
                        result.Ok = false;
                        result.Error = "Empty SEARCH block at hunk #" + (result.Hunks.Count + 1);
                        return result;
                    }
                    PatchHunk hunk = new PatchHunk();
                    hunk.Index = result.Hunks.Count + 1;
                    hunk.FilePath = expectedFilePath;
                    hunk.Search = searchStr;
                    hunk.Replace = replaceStr;
                    result.Hunks.Add(hunk);
                    continue;
                }
                replaceLines.Add(line);
            }

            if (inSearch || inReplace)
            {
                result.Truncated = true;
                result.Ok = false;
                result.Error = "Unclosed SEARCH/REPLACE block";
                return result;
            }

            if (result.Hunks.Count == 0)
            {
                result.Ok = false;
                result.Error = "No SEARCH/REPLACE patch blocks found in worker output";
                return result;
            }

            result.Ok = true;
            return result;
        }

        private static bool IsSeparatorLine(string trimmedLine)
        {
            if (trimmedLine.Length < 5)
            {
                return false;
            }
            if (!trimmedLine.StartsWith("====="))
            {
                return false;
            }
            return trimmedLine.TrimEnd('=').Length == 0;
        }

        private static string ExtractJsonCandidate(string text)
        {
            string trimmed = text.Trim();
            if (trimmed.StartsWith("{") || trimmed.StartsWith("["))
            {
                return trimmed;
            }
            Match m = Regex.Match(text, @"```json[ \t]*\r?\n([\s\S]*?)```", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                return m.Groups[1].Value.Trim();
            }
            return null;
        }

        private static PatchParseResult TryParseJsonPatches(string jsonText, string expectedFilePath)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            object parsed = ser.DeserializeObject(jsonText);

            List<Dictionary<string, object>> editList = null;
            Dictionary<string, object> root = parsed as Dictionary<string, object>;
            if (root != null)
            {
                object editsObj = null;
                root.TryGetValue("edits", out editsObj);
                editList = CoerceEditList(editsObj);
            }
            else
            {
                editList = CoerceEditList(parsed);
            }
            if (editList == null)
            {
                return null; // 非 edits 形态，回退到块解析
            }

            PatchParseResult result = new PatchParseResult();
            result.Hunks = new List<PatchHunk>();
            result.Ok = false;
            result.Truncated = false;
            result.Error = null;

            int idx = 0;
            foreach (Dictionary<string, object> edit in editList)
            {
                idx++;
                string search = GetStr(edit, "search");
                string replace = GetStr(edit, "replace");
                string filePath = GetStr(edit, "file_path");

                if (!string.IsNullOrEmpty(filePath) && !string.IsNullOrEmpty(expectedFilePath) && !PathsMatch(filePath, expectedFilePath))
                {
                    result.Ok = false;
                    result.Error = "JSON hunk file_path mismatch: '" + filePath + "' does not match expected file '" + expectedFilePath + "'";
                    return result;
                }
                if (search == null || search.Trim().Length == 0)
                {
                    result.Ok = false;
                    result.Error = "Empty search block in JSON hunk #" + idx;
                    return result;
                }

                PatchHunk hunk = new PatchHunk();
                hunk.Index = idx;
                hunk.FilePath = filePath;
                hunk.Search = search;
                hunk.Replace = replace ?? "";
                result.Hunks.Add(hunk);
            }

            if (result.Hunks.Count == 0)
            {
                result.Ok = false;
                result.Error = "No SEARCH/REPLACE patch blocks found in worker output";
                return result;
            }
            result.Ok = true;
            return result;
        }

        private static List<Dictionary<string, object>> CoerceEditList(object obj)
        {
            System.Collections.IList list = obj as System.Collections.IList;
            if (list == null)
            {
                return null;
            }
            List<Dictionary<string, object>> edits = new List<Dictionary<string, object>>();
            foreach (object item in list)
            {
                Dictionary<string, object> d = item as Dictionary<string, object>;
                if (d == null)
                {
                    return null;
                }
                edits.Add(d);
            }
            return edits;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v = null;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                if (v is string)
                {
                    return (string)v;
                }
                return Convert.ToString(v);
            }
            return null;
        }

        private static bool PathsMatch(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string na = NormalizePath(a);
            string nb = NormalizePath(b);
            if (string.Equals(na, nb, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (na.IndexOf('\\') < 0 && na.IndexOf('/') < 0)
            {
                string baseA = Path.GetFileName(na.TrimEnd('\\', '/'));
                string baseB = Path.GetFileName(nb.TrimEnd('\\', '/'));
                return string.Equals(baseA, baseB, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        private static string NormalizePath(string path)
        {
            return (path ?? "").Trim().Replace('/', '\\');
        }

        // -------------------------------------------------------------------
        // 3. 应用
        // -------------------------------------------------------------------
        public static PatchApplyResult ApplyHunks(string originalContent, List<PatchHunk> hunks)
        {
            PatchApplyResult result = new PatchApplyResult();
            result.Ok = false;
            result.PatchedText = null;
            result.HunksApplied = 0;
            result.LinesAdded = 0;
            result.LinesRemoved = 0;
            result.Error = null;

            string text = NormalizeNewlines(originalContent);
            if (hunks == null)
            {
                hunks = new List<PatchHunk>();
            }

            foreach (PatchHunk hunk in hunks)
            {
                string normSearch = NormalizeNewlines(hunk.Search);
                string normReplace = NormalizeNewlines(hunk.Replace);

                if (normSearch.Length == 0)
                {
                    result.Error = "Hunk #" + hunk.Index + " search block is empty";
                    return result;
                }

                int count = CountOccurrences(text, normSearch);
                if (count == 0)
                {
                    result.Error = BuildNotFoundError(hunk, text, normSearch);
                    return result;
                }
                if (count > 1)
                {
                    result.Error = BuildAmbiguousError(hunk, text, normSearch);
                    return result;
                }

                int idx = text.IndexOf(normSearch, StringComparison.Ordinal);
                int searchLines = CountLines(normSearch);
                int replaceLines = CountLines(normReplace);
                if (replaceLines >= searchLines)
                {
                    result.LinesAdded += replaceLines - searchLines;
                }
                else
                {
                    result.LinesRemoved += searchLines - replaceLines;
                }

                text = text.Substring(0, idx) + normReplace + text.Substring(idx + normSearch.Length);
                result.HunksApplied++;
            }

            result.Ok = true;
            result.PatchedText = text;
            return result;
        }

        private static string NormalizeNewlines(string text)
        {
            if (text == null)
            {
                return "";
            }
            return text.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (needle.Length == 0)
            {
                return 0;
            }
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0)
                {
                    break;
                }
                count++;
                idx += needle.Length;
            }
            return count;
        }

        private static int CountLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            int count = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    count++;
                }
            }
            return count;
        }

        private static string BuildNotFoundError(PatchHunk hunk, string text, string normSearch)
        {
            string baseMsg = "Hunk #" + hunk.Index + " search block not found in target file";

            string firstLine = null;
            string[] searchLines = normSearch.Split('\n');
            foreach (string line in searchLines)
            {
                if (line.Trim().Length > 0)
                {
                    firstLine = line;
                    break;
                }
            }
            if (firstLine == null)
            {
                return baseMsg;
            }

            string needle = firstLine.Trim();
            int pos = text.IndexOf(needle, StringComparison.Ordinal);
            if (pos < 0)
            {
                return baseMsg;
            }

            int lineNo = 1;
            for (int i = 0; i < pos; i++)
            {
                if (text[i] == '\n')
                {
                    lineNo++;
                }
            }

            string[] lines = text.Split('\n');
            int start = Math.Max(0, lineNo - 2);
            int end = Math.Min(lines.Length - 1, lineNo);
            StringBuilder sb = new StringBuilder();
            for (int i = start; i <= end; i++)
            {
                sb.Append(i + 1).Append(": ").Append(lines[i]).Append('\n');
            }
            string snippet = sb.ToString();
            if (snippet.Length > 240)
            {
                snippet = snippet.Substring(0, 240);
            }
            return baseMsg + "; near-match at line " + lineNo + ": " + snippet;
        }

        private static string BuildAmbiguousError(PatchHunk hunk, string text, string normSearch)
        {
            List<int> lineNos = new List<int>();
            int from = 0;
            while (true)
            {
                int idx = text.IndexOf(normSearch, from, StringComparison.Ordinal);
                if (idx < 0)
                {
                    break;
                }
                int lineNo = 1;
                for (int i = 0; i < idx; i++)
                {
                    if (text[i] == '\n')
                    {
                        lineNo++;
                    }
                }
                lineNos.Add(lineNo);
                from = idx + 1;
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lineNos.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(lineNos[i]);
            }
            return "Hunk #" + hunk.Index + " search block matched " + lineNos.Count + " times at lines " + sb + "; include more surrounding context";
        }

        // -------------------------------------------------------------------
        // 4. 编码保留读写
        // -------------------------------------------------------------------
        public static string ReadFilePreservingEncoding(string filePath, out FileEncodingInfo info)
        {
            info = null;
            byte[] bytes = File.ReadAllBytes(filePath);

            Encoding enc;
            bool hasBom = false;
            int bomLen = 0;

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                enc = new UTF8Encoding(true);
                hasBom = true;
                bomLen = 3;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                enc = new UnicodeEncoding(false, true);
                hasBom = true;
                bomLen = 2;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                enc = new UnicodeEncoding(true, true);
                hasBom = true;
                bomLen = 2;
            }
            else
            {
                try
                {
                    UTF8Encoding strict = new UTF8Encoding(false, true);
                    strict.GetString(bytes); // 非法字节序列将抛出 DecoderFallbackException
                    enc = strict;
                }
                catch (DecoderFallbackException)
                {
                    try
                    {
                        enc = Encoding.GetEncoding(936);
                    }
                    catch
                    {
                        enc = Encoding.Default;
                    }
                }
            }

            string text = enc.GetString(bytes, bomLen, bytes.Length - bomLen);
            string lineEnding = text.Contains("\r\n") ? "\r\n" : "\n";

            info = new FileEncodingInfo();
            info.Encoding = enc;
            info.HasBom = hasBom;
            info.LineEnding = lineEnding;
            return text;
        }

        public static void WriteFilePreservingEncodingAtomic(string filePath, string normalizedLfContent, FileEncodingInfo info)
        {
            string finalText = normalizedLfContent ?? "";
            if (info != null && info.LineEnding == "\r\n")
            {
                finalText = finalText.Replace("\r\n", "\n").Replace("\n", "\r\n");
            }

            Encoding enc = (info != null && info.Encoding != null) ? info.Encoding : new UTF8Encoding(false);
            bool hasBom = info != null && info.HasBom;

            byte[] preamble = hasBom ? enc.GetPreamble() : new byte[0];
            byte[] body = enc.GetBytes(finalText);
            byte[] all = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, all, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, all, preamble.Length, body.Length);

            string fullPath = Path.GetFullPath(filePath);
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string tmpPath = fullPath + ".tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                File.WriteAllBytes(tmpPath, all);
                ReplaceWithRetry(tmpPath, fullPath);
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
    }
}