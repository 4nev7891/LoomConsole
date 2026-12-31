# -*- coding: utf-8 -*-
"""workspace_guard.py — 双轨等价路径防逃逸与进程树守卫（纯 Python 3.10+ 标准库）。

与原生 C# 轨 WorkspacePathGuard / CommandSafetyGuard 保持完全一致的安全边界契约：
  * normalize_workspace_root / validate_workspace_path：工作区根规范化 + 路径防逃逸
    （UNC、设备名、ADS、尾随空格/点号、Symlink/Junction 逃逸、兄弟目录绕过、受保护目录）。
  * infer_job_workspace_root：从 verify_cwd / write_to_file 推断作业工作区根。
  * check_disaster_command：永久灾难命令黑名单（等价 CommandSafetyGuard.CheckDisasterDeny）。
  * run_managed_command：受控子进程执行，Windows 上通过 Win32 JobObject
    (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE) 绑定整棵进程树，超时/异常时彻底回收。
零第三方依赖；严禁硬编码任何个人路径。
"""

from __future__ import annotations

import ctypes
import os
import re
import subprocess
import sys
from typing import List, Optional, Tuple

# ---------------------------------------------------------------------------
# 常量契约
# ---------------------------------------------------------------------------

PROTECTED_DIRS = frozenset({".git", ".claude", ".codex", ".agents"})

RESERVED_DEVICE_NAMES = frozenset(
    {"CON", "PRN", "AUX", "NUL", "CLOCK$", "CONIN$", "CONOUT$"}
    | {f"COM{i}" for i in range(1, 10)}
    | {f"LPT{i}" for i in range(1, 10)}
)

_IS_WINDOWS = sys.platform == "win32"

# ---------------------------------------------------------------------------
# 工作区根规范化
# ---------------------------------------------------------------------------


def normalize_workspace_root(workspace_root: str) -> str:
    """校验并规范化工作区根：非空、非 UNC，realpath 后强制末尾补 os.sep。"""
    if not workspace_root or not workspace_root.strip():
        raise ValueError("workspace_root must not be empty")
    root = workspace_root.strip()
    if root.startswith("\\\\"):
        raise ValueError("workspace_root must not be a UNC path")
    resolved = os.path.realpath(os.path.abspath(root))
    if not resolved.endswith(os.sep):
        resolved += os.sep
    return resolved


# ---------------------------------------------------------------------------
# 路径防逃逸校验
# ---------------------------------------------------------------------------

_DRIVE_SEG_RE = re.compile(r"^[A-Za-z]:$")


def _split_segments(raw_path: str) -> List[str]:
    """按 \\ 与 / 切分路径段，跳过首段盘符（如 C:）。"""
    segs = re.split(r"[\\/]", raw_path)
    if segs and _DRIVE_SEG_RE.match(segs[0]):
        segs = segs[1:]
    return segs


def _resolve_with_ancestors(candidate: str) -> str:
    """目标存在则直接 realpath；否则回溯至最近已存在祖先取 realpath 再拼回剩余段。"""
    candidate = os.path.abspath(candidate)
    if os.path.exists(candidate):
        return os.path.realpath(candidate)
    remaining: List[str] = []
    cur = candidate
    while not os.path.exists(cur):
        parent = os.path.dirname(cur)
        if parent == cur:
            break
        remaining.append(os.path.basename(cur))
        cur = parent
    base = os.path.realpath(cur)
    for seg in reversed(remaining):
        base = os.path.join(base, seg)
    return base


