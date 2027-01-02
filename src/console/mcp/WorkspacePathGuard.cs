// -*- coding: utf-8 -*-
// WorkspacePathGuard.cs — LoomC 原生工作区路径规范化与防逃逸安全引擎
// （C# 5.0 / .NET Framework 4.x，零第三方依赖，严禁 WinForms / GDI+）
// 职责：物理路径解析（GetFinalPathNameByHandleW）、工作区根规范化、
//       原始路径五道红线静态拦截、Symlink/Junction 防逃逸、敏感目录写保护。

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LoomC
{
    // -----------------------------------------------------------------------
    // 1. 校验结果
    // -----------------------------------------------------------------------
    public class PathGuardResult
    {
        public bool Allowed;
        public string Code;
        public string Reason;
        public string ResolvedPath;

        public string ToAccessDeniedJson()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["ok"] = false;
            d["code"] = "ACCESS_DENIED";
            d["error"] = Reason;
            return McpJson.Serialize(d);
        }

        public static PathGuardResult Allow(string resolvedPath)
        {
            PathGuardResult r = new PathGuardResult();
            r.Allowed = true;
            r.Code = "OK";
            r.Reason = "";
            r.ResolvedPath = resolvedPath;
            return r;
        }

        public static PathGuardResult Deny(string reason)
        {
            PathGuardResult r = new PathGuardResult();
            r.Allowed = false;
            r.Code = "ACCESS_DENIED";
            r.Reason = reason;
            r.ResolvedPath = null;
            return r;
        }
    }

    // -----------------------------------------------------------------------
    // 2. 安全引擎
    // -----------------------------------------------------------------------
    public static class WorkspacePathGuard
    {
        // ----- Win32 P/Invoke -----
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint FILE_SHARE_DELETE = 0x00000004;
        private const uint FILE_SHARE_ALL = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE; // 7
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint FILE_NAME_NORMALIZED = 0;
        private const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
        private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
        private const int PathBufferChars = 4096;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributesW(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            IntPtr hFile,
            StringBuilder lpszFilePath,
            uint cchFilePath,
            uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        // ----- 保留设备名 / 敏感目录 -----
        private static readonly HashSet<string> ReservedDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
            "CLOCK$", "CONIN$", "CONOUT$"
        };

        private static readonly HashSet<string> ProtectedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".claude", ".codex", ".agents"
        };

        // ----- 物理路径解析 -----
        public static bool TryResolveFinalPath(string existingPath, out string finalPath, out string error)
        {
            finalPath = null;
            error = null;

            if (string.IsNullOrEmpty(existingPath) || existingPath.Trim().Length == 0)
            {
                error = "path is empty";
                return false;
            }

            IntPtr handle = CreateFileW(
                existingPath,
                0,
                FILE_SHARE_ALL,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS,
                IntPtr.Zero);

            if (handle == new IntPtr(-1))
            {
                error = "CreateFileW failed for: " + existingPath + " (Win32Error=" + Marshal.GetLastWin32Error() + ")";
                return false;
            }

            try
            {
                StringBuilder sb = new StringBuilder(PathBufferChars);
                uint len = GetFinalPathNameByHandleW(handle, sb, PathBufferChars, FILE_NAME_NORMALIZED);
                if (len == 0 || len >= PathBufferChars)
                {
                    error = "GetFinalPathNameByHandleW failed or buffer too small (len=" + len + ", Win32Error=" + Marshal.GetLastWin32Error() + ")";
                    return false;
                }

                string raw = sb.ToString();
                if (len < raw.Length)
                {
                    raw = raw.Substring(0, (int)len);
                }

                if (raw.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ||
                    raw.StartsWith(@"\\UNC\", StringComparison.OrdinalIgnoreCase))
                {
                    error = "UNC remote path is not allowed";
                    return false;
                }

                if (raw.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
                {
                    // 形如 \\?\C:\... → 剥离 \\?\ 前缀
                    if (raw.Length >= 6 && char.IsLetter(raw[4]) && raw[5] == ':')
                    {
                        raw = raw.Substring(4);
                    }
                    else
                    {
                        error = "unexpected long-path namespace result: " + raw;
                        return false;
                    }
                }

                // 目录结果通常带尾随反斜杠；保留盘符根（如 "C:\"），其余剥离
                if (raw.Length > 3 && raw.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                {
                    raw = raw.TrimEnd(Path.DirectorySeparatorChar);
                }

                finalPath = raw;
                return true;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        // ----- 工作区根目录规范化 -----
        public static string NormalizeWorkspaceRoot(string workspaceRoot)
        {
            if (string.IsNullOrEmpty(workspaceRoot) || workspaceRoot.Trim().Length == 0)
            {
                throw new ArgumentException("workspaceRoot is empty");
            }

            string finalPath;
            string error;
            if (!TryResolveFinalPath(workspaceRoot, out finalPath, out error))
            {
                throw new ArgumentException("invalid workspaceRoot: " + error);
            }

            if (!Directory.Exists(finalPath))
            {
                throw new ArgumentException("workspaceRoot does not exist: " + finalPath);
            }

            if (!finalPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                finalPath += Path.DirectorySeparatorChar;
            }
            return finalPath;
        }

        // ----- 原始路径静态拦截（五道红线） -----
        private static bool StaticCheck(string rawPath, out string reason)
        {
            reason = null;

            if (string.IsNullOrEmpty(rawPath) || rawPath.Trim().Length == 0)
            {
                reason = "empty path";
                return false;
            }

            // 红线 0：NUL 字节
            if (rawPath.IndexOf('\0') >= 0)
            {
                reason = "NUL byte in path is not allowed";
                return false;
            }

            string slashNorm = rawPath.Replace('/', '\\');

            // 红线 1：设备 / 长路径命名空间前缀（含正斜杠变形 //?/、//./）
            if (slashNorm.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                slashNorm.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                reason = "device/long-path namespace prefix is not allowed";
                return false;
            }

            // 红线 2：UNC 共享路径（含 //server/share、/\server\share 等变形）
            if (slashNorm.StartsWith(@"\\", StringComparison.Ordinal))
            {
                reason = "UNC remote path is not allowed";
                return false;
            }

            // 红线 3：非盘符位置的冒号（NTFS ADS / 备用数据流，含 .:stream 等）
            for (int i = 0; i < rawPath.Length; i++)
            {
                if (rawPath[i] == ':' && (i != 1 || !char.IsLetter(rawPath[0])))
                {
                    reason = "colon at unexpected position (NTFS ADS / alternate stream) is not allowed";
                    return false;
                }
            }

            // 红线 4 & 5：逐段检查末尾空格/点号 与 保留设备名
            string[] segs = rawPath.Replace('/', '\\').Split('\\');
            for (int i = 0; i < segs.Length; i++)
            {
                string seg = segs[i];
                if (seg.Length == 0)
                {
                    continue;
                }
                // 跳过首段盘符（如 "C:"）
                if (i == 0 && seg.Length == 2 && seg[1] == ':')
                {
                    continue;
                }
                // 跳过精确相对段
                if (seg == "." || seg == "..")
                {
                    continue;
                }

                char last = seg[seg.Length - 1];
                if (last == ' ' || last == '.')
                {
                    reason = "segment ends with space or dot is not allowed: " + seg;
                    return false;
                }

                if (IsReservedDeviceName(seg))
                {
                    reason = "reserved Windows device name is not allowed: " + seg;
                    return false;
                }
            }

            return true;
        }

        private static bool IsReservedDeviceName(string seg)
        {
            if (ReservedDevices.Contains(seg))
            {
                return true;
            }
            int dot = seg.IndexOf('.');
            if (dot > 0)
            {
                string stem = seg.Substring(0, dot).TrimEnd(' ');
                if (ReservedDevices.Contains(stem))
                {
                    return true;
                }
            }
            return false;
        }

        // ----- 物理路径 + Symlink/Junction 防逃逸解析 -----
        private static bool TryResolvePhysical(string candidate, out string resolvedTarget, out string error)
        {
            resolvedTarget = null;
            error = null;

            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                string fp;
                string err;
                if (!TryResolveFinalPath(candidate, out fp, out err))
                {
                    error = err;
                    return false;
                }
                resolvedTarget = fp;
                return true;
            }

            // 新建文件 / 多级不存在子目录：回溯至最近已存在祖先（同时拦截悬空 symlink/junction）
            string existing = candidate;
            List<string> tail = new List<string>();
            while (!File.Exists(existing) && !Directory.Exists(existing))
            {
                uint attrs = GetFileAttributesW(existing);
                if (attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                {
                    error = "dangling reparse point (symlink/junction) is not allowed: " + existing;
                    return false;
                }
                string parent = Path.GetDirectoryName(existing);
                if (string.IsNullOrEmpty(parent))
                {
                    break;
                }
                tail.Insert(0, Path.GetFileName(existing));
                existing = parent;
            }

            string fp2;
            string err2;
            if (!TryResolveFinalPath(existing, out fp2, out err2))
            {
                error = err2;
                return false;
            }

            string result = fp2;
            foreach (string seg in tail)
            {
                result = Path.Combine(result, seg);
            }
            resolvedTarget = result;
            return true;
        }

        // ----- 核心校验入口 -----
        public static PathGuardResult ValidatePath(string workspaceRoot, string rawPath, bool isWrite)
        {
            string normRoot;
            try
            {
                normRoot = NormalizeWorkspaceRoot(workspaceRoot);
            }
            catch (Exception exc)
            {
                return PathGuardResult.Deny("invalid workspaceRoot: " + exc.Message);
            }

            string reason;
            if (!StaticCheck(rawPath, out reason))
            {
                return PathGuardResult.Deny(reason);
            }

            string candidate;
            try
            {
                if (Path.IsPathRooted(rawPath))
                {
                    candidate = Path.GetFullPath(rawPath);
                }
                else
                {
                    candidate = Path.GetFullPath(Path.Combine(normRoot, rawPath));
                }
            }
            catch (Exception exc)
            {
                return PathGuardResult.Deny("invalid path: " + exc.Message);
            }

            string resolvedTarget;
            string resolveError;
            if (!TryResolvePhysical(candidate, out resolvedTarget, out resolveError))
            {
                return PathGuardResult.Deny(resolveError);
            }

            // 防逃逸：必须落在 normRoot 之内（严格区分 C:\proj 与 C:\proj2 兄弟目录）
            string rootNoTrail = normRoot.TrimEnd('\\');
            bool contained =
                string.Equals(resolvedTarget, rootNoTrail, StringComparison.OrdinalIgnoreCase) ||
                resolvedTarget.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase);
            if (!contained)
            {
                return PathGuardResult.Deny("path escapes workspace root: " + resolvedTarget);
            }

            // 写保护敏感目录
            if (isWrite)
            {
                string rel = resolvedTarget.Length > normRoot.Length
                    ? resolvedTarget.Substring(normRoot.Length)
                    : "";
                if (rel.Length > 0)
                {
                    string[] segs = rel.Replace('/', '\\').Split('\\');
                    foreach (string seg in segs)
                    {
                        if (seg.Length == 0)
                        {
                            continue;
                        }
                        if (ProtectedDirs.Contains(seg))
                        {
                            return PathGuardResult.Deny("Protected directory is read-only: " + seg);
                        }
                    }
                }
            }

            return PathGuardResult.Allow(resolvedTarget);
        }

        // ----- 完全权限模式复用的基础静态安全检查 -----
        public static PathGuardResult ValidateStaticPathOnly(string rawPath, bool isWrite)
        {
            string reason;
            if (!StaticCheck(rawPath, out reason))
            {
                return PathGuardResult.Deny(reason);
            }
            return PathGuardResult.Allow(rawPath);
        }

        private static string FindGitRoot(string startDir)
        {
            string cur = startDir;
            for (int i = 0; i < 32 && !string.IsNullOrEmpty(cur); i++)
            {
                string gitMarker = Path.Combine(cur, ".git");
                if (Directory.Exists(gitMarker) || File.Exists(gitMarker))
                {
                    try { return NormalizeWorkspaceRoot(cur); }
                    catch { return null; }
                }
                string parent = Path.GetDirectoryName(cur);
                if (parent == cur)
                {
                    break;
                }
                cur = parent;
            }
            return null;
        }

        private static bool IsWithinNormalizedRoot(string normRoot, string rawPath)
        {
            if (string.IsNullOrEmpty(normRoot) || string.IsNullOrEmpty(rawPath))
            {
                return false;
            }
            string candidate;
            try { candidate = Path.GetFullPath(rawPath); }
            catch { return false; }
            string resolved;
            string err;
            if (!TryResolvePhysical(candidate, out resolved, out err))
            {
                return false;
            }
            string rootNoTrail = normRoot.TrimEnd('\\');
            return string.Equals(resolved, rootNoTrail, StringComparison.OrdinalIgnoreCase) ||
                resolved.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase);
        }

        // ----- 工单工作区自动锁定 -----
        public static string InferJobWorkspaceRoot(string verifyCwd, string writeToFile)
        {
            return InferJobWorkspaceRoot(verifyCwd, writeToFile, null);
        }

        public static string InferJobWorkspaceRoot(string verifyCwd, string writeToFile, string configuredRoot)
        {
            if (!string.IsNullOrEmpty(configuredRoot) && configuredRoot.Trim().Length > 0)
            {
                try
                {
                    return NormalizeWorkspaceRoot(configuredRoot);
                }
                catch
                {
                    // 配置根目录无效时拒绝回退至不可信自举
                    throw new ArgumentException("configured workspace_root is invalid: " + configuredRoot);
                }
            }

            if (!string.IsNullOrEmpty(verifyCwd) && verifyCwd.Trim().Length > 0)
            {
                try
                {
                    string normCwd = NormalizeWorkspaceRoot(verifyCwd);
                    if (!string.IsNullOrEmpty(writeToFile) && writeToFile.Trim().Length > 0)
                    {
                        string wf = McpPaths.ExpandUser(writeToFile.Trim());
                        if (Path.IsPathRooted(wf) && !IsWithinNormalizedRoot(normCwd, wf))
                        {
                            string gitV = FindGitRoot(normCwd.TrimEnd('\\'));
                            if (!string.IsNullOrEmpty(gitV) && IsWithinNormalizedRoot(gitV, wf))
                            {
                                return gitV;
                            }
                        }
                    }
                    return normCwd;
                }
                catch
                {
                    // 继续尝试 writeToFile
                }
            }

            if (!string.IsNullOrEmpty(writeToFile) && writeToFile.Trim().Length > 0)
            {
                try
                {
                    string expanded = McpPaths.ExpandUser(writeToFile.Trim());
                    string full = Path.GetFullPath(expanded);
                    string dir = Path.GetDirectoryName(full);
                    string gitW = FindGitRoot(dir);
                    if (!string.IsNullOrEmpty(gitW))
                    {
                        return gitW;
                    }
                    // 非 Git 目录新建嵌套子目录时，沿祖先找到最近已存在目录作为规范化根
                    string cur = dir;
                    while (!string.IsNullOrEmpty(cur) && !Directory.Exists(cur))
                    {
                        string parent = Path.GetDirectoryName(cur);
                        if (parent == cur)
                        {
                            break;
                        }
                        cur = parent;
                    }
                    if (!string.IsNullOrEmpty(cur) && Directory.Exists(cur))
                    {
                        return NormalizeWorkspaceRoot(cur);
                    }
                }
                catch
                {
                    // 落到最终异常
                }
            }

            throw new ArgumentException("cannot infer workspace root from verifyCwd/writeToFile");
        }
    }
}