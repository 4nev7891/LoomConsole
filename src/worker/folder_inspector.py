# -*- coding: utf-8 -*-
"""folder_inspector.py — Zero-disk-scan single-folder local AI engine & port inspector.

Inspects ONLY the user-specified directory (max depth 3, skips VCS/venv/node_modules).
Works even when the engine is stopped AND configured on a non-default port by statically
parsing JSON/YAML/TOML/.env configs and launch scripts (.cmd/.bat/.ps1/.sh).
Pure Python 3.10+ standard library. Zero hardcoded personal paths.
"""

from __future__ import annotations

import json
import os
import re
import sys
from typing import Any, Dict, List, Optional, Tuple

_SKIP_DIRS = frozenset({
    ".git", ".svn", ".hg", "node_modules", "__pycache__",
    ".venv", "venv", "env", ".mypy_cache", ".pytest_cache",
})

_DEFAULT_PORTS = {
    "basalt": 8001,
    "ollama": 11434,
    "lmstudio": 1234,
    "jan": 1337,
    "llama.cpp": 8080,
    "openai": 8000,
}

_ENGINE_LABELS = {
    "basalt": "Basalt",
    "ollama": "Ollama",
    "lmstudio": "LM Studio",
    "jan": "Jan",
    "llama.cpp": "llama.cpp",
    "openai": "Local AI",
}

_CONFIG_JSON_NAMES = frozenset({
    "basalt_config.json", "config.json", "settings.json",
    "server.json", "server-config.json", "api-server.json",
})

_PORT_JSON_KEYS = ("port", "listen_port", "server_port", "api_port", "http_port")
_HOST_JSON_KEYS = ("host", "listen", "url", "base_url", "endpoint", "bind")

_SCRIPT_PORT_PATTERNS = (
    re.compile(r"--port(?:=|\s+)(\d{2,5})\b", re.IGNORECASE),
    re.compile(r"(?:^|\s)-p\s+(\d{2,5})\b"),
    re.compile(r"OLLAMA_HOST\s*=\s*[\"']?[^ \r\n\"']*:(\d{2,5})\b", re.IGNORECASE),
    re.compile(r"(?:127\.0\.0\.1|localhost|0\.0\.0\.0):(\d{2,5})\b", re.IGNORECASE),
)

_TEXT_CFG_PORT_PATTERNS = (
    re.compile(r"(?im)^\s*(?:listen_|server_|api_|http_)?port\s*[:=]\s*[\"']?(\d{2,5})[\"']?\b"),
    re.compile(r"(?im)^\s*OLLAMA_HOST\s*=\s*[\"']?[^ \r\n\"']*:(\d{2,5})\b"),
    re.compile(r"(?im)^\s*(?:BASE_URL|HOST|LISTEN)\s*[:=]\s*[\"']?[^ \r\n\"']*:(\d{2,5})\b"),
)


def _valid_port(val: Any) -> Optional[int]:
    try:
        p = int(str(val).strip())
        if 1 <= p <= 65535:
            return p
    except (TypeError, ValueError):
        pass
    return None


def _slug(text: str) -> str:
    s = re.sub(r"[^a-z0-9]+", "-", (text or "").lower()).strip("-")
    return s[:28] or "local"


def _read_text_limited(path: str, max_bytes: int = 65536) -> str:
    try:
        with open(path, "rb") as fh:
            raw = fh.read(max_bytes)
        try:
            return raw.decode("utf-8-sig")
        except UnicodeDecodeError:
            return raw.decode("gb18030", errors="replace")
    except OSError:
        return ""


def _is_reparse_or_link(path: str) -> bool:
    if os.path.islink(path):
        return True
    isj = getattr(os.path, "isjunction", None)
    if callable(isj):
        try:
            if isj(path):
                return True
        except OSError:
            pass
    if sys.platform == "win32":
        try:
            import ctypes
            attrs = ctypes.windll.kernel32.GetFileAttributesW(str(path))
            if attrs != 0xFFFFFFFF and (attrs & 0x0400):
                return True
        except Exception:
            pass
    return False


def _has_unsafe_cmd_chars(path: str) -> bool:
    if not path:
        return False
    return any(ord(ch) < 0x20 or ch in ('"', '&', '|', '^', '%', '<', '>') for ch in path)


def _quote_safe_cmd_path(path: str) -> str:
    if not path or _has_unsafe_cmd_chars(path):
        return ""
    if " " in path:
        return f'"{path}"'
    return path


def _walk_limited(root: str, max_depth: int = 3, max_files: int = 2000) -> List[Tuple[str, str]]:
    """Return list of (abs_path, lower_filename) within max_depth of root (skipping symlinks/junctions)."""
    hits: List[Tuple[str, str]] = []
    root_abs = os.path.abspath(root)
    base_sep = root_abs.rstrip("\\/").count(os.sep)

    for cur_dir, dirs, files in os.walk(root_abs, followlinks=False):
        depth = cur_dir.rstrip("\\/").count(os.sep) - base_sep
        if depth >= max_depth:
            dirs[:] = []
        else:
            dirs[:] = [
                d for d in dirs
                if d.lower() not in _SKIP_DIRS and not _is_reparse_or_link(os.path.join(cur_dir, d))
            ]
        for fname in files:
            fpath = os.path.join(cur_dir, fname)
            if _is_reparse_or_link(fpath):
                continue
            hits.append((fpath, fname.lower()))
            if len(hits) >= max_files:
                return hits
    return hits


