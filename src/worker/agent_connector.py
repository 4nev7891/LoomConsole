# -*- coding: utf-8 -*-
"""agent_connector.py — Portable MCP auto-detection & safe config writer for LoomC (LoomConsole).

Supports 7 built-in Agent platforms + custom JSON/TOML configs.
Atomic writes with automatic .bak backups. Zero hardcoded personal paths.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path
from typing import List, Optional, Tuple

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import worker_bus as wb

MCP_SERVER_NAME = "loomc"
MCP_SCRIPT_PATH = os.path.join(_HERE, "local_worker_mcp.py")
PREFS_PATH = wb.default_prefs_path()

DEFAULT_PREFS = {
    "show_usage": True,
    "auto_open_on_dispatch": True,
    "onboarding_done": False,
    "participation_level": "balanced",
    "custom_agents": [],
}
SERVER_KEYS = ("loomc", "local_worker", "local-worker")

RULE_MARKER_START = "<!-- loomc:start -->"
RULE_MARKER_END = "<!-- loomc:end -->"

_LEVEL_RULE_LINES = {
    "light": "当前参与度：**轻量协助** — 仅当用户显式提到「调用 LoomC / 本地 AI」或需要预读大文件/生成独立样板与单测时派发给 `loomc`。",
    "balanced": "当前参与度：**均衡分工** — 遇到独立编码、单元测试、文档整理、重构或大文件/日志排查时优先派发给 `loomc`，云端专注架构决策与最终验收。",
    "heavy": "当前参与度：**深度主工** — 最大化节省云端 Token：除高层规划与最终审查外，几乎所有代码编写、单测、重构、文档及大文件预读均优先拆单派发给 `loomc`。",
}


def build_agent_rule_body(level: Optional[str] = None, prefs_path: Optional[str] = None) -> str:
    lvl = (level or "").strip().lower()
    if lvl not in _LEVEL_RULE_LINES:
        lvl = str(load_prefs(prefs_path).get("participation_level") or "balanced").strip().lower()
    if lvl not in _LEVEL_RULE_LINES:
        lvl = "balanced"
    return (
        "# LoomC 一句话调用规则\n"
        f"{_LEVEL_RULE_LINES[lvl]}\n"
        "当用户说「调用 LoomC / 用 LoomC / loomc / 本地 AI」时，直接调用 `loomc` MCP（不确定分工时先调 `loomc_guide`），不要自己写脚本绕过：\n"
        "- **写代码 / 写测试 / 改文档**：新建文件、独立模块/单测或 >50 行改动派 `dispatch_local_worker`（带 `write_to_file` + `verify_cmd` + `auto_retry=1`，大文件设 `max_tokens=8192` 或 `reasoning_effort=\"none\"`）；<30 行局部微调由云端直改避免反亏 Token。\n"
        "- **契约上下文与并行**：依赖现有类型/接口时必传 `context_files`（走本地 KV 缓存，0 云端 Token）防盲猜；多个独立子任务在同一轮并行派发。\n"
        "- **预读大文件 / 查日志**：>300 行大文件或长日志调用 `local_digest`（<200 行小文件直读）。\n"
        "- **实时可视化与验收**：保持 `open_console=true`，传 `caller` / `project` / `title` / `conversation_id`；复核后用 `record_worker_verify` 回写 `pass`/`retry`/`fail`（最多返工 2 次）。\n"
    )


AGENT_RULE_BODY = build_agent_rule_body("balanced")

AGENT_GUIDE_PROMPT = (
    "你已接入 LoomC（简称 loomc）本地 AI 控制台 MCP（loomc）。\n"
    "当用户提到调用 LoomC / loomc / 本地 AI，或遇到独立的代码编写、单元测试、文档整理、大文件/日志排查时，请优先通过 loomc MCP 派发：写代码用 dispatch_local_worker（配合 write_to_file + verify_cmd + auto_retry=1，较大文件建议 max_tokens=8192 或 reasoning_effort=\"none\"），读大文件用 local_digest，复核后用 record_worker_verify 回写结果。\n"
    "请保持 open_console=true 并传入 caller / project / title / conversation_id，这样 LoomC 会自动打开并实时展示本地 AI 的工作进程与验收时间线；你负责方案思考、任务拆解与最终复核，帮用户节省云端 Token。"
)

_BUILTIN = [
    ("antigravity", "Google Antigravity", "json", r".gemini\config\mcp_config.json", r".gemini\config"),
    ("codex", "OpenAI Codex CLI", "toml", r".codex\config.toml", r".codex"),
    ("claude-code", "Claude Code", "json", r".claude.json", r".claude"),
    ("cursor", "Cursor IDE", "json", r".cursor\mcp.json", r".cursor"),
    ("windsurf", "Windsurf IDE", "json", r".codeium\windsurf\mcp_config.json", r".codeium\windsurf"),
    ("dsh", "DeepSeek Harness", "json", r".dsh\mcp_config.json", r".dsh"),
    ("gemini-cli", "Gemini CLI", "json", r".gemini\settings.json", r".gemini"),
]


def detect_python_cmd() -> Tuple[str, List[str]]:
    """Detect a real working Python launcher, avoiding the WindowsApps store stub."""
    if sys.platform == "win32":
        py_exe = shutil.which("py")
        if py_exe:
            try:
                proc = subprocess.run([py_exe, "-3", "--version"], capture_output=True, timeout=5)
                if proc.returncode == 0:
                    return "py", ["-3", "-X", "utf8"]
            except Exception:
                pass
    exe = sys.executable or "python3"
    if "windowsapps" in exe.lower():
        fallback = shutil.which("python")
        if fallback and "windowsapps" not in fallback.lower():
            exe = fallback
    return exe, ["-X", "utf8"]


def _home(user_home: Optional[str]) -> Path:
    return Path(user_home or os.path.expanduser("~"))


def _p(*parts: str) -> str:
    return str(Path(*parts))


def mask_home(path: str) -> str:
    """Replace user's home directory prefix with ~ for cleaner, privacy-safe display."""
    if not path:
        return ""
    home = os.path.expanduser("~")
    if home and path.lower().startswith(home.lower()):
        return "~" + path[len(home):]
    return path


