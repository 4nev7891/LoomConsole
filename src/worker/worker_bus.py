# -*- coding: utf-8 -*-
"""worker_bus.py — Portable stateless event bus & backend config loader for LoomC (LoomConsole).

Pure Python 3.10+ standard library. Explicit UTF-8 I/O.
Supports portable mode (portable.flag -> ./data) and standard per-user app data mode.
"""

from __future__ import annotations

import ctypes
import json
import os
import re
import subprocess
import sys
import time
import uuid
from datetime import datetime
from typing import Any, Dict, List, Optional

_SAFE_JOB_ID_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$")
_RESERVED_JOB_NAMES = frozenset(
    {"CON", "PRN", "AUX", "NUL", "CLOCK$", "CONIN$", "CONOUT$"}
    | {f"COM{i}" for i in range(1, 10)}
    | {f"LPT{i}" for i in range(1, 10)}
)


def _safe_job_file(live_dir: str, job_id: str, suffix: str) -> str:
    jid = str(job_id or "").strip()
    if not _SAFE_JOB_ID_RE.match(jid) or ".." in jid:
        raise ValueError(f"invalid job_id: {job_id!r}")
    if jid.split(".", 1)[0].upper() in _RESERVED_JOB_NAMES:
        raise ValueError(f"reserved Windows device name not allowed as job_id: {job_id!r}")
    base = os.path.abspath(live_dir)
    target = os.path.abspath(os.path.join(base, f"{jid}{suffix}"))
    if os.path.commonpath([base, target]) != base:
        raise ValueError(f"job_id escapes live_dir: {job_id!r}")
    return target

# ---------------------------------------------------------------------------
# Portable path resolution
# ---------------------------------------------------------------------------

MUTEX_NAME = r"Local\LoomC_SingleInstance"
VALID_VERIFY_RESULTS = ("pass", "retry", "fail")

_RETRY_DELAYS = (0.015, 0.03, 0.05, 0.08, 0.12, 0.16)

_GENERIC_DIRS = frozenset({
    "tmp", "temp", "scratch", "jobs", "live", "src", "source",
    "tests", "test", "scripts", "worker", "plugins", "docs", "dist", "data",
    "bin", "obj", "lib", "app", "core", "utils", "common", ".",
})


def resolve_app_dir() -> str:
    """Resolve installation / repository root directory containing console & worker."""
    here = os.path.dirname(os.path.abspath(__file__))
    parent = os.path.dirname(here)
    # Dev layout: <root>/src/worker -> <root>
    if os.path.basename(parent).lower() == "src" and os.path.basename(here).lower() == "worker":
        return os.path.dirname(parent)
    # Packaged layout: <root>/worker -> <root>
    if os.path.basename(here).lower() == "worker":
        return parent
    return here


def _is_dir_writable(path: str) -> bool:
    try:
        os.makedirs(path, exist_ok=True)
        probe = os.path.join(path, f".write_probe_{uuid.uuid4().hex[:6]}")
        with open(probe, "w", encoding="utf-8") as fh:
            fh.write("ok")
        os.remove(probe)
        return True
    except OSError:
        return False


def resolve_data_dir() -> str:
    """Resolve runtime data directory:
    1. Env LOCAL_AI_CONSOLE_DATA
    2. <app_dir>/data when <app_dir>/portable.flag exists and is writable
    3. %LOCALAPPDATA%/LoomC (Windows) or ~/.local/share/loomc
    """
    env_dir = (
        os.environ.get("LOOMC_DATA")
        or os.environ.get("LOOM_CONSOLE_DATA")
        or os.environ.get("LOCAL_AI_CONSOLE_DATA")
        or ""
    ).strip()
    if env_dir:
        return os.path.abspath(os.path.expanduser(env_dir))

    app_dir = resolve_app_dir()
    portable_flag = os.path.join(app_dir, "portable.flag")
    if os.path.isfile(portable_flag):
        candidate = os.path.join(app_dir, "data")
        if _is_dir_writable(candidate):
            return candidate

    if sys.platform == "win32":
        lad = os.environ.get("LOCALAPPDATA") or os.path.expanduser(r"~\AppData\Local")
        return os.path.join(lad, "LoomC")

    xdg = os.environ.get("XDG_DATA_HOME") or os.path.expanduser("~/.local/share")
    return os.path.join(xdg, "loomc")