def validate_workspace_path(
    workspace_root: str, raw_path: str, is_write: bool = False
) -> Tuple[bool, str, str]:
    """校验 raw_path 是否安全落在 workspace_root 内。

    返回 (allowed, resolved_path_or_empty, error_reason)。
    """
    try:
        norm_root = normalize_workspace_root(workspace_root)
    except ValueError as exc:
        return (False, "", str(exc))

    if not raw_path or not raw_path.strip():
        return (False, "", "empty path")
    if raw_path != raw_path.rstrip(" \t\r\n"):
        return (False, "", f"path has trailing whitespace: {raw_path!r}")
    raw = raw_path.lstrip()

    # 1) 危险前缀：\\?\、\\.\、\\（UNC）
    if raw.startswith("\\\\?\\") or raw.startswith("\\\\.\\") or raw.startswith("\\\\"):
        return (False, "", "forbidden path prefix (device/UNC)")

    # 2) ADS：任意非盘符位置（索引 != 1）的冒号
    for idx, ch in enumerate(raw):
        if ch == ":" and idx != 1:
            return (False, "", "alternate data stream (ADS) colon detected")

    # 3) 逐段检查：尾随空格/点号、保留设备名
    segments = _split_segments(raw)
    for seg in segments:
        if not seg or seg in (".", ".."):
            continue
        if seg[-1] in (" ", "."):
            return (False, "", f"segment has trailing space or dot: {seg!r}")
        stem = seg.split(".", 1)[0].upper()
        if stem in RESERVED_DEVICE_NAMES:
            return (False, "", f"reserved device name segment: {seg!r}")

    # 4) 组合目标路径并解析（防 Symlink/Junction 逃逸）
    candidate = os.path.normpath(os.path.join(norm_root, raw))
    resolved = _resolve_with_ancestors(candidate)

    if resolved.startswith("\\\\"):
        return (False, "", "resolved path escaped to UNC")

    # 5) 根包含性校验（Windows 忽略大小写），彻底防兄弟目录绕过
    root_cmp = norm_root.rstrip(os.sep)
    if _IS_WINDOWS:
        contained = resolved.lower() == root_cmp.lower() or resolved.lower().startswith(
            norm_root.lower()
        )
    else:
        contained = resolved == root_cmp or resolved.startswith(norm_root)
    if not contained:
        return (False, "", "path escapes workspace root")

    # 6) 写操作时拦截受保护目录段（原始路径段 + 解析后相对根的段，防 Junction/短名绕过）
    if is_write:
        protected_upper = {d.upper() for d in PROTECTED_DIRS}
        for seg in segments:
            if seg and seg.upper() in protected_upper:
                return (False, "", f"write to protected directory denied: {seg!r}")
        rel = ""
        if _IS_WINDOWS:
            if resolved.lower().startswith(norm_root.lower()):
                rel = resolved[len(norm_root):]
        elif resolved.startswith(norm_root):
            rel = resolved[len(norm_root):]
        for seg in re.split(r"[\\/]", rel):
            if seg and seg.upper() in protected_upper:
                return (False, "", f"write to protected directory denied: {seg!r}")

    return (True, resolved, "")


# ---------------------------------------------------------------------------
# 作业工作区根推断
# ---------------------------------------------------------------------------


def infer_job_workspace_root(verify_cwd: str = "", write_to_file: str = "") -> str:
    """优先 verify_cwd（非空且存在）；否则 write_to_file 父目录向上 6 层找 .git 根；
    再否则返回 write_to_file 父目录。"""
    if verify_cwd and verify_cwd.strip() and os.path.isdir(verify_cwd.strip()):
        return os.path.realpath(os.path.abspath(verify_cwd.strip()))

    if write_to_file and write_to_file.strip():
        parent = os.path.dirname(os.path.abspath(write_to_file.strip()))
        cur = parent
        for _ in range(6):
            if os.path.isdir(os.path.join(cur, ".git")):
                return os.path.realpath(cur)
            up = os.path.dirname(cur)
            if up == cur:
                break
            cur = up
        return os.path.realpath(parent)

    return ""


# ---------------------------------------------------------------------------
# 灾难命令黑名单（等价 C# CommandSafetyGuard.CheckDisasterDeny）
# ---------------------------------------------------------------------------

