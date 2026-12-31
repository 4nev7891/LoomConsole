# -*- coding: utf-8 -*-
"""backend_discovery.py — Plug-and-play local AI engine discovery & backend registry CLI.

Probes Ollama, LM Studio, Basalt, llama.cpp, vLLM/SGLang, Jan, TabbyAPI concurrently
using only Python 3.10+ standard library (proxy-bypassed).
"""

from __future__ import annotations

import argparse
import concurrent.futures
import json
import os
import shutil
import sys
import urllib.error
import urllib.request
from typing import Any, Dict, List, Optional, Tuple
from urllib.parse import urlparse

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import folder_inspector as fi
import worker_bus as wb

KNOWN_ENDPOINTS: List[Tuple[str, str, str, str]] = [
    ("ollama", "Ollama", "ollama", "http://127.0.0.1:11434"),
    ("lmstudio", "LM Studio", "lmstudio", "http://127.0.0.1:1234"),
    ("basalt", "Basalt / Local 8001", "basalt", "http://127.0.0.1:8001"),
    ("llamacpp", "llama.cpp Server", "llama.cpp", "http://127.0.0.1:8080"),
    ("vllm", "vLLM / SGLang", "vllm", "http://127.0.0.1:8000"),
    ("jan", "Jan Local Server", "jan", "http://127.0.0.1:1337"),
    ("tabby", "TabbyAPI", "tabby", "http://127.0.0.1:5000"),
]


def _normalize_base_url(raw_url: str) -> str:
    clean = (raw_url or "").strip().rstrip("/")
    if clean.endswith("/v1/chat/completions"):
        clean = clean[: -len("/v1/chat/completions")].rstrip("/")
    if clean.endswith("/v1"):
        clean = clean[:-3].rstrip("/")
    return clean


class _NoRedirectHandler(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise urllib.error.HTTPError(
            req.full_url, code, f"Redirect blocked ({code})", headers, fp
        )


def _validate_http_url(url: str) -> str:
    clean = _normalize_base_url(url)
    parsed = urlparse(clean)
    if parsed.scheme not in ("http", "https") or not parsed.netloc:
        raise ValueError(f"invalid http(s) base_url: {url!r}")
    try:
        _ = parsed.port
    except ValueError as exc:
        raise ValueError(f"invalid port in base_url {url!r}: {exc}") from exc
    return clean


def _redact_profile(profile: dict) -> dict:
    out = dict(profile)
    if out.get("api_key"):
        out["api_key"] = "***"
    return out


def _http_get(
    url: str, api_key: str = "", timeout: float = 1.2
) -> Tuple[Optional[int], str]:
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), _NoRedirectHandler())
    headers = {"Accept": "application/json"}
    if api_key:
        headers["Authorization"] = f"Bearer {api_key}"
    req = urllib.request.Request(url, headers=headers, method="GET")
    try:
        with opener.open(req, timeout=timeout) as resp:
            status = getattr(resp, "status", 200)
            body = resp.read(1024 * 1024).decode("utf-8", errors="replace")
            return status, body
    except urllib.error.HTTPError as exc:
        code = exc.code
        try:
            exc.close()
        except Exception:
            pass
        return code, ""
    except Exception:
        return None, ""


def _parse_models_json(body: str) -> List[str]:
    if not body:
        return []
    try:
        data = json.loads(body)
    except ValueError:
        return []
    models: List[str] = []
    if isinstance(data, dict):
        items = data.get("data")
        if isinstance(items, list):
            for it in items:
                if isinstance(it, dict) and it.get("id"):
                    models.append(str(it["id"]))
                elif isinstance(it, str):
                    models.append(it)
        if not models and isinstance(data.get("models"), list):
            for it in data["models"]:
                if isinstance(it, dict):
                    mid = it.get("name") or it.get("model") or it.get("id")
                    if mid:
                        models.append(str(mid))
                elif isinstance(it, str):
                    models.append(it)
    return models


