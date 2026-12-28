# -*- coding: utf-8 -*-
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

WORKER_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "src", "worker"))
if WORKER_DIR not in sys.path:
    sys.path.insert(0, WORKER_DIR)

import local_worker_mcp as mcp


class LocalWorkerMcpTest(unittest.TestCase):
    def test_initialize_has_instructions_and_prompts(self):
        resp = mcp.handle_rpc_message({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {}})
        res = resp["result"]
        self.assertEqual(res["serverInfo"]["name"], "loomc")
        self.assertIn("LoomC", res["instructions"])
        self.assertIn("instructions", res)
        self.assertTrue(len(res["instructions"]) > 50)
        self.assertIn("prompts", res["capabilities"])

        p_list = mcp.handle_rpc_message({"jsonrpc": "2.0", "id": 2, "method": "prompts/list", "params": {}})
        names = [p["name"] for p in p_list["result"]["prompts"]]
        self.assertIn("delegate_work_order", names)
        self.assertIn("digest_large_files", names)

        p_get = mcp.handle_rpc_message({
            "jsonrpc": "2.0", "id": 3, "method": "prompts/get",
            "params": {"name": "delegate_work_order", "arguments": {"goal": "实现排序"}},
        })
        self.assertIn("实现排序", p_get["result"]["messages"][0]["content"]["text"])

    def test_build_worker_cmd_preserves_project_with_write_to_file(self):
        with tempfile.TemporaryDirectory() as td:
            repo = os.path.join(td, "my-cool-repo")
            os.makedirs(os.path.join(repo, ".git"), exist_ok=True)
            target = os.path.join(repo, "out.py")
            ctx = os.path.join(repo, "ref.py")
            cmd = mcp._build_worker_cmd({
                "caller": "codex",
                "write_to_file": target,
                "verify_cwd": repo,
                "context_files": [ctx],
            }, {})
            self.assertIn("--project", cmd)
            idx = cmd.index("--project")
            self.assertEqual(cmd[idx + 1], "my-cool-repo")

    def test_write_to_file_refuses_overwrite_on_blocked_or_error(self):
        with tempfile.TemporaryDirectory() as td:
            target = os.path.join(td, "important.py")
            with open(target, "w", encoding="utf-8") as fh:
                fh.write("ORIGINAL_CONTENT\n")

            with mock.patch("local_worker_mcp.ensure_backend_ready", return_value=(True, "ok")):
                with mock.patch(
                    "local_worker_mcp._run_local_worker",
                    return_value=(0, "Need info\nSTATUS: BLOCKED\n", "", {"job_id": "J-1", "status": "BLOCKED"}),
                ):
                    raw = mcp._tool_dispatch_local_worker({
                        "task": "edit file",
                        "write_to_file": target,
                        "open_console": False,
                    })
            parsed = json.loads(raw)
            self.assertEqual(parsed["written_file"], "")
            with open(target, "r", encoding="utf-8") as fh:
                self.assertEqual(fh.read(), "ORIGINAL_CONTENT\n")

            with mock.patch("local_worker_mcp.ensure_backend_ready", return_value=(True, "ok")):
                with mock.patch(
                    "local_worker_mcp._run_local_worker",
                    return_value=(1, "", "HTTP 500 error", {"job_id": "J-2"}),
                ):
                    raw2 = mcp._tool_dispatch_local_worker({
                        "task": "edit file",
                        "write_to_file": target,
                        "open_console": False,
                    })
            parsed2 = json.loads(raw2)
            self.assertFalse(parsed2["ok"])
            with open(target, "r", encoding="utf-8") as fh:
                self.assertEqual(fh.read(), "ORIGINAL_CONTENT\n")

    def test_extract_code_block_and_auto_retry(self):
        code = mcp.extract_code_block("Here:\n```python\nprint(1)\n```\nSTATUS: DONE\n")
        self.assertEqual(code, "print(1)")

        with tempfile.TemporaryDirectory() as td:
            target = os.path.join(td, "calc.py")
            responses = [
                (0, "```python\nVALUE = 1\n```\nSTATUS: DONE\n", "", {"job_id": "J-a", "status": "DONE", "completion_tokens": 10}),
                (0, "```python\nVALUE = 2\n```\nSTATUS: DONE\n", "", {"job_id": "J-b", "status": "DONE", "completion_tokens": 12}),
            ]
            with mock.patch("local_worker_mcp.ensure_backend_ready", return_value=(True, "ok")):
                with mock.patch("local_worker_mcp._run_local_worker", side_effect=responses):
                    raw = mcp._tool_dispatch_local_worker({
                        "task": "write VALUE=2",
                        "write_to_file": target,
                        "verify_cmd": "py -3 -B -c \"import importlib, calc; importlib.invalidate_caches(); assert calc.VALUE == 2\"",
                        "verify_cwd": td,
                        "auto_retry": 1,
                        "open_console": False,
                    })
            parsed = json.loads(raw)
            self.assertTrue(parsed["ok"])
            self.assertTrue(parsed["verify_passed"])
            self.assertEqual(parsed["retries_used"], 1)

    def test_all_tool_descriptions_mention_loomc(self):
        self.assertIn("loomc", mcp.MCP_INSTRUCTIONS.lower())
        for tool in mcp.TOOLS:
            self.assertIn("loomc", tool["description"].lower(), f"missing loomc in {tool['name']}")

    def test_loomc_guide_and_dynamic_participation_level(self):
        with tempfile.TemporaryDirectory() as td:
            prefs = os.path.join(td, "console_prefs.json")
            with open(prefs, "w", encoding="utf-8") as fh:
                json.dump({"participation_level": "heavy"}, fh)
            with mock.patch.dict(os.environ, {"LOOMC_DATA": td}):
                resp = mcp.handle_rpc_message({"jsonrpc": "2.0", "id": 10, "method": "initialize", "params": {}})
                self.assertIn("heavy", resp["result"]["instructions"])
                raw = mcp._tool_loomc_guide({})
                guide = json.loads(raw)
                self.assertEqual(guide["participation_level"], "heavy")
                self.assertTrue(len(guide["delegate_to_loomc"]) >= 2)
                self.assertIn("write_code_or_tests", guide["quick_recipes"])

    def test_extract_code_block_unclosed_fence_and_truncation_guard(self):
        code, unclosed = mcp.extract_code_block_checked("```python\nx = 1\n")
        self.assertEqual(code, "x = 1")
        self.assertTrue(unclosed)
        self.assertEqual(mcp.extract_code_block("```python\nx = 1\n"), "x = 1")

        with tempfile.TemporaryDirectory() as td:
            target = os.path.join(td, "keep.py")
            with open(target, "w", encoding="utf-8") as fh:
                fh.write("SAFE = True\n")

            with mock.patch("local_worker_mcp.ensure_backend_ready", return_value=(True, "ok")):
                with mock.patch(
                    "local_worker_mcp._run_local_worker",
                    return_value=(0, "```python\nBROKEN = 1\n", "", {"job_id": "J-trunc", "status": None, "finish_reason": "length"}),
                ):
                    raw = mcp._tool_dispatch_local_worker({
                        "task": "write module",
                        "write_to_file": target,
                        "open_console": False,
                    })
            parsed = json.loads(raw)
            self.assertFalse(parsed["verify_passed"])
            self.assertEqual(parsed["written_file"], "")
            with open(target, "r", encoding="utf-8") as fh:
                self.assertEqual(fh.read(), "SAFE = True\n")


if __name__ == "__main__":
    unittest.main()