def _extract_port_from_json_obj(obj: Any) -> Tuple[Optional[int], str]:
    """Recursively search JSON object for a port and optional model/alias."""
    found_port: Optional[int] = None
    found_model: str = ""

    def _visit(node: Any, depth: int = 0) -> None:
        nonlocal found_port, found_model
        if depth > 4:
            return
        if isinstance(node, dict):
            for k, v in node.items():
                kl = str(k).lower()
                if found_port is None and kl in _PORT_JSON_KEYS:
                    p = _valid_port(v)
                    if p is not None:
                        found_port = p
                if found_port is None and kl in _HOST_JSON_KEYS and isinstance(v, str):
                    m = re.search(r":(\d{2,5})\b", v)
                    if m:
                        p = _valid_port(m.group(1))
                        if p is not None:
                            found_port = p
                if not found_model and kl in ("model_alias", "alias") and isinstance(v, str) and v.strip():
                    found_model = v.strip()
                if isinstance(v, (dict, list)):
                    _visit(v, depth + 1)
        elif isinstance(node, list):
            for item in node[:12]:
                _visit(item, depth + 1)

    _visit(obj)
    return found_port, found_model


def _extract_port_from_configs(files: List[Tuple[str, str]], preferred_cfg: str = "") -> Tuple[Optional[int], str]:
    json_candidates: List[str] = []
    text_candidates: List[str] = []

    if preferred_cfg and os.path.isfile(preferred_cfg):
        json_candidates.append(preferred_cfg)

    for path, lname in files:
        if path == preferred_cfg:
            continue
        if lname in _CONFIG_JSON_NAMES:
            json_candidates.append(path)
        elif lname == ".env" or lname.endswith((".yml", ".yaml", ".toml")):
            text_candidates.append(path)

    best_model = ""
    for jp in json_candidates:
        txt = _read_text_limited(jp)
        if not txt.strip():
            continue
        try:
            data = json.loads(txt)
        except ValueError:
            continue
        p, m = _extract_port_from_json_obj(data)
        if m and not best_model:
            best_model = m
        if p is not None:
            return p, best_model

    for tp in text_candidates:
        txt = _read_text_limited(tp)
        for pat in _TEXT_CFG_PORT_PATTERNS:
            m = pat.search(txt)
            if m:
                p = _valid_port(m.group(1))
                if p is not None:
                    return p, best_model

    return None, best_model


def _extract_port_from_scripts(files: List[Tuple[str, str]], preferred_script: str = "") -> Optional[int]:
    ordered: List[str] = []
    if preferred_script and os.path.isfile(preferred_script):
        ordered.append(preferred_script)
    for path, lname in files:
        if path == preferred_script:
            continue
        if lname.endswith((".cmd", ".bat", ".ps1", ".sh")):
            ordered.append(path)

    for sp in ordered:
        txt = _read_text_limited(sp)
        for pat in _SCRIPT_PORT_PATTERNS:
            m = pat.search(txt)
            if m:
                p = _valid_port(m.group(1))
                if p is not None:
                    return p
    return None


def _pick_first(files: List[Tuple[str, str]], pred) -> str:
    matches = [p for p, ln in files if pred(ln)]
    if not matches:
        return ""
    matches.sort(key=lambda p: (p.count(os.sep), len(p)))
    return matches[0]


