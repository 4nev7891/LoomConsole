# -*- coding: utf-8 -*-
import json
import os
import sys
import tempfile
import unittest

WORKER_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "src", "worker"))
if WORKER_DIR not in sys.path:
    sys.path.insert(0, WORKER_DIR)

import agent_connector as ac


class AgentConnectorTest(unittest.TestCase):
    def test_seven_builtin_platforms_including_gemini_cli(self):
        with tempfile.TemporaryDirectory() as td:
            agents = ac.get_builtin_agents(td)
            ids = {a["id"] for a in agents}
            self.assertEqual(len(agents), 7)
            for req in ("antigravity", "codex", "claude-code", "cursor", "windsurf", "dsh", "gemini-cli"):
                self.assertIn(req, ids)

    def test_install_uninstall_json_and_toml_with_backup(self):
        with tempfile.TemporaryDirectory() as td:
            jpath = os.path.join(td, "mcp_config.json")
            with open(jpath, "w", encoding="utf-8") as fh:
                json.dump({"mcpServers": {"other": {"command": "node", "args": []}}}, fh)
            r1 = ac.install_agent(jpath, "json", mcp_script=r"C:\app\worker\local_worker_mcp.py", py_cmd="py", py_args=["-3", "-X", "utf8"])
            self.assertTrue(r1["ok"])
            self.assertTrue(os.path.isfile(jpath + ".bak"))
            with open(jpath, "r", encoding="utf-8") as fh:
                data = json.load(fh)
            self.assertIn("other", data["mcpServers"])
            self.assertIn("local_worker", data["mcpServers"])

            r2 = ac.uninstall_agent(jpath, "json")
            self.assertTrue(r2["ok"])
            with open(jpath, "r", encoding="utf-8") as fh:
                data2 = json.load(fh)
            self.assertIn("other", data2["mcpServers"])
            self.assertNotIn("local_worker", data2["mcpServers"])

            tpath = os.path.join(td, "config.toml")
            with open(tpath, "w", encoding="utf-8") as fh:
                fh.write('[other]\nkey = "val"\n')
            t1 = ac.install_agent(tpath, "toml", mcp_script=r"C:\app\worker\local_worker_mcp.py", py_cmd="py", py_args=["-3", "-X", "utf8"])
            self.assertTrue(t1["ok"])
            with open(tpath, "r", encoding="utf-8") as fh:
                txt = fh.read()
            self.assertIn("[mcp_servers.local_worker]", txt)
            self.assertTrue(ac._toml_connected(txt))
            t2 = ac.uninstall_agent(tpath, "toml")
            self.assertTrue(t2["ok"])
            with open(tpath, "r", encoding="utf-8") as fh:
                txt2 = fh.read()
            self.assertNotIn("[mcp_servers.local_worker]", txt2)
            self.assertIn("[other]", txt2)

    def test_detect_python_cmd_avoids_windowsapps(self):
        cmd, args = ac.detect_python_cmd()
        self.assertNotIn("windowsapps", cmd.lower())
        self.assertIn("-X", args)
        self.assertIn("utf8", args)

    def test_empty_json_file_handled_gracefully(self):
        with tempfile.TemporaryDirectory() as td:
            jpath = os.path.join(td, "empty_mcp.json")
            with open(jpath, "w", encoding="utf-8") as fh:
                fh.write("")
            res = ac.install_agent(jpath, "json", mcp_script=r"C:\app\worker\local_worker_mcp.py", py_cmd="py", py_args=["-3", "-X", "utf8"])
            self.assertTrue(res["ok"])
            with open(jpath, "r", encoding="utf-8") as fh:
                self.assertIn("local_worker", json.load(fh)["mcpServers"])

    def test_prompt_and_mask_home(self):
        self.assertIn("local_worker", ac.AGENT_GUIDE_PROMPT)
        home = os.path.expanduser("~")
        masked = ac.mask_home(os.path.join(home, ".codex", "config.toml"))
        self.assertTrue(masked.startswith("~"))


if __name__ == "__main__":
    unittest.main()
