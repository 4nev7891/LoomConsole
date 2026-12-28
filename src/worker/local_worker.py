# -*- coding: utf-8 -*-
"""local_worker.py — Model-agnostic OpenAI-compatible SSE work-order dispatcher.

Reads active backend from portable backend.json (Ollama / LM Studio / Basalt / llama.cpp / vLLM),
streams responses via SSE, auto-opens/focuses LoomC (LoomConsole), and publishes live job telemetry.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.request
from typing import Any, Dict, List, Optional, Tuple

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import backend_discovery as bd
import worker_bus as wb

SYSTEM_PROMPT = (
    "You are a local worker (coding / QA contractor) executing ONE bounded work order assigned by a supervising AI orchestrator (or a human orchestrator). "
    "Follow the work order strictly: goal, inputs, constraints, acceptance criteria, output format, and failure policy. Do not expand scope or chat casually. "
    "Deliverables go first: if the task asks for code, output the complete code or unified diff in a fenced block.\n\n"
    "RESPONSE PROTOCOL (mandatory unless the task explicitly says otherwise): after the deliverable, end with a short structured receipt using these exact labels on separate lines:\n"
    "STATUS: DONE | BLOCKED | NEED_INPUT\n"
    "SUMMARY: one or two sentences on what you delivered, or what blocks you.\n"
    "CHANGES: files or sections changed, or 'none'.\n"
    "CHECKS: self-checks you verified against the acceptance criteria; write 'not run' for runtime checks you cannot execute.\n"
    "UNCERTAINTY: assumptions made or open questions, or 'none'.\n"
    "When to use which status: DONE when you fulfilled all acceptance criteria (state minor assumptions in UNCERTAINTY and proceed rather than stalling); "
    "BLOCKED when the task cannot be completed with the given inputs (state the exact blocker); "
    "NEED_INPUT only when critical requirements are genuinely missing — ask all questions at once with concrete options.\n"
    "If the user only greets you or makes small talk, reply briefly and naturally like a friendly assistant; no receipt is needed. "
    "Reply in the language of the task."
)

PLAN_SUFFIX = (
    "\n\nPLAN STAGE (current request): Do NOT produce the final deliverable yet. "
    "Restate your understanding of the goal, list the concrete steps you would take, note assumptions and risks, "
    "and finish with a structured receipt whose STATUS is NEED_INPUT asking the orchestrator to approve the plan."
)

STATUS_RE = re.compile(r"(?im)^\s*[\*#>\-\s]*STATUS\s*\**\s*[:：]\s*\**\s*(DONE|BLOCKED|NEED_INPUT)\b")
FIELD_KEYS = ("SUMMARY", "CHANGES", "CHECKS", "UNCERTAINTY")


_FENCE_LINE_RE = re.compile(r"^\s*(`{3,}|~{3,})")


def _strip_fenced_blocks(text: str) -> str:
    """移除闭合的围栏代码块，避免代码内容干扰末尾回执解析。"""
    out: List[str] = []
    in_block = False
    fence_char = ""
    fence_len = 0
    for line in (text or "").splitlines():
        if not in_block:
            m = _FENCE_LINE_RE.match(line)
            if m:
                in_block = True
                fence_char = m.group(1)[0]
                fence_len = len(m.group(1))
            else:
                out.append(line)
        else:
            if re.match(rf"^\s*{re.escape(fence_char)}{{{fence_len},}}\s*$", line):
                in_block = False
    return "\n".join(out)


def parse_receipt(text: str) -> Tuple[Optional[str], Dict[str, str]]:
    cleaned = _strip_fenced_blocks(text or "")
    matches = list(STATUS_RE.finditer(cleaned))
    if not matches:
        return None, {k.lower(): "" for k in FIELD_KEYS}
    last = matches[-1]
    status = last.group(1).upper()
    tail = cleaned[last.start():]
    fields: Dict[str, str] = {}
    for key in FIELD_KEYS:
        fm = re.search(r"(?im)^\s*[\*#>\-\s]*" + key + r"\s*\**\s*[:：]\s*(.*)$", tail)
        fields[key.lower()] = fm.group(1).strip().rstrip("*").strip() if fm else ""
    return status, fields


def _coerce_text_piece(val: Any) -> str:
    if isinstance(val, str):
        return val
    if isinstance(val, list):
        return "".join(str(p.get("text", "")) for p in val if isinstance(p, dict))
    return ""


def _build_context_block(paths: List[str]) -> str:
    parts: List[str] = []
    for raw_path in paths:
        norm = os.path.abspath(os.path.expanduser(raw_path))
        with open(norm, "r", encoding="utf-8", errors="replace") as fh:
            content = fh.read()
        parts.append(f"--- FILE: {raw_path} ---\n{content}\n--- END FILE: {raw_path} ---")
    return "\n\nREFERENCE CONTEXT (read-only; cached across retries/subtasks):\n\n" + "\n\n".join(parts)


def _normalize_completions_url(raw_url: str) -> str:
    url = (raw_url or "http://127.0.0.1:11434").strip().rstrip("/")
    if url.endswith("/v1/chat/completions"):
        return url
    if url.endswith("/v1"):
        return url + "/chat/completions"
    return url + "/v1/chat/completions"


def _resolve_model(explicit_model: str, base_url: str, api_key: str, engine: str) -> str:
    if explicit_model and explicit_model.strip().lower() != "auto":
        return explicit_model.strip()
    pr = bd.probe_backend(base_url, api_key=api_key, engine_hint=engine, timeout=1.5)
    if pr.get("active_model"):
        return str(pr["active_model"])
    return explicit_model.strip() if explicit_model else "default"


def _build_payload(
    model_name: str,
    system_prompt: str,
    user_content: str,
    temperature: float,
    max_tokens: int,
    use_stream: bool,
    include_stream_options: bool,
    reasoning_effort: Optional[str],
    backend_cfg: dict,
) -> Dict[str, Any]:
    payload: Dict[str, Any] = {
        "model": model_name,
        "messages": [
            {"role": "system", "content": system_prompt},
            {"role": "user", "content": user_content},
        ],
        "temperature": temperature,
        "stream": use_stream,
    }
    if max_tokens is not None and max_tokens > 0:
        payload["max_tokens"] = max_tokens
    if use_stream and include_stream_options:
        payload["stream_options"] = {"include_usage": True}
    if reasoning_effort is not None and backend_cfg.get("supports_reasoning_effort", False):
        payload["reasoning_effort"] = reasoning_effort
    extra = backend_cfg.get("extra_body")
    if isinstance(extra, dict):
        for k, v in extra.items():
            if k not in payload:
                payload[k] = v
    return payload


def main(argv: Optional[List[str]] = None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--task-file", default=None)
    ap.add_argument("--context-files", nargs="*", default=None)
    ap.add_argument("--out-file", default=None)
    ap.add_argument("--session-id", default=None)
    ap.add_argument("--caller", default="manual")
    ap.add_argument("--title", default="")
    ap.add_argument("--project", default="")
    ap.add_argument("--conversation-id", default="")
    ap.add_argument("--conversation-title", default="")
    ap.add_argument("--job-id", default=None)
    ap.add_argument("--backend", default=None)
    ap.add_argument("--backend-file", default=None)
    ap.add_argument("--reasoning-effort", choices=["none", "low", "medium", "high", "xhigh"], default=None)
    ap.add_argument("--url", default=None)
    ap.add_argument("--model", default=None)
    ap.add_argument("--max-tokens", type=int, default=None)
    ap.add_argument("--timeout", type=int, default=1800)
    ap.add_argument("--temperature", type=float, default=None)
    ap.add_argument("--no-stream", action="store_true")
    ap.add_argument("--no-auto-open", action="store_true")
    ap.add_argument("--quiet", action="store_true")
    ap.add_argument("--stage", choices=["execute", "plan"], default="execute")
    ap.add_argument("--approved-plan-file", default=None)
    ap.add_argument("--record-verify", default=None, metavar="JOB_ID")
    ap.add_argument("--verify-result", choices=list(wb.VALID_VERIFY_RESULTS), default="pass")
    ap.add_argument("--verify-note", default="")
    args = ap.parse_args(argv)

    backend_cfg = wb.load_backend_config(args.backend_file, args.backend)
    live_dir = backend_cfg.get("live_jobs_dir") or wb.default_live_dir()

    if args.record_verify:
        updated = wb.record_verify(live_dir, args.record_verify, args.verify_result, args.verify_note)
        if not args.quiet:
            print(json.dumps({"job_id": updated["job_id"], "verify": updated["verify"]}, ensure_ascii=False))
        return 0

    if args.task_file:
        with open(args.task_file, "r", encoding="utf-8") as fh:
            task = fh.read()
    else:
        task = sys.stdin.read()
    task = task.strip()
    if not task:
        print("ERROR: empty task", file=sys.stderr)
        return 2

    raw_base = args.url or os.environ.get("LOCAL_WORKER_URL") or str(backend_cfg.get("base_url") or "http://127.0.0.1:11434")
    endpoint_url = _normalize_completions_url(raw_base)
    api_key = wb.load_api_key(backend_cfg)
    engine = str(backend_cfg.get("engine") or "openai")
    raw_model = args.model or os.environ.get("LOCAL_WORKER_MODEL") or str(backend_cfg.get("model_alias") or "auto")
    model_name = _resolve_model(raw_model, raw_base, api_key, engine)
    max_tokens = args.max_tokens if (args.max_tokens is not None and args.max_tokens > 0) else 0
    temperature = args.temperature if args.temperature is not None else float(backend_cfg.get("default_temperature", 0.3))

    path_hints: List[str] = []
    if args.out_file:
        path_hints.append(args.out_file)
    if args.context_files:
        path_hints.extend(args.context_files)
    inferred_project = wb.infer_project_name(args.project, path_hints)

    recorder = wb.JobRecorder(
        live_dir=live_dir,
        job_id=args.job_id,
        caller=args.caller,
        title=args.title,
        backend_id=str(backend_cfg.get("id") or "default"),
        model=model_name,
        stage=args.stage,
        prompt_preview=task,
        context_files=args.context_files or [],
        project=inferred_project,
        conversation_id=(args.conversation_id or args.session_id or ""),
        conversation_title=(args.conversation_title or ""),
    )

    if not args.no_auto_open:
        wb.notify_console_dispatch(recorder.job_id)

    recorder.set_step("context", "in_progress", f"加载 {len(args.context_files or [])} 个参考文件")

    system_prompt = SYSTEM_PROMPT
    user_content = task
    try:
        if args.context_files:
            system_prompt += _build_context_block(args.context_files)
        if args.stage == "plan":
            system_prompt += PLAN_SUFFIX
        elif args.approved_plan_file:
            with open(args.approved_plan_file, "r", encoding="utf-8") as fh:
                plan_text = fh.read().strip()
            user_content = (
                "The orchestrator has reviewed and approved the following plan:\n<<<PLAN\n" + plan_text + "\nPLAN>>>\n\n"
                "Now execute the ORIGINAL TASK below according to the approved plan. "
                "Then deliver the final result followed by the structured receipt.\n\nORIGINAL TASK:\n" + task
            )
    except Exception as exc:
        err = f"{type(exc).__name__}: {exc}"
        recorder.set_step("context", "failed", err[:160], flush=False)
        recorder.finish("failed", error=err)
        print("ERROR: " + err, file=sys.stderr)
        return 1

    use_stream = not args.no_stream
    headers = {"Content-Type": "application/json"}
    if api_key:
        headers["Authorization"] = f"Bearer {api_key}"
    if args.session_id:
        headers["x-session-id"] = args.session_id

    recorder.set_step("context", "done", f"参考文件 {len(args.context_files or [])} 个已就绪", flush=False)
    recorder.set_step("generate", "in_progress", "等待首字响应…", flush=True)

    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    t0 = time.time()
    ttft: Optional[float] = None
    content_parts: List[str] = []
    reasoning_parts: List[str] = []
    usage: Dict[str, Any] = {}
    timings: Dict[str, Any] = {}
    finish_reason: Optional[str] = None
    cancelled = False

    include_stream_opts = use_stream
    for try_idx in range(2):
        payload = _build_payload(
            model_name, system_prompt, user_content, temperature, max_tokens,
            use_stream, include_stream_opts, args.reasoning_effort, backend_cfg,
        )
        req = urllib.request.Request(
            endpoint_url,
            data=json.dumps(payload).encode("utf-8"),
            headers=headers,
            method="POST",
        )
        try:
            with opener.open(req, timeout=args.timeout) as resp:
                if not use_stream:
                    data = json.loads(resp.read().decode("utf-8"))
                    choices = data.get("choices") or [{}]
                    msg = choices[0].get("message") or {}
                    if choices and isinstance(choices[0], dict) and choices[0].get("finish_reason"):
                        finish_reason = str(choices[0]["finish_reason"])
                    c = msg.get("content") or ""
                    if isinstance(c, list):
                        c = "".join(p.get("text", "") for p in c if isinstance(p, dict))
                    content_parts.append(str(c))
                    r = msg.get("reasoning_content") or msg.get("reasoning") or ""
                    if isinstance(r, str):
                        reasoning_parts.append(r)
                    usage = data.get("usage", {}) or {}
                    timings = data.get("timings", {}) or {}
                else:
                    stream_done = False
                    for raw_line in resp:
                        if recorder.is_cancel_requested():
                            cancelled = True
                            break
                        line = raw_line.decode("utf-8", errors="replace").strip()
                        if not line.startswith("data:"):
                            continue
                        data_str = line[5:].strip()
                        if not data_str:
                            continue
                        if data_str == "[DONE]":
                            stream_done = True
                            break
                        try:
                            chunk = json.loads(data_str)
                        except ValueError:
                            continue
                        if isinstance(chunk, dict) and chunk.get("error"):
                            raise RuntimeError(f"SSE stream error: {chunk['error']}")
                        if isinstance(chunk.get("usage"), dict):
                            usage = chunk["usage"]
                        if isinstance(chunk.get("timings"), dict):
                            timings = chunk["timings"]
                        choices = chunk.get("choices") or []
                        if choices:
                            fr = (choices[0] or {}).get("finish_reason")
                            if fr:
                                finish_reason = str(fr)
                            delta = (choices[0] or {}).get("delta") or {}
                            r_part = _coerce_text_piece(delta.get("reasoning_content") or delta.get("reasoning"))
                            c_part = _coerce_text_piece(delta.get("content"))
                            if r_part:
                                if ttft is None:
                                    ttft = round(time.time() - t0, 2)
                                reasoning_parts.append(r_part)
                            if c_part:
                                if ttft is None:
                                    ttft = round(time.time() - t0, 2)
                                content_parts.append(c_part)
                        recorder.update_stream(
                            content="".join(content_parts),
                            reasoning="".join(reasoning_parts),
                            metrics={"elapsed_sec": round(time.time() - t0, 1), "ttft_sec": ttft},
                            state="running",
                            min_interval=0.12,
                        )
                    if not cancelled and not stream_done and not finish_reason and not content_parts:
                        raise RuntimeError("SSE stream closed prematurely without content or [DONE]")
            break
        except urllib.error.HTTPError as exc:
            body = exc.read().decode("utf-8", "replace")[:2000]
            # Graceful fallback for servers rejecting stream_options
            if try_idx == 0 and include_stream_opts and exc.code in (400, 422) and "stream_options" in body.lower():
                include_stream_opts = False
                continue
            err = f"HTTP {exc.code}: {body}"
            recorder.finish("failed", content="".join(content_parts), reasoning="".join(reasoning_parts), error=err)
            print("ERROR: " + err, file=sys.stderr)
            return 1
        except Exception as exc:
            err = f"{type(exc).__name__}: {exc}"
            recorder.finish("failed", content="".join(content_parts), reasoning="".join(reasoning_parts), error=err)
            print("ERROR: request failed: " + err, file=sys.stderr)
            return 1

    elapsed = round(time.time() - t0, 2)
    content = "".join(content_parts)
    reasoning = "".join(reasoning_parts)

    cached_tokens = (usage.get("prompt_tokens_details") or {}).get("cached_tokens")
    if cached_tokens is None:
        cached_tokens = timings.get("cache_n")
    tps = timings.get("predicted_per_second")
    pps = timings.get("prompt_per_second")
    if not tps and usage.get("completion_tokens") and elapsed > 0:
        tps = round(usage["completion_tokens"] / max(0.05, elapsed - (ttft or 0)), 1)

    status, receipt = parse_receipt(content)
    metrics = {
        "job_id": recorder.job_id,
        "caller": args.caller,
        "backend": backend_cfg.get("id", "default"),
        "elapsed_sec": elapsed,
        "ttft_sec": ttft,
        "prompt_tokens": usage.get("prompt_tokens"),
        "cached_tokens": cached_tokens,
        "completion_tokens": usage.get("completion_tokens"),
        "reasoning_chars": len(reasoning),
        "predicted_per_second": round(tps, 1) if isinstance(tps, (int, float)) else tps,
        "prompt_per_second": round(pps, 1) if isinstance(pps, (int, float)) else pps,
        "stage": args.stage,
        "reasoning_effort": args.reasoning_effort,
        "status": status,
        "finish_reason": finish_reason,
        "receipt": receipt,
        "timings": timings,
    }

    if cached_tokens:
        recorder.set_step("context", "done", f"KV 缓存命中 {cached_tokens} tok", flush=False)
    gen_detail = f"{metrics['predicted_per_second']} tok/s · {elapsed}s" if metrics.get("predicted_per_second") else f"{elapsed}s"
    if cancelled:
        recorder.finish(
            "cancelled", content=content, reasoning=reasoning, status_badge="BLOCKED",
            receipt=receipt, metrics=metrics, error="Cancelled by user in console",
        )
        print("ERROR: cancelled by user", file=sys.stderr)
        return 130

    recorder.set_step("generate", "done", gen_detail, flush=False)
    recorder.finish("done", content=content, reasoning=reasoning, status_badge=status, receipt=receipt, metrics=metrics)

    if args.out_file:
        out_dir = os.path.dirname(os.path.abspath(args.out_file))
        if out_dir:
            os.makedirs(out_dir, exist_ok=True)
        with open(args.out_file, "w", encoding="utf-8") as fh:
            fh.write(content)

    print(content)
    if not args.quiet:
        print("METRICS " + json.dumps(metrics, ensure_ascii=False), file=sys.stderr)
        try:
            wb.atomic_write_json(
                os.path.join(wb.resolve_data_dir(), "last_response.json"),
                {
                    "job_id": recorder.job_id,
                    "caller": args.caller,
                    "task": task,
                    "content": content,
                    "status": status,
                    "receipt": receipt,
                    "stage": args.stage,
                    "metrics": metrics,
                },
            )
        except Exception:
            pass
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
