# -*- coding: utf-8 -*-
"""local_worker_mcp.py v3.0 — Portable zero-friction MCP Server (JSON-RPC 2.0 over stdio).

Features:
  * Auto-guidance via MCP initialize.instructions + prompts/list + prompts/get
  * Universal backend health probe (Ollama / LM Studio / Basalt / llama.cpp / vLLM)
  * Safe local write-to-file + verify_cmd + auto_retry (never overwrites on error/BLOCKED)
  * Automatic console open/focus on dispatch (non-blocking, configurable)
  * Token savings telemetry & Git worktree isolation
Pure Python 3.10+ standard library.
"""

from __future__ import annotations

import concurrent.futures
import json
import os
import re
import subprocess
import sys
import tempfile
import threading
import time
import uuid
from datetime import datetime
from typing import Any, Callable, Dict, List, Optional, Set, Tuple

try:
    sys.stdin.reconfigure(encoding="utf-8", errors="replace")
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import backend_discovery as bd
import patch_engine as pe
import worker_bus as wb
import workspace_guard as wg

LOCAL_WORKER_PY = os.path.join(_HERE, "local_worker.py")
SERVER_INFO = {"name": "loomc", "version": "3.0.0"}
DEFAULT_PROTOCOL = "2025-03-26"
DEFAULT_WORKER_TIMEOUT_SEC = 300

PARTICIPATION_POLICIES: Dict[str, Dict[str, Any]] = {
    "light": {
        "label": "轻量协助（仅显式指令）",
        "summary": "Delegate only on explicit LoomC request, large-file digests, or isolated boilerplate/tests.",
        "delegate_to_loomc": [
            "Explicit user request for LoomC / local AI",
            "Large log/source pre-reading via local_digest",
            "Isolated boilerplate, docstrings, or unit tests",
        ],
        "keep_on_cloud": ["Architecture, complex debugging, final review"],
    },
    "balanced": {
        "label": "均衡分工（推荐）",
        "summary": "Delegate bounded coding, tests, docs, refactoring, and large-file digests; cloud handles design & review.",
        "delegate_to_loomc": [
            "Bounded coding/refactoring (edit_file for >=200-line files or write_to_file for new files + verify_cmd + auto_retry=1)",
            "Unit tests, fixtures, CLI wrappers, and docs",
            "Large file/log pre-reading via local_digest",
        ],
        "keep_on_cloud": ["Planning, architecture, security review, final verify"],
    },
    "heavy": {
        "label": "深度主工（最大化省 Token）",
        "summary": "Maximize cloud savings: delegate almost all coding, tests, docs, and large-file reading in parallel.",
        "delegate_to_loomc": [
            "All bounded coding, tests, refactors, scripts, docs via dispatch_local_worker",
            "All large-file/log reading via local_digest first",
            "Self-fix loops with verify_cmd + auto_retry=1",
        ],
        "keep_on_cloud": ["High-level planning, work orders, diff review, record_worker_verify"],
    },
}


def load_worker_timeout_sec(data_dir: Optional[str] = None) -> int:
    """Return per-job timeout_sec from console_prefs.json (clamped 30..3600, default 300s)."""
    timeout_sec = DEFAULT_WORKER_TIMEOUT_SEC
    prefs_path = wb.default_prefs_path(data_dir)
    try:
        if os.path.isfile(prefs_path):
            with open(prefs_path, "r", encoding="utf-8-sig") as fh:
                prefs = json.load(fh)
            if isinstance(prefs, dict):
                raw_to = prefs.get("worker_timeout_sec")
                if raw_to is not None:
                    t = int(raw_to)
                    if 30 <= t <= 3600:
                        timeout_sec = t
    except (OSError, ValueError, TypeError):
        pass
    return timeout_sec


def load_worker_reasoning_effort(data_dir: Optional[str] = None) -> str:
    """Return default worker reasoning_effort from console_prefs.json (default 'low')."""
    prefs_path = wb.default_prefs_path(data_dir)
    try:
        if os.path.isfile(prefs_path):
            with open(prefs_path, "r", encoding="utf-8-sig") as fh:
                prefs = json.load(fh)
            if isinstance(prefs, dict):
                val = str(prefs.get("worker_reasoning_effort") or "").strip().lower()
                if val in _REASONING_EFFORT:
                    return val
    except (OSError, ValueError, TypeError):
        pass
    return "low"


def load_participation_level(data_dir: Optional[str] = None) -> str:
    prefs_path = wb.default_prefs_path(data_dir)
    try:
        if os.path.isfile(prefs_path):
            with open(prefs_path, "r", encoding="utf-8-sig") as fh:
                prefs = json.load(fh)
            if isinstance(prefs, dict):
                lvl = str(prefs.get("participation_level") or "").strip().lower()
                if lvl in PARTICIPATION_POLICIES:
                    return lvl
    except (OSError, ValueError):
        pass
    return "balanced"


def build_mcp_instructions(level: Optional[str] = None) -> str:
    lvl = level if level in PARTICIPATION_POLICIES else load_participation_level()
    pol = PARTICIPATION_POLICIES[lvl]
    return (
        f"Local AI worker via LoomC (`loomc`, 0 cloud token cost). Level: `{lvl}` ({pol['label']}). {pol['summary']}\n"
        "On '调用 LoomC'/'use LoomC'/'loomc'/'local AI', call `loomc` MCP directly (or `loomc_guide`):\n"
        "1. Code/tests/docs: `dispatch_local_worker` — `edit_file` (existing >=200-line files) or `write_to_file` (new files) + `verify_cmd` + `auto_retry:1`.\n"
        "2. Contract: pass dependent files via `context_files` (local KV cache, 0 cloud tokens) or exact signatures.\n"
        "3. Thresholds: edit <30 lines on cloud; delegate new/standalone/>50-line blocks. `local_digest` for >300-line files/logs; read <200-line files directly.\n"
        "4. Fan out independent tasks in parallel. Keep `open_console:true`, pass `caller`/`project`/`title`/`conversation_id`, finish with `record_worker_verify` (max 2 retries)."
    )


MCP_INSTRUCTIONS = build_mcp_instructions("balanced")

PROMPTS: List[Dict[str, Any]] = [
    {
        "name": "delegate_work_order",
        "description": "向本地 AI 派发结构化工程工单并自动本地写入与测试",
        "arguments": [
            {"name": "goal", "description": "一句话交付目标", "required": True},
            {"name": "target_file", "description": "输出文件路径", "required": False},
            {"name": "verify_cmd", "description": "本地自检命令", "required": False},
        ],
    },
    {
        "name": "digest_large_files",
        "description": "使用本地 AI 预读大文件或日志并只返回精炼摘要与行号",
        "arguments": [
            {"name": "files", "description": "逗号分隔的文件路径", "required": True},
            {"name": "question", "description": "要排查或总结的问题", "required": True},
        ],
    },
]

_REASONING_EFFORT = ["none", "low", "medium", "high", "xhigh"]


def _probe_health(base_url: str, api_key: str = "", engine: str = "", timeout: float = 2.0) -> Optional[dict]:
    """Universal health check across Ollama / LM Studio / Basalt / llama.cpp / vLLM."""
    if not base_url:
        return None
    pr = bd.probe_backend(base_url, api_key=api_key, engine_hint=engine, timeout=timeout)
    if not pr.get("reachable"):
        return None
    return pr