def probe_backend(
    base_url: str,
    api_key: str = "",
    engine_hint: str = "",
    timeout: float = 1.2,
) -> Dict[str, Any]:
    """Universally probe any OpenAI-compatible or local inference server.

    Handles Ollama (/v1/models + /api/tags), LM Studio, llama.cpp, vLLM (empty /health 200),
    and Basalt (/v1/status).
    """
    clean_url = (base_url or "").strip().rstrip("/")
    if clean_url.endswith("/v1"):
        clean_url = clean_url[:-3].rstrip("/")
    if clean_url.endswith("/v1/chat/completions"):
        clean_url = clean_url[: -len("/v1/chat/completions")].rstrip("/")

    result: Dict[str, Any] = {
        "reachable": False,
        "loaded": False,
        "engine": engine_hint or "openai",
        "base_url": clean_url,
        "models": [],
        "active_model": "",
        "supports_reasoning_effort": (engine_hint == "basalt"),
        "status_info": None,
        "http_status": None,
    }
    clean_url = _normalize_base_url(base_url)
    parsed = urlparse(clean_url)
    result["base_url"] = clean_url
    if parsed.scheme not in ("http", "https") or not parsed.netloc:
        return result

    # 1) Standard OpenAI-compatible GET /v1/models
    st, body = _http_get(f"{clean_url}/v1/models", api_key=api_key, timeout=timeout)
    if st is not None:
        result["http_status"] = st
    if st == 200:
        result["reachable"] = True
        models = _parse_models_json(body)
        result["models"] = models
        if models:
            result["active_model"] = models[0]
            result["loaded"] = True

    # 2) Ollama native /api/tags fallback or enrichment
    if (engine_hint == "ollama" or parsed.port == 11434) and (not result["models"]):
        ot_st, ot_body = _http_get(f"{clean_url}/api/tags", api_key=api_key, timeout=timeout)
        if ot_st == 200:
            result["reachable"] = True
            result["engine"] = "ollama"
            models = _parse_models_json(ot_body)
            result["models"] = models
            if models:
                result["active_model"] = models[0]
                result["loaded"] = True

    # 3) Basalt rich /v1/status detection (only when explicitly hinted or port 8001)
    if engine_hint == "basalt" or parsed.port == 8001:
        bs_st, bs_body = _http_get(f"{clean_url}/v1/status", api_key=api_key, timeout=min(timeout, 0.8))
        if bs_st == 200 and bs_body:
            try:
                info = json.loads(bs_body)
            except ValueError:
                info = None
            if isinstance(info, dict) and ("loaded" in info or "cache_max_tokens" in info or "machine" in info):
                result["reachable"] = True
                result["engine"] = "basalt"
                result["loaded"] = bool(info.get("loaded", result["loaded"]))
                result["supports_reasoning_effort"] = True
                result["status_info"] = info

    # 4) Generic /health fallback (accepts empty 200 body such as vLLM / SGLang)
    if not result["reachable"]:
        h_st, h_body = _http_get(f"{clean_url}/health", api_key=api_key, timeout=timeout)
        if h_st == 200:
            result["reachable"] = True
            result["loaded"] = True
            if h_body:
                try:
                    hdata = json.loads(h_body)
                    if isinstance(hdata, dict) and "loaded" in hdata:
                        result["loaded"] = bool(hdata["loaded"])
                except ValueError:
                    pass

    # If /v1/models returned 401/403, server IS reachable (needs API key)
    if not result["reachable"] and result["http_status"] in (401, 403):
        result["reachable"] = True
        result["loaded"] = False

    return result


def _detect_installed_local(bid: str) -> bool:
    if bid == "ollama":
        if shutil.which("ollama"):
            return True
        if sys.platform == "win32":
            lad = os.environ.get("LOCALAPPDATA") or ""
            return os.path.isdir(os.path.join(lad, "Programs", "Ollama"))
    elif bid == "lmstudio":
        if sys.platform == "win32":
            lad = os.environ.get("LOCALAPPDATA") or ""
            return os.path.isdir(os.path.join(lad, "LM-Studio")) or os.path.isdir(
                os.path.join(lad, "Programs", "LM Studio")
            )
    elif bid == "llamacpp":
        return shutil.which("llama-server") is not None
    elif bid == "jan":
        if sys.platform == "win32":
            lad = os.environ.get("LOCALAPPDATA") or ""
            return os.path.isdir(os.path.join(lad, "Programs", "Jan"))
    return False


def _load_registry(backend_file: str, strict: bool = False) -> dict:
    if backend_file and os.path.isfile(backend_file):
        try:
            with open(backend_file, "r", encoding="utf-8-sig") as fh:
                data = json.load(fh)
            if isinstance(data, dict):
                data.setdefault("version", 1)
                if not isinstance(data.get("backends"), dict):
                    data["backends"] = {}
                return data
            if strict:
                raise ValueError(f"invalid backend registry format in {backend_file}")
        except (OSError, ValueError):
            if strict:
                raise
    return {
        "version": 1,
        "active": "",
        "backends": {},
    }


