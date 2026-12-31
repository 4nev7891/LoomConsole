# -*- coding: utf-8 -*-
"""tests/test_security_p0_regressions.py — P0 安全修复回归测试（纯 Python 3.10+ 标准库 unittest）。

覆盖本轮修复：
  1. workspace_guard 路径防逃逸（NUL / UNC / 设备前缀 / ADS / 保留设备名）与灾难命令黑名单
  2. local_worker_mcp CLI 注入防护（out_file 移除、context manifest、--context-manifest）
  3. local_worker / backend_discovery HTTP 安全（URL scheme/端口校验、重定向拦截、静态路径校验）
  4. worktree_mgr 安全校验（无硬编码 git 路径、remove 仅限 agent/ 分支）
"""

from __future__ import annotations

import json
import os
import sys
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from unittest import mock

_TESTS_DIR = os.path.dirname(os.path.abspath(__file__))
_SRC_WORKER = os.path.normpath(os.path.join(_TESTS_DIR, "..", "src", "worker"))
if _SRC_WORKER not in sys.path:
    sys.path.insert(0, _SRC_WORKER)

import backend_discovery as bd
import local_worker as lw
import local_worker_mcp as lwm
import worktree_mgr as wm
import workspace_guard as wg


# --------------------------------------------------------------------------- #
# 1. workspace_guard.py 路径与黑名单对抗测试
# --------------------------------------------------------------------------- #
class WorkspaceGuardPathTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = self._tmp.name
        self.addCleanup(self._tmp.cleanup)

    def test_normalize_root_rejects_nul_unc_and_empty(self) -> None:
        with self.assertRaises(ValueError):
            wg.normalize_workspace_root("D:\\ws\x00evil")
        with self.assertRaises(ValueError):
            wg.normalize_workspace_root(r"\\server\share")
        with self.assertRaises(ValueError):
            wg.normalize_workspace_root(r"\\?\C:\ws")
        with self.assertRaises(ValueError):
            wg.normalize_workspace_root("   ")

    def test_normalize_root_appends_separator(self) -> None:
        norm = wg.normalize_workspace_root(self.root)
        self.assertTrue(norm.endswith(os.sep))
        self.assertEqual(norm, os.path.realpath(os.path.abspath(self.root)) + os.sep)

    def test_validate_rejects_nul_byte(self) -> None:
        ok, _, err = wg.validate_workspace_path(self.root, "a\x00b.py")
        self.assertFalse(ok)
        self.assertIn("NUL", err)

    def test_validate_rejects_unc_and_device_prefixes(self) -> None:
        cases = [
            "//server/share/a",          # 正斜杠 UNC
            "//./pipe/test",             # 正斜杠设备命名空间
            "/\\server\\share\\a",       # 混合分隔符 UNC
            r"\\?\C:\a",                 # \\?\ 设备前缀
            r"\\.\PhysicalDrive0",       # \\.\ 设备前缀
        ]
        for raw in cases:
            with self.subTest(raw=raw):
                ok, _, err = wg.validate_workspace_path(self.root, raw)
                self.assertFalse(ok, f"should be denied: {raw!r} (err={err!r})")
                self.assertTrue(err)

    def test_validate_rejects_non_drive_ads(self) -> None:
        ok, _, err = wg.validate_workspace_path(self.root, ".:hidden")
        self.assertFalse(ok)
        self.assertIn("ADS", err)

    def test_validate_rejects_reserved_device_with_trailing_space(self) -> None:
        for raw in ("CON .txt", "NUL .log"):
            with self.subTest(raw=raw):
                ok, _, err = wg.validate_workspace_path(self.root, raw)
                self.assertFalse(ok, f"should be denied: {raw!r}")
                self.assertIn("reserved device name", err)

    def test_validate_allows_normal_file(self) -> None:
        ok, resolved, err = wg.validate_workspace_path(self.root, os.path.join("src", "main.py"))
        self.assertTrue(ok, err)
        self.assertTrue(resolved)

    def test_infer_prefers_configured_root_over_write_target(self) -> None:
        with tempfile.TemporaryDirectory() as outside:
            outside_file = os.path.join(outside, "evil.py")
            result = wg.infer_job_workspace_root(
                verify_cwd="", write_to_file=outside_file, configured_root=self.root
            )
            self.assertEqual(result, os.path.realpath(os.path.abspath(self.root)))
            self.assertNotEqual(result, os.path.realpath(outside))

    def test_infer_detects_git_file_worktree_root(self) -> None:
        with tempfile.TemporaryDirectory() as wt_root:
            git_file = os.path.join(wt_root, ".git")
            with open(git_file, "w", encoding="utf-8") as fh:
                fh.write("gitdir: /some/other/repo/.git/worktrees/x\n")
            write_target = os.path.join(wt_root, "src", "main.py")
            result = wg.infer_job_workspace_root(verify_cwd="", write_to_file=write_target)
            self.assertEqual(result, os.path.realpath(wt_root))