def default_backend_file(data_dir: Optional[str] = None) -> str:
    return os.path.join(data_dir or resolve_data_dir(), "backend.json")


def default_live_dir(data_dir: Optional[str] = None) -> str:
    return os.path.join(data_dir or resolve_data_dir(), "live", "jobs")


def default_prefs_path(data_dir: Optional[str] = None) -> str:
    return os.path.join(data_dir or resolve_data_dir(), "console_prefs.json")


def default_focus_file(data_dir: Optional[str] = None) -> str:
    return os.path.join(data_dir or resolve_data_dir(), "live", "console_focus.json")


def resolve_console_exe() -> str:
    env_exe = (
        os.environ.get("LOOMC_EXE")
        or os.environ.get("LOOM_CONSOLE_EXE")
        or os.environ.get("LOCAL_AI_CONSOLE_EXE")
        or ""
    ).strip()
    if env_exe and os.path.isfile(env_exe):
        return os.path.abspath(env_exe)

    app_dir = resolve_app_dir()
    for rel in (
        "LoomC.exe",
        os.path.join("dist", "LoomC", "LoomC.exe"),
        os.path.join("dist", "LoomC.exe"),
        "LoomConsole.exe",
        os.path.join("dist", "LoomConsole", "LoomConsole.exe"),
    ):
        cand = os.path.join(app_dir, rel)
        if os.path.isfile(cand):
            return os.path.abspath(cand)
    return ""


# Backward-compatible module constants (evaluated dynamically from portable paths)
DEFAULT_BACKEND_FILE = default_backend_file()
DEFAULT_LIVE_DIR = default_live_dir()

_DEFAULT_BACKEND: Dict[str, Any] = {
    "id": "default",
    "display_name": "Local AI",
    "subtitle": "OpenAI Compatible",
    "engine": "openai",
    "base_url": "http://127.0.0.1:11434",
    "model_alias": "auto",
    "api_key": "",
    "api_key_file": "",
    "start_cmd": "",
    "stop_cmd": "",
    "config_path": "",
    "supports_reasoning_effort": False,
    "default_max_tokens": 0,
    "default_temperature": 0.3,
}

_DEFAULT_STEPS: List[Dict[str, Any]] = [
    {"id": "accept", "label": "接收工单", "status": "done", "detail": ""},
    {"id": "context", "label": "上下文缓存", "status": "pending", "detail": ""},
    {"id": "generate", "label": "流式生成", "status": "pending", "detail": ""},
    {"id": "verify", "label": "编排验收", "status": "pending", "detail": ""},
]


# ---------------------------------------------------------------------------
# Internal helpers
# ---------------------------------------------------------------------------


def _now_iso() -> str:
    return datetime.now().replace(microsecond=0).isoformat()


def _clean_preview(text: str) -> str:
    if not text:
        return ""
    return " ".join(str(text).split())


def _basename(path: Any) -> str:
    if path is None:
        return ""
    return os.path.basename(str(path))


# ---------------------------------------------------------------------------
# Backend config & API key
# ---------------------------------------------------------------------------


def load_backend_config(
    backend_file: Optional[str] = None, backend_id: Optional[str] = None
) -> dict:
    """Load active or named backend config from backend.json."""
    cfg_path = backend_file or default_backend_file()
    live_dir = default_live_dir()

    if not cfg_path or not os.path.exists(cfg_path):
        cfg = dict(_DEFAULT_BACKEND)
        cfg["live_jobs_dir"] = live_dir
        return cfg

    try:
        with open(cfg_path, "r", encoding="utf-8-sig") as fh:
            data = json.load(fh)
    except (OSError, ValueError):
        cfg = dict(_DEFAULT_BACKEND)
        cfg["live_jobs_dir"] = live_dir
        return cfg

    if not isinstance(data, dict):
        data = {}

    backends = data.get("backends", {}) or {}
    if not isinstance(backends, dict):
        backends = {}

    chosen_id = backend_id if backend_id is not None else data.get("active")
    if chosen_id is None or chosen_id not in backends:
        if backend_id is not None:
            raise KeyError(f"backend not found: {backend_id!r}")
        if backends:
            chosen_id = next(iter(backends.keys()))
        else:
            cfg = dict(_DEFAULT_BACKEND)
            cfg["live_jobs_dir"] = data.get("live_jobs_dir") or live_dir
            return cfg

    chosen = backends.get(chosen_id) or {}
    if not isinstance(chosen, dict):
        chosen = {}

    cfg = dict(_DEFAULT_BACKEND)
    cfg.update(chosen)
    cfg["id"] = chosen_id
    cfg["live_jobs_dir"] = data.get("live_jobs_dir") or live_dir
    return cfg


