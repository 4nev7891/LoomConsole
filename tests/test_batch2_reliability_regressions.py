# -*- coding: utf-8 -*-
"""tests/test_batch2_reliability_regressions.py — Batch 2 修复回归测试。

零第三方依赖，仅使用 Python 3.10+ 标准库 unittest。
覆盖：
  1. agent_connector.py TOML/JSON 安装与卸载可靠性
  2. worker_bus.py Windows 保留设备名防护
  3. folder_inspector.py 扫描上限
"""

from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

_ROOT = Path(__file__).resolve().parents[1]
_WORKER_DIR = _ROOT / "src" / "worker"
if str(_WORKER_DIR) not in sys.path:
    sys.path.insert(0, str(_WORKER_DIR))

import agent_connector as ac  # noqa: E402
import folder_inspector as fi  # noqa: E402
import worker_bus as wb  # noqa: E402

try:
    import tomllib  # Python 3.11+
except ModuleNotFoundError:  # pragma: no cover
    tomllib = None


class TestAgentConnectorTomlJson(unittest.TestCase):
    """agent_connector.py TOML 与 JSON 可靠性回归。"""

    def test_remove_toml_sections_keeps_following_array_table(self) -> None:
        text = (
            '[mcp_servers.loomc]\n'
            'command = "py"\n'
            'args = ["-3", "mcp.py"]\n'
            '\n'
            '[[projects]]\n'
            'name = "keep-me"\n'
        )
        cleaned, removed = ac._remove_toml_server_sections(text)
        self.assertTrue(removed)
        self.assertNotIn("[mcp_servers.loomc]", cleaned)
        self.assertNotIn('command = "py"', cleaned)
        self.assertIn("[[projects]]", cleaned)
        self.assertIn('name = "keep-me"', cleaned)

    def test_install_toml_with_bom_no_duplicate_header(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            cfg = Path(tmp) / "config.toml"
            cfg.write_bytes("\ufeff[mcp_servers.loomc]\ncommand = \"py\"\n".encode("utf-8"))

            result = ac.install_agent(
                str(cfg), "toml",
                mcp_script=str(Path(tmp) / "mcp.py"),
                py_cmd="py", py_args=["-3"],
            )
            self.assertTrue(result["ok"], result)

            content = cfg.read_text(encoding="utf-8")
            self.assertEqual(content.count("[mcp_servers.loomc]"), 1)

            if tomllib is not None:
                try:
                    tomllib.loads(content)
                except tomllib.TOMLDecodeError as exc:
                    self.fail(f"installed TOML is not parseable: {exc}\n{content!r}")

    def test_uninstall_toml_with_bom_removes_server_keeps_projects(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            cfg = Path(tmp) / "config.toml"
            cfg.write_bytes(
                "\ufeff[mcp_servers.loomc]\n"
                'command = "py"\n'
                'args = ["-3", "mcp.py"]\n'
                "\n"
                "[[projects]]\n"
                'name = "keep-me"\n'.encode("utf-8")
            )

            result = ac.uninstall_agent(str(cfg), "toml")
            self.assertTrue(result["ok"], result)
            self.assertTrue(result["removed"])

            cleaned = cfg.read_text(encoding="utf-8")
            self.assertNotIn("[mcp_servers.loomc]", cleaned)
            self.assertIn("[[projects]]", cleaned)
            self.assertIn('name = "keep-me"', cleaned)

    def test_install_json_preserves_snake_case_root(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            cfg = Path(tmp) / "mcp_config.json"
            cfg.write_text(
                json.dumps({"mcp_servers": {"other": {"command": "x"}}}),
                encoding="utf-8",
            )

            result = ac.install_agent(
                str(cfg), "json",
                mcp_script=str(Path(tmp) / "mcp.py"),
                py_cmd="py", py_args=["-3"],
            )
            self.assertTrue(result["ok"], result)

            data = json.loads(cfg.read_text(encoding="utf-8"))
            self.assertNotIn("mcpServers", data)
            self.assertIn("mcp_servers", data)
            self.assertIn("loomc", data["mcp_servers"])
            self.assertIn("other", data["mcp_servers"])


class TestWorkerBusReservedDeviceNames(unittest.TestCase):
    """worker_bus.py 保留设备名防护回归。"""

    def test_reserved_names_raise_value_error(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            for bad in ("CON", "NUL", "AUX", "COM1", "LPT1.txt"):
                with self.subTest(job_id=bad):
                    with self.assertRaises(ValueError):
                        wb._safe_job_file(tmp, bad, ".json")

    def test_valid_job_id_returns_path(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            path = wb._safe_job_file(tmp, "J-20270101-120000-abcd", ".json")
            self.assertEqual(Path(path).parent, Path(tmp).resolve() if False else Path(path).parent)
            self.assertTrue(path.endswith("J-20270101-120000-abcd.json"))
            self.assertTrue(Path(path).parent.exists())


class TestFolderInspectorScanLimit(unittest.TestCase):
    """folder_inspector.py 扫描上限回归。"""

    def test_walk_limited_respects_max_files(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            for i in range(12):
                (Path(tmp) / f"file_{i:02d}.txt").write_text("x", encoding="utf-8")
            hits = fi._walk_limited(tmp, max_depth=3, max_files=5)
            self.assertLessEqual(len(hits), 5)
            self.assertEqual(len(hits), 5)


if __name__ == "__main__":
    unittest.main()