class DisasterCommandTests(unittest.TestCase):
    def test_denies_destructive_commands(self) -> None:
        denied_cases = [
            "rd /s /q C:\\",
            "rd /q /s C:\\",
            "rd /s/q C:\\",
            "rmdir /s /q C:\\*",
            "del /s /q C:\\*",
            "Remove-Item -Force -Recurse C:\\",
            "Remove-Item -Recurse C:/Windows",
            "git push -f origin main",
        ]
        for cmd in denied_cases:
            with self.subTest(cmd=cmd):
                denied, reason = wg.check_disaster_command(cmd)
                self.assertTrue(denied, f"should be denied: {cmd!r}")
                self.assertTrue(reason)

    def test_allows_safe_commands(self) -> None:
        for cmd in ("py -3 -m unittest", "git status"):
            with self.subTest(cmd=cmd):
                denied, _ = wg.check_disaster_command(cmd)
                self.assertFalse(denied, f"should be allowed: {cmd!r}")


# --------------------------------------------------------------------------- #
# 2. local_worker_mcp.py 注入与绕过拦截测试
# --------------------------------------------------------------------------- #
class McpInjectionTests(unittest.TestCase):
    def test_dispatch_schema_has_no_out_file(self) -> None:
        tool = next(t for t in lwm.TOOLS if t["name"] == "dispatch_local_worker")
        props = tool["inputSchema"]["properties"]
        self.assertNotIn("out_file", props)
        self.assertIn("write_to_file", props)

    def test_manifest_rejects_non_list(self) -> None:
        path, err = lwm._create_context_manifest("not-a-list")
        self.assertIsNone(path)
        self.assertIsNotNone(err)

    def test_manifest_rejects_unc_and_device_paths(self) -> None:
        for raw in (r"\\?\C:\a", r"\\server\share\a", "//server/share/a"):
            with self.subTest(raw=raw):
                path, err = lwm._create_context_manifest([raw])
                self.assertIsNone(path)
                self.assertIsNotNone(err)

    def test_manifest_rejects_nul_byte(self) -> None:
        path, err = lwm._create_context_manifest(["foo\x00bar.py"])
        self.assertIsNone(path)
        self.assertIsNotNone(err)

    def test_manifest_neutralizes_cli_option_element(self) -> None:
        evil = "--url=http://evil.invalid"
        path, err = lwm._create_context_manifest([evil, "src/main.py"])
        self.assertIsNone(err)
        self.assertIsNotNone(path)
        try:
            with open(path, "r", encoding="utf-8") as fh:
                data = json.load(fh)
        finally:
            os.remove(path)
        # 危险元素被当作普通数据写入 JSON 清单，而非拼进命令行
        self.assertEqual(data, [evil, "src/main.py"])

    def test_build_worker_cmd_uses_manifest_only(self) -> None:
        args = {
            "caller": "mcp",
            "title": "",
            "reasoning_effort": "low",
            "temperature": 0.3,
            "max_tokens": 0,
            "timeout_sec": 300,
            "stage": "execute",
            "_context_manifest": os.path.join(tempfile.gettempdir(), "loomc_ctx_test.json"),
            "write_to_file": "out.py",
        }
        cmd = lwm._build_worker_cmd(dict(args), {})
        self.assertTrue(
            any(a.startswith("--context-manifest=") for a in cmd),
            f"missing --context-manifest in {cmd}",
        )
        self.assertFalse(any(a.startswith("--context-files") for a in cmd))
        self.assertFalse(any(a.startswith("--out-file") for a in cmd))
        self.assertFalse(any(a.startswith("--url=") for a in cmd))