_START_LOCKS_GUARD = threading.Lock()
_START_LOCKS: Dict[str, threading.Lock] = {}
_START_GENS: Dict[str, int] = {}


def _get_start_state(url_key: str) -> Tuple[threading.Lock, int]:
    with _START_LOCKS_GUARD:
        lock = _START_LOCKS.get(url_key)
        if lock is None:
            lock = threading.Lock()
            _START_LOCKS[url_key] = lock
        return lock, _START_GENS.get(url_key, 0)


def _launch_start_cmd(start_cmd: str, creationflags: int) -> None:
    cmd_s = str(start_cmd or "").strip()
    if sys.platform == "win32":
        # Avoid cmd.exe /c quote-stripping & metacharacter issues for direct script/exe paths
        stripped = cmd_s.strip('"')
        if stripped.lower().endswith((".cmd", ".bat")) and os.path.isfile(stripped):
            argv = ["cmd.exe", "/c", "call", stripped]
        else:
            argv = ["cmd.exe", "/c", cmd_s]
    else:
        argv = ["sh", "-c", cmd_s]
    subprocess.Popen(
        argv,
        creationflags=creationflags,
        stdin=subprocess.DEVNULL,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
        close_fds=True,
    )


def ensure_backend_ready(backend_cfg: dict, timeout: int = 45) -> Tuple[bool, str]:
    """Ensure active local AI backend is reachable; auto-start via start_cmd when configured."""
    base_url = str(backend_cfg.get("base_url") or "").rstrip("/")
    url_key = base_url.lower()
    api_key = wb.load_api_key(backend_cfg)
    engine = str(backend_cfg.get("engine") or "")
    start_lock, gen_before = _get_start_state(url_key)
    health = _probe_health(base_url, api_key=api_key, engine=engine)
    if health is not None and health.get("loaded", True):
        return (True, "already_ready")

    start_cmd = str(backend_cfg.get("start_cmd") or "").strip()
    if not start_cmd:
        others = [
            f"{b['display_name']} ({b['base_url']})"
            for b in bd.discover_local_backends(timeout=0.5)
            if b.get("reachable")
        ]
        if others:
            return (False, f"{base_url} unreachable; detected running: {', '.join(others)}")
        return (False, f"{base_url} unreachable and no start_cmd configured")

    with start_lock:
        with _START_LOCKS_GUARD:
            cur_gen = _START_GENS.get(url_key, 0)
        if cur_gen != gen_before:
            health2 = _probe_health(base_url, api_key=api_key, engine=engine)
            if health2 is not None and health2.get("loaded", True):
                return (True, "already_ready")

        creationflags = 0
        if sys.platform == "win32":
            DETACHED_PROCESS = 0x00000008
            CREATE_NEW_PROCESS_GROUP = 0x00000200
            CREATE_NO_WINDOW = 0x08000000
            creationflags = DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP | CREATE_NO_WINDOW

        try:
            _launch_start_cmd(start_cmd, creationflags)
            with _START_LOCKS_GUARD:
                _START_GENS[url_key] = cur_gen + 1
        except OSError as exc:
            return (False, f"start_cmd failed: {exc}")

        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            time.sleep(2)
            health = _probe_health(base_url, api_key=api_key, engine=engine)
            if health is not None and health.get("loaded", True):
                return (True, "auto_started")

        return (False, f"backend not ready after {timeout}s")


_FENCE_OPEN_RE = re.compile(r"^\s*(`{3,}|~{3,})")


def _extract_code_block_detail(text: str) -> Tuple[str, bool, bool]:
    """Return (code, unclosed_fence, has_fenced_block), matching nested fences by fence length."""
    if not text:
        return "", False, False

    blocks: List[str] = []
    in_block = False
    saw_fence = False
    fence_char = ""
    fence_len = 0
    current: List[str] = []

    for line in text.splitlines():
        if not in_block:
            m = _FENCE_OPEN_RE.match(line)
            if m:
                in_block = True
                saw_fence = True
                fence_char = m.group(1)[0]
                fence_len = len(m.group(1))
                current = []
        else:
            close_pat = rf"^\s*{re.escape(fence_char)}{{{fence_len},}}\s*$"
            if re.match(close_pat, line):
                in_block = False
                blocks.append("\n".join(current))
                current = []
            else:
                current.append(line)

    # Even if an earlier short block closed, a trailing unclosed fence means truncation.
    if saw_fence and in_block:
        return "\n".join(current).rstrip(), True, True
    if blocks:
        return max(blocks, key=len), False, True

    result_lines: List[str] = []
    for line in text.splitlines():
        if line.strip().startswith("STATUS:"):
            break
        result_lines.append(line)
    return "\n".join(result_lines).rstrip(), False, False


def extract_code_block_checked(text: str) -> Tuple[str, bool]:
    code, unclosed, _ = _extract_code_block_detail(text)
    return code, unclosed


def extract_code_block(text: str) -> str:
    code, _ = extract_code_block_checked(text)
    return code


def _opt_int(val: Any, default: int) -> int:
    return default if val is None else int(val)


def _opt_float(val: Any, default: float) -> float:
    return default if val is None else float(val)


def summarize_token_savings(live_dir: str) -> dict:
    jobs = wb.list_jobs(live_dir, limit=0)
    today_str = datetime.now().strftime("%Y-%m-%d")
    total_jobs = 0
    today_jobs = 0
    saved_output_tokens = 0
    saved_input_tokens = 0
    cached_kv_tokens = 0
    recorded_ids = set()

    # Merge decoupled historical savings ledger if present (survives job deletion)
    try:
        data_dir = os.path.dirname(os.path.dirname(os.path.abspath(live_dir)))
        ledger_path = os.path.join(data_dir, "savings_ledger.json")
        if os.path.isfile(ledger_path):
            with open(ledger_path, "r", encoding="utf-8-sig") as fh:
                ledger = json.load(fh)
            if isinstance(ledger, dict):
                for jid in (ledger.get("recorded_job_ids") or []):
                    if jid:
                        recorded_ids.add(str(jid))
                days = ledger.get("days") or {}
                if isinstance(days, dict):
                    for day_key, bucket in days.items():
                        if not isinstance(bucket, dict):
                            continue
                        jc = int(bucket.get("jobs") or 0)
                        total_jobs += jc
                        if str(day_key) == today_str:
                            today_jobs += jc
                        saved_input_tokens += int(bucket.get("input_tokens") or 0)
                        saved_output_tokens += int(bucket.get("output_tokens") or 0)
                        cached_kv_tokens += int(bucket.get("cached_tokens") or 0)
    except Exception:
        pass

    for job in jobs:
        jid = str(job.get("job_id") or "")
        if jid and jid in recorded_ids:
            continue
        state = str(job.get("state") or "").strip().lower()
        ver = job.get("verify") if isinstance(job.get("verify"), dict) else {}
        ver_res = str(ver.get("result") or "").strip().lower()
        if state in ("failed", "cancelled", "error") or ver_res == "fail":
            continue
        total_jobs += 1
        started = str(job.get("started_at") or "")
        if started[:10] == today_str:
            today_jobs += 1
        metrics = job.get("metrics") or {}
        if isinstance(metrics, dict):
            saved_output_tokens += int(metrics.get("completion_tokens") or 0)
            saved_input_tokens += int(metrics.get("prompt_tokens") or 0)
            cached_kv_tokens += int(metrics.get("cached_tokens") or 0)

    est_usd_saved = round(
        saved_input_tokens * 3.0 / 1e6 + saved_output_tokens * 15.0 / 1e6, 4
    )
    return {
        "total_jobs": total_jobs,
        "today_jobs": today_jobs,
        "saved_output_tokens": saved_output_tokens,
        "saved_input_tokens": saved_input_tokens,
        "cached_kv_tokens": cached_kv_tokens,
        "est_usd_saved": est_usd_saved,
    }