def discover_local_backends(
    backend_file: Optional[str] = None, timeout: float = 0.9
) -> List[Dict[str, Any]]:
    """Concurrently discover running & configured local AI backends."""
    cfg_path = backend_file or wb.default_backend_file()
    reg = _load_registry(cfg_path)
    active_id = str(reg.get("active") or "")
    saved_map: Dict[str, dict] = reg.get("backends") or {}

    targets: Dict[str, Dict[str, Any]] = {}
    # Seed configured profiles first
    for bid, bcfg in saved_map.items():
        if not isinstance(bcfg, dict):
            continue
        targets[bid] = {
            "id": bid,
            "display_name": str(bcfg.get("display_name") or bid),
            "engine": str(bcfg.get("engine") or "openai"),
            "base_url": str(bcfg.get("base_url") or "").rstrip("/"),
            "model_alias": str(bcfg.get("model_alias") or "auto"),
            "api_key": wb.load_api_key(bcfg),
            "start_cmd": str(bcfg.get("start_cmd") or ""),
            "stop_cmd": str(bcfg.get("stop_cmd") or ""),
            "config_path": str(bcfg.get("config_path") or ""),
            "supports_reasoning_effort": bool(bcfg.get("supports_reasoning_effort", False)),
            "is_saved": True,
            "is_active": (bid == active_id),
            "installed": True,
        }

    # Add well-known local endpoints if neither id nor normalized URL is already covered
    existing_urls = {
        _normalize_base_url(v["base_url"]).lower()
        for v in targets.values()
        if v.get("base_url")
    }
    for bid, name, engine, url in KNOWN_ENDPOINTS:
        if bid in targets or _normalize_base_url(url).lower() in existing_urls:
            continue
        targets[bid] = {
            "id": bid,
            "display_name": name,
            "engine": engine,
            "base_url": url,
            "model_alias": "auto",
            "api_key": "",
            "start_cmd": "",
            "stop_cmd": "",
            "config_path": "",
            "supports_reasoning_effort": (engine == "basalt"),
            "is_saved": False,
            "is_active": False,
            "installed": _detect_installed_local(bid),
        }

    def _run_probe(item: Tuple[str, Dict[str, Any]]) -> Dict[str, Any]:
        bid, info = item
        pr = probe_backend(
            info["base_url"],
            api_key=info.get("api_key", ""),
            engine_hint=info.get("engine", ""),
            timeout=timeout,
        )
        out = {
            "id": bid,
            "display_name": info["display_name"],
            "engine": pr["engine"] if pr["reachable"] else info["engine"],
            "base_url": pr["base_url"] or info["base_url"],
            "models": pr["models"],
            "model_alias": (
                info["model_alias"]
                if info["model_alias"] and info["model_alias"] != "auto"
                else (pr["active_model"] or "auto")
            ),
            "reachable": pr["reachable"],
            "loaded": pr["loaded"],
            "installed": info["installed"] or pr["reachable"],
            "is_saved": info["is_saved"],
            "is_active": info["is_active"],
            "supports_reasoning_effort": info["supports_reasoning_effort"] or pr["supports_reasoning_effort"],
            "start_cmd": info["start_cmd"],
            "stop_cmd": info["stop_cmd"],
            "config_path": info["config_path"],
            "http_status": pr["http_status"],
        }
        return out

    items = list(targets.items())
    results: List[Dict[str, Any]] = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=min(8, max(1, len(items)))) as pool:
        for res in pool.map(_run_probe, items):
            results.append(res)

    results.sort(
        key=lambda x: (
            0 if x["is_active"] else 1,
            0 if x["reachable"] else 1,
            0 if x["installed"] else 1,
            0 if x["is_saved"] else 1,
            x["display_name"].lower(),
        )
    )
    return results