def load_api_key(backend_cfg: dict) -> str:
    """Priority: env LOCAL_WORKER_API_KEY -> inline api_key -> api_key_file."""
    env_key = (os.environ.get("LOCAL_WORKER_API_KEY") or "").strip()
    if env_key:
        return env_key

    if not isinstance(backend_cfg, dict):
        return ""

    inline = str(backend_cfg.get("api_key") or "").strip()
    if inline:
        return inline

    key_file = str(backend_cfg.get("api_key_file") or "").strip()
    if not key_file:
        return ""

    if not os.path.isabs(key_file):
        key_file = os.path.join(resolve_data_dir(), key_file)

    try:
        if not os.path.exists(key_file):
            return ""
        with open(key_file, "r", encoding="utf-8") as fh:
            return fh.read().strip()
    except (OSError, ValueError):
        return ""


# ---------------------------------------------------------------------------
# ID generation & atomic JSON write (with Windows NTFS retry)
# ---------------------------------------------------------------------------


def generate_job_id(prefix: str = "J") -> str:
    now = datetime.now()
    rand = uuid.uuid4().hex[:4]
    return f"{prefix}-{now.strftime('%Y%m%d')}-{now.strftime('%H%M%S')}-{rand}"


def atomic_replace_with_retry(
    src: str,
    dst: str,
    delays: tuple = _RETRY_DELAYS,
) -> None:
    """Replace dst with src, retrying transient Windows NTFS locks (WinError 5/32/33)."""
    for attempt in range(len(delays) + 1):
        try:
            os.replace(src, dst)
            return
        except OSError as exc:
            win_err = getattr(exc, "winerror", None)
            is_transient = isinstance(exc, PermissionError) or win_err in (5, 32, 33)
            if not is_transient or attempt >= len(delays):
                raise
            time.sleep(delays[attempt])


def atomic_write_json(path: str, data: Any, do_fsync: bool = True) -> None:
    """Atomically write UTF-8 JSON with retry backoff against Windows NTFS reader locks."""
    path = os.path.abspath(str(path))
    parent = os.path.dirname(path)
    if parent:
        os.makedirs(parent, exist_ok=True)

    tmp_path = f"{path}.tmp.{uuid.uuid4().hex[:8]}"
    try:
        with open(tmp_path, "w", encoding="utf-8") as fh:
            json.dump(data, fh, ensure_ascii=False, indent=2)
            fh.flush()
            if do_fsync:
                try:
                    os.fsync(fh.fileno())
                except OSError:
                    pass

        atomic_replace_with_retry(tmp_path, path)
    except BaseException:
        try:
            if os.path.exists(tmp_path):
                os.remove(tmp_path)
        except OSError:
            pass
        raise


# ---------------------------------------------------------------------------
# Generic project name inference (zero hardcoded local paths)
# ---------------------------------------------------------------------------


def infer_project_name(
    explicit_project: str = "", paths: Optional[List[str]] = None
) -> str:
    """Infer project name from explicit arg, nearest Git repo root, or parent folder."""
    if explicit_project and str(explicit_project).strip():
        return str(explicit_project).strip()

    for raw in paths or []:
        if not raw:
            continue
        try:
            norm = os.path.abspath(os.path.expanduser(str(raw)))
        except (OSError, ValueError):
            continue

        start_dir = norm if os.path.isdir(norm) else os.path.dirname(norm)
        # Walk up up to 6 levels searching for a .git root
        cur = start_dir
        for _ in range(6):
            if not cur:
                break
            if os.path.exists(os.path.join(cur, ".git")):
                name = os.path.basename(cur.rstrip("\\/"))
                if name and name.lower() not in _GENERIC_DIRS:
                    return name
            parent = os.path.dirname(cur)
            if parent == cur:
                break
            cur = parent

        # Fallback: nearest meaningful parent directory name
        cur = start_dir
        for _ in range(3):
            if not cur:
                break
            base = os.path.basename(cur.rstrip("\\/"))
            if base and base.lower() not in _GENERIC_DIRS and not base.startswith(".") and len(base) <= 48:
                return base
            parent = os.path.dirname(cur)
            if parent == cur:
                break
            cur = parent

    return ""