def _compact_json(obj: Any) -> str:
    return json.dumps(obj, ensure_ascii=False, separators=(",", ":"))


TOOLS: List[Dict[str, Any]] = [
    {
        "name": "loomc_guide",
        "description": "Get LoomC participation level, division rules, recipes, and backend status.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "backend": {"type": "string"},
            },
        },
    },
    {
        "name": "dispatch_local_worker",
        "description": "Delegate bounded code/test/doc work to LoomC local AI (saves cloud output tokens). Prefer edit_file (>=200-line files) or write_to_file (new files) + verify_cmd + auto_retry:1.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "task": {"type": "string", "description": "Bounded work order (goal, constraints, acceptance)"},
                "caller": {"type": "string", "default": "mcp"},
                "project": {"type": "string", "default": ""},
                "conversation_id": {"type": "string", "default": ""},
                "conversation_title": {"type": "string", "default": ""},
                "title": {"type": "string", "default": ""},
                "context_files": {"type": "array", "items": {"type": "string"}},
                "session_id": {"type": "string"},
                "reasoning_effort": {"type": "string", "enum": _REASONING_EFFORT, "default": "low"},
                "temperature": {"type": "number", "default": 0.3},
                "max_tokens": {"type": "integer", "description": "Optional cap; 0/omitted=unlimited"},
                "timeout_sec": {"type": "integer", "description": "Optional timeout (default 300s)"},
                "stage": {"type": "string", "enum": ["execute", "plan"], "default": "execute"},
                "backend": {"type": "string"},
                "auto_start": {"type": "boolean", "default": True},
                "open_console": {"type": "boolean", "default": True},
                "write_to_file": {"type": "string", "description": "Full-file write path (excl. edit_file)"},
                "edit_file": {"type": "string", "description": "Incremental SEARCH/REPLACE path (excl. write_to_file)"},
                "verify_cmd": {"type": "string"},
                "verify_cwd": {"type": "string"},
                "auto_retry": {"type": "integer", "default": 0},
                "return_content": {"type": "boolean"},
            },
            "required": ["task"],
        },
    },
    {
        "name": "local_digest",
        "description": "Use LoomC local AI to pre-read large files/logs and return dense summary with line numbers (saves cloud input tokens).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "files": {"type": "array", "items": {"type": "string"}},
                "question": {"type": "string"},
                "caller": {"type": "string", "default": "mcp"},
                "project": {"type": "string", "default": ""},
                "conversation_id": {"type": "string", "default": ""},
                "conversation_title": {"type": "string", "default": ""},
                "title": {"type": "string", "default": ""},
                "max_tokens": {"type": "integer", "default": 2048, "description": "Default 2048; 0=unlimited"},
                "reasoning_effort": {"type": "string", "enum": _REASONING_EFFORT, "default": "none"},
                "auto_start": {"type": "boolean", "default": True},
                "open_console": {"type": "boolean", "default": True},
                "backend": {"type": "string"},
            },
            "required": ["files", "question"],
        },
    },
    {
        "name": "record_worker_verify",
        "description": "Record pass/retry/fail review on LoomC job timeline (max 2 retries).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "job_id": {"type": "string"},
                "result": {"type": "string", "enum": ["pass", "retry", "fail"]},
                "note": {"type": "string", "default": ""},
                "backend": {"type": "string"},
            },
            "required": ["job_id", "result"],
        },
    },
    {
        "name": "local_worker_status",
        "description": "Check LoomC local AI backend health, recent jobs, and token savings.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "limit": {"type": "integer", "default": 5},
                "scan_backends": {"type": "boolean", "default": False},
                "backend": {"type": "string"},
            },
        },
    },
    {
        "name": "manage_worktree",
        "description": "Manage Git worktrees for LoomC workflows (create/list/diff/remove; only deletes agent/* branches).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "action": {"type": "string", "enum": ["create", "list", "diff", "remove"]},
                "repo_dir": {"type": "string"},
                "worktree_path": {"type": "string"},
                "agent_name": {"type": "string"},
                "task_slug": {"type": "string"},
                "base_ref": {"type": "string", "default": "HEAD"},
                "force": {"type": "boolean", "default": False},
                "delete_branch": {"type": "boolean", "default": False},
            },
            "required": ["action"],
        },
    },
]


def _run_local_worker(
    cmd_base: List[str], task_text: str, extra_args: List[str], timeout_sec: Optional[int] = None
) -> Tuple[int, str, str, dict]:
    eff_timeout = timeout_sec if (timeout_sec is not None and timeout_sec > 0) else load_worker_timeout_sec()
    tmp = tempfile.NamedTemporaryFile("w", suffix=".md", delete=False, encoding="utf-8")
    try:
        tmp.write(task_text)
        tmp.close()
        cmd = cmd_base + extra_args + ["--task-file", tmp.name]
        try:
            proc = subprocess.run(
                cmd,
                stdin=subprocess.DEVNULL,
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                timeout=eff_timeout + 15,
            )
        except subprocess.TimeoutExpired:
            return 124, "", f"ERROR: worker timed out after {eff_timeout}s", {}
    finally:
        try:
            os.unlink(tmp.name)
        except OSError:
            pass

    metrics: Dict[str, Any] = {}
    for line in (proc.stderr or "").splitlines():
        if line.startswith("METRICS "):
            try:
                metrics = json.loads(line[len("METRICS "):])
            except ValueError:
                pass
            break
    return proc.returncode, proc.stdout or "", proc.stderr or "", metrics


