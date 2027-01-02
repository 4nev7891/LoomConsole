# -*- coding: utf-8 -*-
"""tests/test_patch_engine.py — P1-3 incremental patch mode test suite.

Covers patch_engine.py (parse/apply/encoding) and the local_worker_mcp.py
edit_file / write_to_file integration paths. Python 3.10+ stdlib only.
"""

from __future__ import annotations

import contextlib
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

_TESTS_DIR = os.path.dirname(os.path.abspath(__file__))
_ROOT = os.path.dirname(_TESTS_DIR)
_WORKER_DIR = os.path.join(_ROOT, "src", "worker")
if _WORKER_DIR not in sys.path:
    sys.path.insert(0, _WORKER_DIR)

import patch_engine as pe  # noqa: E402
import local_worker_mcp as mcp  # noqa: E402


# ---------------------------------------------------------------------------
# 1. Multi-hunk sequential SEARCH/REPLACE
# ---------------------------------------------------------------------------


class TestMultiHunkSequential(unittest.TestCase):
    def test_multi_hunk_sequential_search_replace(self):
        original = "alpha\nbeta\ngamma\n"
        model_output = (
            "<<<<<<< SEARCH\n"
            "beta\ngamma\n"
            "=======\n"
            "BETA\ngamma\n"
            ">>>>>>> REPLACE\n"
            "some commentary between blocks\n"
            "<<<<<<< SEARCH\n"
            "alpha\n"
            "=======\n"
            "ALPHA\n"
            ">>>>>>> REPLACE\n"
        )

        parsed = pe.parse_patches(model_output)
        self.assertTrue(parsed.ok, parsed.error)
        self.assertFalse(parsed.truncated)
        self.assertEqual(len(parsed.hunks), 2)

        result = pe.apply_hunks(original, parsed.hunks)
        self.assertTrue(result.ok, result.error)
        self.assertEqual(result.patched_text, "ALPHA\nBETA\ngamma\n")
        self.assertEqual(result.hunks_applied, 2)
        self.assertEqual(result.lines_added, 3)
        self.assertEqual(result.lines_removed, 3)


# ---------------------------------------------------------------------------
# 2. JSON edits format + file_path mismatch
# ---------------------------------------------------------------------------


class TestJsonEdits(unittest.TestCase):
    def test_json_edits_object_format(self):
        out = json.dumps(
            {"edits": [{"search": "foo()", "replace": "bar()"},
                       {"search": "x", "replace": "y"}]}
        )
        parsed = pe.parse_patches(out, expected_file_path="src/app.py")
        self.assertTrue(parsed.ok, parsed.error)
        self.assertEqual(len(parsed.hunks), 2)
        res = pe.apply_hunks("foo() and x", parsed.hunks)
        self.assertTrue(res.ok, res.error)
        self.assertEqual(res.patched_text, "bar() and y")

    def test_json_edits_list_format(self):
        out = json.dumps([{"search": "a", "replace": "b"}])
        parsed = pe.parse_patches(out)
        self.assertTrue(parsed.ok, parsed.error)
        self.assertEqual(len(parsed.hunks), 1)
        self.assertEqual(parsed.hunks[0].search, "a")
        self.assertEqual(parsed.hunks[0].replace, "b")

    def test_json_edits_file_path_mismatch_rejected(self):
        out = json.dumps(
            {"edits": [{"search": "a", "replace": "b", "file_path": "other.py"}]}
        )
        parsed = pe.parse_patches(out, expected_file_path="target.py")
        self.assertFalse(parsed.ok)
        self.assertIn("mismatch", parsed.error)


# ---------------------------------------------------------------------------
# 3. Zero-match hunk fails without touching disk
# ---------------------------------------------------------------------------


