# -*- coding: utf-8 -*-
"""Zero-dependency unittest regression suite for LoomC P0/P1 backend bug fixes."""

from __future__ import annotations

import json
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

WORKER_DIR = Path(__file__).resolve().parents[1] / "src" / "worker"
if str(WORKER_DIR) not in sys.path:
    sys.path.insert(0, str(WORKER_DIR))

import agent_connector as ac
import backend_discovery as bd
import local_worker as lw
import local_worker_mcp as mcp
import worker_bus as wb
import worktree_mgr as wm


class TestMcpRegressions(unittest.TestCase):
    def test_extract_nested_markdown_fence(self):
        text = (
            "````markdown\n"
            "# Title\n"
            "```python\n"
            "print('hi')\n"
            "```\n"
            "````\n"
            "STATUS: DONE\n"
        )
        code, unclosed, has_fence = mcp._extract_code_block_detail(text)
        self.assertTrue(has_fence)
        self.assertFalse(unclosed)
        self.assertIn("```python\nprint('hi')\n```", code)

    def test_extract_detects_trailing_unclosed_fence_even_after_short_block(self):
        text = (
            "```python\nx = 1\n```\n\n"
            "```python\ndef big_func():\n    return 42\n"
        )
        _, unclosed, has_fence = mcp._extract_code_block_detail(text)
        self.assertTrue(has_fence)
        self.assertTrue(unclosed)

    def test_dispatch_refuses_to_overwrite_file_with_plain_prose(self):
        with tempfile.TemporaryDirectory() as td:
            target = Path(td) / "app.py"
            target.write_text("ORIGINAL = True\n", encoding="utf-8")

            with mock.patch.object(mcp, "ensure_backend_ready", return_value=(True, "ready")), \
                 mock.patch.object(
                     mcp,
                     "_run_local_worker",
                     return_value=(
                         0,
                         "Here is my explanation without any code fence.\nSTATUS: DONE\nSUMMARY: explained",
                         "",
                         {"job_id": "J-1", "status": "DONE", "receipt": {"summary": "explained"}},
                     ),
                 ):
                raw = mcp._tool_dispatch_local_worker({
                    "task": "update app.py",
                    "write_to_file": str(target),
                    "open_console": False,
                })
                res = json.loads(raw)
                self.assertFalse(res["ok"])
                self.assertEqual(res["written_file"], "")
                self.assertEqual(target.read_text(encoding="utf-8"), "ORIGINAL = True\n")

    def test_dispatch_resets_state_across_auto_retry(self):
        with tempfile.TemporaryDirectory() as td:
            target = Path(td) / "mod.py"
            calls = [
                (
                    0,
                    "```python\nassert False\n```\nSTATUS: DONE\nSUMMARY: first try",
                    "",
                    {"job_id": "J-1", "status": "DONE", "receipt": {"summary": "first try"}},
                ),
                (
                    0,
                    "```python\n# blocked\n```\nSTATUS: BLOCKED\nSUMMARY: need api spec",
                    "",
                    {"job_id": "J-2", "status": "BLOCKED", "receipt": {"summary": "need api spec"}},
                ),
            ]
            with mock.patch.object(mcp, "ensure_backend_ready", return_value=(True, "ready")), \
                 mock.patch.object(mcp, "_run_local_worker", side_effect=lambda *a, **kw: calls.pop(0)):
                raw = mcp._tool_dispatch_local_worker({
                    "task": "write mod.py",
                    "write_to_file": str(target),
                    "verify_cmd": f'"{sys.executable}" "{target}"',
                    "auto_retry": 1,
                    "open_console": False,
                })
                res = json.loads(raw)
                self.assertFalse(res["ok"])
                self.assertEqual(res["written_file"], "")
                self.assertEqual(res["status"], "BLOCKED")
                self.assertEqual(res["summary"], "need api spec")

    def test_dispatch_propagates_error_when_rc_nonzero_with_partial_content(self):
        with mock.patch.object(mcp, "ensure_backend_ready", return_value=(True, "ready")), \
             mock.patch.object(
                 mcp,
                 "_run_local_worker",
                 return_value=(130, "partial output", "ERROR: cancelled by user", {"job_id": "J-cancel"}),
             ):
            raw = mcp._tool_dispatch_local_worker({"task": "work", "open_console": False})
            res = json.loads(raw)
            self.assertFalse(res["ok"])
            self.assertEqual(res["returncode"], 130)
            self.assertIn("cancelled", res["error"])

    def test_dispatch_return_content_true_still_reports_ok_false_on_write_error(self):
        with tempfile.TemporaryDirectory() as td:
            target = Path(td) / "out.py"
            with mock.patch.object(mcp, "ensure_backend_ready", return_value=(True, "ready")), \
                 mock.patch.object(
                     mcp,
                     "_run_local_worker",
                     return_value=(0, "no fence prose", "", {"job_id": "J-nofence", "status": "DONE"}),
                 ):
                raw = mcp._tool_dispatch_local_worker({
                    "task": "write out.py",
                    "write_to_file": str(target),
                    "return_content": True,
                    "open_console": False,
                })
                res = json.loads(raw)
                self.assertFalse(res["ok"])
                self.assertEqual(res["written_file"], "")

    def test_summarize_token_savings_not_capped_at_500(self):
        with tempfile.TemporaryDirectory() as td:
            for i in range(505):
                wb.atomic_write_json(
                    os.path.join(td, f"J-{i:04d}.json"),
                    {
                        "job_id": f"J-{i:04d}",
                        "started_at": "2026-12-28T10:00:00",
                        "updated_at": f"2026-12-28T10:00:{i % 60:02d}",
                        "metrics": {"completion_tokens": 10, "prompt_tokens": 20, "cached_tokens": 5},
                    },
                    do_fsync=False,
                )
            stats = mcp.summarize_token_savings(td)
            self.assertEqual(stats["total_jobs"], 505)
            self.assertEqual(stats["saved_output_tokens"], 5050)

    def test_build_worker_cmd_handles_dash_title_and_null_numbers(self):
        cmd = mcp._build_worker_cmd(
            {"title": "-leading-dash", "max_tokens": None, "temperature": None},
            {},
        )
        self.assertIn("--title=-leading-dash", cmd)
        self.assertIn("--max-tokens=0", cmd)
        self.assertIn("--timeout=300", cmd)
        self.assertIn("--temperature=0.3", cmd)


