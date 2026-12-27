# -*- coding: utf-8 -*-
import http.server
import json
import os
import sys
import tempfile
import threading
import unittest

WORKER_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "src", "worker"))
if WORKER_DIR not in sys.path:
    sys.path.insert(0, WORKER_DIR)

import backend_discovery as bd


def _start_mock_server(handler_cls):
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), handler_cls)
    port = srv.server_address[1]
    t = threading.Thread(target=srv.serve_forever, daemon=True)
    t.start()
    return srv, f"http://127.0.0.1:{port}"


class _OllamaHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        if self.path == "/api/tags":
            body = json.dumps({"models": [{"name": "qwen2.5-coder:7b"}, {"name": "llama3.1:8b"}]}).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(body)
        else:
            self.send_response(404)
            self.end_headers()


class _VllmEmptyHealthHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        if self.path == "/health":
            self.send_response(200)
            self.end_headers()
        else:
            self.send_response(404)
            self.end_headers()


class _BasaltHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        if self.path == "/v1/models":
            body = json.dumps({"data": [{"id": "qwen4-worker"}]}).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(body)
        elif self.path == "/v1/status":
            body = json.dumps({"loaded": True, "cache_max_tokens": 262144, "machine": {}}).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(body)
        else:
            self.send_response(404)
            self.end_headers()


class BackendDiscoveryTest(unittest.TestCase):
    def test_probe_ollama_tags(self):
        srv, url = _start_mock_server(_OllamaHandler)
        try:
            res = bd.probe_backend(url, engine_hint="ollama", timeout=1.5)
            self.assertTrue(res["reachable"])
            self.assertTrue(res["loaded"])
            self.assertEqual(res["engine"], "ollama")
            self.assertIn("qwen2.5-coder:7b", res["models"])
        finally:
            srv.shutdown()
            srv.server_close()

    def test_probe_vllm_empty_health(self):
        srv, url = _start_mock_server(_VllmEmptyHealthHandler)
        try:
            res = bd.probe_backend(url, timeout=1.5)
            self.assertTrue(res["reachable"])
            self.assertTrue(res["loaded"])
        finally:
            srv.shutdown()
            srv.server_close()

    def test_probe_basalt_status(self):
        srv, url = _start_mock_server(_BasaltHandler)
        try:
            res = bd.probe_backend(url, engine_hint="basalt", timeout=1.5)
            self.assertTrue(res["reachable"])
            self.assertTrue(res["loaded"])
            self.assertEqual(res["engine"], "basalt")
            self.assertTrue(res["supports_reasoning_effort"])
            self.assertEqual(res["active_model"], "qwen4-worker")
        finally:
            srv.shutdown()
            srv.server_close()

    def test_upsert_select_remove_and_bootstrap(self):
        with tempfile.TemporaryDirectory() as td:
            cfg = os.path.join(td, "backend.json")
            up = bd.upsert_backend(cfg, "local-1", "Local One", "openai", "http://127.0.0.1:9000/v1", "m1", activate=True)
            self.assertTrue(up["ok"])
            self.assertEqual(up["profile"]["base_url"], "http://127.0.0.1:9000")

            sel = bd.select_backend(cfg, "local-1", model_alias="m2")
            self.assertEqual(sel["profile"]["model_alias"], "m2")

            boot = bd.bootstrap_default_backend(cfg)
            self.assertFalse(boot["created"])

            rm = bd.remove_backend(cfg, "local-1")
            self.assertTrue(rm["ok"])


if __name__ == "__main__":
    unittest.main()