def _build_worker_cmd(args: Dict[str, Any], cfg: dict) -> List[str]:
    raw_mt = args.get("max_tokens")
    eff_max_tokens = int(raw_mt) if (raw_mt is not None and int(raw_mt) > 0) else 0
    eff_timeout = _opt_int(args.get("timeout_sec"), load_worker_timeout_sec())
    eff_timeout = max(30, min(eff_timeout, 3600))
    raw_effort = str(args.get("reasoning_effort") or "").strip().lower()
    eff_reasoning = raw_effort if raw_effort in _REASONING_EFFORT else load_worker_reasoning_effort()
    cmd = [
        sys.executable, "-X", "utf8", LOCAL_WORKER_PY,
        f"--caller={args.get('caller') or 'mcp'}",
        f"--title={args.get('title') or ''}",
        f"--reasoning-effort={eff_reasoning}",
        f"--temperature={_opt_float(args.get('temperature'), 0.3)}",
        f"--max-tokens={eff_max_tokens}",
        f"--timeout={eff_timeout}",
        f"--stage={args.get('stage') or 'execute'}",
    ]
    if args.get("open_console", True) is False:
        cmd.append("--no-auto-open")
    if args.get("_context_manifest"):
        cmd.append(f"--context-manifest={args['_context_manifest']}")
    if args.get("session_id"):
        cmd.append(f"--session-id={args['session_id']}")

    path_hints: List[str] = []
    if args.get("write_to_file"):
        path_hints.append(str(args["write_to_file"]))
    if args.get("edit_file"):
        path_hints.append(str(args["edit_file"]))
    if args.get("verify_cwd"):
        path_hints.append(str(args["verify_cwd"]))
    for p in (args.get("context_files") or []):
        path_hints.append(str(p))

    inferred_proj = wb.infer_project_name(str(args.get("project") or ""), path_hints)
    if inferred_proj:
        cmd.append(f"--project={inferred_proj}")

    conv_id = str(args.get("conversation_id") or args.get("session_id") or "").strip()
    if conv_id:
        cmd.append(f"--conversation-id={conv_id}")
    conv_title = str(args.get("conversation_title") or "").strip()
    if conv_title:
        cmd.append(f"--conversation-title={conv_title}")
    if args.get("backend"):
        cmd.append(f"--backend={args['backend']}")
    return cmd


def _decode_subprocess_bytes(raw: bytes) -> str:
    """Decode subprocess stdout/stderr without mojibake on Chinese Windows (UTF-8 -> CP936/GBK)."""
    if not raw:
        return ""
    try:
        return raw.decode("utf-8")
    except UnicodeDecodeError:
        pass
    import locale
    for enc in ("gb18030", "cp936", locale.getpreferredencoding(False) or "utf-8"):
        try:
            return raw.decode(enc)
        except (LookupError, UnicodeDecodeError):
            continue
    return raw.decode("utf-8", errors="replace")


def _load_workspace_security_prefs() -> Tuple[str, str, bool]:
    """Return (permission_mode, workspace_root, strict_workspace_no_shell) from console_prefs.json."""
    prefs_path = os.path.join(wb.resolve_data_dir(), "console_prefs.json")
    try:
        if os.path.isfile(prefs_path):
            with open(prefs_path, "r", encoding="utf-8-sig") as fh:
                data = json.load(fh)
            if isinstance(data, dict):
                mode = str(data.get("permission_mode") or "workspace").strip().lower()
                ws = str(data.get("workspace_root") or "").strip()
                no_shell = bool(data.get("strict_workspace_no_shell", False))
                return (mode, ws, no_shell)
    except Exception:
        pass
    return ("workspace", "", False)


def _create_context_manifest(raw_files: Any, configured_root: str = "") -> Tuple[Optional[str], Optional[str]]:
    """Validate context file list and write a temp JSON manifest to prevent CLI argparse injection.
    Returns (manifest_path_or_none, error_or_none)."""
    if raw_files is None:
        return (None, None)
    if not isinstance(raw_files, list):
        return (None, "context_files/files must be a list of file paths")
    cleaned: List[str] = []
    for item in raw_files:
        p = str(item or "").strip()
        if not p:
            continue
        if "\x00" in p:
            return (None, "NUL byte in context path is not allowed")
        slash_norm = p.replace("/", "\\")
        if slash_norm.startswith("\\\\?\\") or slash_norm.startswith("\\\\.\\") or slash_norm.startswith("\\\\"):
            return (None, f"forbidden UNC/device path in context_files: {p!r}")
        if configured_root and os.path.isdir(configured_root):
            ok_c, _, err_c = wg.validate_workspace_path(configured_root, p, is_write=False)
            if not ok_c:
                return (None, f"context file outside workspace: {err_c}")
        cleaned.append(p)
    if not cleaned:
        return (None, None)
    fd, mpath = tempfile.mkstemp(prefix="loomc_ctx_", suffix=".json")
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as fh:
            json.dump(cleaned, fh, ensure_ascii=False)
    except Exception:
        try:
            os.remove(mpath)
        except OSError:
            pass
        raise
    return (mpath, None)


def _tool_dispatch_local_worker(args: Dict[str, Any]) -> str:
    task = str(args.get("task") or "").strip()
    if not task:
        raise ValueError("task is required")

    _, _, strict_no_shell = _load_workspace_security_prefs()
    # MCP work orders are scoped to each job's own workspace (inferred from verify_cwd / target file),
    # independent of the desktop GUI's single workspace_root so cross-drive multi-repo agents always work.
    enforced_root = ""

    write_to_file = str(args.get("write_to_file") or "").strip()
    edit_file = str(args.get("edit_file") or "").strip()
    if write_to_file and edit_file:
        return json.dumps({"ok": False, "error": "edit_file and write_to_file are mutually exclusive"}, ensure_ascii=False)
    is_patch_mode = bool(edit_file)
    target_file_arg = edit_file if is_patch_mode else write_to_file
    verify_cmd = str(args.get("verify_cmd") or "").strip()
    verify_cwd = str(args.get("verify_cwd") or "").strip()

    # Fail-fast security precheck before burning local LLM compute
    if target_file_arg:
        job_ws_pre = wg.infer_job_workspace_root(verify_cwd, target_file_arg, configured_root=enforced_root)
        ok_pre, resolved_pre, err_pre = wg.validate_workspace_path(job_ws_pre, target_file_arg, is_write=True)
        if not ok_pre:
            return json.dumps({"ok": False, "code": "ACCESS_DENIED", "error": err_pre}, ensure_ascii=False)
        if is_patch_mode and not os.path.isfile(resolved_pre or os.path.abspath(os.path.expanduser(edit_file))):
            return json.dumps({"ok": False, "error": "edit_file target does not exist; use write_to_file for new files"}, ensure_ascii=False)
    if verify_cmd:
        if strict_no_shell:
            return json.dumps({"ok": False, "code": "ACCESS_DENIED", "error": "strict_workspace_no_shell is enabled; verify_cmd blocked"}, ensure_ascii=False)
        if verify_cwd:
            if "\x00" in verify_cwd or verify_cwd.replace("/", "\\").startswith("\\\\"):
                return json.dumps({"ok": False, "code": "ACCESS_DENIED", "error": "verify_cwd UNC/device/NUL path blocked"}, ensure_ascii=False)
        cmd_denied_pre, cmd_err_pre = wg.check_disaster_command(verify_cmd)
        if cmd_denied_pre:
            return json.dumps({"ok": False, "code": "ACCESS_DENIED", "error": cmd_err_pre}, ensure_ascii=False)
        if verify_cwd and enforced_root:
            ok_cwd, _, err_cwd = wg.validate_workspace_path(enforced_root, verify_cwd, is_write=False)
            if not ok_cwd:
                return json.dumps({"ok": False, "code": "ACCESS_DENIED", "error": f"verify_cwd denied: {err_cwd}"}, ensure_ascii=False)

    ctx_files = list(args.get("context_files") or [])
    if is_patch_mode:
        edit_abs = os.path.normcase(os.path.abspath(os.path.expanduser(edit_file)))
        if not any(os.path.normcase(os.path.abspath(os.path.expanduser(str(p)))) == edit_abs for p in ctx_files):
            ctx_files.insert(0, edit_file)

    manifest_path, manifest_err = _create_context_manifest(ctx_files, configured_root=enforced_root)
    if manifest_err:
        return json.dumps({"ok": False, "code": "ACCESS_DENIED", "error": manifest_err}, ensure_ascii=False)

    try:
        return _tool_dispatch_local_worker_inner(args, task, write_to_file, edit_file, verify_cmd, verify_cwd, enforced_root, manifest_path)
    finally:
        if manifest_path:
            try:
                os.remove(manifest_path)
            except OSError:
                pass