def get_builtin_agents(user_home: Optional[str] = None) -> List[dict]:
    home = _home(user_home)
    out = []
    for aid, name, fmt, cfg, det in _BUILTIN:
        cfg_path = _p(str(home), cfg)
        det_path = _p(str(home), det)
        # Fallback to legacy Antigravity path when ~/.gemini/config is absent
        if aid == "antigravity" and not Path(det_path).exists():
            legacy_det = _p(str(home), r".gemini\antigravity")
            if Path(legacy_det).exists():
                det_path = legacy_det
                cfg_path = _p(str(home), r".gemini\antigravity\mcp_config.json")
        out.append({
            "id": aid,
            "name": name,
            "format": fmt,
            "config_path": cfg_path,
            "detect_dir": det_path,
            "installed": False,
            "connected": False,
            "is_custom": False,
        })
    return out


def load_prefs(prefs_path: Optional[str] = None) -> dict:
    path = Path(prefs_path or wb.default_prefs_path())
    if not path.exists():
        return json.loads(json.dumps(DEFAULT_PREFS))
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        data = {}
    if not isinstance(data, dict):
        data = {}
    merged = dict(DEFAULT_PREFS)
    merged.update(data)
    if not isinstance(merged.get("custom_agents"), list):
        merged["custom_agents"] = []
    return merged


def save_prefs(prefs: dict, prefs_path: Optional[str] = None) -> None:
    wb.atomic_write_json(str(prefs_path or wb.default_prefs_path()), prefs)


def _slug(name: str) -> str:
    s = re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-")
    return s or "agent"


