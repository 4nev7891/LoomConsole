# -*- coding: utf-8 -*-
"""Regression tests for v1.1.3 full code audit fixes (stdlib unittest only)."""

import json
import os
import sys
import tempfile
import unittest
import urllib.error
from pathlib import Path
from unittest import mock

_ROOT = Path(__file__).resolve().parent.parent
_WORKER = str(_ROOT / "src" / "worker")
if _WORKER not in sys.path:
    sys.path.insert(0, _WORKER)

import backend_discovery as bd
import folder_inspector as fi
import local_worker as lw
import local_worker_mcp as mcp
import patch_engine as pe
import workspace_guard as wg


class TestV113AuditFixes(unittest.TestCase):
    def test_workspace_guard_format_no_false_positive_and_blocks_drive(self):
        denied, _ = wg.check_disaster_command("git log --format json")
        self.assertFalse(denied)
        denied_drive, _ = wg.check_disaster_command("format C:")
        self.assertTrue(denied_drive)

    def test_patch_engine_rejects_missing_replace_and_cross_dir_basename(self):
        missing_rep = '{"edits":[{"search":"old_line"}]}'
        res = pe.parse_patches(missing_rep, "src/a/app.py")
        self.assertFalse(res.ok)
        self.assertIn("replace", res.error.lower())

        cross_dir = '{"edits":[{"file_path":"src/b/app.py","search":"a","replace":"b"}]}'
        res2 = pe.parse_patches(cross_dir, "src/a/app.py")
        self.assertFalse(res2.ok)

        bare_name = '{"edits":[{"file_path":"app.py","search":"a","replace":"b"}]}'
        res3 = pe.parse_patches(bare_name, "src/a/app.py")
        self.assertTrue(res3.ok)

    def test_backend_discovery_invalid_port_returns_unreachable(self):
        pr = bd.probe_backend("http://127.0.0.1:99999", timeout=0.2)
        self.assertFalse(pr["reachable"])

    def test_folder_inspector_quotes_spaces_and_rejects_metachars(self):
        with tempfile.TemporaryDirectory() as td:
            spaced = os.path.join(td, "my local engine")
            os.makedirs(spaced, exist_ok=True)
            start_cmd = os.path.join(spaced, "start_basalt.cmd")
            with open(start_cmd, "w", encoding="utf-8") as fh:
                fh.write("@echo off\n")
            res = fi.inspect_backend_folder(spaced)
            self.assertTrue(res["found"])
            self.assertTrue(res["start_cmd"].startswith('"') and res["start_cmd"].endswith('"'))

            unsafe = os.path.join(td, "bad&dir")
            os.makedirs(unsafe, exist_ok=True)
            with open(os.path.join(unsafe, "start_basalt.cmd"), "w", encoding="utf-8") as fh:
                fh.write("@echo off\n")
            res_u = fi.inspect_backend_folder(unsafe)
            self.assertEqual(res_u["start_cmd"], "")

    def test_mcp_utf8_sig_bom_prefs_and_ledger(self):
        with tempfile.TemporaryDirectory() as td:
            prefs_path = os.path.join(td, "console_prefs.json")
            with open(prefs_path, "w", encoding="utf-8-sig") as fh:
                json.dump({"permission_mode": "workspace", "strict_workspace_no_shell": True}, fh)
            with mock.patch.object(mcp.wb, "resolve_data_dir", return_value=td):
                mode, _, no_shell = mcp._load_workspace_security_prefs()
            self.assertEqual(mode, "workspace")
            self.assertTrue(no_shell)

            live_dir = os.path.join(td, "live", "jobs")
            os.makedirs(live_dir, exist_ok=True)
            ledger_path = os.path.join(td, "savings_ledger.json")
            with open(ledger_path, "w", encoding="utf-8-sig") as fh:
                json.dump({
                    "version": 1,
                    "recorded_job_ids": ["J-1"],
                    "days": {"2027-01-03": {"jobs": 2, "input_tokens": 100, "output_tokens": 50, "cached_tokens": 20}},
                }, fh)
            summary = mcp.summarize_token_savings(live_dir)
            self.assertEqual(summary["total_jobs"], 2)
            self.assertEqual(summary["saved_input_tokens"], 100)

    def test_local_worker_timeout_error_returns_124(self):
        with tempfile.TemporaryDirectory() as td:
            live_dir = os.path.join(td, "live", "jobs")
            os.makedirs(live_dir, exist_ok=True)
            cfg_path = os.path.join(td, "backend.json")
            with open(cfg_path, "w", encoding="utf-8") as fh:
                json.dump({
                    "active": "t",
                    "live_jobs_dir": live_dir,
                    "backends": {
                        "t": {"engine": "openai", "base_url": "http://127.0.0.1:12345", "model_alias": "m"}
                    },
                }, fh)
            task_path = os.path.join(td, "task.txt")
            with open(task_path, "w", encoding="utf-8") as fh:
                fh.write("hi")

            class FakeOpener:
                def open(self, req, timeout=None):
                    raise urllib.error.URLError(TimeoutError("timed out"))

            argv = [
                "--task-file", task_path,
                "--backend-file", cfg_path,
                "--timeout", "5",
                "--no-auto-open",
                "--quiet",
            ]
            with mock.patch.object(lw.urllib.request, "build_opener", return_value=FakeOpener()):
                rc = lw.main(argv)
            self.assertEqual(rc, 124)


if __name__ == "__main__":
    unittest.main()