_DISASTER_PATTERNS: List[Tuple[re.Pattern, str]] = [
    (re.compile(r"\brm\s+(?:-\w+\s+)*-(?:\w*r\w*f|\w*f\w*r)\w*\s+(?:/|~)(?:\*|\s|$)", re.I), "rm -rf / or ~"),
    (re.compile(r"\brm\s+(-\w+\s+)*-\w+\s+/\*(?:\s|$)", re.I), "rm -rf /*"),
    (re.compile(r"\bchmod\s+(-\w+\s+)*\w*R\w*\s+777\s+/(?:\s|$)", re.I), "chmod -R 777 /"),
    (re.compile(r"\bformat(?:\s+/q)?\s+([A-Z]:)?\\?(?:\s|$)", re.I), "format drive"),
    (re.compile(r"\bdel\s+(/\w+\s+)+([A-Z]:)?\\(?:\s|$)", re.I), "del /s /q drive root"),
    (re.compile(r"\brd(?:\s+/[sq])\w*\s+([A-Z]:)?\\(?:\s|$)", re.I), "rd /s /q drive root"),
    (re.compile(r"\bRemove-Item\b[^|;]*-Recurse\b[^|;]*-Force\b[^|;]*([A-Z]:)?\\(?:\s|$)", re.I), "Remove-Item -Recurse -Force drive root"),
    (re.compile(r"\bmkfs(?:\.\w+)?\s+/dev/", re.I), "mkfs on device"),
    (re.compile(r"\bdd\b[^|;&]*\bof=/dev/(?:sd|hd|nvme|disk|loop)", re.I), "dd to raw device"),
    (re.compile(r">\s*/dev/(?:sd|hd|nvme|disk)", re.I), "redirect to raw device"),
    (re.compile(r":\(\)\s*\{\s*:\s*\|\s*:\s*&\s*\}\s*;\s*:", re.I), "fork bomb"),
    (re.compile(r"\bshutdown\b", re.I), "shutdown"),
    (re.compile(r"\bRestart-Computer\b|\bStop-Computer\b", re.I), "stop/restart computer"),
    (re.compile(r"\breg\s+delete\s+HKLM", re.I), "reg delete HKLM"),
    (re.compile(r"\btaskkill\s+/F\s+/IM\b", re.I), "taskkill all processes"),
    (re.compile(r"\bgit\s+push\b[^|;&]*--force[^|;&]*\b(?:main|master)\b", re.I), "force push to main/master"),
    (re.compile(r"\bcurl\b[^|;&]*\|\s*(?:ba)?sh\b", re.I), "curl | sh"),
    (re.compile(r"\bwget\b[^|;&]*\|\s*(?:ba)?sh\b", re.I), "wget | sh"),
    (re.compile(r"\bchmod\s+-R\s+777\s+/(?:\s|$)", re.I), "chmod -R 777 /"),
    (re.compile(r"\bdel\s+/[sf]\w*\s+[A-Z]:\\\s*$", re.I), "del /s /q drive"),
]


def check_disaster_command(command: str) -> Tuple[bool, str]:
    """返回 (denied, reason)。命中永久灾难命令黑名单时 denied=True。"""
    if not command or not command.strip():
        return (False, "")
    for pattern, reason in _DISASTER_PATTERNS:
        if pattern.search(command):
            return (True, reason)
    return (False, "")


# ---------------------------------------------------------------------------
# 受控进程执行（Windows JobObject 进程树守卫）
# ---------------------------------------------------------------------------

_JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000
_JOBOBJECT_EXTENDED_LIMIT_INFORMATION_CLASS = 9  # JobObjectExtendedLimitInformation


class _IO_COUNTERS(ctypes.Structure):
    _fields_ = [
        ("ReadOperationCount", ctypes.c_ulonglong),
        ("WriteOperationCount", ctypes.c_ulonglong),
        ("OtherOperationCount", ctypes.c_ulonglong),
        ("ReadTransferCount", ctypes.c_ulonglong),
        ("WriteTransferCount", ctypes.c_ulonglong),
        ("OtherTransferCount", ctypes.c_ulonglong),
    ]


class _JOBOBJECT_BASIC_LIMIT_INFORMATION(ctypes.Structure):
    _fields_ = [
        ("PerProcessUserTimeLimit", ctypes.c_longlong),
        ("PerJobUserTimeLimit", ctypes.c_longlong),
        ("LimitFlags", ctypes.c_ulong),
        ("MinimumWorkingSetSize", ctypes.c_size_t),
        ("MaximumWorkingSetSize", ctypes.c_size_t),
        ("ActiveProcessLimit", ctypes.c_ulong),
        ("Affinity", ctypes.c_size_t),
        ("PriorityClass", ctypes.c_ulong),
        ("SchedulingClass", ctypes.c_ulong),
    ]


class _JOBOBJECT_EXTENDED_LIMIT_INFORMATION(ctypes.Structure):
    _fields_ = [
        ("BasicLimitInformation", _JOBOBJECT_BASIC_LIMIT_INFORMATION),
        ("IoInfo", _IO_COUNTERS),
        ("ProcessMemoryLimit", ctypes.c_size_t),
        ("JobMemoryLimit", ctypes.c_size_t),
        ("PeakProcessMemoryUsed", ctypes.c_size_t),
        ("PeakJobMemoryUsed", ctypes.c_size_t),
    ]