class TestZeroMatch(unittest.TestCase):
    def test_zero_match_fails_without_modifying_disk(self):
        with tempfile.TemporaryDirectory() as td:
            path = os.path.join(td, "sample.py")
            original = "def foo():\n    pass\n\ndef bar():\n    pass\n"
            with open(path, "wb") as fh:
                fh.write(original.encode("utf-8"))

            text, info = pe.read_file_preserving_encoding(path)
            hunks = [
                pe.PatchHunk(index=1, search="def foo():", replace="def foo():  # ok"),
                # First line exists in the file, but the full block does not match.
                pe.PatchHunk(index=2, search="def bar():\n    return 42",
                             replace="def bar():\n    return 42"),
            ]
            result = pe.apply_hunks(text, hunks)

            self.assertFalse(result.ok)
            self.assertIn("Hunk #2", result.error)
            self.assertIn("near line", result.error)

            # Simulate the caller's contract: only write when apply succeeded.
            if result.ok:
                pe.write_file_preserving_encoding_atomic(path, result.patched_text, info)

            with open(path, "rb") as fh:
                self.assertEqual(fh.read(), original.encode("utf-8"))


# ---------------------------------------------------------------------------
# 4. Duplicate match rejected with line numbers
# ---------------------------------------------------------------------------


class TestDuplicateMatch(unittest.TestCase):
    def test_duplicate_match_rejected_with_line_numbers(self):
        original = "x = 1\ny = 2\nx = 1\n"
        hunks = [pe.PatchHunk(index=1, search="x = 1", replace="x = 2")]
        result = pe.apply_hunks(original, hunks)
        self.assertFalse(result.ok)
        self.assertIn("matched 2 times", result.error)
        self.assertIn("lines 1, 3", result.error)


# ---------------------------------------------------------------------------
# 5. Unclosed block marked truncated
# ---------------------------------------------------------------------------


class TestUnclosedBlock(unittest.TestCase):
    def test_unclosed_block_marked_truncated(self):
        out = "<<<<<<< SEARCH\nfoo\n=======\nbar\n"
        parsed = pe.parse_patches(out)
        self.assertFalse(parsed.ok)
        self.assertTrue(parsed.truncated)
        self.assertIn("Unclosed", parsed.error)


# ---------------------------------------------------------------------------
# 6. Encoding / line-ending preservation
# ---------------------------------------------------------------------------


class TestEncodingPreservation(unittest.TestCase):
    def test_crlf_and_utf8_bom_preserved(self):
        with tempfile.TemporaryDirectory() as td:
            path = os.path.join(td, "bom_crlf.py")
            raw = b"\xef\xbb\xbf" + "def greet():\r\n    return 'hi'\r\n".encode("utf-8")
            with open(path, "wb") as fh:
                fh.write(raw)

            text, info = pe.read_file_preserving_encoding(path)
            self.assertEqual(info.encoding, "utf-8-sig")
            self.assertTrue(info.has_bom)
            self.assertEqual(info.line_ending, "\r\n")

            hunks = [pe.PatchHunk(index=1, search="return 'hi'", replace="return 'hello'")]
            res = pe.apply_hunks(text, hunks)
            self.assertTrue(res.ok, res.error)
            pe.write_file_preserving_encoding_atomic(path, res.patched_text, info)

            with open(path, "rb") as fh:
                out = fh.read()
            self.assertTrue(out.startswith(b"\xef\xbb\xbf"))
            self.assertFalse(out.startswith(b"\xef\xbb\xbf\xef\xbb\xbf"))
            self.assertIn(b"return 'hello'\r\n", out)
            self.assertNotIn(b"\r\r\n", out)

    def test_lf_only_file_stays_lf_without_bom(self):
        with tempfile.TemporaryDirectory() as td:
            path = os.path.join(td, "lf.py")
            with open(path, "wb") as fh:
                fh.write(b"a\nb\n")

            text, info = pe.read_file_preserving_encoding(path)
            self.assertFalse(info.has_bom)
            self.assertEqual(info.line_ending, "\n")

            hunks = [pe.PatchHunk(index=1, search="b", replace="B")]
            res = pe.apply_hunks(text, hunks)
            self.assertTrue(res.ok, res.error)
            pe.write_file_preserving_encoding_atomic(path, res.patched_text, info)

            with open(path, "rb") as fh:
                out = fh.read()
            self.assertEqual(out, b"a\nB\n")
            self.assertFalse(out.startswith(b"\xef\xbb\xbf"))
            self.assertNotIn(b"\r\n", out)