def upsert_backend(
    backend_file: str,
    bid: str,
    display_name: str,
    engine: str,
    base_url: str,
    model_alias: str = "auto",
    api_key: str = "",
    supports_reasoning_effort: bool = False,
    start_cmd: str = "",
    stop_cmd: str = "",
    config_path: str = "",
    activate: bool = False,
    api_key_file: str = "",
) -> Dict[str, Any]:
    reg = _load_registry(backend_file, strict=True)
    clean_url = _validate_http_url(base_url)
    existing = reg["backends"].get(bid)
    profile: Dict[str, Any] = dict(existing) if isinstance(existing, dict) else {}

    resolved_engine = engine or profile.get("engine") or "openai"
    resolved_model = model_alias or profile.get("model_alias") or "auto"
    subtitle = f"{resolved_engine} · {resolved_model}" if resolved_model != "auto" else resolved_engine

    profile.setdefault("api_key", "")
    profile.setdefault("api_key_file", "")
    profile.setdefault("default_max_tokens", 8192)
    profile.setdefault("default_temperature", 0.3)
    profile.update({
        "display_name": display_name or profile.get("display_name") or bid,
        "subtitle": subtitle,
        "engine": resolved_engine,
        "base_url": clean_url,
        "model_alias": resolved_model,
        "start_cmd": start_cmd if start_cmd else profile.get("start_cmd", ""),
        "stop_cmd": stop_cmd if stop_cmd else profile.get("stop_cmd", ""),
        "config_path": config_path if config_path else profile.get("config_path", ""),
        "supports_reasoning_effort": bool(supports_reasoning_effort),
    })
    if api_key:
        profile["api_key"] = api_key
    if api_key_file:
        profile["api_key_file"] = api_key_file

    reg["backends"][bid] = profile
    if activate or not reg.get("active"):
        reg["active"] = bid
    wb.atomic_write_json(backend_file, reg)
    return {"ok": True, "id": bid, "active": reg["active"], "profile": profile}


def select_backend(
    backend_file: str,
    bid: str,
    model_alias: Optional[str] = None,
    timeout: float = 1.0,
) -> Dict[str, Any]:
    reg = _load_registry(backend_file)
    if bid not in reg["backends"]:
        known = next((k for k in KNOWN_ENDPOINTS if k[0] == bid), None)
        if not known:
            raise KeyError(f"backend not found: {bid}")
        _, name, engine, url = known
        pr = probe_backend(url, engine_hint=engine, timeout=timeout)
        chosen_model = model_alias or pr["active_model"] or "auto"
        return upsert_backend(
            backend_file,
            bid=bid,
            display_name=name,
            engine=pr["engine"] if pr["reachable"] else engine,
            base_url=url,
            model_alias=chosen_model,
            supports_reasoning_effort=pr["supports_reasoning_effort"],
            activate=True,
        )

    reg["active"] = bid
    if model_alias:
        reg["backends"][bid]["model_alias"] = model_alias
        eng = reg["backends"][bid].get("engine", "openai")
        reg["backends"][bid]["subtitle"] = f"{eng} · {model_alias}"
    wb.atomic_write_json(backend_file, reg)
    return {"ok": True, "active": bid, "profile": reg["backends"][bid]}


def remove_backend(backend_file: str, bid: str) -> Dict[str, Any]:
    reg = _load_registry(backend_file)
    if bid not in reg["backends"]:
        return {"ok": False, "error": f"backend not found: {bid}"}
    reg["backends"].pop(bid, None)
    if reg.get("active") == bid:
        reg["active"] = next(iter(reg["backends"].keys()), "")
    wb.atomic_write_json(backend_file, reg)
    return {"ok": True, "removed": bid, "active": reg.get("active", "")}


def bootstrap_default_backend(
    backend_file: Optional[str] = None, timeout: float = 0.9
) -> Dict[str, Any]:
    """Create initial backend.json by auto-discovering any running local AI engine."""
    cfg_path = backend_file or wb.default_backend_file()
    if os.path.isfile(cfg_path):
        reg = _load_registry(cfg_path)
        if reg.get("backends"):
            return {"ok": True, "created": False, "active": reg.get("active", ""), "path": cfg_path}

    found = discover_local_backends(cfg_path, timeout=timeout)
    reachable = [b for b in found if b.get("reachable")]
    if reachable:
        reachable.sort(key=lambda b: (0 if b.get("loaded") else 1, b["display_name"].lower()))
        best = reachable[0]
        res = upsert_backend(
            cfg_path,
            bid=best["id"],
            display_name=best["display_name"],
            engine=best["engine"],
            base_url=best["base_url"],
            model_alias=best["model_alias"] or "auto",
            supports_reasoning_effort=bool(best.get("supports_reasoning_effort", False)),
            activate=True,
        )
        return {"ok": True, "created": True, "discovered": True, "active": res["active"], "path": cfg_path}

    res = upsert_backend(
        cfg_path,
        bid="ollama",
        display_name="Ollama",
        engine="ollama",
        base_url="http://127.0.0.1:11434",
        model_alias="auto",
        supports_reasoning_effort=False,
        activate=True,
    )
    return {"ok": True, "created": True, "discovered": False, "active": res["active"], "path": cfg_path}


def _emit(payload: Any) -> None:
    sys.stdout.write(json.dumps(payload, ensure_ascii=False, indent=2) + "\n")