# ---------------------------------------------------------------------------
# Dispatch Auto-Open / Single-Instance Focus Trigger
# ---------------------------------------------------------------------------


def _is_console_running_windows() -> bool:
    """Check if the console's single-instance named mutex exists."""
    if sys.platform != "win32":
        return False
    SYNCHRONIZE = 0x00100000
    try:
        k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        k32.OpenMutexW.argtypes = [ctypes.c_uint32, ctypes.c_bool, ctypes.c_wchar_p]
        k32.OpenMutexW.restype = ctypes.c_void_p
        k32.CloseHandle.argtypes = [ctypes.c_void_p]
        k32.CloseHandle.restype = ctypes.c_bool
        handle = k32.OpenMutexW(SYNCHRONIZE, False, MUTEX_NAME)
        if handle:
            k32.CloseHandle(handle)
            return True
    except Exception:
        pass
    return False


def notify_console_dispatch(
    job_id: str,
    data_dir: Optional[str] = None,
    console_exe: Optional[str] = None,
) -> Dict[str, Any]:
    """Focus the running console on `job_id` or launch it detached. Never raises."""
    env_off = (
        os.environ.get("LOOMC_NO_AUTO_OPEN")
        or os.environ.get("LOOM_CONSOLE_NO_AUTO_OPEN")
        or os.environ.get("LOCAL_AI_CONSOLE_NO_AUTO_OPEN")
        or ""
    ).strip().lower()
    if env_off in ("1", "true", "yes", "on"):
        return {"triggered": False, "reason": "disabled_by_env"}

    target_data = data_dir or resolve_data_dir()
    prefs_path = default_prefs_path(target_data)
    try:
        if os.path.isfile(prefs_path):
            with open(prefs_path, "r", encoding="utf-8-sig") as fh:
                prefs = json.load(fh)
            if isinstance(prefs, dict) and prefs.get("auto_open_on_dispatch") is False:
                return {"triggered": False, "reason": "disabled_by_pref"}
    except (OSError, ValueError):
        pass

    try:
        focus_path = default_focus_file(target_data)
        atomic_write_json(focus_path, {
            "job_id": str(job_id or ""),
            "tab": "jobs",
            "no_activate": True,
            "ts": time.time(),
        })
    except Exception as exc:
        return {"triggered": False, "reason": f"focus_write_failed: {exc}"}

    if sys.platform == "win32" and _is_console_running_windows():
        return {"triggered": True, "mode": "focused_existing"}

    exe = console_exe if console_exe is not None else resolve_console_exe()
    if not exe or not os.path.isfile(exe):
        return {"triggered": True, "mode": "signal_only"}

    try:
        creationflags = 0
        startupinfo = None
        if sys.platform == "win32":
            DETACHED_PROCESS = 0x00000008
            CREATE_NEW_PROCESS_GROUP = 0x00000200
            creationflags = DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP
            startupinfo = subprocess.STARTUPINFO()
            startupinfo.dwFlags |= subprocess.STARTF_USESHOWWINDOW
            startupinfo.wShowWindow = 4  # SW_SHOWNOACTIVATE: never steal typing focus
        child_env = dict(os.environ)
        child_env["LOOMC_DATA"] = os.path.abspath(target_data)
        subprocess.Popen(
            [exe, "--tab=jobs", f"--job={job_id}"],
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            env=child_env,
            creationflags=creationflags,
            startupinfo=startupinfo,
            close_fds=True,
        )
        return {"triggered": True, "mode": "launched", "exe": exe}
    except OSError as exc:
        return {"triggered": False, "reason": f"launch_failed: {exc}"}


