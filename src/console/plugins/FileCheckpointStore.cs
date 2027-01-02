// -*- coding: utf-8 -*-
// FileCheckpointStore.cs — LoomC 文件写入前检查点（备份 / Diff / 撤销 / 清理）
// （C# 5.0 / .NET Framework 4.x，零第三方依赖，严禁 WinForms / GDI+）
// 职责：写入前内容寻址备份、行级精简 Unified Diff、按策略清理检查点、安全撤销回写。

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace LoomC
{
    // -----------------------------------------------------------------------
    // 1. 检查点记录（公开字段供 JavaScriptSerializer 持久化）
    // -----------------------------------------------------------------------
    public sealed class FileCheckpointRecord
    {
        public string CheckpointId;
        public string SessionId;
        public string StepId;
        public string FilePath;
        public bool ExistedBefore;
        public string BackupPath;
        public string HashBefore;
        public string HashAfter;
        public int AddedLines;
        public int RemovedLines;
        public string DiffPreview;
        public string TimestampUtc;
        public bool Reverted;
        public bool DiffExpanded;
        public string PermissionMode;
        public string WorkspaceRoot;

        // 仅内存态计算 Diff 用，不参与序列化
        [ScriptIgnore]
        public string OriginalTextForDiff;
    }

    // -----------------------------------------------------------------------
    // 2. 撤销结果
    // -----------------------------------------------------------------------
    public enum RevertStatus
    {
        Success,
        ConflictExternalModified,
        AccessDenied,
        BackupMissing,
        Failed
    }

    public sealed class RevertResult
    {
        public RevertStatus Status;
        public string Message;
    }

    // -----------------------------------------------------------------------
    // 3. 检查点存储引擎
    // -----------------------------------------------------------------------
    public static class FileCheckpointStore
    {
        private const int MaxTextForDiffBytes = 1024 * 1024; // 1MB
        private const int LcsLineLimit = 600;
        private const int DefaultMaxDiffLines = 120;

        private static readonly HashSet<string> ProtectedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".claude", ".codex", ".agents"
        };

        // ----- 默认检查点根目录 -----
        public static string DefaultCheckpointRoot()
        {
            string env = Environment.GetEnvironmentVariable("LOOMC_DATA");
            if (!string.IsNullOrEmpty(env) && env.Trim().Length > 0)
            {
                return Path.Combine(env.Trim(), "checkpoints");
            }
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LoomC",
                "checkpoints");
        }

        // ----- SHA-256 流式计算 -----
        public static string ComputeFileSha256(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return "";
            }

            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        // ----- 安全文件名过滤 -----
        private static string SanitizeSessionId(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                return "default";
            }

            StringBuilder sb = new StringBuilder(sessionId.Length);
            for (int i = 0; i < sessionId.Length; i++)
            {
                char c = sessionId[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
            }

            if (sb.Length == 0)
            {
                return "default";
            }
            return sb.ToString();
        }

        // ----- 文本读取（<=1MB，UTF-8 / UTF-16 / GBK 自动识别） -----
        private static string ReadTextForDiff(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return "";
            }

            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (fi.Length > MaxTextForDiffBytes)
                {
                    return "";
                }

                byte[] bytes = File.ReadAllBytes(filePath);
                Encoding enc = DetectEncoding(bytes);
                return enc.GetString(bytes);
            }
            catch
            {
                return "";
            }
        }

        private static Encoding DetectEncoding(byte[] bytes)
        {
            // BOM 检测
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return Encoding.Unicode; // UTF-16 LE
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return Encoding.BigEndianUnicode;
            }
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return new UTF8Encoding(false);
            }

            // 严格 UTF-8 校验
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                strict.GetString(bytes);
                return new UTF8Encoding(false);
            }
            catch (DecoderFallbackException)
            {
                // 回退 GBK（代码页 936）
            }
            catch
            {
                // 其他异常同样回退
            }

            try
            {
                return Encoding.GetEncoding(936);
            }
            catch
            {
                return Encoding.UTF8;
            }
        }

        // ----- 写入前捕获 -----
        private const long MaxBackupFileBytes = 16L * 1024 * 1024; // 16 MiB 单备份上限

        public static FileCheckpointRecord CaptureBeforeWrite(
            string checkpointRoot,
            string sessionId,
            string stepId,
            string filePath,
            string permissionMode,
            string workspaceRoot)
        {
            FileCheckpointRecord rec = new FileCheckpointRecord();
            rec.CheckpointId = Guid.NewGuid().ToString("N");
            rec.SessionId = SanitizeSessionId(sessionId);
            rec.StepId = stepId ?? "";
            rec.FilePath = filePath ?? "";
            rec.ExistedBefore = false;
            rec.BackupPath = "";
            rec.HashBefore = "";
            rec.HashAfter = "";
            rec.AddedLines = 0;
            rec.RemovedLines = 0;
            rec.DiffPreview = "";
            rec.TimestampUtc = DateTime.UtcNow.ToString("o");
            rec.Reverted = false;
            rec.DiffExpanded = false;
            rec.PermissionMode = permissionMode ?? "";
            rec.WorkspaceRoot = workspaceRoot ?? "";
            rec.OriginalTextForDiff = "";

            if (string.IsNullOrEmpty(filePath))
            {
                return rec;
            }

            if (File.Exists(filePath))
            {
                rec.ExistedBefore = true;
                FileInfo srcFi = new FileInfo(filePath);
                if (srcFi.Length <= MaxBackupFileBytes)
                {
                    rec.HashBefore = ComputeFileSha256(filePath);
                    string sessionDir = Path.Combine(checkpointRoot, rec.SessionId);
                    rec.BackupPath = Path.Combine(sessionDir, rec.HashBefore + ".bak");

                    if (!string.IsNullOrEmpty(rec.HashBefore) && !File.Exists(rec.BackupPath))
                    {
                        try
                        {
                            Directory.CreateDirectory(sessionDir);
                            CopyFileBytesAtomic(filePath, rec.BackupPath);
                        }
                        catch
                        {
                            // 备份失败时保留记录但 BackupPath 指向不存在文件，撤销时报 BackupMissing
                        }
                    }
                }
                else
                {
                    rec.HashBefore = ComputeFileSha256(filePath);
                    rec.BackupPath = "";
                }

                rec.OriginalTextForDiff = ReadTextForDiff(filePath);
            }

            return rec;
        }

        private static void CopyFileBytesAtomic(string src, string dst)
        {
            string tmp = dst + ".tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                using (FileStream inFs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (FileStream outFs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = inFs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        outFs.Write(buffer, 0, read);
                    }
                    outFs.Flush();
                }
                if (File.Exists(dst)) File.Replace(tmp, dst, null);
                else File.Move(tmp, dst);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        // ----- 写入后完成 -----
        public static void CompleteAfterWrite(
            FileCheckpointRecord rec,
            string checkpointRoot,
            int maxSessions,
            long maxTotalBytes,
            int maxAgeDays)
        {
            if (rec == null)
            {
                return;
            }

            rec.HashAfter = ComputeFileSha256(rec.FilePath);

            string beforeText = rec.OriginalTextForDiff != null ? rec.OriginalTextForDiff : "";
            string afterText = ReadTextForDiff(rec.FilePath);

            int added;
            int removed;
            rec.DiffPreview = ComputeCompactDiff(beforeText, afterText, DefaultMaxDiffLines, out added, out removed);
            rec.AddedLines = added;
            rec.RemovedLines = removed;
            rec.OriginalTextForDiff = null;

            try
            {
                PruneCheckpoints(checkpointRoot, maxSessions, maxTotalBytes, maxAgeDays);
            }
            catch
            {
                // 清理失败不影响主流程
            }
        }

        // -------------------------------------------------------------------
        // 行级精简 Unified Diff
        // -------------------------------------------------------------------
        public static string ComputeCompactDiff(string beforeText, string afterText, int maxDiffLines, out int addedCount, out int removedCount)
        {
            addedCount = 0;
            removedCount = 0;

            string b = (beforeText ?? "").Replace("\r\n", "\n");
            string a = (afterText ?? "").Replace("\r\n", "\n");

            string[] oldLines = SplitLines(b);
            string[] newLines = SplitLines(a);

            if (oldLines.Length == 0 && newLines.Length == 0)
            {
                return "";
            }
            if (oldLines.Length == 0 && newLines.Length == 0 && b.Length == 0 && a.Length == 0)
            {
                return "";
            }

            int limit = maxDiffLines > 0 ? maxDiffLines : 1;

            // 大文件退化：首尾公共前后缀 + 中间变更块
            if (oldLines.Length > LcsLineLimit || newLines.Length > LcsLineLimit)
            {
                return ComputeLargeFileDiff(oldLines, newLines, limit, out addedCount, out removedCount);
            }

            // 标准 LCS
            List<int> kinds = new List<int>();       // 0=equal 1=delete 2=insert
            List<int> oldIdx = new List<int>();
            List<int> newIdx = new List<int>();

            int n = oldLines.Length;
            int m = newLines.Length;
            int[,] dp = new int[n + 1, m + 1];

            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = m - 1; j >= 0; j--)
                {
                    if (string.Equals(oldLines[i], newLines[j], StringComparison.Ordinal))
                    {
                        dp[i, j] = dp[i + 1, j + 1] + 1;
                    }
                    else
                    {
                        dp[i, j] = Math.Max(dp[i + 1, j], dp[i, j + 1]);
                    }
                }
            }

            int pi = 0;
            int pj = 0;
            while (pi < n && pj < m)
            {
                if (string.Equals(oldLines[pi], newLines[pj], StringComparison.Ordinal))
                {
                    kinds.Add(0);
                    oldIdx.Add(pi);
                    newIdx.Add(pj);
                    pi++;
                    pj++;
                }
                else if (dp[pi + 1, pj] >= dp[pi, pj + 1])
                {
                    kinds.Add(1);
                    oldIdx.Add(pi);
                    newIdx.Add(pj);
                    pi++;
                }
                else
                {
                    kinds.Add(2);
                    oldIdx.Add(pi);
                    newIdx.Add(pj);
                    pj++;
                }
            }
            while (pi < n)
            {
                kinds.Add(1);
                oldIdx.Add(pi);
                newIdx.Add(m);
                pi++;
            }
            while (pj < m)
            {
                kinds.Add(2);
                oldIdx.Add(n);
                newIdx.Add(pj);
                pj++;
            }

            for (int i = 0; i < kinds.Count; i++)
            {
                if (kinds[i] == 1) { removedCount++; }
                else if (kinds[i] == 2) { addedCount++; }
            }

            List<string> outLines = BuildHunks(kinds, oldIdx, newIdx, oldLines, newLines);
            return TruncateDiff(outLines, limit);
        }

        private static string[] SplitLines(string text)
        {
            if (text == null || text.Length == 0)
            {
                return new string[0];
            }
            return text.Split('\n');
        }

        private static string ComputeLargeFileDiff(string[] oldLines, string[] newLines, int limit, out int addedCount, out int removedCount)
        {
            addedCount = 0;
            removedCount = 0;

            int n = oldLines.Length;
            int m = newLines.Length;

            int prefix = 0;
            int maxPrefix = Math.Min(n, m);
            while (prefix < maxPrefix && string.Equals(oldLines[prefix], newLines[prefix], StringComparison.Ordinal))
            {
                prefix++;
            }

            int suffix = 0;
            int maxSuffix = Math.Min(n, m) - prefix;
            while (suffix < maxSuffix &&
                   string.Equals(oldLines[n - 1 - suffix], newLines[m - 1 - suffix], StringComparison.Ordinal))
            {
                suffix++;
            }

            int oldMidStart = prefix;
            int oldMidEnd = n - suffix;   // exclusive
            int newMidStart = prefix;
            int newMidEnd = m - suffix;   // exclusive

            int removed = Math.Max(0, oldMidEnd - oldMidStart);
            int added = Math.Max(0, newMidEnd - newMidStart);
            removedCount = removed;
            addedCount = added;

            if (removed == 0 && added == 0)
            {
                return "";
            }

            List<string> outLines = new List<string>();

            // 块头（旧起点 / 新起点，1 基）
            bool hasTrailingCtx = oldMidEnd < n;
            int oldStart = oldMidStart + 1;
            int newStart = newMidStart + 1;
            int oldCount = removed + (hasTrailingCtx ? 1 : 0);
            int newCount = added + (hasTrailingCtx ? 1 : 0);

            bool hasOldCtx = oldMidStart > 0;
            bool hasNewCtx = newMidStart > 0;
            if (hasOldCtx) { oldStart--; oldCount++; }
            if (hasNewCtx) { newStart--; newCount++; }

            outLines.Add(string.Format("@@ -{0},{1} +{2},{3} @@", oldStart, oldCount, newStart, newCount));

            if (hasOldCtx)
            {
                outLines.Add(" " + oldLines[oldMidStart - 1]);
            }
            for (int i = oldMidStart; i < oldMidEnd; i++)
            {
                outLines.Add("-" + oldLines[i]);
            }
            for (int i = newMidStart; i < newMidEnd; i++)
            {
                outLines.Add("+" + newLines[i]);
            }
            if (oldMidEnd < n)
            {
                outLines.Add(" " + oldLines[oldMidEnd]);
            }

            return TruncateDiff(outLines, limit);
        }

        private static List<string> BuildHunks(List<int> kinds, List<int> oldIdx, List<int> newIdx, string[] oldLines, string[] newLines)
        {
            List<string> outLines = new List<string>();
            int count = kinds.Count;
            int i = 0;

            while (i < count)
            {
                if (kinds[i] == 0)
                {
                    i++;
                    continue;
                }

                // hunk 起点：前置 1 行上下文
                int hunkStart = (i > 0 && kinds[i - 1] == 0) ? i - 1 : i;

                // 扫描至最后一个变更，允许中间 <=2 行上下文间隔
                int j = i;
                int lastChange = i;
                while (j < count)
                {
                    if (kinds[j] != 0)
                    {
                        lastChange = j;
                        j++;
                    }
                    else
                    {
                        int k = j;
                        while (k < count && kinds[k] == 0) { k++; }
                        if (k < count && (k - j) <= 2)
                        {
                            j = k;
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                int hunkEnd = lastChange + 1; // exclusive
                if (hunkEnd < count && kinds[hunkEnd] == 0)
                {
                    hunkEnd++; // 后置 1 行上下文
                }

                // 统计旧 / 新行数
                int oldCount = 0;
                int newCount = 0;
                for (int t = hunkStart; t < hunkEnd; t++)
                {
                    if (kinds[t] == 0) { oldCount++; newCount++; }
                    else if (kinds[t] == 1) { oldCount++; }
                    else { newCount++; }
                }

                int oldStartLine = oldIdx[hunkStart] + 1;
                int newStartLine = newIdx[hunkStart] + 1;

                outLines.Add(string.Format("@@ -{0},{1} +{2},{3} @@", oldStartLine, oldCount, newStartLine, newCount));

                for (int t = hunkStart; t < hunkEnd; t++)
                {
                    if (kinds[t] == 0)
                    {
                        outLines.Add(" " + oldLines[oldIdx[t]]);
                    }
                    else if (kinds[t] == 1)
                    {
                        outLines.Add("-" + oldLines[oldIdx[t]]);
                    }
                    else
                    {
                        outLines.Add("+" + newLines[newIdx[t]]);
                    }
                }

                i = hunkEnd;
            }

            return outLines;
        }

        private static string TruncateDiff(List<string> outLines, int limit)
        {
            if (outLines.Count == 0)
            {
                return "";
            }
            if (outLines.Count <= limit)
            {
                return string.Join("\n", outLines.ToArray());
            }

            int keep = limit - 1;
            if (keep < 1) { keep = 1; }
            int folded = outLines.Count - keep;
            List<string> truncated = outLines.GetRange(0, keep);
            truncated.Add("... (其余 " + folded + " 行已折叠)");
            return string.Join("\n", truncated.ToArray());
        }

        // -------------------------------------------------------------------
        // 检查点清理
        // -------------------------------------------------------------------
        public static int PruneCheckpoints(string checkpointRoot, int maxSessions, long maxTotalBytes, int maxAgeDays)
        {
            if (string.IsNullOrEmpty(checkpointRoot) || !Directory.Exists(checkpointRoot))
            {
                return 0;
            }

            int deleted = 0;

            DirectoryInfo root = new DirectoryInfo(checkpointRoot);
            DirectoryInfo[] sessions = root.GetDirectories();

            // 按最后修改时间从旧到新排序
            Array.Sort(sessions, delegate(DirectoryInfo x, DirectoryInfo y)
            {
                return x.LastWriteTimeUtc.CompareTo(y.LastWriteTimeUtc);
            });

            // 1) 删除超龄会话目录
            if (maxAgeDays > 0)
            {
                DateTime cutoff = DateTime.UtcNow.AddDays(-maxAgeDays);
                List<DirectoryInfo> remaining = new List<DirectoryInfo>();
                foreach (DirectoryInfo dir in sessions)
                {
                    if (dir.LastWriteTimeUtc < cutoff)
                    {
                        try
                        {
                            dir.Delete(true);
                            deleted++;
                        }
                        catch
                        {
                            remaining.Add(dir);
                        }
                    }
                    else
                    {
                        remaining.Add(dir);
                    }
                }
                sessions = remaining.ToArray();
            }

            // 2) 会话数超限：删除最旧目录
            if (maxSessions > 0 && sessions.Length > maxSessions)
            {
                int excess = sessions.Length - maxSessions;
                List<DirectoryInfo> kept = new List<DirectoryInfo>();
                for (int i = 0; i < sessions.Length; i++)
                {
                    if (i < excess)
                    {
                        try
                        {
                            sessions[i].Delete(true);
                            deleted++;
                        }
                        catch
                        {
                            kept.Add(sessions[i]);
                        }
                    }
                    else
                    {
                        kept.Add(sessions[i]);
                    }
                }
                sessions = kept.ToArray();
            }

            // 3) 总字节超限：从最旧 .bak 开始删除
            if (maxTotalBytes > 0)
            {
                List<FileInfo> baks = new List<FileInfo>();
                foreach (DirectoryInfo dir in sessions)
                {
                    try
                    {
                        foreach (FileInfo f in dir.GetFiles("*.bak", SearchOption.AllDirectories))
                        {
                            baks.Add(f);
                        }
                    }
                    catch
                    {
                        // 忽略不可枚举目录
                    }
                }

                baks.Sort(delegate(FileInfo x, FileInfo y)
                {
                    return x.LastWriteTimeUtc.CompareTo(y.LastWriteTimeUtc);
                });

                long total = 0;
                foreach (FileInfo f in baks)
                {
                    total += f.Length;
                }

                foreach (FileInfo f in baks)
                {
                    if (total <= maxTotalBytes)
                    {
                        break;
                    }
                    try
                    {
                        long len = f.Length;
                        f.Delete();
                        total -= len;
                        deleted++;
                    }
                    catch
                    {
                        // 忽略占用文件
                    }
                }

                // 顺手清理空目录
                foreach (DirectoryInfo dir in sessions)
                {
                    try
                    {
                        if (Directory.Exists(dir.FullName) && dir.GetFileSystemInfos().Length == 0)
                        {
                            dir.Delete(true);
                            deleted++;
                        }
                    }
                    catch
                    {
                        // 忽略
                    }
                }
            }

            return deleted;
        }

        // -------------------------------------------------------------------
        // 安全撤销
        // -------------------------------------------------------------------
        public static RevertResult TryRevert(FileCheckpointRecord rec, bool forceOverwrite, string currentWorkspaceRoot, bool isWorkspaceMode)
        {
            return TryRevert(rec, forceOverwrite, currentWorkspaceRoot, isWorkspaceMode, DefaultCheckpointRoot());
        }

        public static RevertResult TryRevert(FileCheckpointRecord rec, bool forceOverwrite, string currentWorkspaceRoot, bool isWorkspaceMode, string allowedCheckpointRoot)
        {
            RevertResult result = new RevertResult();

            if (rec == null || string.IsNullOrEmpty(rec.FilePath))
            {
                result.Status = RevertStatus.Failed;
                result.Message = "checkpoint record or file path is empty";
                return result;
            }

            string target = rec.FilePath;

            // --- 安全边界 1：ReparsePoint（符号链接 / NTFS Junction）检查 ---
            if (IsReparsePoint(target))
            {
                result.Status = RevertStatus.AccessDenied;
                result.Message = "target is a reparse point (symlink/junction); refusing to follow: " + target;
                return result;
            }
            if (HasReparsePointInParentChain(target))
            {
                result.Status = RevertStatus.AccessDenied;
                result.Message = "parent directory chain contains a reparse point (symlink/junction): " + target;
                return result;
            }

            // --- 安全边界 2：受保护目录检查 ---
            if (HitsProtectedDir(target))
            {
                result.Status = RevertStatus.AccessDenied;
                result.Message = "protected directory is read-only: " + target;
                return result;
            }

            // --- 安全边界 3：工作区路径守卫 ---
            if (isWorkspaceMode)
            {
                string effRoot = !string.IsNullOrEmpty(currentWorkspaceRoot) ? currentWorkspaceRoot : rec.WorkspaceRoot;
                if (string.IsNullOrEmpty(effRoot))
                {
                    result.Status = RevertStatus.AccessDenied;
                    result.Message = "workspace root is not available for revert validation";
                    return result;
                }
                PathGuardResult pr = WorkspacePathGuard.ValidatePath(effRoot, target, true);
                if (!pr.Allowed)
                {
                    result.Status = RevertStatus.AccessDenied;
                    result.Message = pr.Reason;
                    return result;
                }
            }
            else
            {
                PathGuardResult pr = WorkspacePathGuard.ValidateStaticPathOnly(target, true);
                if (!pr.Allowed)
                {
                    result.Status = RevertStatus.AccessDenied;
                    result.Message = pr.Reason;
                    return result;
                }
            }

            // --- 外部二次修改冲突检测 ---
            if (!forceOverwrite)
            {
                string curHash = ComputeFileSha256(target);
                if (!string.IsNullOrEmpty(rec.HashAfter) &&
                    !string.Equals(curHash, rec.HashAfter, StringComparison.OrdinalIgnoreCase))
                {
                    result.Status = RevertStatus.ConflictExternalModified;
                    result.Message = "file was modified or moved externally after tool write; user confirmation required to overwrite";
                    return result;
                }
            }

            // --- 执行撤销 ---
            try
            {
                if (rec.ExistedBefore)
                {
                    if (string.IsNullOrEmpty(rec.BackupPath) || !File.Exists(rec.BackupPath))
                    {
                        result.Status = RevertStatus.BackupMissing;
                        result.Message = "backup file is missing: " + (rec.BackupPath ?? "");
                        return result;
                    }

                    string effectiveRoot = string.IsNullOrEmpty(allowedCheckpointRoot) ? DefaultCheckpointRoot() : allowedCheckpointRoot;
                    string allowedBackupRoot = Path.GetFullPath(effectiveRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    string fullBackupPath = Path.GetFullPath(rec.BackupPath);
                    if (!fullBackupPath.StartsWith(allowedBackupRoot, StringComparison.OrdinalIgnoreCase) || IsReparsePoint(fullBackupPath))
                    {
                        result.Status = RevertStatus.AccessDenied;
                        result.Message = "backup path is outside checkpoint root or is a reparse point";
                        return result;
                    }

                    CopyFileBytesAtomic(fullBackupPath, target);
                    rec.Reverted = true;
                    result.Status = RevertStatus.Success;
                    result.Message = "reverted from backup";
                    return result;
                }
                else
                {
                    if (File.Exists(target))
                    {
                        File.Delete(target);
                    }
                    rec.Reverted = true;
                    result.Status = RevertStatus.Success;
                    result.Message = "newly created file removed";
                    return result;
                }
            }
            catch (Exception exc)
            {
                result.Status = RevertStatus.Failed;
                result.Message = "revert failed: " + exc.Message;
                return result;
            }
        }

        private static bool IsReparsePoint(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    return false;
                }
                FileAttributes attr = File.GetAttributes(path);
                return (attr & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
            }
            catch
            {
                return true;
            }
        }

        private static bool HasReparsePointInParentChain(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                while (!string.IsNullOrEmpty(dir))
                {
                    if (IsReparsePoint(dir))
                    {
                        return true;
                    }
                    string parent = Path.GetDirectoryName(dir);
                    if (parent == dir)
                    {
                        break;
                    }
                    dir = parent;
                }
            }
            catch
            {
                return true;
            }
            return false;
        }

        private static bool HitsProtectedDir(string path)
        {
            string[] segs = path.Replace('/', '\\').Split('\\');
            foreach (string seg in segs)
            {
                if (seg.Length == 0)
                {
                    continue;
                }
                if (ProtectedDirs.Contains(seg))
                {
                    return true;
                }
            }
            return false;
        }
    }
}