# ---------------------------------------------------------------------------
# 7. MCP edit_file guards & mutual exclusion
# ---------------------------------------------------------------------------


class TestMcpGuards(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = os.path.abspath(self._tmp.name)
        self.addCleanup(self._tmp.cleanup)
        patcher = mock.patch.object(
            mcp, "_load_workspace_security_prefs",
            return_value=("workspace", self.root, False),
        )
        patcher.start()
        self.addCleanup(patcher.stop)

    def _call(self, args):
        return json.loads(mcp._tool_dispatch_local_worker(args))

    def test_edit_file_and_write_to_file_mutually_exclusive(self):
        res = self._call({
            "task": "t",
            "edit_file": os.path.join(self.root, "a.py"),
            "write_to_file": os.path.join(self.root, "b.py"),
        })
        self.assertFalse(res["ok"])
        self.assertIn("mutually exclusive", res["error"])

    def test_git_config_denied(self):
        target = os.path.join(self.root, ".git", "config")
        res = self._call({"task": "t", "edit_file": target})
        self.assertFalse(res["ok"])
        self.assertEqual(res.get("code"), "ACCESS_DENIED")

    def test_outside_workspace_denied(self):
        with tempfile.TemporaryDirectory() as other:
            target = os.path.join(other, "evil.py")
            res = self._call({"task": "t", "edit_file": target, "verify_cwd": self.root})
            self.assertFalse(res["ok"])
            self.assertEqual(res.get("code"), "ACCESS_DENIED")

    def test_cross_workspace_allowed_independent_of_desktop_prefs(self):
        with tempfile.TemporaryDirectory() as other:
            target = os.path.join(other, "missing_other.py")
            res = self._call({"task": "t", "edit_file": target})
            self.assertFalse(res["ok"])
            self.assertNotEqual(res.get("code"), "ACCESS_DENIED")
            self.assertIn("does not exist", res["error"])

    def test_nonexistent_edit_file_rejected(self):
        target = os.path.join(self.root, "missing.py")
        res = self._call({"task": "t", "edit_file": target})
        self.assertFalse(res["ok"])
        self.assertIn("does not exist", res["error"])


# ---------------------------------------------------------------------------
# 8. MCP end-to-end (mocked worker) — edit_file + write_to_file compat
# ---------------------------------------------------------------------------


class TestMcpEndToEnd(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = os.path.abspath(self._tmp.name)
        self.live_dir = os.path.join(self.root, "live")
        os.makedirs(self.live_dir, exist_ok=True)
        self.addCleanup(self._tmp.cleanup)

        stack = contextlib.ExitStack()
        self.addCleanup(stack.close)
        stack.enter_context(mock.patch.object(
            mcp, "_load_workspace_security_prefs",
            return_value=("workspace", self.root, False),
        ))
        stack.enter_context(mock.patch.object(
            mcp, "ensure_backend_ready", return_value=(True, "mock"),
        ))
        stack.enter_context(mock.patch.object(
            mcp, "_build_worker_cmd", return_value=["python", "worker"],
        ))
        stack.enter_context(mock.patch.object(
            mcp.wb, "load_backend_config",
            return_value={"base_url": "http://localhost:1234",
                          "live_jobs_dir": self.live_dir},
        ))

    def _call(self, args):
        return json.loads(mcp._tool_dispatch_local_worker(args))

    def test_edit_file_end_to_end_preserves_encoding(self):
        target = os.path.join(self.root, "mod.py")
        raw = b"\xef\xbb\xbf" + "def greet():\r\n    return 'hi'\r\n".encode("utf-8")
        with open(target, "wb") as fh:
            fh.write(raw)

        worker_out = (
            "<<<<<<< SEARCH\n"
            "def greet():\n"
            "    return 'hi'\n"
            "=======\n"
            "def greet():\n"
            "    return 'hello'\n"
            ">>>>>>> REPLACE\n"
        )
        metrics = {"job_id": "job-e2e-1", "completion_tokens": 42, "status": "DONE"}
        with mock.patch.object(mcp, "_run_local_worker",
                               return_value=(0, worker_out, "", metrics)):
            res = self._call({"task": "patch it", "edit_file": target})

        self.assertTrue(res["ok"], res)
        self.assertEqual(res["edit_mode"], "patch")
        self.assertEqual(res["hunks_applied"], 1)
        self.assertEqual(res["saved_output_tokens"], 42)

        with open(target, "rb") as fh:
            out = fh.read()
        self.assertTrue(out.startswith(b"\xef\xbb\xbf"))
        self.assertFalse(out.startswith(b"\xef\xbb\xbf\xef\xbb\xbf"))
        self.assertIn(b"return 'hello'\r\n", out)

    def test_edit_file_unmatched_leaves_file_untouched(self):
        target = os.path.join(self.root, "untouched.py")
        original = "def keep():\n    pass\n"
        with open(target, "wb") as fh:
            fh.write(original.encode("utf-8"))

        worker_out = (
            "<<<<<<< SEARCH\n"
            "def missing():\n"
            "=======\n"
            "x\n"
            ">>>>>>> REPLACE\n"
        )
        metrics = {"job_id": "job-e2e-2", "completion_tokens": 5, "status": "DONE"}
        with mock.patch.object(mcp, "_run_local_worker",
                               return_value=(0, worker_out, "", metrics)):
            res = self._call({"task": "patch it", "edit_file": target})

        self.assertFalse(res["ok"])
        self.assertIn("not found", res.get("error", ""))
        with open(target, "rb") as fh:
            self.assertEqual(fh.read(), original.encode("utf-8"))

    def test_write_to_file_mode_unchanged(self):
        target = os.path.join(self.root, "new_file.py")
        worker_out = "```python\ndef hello():\n    return 'world'\n```\n"
        metrics = {"job_id": "job-e2e-3", "completion_tokens": 7, "status": "DONE"}
        with mock.patch.object(mcp, "_run_local_worker",
                               return_value=(0, worker_out, "", metrics)):
            res = self._call({"task": "write it", "write_to_file": target})

        self.assertTrue(res["ok"], res)
        self.assertEqual(res["edit_mode"], "write")
        with open(target, "r", encoding="utf-8") as fh:
            # Note: _extract_code_block_detail joins fence lines without a
            # trailing newline, so the written file has no final "\n".
            self.assertEqual(fh.read(), "def hello():\n    return 'world'")

    def test_search_replace_containing_json_array_not_hijacked(self):
        orig = 'items = [{"id": 1}]\n'
        patch_out = (
            "```patch\n"
            "<<<<<<< SEARCH\n"
            'items = [{"id": 1}]\n'
            "=======\n"
            'items = [{"id": 1}, {"id": 2}]\n'
            ">>>>>>> REPLACE\n"
            "```\n"
        )
        parsed = pe.parse_patches(patch_out, expected_file_path="demo.py")
        self.assertTrue(parsed.ok, parsed.error)
        self.assertEqual(len(parsed.hunks), 1)
        applied = pe.apply_hunks(orig, parsed.hunks)
        self.assertTrue(applied.ok, applied.error)
        self.assertEqual(applied.patched_text, 'items = [{"id": 1}, {"id": 2}]\n')

    def test_local_worker_context_block_decodes_gbk_and_utf16(self):
        import local_worker as lw

        gbk_file = os.path.join(self.root, "gbk_doc.py")
        utf16_file = os.path.join(self.root, "utf16_doc.py")
        with open(gbk_file, "wb") as fh:
            fh.write("# 中文注释 GBK\nx = 1\n".encode("gbk"))
        with open(utf16_file, "wb") as fh:
            fh.write(b"\xff\xfe" + "# 中文注释 UTF16\ny = 2\n".encode("utf-16-le"))
        block = lw._build_context_block([gbk_file, utf16_file])
        self.assertIn("中文注释 GBK", block)
        self.assertIn("中文注释 UTF16", block)


if __name__ == "__main__":
    unittest.main(verbosity=2)