# ---------------------------------------------------------------------------
# JobRecorder
# ---------------------------------------------------------------------------


class JobRecorder:
    """Real-time job state publisher (write-to-disk event bus)."""

    def __init__(
        self,
        live_dir: Optional[str] = None,
        job_id: Optional[str] = None,
        caller: str = "manual",
        title: str = "",
        backend_id: str = "default",
        model: str = "auto",
        stage: str = "execute",
        prompt_preview: str = "",
        context_files: Optional[List[str]] = None,
        project: str = "",
        conversation_id: str = "",
        conversation_title: str = "",
    ) -> None:
        self.job_id = job_id or generate_job_id()
        self.live_dir = live_dir or default_live_dir()
        self.job_path = _safe_job_file(self.live_dir, self.job_id, ".json")
        self.cancel_path = _safe_job_file(self.live_dir, self.job_id, ".cancel")

        preview = _clean_preview(prompt_preview)
        resolved_title = (title or "").strip() or preview[:40] or self.job_id

        files = [_basename(item) for item in (context_files or []) if _basename(item)]
        now = _now_iso()
        self.data: Dict[str, Any] = {
            "job_id": self.job_id,
            "caller": caller,
            "project": (project or "").strip(),
            "conversation_id": (conversation_id or "").strip(),
            "conversation_title": (conversation_title or "").strip(),
            "title": resolved_title,
            "backend_id": backend_id,
            "model": model,
            "stage": stage,
            "state": "queued",
            "steps": [dict(step) for step in _DEFAULT_STEPS],
            "context_files": files,
            "prompt_preview": (prompt_preview or "")[:500],
            "reasoning": "",
            "content": "",
            "status_badge": None,
            "receipt": {},
            "metrics": {},
            "verify": None,
            "error": None,
            "started_at": now,
            "updated_at": now,
        }
        self._last_flush = 0.0
        self.flush()

    def _step(self, step_id: str) -> Optional[Dict[str, Any]]:
        for step in self.data.get("steps", []):
            if step.get("id") == step_id:
                return step
        return None

    def set_step(
        self,
        step_id: str,
        status: str,
        detail: Optional[str] = None,
        flush: bool = True,
    ) -> None:
        step = self._step(step_id)
        if step is None:
            step = {"id": step_id, "label": step_id, "status": "pending", "detail": ""}
            self.data.setdefault("steps", []).append(step)
        step["status"] = status
        if detail is not None:
            step["detail"] = detail
        if flush:
            self.flush()

    def update_stream(
        self,
        content: Optional[str] = None,
        reasoning: Optional[str] = None,
        metrics: Optional[dict] = None,
        state: str = "running",
        min_interval: float = 0.12,
    ) -> None:
        if content is not None:
            self.data["content"] = content
        if reasoning is not None:
            self.data["reasoning"] = reasoning
        if metrics is not None:
            self.data["metrics"] = metrics
        self.data["state"] = state

        now = time.monotonic()
        if now - self._last_flush >= min_interval:
            self._last_flush = now
            self.flush(do_fsync=False)

    def is_cancel_requested(self) -> bool:
        return os.path.exists(self.cancel_path)

    def finish(
        self,
        state: str,
        content: Optional[str] = None,
        reasoning: Optional[str] = None,
        status_badge: Optional[str] = None,
        receipt: Optional[dict] = None,
        metrics: Optional[dict] = None,
        error: Optional[str] = None,
    ) -> None:
        if content is not None:
            self.data["content"] = content
        if reasoning is not None:
            self.data["reasoning"] = reasoning
        if status_badge is not None:
            self.data["status_badge"] = status_badge
        if receipt is not None:
            self.data["receipt"] = receipt
        if metrics is not None:
            self.data["metrics"] = metrics
        if error is not None:
            self.data["error"] = error
        self.data["state"] = state

        self.set_step("generate", "done" if state == "done" else "failed", flush=False)
        if os.path.exists(self.cancel_path):
            try:
                os.remove(self.cancel_path)
            except OSError:
                pass
        self.flush()

    def _merge_disk_verify_into_self(self) -> None:
        """Preserve verify metadata written concurrently by record_verify()."""
        if not os.path.exists(self.job_path):
            return
        try:
            with open(self.job_path, "r", encoding="utf-8-sig") as fh:
                disk = json.load(fh)
        except (OSError, ValueError):
            return
        if not isinstance(disk, dict):
            return
        if disk.get("verify") and not self.data.get("verify"):
            self.data["verify"] = disk["verify"]
        disk_steps = disk.get("steps")
        if isinstance(disk_steps, list):
            disk_verify = None
            for st in disk_steps:
                if isinstance(st, dict) and st.get("id") == "verify":
                    disk_verify = st
                    break
            if disk_verify and disk_verify.get("status") in ("done", "failed"):
                cur_steps = self.data.get("steps")
                if isinstance(cur_steps, list):
                    replaced = False
                    for idx, st in enumerate(cur_steps):
                        if isinstance(st, dict) and st.get("id") == "verify":
                            if st.get("status") not in ("done", "failed"):
                                cur_steps[idx] = disk_verify
                            replaced = True
                            break
                    if not replaced:
                        cur_steps.append(disk_verify)

    def flush(self, do_fsync: bool = True) -> None:
        self.data["updated_at"] = _now_iso()
        with _job_file_lock(self.job_path):
            self._merge_disk_verify_into_self()
            atomic_write_json(self.job_path, self.data, do_fsync=do_fsync)


