# -*- coding: utf-8 -*-
"""Zero-dependency unittest suite for timeout-only worker budget (default 300s, no artificial max_tokens cap)."""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

WORKER_DIR = Path(__file__).resolve().parents[1] / "src" / "worker"
if str(WORKER_DIR) not in sys.path:
    sys.path.insert(0, str(WORKER_DIR))

import local_worker as lw
import local_worker_mcp as mcp


class TestWorkerLimits(unittest.TestCase):
    def test_default_timeout_is_300_and_loads_from_prefs(self):
        with tempfile.TemporaryDirectory() as td:
            self.assertEqual(mcp.load_worker_timeout_sec(td), 300)
            prefs = Path(td) / "console_prefs.json"
            prefs.write_text(json.dumps({"worker_timeout_sec": 600}), encoding="utf-8")
            self.assertEqual(mcp.load_worker_timeout_sec(td), 600)

    def test_build_worker_cmd_defaults_to_unlimited_tokens_and_300s(self):
        with mock.patch.object(mcp, "load_worker_timeout_sec", return_value=300):
            cmd = mcp._build_worker_cmd({"caller": "test"}, {})
            self.assertIn("--max-tokens=0", cmd)
            self.assertIn("--timeout=300", cmd)

    def test_local_worker_payload_omits_max_tokens_when_zero(self):
        p0 = lw._build_payload("m", "sys", "usr", 0.3, 0, True, False, None, {})
        self.assertNotIn("max_tokens", p0)
        p1 = lw._build_payload("m", "sys", "usr", 0.3, 4096, True, False, None, {})
        self.assertEqual(p1["max_tokens"], 4096)

    def test_explicit_max_tokens_and_timeout_override(self):
        cmd = mcp._build_worker_cmd(
            {"caller": "test", "max_tokens": 12000, "timeout_sec": 180},
            {},
        )
        self.assertIn("--max-tokens=12000", cmd)
        self.assertIn("--timeout=180", cmd)

    def test_run_local_worker_timeout_returns_124(self):
        with mock.patch.object(
            mcp.subprocess,
            "run",
            side_effect=subprocess.TimeoutExpired(cmd="py", timeout=5),
        ):
            rc, content, stderr_text, metrics = mcp._run_local_worker(
                [sys.executable, "-c", "pass"], "task", [], timeout_sec=5
            )
            self.assertEqual(rc, 124)
            self.assertEqual(content, "")
            self.assertIn("timed out after 5s", stderr_text)
            self.assertEqual(metrics, {})

    def test_dispatch_auto_retry_disables_reasoning_on_truncation_without_max_tokens_cap(self):
        with tempfile.TemporaryDirectory() as td:
            target = Path(td) / "big.py"
            seen_cmds = []
            calls = [
                (
                    0,
                    "```python\ndef part1():\n    pass\n",
                    "",
                    {"job_id": "J-1", "status": "DONE", "finish_reason": "length"},
                ),
                (
                    0,
                    "```python\ndef complete():\n    return 1\n```\nSTATUS: DONE\nSUMMARY: ok",
                    "",
                    {"job_id": "J-2", "status": "DONE", "finish_reason": "stop", "receipt": {"summary": "ok"}},
                ),
            ]

            def fake_run(cmd_base, task_text, extra_args, timeout_sec=None):
                seen_cmds.append(list(cmd_base))
                return calls.pop(0)

            with mock.patch.object(mcp, "ensure_backend_ready", return_value=(True, "ready")), \
                 mock.patch.object(mcp, "_run_local_worker", side_effect=fake_run), \
                 mock.patch.object(mcp, "load_worker_timeout_sec", return_value=300):
                raw = mcp._tool_dispatch_local_worker({
                    "task": "write big.py",
                    "write_to_file": str(target),
                    "auto_retry": 1,
                    "open_console": False,
                    "reasoning_effort": "low",
                })
                res = json.loads(raw)
                self.assertTrue(res["ok"])
                self.assertEqual(res["retries_used"], 1)
                self.assertIn("--max-tokens=0", seen_cmds[0])
                self.assertIn("--max-tokens=0", seen_cmds[1])
                self.assertIn("--reasoning-effort=none", seen_cmds[1])
                self.assertEqual(res["effective_timeout_sec"], 300)


if __name__ == "__main__":
    unittest.main()
