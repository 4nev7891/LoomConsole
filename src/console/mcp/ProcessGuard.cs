// -*- coding: utf-8 -*-
// ProcessGuard.cs — Win32 JobObject 进程树托管 + Shell 命令安全守卫
// C# 5.0 / .NET Framework 4.x，零第三方依赖，仅 kernel32.dll P/Invoke。
// 严禁引用 System.Windows.Forms / System.Drawing（--mcp 模式不得加载 WinForms/GDI+）。
//
// 结构体布局说明（x64 关键）：
//   JOBOBJECT_BASIC_LIMIT_INFORMATION:
//     LARGE_INTEGER PerProcessUserTimeLimit (8)
//     LARGE_INTEGER PerJobUserTimeLimit     (8)
//     DWORD         LimitFlags              (4) + 4 字节自然对齐填充
//     SIZE_T        MinimumWorkingSetSize   (8)
//     SIZE_T        MaximumWorkingSetSize   (8)
//     DWORD         ActiveProcessLimit      (4) + 4 字节自然对齐填充
//     SIZE_T        Affinity                (8)
//     DWORD         PriorityClass           (4)
//     DWORD         SchedulingClass         (4)  => 共 64 字节
//   IO_COUNTERS: 6 x ULONGLONG = 48 字节
//   其后 4 个 SIZE_T（UIntPtr）字段：ProcessMemoryLimit / JobMemoryLimit /
//   PeakProcessMemoryUsed / PeakJobMemoryUsed => x64 总大小 144 字节。
//   使用默认 Sequential 布局（x64 默认 Pack=8），CLR 自然对齐与 Win32 完全一致，
//   保证 SetInformationJobObject 在 x64 Windows 上返回 true。

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace LoomC
{
    // -----------------------------------------------------------------------
    // 1. Win32 结构体（与 winnt.h 逐字段对齐）
    // -----------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeLargeInteger
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeIoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeBasicLimitInformation
    {
        public NativeLargeInteger PerProcessUserTimeLimit;
        public NativeLargeInteger PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeExtendedLimitInformation
    {
        public NativeBasicLimitInformation BasicLimitInformation;
        public NativeIoCounters IoCounters;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    // -----------------------------------------------------------------------
    // 2. Win32 JobObject 封装
    // -----------------------------------------------------------------------

    public sealed class Win32JobObject : IDisposable
    {
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JobObjectLimitKillOnJobClose = 0x00002000;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(
            IntPtr hJob,
            int jobObjectInfoClass,
            ref NativeExtendedLimitInformation lpJobObjectInfo,
            int cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly object _sync = new object();
        private IntPtr _handle;
        private bool _disposed;

        public Win32JobObject()
        {
            _handle = CreateJobObjectW(IntPtr.Zero, null);
            if (_handle == IntPtr.Zero)
            {
                return;
            }
            NativeExtendedLimitInformation info = new NativeExtendedLimitInformation();
            info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
            int size = Marshal.SizeOf(typeof(NativeExtendedLimitInformation));
            if (!SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ref info, size))
            {
                try { CloseHandle(_handle); } catch { }
                _handle = IntPtr.Zero;
            }
        }

        ~Win32JobObject()
        {
            Dispose();
        }

        public bool IsValid
        {
            get
            {
                lock (_sync)
                {
                    return !_disposed && _handle != IntPtr.Zero;
                }
            }
        }

        public bool Assign(Process process)
        {
            if (process == null)
            {
                return false;
            }
            lock (_sync)
            {
                if (_disposed || _handle == IntPtr.Zero)
                {
                    return false;
                }
                try
                {
                    IntPtr hProcess = process.Handle;
                    return AssignProcessToJobObject(_handle, hProcess);
                }
                catch
                {
                    return false;
                }
            }
        }

        public void TerminateAll(uint exitCode)
        {
            lock (_sync)
            {
                if (_disposed || _handle == IntPtr.Zero)
                {
                    return;
                }
                try
                {
                    TerminateJobObject(_handle, exitCode);
                }
                catch
                {
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                if (_handle != IntPtr.Zero)
                {
                    try
                    {
                        CloseHandle(_handle);
                    }
                    catch
                    {
                    }
                    _handle = IntPtr.Zero;
                }
            }
            GC.SuppressFinalize(this);
        }
    }

    // -----------------------------------------------------------------------
    // 3. 命令检查结果
    // -----------------------------------------------------------------------

    public class CommandCheckResult
    {
        public bool Allowed;
        public string Code;
        public string Reason;
        public bool RequiresWarning;
    }

    // -----------------------------------------------------------------------
    // 4. Shell 命令安全守卫
    // -----------------------------------------------------------------------

    public static class CommandSafetyGuard
    {
        private sealed class DisasterRule
        {
            private readonly string _label;
            private readonly Regex _regex;

            public DisasterRule(string label, Regex regex)
            {
                _label = label;
                _regex = regex;
            }

            public string Label
            {
                get { return _label; }
            }

            public Regex Regex
            {
                get { return _regex; }
            }
        }

        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);

        // ----- 永久灾难命令黑名单（工作区模式与完全权限模式均生效） -----

        private static readonly Regex RmRootRegex = new Regex(
            @"\brm\s+(?:-[\w-]+\s+)*(?:-[a-z0-9-]*r[a-z0-9-]*f[a-z0-9-]*|-[a-z0-9-]*f[a-z0-9-]*r[a-z0-9-]*|-[a-z0-9-]*r[a-z0-9-]*\s+-[a-z0-9-]*f[a-z0-9-]*|-[a-z0-9-]*f[a-z0-9-]*\s+-[a-z0-9-]*r[a-z0-9-]*)\s+(?:-[\w-]+\s+)*(?:~/\*|/\*|~|\$home|\$\{home\}|/)(?=$|[\s;|&])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex DelRootRegex = new Regex(
            @"\b(?:del|erase|rd|rmdir)\s+(?:/[\w:.-]+\s*)+""?[a-z]:[\\/](?:\*|\s|""|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RemoveItemRecurseRegex = new Regex(
            @"\b(?:remove-item|ri|rm)\b(?=[^|;&]*-(?:recurse|rec|r|rf|fo|force)\b)[^|;&]*(?:""?[a-z]:[\\/](?:\*|\s|""|$)|\$env:SystemRoot|%systemroot%|c:[\\/]windows|c:[\\/]winnt|c:[\\/]program\s+files)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex FormatDriveRegex = new Regex(
            @"\bformat(?:\.com|\.exe|-computer)?\s+[a-z]:",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex DiskpartRegex = new Regex(@"\bdiskpart\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex BcdeditRegex = new Regex(@"\bbcdedit\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RegDeleteRegex = new Regex(
            @"\breg\s+delete\s+(?:hklm|hkey_local_machine|hkcu|hkey_current_user)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex VssadminRegex = new Regex(
            @"\bvssadmin\s+delete\s+shadows\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CipherRegex = new Regex(@"\bcipher\s+/w:", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ShutdownRegex = new Regex(
            @"\bshutdown(?:\.exe)?\s+[-/](?:s|r)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex StopRestartComputerRegex = new Regex(
            @"\b(?:stop-computer|restart-computer)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ClearDiskRegex = new Regex(@"\bclear-disk\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex FormatVolumeRegex = new Regex(@"\bformat-volume\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly DisasterRule[] DisasterRules = new DisasterRule[]
        {
            new DisasterRule("rm -rf / ~ /*", RmRootRegex),
            new DisasterRule("del/rd/rmdir /s /q 盘符根", DelRootRegex),
            new DisasterRule("Remove-Item -Recurse 盘符根/系统目录", RemoveItemRecurseRegex),
            new DisasterRule("format 盘符", FormatDriveRegex),
            new DisasterRule("diskpart", DiskpartRegex),
            new DisasterRule("bcdedit", BcdeditRegex),
            new DisasterRule("reg delete hklm/hkcu", RegDeleteRegex),
            new DisasterRule("vssadmin delete shadows", VssadminRegex),
            new DisasterRule("cipher /w:", CipherRegex),
            new DisasterRule("shutdown /s /r", ShutdownRegex),
            new DisasterRule("Stop-Computer/Restart-Computer", StopRestartComputerRegex),
            new DisasterRule("Clear-Disk", ClearDiskRegex),
            new DisasterRule("Format-Volume", FormatVolumeRegex),
        };

        // ----- 工作区静态预检 -----

        private static readonly Regex UncPathRegex = new Regex(@"\\\\(?![?.])|//[^/?.\s]", RegexOptions.Compiled);

        private static readonly Regex ProtectedDirRegex = new Regex(
            @"\.(?:git|claude|codex|agents)(?=[\\/\s""']|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex WriteDeleteRegex = new Regex(
            @"\b(?:rm|del|erase|rd|rmdir|remove-item|ri|rm-item|mv|move-item|copy|xcopy|robocopy|ren|rename|mklink|icacls|attrib)\b|>(?!&)|out-file|set-content|add-content|tee-object|new-item|set-item|clear-content",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex SystemDirDestructiveRegex = new Regex(
            @"\b(?:rm|del|erase|rd|rmdir|remove-item|ri|format|format-volume|clear-disk|move-item|mv)\b[^|;&]*(?:c:[\\/]windows|c:[\\/]winnt|c:[\\/]program\s+files(?:\s+\(x86\))?|c:[\\/]programdata|%systemroot%|\$env:SystemRoot)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string Normalize(string command)
        {
            if (string.IsNullOrEmpty(command))
            {
                return "";
            }
            return WhitespaceRegex.Replace(command, " ").Trim().ToLowerInvariant();
        }

        private static CommandCheckResult Deny(string code, string reason)
        {
            CommandCheckResult r = new CommandCheckResult();
            r.Allowed = false;
            r.Code = code;
            r.Reason = reason;
            r.RequiresWarning = false;
            return r;
        }

        private static CommandCheckResult Allow(string code, string reason, bool requiresWarning)
        {
            CommandCheckResult r = new CommandCheckResult();
            r.Allowed = true;
            r.Code = code;
            r.Reason = reason;
            r.RequiresWarning = requiresWarning;
            return r;
        }

        private static string NormalizeDeobfuscated(string command)
        {
            if (string.IsNullOrEmpty(command))
            {
                return "";
            }
            string stripped = command.Replace("^", "").Replace("`", "");
            return WhitespaceRegex.Replace(stripped, " ").Trim().ToLowerInvariant();
        }

        public static CommandCheckResult CheckDisasterDeny(string command)
        {
            string norm = Normalize(command);
            if (norm.Length == 0)
            {
                return Allow("OK", "空命令，无灾难风险", false);
            }
            string deobf = NormalizeDeobfuscated(command);
            for (int i = 0; i < DisasterRules.Length; i++)
            {
                if (DisasterRules[i].Regex.IsMatch(norm) || (deobf != norm && DisasterRules[i].Regex.IsMatch(deobf)))
                {
                    return Deny("ACCESS_DENIED",
                        "命中永久灾难命令黑名单（" + DisasterRules[i].Label + "），工作区/完全权限模式均禁止执行");
                }
            }
            return Allow("OK", "未命中灾难命令黑名单", false);
        }

        public static CommandCheckResult CheckWorkspaceCommand(string command, string workspaceRoot)
        {
            CommandCheckResult disaster = CheckDisasterDeny(command);
            if (!disaster.Allowed)
            {
                return disaster;
            }

            string norm = Normalize(command);
            if (norm.Length == 0)
            {
                return Allow("OK", "空命令", true);
            }

            if (norm.Contains(@"\\?\") || norm.Contains(@"\\.\") || norm.Contains("//?/") || norm.Contains("//./"))
            {
                return Deny("DEVICE_PATH_DENIED", "禁止使用设备前缀路径（\\\\?\\ 或 \\\\.\\）");
            }
            if (UncPathRegex.IsMatch(norm))
            {
                return Deny("UNC_PATH_DENIED", "禁止使用 UNC 网络路径（\\\\server\\share）");
            }
            if (ProtectedDirRegex.IsMatch(norm) && WriteDeleteRegex.IsMatch(norm))
            {
                return Deny("PROTECTED_PATH_DENIED",
                    "禁止对工作区受保护目录（.git/.claude/.codex/.agents）执行写入/删除命令");
            }
            if (SystemDirDestructiveRegex.IsMatch(norm))
            {
                return Deny("SYSTEM_PATH_DENIED",
                    "禁止对系统目录（C:\\Windows、C:\\Program Files 等）执行破坏性命令");
            }

            string rootNote = string.IsNullOrEmpty(workspaceRoot) ? "" : "（工作区: " + workspaceRoot + "）";
            return Allow("ALLOWED", "工作区静态预检通过" + rootNote, true);
        }
    }

    // -----------------------------------------------------------------------
    // 5. 受托管进程运行结果
    // -----------------------------------------------------------------------

    public class ManagedProcessResult
    {
        public int ExitCode;
        public bool TimedOut;
        public bool Cancelled;
        public string Stdout;
        public string Stderr;
    }

    // -----------------------------------------------------------------------
    // 6. JobObject 托管进程运行器
    // -----------------------------------------------------------------------

    public static class ManagedProcessRunner
    {
        private static void AppendCapped(StringBuilder sb, string line, int maxChars, ref bool truncated)
        {
            if (line == null)
            {
                return;
            }
            if (maxChars > 0 && sb.Length >= maxChars)
            {
                truncated = true;
                return;
            }
            if (maxChars > 0 && sb.Length + line.Length + 1 > maxChars)
            {
                int room = maxChars - sb.Length - 1;
                if (room > 0)
                {
                    sb.Append(line, 0, room);
                }
                truncated = true;
                return;
            }
            if (sb.Length > 0)
            {
                sb.Append('\n');
            }
            sb.Append(line);
        }

        public static ManagedProcessResult Run(
            ProcessStartInfo psi,
            int timeoutMs,
            CancellationToken ct,
            int maxStdoutChars,
            int maxStderrChars)
        {
            if (psi == null)
            {
                throw new ArgumentNullException("psi");
            }

            ManagedProcessResult result = new ManagedProcessResult();
            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            object outLock = new object();
            bool stdoutTruncated = false;
            bool stderrTruncated = false;

            // 显式接管 stdio：stdin 立即关闭，防止 MCP stdio 管道被继承；
            // stdout/stderr 强制重定向并异步读取（带长度上限截断防 OOM）。
            psi.RedirectStandardInput = true;
            bool wantStdout = psi.RedirectStandardOutput;
            bool wantStderr = psi.RedirectStandardError;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.UseShellExecute = false;

            using (Win32JobObject job = new Win32JobObject())
            using (Process proc = new Process())
            {
                proc.StartInfo = psi;
                proc.Start();
                bool assigned = job.Assign(proc);

                try
                {
                    proc.StandardInput.Close();
                }
                catch
                {
                }

                proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (!wantStdout) return;
                    lock (outLock)
                    {
                        AppendCapped(stdout, e.Data, maxStdoutChars, ref stdoutTruncated);
                    }
                };
                proc.BeginOutputReadLine();

                proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (!wantStderr) return;
                    lock (outLock)
                    {
                        AppendCapped(stderr, e.Data, maxStderrChars, ref stderrTruncated);
                    }
                };
                proc.BeginErrorReadLine();

                CancellationTokenRegistration reg = ct.Register(delegate
                {
                    job.TerminateAll(1);
                    if (!assigned)
                    {
                        try { if (!proc.HasExited) proc.Kill(); } catch { }
                    }
                });

                try
                {
                    bool exited;
                    if (timeoutMs > 0)
                    {
                        exited = proc.WaitForExit(timeoutMs);
                    }
                    else
                    {
                        proc.WaitForExit();
                        exited = true;
                    }

                    if (!exited)
                    {
                        result.TimedOut = true;
                        job.TerminateAll(1);
                        if (!assigned)
                        {
                            try { if (!proc.HasExited) proc.Kill(); } catch { }
                        }
                        // 有界等待退出与管道排空，防止逃逸子进程/提权进程继承管道导致无参 WaitForExit() 永久死锁
                        if (!proc.WaitForExit(2000))
                        {
                            try { if (!proc.HasExited) proc.Kill(); } catch { }
                            try { proc.CancelOutputRead(); } catch { }
                            try { proc.CancelErrorRead(); } catch { }
                        }
                    }
                    else
                    {
                        // 最多等待 1500ms 排空异步输出；若后台/GUI 子进程继承了 stdout/stderr 管道，
                        // 取消异步读取并立即返回，彻底避免无参 proc.WaitForExit() 永久卡死。
                        if (!proc.WaitForExit(1500))
                        {
                            try { proc.CancelOutputRead(); } catch { }
                            try { proc.CancelErrorRead(); } catch { }
                        }
                    }
                }
                finally
                {
                    reg.Dispose();
                }

                result.Cancelled = ct.IsCancellationRequested;
                try
                {
                    result.ExitCode = proc.ExitCode;
                }
                catch
                {
                    result.ExitCode = -1;
                }
                // job.Dispose() 由 using 保证：任何存活的子/孙进程被内核级 KILL_ON_JOB_CLOSE 回收
            }

            lock (outLock)
            {
                result.Stdout = stdout.ToString();
                result.Stderr = stderr.ToString();
            }
            return result;
        }
    }
}