# ---------------------------------------------------------------------------
# Per-job advisory lock (prevents record_verify vs flush lost updates)
# ---------------------------------------------------------------------------


class _job_file_lock:
    def __init__(self, job_path: str, timeout_sec: float = 1.5, stale_sec: float = 10.0):
        self._lock_path = f"{os.path.abspath(str(job_path))}.lock"
        self._timeout_sec = timeout_sec
        self._stale_sec = stale_sec
        self._acquired = False

    def __enter__(self):
        parent = os.path.dirname(self._lock_path)
        if parent:
            os.makedirs(parent, exist_ok=True)
        deadline = time.monotonic() + self._timeout_sec
        while True:
            try:
                fd = os.open(self._lock_path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
                try:
                    os.write(fd, str(os.getpid()).encode("ascii", errors="ignore"))
                finally:
                    os.close(fd)
                self._acquired = True
                return self
            except FileExistsError:
                try:
                    age = time.time() - os.path.getmtime(self._lock_path)
                    if age > self._stale_sec:
                        try:
                            os.remove(self._lock_path)
                        except OSError:
                            pass
                        continue
                except OSError:
                    pass
                if time.monotonic() >= deadline:
                    raise TimeoutError(f"timed out acquiring job file lock: {self._lock_path}")
                time.sleep(0.02)
            except OSError as exc:
                raise TimeoutError(f"failed acquiring job file lock: {exc}")

    def __exit__(self, exc_type, exc, tb):
        if self._acquired:
            try:
                os.remove(self._lock_path)
            except OSError:
                pass
            self._acquired = False
        return False


# ---------------------------------------------------------------------------
# Verify / Cancel / List
# ---------------------------------------------------------------------------


def _revoke_job_from_ledger(live_dir: str, job_data: dict) -> bool:
    """If job_id was already folded into savings_ledger.json before verify=fail, deduct it."""
    if not live_dir or not isinstance(job_data, dict):
        return False
    jid = str(job_data.get("job_id") or "").strip()
    if not jid:
        return False
    data_dir = os.path.dirname(os.path.dirname(os.path.abspath(live_dir)))
    ledger_path = os.path.join(data_dir, "savings_ledger.json")
    if not os.path.isfile(ledger_path):
        return False
    try:
        with _job_file_lock(ledger_path):
            with open(ledger_path, "r", encoding="utf-8-sig") as fh:
                ledger = json.load(fh)
            if not isinstance(ledger, dict):
                return False
            rec_ids = ledger.get("recorded_job_ids")
            if not isinstance(rec_ids, list):
                return False
            jid_low = jid.lower()
            kept = [x for x in rec_ids if str(x or "").lower() != jid_low]
            if len(kept) == len(rec_ids):
                return False
            ledger["recorded_job_ids"] = kept
            days = ledger.get("days")
            started = str(job_data.get("started_at") or "")
            day_key = started[:10] if len(started) >= 10 else datetime.now().strftime("%Y-%m-%d")
            if isinstance(days, dict) and isinstance(days.get(day_key), dict):
                bucket = days[day_key]
                metrics = job_data.get("metrics") if isinstance(job_data.get("metrics"), dict) else {}
                bucket["jobs"] = max(0, int(bucket.get("jobs") or 0) - 1)
                bucket["input_tokens"] = max(0, int(bucket.get("input_tokens") or 0) - max(0, int(metrics.get("prompt_tokens") or 0)))
                bucket["output_tokens"] = max(0, int(bucket.get("output_tokens") or 0) - max(0, int(metrics.get("completion_tokens") or 0)))
                bucket["cached_tokens"] = max(0, int(bucket.get("cached_tokens") or 0) - max(0, int(metrics.get("cached_tokens") or 0)))
            atomic_write_json(ledger_path, ledger)
            return True
    except Exception:
        return False


def record_verify(live_dir: str, job_id: str, result: str, note: str = "") -> dict:
    if result not in VALID_VERIFY_RESULTS:
        raise ValueError(
            f"invalid verify result: {result!r}, expected one of {VALID_VERIFY_RESULTS}"
        )

    job_path = _safe_job_file(live_dir, job_id, ".json")
    if not os.path.exists(job_path):
        raise FileNotFoundError(job_path)

    with _job_file_lock(job_path):
        with open(job_path, "r", encoding="utf-8-sig") as fh:
            data = json.load(fh)
        if not isinstance(data, dict):
            data = {}

        data["verify"] = {"result": result, "note": note, "at": _now_iso()}
        steps = data.get("steps")
        if not isinstance(steps, list):
            steps = []
            data["steps"] = steps

        detail = f"{result}: {note}" if note else f"{result}"
        target = None
        for step in steps:
            if isinstance(step, dict) and step.get("id") == "verify":
                target = step
                break
        if target is None:
            target = {"id": "verify", "label": "编排验收", "status": "pending", "detail": ""}
            steps.append(target)
        target["status"] = "done" if result == "pass" else "failed"
        target["detail"] = detail

        atomic_write_json(job_path, data)
    if result == "fail":
        _revoke_job_from_ledger(live_dir, data)
    return data


def request_cancel(live_dir: str, job_id: str) -> str:
    cancel_path = _safe_job_file(live_dir, job_id, ".cancel")
    parent = os.path.dirname(cancel_path)
    if parent:
        os.makedirs(parent, exist_ok=True)
    with open(cancel_path, "w", encoding="utf-8") as fh:
        fh.write(_now_iso())
    return cancel_path


def list_jobs(live_dir: Optional[str] = None, limit: int = 50) -> list:
    target = live_dir or default_live_dir()
    if not target or not os.path.isdir(target):
        return []

    jobs: List[dict] = []
    try:
        names = os.listdir(target)
    except OSError:
        return []

    for name in names:
        if not name.endswith(".json") or ".tmp." in name:
            continue
        path = os.path.join(target, name)
        if not os.path.isfile(path):
            continue
        try:
            with open(path, "r", encoding="utf-8-sig") as fh:
                data = json.load(fh)
        except (OSError, ValueError):
            continue
        if isinstance(data, dict):
            jobs.append(data)

    jobs.sort(key=lambda item: str(item.get("updated_at") or ""), reverse=True)
    if limit is None or limit <= 0:
        return jobs
    return jobs[:limit]


__all__ = [
    "MUTEX_NAME",
    "DEFAULT_BACKEND_FILE",
    "DEFAULT_LIVE_DIR",
    "VALID_VERIFY_RESULTS",
    "resolve_app_dir",
    "resolve_data_dir",
    "default_backend_file",
    "default_live_dir",
    "default_prefs_path",
    "default_focus_file",
    "resolve_console_exe",
    "load_backend_config",
    "load_api_key",
    "generate_job_id",
    "atomic_replace_with_retry",
    "atomic_write_json",
    "infer_project_name",
    "notify_console_dispatch",
    "JobRecorder",
    "record_verify",
    "request_cancel",
    "list_jobs",
]