class TestLocalWorkerRegressions(unittest.TestCase):
    def test_parse_receipt_ignores_status_inside_code_block(self):
        output = (
            "```python\n"
            "SAMPLE = '''\n"
            "STATUS: BLOCKED\n"
            "SUMMARY: fake inside code\n"
            "'''\n"
            "```\n\n"
            "STATUS: DONE\n"
            "SUMMARY: real summary\n"
            "CHANGES: a.py\n"
            "CHECKS: unittest ok\n"
            "UNCERTAINTY: none\n"
        )
        status, fields = lw.parse_receipt(output)
        self.assertEqual(status, "DONE")
        self.assertEqual(fields["summary"], "real summary")
        self.assertEqual(fields["changes"], "a.py")

    def test_local_worker_marks_job_failed_when_context_file_missing(self):
        with tempfile.TemporaryDirectory() as td:
            live_dir = Path(td) / "live"
            backend_file = Path(td) / "backend.json"
            wb.atomic_write_json(str(backend_file), {
                "active": "test",
                "live_jobs_dir": str(live_dir),
                "backends": {"test": {"base_url": "http://127.0.0.1:11434", "model_alias": "demo"}},
            })
            task_file = Path(td) / "task.md"
            task_file.write_text("hello", encoding="utf-8")

            rc = lw.main([
                "--task-file", str(task_file),
                "--context-files", str(Path(td) / "missing.py"),
                "--backend-file", str(backend_file),
                "--job-id", "J-missing-ctx",
                "--no-auto-open",
                "--quiet",
            ])
            self.assertEqual(rc, 1)
            job_data = json.loads((live_dir / "J-missing-ctx.json").read_text(encoding="utf-8"))
            self.assertEqual(job_data["state"], "failed")
            self.assertIn("FileNotFoundError", job_data["error"])