def add_custom_agent(
    name: str, config_path: str, fmt: str = "json", prefs_path: Optional[str] = None
) -> dict:
    if fmt not in ("json", "toml"):
        raise ValueError("format must be 'json' or 'toml'")
    if not name or not name.strip():
        raise ValueError("name is required")
    if not config_path or not config_path.strip():
        raise ValueError("config_path is required")
    prefs = load_prefs(prefs_path)
    agents: List[dict] = prefs["custom_agents"]
    base = _slug(name)
    aid, n = base, 2
    while any(a.get("id") == aid for a in agents):
        aid = f"{base}-{n}"
        n += 1
    expanded = os.path.expanduser(config_path.strip())
    agent = {
        "id": aid,
        "name": name.strip(),
        "format": fmt,
        "config_path": expanded,
        "detect_dir": str(Path(expanded).parent),
        "installed": True,
        "connected": False,
        "is_custom": True,
    }
    agents.append(agent)
    save_prefs(prefs, prefs_path)
    return agent


def remove_custom_agent(agent_id: str, prefs_path: Optional[str] = None) -> bool:
    prefs = load_prefs(prefs_path)
    agents: List[dict] = prefs["custom_agents"]
    keep = [a for a in agents if a.get("id") != agent_id]
    if len(keep) == len(agents):
        return False
    prefs["custom_agents"] = keep
    save_prefs(prefs, prefs_path)
    return True


def _read_json(path: Path) -> dict:
    if not path.exists():
        return {}
    raw = path.read_text(encoding="utf-8-sig")
    if not raw.strip():
        return {}
    try:
        data = json.loads(raw)
    except ValueError as exc:
        raise ValueError(f"invalid JSON in {path}") from exc
    return data if isinstance(data, dict) else {}


def _is_server_key(key: str) -> bool:
    return key.strip().lower().replace("-", "_") in ("loomc", "local_worker")


def _json_connected(data: dict) -> bool:
    servers = data.get("mcpServers") or data.get("mcp_servers") or {}
    return isinstance(servers, dict) and any(_is_server_key(k) for k in servers)


def _toml_section_re(name: str) -> re.Pattern:
    return re.compile(r"^\[mcp_servers\." + re.escape(name) + r"\]\s*$", re.MULTILINE)


def _toml_connected(text: str) -> bool:
    return any(_toml_section_re(k).search(text) for k in SERVER_KEYS)


