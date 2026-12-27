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
            self.assertIn("loomc", data["mcpServers"])
            self.assertNotIn("local_worker", data["mcpServers"])

            r2 = ac.uninstall_agent(jpath, "json")
            self.assertTrue(r2["ok"])
            with open(jpath, "r", encoding="utf-8") as fh:
                data2 = json.load(fh)
            self.assertIn("other", data2["mcpServers"])
            self.assertNotIn("loomc", data2["mcpServers"])

            tpath = os.path.join(td, "config.toml")
            with open(tpath, "w", encoding="utf-8") as fh:
                fh.write('[other]\nkey = "val"\n')
            t1 = ac.install_agent(tpath, "toml", mcp_script=r"C:\app\worker\local_worker_mcp.py", py_cmd="py", py_args=["-3", "-X", "utf8"])
            self.assertTrue(t1["ok"])
            with open(tpath, "r", encoding="utf-8") as fh:
                txt = fh.read()
            self.assertIn("[mcp_servers.loomc]", txt)
            self.assertNotIn("[mcp_servers.local_worker]", txt)
            self.assertTrue(ac._toml_connected(txt))
            t2 = ac.uninstall_agent(tpath, "toml")
            self.assertTrue(t2["ok"])
            with open(tpath, "r", encoding="utf-8") as fh:
                txt2 = fh.read()
            self.assertNotIn("[mcp_servers.loomc]", txt2)
            self.assertIn("[other]", txt2)

    def test_legacy_local_worker_migrated_without_duplicates(self):
        with tempfile.TemporaryDirectory() as td:
            jpath = os.path.join(td, "legacy.json")
            with open(jpath, "w", encoding="utf-8") as fh:
                json.dump({
                    "mcpServers": {
                        "local_worker": {"command": "py", "args": ["old.py"]},
                        "local-worker": {"command": "py", "args": ["older.py"]},
                        "keep_me": {"command": "node", "args": []},
                    }
                }, fh)
            res = ac.install_agent(jpath, "json", mcp_script=r"C:\app\local_worker_mcp.py", py_cmd="py", py_args=["-3", "-X", "utf8"])
            self.assertTrue(res["ok"])
            with open(jpath, "r", encoding="utf-8") as fh:
                srvs = json.load(fh)["mcpServers"]
            self.assertEqual(set(srvs.keys()), {"keep_me", "loomc"})

            tpath = os.path.join(td, "legacy.toml")
            with open(tpath, "w", encoding="utf-8") as fh:
                fh.write('[other]\nx = 1\n\n[mcp_servers.local_worker]\ncommand = "py"\nargs = ["old.py"]\n\n[mcp_servers.local-worker]\ncommand = "py"\nargs = ["older.py"]\n')
            tres = ac.install_agent(tpath, "toml", mcp_script=r"C:\app\local_worker_mcp.py", py_cmd="py", py_args=["-3", "-X", "utf8"])
            self.assertTrue(tres["ok"])
            with open(tpath, "r", encoding="utf-8") as fh:
                txt = fh.read()
            self.assertEqual(txt.count("[mcp_servers.loomc]"), 1)
            self.assertNotIn("local_worker]", txt)
            self.assertNotIn("local-worker]", txt)
            self.assertIn("[other]", txt)

    def test_install_uninstall_agent_rules(self):
        with tempfile.TemporaryDirectory() as td:
            # Antigravity plugin rule
            r1 = ac.install_agent_rule("antigravity", user_home=td)
            self.assertTrue(r1["ok"])
            rule_file = os.path.join(td, ".gemini", "config", "plugins", "loomc-router", "rules", "AGENTS.md")
            manifest_file = os.path.join(td, ".gemini", "config", "plugins", "loomc-router", "plugin.json")
            self.assertTrue(os.path.isfile(rule_file))
            self.assertTrue(os.path.isfile(manifest_file))
            u1 = ac.uninstall_agent_rule("antigravity", user_home=td)
            self.assertTrue(u1["ok"])
            self.assertFalse(os.path.exists(rule_file))

            # Codex managed block preserves user content & stays idempotent
            codex_agents = os.path.join(td, ".codex", "AGENTS.md")
            os.makedirs(os.path.dirname(codex_agents), exist_ok=True)
            with open(codex_agents, "w", encoding="utf-8") as fh:
                fh.write("# My Custom Codex Rules\nKeep this line.\n")
            c1 = ac.install_agent_rule("codex", user_home=td)
            c2 = ac.install_agent_rule("codex", user_home=td)
            self.assertTrue(c1["ok"] and c2["ok"])
            with open(codex_agents, "r", encoding="utf-8") as fh:
                content = fh.read()
            self.assertIn("Keep this line.", content)
            self.assertEqual(content.count(ac.RULE_MARKER_START), 1)
            uc = ac.uninstall_agent_rule("codex", user_home=td)
            self.assertTrue(uc["ok"])
            with open(codex_agents, "r", encoding="utf-8") as fh:
                after = fh.read()
            self.assertIn("Keep this line.", after)
            self.assertNotIn(ac.RULE_MARKER_START, after)

            # Empty user file is deleted cleanly on uninstall
            gem_md = os.path.join(td, ".gemini", "GEMINI.md")
            g1 = ac.install_agent_rule("gemini-cli", user_home=td)
            self.assertTrue(g1["ok"] and os.path.isfile(gem_md))
            gu = ac.uninstall_agent_rule("gemini-cli", user_home=td)
            self.assertTrue(gu["ok"] and not os.path.exists(gem_md))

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
                self.assertIn("loomc", json.load(fh)["mcpServers"])

    def test_prompt_and_mask_home(self):
        self.assertIn("loomc", ac.AGENT_GUIDE_PROMPT.lower())
        home = os.path.expanduser("~")
        masked = ac.mask_home(os.path.join(home, ".codex", "config.toml"))
        self.assertTrue(masked.startswith("~"))


if __name__ == "__main__":
    unittest.main()
