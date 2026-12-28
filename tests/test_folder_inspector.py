# -*- coding: utf-8 -*-
"""Zero-dependency unittest suite for single-folder local AI engine & port inspection."""

from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

WORKER_DIR = Path(__file__).resolve().parents[1] / "src" / "worker"
if str(WORKER_DIR) not in sys.path:
    sys.path.insert(0, str(WORKER_DIR))

import backend_discovery as bd
import folder_inspector as fi


class TestFolderInspector(unittest.TestCase):
    def test_basalt_non_default_port_from_config(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td) / "my-basalt"
            root.mkdir()
            (root / "start_basalt.cmd").write_text("@echo off\nbasalt.exe serve\n", encoding="utf-8")
            (root / "stop_basalt.cmd").write_text("@echo off\ntaskkill /IM basalt.exe\n", encoding="utf-8")
            (root / "api_key.txt").write_text("sk-test\n", encoding="utf-8")
            (root / "basalt_config.json").write_text(
                json.dumps({"port": 9001, "model_alias": "qwen4-local"}),
                encoding="utf-8",
            )
            info = fi.inspect_backend_folder(str(root))
            self.assertTrue(info["found"])
            self.assertEqual(info["engine"], "basalt")
            self.assertEqual(info["port"], 9001)
            self.assertEqual(info["port_source"], "config")
            self.assertEqual(info["base_url"], "http://127.0.0.1:9001")
            self.assertEqual(info["model_alias"], "qwen4-local")
            self.assertTrue(info["supports_reasoning_effort"])
            self.assertTrue(info["start_cmd"].endswith("start_basalt.cmd"))
            self.assertTrue(info["stop_cmd"].endswith("stop_basalt.cmd"))
            self.assertTrue(info["api_key_file"].endswith("api_key.txt"))

    def test_llamacpp_non_default_port_from_script(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td) / "llama-bin"
            root.mkdir()
            (root / "llama-server.exe").write_bytes(b"")
            (root / "start.bat").write_text("llama-server.exe -m model.gguf --port 8089\n", encoding="utf-8")
            info = fi.inspect_backend_folder(str(root))
            self.assertTrue(info["found"])
            self.assertEqual(info["engine"], "llama.cpp")
            self.assertEqual(info["port"], 8089)
            self.assertEqual(info["port_source"], "script")
            self.assertEqual(info["base_url"], "http://127.0.0.1:8089")

    def test_llamacpp_gguf_without_script_uses_default_port(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td) / "llamacpp"
            root.mkdir()
            (root / "llama-server.exe").write_bytes(b"")
            (root / "qwen.gguf").write_bytes(b"")
            info = fi.inspect_backend_folder(str(root))
            self.assertTrue(info["found"])
            self.assertEqual(info["engine"], "llama.cpp")
            self.assertEqual(info["port"], 8080)
            self.assertEqual(info["port_source"], "default")
            self.assertIn("qwen.gguf", info["start_cmd"])
            self.assertIn("--port 8080", info["start_cmd"])

    def test_ollama_non_default_port_from_env(self):
        with tempfile.TemporaryDirectory() as td:
            root = Path(td) / "Ollama"
            root.mkdir()
            (root / "ollama.exe").write_bytes(b"")
            (root / ".env").write_text("OLLAMA_HOST=127.0.0.1:11435\n", encoding="utf-8")
            info = fi.inspect_backend_folder(str(root))
            self.assertTrue(info["found"])
            self.assertEqual(info["engine"], "ollama")
            self.assertEqual(info["port"], 11435)
            self.assertEqual(info["port_source"], "config")
            self.assertTrue(info["start_cmd"].endswith(" serve"))

    def test_lmstudio_and_jan(self):
        with tempfile.TemporaryDirectory() as td:
            lm = Path(td) / "lm"
            lm.mkdir()
            (lm / "lms.exe").write_bytes(b"")
            info_lm = fi.inspect_backend_folder(str(lm))
            self.assertTrue(info_lm["found"])
            self.assertEqual(info_lm["engine"], "lmstudio")
            self.assertEqual(info_lm["port"], 1234)
            self.assertIn("server start", info_lm["start_cmd"])

            jan = Path(td) / "jan"
            jan.mkdir()
            (jan / "Jan.exe").write_bytes(b"")
            info_jan = fi.inspect_backend_folder(str(jan))
            self.assertTrue(info_jan["found"])
            self.assertEqual(info_jan["engine"], "jan")
            self.assertEqual(info_jan["port"], 1337)

    def test_empty_folder_returns_not_found(self):
        with tempfile.TemporaryDirectory() as td:
            info = fi.inspect_backend_folder(td)
            self.assertFalse(info["found"])
            self.assertEqual(info["engine"], "")

    def test_missing_folder_raises(self):
        with self.assertRaises(FileNotFoundError):
            fi.inspect_backend_folder(str(Path(tempfile.gettempdir()) / "definitely_missing_loomc_dir_xyz"))

    def test_backend_discovery_cli_inspect_and_import_folder(self):
        with tempfile.TemporaryDirectory() as td:
            folder = Path(td) / "custom_srv"
            folder.mkdir()
            (folder / "start_basalt.cmd").write_text("basalt.exe serve --port 9012\n", encoding="utf-8")
            (folder / "api_key.txt").write_text("secret-key\n", encoding="utf-8")
            cfg = Path(td) / "backend.json"

            # Run inspect-folder
            import io
            from contextlib import redirect_stdout
            buf1 = io.StringIO()
            with redirect_stdout(buf1):
                rc1 = bd.main(["--backend-file", str(cfg), "inspect-folder", "--path", str(folder)])
            self.assertEqual(rc1, 0)
            d1 = json.loads(buf1.getvalue())
            self.assertTrue(d1["ok"])
            self.assertEqual(d1["inspect"]["port"], 9012)
            self.assertEqual(d1["inspect"]["port_source"], "script")

            # Run import-folder with override port and --activate
            buf2 = io.StringIO()
            with redirect_stdout(buf2):
                rc2 = bd.main([
                    "--backend-file", str(cfg),
                    "import-folder", "--path", str(folder), "--port", "9020", "--activate",
                ])
            self.assertEqual(rc2, 0)
            d2 = json.loads(buf2.getvalue())
            self.assertTrue(d2["ok"])
            self.assertEqual(d2["profile"]["base_url"], "http://127.0.0.1:9020")
            saved = json.loads(cfg.read_text(encoding="utf-8"))
            self.assertEqual(saved["active"], d2["id"])
            self.assertTrue(saved["backends"][d2["id"]]["api_key_file"].endswith("api_key.txt"))


if __name__ == "__main__":
    unittest.main()