def _tool_dispatch_local_worker_inner(
    args: Dict[str, Any],
    task: str,
    write_to_file: str,
    edit_file: str,
    verify_cmd: str,
    verify_cwd: str,
    enforced_root: str,
    manifest_path: Optional[str],
) -> str:
    cfg = wb.load_backend_config(wb.default_backend_file(), args.get("backend"))
    live_dir = cfg.get("live_jobs_dir") or wb.default_live_dir()
    is_patch_mode = bool(edit_file)
    target_file_arg = edit_file if is_patch_mode else write_to_file

    if args.get("auto_start", True):
        ready, reason = ensure_backend_ready(cfg)
        if not ready:
            return json.dumps({"ok": False, "error": f"backend not ready: {reason}"}, ensure_ascii=False)

    auto_retry = max(0, min(_opt_int(args.get("auto_retry"), 0), 2))
    return_content = args.get("return_content")
    if return_content is None:
        return_content = not bool(target_file_arg)

    eff_timeout = max(30, min(_opt_int(args.get("timeout_sec"), load_worker_timeout_sec()), 3600))
    cur_args = dict(args)
    cur_args["timeout_sec"] = eff_timeout
    cur_args["_context_manifest"] = manifest_path
    cmd_base = _build_worker_cmd(cur_args, cfg)
    retries_used = 0
    base_task = f"{task}\n\n{pe.build_patch_prompt_hint(edit_file)}" if is_patch_mode else task
    current_task = base_task
    content = ""
    stderr_text = ""
    metrics: dict = {}
    job_id = ""
    passed: Optional[bool] = None
    verify_tail = ""
    written_file = ""
    lines_written = 0
    hunks_applied = 0
    lines_added = 0
    lines_removed = 0
    rc = 0
    write_error = ""

    for attempt in range(auto_retry + 1):
        passed = None
        verify_tail = ""
        written_file = ""
        lines_written = 0
        hunks_applied = 0
        lines_added = 0
        lines_removed = 0
        write_error = ""

        rc, content, stderr_text, metrics = _run_local_worker(cmd_base, current_task, [], timeout_sec=eff_timeout)
        job_id = metrics.get("job_id", "")
        worker_status = str(metrics.get("status") or ("DONE" if rc == 0 else "ERROR")).upper()

        if rc != 0:
            return json.dumps({
                "ok": False,
                "job_id": job_id,
                "status": worker_status,
                "returncode": rc,
                "error": (stderr_text or content)[-1200:],
                "effective_timeout_sec": eff_timeout,
            }, ensure_ascii=False)

        hit_length_cap = str(metrics.get("finish_reason") or "").lower() == "length"

        if is_patch_mode:
            if worker_status in ("BLOCKED", "NEED_INPUT", "ERROR"):
                write_error = f"Worker status is {worker_status}; refused to patch target file"
                verify_tail = write_error
                break

            parsed = pe.parse_patches(content, expected_file_path=edit_file)
            if hit_length_cap or parsed.truncated:
                passed = False
                write_error = "Patch output truncated before closing markers; refused to modify target file"
                verify_tail = write_error
                if attempt < auto_retry:
                    retries_used += 1
                    if job_id:
                        try:
                            wb.record_verify(live_dir, job_id, "retry", f"auto_retry {retries_used}: truncated patch")
                        except Exception:
                            pass
                    cur_args["reasoning_effort"] = "none"
                    cmd_base = _build_worker_cmd(cur_args, cfg)
                    current_task = base_task + "\n\n--- OUTPUT TRUNCATED ---\n" + verify_tail
                    continue
                break

            if not parsed.ok:
                passed = False
                write_error = parsed.error or "No valid SEARCH/REPLACE patch blocks found"
                verify_tail = write_error
                if attempt < auto_retry:
                    retries_used += 1
                    if job_id:
                        try:
                            wb.record_verify(live_dir, job_id, "retry", f"auto_retry {retries_used}: patch parse error")
                        except Exception:
                            pass
                    current_task = base_task + "\n\n--- PATCH FORMAT ERROR ---\n" + write_error
                    continue
                break

            job_ws = wg.infer_job_workspace_root(verify_cwd, edit_file, configured_root=enforced_root)
            allowed_w, resolved_target, guard_err = wg.validate_workspace_path(job_ws, edit_file, is_write=True)
            if not allowed_w:
                return json.dumps({
                    "ok": False,
                    "code": "ACCESS_DENIED",
                    "job_id": job_id,
                    "error": guard_err,
                }, ensure_ascii=False)
            target = resolved_target or os.path.abspath(os.path.expanduser(edit_file))
            orig_text, enc_info = pe.read_file_preserving_encoding(target)
            applied = pe.apply_hunks(orig_text, parsed.hunks)
            if not applied.ok:
                passed = False
                write_error = applied.error or "Failed to apply incremental patch"
                verify_tail = write_error
                if attempt < auto_retry:
                    retries_used += 1
                    if job_id:
                        try:
                            wb.record_verify(live_dir, job_id, "retry", f"auto_retry {retries_used}: patch apply mismatch")
                        except Exception:
                            pass
                    current_task = (
                        base_task
                        + "\n\n--- PATCH APPLY FAILED ---\n"
                        + write_error
                        + "\nFix the SEARCH block to match the exact existing lines uniquely."
                    )
                    continue
                break

            pe.write_file_preserving_encoding_atomic(target, applied.patched_text, enc_info)
            written_file = target
            hunks_applied = applied.hunks_applied
            lines_added = applied.lines_added
            lines_removed = applied.lines_removed
            lines_written = applied.lines_added
        else:
            code, unclosed_fence, has_fence = _extract_code_block_detail(content)
            truncated = unclosed_fence or hit_length_cap

            if write_to_file and truncated:
                passed = False
                verify_tail = "Output truncated before closing code fence; disabling reasoning on retry"
                write_error = verify_tail
                if attempt < auto_retry:
                    retries_used += 1
                    if job_id:
                        try:
                            wb.record_verify(live_dir, job_id, "retry", f"auto_retry {retries_used}: truncated output")
                        except Exception:
                            pass
                    cur_args["reasoning_effort"] = "none"
                    cmd_base = _build_worker_cmd(cur_args, cfg)
                    current_task = base_task + "\n\n--- OUTPUT TRUNCATED ---\n" + verify_tail
                    continue
                break

            if write_to_file and not has_fence:
                passed = False
                write_error = "No fenced code block found in worker output; refused to overwrite target file"
                verify_tail = write_error
                if attempt < auto_retry:
                    retries_used += 1
                    if job_id:
                        try:
                            wb.record_verify(live_dir, job_id, "retry", f"auto_retry {retries_used}: missing code fence")
                        except Exception:
                            pass
                    current_task = base_task + "\n\n--- FORMAT ERROR ---\nWrap the complete deliverable in a fenced code block."
                    continue
                break

            safe_to_write = (
                bool(write_to_file)
                and has_fence
                and not truncated
                and worker_status not in ("BLOCKED", "NEED_INPUT", "ERROR")
            )
            if safe_to_write:
                if code.strip():
                    job_ws = wg.infer_job_workspace_root(verify_cwd, write_to_file, configured_root=enforced_root)
                    allowed_w, resolved_target, guard_err = wg.validate_workspace_path(job_ws, write_to_file, is_write=True)
                    if not allowed_w:
                        return json.dumps({
                            "ok": False,
                            "code": "ACCESS_DENIED",
                            "job_id": job_id,
                            "error": guard_err,
                        }, ensure_ascii=False)
                    target = resolved_target or os.path.abspath(os.path.expanduser(write_to_file))
                    os.makedirs(os.path.dirname(target), exist_ok=True)
                    tmp_target = f"{target}.tmp.{os.getpid()}.{uuid.uuid4().hex[:8]}"
                    try:
                        with open(tmp_target, "w", encoding="utf-8") as fh:
                            fh.write(code)
                            fh.flush()
                            os.fsync(fh.fileno())
                        wb.atomic_replace_with_retry(tmp_target, target)
                    except BaseException:
                        try:
                            if os.path.exists(tmp_target):
                                os.remove(tmp_target)
                        except OSError:
                            pass
                        raise
                    written_file = target
                    lines_written = code.count("\n") + (1 if code else 0)
                else:
                    write_error = "Extracted code block is empty"
            elif write_to_file and worker_status in ("BLOCKED", "NEED_INPUT", "ERROR") and not write_error:
                write_error = f"Worker status is {worker_status}; refused to overwrite target file"

        if verify_cmd and written_file:
            cmd_denied, cmd_err = wg.check_disaster_command(verify_cmd)
            if cmd_denied:
                return json.dumps({
                    "ok": False,
                    "code": "ACCESS_DENIED",
                    "job_id": job_id,
                    "error": cmd_err,
                }, ensure_ascii=False)
            cwd = verify_cwd or os.path.dirname(written_file)
            try:
                vrc, vout, verr, timed_out = wg.run_managed_command(verify_cmd, cwd=cwd, timeout_sec=120)
                if not timed_out and vrc == 0:
                    passed = True
                    verify_tail = ""
                elif timed_out:
                    passed = False
                    verify_tail = "verify_cmd timed out (120s)"
                else:
                    passed = False
                    raw_err = verr or vout or b""
                    verify_tail = _decode_subprocess_bytes(raw_err)[-1200:]
            except Exception as exc:
                passed = False
                verify_tail = f"{type(exc).__name__}: {exc}"

            if not passed and attempt < auto_retry:
                retries_used += 1
                if job_id:
                    try:
                        wb.record_verify(live_dir, job_id, "retry", f"auto_retry {retries_used}")
                    except Exception:
                        pass
                patch_note = (
                    "\nNote: the target file on disk already reflects your previous patch; emit SEARCH/REPLACE hunks against the CURRENT file in REFERENCE CONTEXT."
                    if is_patch_mode
                    else ""
                )
                current_task = base_task + "\n\n--- VERIFICATION FAILED (tail) ---\n" + verify_tail + patch_note
                continue
            break
        break

    local_comp = int(metrics.get("completion_tokens") or 0)
    cur_level = load_participation_level()
    receipt_summary = ((metrics.get("receipt") or {}).get("summary") or "").strip()
    ok_flag = (
        rc == 0
        and (not target_file_arg or (bool(written_file) and not write_error))
        and (passed is not False)
    )
    if job_id:
        if verify_cmd and passed is not None:
            try:
                wb.record_verify(live_dir, job_id, "pass" if passed else "fail", verify_tail[:200])
            except Exception:
                pass
        elif not ok_flag:
            try:
                fail_note = (write_error or verify_tail or str(metrics.get("status") or "failed"))[:200]
                wb.record_verify(live_dir, job_id, "fail", fail_note)
            except Exception:
                pass
    saved_out = local_comp if ok_flag else 0
    edit_mode_name = "patch" if is_patch_mode else ("write" if write_to_file else "none")
    compact_verify_tail = "" if (write_error and verify_tail == write_error) else verify_tail
    if compact_verify_tail:
        compact_verify_tail = re.sub(r"\n{3,}", "\n\n", compact_verify_tail.replace("\r\n", "\n"))[-900:]
    short_summary = (receipt_summary or content[:180])[:180]

    if not return_content and target_file_arg:
        resp: Dict[str, Any] = {
            "ok": ok_flag,
            "job_id": job_id,
            "status": metrics.get("status", "DONE" if rc == 0 else "ERROR"),
            "edit_mode": edit_mode_name,
            "written_file": written_file,
            "lines_written": lines_written,
            "summary": short_summary,
            "saved_output_tokens": saved_out,
            "participation_level": cur_level,
            "effective_timeout_sec": eff_timeout,
        }
        if passed is not None:
            resp["verify_passed"] = passed
        if compact_verify_tail:
            resp["verify_tail"] = compact_verify_tail
        err_msg = write_error or ("verify_cmd failed" if passed is False else "")
        if err_msg:
            resp["error"] = err_msg
        if retries_used > 0:
            resp["retries_used"] = retries_used
        if not ok_flag and local_comp:
            resp["local_completion_tokens"] = local_comp
        if is_patch_mode:
            resp["hunks_applied"] = hunks_applied
            resp["lines_added"] = lines_added
            resp["lines_removed"] = lines_removed
        return _compact_json(resp)

    resp_full: Dict[str, Any] = {
        "ok": ok_flag,
        "job_id": job_id,
        "status": metrics.get("status", "DONE" if rc == 0 else "ERROR"),
        "edit_mode": edit_mode_name,
        "content": content,
        "metrics": metrics,
        "written_file": written_file,
        "verify_passed": passed,
        "error": write_error or (verify_tail if passed is False else ""),
        "saved_output_tokens": saved_out,
        "local_completion_tokens": local_comp,
        "participation_level": cur_level,
        "effective_timeout_sec": eff_timeout,
    }
    if is_patch_mode:
        resp_full["hunks_applied"] = hunks_applied
        resp_full["lines_added"] = lines_added
        resp_full["lines_removed"] = lines_removed
    return _compact_json(resp_full)


