# -*- coding: utf-8 -*-
"""tests/test_division_rules.py — Unit tests for 4 division-of-labor rule optimizations."""

import json
import os
import sys
import tempfile
import unittest
from unittest.mock import patch, MagicMock

# Add src/worker to sys.path so we can import the modules under test
_WORKER_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "worker")
_WORKER_DIR = os.path.normpath(_WORKER_DIR)
if _WORKER_DIR not in sys.path:
    sys.path.insert(0, _WORKER_DIR)

import local_worker_mcp as mcp
import agent_connector as ac


class TestDecodeSubprocessBytes(unittest.TestCase):
    """Test 1: _decode_subprocess_bytes handles UTF-8, GBK/CP936, and empty bytes."""

    def test_decode_subprocess_bytes_utf8_and_gbk(self):
        # UTF-8 encoded bytes decode correctly
        utf8_raw = "编译成功 UTF-8".encode("utf-8")
        result_utf8 = mcp._decode_subprocess_bytes(utf8_raw)
        self.assertEqual(result_utf8, "编译成功 UTF-8")

        # CP936/GBK encoded bytes decode correctly without replacement characters
        gbk_raw = "error CS1501: 找不到方法重载".encode("cp936")
        result_gbk = mcp._decode_subprocess_bytes(gbk_raw)
        self.assertIn("找不到方法重载", result_gbk)
        self.assertNotIn("\ufffd", result_gbk)

        # Empty bytes return empty string
        self.assertEqual(mcp._decode_subprocess_bytes(b""), "")


class TestInstructionsAndAgentRule(unittest.TestCase):
    """Test 2: MCP instructions and agent rule body cover all five optimizations."""

    def test_instructions_and_agent_rule_cover_five_optimizations(self):
        # --- MCP instructions (balanced) ---
        instructions = mcp.build_mcp_instructions("balanced")
        instructions_lower = instructions.lower()
        self.assertIn("context_files", instructions_lower)
        self.assertIn("<30", instructions_lower)
        self.assertIn(">300", instructions_lower)
        self.assertIn("parallel", instructions_lower)

        # --- Agent rule body (heavy) ---
        rule_body = ac.build_agent_rule_body("heavy")
        self.assertIn("深度主工", rule_body)
        self.assertIn("context_files", rule_body)
        self.assertIn("<30", rule_body)
        self.assertIn(">300", rule_body)
        self.assertIn("并行", rule_body)
        self.assertIn("loomc_guide", rule_body)


class TestLoomcGuideThresholds(unittest.TestCase):
    """Test 3: _tool_loomc_guide returns thresholds, best practices, and correct level."""

    def test_loomc_guide_has_thresholds_and_best_practices(self):
        with tempfile.TemporaryDirectory() as tmpdir:
            prefs_path = os.path.join(tmpdir, "console_prefs.json")
            with open(prefs_path, "w", encoding="utf-8") as fh:
                json.dump({"participation_level": "light"}, fh)

            with patch.object(mcp.wb, "default_prefs_path", return_value=prefs_path):
                raw = mcp._tool_loomc_guide({})

            data = json.loads(raw)

            # participation_level matches the mock
            self.assertEqual(data["participation_level"], "light")

            # anti_overhead_thresholds present with expected keys
            thresholds = data["anti_overhead_thresholds"]
            self.assertIn("direct_cloud_edit", thresholds)
            self.assertIn("dispatch_worker_min", thresholds)
            self.assertIn("local_digest_min", thresholds)

            # best_practices has at least 3 entries
            self.assertGreaterEqual(len(data["best_practices"]), 3)