class TestAgentConnectorRegressions(unittest.TestCase):
    def test_antigravity_legacy_install_and_uninstall_no_self_pollution(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            legacy = root / ".gemini" / "antigravity"
            legacy.mkdir(parents=True)

            agents = ac.scan_agents(user_home=str(root))
            ag = next(a for a in agents if a["id"] == "antigravity")
            self.assertEqual(Path(ag["config_path"]), legacy / "mcp_config.json")

            res = ac.install_agent(ag["config_path"], ag["format"], mcp_script="/tmp/mcp.py", py_cmd="python", py_args=["-X", "utf8"])
            self.assertTrue(res["ok"])
            rule_res = ac.install_agent_rule("antigravity", user_home=str(root))
            self.assertTrue(rule_res["ok"])

            self.assertFalse((root / ".gemini" / "config").exists())

            agents_after = ac.scan_agents(user_home=str(root))
            ag_after = next(a for a in agents_after if a["id"] == "antigravity")
            self.assertTrue(ag_after["connected"])

            un = ac.uninstall_agent(ag_after["config_path"], ag_after["format"])
            self.assertTrue(un["ok"] and un["removed"])

    def test_toml_remove_preserves_multiline_strings_and_removes_subtables(self):
        with tempfile.TemporaryDirectory() as td:
            cfg = Path(td) / "config.toml"
            cfg.write_text(
                'prompt = """\n[not_a_section]\nkeep me\n"""\n\n'
                '[mcp_servers."loomc"] # comment\n'
                'command = "python"\n'
                'args = ["old.py"]\n\n'
                '[mcp_servers.loomc.env]\n'
                'FOO = "bar"\n\n'
                '[other_section]\n'
                'enabled = true\n',
                encoding="utf-8",
            )
            res = ac.uninstall_agent(str(cfg), "toml")
            self.assertTrue(res["ok"] and res["removed"])
            updated = cfg.read_text(encoding="utf-8")
            self.assertIn("[not_a_section]\nkeep me", updated)
            self.assertIn("[other_section]", updated)
            self.assertNotIn("mcp_servers", updated)

    def test_mask_home_respects_path_boundary(self):
        fake_home = os.path.join(os.sep, "Users", "Ann")
        with mock.patch("os.path.expanduser", side_effect=lambda p: fake_home if p == "~" else p):
            sibling = os.path.join(os.sep, "Users", "Anna", "mcp.json")
            inside = os.path.join(os.sep, "Users", "Ann", ".cursor", "mcp.json")
            self.assertEqual(ac.mask_home(sibling), os.path.normpath(sibling))
            self.assertTrue(ac.mask_home(inside).startswith("~" + os.sep))


class TestBackendDiscoveryRegressions(unittest.TestCase):
    def test_upsert_backend_preserves_existing_fields(self):
        with tempfile.TemporaryDirectory() as td:
            cfg = Path(td) / "backend.json"
            wb.atomic_write_json(str(cfg), {
                "version": 1,
                "active": "my_vllm",
                "backends": {
                    "my_vllm": {
                        "display_name": "My vLLM",
                        "engine": "vllm",
                        "base_url": "http://10.0.0.2:8000",
                        "model_alias": "qwen",
                        "api_key": "secret-token",
                        "api_key_file": "key.txt",
                        "default_max_tokens": 16384,
                        "extra_body": {"top_p": 0.9},
                    }
                },
            })
            bd.upsert_backend(
                str(cfg),
                bid="my_vllm",
                display_name="My vLLM Renamed",
                engine="vllm",
                base_url="http://10.0.0.2:8000/v1/chat/completions",
                model_alias="qwen-2",
            )
            saved = json.loads(cfg.read_text(encoding="utf-8"))["backends"]["my_vllm"]
            self.assertEqual(saved["base_url"], "http://10.0.0.2:8000")
            self.assertEqual(saved["api_key"], "secret-token")
            self.assertEqual(saved["api_key_file"], "key.txt")
            self.assertEqual(saved["default_max_tokens"], 16384)
            self.assertEqual(saved["extra_body"], {"top_p": 0.9})

    def test_discover_does_not_overwrite_saved_backend_with_same_id(self):
        with tempfile.TemporaryDirectory() as td:
            cfg = Path(td) / "backend.json"
            wb.atomic_write_json(str(cfg), {
                "version": 1,
                "active": "ollama",
                "backends": {
                    "ollama": {
                        "display_name": "Remote GPU Ollama",
                        "engine": "ollama",
                        "base_url": "http://192.168.1.99:11434",
                        "model_alias": "qwen2.5-coder",
                    }
                },
            })
            fake_probe = lambda url, **kw: {
                "reachable": False, "loaded": False, "engine": kw.get("engine_hint") or "openai",
                "base_url": url, "models": [], "active_model": "",
                "supports_reasoning_effort": False, "status_info": None, "http_status": None,
            }
            with mock.patch.object(bd, "probe_backend", side_effect=fake_probe):
                found = bd.discover_local_backends(str(cfg), timeout=0.1)
            ol = next(b for b in found if b["id"] == "ollama")
            self.assertEqual(ol["base_url"], "http://192.168.1.99:11434")
            self.assertTrue(ol["is_saved"])
            self.assertTrue(ol["is_active"])


class TestBusAndWorktreeRegressions(unittest.TestCase):
    def test_worker_bus_blocks_job_id_path_traversal(self):
        with tempfile.TemporaryDirectory() as td:
            with self.assertRaises(ValueError):
                wb.request_cancel(td, "../escape")
            with self.assertRaises(ValueError):
                wb.JobRecorder(live_dir=td, job_id="../../evil")

    def test_worktree_version_key_extracts_github_desktop_semver(self):
        p1 = r"C:\Users\u\AppData\Local\GitHubDesktop\app-3.4.9\resources\app\git\cmd\git.exe"
        p2 = r"C:\Users\u\AppData\Local\GitHubDesktop\app-3.4.12\resources\app\git\cmd\git.exe"
        self.assertEqual(wm._version_key(p1), (3, 4, 9))
        self.assertEqual(wm._version_key(p2), (3, 4, 12))
        self.assertGreater(wm._version_key(p2), wm._version_key(p1))

    def test_worktree_rejects_option_injection_in_base_ref(self):
        with self.assertRaises(ValueError):
            wm._validate_ref("--upload-pack=calc")


if __name__ == "__main__":
    unittest.main()