def _tool_local_digest(args: Dict[str, Any]) -> str:
    files = args.get("files") or []
    question = str(args.get("question") or "").strip()
    if not files:
        raise ValueError("files is required")
    if not question:
        raise ValueError("question is required")

    # MCP local_digest is read-only and supports cross-drive / multi-repo agents independently of desktop workspace_root.
    manifest_path, manifest_err = _create_context_manifest(files, configured_root="")
    if manifest_err:
        return json.dumps({"ok": False, "code": "ACCESS_DENIED", "error": manifest_err}, ensure_ascii=False)

    try:
        cfg = wb.load_backend_config(wb.default_backend_file(), args.get("backend"))
        if args.get("auto_start", True):
            ready, reason = ensure_backend_ready(cfg)
            if not ready:
                return json.dumps({"ok": False, "error": f"backend not ready: {reason}"}, ensure_ascii=False)

        eff_timeout = load_worker_timeout_sec()
        cmd_base = [
            sys.executable, "-X", "utf8", LOCAL_WORKER_PY,
            f"--caller={args.get('caller') or 'mcp'}",
            f"--title={args.get('title') or ''}",
            f"--reasoning-effort={args.get('reasoning_effort') or 'none'}",
            "--temperature=0.1",
            f"--max-tokens={_opt_int(args.get('max_tokens'), 2048)}",
            f"--timeout={eff_timeout}",
            "--stage=execute",
            f"--context-manifest={manifest_path}",
        ]
        if args.get("open_console", True) is False:
            cmd_base.append("--no-auto-open")
        if args.get("backend"):
            cmd_base.append(f"--backend={args['backend']}")

        inferred_proj = wb.infer_project_name(str(args.get("project") or ""), [str(f) for f in files])
        if inferred_proj:
            cmd_base.append(f"--project={inferred_proj}")
        if args.get("conversation_id"):
            cmd_base.append(f"--conversation-id={args['conversation_id']}")
        if args.get("conversation_title"):
            cmd_base.append(f"--conversation-title={args['conversation_title']}")

        digest_prompt = (
            "[DIGEST MODE: Answer concisely with exact file paths, symbol names, and 1-based line ranges; "
            "omit filler and do not paste long raw code blocks unless required.]\n" + question
        )
        t0 = time.monotonic()
        rc, content, stderr_text, metrics = _run_local_worker(cmd_base, digest_prompt, [], timeout_sec=eff_timeout)
        elapsed = round(time.monotonic() - t0, 2)

        if rc != 0:
            return _compact_json({
                "ok": False,
                "job_id": metrics.get("job_id", ""),
                "error": stderr_text[-1000:],
                "elapsed_sec": elapsed,
            })

        digest_resp: Dict[str, Any] = {
            "ok": True,
            "job_id": metrics.get("job_id", ""),
            "digest": content,
            "saved_input_tokens": int(metrics.get("prompt_tokens") or 0),
            "elapsed_sec": elapsed,
            "participation_level": load_participation_level(),
        }
        if str(metrics.get("finish_reason") or "").lower() == "length":
            digest_resp["truncated"] = True
        return _compact_json(digest_resp)
    finally:
        if manifest_path:
            try:
                os.remove(manifest_path)
            except OSError:
                pass