def inspect_backend_folder(folder_path: str) -> Dict[str, Any]:
    """Inspect ONLY the given folder (max depth 3) to identify local AI engine & port."""
    norm = os.path.abspath(os.path.expanduser(str(folder_path or "").strip()))
    if not norm or not os.path.isdir(norm):
        raise FileNotFoundError(f"folder not found: {folder_path}")

    files = _walk_limited(norm, max_depth=3)
    folder_name = os.path.basename(norm.rstrip("\\/")) or "local"

    start_basalt = _pick_first(files, lambda ln: ln == "start_basalt.cmd")
    stop_basalt = _pick_first(files, lambda ln: ln == "stop_basalt.cmd")
    basalt_exe = _pick_first(files, lambda ln: ln == "basalt.exe")
    basalt_cfg = _pick_first(files, lambda ln: ln == "basalt_config.json")
    api_key_txt = _pick_first(files, lambda ln: ln == "api_key.txt")

    ollama_exe = _pick_first(files, lambda ln: ln in ("ollama.exe", "ollama app.exe"))
    lms_exe = _pick_first(files, lambda ln: ln == "lms.exe")
    lmstudio_exe = _pick_first(files, lambda ln: ln == "lm studio.exe")
    jan_exe = _pick_first(files, lambda ln: ln == "jan.exe")
    llama_srv = _pick_first(files, lambda ln: ln == "llama-server.exe")
    first_gguf = _pick_first(files, lambda ln: ln.endswith(".gguf"))

    generic_start = _pick_first(
        files,
        lambda ln: ln.startswith("start") and ln.endswith((".cmd", ".bat", ".ps1")),
    )
    generic_stop = _pick_first(
        files,
        lambda ln: ln.startswith("stop") and ln.endswith((".cmd", ".bat", ".ps1")),
    )

    engine = ""
    start_cmd = ""
    stop_cmd = ""
    config_path = ""
    api_key_file = api_key_txt
    supports_reasoning = False
    preferred_script = ""

    if start_basalt or basalt_exe or basalt_cfg:
        engine = "basalt"
        supports_reasoning = True
        config_path = basalt_cfg
        stop_cmd = _quote_safe_cmd_path(stop_basalt or generic_stop)
        if start_basalt:
            start_cmd = _quote_safe_cmd_path(start_basalt)
            preferred_script = start_basalt
        elif basalt_exe and basalt_cfg:
            if not (_has_unsafe_cmd_chars(basalt_exe) or _has_unsafe_cmd_chars(basalt_cfg) or _has_unsafe_cmd_chars(api_key_txt)):
                key_part = f' --api-key-file "{api_key_txt}"' if api_key_txt else ""
                start_cmd = f'"{basalt_exe}" serve --config "{basalt_cfg}"{key_part}'
        elif basalt_exe:
            if not _has_unsafe_cmd_chars(basalt_exe):
                start_cmd = f'"{basalt_exe}" serve'
    elif ollama_exe:
        engine = "ollama"
        if not _has_unsafe_cmd_chars(ollama_exe):
            if os.path.basename(ollama_exe).lower() == "ollama.exe":
                start_cmd = f'"{ollama_exe}" serve'
            else:
                start_cmd = f'"{ollama_exe}"'
        preferred_script = generic_start
    elif lms_exe or lmstudio_exe:
        engine = "lmstudio"
        chosen = lms_exe or lmstudio_exe
        if not _has_unsafe_cmd_chars(chosen):
            start_cmd = f'"{lms_exe}" server start' if lms_exe else f'"{lmstudio_exe}"'
        preferred_script = generic_start
    elif jan_exe:
        engine = "jan"
        if not _has_unsafe_cmd_chars(jan_exe):
            start_cmd = f'"{jan_exe}"'
        preferred_script = generic_start
    elif llama_srv:
        engine = "llama.cpp"
        stop_cmd = _quote_safe_cmd_path(generic_stop)
        if generic_start:
            start_cmd = _quote_safe_cmd_path(generic_start)
            preferred_script = generic_start
    elif generic_start:
        engine = "openai"
        start_cmd = _quote_safe_cmd_path(generic_start)
        stop_cmd = _quote_safe_cmd_path(generic_stop)
        preferred_script = generic_start
    else:
        return {
            "found": False,
            "id": "",
            "display_name": "",
            "engine": "",
            "base_url": "",
            "port": 0,
            "port_source": "default",
            "model_alias": "auto",
            "start_cmd": "",
            "stop_cmd": "",
            "config_path": "",
            "api_key_file": "",
            "supports_reasoning_effort": False,
            "folder_path": norm,
            "summary": "该文件夹内未识别到已知本地 AI 引擎或启动脚本（支持 Basalt / Ollama / LM Studio / Jan / llama.cpp / start*.cmd）",
        }

    cfg_port, cfg_model = _extract_port_from_configs(files, preferred_cfg=config_path)
    if cfg_port is not None:
        port = cfg_port
        port_source = "config"
    else:
        scr_port = _extract_port_from_scripts(files, preferred_script=preferred_script)
        if scr_port is not None:
            port = scr_port
            port_source = "script"
        else:
            port = _DEFAULT_PORTS.get(engine, 8000)
            port_source = "default"

    if engine == "llama.cpp" and not start_cmd:
        if first_gguf:
            start_cmd = f'"{llama_srv}" -m "{first_gguf}" --port {port}'
        else:
            start_cmd = f'"{llama_srv}" --port {port}'

    base_url = f"http://127.0.0.1:{port}"
    eng_label = _ENGINE_LABELS.get(engine, engine)
    display_name = eng_label if folder_name.lower() == engine.lower() else f"{eng_label} ({folder_name})"
    s_eng = _slug(engine)
    s_dir = _slug(folder_name)
    bid = s_eng if s_eng == s_dir else f"{s_eng}-{s_dir}"

    src_zh = {"config": "来自配置", "script": "来自脚本", "default": "默认端口"}[port_source]
    extra = "，含启动命令" if start_cmd else ""
    summary = f"已识别 {eng_label}（端口 {port} · {src_zh}{extra}）"

    return {
        "found": True,
        "id": bid,
        "display_name": display_name,
        "engine": engine,
        "base_url": base_url,
        "port": port,
        "port_source": port_source,
        "model_alias": cfg_model or "auto",
        "start_cmd": start_cmd,
        "stop_cmd": stop_cmd,
        "config_path": config_path,
        "api_key_file": api_key_file,
        "supports_reasoning_effort": supports_reasoning,
        "folder_path": norm,
        "summary": summary,
    }


__all__ = ["inspect_backend_folder"]
