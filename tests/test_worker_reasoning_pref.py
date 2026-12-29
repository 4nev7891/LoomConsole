# -*- coding: utf-8 -*-
"""tests/test_worker_reasoning_pref.py — zero-dependency unit tests for the
worker default reasoning effort preference (worker_reasoning_effort) in
src/worker/local_worker_mcp.py.

Run with:  python -m unittest discover -s tests -v
Pure Python 3.10+ standard library only (no pytest, no third-party deps).
"""

from __future__ import annotations

import json
import os
import sys
import tempfile
import unittest
from unittest import mock

_HERE = os.path.dirname(os.path.abspath(__file__))
_ROOT = os.path.dirname(_HERE)
_WORKER_DIR = os.path.join(_ROOT, "src", "worker")

for _p in (_WORKER_DIR, _ROOT):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import local_worker_mcp as mcp  # noqa: E402

PREFS_FILENAME = "console_prefs.json"
VALID_EFFORTS = ("none", "low", "medium", "high", "xhigh")


def _write_prefs(data_dir: str, payload: dict) -> str:
    path = os.path.join(data_dir, PREFS_FILENAME)
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, ensure_ascii=False)
    return path


class ReasoningPrefTestCase(unittest.TestCase):
    """Base case that redirects worker_bus.default_prefs_path into a temp dir."""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.data_dir = self._tmp.name
        self.prefs_path = os.path.join(self.data_dir, PREFS_FILENAME)
        patcher = mock.patch.object(
            mcp.wb, "default_prefs_path", lambda data_dir=None: self.prefs_path
        )
        patcher.start()
        self.addCleanup(patcher.stop)


class TestLoadWorkerReasoningEffort(ReasoningPrefTestCase):
    def test_load_worker_reasoning_effort_defaults_and_valid_values(self) -> None:
        # No prefs file at all -> default "low".
        self.assertFalse(os.path.isfile(self.prefs_path))
        self.assertEqual(mcp.load_worker_reasoning_effort(self.data_dir), "low")

        # Every documented valid value is read back verbatim.
        for value in ("none", "medium", "high", "xhigh"):
            with self.subTest(value=value):
                _write_prefs(self.data_dir, {"worker_reasoning_effort": value})
                self.assertEqual(
                    mcp.load_worker_reasoning_effort(self.data_dir), value
                )

        # Invalid value falls back to the default.
        _write_prefs(self.data_dir, {"worker_reasoning_effort": "turbo"})
        self.assertEqual(mcp.load_worker_reasoning_effort(self.data_dir), "low")

        # Non-string / empty / missing key also fall back to the default.
        for payload in (
            {},
            {"worker_reasoning_effort": ""},
            {"worker_reasoning_effort": None},
            {"worker_reasoning_effort": 42},
        ):
            with self.subTest(payload=payload):
                _write_prefs(self.data_dir, payload)
                self.assertEqual(
                    mcp.load_worker_reasoning_effort(self.data_dir), "low"
                )

        # Corrupt JSON must not raise.
        with open(self.prefs_path, "w", encoding="utf-8") as fh:
            fh.write("{not json")
        self.assertEqual(mcp.load_worker_reasoning_effort(self.data_dir), "low")

        # Sanity: the module-level constant list matches the accepted values.
        self.assertEqual(sorted(mcp._REASONING_EFFORT), sorted(VALID_EFFORTS))


class TestBuildWorkerCmdReasoning(ReasoningPrefTestCase):
    def test_build_worker_cmd_uses_pref_when_omitted(self) -> None:
        with mock.patch.object(mcp, "load_worker_reasoning_effort", return_value="high"):
            cmd = mcp._build_worker_cmd({"task": "x"}, {})
        self.assertIn("--reasoning-effort=high", cmd)
        self.assertNotIn("--reasoning-effort=low", cmd)

    def test_build_worker_cmd_explicit_arg_overrides_pref(self) -> None:
        with mock.patch.object(mcp, "load_worker_reasoning_effort", return_value="high"):
            cmd = mcp._build_worker_cmd(
                {"task": "x", "reasoning_effort": "none"}, {}
            )
        self.assertIn("--reasoning-effort=none", cmd)
        self.assertNotIn("--reasoning-effort=high", cmd)

    def test_build_worker_cmd_invalid_arg_falls_back_to_pref(self) -> None:
        with mock.patch.object(mcp, "load_worker_reasoning_effort", return_value="medium"):
            cmd = mcp._build_worker_cmd(
                {"task": "x", "reasoning_effort": "turbo"}, {}
            )
        self.assertIn("--reasoning-effort=medium", cmd)


class TestLoomcGuideReasoning(ReasoningPrefTestCase):
    def test_loomc_guide_exposes_default_reasoning_effort(self) -> None:
        backend_cfg = {
            "id": "test-backend",
            "display_name": "Test Backend",
            "engine": "ollama",
            "base_url": "http://127.0.0.1:11434",
            "model_alias": "test-model",
        }
        with mock.patch.object(mcp, "load_worker_reasoning_effort", return_value="medium"), \
                mock.patch.object(mcp, "_probe_health", return_value=None), \
                mock.patch.object(mcp.wb, "load_backend_config", return_value=backend_cfg), \
                mock.patch.object(mcp.wb, "default_backend_file", return_value=""):
            raw = mcp._tool_loomc_guide({})

        data = json.loads(raw)
        self.assertEqual(
            data["worker_limits"]["default_reasoning_effort"], "medium"
        )
        self.assertIn("participation_level", data)
        self.assertIn("delegate_to_loomc", data)


if __name__ == "__main__":
    unittest.main(verbosity=2)