def _tool_record_worker_verify(args: Dict[str, Any]) -> str:
    job_id = str(args.get("job_id") or "").strip()
    result = str(args.get("result") or "").strip()
    if not job_id:
        raise ValueError("job_id is required")
    if result not in wb.VALID_VERIFY_RESULTS:
        raise ValueError(f"result must be one of {wb.VALID_VERIFY_RESULTS}")
    cfg = wb.load_backend_config(wb.default_backend_file(), args.get("backend"))
    live_dir = cfg.get("live_jobs_dir") or wb.default_live_dir()
    data = wb.record_verify(live_dir, job_id, result, str(args.get("note") or ""))
    return json.dumps({"job_id": data.get("job_id"), "verify": data.get("verify")}, ensure_ascii=False)


def _tool_local_worker_status(args: Dict[str, Any]) -> str:
    cfg = wb.load_backend_config(wb.default_backend_file(), args.get("backend"))
    live_dir = cfg.get("live_jobs_dir") or wb.default_live_dir()
    limit = _opt_int(args.get("limit"), 5)
    base_url = str(cfg.get("base_url") or "").rstrip("/")
    api_key = wb.load_api_key(cfg)
    engine = str(cfg.get("engine") or "")
    health = _probe_health(base_url, api_key=api_key, engine=engine) if base_url else None

    recent: List[Dict[str, Any]] = []
    if limit > 0:
        for job in wb.list_jobs(live_dir, limit):
            row: Dict[str, Any] = {}
            for k in ("job_id", "caller", "project", "title", "state", "status_badge", "updated_at"):
                v = job.get(k)
                if v not in (None, ""):
                    row[k] = v
            ver = job.get("verify")
            if isinstance(ver, dict) and ver.get("result"):
                row["verify"] = ver["result"]
            recent.append(row)
    out: Dict[str, Any] = {
        "backend": {k: cfg.get(k) for k in ("id", "display_name", "engine", "base_url", "model_alias")},
        "healthy": health is not None,
        "models": (health or {}).get("models", []),
        "recent_jobs": recent,
        "savings": summarize_token_savings(live_dir),
        "participation_level": load_participation_level(),
    }
    if args.get("scan_backends"):
        out["discovered_backends"] = bd.discover_local_backends(timeout=0.7)
    return _compact_json(out)


def _tool_manage_worktree(args: Dict[str, Any]) -> str:
    action = str(args.get("action") or "").strip()
    import worktree_mgr as wm

    if action == "create":
        result = wm.create_worktree(
            str(args.get("repo_dir") or "."),
            str(args.get("agent_name") or "agent"),
            str(args.get("task_slug") or "task"),
            str(args.get("base_ref") or "HEAD"),
            worktrees_root=None,
        )
    elif action == "list":
        result = wm.list_worktrees(str(args.get("repo_dir") or "."))
    elif action == "diff":
        wt_path = str(args.get("worktree_path") or "").strip()
        if not wt_path:
            raise ValueError("worktree_path is required")
        result = wm.diff_worktree(wt_path, args.get("base_ref") or None)
    elif action == "remove":
        wt_path = str(args.get("worktree_path") or "").strip()
        if not wt_path:
            raise ValueError("worktree_path is required")
        result = wm.remove_worktree(
            str(args.get("repo_dir") or "."),
            wt_path,
            force=bool(args.get("force", False)),
            delete_branch=bool(args.get("delete_branch", False)),
        )
    else:
        raise ValueError(f"unknown action: {action!r}")
    return json.dumps({"action": action, "result": result}, ensure_ascii=False, default=str)


def _get_prompt(name: str, arguments: Dict[str, Any]) -> dict:
    if name == "delegate_work_order":
        goal = str(arguments.get("goal") or "<目标>")
        target = str(arguments.get("target_file") or "")
        verify = str(arguments.get("verify_cmd") or "")
        text = (
            f"请调用 loomc.dispatch_local_worker 完成以下工作单：\n"
            f"- 目标：{goal}\n"
            f"- 输出文件：{target or '直接返回'}\n"
            f"- 自检命令：{verify or '按验收标准自检'}\n"
            f"- 要求：传 caller/project/title，新建文件用 write_to_file、修改大文件优先用 edit_file，配合 verify_cmd + auto_retry=1，完成后用 record_worker_verify 登记结果。"
        )
        return {"description": "派发本地 AI 工单", "messages": [{"role": "user", "content": {"type": "text", "text": text}}]}
    if name == "digest_large_files":
        files = str(arguments.get("files") or "")
        question = str(arguments.get("question") or "")
        text = (
            f"请先调用 loomc.local_digest 在本地预读这些文件，避免消耗云端输入 Token：\n"
            f"- 文件：{files}\n"
            f"- 问题：{question}"
        )
        return {"description": "本地预读大文件", "messages": [{"role": "user", "content": {"type": "text", "text": text}}]}
    raise ValueError(f"unknown prompt: {name!r}")