class TestToolReceiptsParticipationLevel(unittest.TestCase):
    """Test 4: All tool receipts include the live participation_level."""

    def _setup_heavy_env(self, tmpdir):
        """Write prefs with heavy level and return the prefs path."""
        prefs_path = os.path.join(tmpdir, "console_prefs.json")
        with open(prefs_path, "w", encoding="utf-8") as fh:
            json.dump({"participation_level": "heavy"}, fh)
        return prefs_path

    def test_tool_receipts_include_live_participation_level(self):
        with tempfile.TemporaryDirectory() as tmpdir:
            prefs_path = self._setup_heavy_env(tmpdir)

            # --- 4a: _tool_dispatch_local_worker with write_to_file (compact receipt) ---
            with patch.object(mcp.wb, "default_prefs_path", return_value=prefs_path), \
                 patch.object(mcp.wb, "default_backend_file", return_value=os.path.join(tmpdir, "backends.json")), \
                 patch.object(mcp.wb, "default_live_dir", return_value=tmpdir), \
                 patch.object(mcp.wb, "load_backend_config", return_value={"base_url": "http://localhost:11434", "live_jobs_dir": tmpdir}), \
                 patch.object(mcp.wb, "load_api_key", return_value=""), \
                 patch.object(mcp.wb, "notify_console_dispatch"), \
                 patch.object(mcp.wb, "record_verify"), \
                 patch.object(mcp.wb, "infer_project_name", return_value=""), \
                 patch.object(mcp, "ensure_backend_ready", return_value=(True, "mock")), \
                 patch.object(mcp, "_run_local_worker", return_value=(0, "```python\nprint('ok')\n```", "", {"job_id": "j1", "status": "DONE", "completion_tokens": 100})):

                target_file = os.path.join(tmpdir, "output.py")
                raw_compact = mcp._tool_dispatch_local_worker({
                    "task": "write hello",
                    "write_to_file": target_file,
                    "return_content": False,
                })
                data_compact = json.loads(raw_compact)
                self.assertEqual(data_compact.get("participation_level"), "heavy",
                                 "Compact receipt should include participation_level=heavy")

            # --- 4b: _tool_dispatch_local_worker default content receipt ---
            with patch.object(mcp.wb, "default_prefs_path", return_value=prefs_path), \
                 patch.object(mcp.wb, "default_backend_file", return_value=os.path.join(tmpdir, "backends.json")), \
                 patch.object(mcp.wb, "default_live_dir", return_value=tmpdir), \
                 patch.object(mcp.wb, "load_backend_config", return_value={"base_url": "http://localhost:11434", "live_jobs_dir": tmpdir}), \
                 patch.object(mcp.wb, "load_api_key", return_value=""), \
                 patch.object(mcp.wb, "notify_console_dispatch"), \
                 patch.object(mcp.wb, "record_verify"), \
                 patch.object(mcp.wb, "infer_project_name", return_value=""), \
                 patch.object(mcp, "ensure_backend_ready", return_value=(True, "mock")), \
                 patch.object(mcp, "_run_local_worker", return_value=(0, "```python\nprint('hello')\n```", "", {"job_id": "j2", "status": "DONE", "completion_tokens": 50})):

                raw_content = mcp._tool_dispatch_local_worker({
                    "task": "say hello",
                })
                data_content = json.loads(raw_content)
                self.assertEqual(data_content.get("participation_level"), "heavy",
                                 "Content receipt should include participation_level=heavy")

            # --- 4c: _tool_local_digest ---
            with patch.object(mcp.wb, "default_prefs_path", return_value=prefs_path), \
                 patch.object(mcp.wb, "default_backend_file", return_value=os.path.join(tmpdir, "backends.json")), \
                 patch.object(mcp.wb, "default_live_dir", return_value=tmpdir), \
                 patch.object(mcp.wb, "load_backend_config", return_value={"base_url": "http://localhost:11434", "live_jobs_dir": tmpdir}), \
                 patch.object(mcp.wb, "load_api_key", return_value=""), \
                 patch.object(mcp.wb, "notify_console_dispatch"), \
                 patch.object(mcp.wb, "infer_project_name", return_value=""), \
                 patch.object(mcp, "ensure_backend_ready", return_value=(True, "mock")), \
                 patch.object(mcp, "_run_local_worker", return_value=(0, "Summary: file looks good", "", {"job_id": "j3", "prompt_tokens": 200})):

                raw_digest = mcp._tool_local_digest({
                    "files": [os.path.join(tmpdir, "dummy.py")],
                    "question": "what is this?",
                })
                data_digest = json.loads(raw_digest)
                self.assertEqual(data_digest.get("participation_level"), "heavy",
                                 "Digest receipt should include participation_level=heavy")

            # --- 4d: _tool_local_worker_status ---
            with patch.object(mcp.wb, "default_prefs_path", return_value=prefs_path), \
                 patch.object(mcp.wb, "default_backend_file", return_value=os.path.join(tmpdir, "backends.json")), \
                 patch.object(mcp.wb, "default_live_dir", return_value=tmpdir), \
                 patch.object(mcp.wb, "load_backend_config", return_value={"base_url": "http://localhost:11434", "live_jobs_dir": tmpdir}), \
                 patch.object(mcp.wb, "load_api_key", return_value=""), \
                 patch.object(mcp.wb, "list_jobs", return_value=[]):

                raw_status = mcp._tool_local_worker_status({})
                data_status = json.loads(raw_status)
                self.assertEqual(data_status.get("participation_level"), "heavy",
                                 "Status receipt should include participation_level=heavy")

    def test_digest_default_2048_and_truncated_and_honest_failed_dispatch(self):
        # Schema check
        dig_tool = next(t for t in mcp.TOOLS if t["name"] == "local_digest")
        self.assertEqual(dig_tool["inputSchema"]["properties"]["max_tokens"]["default"], 2048)

        with tempfile.TemporaryDirectory() as tmpdir:
            captured_cmds = []

            def fake_run(cmd_base, task_text, extra_args, timeout_sec=None):
                captured_cmds.append(list(cmd_base))
                return (0, "partial digest", "", {"job_id": "j-dig", "prompt_tokens": 5000, "finish_reason": "length"})

            with patch.object(mcp.wb, "load_backend_config", return_value={"base_url": "http://localhost:11434", "live_jobs_dir": tmpdir}), \
                 patch.object(mcp, "ensure_backend_ready", return_value=(True, "mock")), \
                 patch.object(mcp, "_run_local_worker", side_effect=fake_run):
                raw_dig = mcp._tool_local_digest({"files": [os.path.join(tmpdir, "big.py")], "question": "sum"})
                d = json.loads(raw_dig)
                self.assertTrue(d["ok"])
                self.assertTrue(d.get("truncated"))
                self.assertIn("--max-tokens=2048", captured_cmds[0])

            # Failed dispatch (missing code fence -> ok=False) must report saved_output_tokens=0 and non-duplicated error/verify_tail
            target_file = os.path.join(tmpdir, "fail.py")
            with patch.object(mcp.wb, "load_backend_config", return_value={"base_url": "http://localhost:11434", "live_jobs_dir": tmpdir}), \
                 patch.object(mcp, "ensure_backend_ready", return_value=(True, "mock")), \
                 patch.object(mcp, "_run_local_worker", return_value=(0, "plain text without fence", "", {"job_id": "j-fail", "status": "DONE", "completion_tokens": 1234})):
                raw_fail = mcp._tool_dispatch_local_worker({"task": "write", "write_to_file": target_file})
                f = json.loads(raw_fail)
                self.assertFalse(f["ok"])
                self.assertEqual(f["saved_output_tokens"], 0)
                self.assertEqual(f["local_completion_tokens"], 1234)
                self.assertEqual(f.get("verify_tail", ""), "")
                self.assertTrue(len(f["error"]) > 0)


if __name__ == "__main__":
    unittest.main()