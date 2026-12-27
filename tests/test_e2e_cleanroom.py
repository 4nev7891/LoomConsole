# -*- coding: utf-8 -*-
"""End-to-end clean-room test: mock OpenAI SSE server -> local_worker_mcp -> live JSON & focus trigger."""
import http.server
import json
import os
import sys
import tempfile
import threading
import unittest
from unittest import mock

WORKER_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "src", "worker"))
if WORKER_DIR not in sys.path:
    sys.path.insert(0, WORKER_DIR)

import backend_discovery as bd
import local_worker_mcp as mcp
import worker_bus as wb


class _MockSseServer(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        if self.path == "/v1/models":
            body = json.dumps({"data": [{"id": "mock-coder-7b"}]}).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(body)
        else:
            self.send_response(404)
            self.end_headers()

    def do_POST(self):
        if self.path == "/v1/chat/completions":
            length = int(self.headers.get("Content-Length", "0"))
            _ = self.rfile.read(length)
            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.end_headers()
            chunks = [
                {"choices": [{"delta": {"reasoning_content": "thinking..."}}]},
                {"choices": [{"delta": {"content": "```python\ndef add(a, b):\n    return a + b\n```\n"}}]},
                {"choices": [{"delta": {"content": "STATUS: DONE\nSUMMARY: ok\nCHANGES: calc.py\nCHECKS: ok\nUNCERTAINTY: none\n"}}]},
                {"usage": {"prompt_tokens": 120, "completion_tokens": 45, "prompt_tokens_details": {"cached_tokens": 60}}},
            ]
            for ch in chunks:
                self.wfile.write(("data: " + json.dumps(ch) + "\n\n").encode("utf-8"))
            self.wfile.write(b"data: [DONE]\n\n")
            self.wfile.flush()
        else:
            self.send_response(404)
            self.end_headers()


class EndToEndCleanRoomTest(unittest.TestCase):
    def test_full_mcp_dispatch_writes_file_verifies_and_emits_live_job(self):
        srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), _MockSseServer)
        url = f"http://127.0.0.1:{srv.server_address[1]}"
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        try:
            with tempfile.TemporaryDirectory() as data_dir, tempfile.TemporaryDirectory() as proj_dir:
                os.makedirs(os.path.join(proj_dir, ".git"), exist_ok=True)
                cfg_path = os.path.join(data_dir, "backend.json")
                bd.upsert_backend(cfg_path, "mock", "Mock Local", "openai", url, "auto", activate=True)

                target_py = os.path.join(proj_dir, "calc.py")
                with mock.patch.dict(os.environ, {
                    "LOCAL_AI_CONSOLE_DATA": data_dir,
                    "LOCAL_AI_CONSOLE_NO_AUTO_OPEN": "1",
                }):
                    raw = mcp._tool_dispatch_local_worker({
                        "task": "实现 add(a, b)",
                        "caller": "antigravity",
                        "title": "实现加法函数",
                        "write_to_file": target_py,
                        "verify_cmd": "py -3 -c \"import calc; assert calc.add(2, 3) == 5\"",
                        "verify_cwd": proj_dir,
                    })
                    res = json.loads(raw)
                    self.assertTrue(res["ok"], res)
                    self.assertTrue(res["verify_passed"], res)
                    self.assertEqual(res["saved_output_tokens"], 45)
                    self.assertTrue(os.path.isfile(target_py))

                    jobs = wb.list_jobs(wb.default_live_dir(data_dir))
                    self.assertEqual(len(jobs), 1)
                    j = jobs[0]
                    self.assertEqual(j["caller"], "antigravity")
                    self.assertEqual(j["title"], "实现加法函数")
                    self.assertEqual(j["model"], "mock-coder-7b")
                    self.assertEqual(j["verify"]["result"], "pass")
                    self.assertEqual(j["metrics"]["cached_tokens"], 60)
                    self.assertIn("thinking...", j["reasoning"])
        finally:
            srv.shutdown()
            srv.server_close()


if __name__ == "__main__":
    unittest.main()