def _create_kill_on_close_job() -> Optional[ctypes.c_void_p]:
    """创建并配置 KILL_ON_JOB_CLOSE JobObject；失败返回 None。"""
    if not _IS_WINDOWS:
        return None
    try:
        kernel32 = ctypes.windll.kernel32
        job = kernel32.CreateJobObjectW(None, None)
        if not job:
            return None
        info = _JOBOBJECT_EXTENDED_LIMIT_INFORMATION()
        info.BasicLimitInformation.LimitFlags = _JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        ok = kernel32.SetInformationJobObject(
            ctypes.c_void_p(job),
            _JOBOBJECT_EXTENDED_LIMIT_INFORMATION_CLASS,
            ctypes.byref(info),
            ctypes.sizeof(info),
        )
        if not ok:
            kernel32.CloseHandle(ctypes.c_void_p(job))
            return None
        return ctypes.c_void_p(job)
    except Exception:
        return None


def _assign_process_to_job(job: ctypes.c_void_p, pid: int) -> bool:
    """将子进程（及其未来子进程）绑定到 JobObject。"""
    if not _IS_WINDOWS or not job:
        return False
    try:
        kernel32 = ctypes.windll.kernel32
        handle = kernel32.OpenProcess(0x1F0FFF, False, pid)  # PROCESS_ALL_ACCESS
        if not handle:
            return False
        try:
            return bool(
                kernel32.AssignProcessToJobObject(job, ctypes.c_void_p(handle))
            )
        finally:
            kernel32.CloseHandle(ctypes.c_void_p(handle))
    except Exception:
        return False


def _terminate_tree(proc: "subprocess.Popen", job: Optional[ctypes.c_void_p]) -> None:
    """优先 TerminateJobObject 整树回收；降级兜底 taskkill /F /T /PID。"""
    terminated = False
    if _IS_WINDOWS and job:
        try:
            terminated = bool(
                ctypes.windll.kernel32.TerminateJobObject(job, 1)
            )
        except Exception:
            terminated = False
    if not terminated:
        try:
            subprocess.run(
                ["taskkill", "/F", "/T", "/PID", str(proc.pid)],
                stdin=subprocess.DEVNULL,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                timeout=15,
            )
        except Exception:
            try:
                proc.kill()
            except Exception:
                pass


def run_managed_command(
    cmd: str, cwd: str, timeout_sec: int = 120
) -> Tuple[int, bytes, bytes, bool]:
    """受控执行命令，返回 (returncode, stdout_bytes, stderr_bytes, timed_out)。

    stdin 接 DEVNULL；Windows 上通过 Win32 JobObject 绑定子进程，
    超时或异常退出时整棵进程树被彻底回收（降级兜底 taskkill /F /T /PID）。
    """
    proc = subprocess.Popen(
        cmd,
        shell=True,
        cwd=cwd or None,
        stdin=subprocess.DEVNULL,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )

    job: Optional[ctypes.c_void_p] = None
    if _IS_WINDOWS:
        job = _create_kill_on_close_job()
        if job:
            _assign_process_to_job(job, proc.pid)

    timed_out = False
    stdout = b""
    stderr = b""
    try:
        stdout, stderr = proc.communicate(timeout=timeout_sec)
    except subprocess.TimeoutExpired:
        timed_out = True
        _terminate_tree(proc, job)
        try:
            stdout, stderr = proc.communicate(timeout=15)
        except Exception:
            stdout, stderr = b"", b""
    except Exception:
        _terminate_tree(proc, job)
        try:
            proc.wait(timeout=10)
        except Exception:
            pass
        raise
    finally:
        if job:
            try:
                ctypes.windll.kernel32.CloseHandle(job)
            except Exception:
                pass

    return proc.returncode, stdout or b"", stderr or b"", timed_out


__all__ = [
    "PROTECTED_DIRS",
    "RESERVED_DEVICE_NAMES",
    "normalize_workspace_root",
    "validate_workspace_path",
    "infer_job_workspace_root",
    "check_disaster_command",
    "run_managed_command",
]