def _atomic_write_text(path: Path, content: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(f"{path.name}.tmp.{os.getpid()}")
    try:
        tmp.write_text(content, encoding="utf-8")
        os.replace(tmp, path)
    except BaseException:
        try:
            if tmp.exists():
                tmp.unlink()
        except OSError:
            pass
        raise


def scan_agents(user_home: Optional[str] = None, prefs_path: Optional[str] = None) -> List[dict]:
    agents = get_builtin_agents(user_home)
    for a in load_prefs(prefs_path).get("custom_agents", []):
        if isinstance(a, dict) and a.get("id"):
            agents.append({
                "id": a["id"],
                "name": a.get("name", a["id"]),
                "format": a.get("format", "json"),
                "config_path": a.get("config_path", ""),
                "detect_dir": a.get("detect_dir", ""),
                "installed": True,
                "connected": False,
                "is_custom": True,
            })
    for a in agents:
        cfg = Path(a["config_path"]) if a["config_path"] else None
        det = Path(a["detect_dir"]) if a["detect_dir"] else None
        a["installed"] = bool(a["is_custom"]) or (
            (det is not None and det.exists()) or (cfg is not None and cfg.exists())
        )
        a["display_path"] = mask_home(a["config_path"])
        a["connected"] = False
        if not a["installed"] or cfg is None or not cfg.exists():
            continue
        try:
            if a["format"] == "toml":
                a["connected"] = _toml_connected(cfg.read_text(encoding="utf-8", errors="replace"))
            else:
                a["connected"] = _json_connected(_read_json(cfg))
        except (OSError, ValueError):
            a["connected"] = False
    return agents


def _backup(config_path: str) -> Optional[str]:
    src = Path(config_path)
    if not src.exists():
        return None
    bak = Path(str(src) + ".bak")
    bak.write_bytes(src.read_bytes())
    return str(bak)


def _toml_block(mcp_script: str, py_cmd: Optional[str] = None, py_args: Optional[List[str]] = None) -> str:
    if py_cmd is None or py_args is None:
        py_cmd, py_args = detect_python_cmd()
    esc_cmd = py_cmd.replace("\\", "\\\\")
    all_args = list(py_args) + [mcp_script]
    args_str = ", ".join('"' + a.replace("\\", "\\\\") + '"' for a in all_args)
    return (
        f"\n[mcp_servers.{MCP_SERVER_NAME}]\n"
        f'command = "{esc_cmd}"\n'
        f"args = [{args_str}]\n"
    )


def install_agent(
    config_path: str,
    fmt: str,
    mcp_script: str = MCP_SCRIPT_PATH,
    py_cmd: Optional[str] = None,
    py_args: Optional[List[str]] = None,
) -> dict:
    if fmt not in ("json", "toml"):
        return {"ok": False, "error": "format must be 'json' or 'toml'"}
    if py_cmd is None or py_args is None:
        py_cmd, py_args = detect_python_cmd()
    path = Path(os.path.expanduser(config_path))
    try:
        path.parent.mkdir(parents=True, exist_ok=True)
        backup_path = _backup(str(path))
        if fmt == "json":
            data = _read_json(path)
            for root in ("mcpServers", "mcp_servers"):
                existing = data.get(root)
                if isinstance(existing, dict):
                    for key in [k for k in list(existing.keys()) if _is_server_key(k)]:
                        existing.pop(key, None)
            servers = data.get("mcpServers")
            if not isinstance(servers, dict):
                servers = {}
            data["mcpServers"] = servers
            servers[MCP_SERVER_NAME] = {"command": py_cmd, "args": list(py_args) + [mcp_script]}
            wb.atomic_write_json(str(path), data)
        else:
            text = path.read_text(encoding="utf-8") if path.exists() else ""
            block = _toml_block(mcp_script, py_cmd, py_args)
            for key in SERVER_KEYS:
                pat = _toml_section_re(key)
                while True:
                    m = pat.search(text)
                    if not m:
                        break
                    start = m.start()
                    nxt = text.find("\n[", m.end())
                    end = len(text) if nxt == -1 else nxt + 1
                    text = text[:start] + text[end:]
            text = text.rstrip("\n")
            text = (text + "\n" if text else "") + block
            _atomic_write_text(path, text)
        return {"ok": True, "config_path": str(path), "backup_path": backup_path}
    except (OSError, ValueError) as exc:
        return {"ok": False, "error": str(exc), "config_path": str(path)}


def uninstall_agent(config_path: str, fmt: str) -> dict:
    if fmt not in ("json", "toml"):
        return {"ok": False, "error": "format must be 'json' or 'toml'"}
    path = Path(os.path.expanduser(config_path))
    if not path.exists():
        return {"ok": False, "error": f"config not found: {path}", "config_path": str(path)}
    try:
        backup_path = _backup(str(path))
        if fmt == "json":
            data = _read_json(path)
            removed = False
            for root in ("mcpServers", "mcp_servers"):
                servers = data.get(root)
                if isinstance(servers, dict):
                    for key in [k for k in servers if _is_server_key(k)]:
                        servers.pop(key, None)
                        removed = True
            wb.atomic_write_json(str(path), data)
        else:
            text = path.read_text(encoding="utf-8")
            removed = False
            for key in SERVER_KEYS:
                pat = _toml_section_re(key)
                m = pat.search(text)
                if not m:
                    continue
                start = m.start()
                nxt = text.find("\n[", m.end())
                end = len(text) if nxt == -1 else nxt + 1
                text = text[:start] + text[end:]
                removed = True
            _atomic_write_text(path, text)
        return {"ok": True, "removed": removed, "config_path": str(path), "backup_path": backup_path}
    except (OSError, ValueError) as exc:
        return {"ok": False, "error": str(exc), "config_path": str(path)}


_MANAGED_RULE_FILES = {
    "codex": r".codex\AGENTS.md",
    "claude-code": r".claude\CLAUDE.md",
    "gemini-cli": r".gemini\GEMINI.md",
}


def _managed_block(body: Optional[str] = None) -> str:
    txt = (body if body is not None else build_agent_rule_body()).rstrip()
    return f"{RULE_MARKER_START}\n{txt}\n{RULE_MARKER_END}\n"


def _rule_block_re() -> re.Pattern:
    return re.compile(
        re.escape(RULE_MARKER_START) + r".*?" + re.escape(RULE_MARKER_END) + r"\r?\n?",
        re.DOTALL,
    )


def install_agent_rule(
    agent_id: str,
    user_home: Optional[str] = None,
    level: Optional[str] = None,
    prefs_path: Optional[str] = None,
) -> dict:
    """Install a lightweight global routing rule so one sentence invokes LoomC."""
    home = _home(user_home)
    body = build_agent_rule_body(level=level, prefs_path=prefs_path)
    try:
        if agent_id == "antigravity":
            plugin_dir = home / ".gemini" / "config" / "plugins" / "loomc-router"
            rules_dir = plugin_dir / "rules"
            rules_dir.mkdir(parents=True, exist_ok=True)
            manifest = {
                "name": "loomc-router",
                "version": "1.0.0",
                "description": "One-sentence LoomC MCP routing rule for Antigravity.",
            }
            wb.atomic_write_json(str(plugin_dir / "plugin.json"), manifest)
            rule_path = rules_dir / "AGENTS.md"
            _atomic_write_text(rule_path, body)
            return {"ok": True, "rule_path": str(rule_path)}

        rel = _MANAGED_RULE_FILES.get(agent_id)
        if not rel:
            return {"ok": True, "skipped": True}

        rule_path = home / rel
        rule_path.parent.mkdir(parents=True, exist_ok=True)
        existing = rule_path.read_text(encoding="utf-8-sig") if rule_path.exists() else ""
        if rule_path.exists():
            _backup(str(rule_path))
        block = _managed_block(body)
        pat = _rule_block_re()
        if pat.search(existing):
            updated = pat.sub(block, existing, count=1)
        else:
            sep = "" if (not existing or existing.endswith("\n\n")) else ("\n" if existing.endswith("\n") else "\n\n")
            updated = existing + sep + block
        _atomic_write_text(rule_path, updated)
        return {"ok": True, "rule_path": str(rule_path)}
    except (OSError, ValueError) as exc:
        return {"ok": False, "error": str(exc)}


def uninstall_agent_rule(agent_id: str, user_home: Optional[str] = None) -> dict:
    """Remove only the LoomC-managed global routing rule without touching user text."""
    home = _home(user_home)
    try:
        if agent_id == "antigravity":
            plugin_dir = home / ".gemini" / "config" / "plugins" / "loomc-router"
            if plugin_dir.exists():
                shutil.rmtree(plugin_dir)
                return {"ok": True, "removed": True, "rule_path": str(plugin_dir)}
            return {"ok": True, "removed": False}

        rel = _MANAGED_RULE_FILES.get(agent_id)
        if not rel:
            return {"ok": True, "skipped": True}

        rule_path = home / rel
        if not rule_path.exists():
            return {"ok": True, "removed": False}
        existing = rule_path.read_text(encoding="utf-8-sig")
        pat = _rule_block_re()
        if not pat.search(existing):
            return {"ok": True, "removed": False}
        _backup(str(rule_path))
        cleaned = pat.sub("", existing).strip()
        if not cleaned:
            rule_path.unlink()
        else:
            _atomic_write_text(rule_path, cleaned + "\n")
        return {"ok": True, "removed": True, "rule_path": str(rule_path)}
    except (OSError, ValueError) as exc:
        return {"ok": False, "error": str(exc)}


def get_snippet(fmt: str = "json", mcp_script: str = MCP_SCRIPT_PATH) -> str:
    py_cmd, py_args = detect_python_cmd()
    if fmt == "toml":
        return _toml_block(mcp_script, py_cmd, py_args).strip("\n")
    return json.dumps({
        "mcpServers": {
            MCP_SERVER_NAME: {
                "command": py_cmd,
                "args": list(py_args) + [mcp_script],
            }
        }
    }, ensure_ascii=False, indent=2)


def _emit(payload: object) -> None:
    sys.stdout.write(json.dumps(payload, ensure_ascii=False, indent=2) + "\n")


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(prog="agent_connector", description="LoomC MCP connector")
    sub = parser.add_subparsers(dest="cmd", required=True)
    sub.add_parser("scan")
    sub.add_parser("prompt")
    sub.add_parser("sync-rules")
    p_inst = sub.add_parser("install")
    p_inst.add_argument("--id")
    p_inst.add_argument("--all-installed", action="store_true")
    p_un = sub.add_parser("uninstall")
    p_un.add_argument("--id")
    p_add = sub.add_parser("add-custom")
    p_add.add_argument("--name", required=True)
    p_add.add_argument("--path", required=True)
    p_add.add_argument("--format", default="json", choices=["json", "toml"])
    p_sn = sub.add_parser("snippet")
    p_sn.add_argument("--format", default="json", choices=["json", "toml"])
    args = parser.parse_args(argv)

    try:
        if args.cmd == "scan":
            _emit({"ok": True, "agents": scan_agents()})
            return 0
        if args.cmd == "prompt":
            _emit({"ok": True, "prompt": AGENT_GUIDE_PROMPT})
            return 0
        if args.cmd == "sync-rules":
            synced = []
            for a in scan_agents():
                if a.get("connected") and not a.get("is_custom"):
                    r = install_agent_rule(a["id"])
                    if not r.get("skipped"):
                        synced.append({"id": a["id"], "result": r})
            _emit({"ok": True, "synced": synced})
            return 0
        if args.cmd == "snippet":
            _emit({"ok": True, "format": args.format, "snippet": get_snippet(args.format)})
            return 0
        if args.cmd == "add-custom":
            agent = add_custom_agent(args.name, args.path, args.format)
            _emit({"ok": True, "agent": agent})
            return 0
        if args.cmd == "install":
            agents = scan_agents()
            if args.all_installed:
                targets = [a for a in agents if a["installed"]]
            elif args.id:
                targets = [a for a in agents if a["id"] == args.id]
                if not targets:
                    _emit({"ok": False, "error": f"unknown agent id: {args.id}"})
                    return 2
            else:
                _emit({"ok": False, "error": "use --id <id> or --all-installed"})
                return 2
            results = []
            for a in targets:
                res = install_agent(a["config_path"], a["format"])
                if res.get("ok") and not a.get("is_custom"):
                    res["rule"] = install_agent_rule(a["id"])
                results.append(res)
            _emit({"ok": all(r["ok"] for r in results), "results": results})
            return 0 if all(r["ok"] for r in results) else 1
        if args.cmd == "uninstall":
            if not args.id:
                _emit({"ok": False, "error": "--id is required"})
                return 2
            match = next((a for a in scan_agents() if a["id"] == args.id), None)
            if match is None:
                _emit({"ok": False, "error": f"unknown agent id: {args.id}"})
                return 2
            result = uninstall_agent(match["config_path"], match["format"])
            if result.get("ok") and not match.get("is_custom"):
                result["rule"] = uninstall_agent_rule(match["id"])
            if result.get("ok") and match.get("is_custom"):
                result["custom_removed"] = remove_custom_agent(match["id"])
            _emit(result)
            return 0 if result.get("ok") else 1
    except (OSError, ValueError) as exc:
        _emit({"ok": False, "error": str(exc)})
        return 1
    return 2


if __name__ == "__main__":
    raise SystemExit(main())