def main(argv: Optional[List[str]] = None) -> int:
    ap = argparse.ArgumentParser(prog="backend_discovery", description="Local AI engine discovery")
    ap.add_argument("--backend-file", default=None)
    sub = ap.add_subparsers(dest="cmd", required=True)

    p_scan = sub.add_parser("scan")
    p_scan.add_argument("--timeout", type=float, default=0.9)

    p_probe = sub.add_parser("probe")
    p_probe.add_argument("--url", required=True)
    p_probe.add_argument("--api-key", default="")
    p_probe.add_argument("--engine", default="")
    p_probe.add_argument("--timeout", type=float, default=1.5)

    p_sel = sub.add_parser("select")
    p_sel.add_argument("--id", required=True)
    p_sel.add_argument("--model", default=None)

    p_up = sub.add_parser("upsert")
    p_up.add_argument("--id", required=True)
    p_up.add_argument("--name", required=True)
    p_up.add_argument("--engine", default="openai")
    p_up.add_argument("--url", required=True)
    p_up.add_argument("--model", default="auto")
    p_up.add_argument("--api-key", default="")
    p_up.add_argument("--reasoning", action="store_true")
    p_up.add_argument("--start-cmd", default="")
    p_up.add_argument("--stop-cmd", default="")
    p_up.add_argument("--config-path", default="")
    p_up.add_argument("--activate", action="store_true")

    p_rm = sub.add_parser("remove")
    p_rm.add_argument("--id", required=True)

    sub.add_parser("bootstrap")

    p_insp = sub.add_parser("inspect-folder")
    p_insp.add_argument("--path", required=True)

    p_imp = sub.add_parser("import-folder")
    p_imp.add_argument("--path", required=True)
    p_imp.add_argument("--port", type=int, default=0)
    p_imp.add_argument("--activate", action="store_true")

    args = ap.parse_args(argv)
    cfg_path = args.backend_file or wb.default_backend_file()

    try:
        if args.cmd == "scan":
            _emit({"ok": True, "backends": discover_local_backends(cfg_path, args.timeout)})
            return 0
        if args.cmd == "probe":
            _emit({"ok": True, "probe": probe_backend(args.url, args.api_key, args.engine, args.timeout)})
            return 0
        if args.cmd == "select":
            res = select_backend(cfg_path, args.id, args.model)
            if isinstance(res.get("profile"), dict):
                res = dict(res, profile=_redact_profile(res["profile"]))
            _emit(res)
            return 0
        if args.cmd == "upsert":
            res = upsert_backend(
                cfg_path, args.id, args.name, args.engine, args.url,
                args.model, args.api_key, args.reasoning,
                args.start_cmd, args.stop_cmd, args.config_path, args.activate,
            )
            if isinstance(res.get("profile"), dict):
                res = dict(res, profile=_redact_profile(res["profile"]))
            _emit(res)
            return 0
        if args.cmd == "remove":
            _emit(remove_backend(cfg_path, args.id))
            return 0
        if args.cmd == "bootstrap":
            _emit(bootstrap_default_backend(cfg_path))
            return 0
        if args.cmd == "inspect-folder":
            info = fi.inspect_backend_folder(args.path)
            _emit({"ok": True, "inspect": info})
            return 0
        if args.cmd == "import-folder":
            info = fi.inspect_backend_folder(args.path)
            if not info.get("found"):
                _emit({"ok": False, "error": info.get("summary") or "no engine found", "inspect": info})
                return 1
            port = args.port if 1 <= args.port <= 65535 else info["port"]
            base_url = f"http://127.0.0.1:{port}"
            res = upsert_backend(
                cfg_path,
                bid=info["id"],
                display_name=info["display_name"],
                engine=info["engine"],
                base_url=base_url,
                model_alias=info.get("model_alias") or "auto",
                supports_reasoning_effort=bool(info.get("supports_reasoning_effort", False)),
                start_cmd=info.get("start_cmd") or "",
                stop_cmd=info.get("stop_cmd") or "",
                config_path=info.get("config_path") or "",
                activate=bool(args.activate),
                api_key_file=info.get("api_key_file") or "",
            )
            if isinstance(res.get("profile"), dict):
                res = dict(res, profile=_redact_profile(res["profile"]))
            res["inspect"] = dict(info, port=port, base_url=base_url)
            _emit(res)
            return 0
    except Exception as exc:
        _emit({"ok": False, "error": str(exc)})
        return 1
    return 2


if __name__ == "__main__":
    raise SystemExit(main())