def _tool_loomc_guide(args: Dict[str, Any]) -> str:
    lvl = load_participation_level()
    pol = PARTICIPATION_POLICIES[lvl]
    cfg = wb.load_backend_config(wb.default_backend_file(), args.get("backend"))
    base_url = str(cfg.get("base_url") or "").rstrip("/")
    api_key = wb.load_api_key(cfg)
    engine = str(cfg.get("engine") or "")
    health = _probe_health(base_url, api_key=api_key, engine=engine) if base_url else None
    timeout_sec = load_worker_timeout_sec()
    return _compact_json({
        "participation_level": lvl,
        "participation_label": pol["label"],
        "policy_summary": pol["summary"],
        "worker_limits": {
            "timeout_sec": timeout_sec,
            "max_tokens": "unlimited",
            "default_reasoning_effort": load_worker_reasoning_effort(),
        },
        "delegate_to_loomc": pol["delegate_to_loomc"],
        "keep_on_cloud": pol["keep_on_cloud"],
        "anti_overhead_thresholds": {
            "direct_cloud_edit": "<30 lines",
            "dispatch_worker_min": "new/standalone/>50 lines",
            "local_digest_min": ">300 lines/logs (<200 direct)",
        },
        "best_practices": [
            "Pass dependent files via context_files (local KV cache, 0 cloud tok).",
            "Fan out independent tasks/digests in parallel.",
            "Pair edit_file (>=200 lines) or write_to_file (new) + verify_cmd + auto_retry=1.",
        ],
        "quick_recipes": {
            "write_code_or_tests": "dispatch_local_worker(task,write_to_file,verify_cmd,auto_retry=1,caller,project,title)",
            "patch_large_file": "dispatch_local_worker(task,edit_file,verify_cmd,auto_retry=1,caller,project,title)",
            "digest_large_file": "local_digest(files,question,caller,project,title)",
            "record_review": "record_worker_verify(job_id,result='pass'|'retry'|'fail',note)",
        },
        "backend": {
            "id": cfg.get("id"),
            "display_name": cfg.get("display_name"),
            "engine": engine,
            "healthy": health is not None,
        },
    })


TOOL_EXECUTORS: Dict[str, Callable[[Dict[str, Any]], str]] = {
    "loomc_guide": _tool_loomc_guide,
    "dispatch_local_worker": _tool_dispatch_local_worker,
    "local_digest": _tool_local_digest,
    "record_worker_verify": _tool_record_worker_verify,
    "local_worker_status": _tool_local_worker_status,
    "manage_worktree": _tool_manage_worktree,
}


def execute_tool(name: str, arguments: Optional[Dict[str, Any]] = None) -> str:
    fn = TOOL_EXECUTORS.get(name)
    if fn is None:
        raise ValueError(f"unknown tool: {name!r}")
    return fn(arguments or {})


def _error(code: int, message: str, req_id: Any = None) -> Dict[str, Any]:
    return {"jsonrpc": "2.0", "id": req_id, "error": {"code": code, "message": message}}


def _result(payload: Any, req_id: Any) -> Dict[str, Any]:
    return {"jsonrpc": "2.0", "id": req_id, "result": payload}


def handle_rpc_message(msg: dict, tool_executor: Optional[Callable] = None) -> Optional[dict]:
    if not isinstance(msg, dict):
        return _error(-32600, "Invalid Request")
    if "id" not in msg:
        return None

    method = msg.get("method")
    req_id = msg.get("id")
    params = msg.get("params") or {}
    if not isinstance(params, dict):
        params = {}

    if method == "initialize":
        return _result({
            "protocolVersion": params.get("protocolVersion") or DEFAULT_PROTOCOL,
            "capabilities": {"tools": {}, "prompts": {}},
            "serverInfo": SERVER_INFO,
            "instructions": build_mcp_instructions(),
        }, req_id)

    if method == "ping":
        return _result({}, req_id)

    if method == "tools/list":
        return _result({"tools": TOOLS}, req_id)

    if method == "prompts/list":
        return _result({"prompts": PROMPTS}, req_id)

    if method == "prompts/get":
        try:
            prompt_res = _get_prompt(str(params.get("name") or ""), params.get("arguments") or {})
            return _result(prompt_res, req_id)
        except Exception as exc:
            return _error(-32602, str(exc), req_id)

    if method == "tools/call":
        name = params.get("name")
        arguments = params.get("arguments") or {}
        executor = tool_executor or execute_tool
        try:
            text = executor(name, arguments)
            return _result({"content": [{"type": "text", "text": text}], "isError": False}, req_id)
        except Exception as exc:
            err_text = json.dumps({"ok": False, "error": f"{type(exc).__name__}: {exc}"}, ensure_ascii=False)
            return _result({"content": [{"type": "text", "text": err_text}], "isError": True}, req_id)

    return _error(-32601, f"Method not found: {method}", req_id)


def _log(text: str) -> None:
    print(text, file=sys.stderr, flush=True)


def main() -> int:
    _log(f"[loomc-mcp] v3.0 started pid={os.getpid()}")
    write_lock = threading.Lock()
    active_lock = threading.Lock()
    active_futures: Set[concurrent.futures.Future] = set()

    def _emit_rpc(payload: dict) -> None:
        line_out = json.dumps(payload, ensure_ascii=False) + "\n"
        with write_lock:
            sys.stdout.write(line_out)
            sys.stdout.flush()

    def _dispatch_async(msg: dict) -> None:
        try:
            resp = handle_rpc_message(msg)
        except Exception as exc:
            _log(f"[loomc-mcp] internal error: {exc}")
            resp = _error(-32603, f"Internal error: {exc}", msg.get("id") if isinstance(msg, dict) else None)
        if resp is not None:
            _emit_rpc(resp)

    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        for raw_line in sys.stdin:
            line = raw_line.strip()
            if not line:
                continue
            try:
                msg = json.loads(line)
            except ValueError as exc:
                _emit_rpc(_error(-32700, f"Parse error: {exc}"))
                continue

            if isinstance(msg, dict) and msg.get("method") == "tools/call":
                fut = pool.submit(_dispatch_async, msg)
                with active_lock:
                    active_futures.add(fut)
                def _cleanup(f: concurrent.futures.Future) -> None:
                    with active_lock:
                        active_futures.discard(f)
                fut.add_done_callback(_cleanup)
            else:
                _dispatch_async(msg)

        with active_lock:
            pending = list(active_futures)
        if pending:
            concurrent.futures.wait(pending)

    _log("[loomc-mcp] stdin closed, exiting")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
