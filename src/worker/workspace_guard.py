# -*- coding: utf-8 -*-
"""workspace_guard.py — 双轨等价路径防逃逸与进程树守卫（纯 Python 3.10+ 标准库）。

与原生 C# 轨 WorkspacePathGuard / CommandSafetyGuard 保持完全一致的安全边界契约：
  * normalize_workspace_root / validate_workspace_path：工作区根规范化 + 路径防逃逸
    （NUL 字节、UNC、设备命名空间、ADS、尾随空格/点号、Symlink/Junction 逃逸、
    悬空符号链接、兄弟目录绕过、受保护目录）。
  * infer_job_workspace_root：从 configured_root / verify_cwd / write_to_file 推断作业工作区根。
  * check_disaster_command：永久灾难命令黑名单（等价 CommandSafetyGuard.CheckDisasterDeny）。
  * run_managed_command：受控子进程执行，Windows 上通过 Win32 JobObject
    (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE) 绑定整棵进程树，超时/异常时彻底回收，
    并带 taskkill /F /T /PID 与 proc.kill() 双重兜底。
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
# Win32 kernel32 绑定（显式 argtypes/restype，句柄统一 c_void_p，防 64 位截断）
# ---------------------------------------------------------------------------

_kernel32 = None
if _IS_WINDOWS:
    try:
        _kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        _kernel32.CreateJobObjectW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p]
        _kernel32.CreateJobObjectW.restype = ctypes.c_void_p
        _kernel32.SetInformationJobObject.argtypes = [
            ctypes.c_void_p,
            ctypes.c_int,
            ctypes.c_void_p,
            ctypes.c_ulong,
        ]
        _kernel32.SetInformationJobObject.restype = ctypes.c_int
        _kernel32.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
        _kernel32.OpenProcess.restype = ctypes.c_void_p
        _kernel32.AssignProcessToJobObject.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        _kernel32.AssignProcessToJobObject.restype = ctypes.c_int
        _kernel32.TerminateJobObject.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
        _kernel32.TerminateJobObject.restype = ctypes.c_int
        _kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
        _kernel32.CloseHandle.restype = ctypes.c_int
    except Exception:
        _kernel32 = None

# ---------------------------------------------------------------------------
# 工作区根规范化
# ---------------------------------------------------------------------------


def normalize_workspace_root(workspace_root: str) -> str:
    """校验并规范化工作区根：非空、无 NUL、非 UNC/设备前缀，realpath 后强制末尾补 os.sep。"""
    if not workspace_root or not workspace_root.strip():
        raise ValueError("workspace_root must not be empty")
    if "\x00" in workspace_root:
        raise ValueError("workspace_root must not contain NUL byte")
    root = workspace_root.strip()
    slash_norm = root.replace("/", "\\")
    if (
        slash_norm.startswith("\\\\?\\")
        or slash_norm.startswith("\\\\.\\")
        or slash_norm.startswith("\\\\")
    ):
        raise ValueError("workspace_root must not be a UNC/device path")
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


def _realpath_deep(path: str, _depth: int = 0) -> str:
    """realpath 解析；若 realpath 未展开悬空符号链接，则 readlink 目标后递归规范化。"""
    resolved = os.path.realpath(path)
    if _depth < 10 and os.path.islink(path) and resolved == path:
        try:
            target = os.readlink(path)
        except OSError:
            return resolved
        if target:
            if not os.path.isabs(target):
                target = os.path.join(os.path.dirname(path), target)
            return _realpath_deep(os.path.abspath(target), _depth + 1)
    return resolved


def _resolve_with_ancestors(candidate: str) -> str:
    """目标存在或为符号链接（含悬空）则解析；否则回溯至最近已存在祖先解析再拼回剩余段。"""
    candidate = os.path.abspath(candidate)
    if os.path.lexists(candidate):
        return _realpath_deep(candidate)
    remaining: List[str] = []
    cur = candidate
    while not os.path.lexists(cur):
        parent = os.path.dirname(cur)
        if parent == cur:
            break
        remaining.append(os.path.basename(cur))
        cur = parent
    base = _realpath_deep(cur)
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
    if "\x00" in raw_path:
        return (False, "", "NUL byte in path")
    if raw_path != raw_path.rstrip(" \t\r\n"):
        return (False, "", f"path has trailing whitespace: {raw_path!r}")
    raw = raw_path.lstrip()

    # 1) 危险前缀：先统一 / -> \，再拦截 \\?\、\\.\、\\（UNC），杜绝 //server/share 等绕过
    slash_norm = raw.replace("/", "\\")
    if (
        slash_norm.startswith("\\\\?\\")
        or slash_norm.startswith("\\\\.\\")
        or slash_norm.startswith("\\\\")
    ):
        return (False, "", "forbidden path prefix (device/UNC)")

    # 2) ADS：非盘符位置的冒号（盘符位置还须首字符为字母，拦截 ".:stream"）
    for idx, ch in enumerate(raw):
        if ch == ":" and (idx != 1 or not raw[0].isalpha()):
            return (False, "", "alternate data stream (ADS) colon detected")

    # 3) 逐段检查：尾随空格/点号、保留设备名
    segments = _split_segments(raw)
    for seg in segments:
        if not seg or seg in (".", ".."):
            continue
        if seg[-1] in (" ", "."):
            return (False, "", f"segment has trailing space or dot: {seg!r}")
        stem = seg.split(".", 1)[0].rstrip(" ").upper()
        if stem in RESERVED_DEVICE_NAMES:
            return (False, "", f"reserved device name segment: {seg!r}")

    # 4) 组合目标路径并解析（防 Symlink/Junction/悬空链接逃逸）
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


def _find_git_root(start_dir: str, max_levels: int = 32) -> str:
    cur = os.path.abspath(start_dir)
    for _ in range(max_levels):
        if not cur:
            break
        if os.path.exists(os.path.join(cur, ".git")):
            return os.path.realpath(cur)
        up = os.path.dirname(cur)
        if up == cur:
            break
        cur = up
    return ""


def _is_within_dir(root_dir: str, target_path: str) -> bool:
    if not root_dir or not target_path:
        return False
    norm_r = os.path.realpath(os.path.abspath(root_dir))
    if not norm_r.endswith(os.sep):
        norm_r += os.sep
    root_cmp = norm_r.rstrip(os.sep)
    res_t = _resolve_with_ancestors(target_path)
    if _IS_WINDOWS:
        return res_t.lower() == root_cmp.lower() or res_t.lower().startswith(norm_r.lower())
    return res_t == root_cmp or res_t.startswith(norm_r)


def infer_job_workspace_root(
    verify_cwd: str = "", write_to_file: str = "", configured_root: str = ""
) -> str:
    """configured_root（硬外边界）优先；否则 verify_cwd（若绝对目标文件与 verify_cwd 共属同一 .git 仓则放宽到该 .git 根）；
    再否则 write_to_file 父目录向上 32 层找 .git 根（兼容 Worktree 的 .git 文件）；
    再否则返回 write_to_file 父目录。"""
    if configured_root and configured_root.strip() and os.path.isdir(configured_root.strip()):
        return os.path.realpath(os.path.abspath(configured_root.strip()))

    if verify_cwd and verify_cwd.strip() and os.path.isdir(verify_cwd.strip()):
        norm_cwd = os.path.realpath(os.path.abspath(verify_cwd.strip()))
        if write_to_file and write_to_file.strip():
            expanded_target = os.path.expanduser(write_to_file.strip())
            if os.path.isabs(expanded_target) and not _is_within_dir(norm_cwd, expanded_target):
                git_v = _find_git_root(norm_cwd, 32)
                if git_v and _is_within_dir(git_v, expanded_target):
                    return git_v
        return norm_cwd

    if write_to_file and write_to_file.strip():
        parent = os.path.dirname(os.path.abspath(os.path.expanduser(write_to_file.strip())))
        git_w = _find_git_root(parent, 32)
        if git_w:
            return git_w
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
    (re.compile(r"\bdel\s+(?:/[\w/]+\s+)*([A-Z]:)?\\(?:\*|\s|$)", re.I), "del drive root"),
    (re.compile(r"\b(?:rd|rmdir)\s+(?:/[\w/]+\s+)*([A-Z]:)?\\(?:\*|\s|$)", re.I), "rd/rmdir drive root"),
    (re.compile(r"\bRemove-Item\b(?=[^|;&]*-Recurse\b)(?=[^|;&]*-Force\b)[^|;&]*([A-Z]:)?\\(?:\*|\s|$)", re.I), "Remove-Item -Recurse -Force drive root"),
    (re.compile(r"\bRemove-Item\b[^|;&]*-Recurse\b[^|;&]*([A-Z]:)?[/\\]Windows(?:[/\\]\S*)?(?:\s|$)", re.I), "Remove-Item -Recurse Windows"),
    (re.compile(r"\bri\s+(?:-\w+\s+)*-[rf]\w*(?:\s+(?:-\w+\s+)*-[rf]\w*)?\s+([A-Z]:)?\\(?:\*|\s|$)", re.I), "ri -r -fo drive root"),
    (re.compile(r"\bmkfs(?:\.\w+)?\s+/dev/", re.I), "mkfs on device"),
    (re.compile(r"\bdd\b[^|;&]*\bof=/dev/(?:sd|hd|nvme|disk|loop)", re.I), "dd to raw device"),
    (re.compile(r">\s*/dev/(?:sd|hd|nvme|disk)", re.I), "redirect to raw device"),
    (re.compile(r":\(\)\s*\{\s*:\s*\|\s*:\s*&\s*\}\s*;\s*:", re.I), "fork bomb"),
    (re.compile(r"\bshutdown\b", re.I), "shutdown"),
    (re.compile(r"\bRestart-Computer\b|\bStop-Computer\b", re.I), "stop/restart computer"),
    (re.compile(r"\breg\s+delete\s+HKLM", re.I), "reg delete HKLM"),
    (re.compile(r"\btaskkill\s+/F\s+/IM\b", re.I), "taskkill all processes"),
    (re.compile(r"\bgit\s+push\b[^|;&]*(?:--force|-f)\b[^|;&]*(?<![\w/])(?:main|master)\b", re.I), "force push to main/master"),
    (re.compile(r"\bcurl\b[^|;&]*\|\s*(?:ba)?sh\b", re.I), "curl | sh"),
    (re.compile(r"\bwget\b[^|;&]*\|\s*(?:ba)?sh\b", re.I), "wget | sh"),
    (re.compile(r"\bchmod\s+-R\s+777\s+/(?:\s|$)", re.I), "chmod -R 777 /"),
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

_PROCESS_SET_QUOTA = 0x0001
_PROCESS_TERMINATE = 0x0001  # 与 PROCESS_SET_QUOTA 同值位；组合权限 0x0101 见下
_OPEN_PROCESS_ACCESS = 0x0101  # PROCESS_SET_QUOTA | PROCESS_TERMINATE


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
    if not _IS_WINDOWS or _kernel32 is None:
        return None
    try:
        job = _kernel32.CreateJobObjectW(None, None)
        if not job:
            return None
        info = _JOBOBJECT_EXTENDED_LIMIT_INFORMATION()
        info.BasicLimitInformation.LimitFlags = _JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        ok = _kernel32.SetInformationJobObject(
            ctypes.c_void_p(job),
            _JOBOBJECT_EXTENDED_LIMIT_INFORMATION_CLASS,
            ctypes.byref(info),
            ctypes.sizeof(info),
        )
        if not ok:
            _kernel32.CloseHandle(ctypes.c_void_p(job))
            return None
        return ctypes.c_void_p(job)
    except Exception:
        return None


def _assign_process_to_job(job: Optional[ctypes.c_void_p], pid: int) -> bool:
    """将子进程（及其未来子进程）绑定到 JobObject。权限缩减为 SET_QUOTA|TERMINATE。"""
    if not _IS_WINDOWS or _kernel32 is None or not job:
        return False
    try:
        handle = _kernel32.OpenProcess(_OPEN_PROCESS_ACCESS, False, pid)
        if not handle:
            return False
        try:
            return bool(
                _kernel32.AssignProcessToJobObject(job, ctypes.c_void_p(handle))
            )
        finally:
            _kernel32.CloseHandle(ctypes.c_void_p(handle))
    except Exception:
        return False


def _terminate_tree(proc: "subprocess.Popen", job: Optional[ctypes.c_void_p]) -> None:
    """优先 TerminateJobObject 整树回收；0.5s 内未退出或无 JobObject 时，
    taskkill /F /T /PID 与 proc.kill() 双重兜底。"""
    terminated = False
    if _IS_WINDOWS and job and _kernel32 is not None:
        try:
            terminated = bool(_kernel32.TerminateJobObject(job, 1))
        except Exception:
            terminated = False
    if terminated:
        try:
            proc.wait(timeout=0.5)
        except Exception:
            pass
    if proc.poll() is None:
        try:
            subprocess.run(
                ["taskkill", "/F", "/T", "/PID", str(proc.pid)],
                stdin=subprocess.DEVNULL,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                timeout=15,
            )
        except Exception:
            pass
        try:
            proc.kill()
        except Exception:
            pass


def run_managed_command(
    cmd: str, cwd: str, timeout_sec: int = 120
) -> Tuple[int, bytes, bytes, bool]:
    """受控执行命令，返回 (returncode, stdout_bytes, stderr_bytes, timed_out)。

    stdin 接 DEVNULL；Windows 上通过 Win32 JobObject 绑定子进程，
    超时或异常退出时整棵进程树被彻底回收（taskkill /F /T /PID + proc.kill 兜底）。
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
            if not _assign_process_to_job(job, proc.pid):
                try:
                    _kernel32.CloseHandle(job)
                except Exception:
                    pass
                job = None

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
        if job and _kernel32 is not None:
            try:
                _kernel32.CloseHandle(job)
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