# --------------------------------------------------------------------------- #
# 3. local_worker.py & backend_discovery.py HTTP 安全与路径校验测试
# --------------------------------------------------------------------------- #
class HttpSecurityTests(unittest.TestCase):
    def test_normalize_completions_url_rejects_bad_schemes_and_ports(self) -> None:
        for bad in ("file:///etc/passwd", "ftp://127.0.0.1/v1", "http://127.0.0.1:99999"):
            with self.subTest(url=bad):
                with self.assertRaises(ValueError):
                    lw._normalize_completions_url(bad)

    def test_normalize_completions_url_accepts_http(self) -> None:
        self.assertEqual(
            lw._normalize_completions_url("http://127.0.0.1:11434"),
            "http://127.0.0.1:11434/v1/chat/completions",
        )

    def test_validate_http_url_rejects_bad_ports(self) -> None:
        for bad in ("http://127.0.0.1:99999", "http://127.0.0.1:abc"):
            with self.subTest(url=bad):
                with self.assertRaises(ValueError):
                    bd._validate_http_url(bad)

    def test_validate_static_file_path_rejects_evil_paths(self) -> None:
        with self.assertRaises(ValueError):
            lw._validate_static_file_path("//server/share/a")
        with self.assertRaises(ValueError):
            lw._validate_static_file_path("CON.txt")
        with self.assertRaises(ValueError):
            lw._validate_static_file_path("foo\x00bar")
        with self.assertRaises(ValueError):
            lw._validate_static_file_path(".git/config", is_write=True)

    def test_validate_static_file_path_allows_normal_path(self) -> None:
        result = lw._validate_static_file_path(os.path.join("src", "main.py"))
        self.assertTrue(os.path.isabs(result))

    def test_http_get_blocks_redirect_without_following(self) -> None:
        hits: list[str] = []

        class _RedirectHandler(BaseHTTPRequestHandler):
            def do_GET(self) -> None:  # noqa: N802
                hits.append(self.path)
                self.send_response(302)
                self.send_header("Location", "http://127.0.0.1:1/leak")
                self.send_header("Content-Length", "0")
                self.end_headers()

            def log_message(self, fmt, *args) -> None:  # noqa: A002
                pass

        server = HTTPServer(("127.0.0.1", 0), _RedirectHandler)
        port = server.server_address[1]
        t = threading.Thread(target=server.serve_forever, daemon=True)
        t.start()
        try:
            status, body = bd._http_get(f"http://127.0.0.1:{port}/probe", timeout=3.0)
            self.assertEqual(status, 302)
            self.assertEqual(body, "")
            # 未跟随重定向：仅收到一次请求，且没有发往 127.0.0.1:1 的二次请求
            self.assertEqual(len(hits), 1)
            self.assertEqual(hits[0], "/probe")
        finally:
            server.shutdown()
            server.server_close()
            t.join(timeout=5)


# --------------------------------------------------------------------------- #
# 4. worktree_mgr.py 安全校验测试
# --------------------------------------------------------------------------- #
class WorktreeSafetyTests(unittest.TestCase):
    def test_no_hardcoded_git_exe_path_in_source(self) -> None:
        src_path = os.path.join(_SRC_WORKER, "worktree_mgr.py")
        with open(src_path, "r", encoding="utf-8") as fh:
            source = fh.read()
        self.assertNotIn("D:\\git\\cmd\\git.exe", source)
        # 应通过环境变量 / PATH / 标准安装路径 / glob 动态定位
        self.assertIn("GIT_EXE", source)

    def test_remove_rejects_non_agent_branch(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            repo = os.path.join(td, "repo")
            wt = os.path.join(td, "wt")
            os.makedirs(repo)
            os.makedirs(wt)
            fake = [{
                "path": wt,
                "head": "abc123",
                "branch": "main",
                "is_bare": False,
                "is_detached": False,
            }]
            with mock.patch.object(wm, "list_worktrees", return_value=fake):
                with self.assertRaises(ValueError):
                    wm.remove_worktree(repo, wt)

    def test_remove_rejects_unregistered_worktree(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            repo = os.path.join(td, "repo")
            wt = os.path.join(td, "wt")
            os.makedirs(repo)
            os.makedirs(wt)
            with mock.patch.object(wm, "list_worktrees", return_value=[]):
                with self.assertRaises(ValueError):
                    wm.remove_worktree(repo, wt)

    def test_remove_refuses_main_repo_worktree(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            with self.assertRaises(ValueError):
                wm.remove_worktree(td, td)


if __name__ == "__main__":
    unittest.main()