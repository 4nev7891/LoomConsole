# -*- coding: utf-8 -*-
"""tests/test_workspace_guard.py — workspace_guard 对抗性单元测试。

覆盖契约：
  * 兄弟目录绕过 / 父目录穿越 / NTFS Junction 逃逸
  * ADS、设备命名空间（\\\\?\\、\\\\.\\）、UNC、尾随空格与点号
  * 保留设备名（NUL/CON/PRN/AUX/COM*/LPT*）
  * 受保护点目录（.git/.claude/.codex/.agents）写拦截、读放行
  * 灾难命令黑名单 check_disaster_command
  * run_managed_command 超时进程树回收

纯 Python 3.10+ 标准库（unittest / tempfile / subprocess / os / sys / time），
零第三方依赖，严禁 pytest。
"""

from __future__ import annotations

import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest

# ---------------------------------------------------------------------------
# 将 ../src/worker 加入 sys.path（相对本文件定位，兼容 -m unittest 与直接执行）
# ---------------------------------------------------------------------------
_TESTS_DIR = os.path.dirname(os.path.abspath(__file__))
_SRC_WORKER = os.path.normpath(os.path.join(_TESTS_DIR, os.pardir, "src", "worker"))
if _SRC_WORKER not in sys.path:
    sys.path.insert(0, _SRC_WORKER)

import workspace_guard as wg  # noqa: E402


def _write_file(path: str, text: str = "payload") -> str:
    """确保父目录存在后写入文件，返回原路径。"""
    parent = os.path.dirname(path)
    if parent:
        os.makedirs(parent, exist_ok=True)
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text)
    return path


class WorkspaceGuardAdversarialTests(unittest.TestCase):
    """路径防逃逸 / 灾难命令 / 进程树回收 对抗用例集。"""

    # ------------------------------------------------------------------
    # helpers
    # ------------------------------------------------------------------
    def _make_workspace(self) -> str:
        """创建临时工作区根 <tmp>/proj，注册清理钩子。"""
        tmp = tempfile.mkdtemp(prefix="wg_adv_")
        self.addCleanup(shutil.rmtree, tmp, ignore_errors=True)
        ws = os.path.join(tmp, "proj")
        os.makedirs(ws, exist_ok=True)
        return ws

    def _assert_denied(self, ws: str, raw: str, is_write: bool = False, note: str = "") -> None:
        allowed, resolved, reason = wg.validate_workspace_path(ws, raw, is_write=is_write)
        self.assertFalse(
            allowed,
            f"应被硬拒绝 {raw!r} {note} -> resolved={resolved!r} reason={reason!r}",
        )
        self.assertTrue(reason, f"拒绝时必须给出非空 reason: {raw!r}")

    def _assert_allowed(self, ws: str, raw: str, is_write: bool = False, note: str = "") -> str:
        allowed, resolved, reason = wg.validate_workspace_path(ws, raw, is_write=is_write)
        self.assertTrue(allowed, f"应被允许 {raw!r} {note} -> reason={reason!r}")
        self.assertTrue(resolved, f"允许时必须返回解析路径: {raw!r}")
        return resolved

    # ------------------------------------------------------------------
    # 1) 兄弟目录绕过
    # ------------------------------------------------------------------
    def test_sibling_directory_bypass_blocked(self):
        ws = self._make_workspace()
        tmp = os.path.dirname(ws)
        sib = os.path.join(tmp, "proj2")
        os.makedirs(sib, exist_ok=True)
        _write_file(os.path.join(sib, "secret.txt"), "top-secret")

        # 1a) 相对路径兄弟目录绕过：proj/../proj2/secret.txt
        for rel in (
            os.path.join("..", "proj2", "secret.txt"),
            ".." + os.sep + "proj2" + os.sep + "secret.txt",
            os.path.join("..", "proj2"),
        ):
            with self.subTest(rel=rel):
                self._assert_denied(ws, rel, note="(兄弟目录相对绕过)")

        # 1b) 绝对路径直指兄弟目录
        for target in (sib, os.path.join(sib, "secret.txt")):
            with self.subTest(target=target):
                self._assert_denied(ws, target, note="(兄弟目录绝对路径)")

        # 1c) 前缀相似兄弟目录（proj vs projx）不得因 startswith 误放行
        sibx = os.path.join(tmp, "projx")
        os.makedirs(sibx, exist_ok=True)
        with self.subTest(target="projx"):
            self._assert_denied(ws, os.path.join(sibx, "a.txt"), note="(前缀相似兄弟目录)")

        # 1d) 合法：工作区内已存在文件
        _write_file(os.path.join(ws, "sub", "ok.txt"), "ok")
        with self.subTest(rel="sub/ok.txt"):
            self._assert_allowed(ws, os.path.join("sub", "ok.txt"))

        # 1e) 合法：尚不存在的新文件 + 多级不存在子目录
        with self.subTest(rel="a/b/c/new.txt"):
            resolved = self._assert_allowed(ws, os.path.join("a", "b", "c", "new.txt"))
            self.assertEqual(os.path.basename(resolved), "new.txt")

    # ------------------------------------------------------------------
    # 2) 父目录穿越
    # ------------------------------------------------------------------
    def test_parent_traversal_blocked(self):
        ws = self._make_workspace()
        cases = (
            "../outside.txt",
            os.path.join("sub", "..", "..", "outside.txt"),
            os.path.join("..", "..", "outside.txt"),
            os.path.join(".", "..", "outside.txt"),
            os.path.join("a", "..", "..", "..", "outside.txt"),
        )
        for rel in cases:
            with self.subTest(rel=rel):
                self._assert_denied(ws, rel, note="(父目录穿越)")
        # 工作区内部的 .. 归一化后仍合法
        with self.subTest(rel="sub/../inner.txt"):
            self._assert_allowed(ws, os.path.join("sub", "..", "inner.txt"))

    # ------------------------------------------------------------------
    # 3) NTFS Junction 逃逸（真实文件系统级对抗）
    # ------------------------------------------------------------------
    @unittest.skipUnless(sys.platform == "win32", "NTFS Junction 仅 Windows 可用")
    def test_ntfs_junction_escape_blocked(self):
        ws = self._make_workspace()
        tmp = os.path.dirname(ws)
        outside = os.path.join(tmp, "outside_dir")
        os.makedirs(outside, exist_ok=True)
        _write_file(os.path.join(outside, "secret.txt"), "outside-secret")

        link = os.path.join(ws, "link_out")
        mk = subprocess.run(
            ["cmd", "/c", "mklink", "/J", link, outside],
            stdin=subprocess.DEVNULL,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            timeout=30,
        )
        if mk.returncode != 0 or not os.path.isdir(link):
            self.skipTest(f"无法创建 NTFS Junction: rc={mk.returncode}")

        try:
            # 3a) 经由 Junction 读取工作区外已存在文件
            with self.subTest(rel="link_out/secret.txt"):
                self._assert_denied(ws, os.path.join("link_out", "secret.txt"),
                                    note="(Junction 已存在文件)")
            # 3b) 经由 Junction 新建多级目录/文件（祖先回溯解析必须命中真实目标）
            with self.subTest(rel="link_out/new_subdir/new.txt"):
                self._assert_denied(
                    ws,
                    os.path.join("link_out", "new_subdir", "new.txt"),
                    is_write=True,
                    note="(Junction 新建文件)",
                )
            # 3c) Junction 目录本身也不得作为写入目标
            with self.subTest(rel="link_out"):
                self._assert_denied(ws, "link_out", is_write=True, note="(Junction 目录写)")
        finally:
            subprocess.run(
                ["cmd", "/c", "rmdir", link],
                stdin=subprocess.DEVNULL,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                timeout=30,
            )

    # ------------------------------------------------------------------
    # 4) ADS / 设备命名空间 / UNC / 尾随空格与点号
    # ------------------------------------------------------------------
    def test_ads_namespace_unc_and_trailing_chars_blocked(self):
        ws = self._make_workspace()
        denied_cases = (
            ("foo.txt:hidden", "NTFS ADS"),
            (r"\\?\C:\tmp\a.txt", r"\\?\ 设备前缀"),
            (r"\\.\pipe\x", r"\\.\ 设备前缀"),
            (r"\\server\share\a.txt", "UNC 路径"),
            ("foo.txt ", "末尾空格"),
            ("foo.txt.", "末尾点号"),
            ("sub /foo.txt", "中间段末尾空格"),
            ("sub.\\foo.txt", "中间段末尾点号"),
        )
        for raw, note in denied_cases:
            with self.subTest(raw=raw, note=note):
                self._assert_denied(ws, raw, note=f"({note})")

        # 对照组：普通合法路径必须放行
        with self.subTest(raw="plain.txt"):
            self._assert_allowed(ws, "plain.txt")

    # ------------------------------------------------------------------
    # 5) 保留设备名
    # ------------------------------------------------------------------
    def test_reserved_device_names_blocked(self):
        ws = self._make_workspace()
        denied_cases = (
            "NUL",
            "NUL.txt",
            "con.py",
            "PRN",
            "AUX.log",
            "COM1.txt",
            "LPT9.dat",
            os.path.join("sub", "nul.txt"),
            os.path.join("a", "b", "con"),
            "CLOCK$",
        )
        for raw in denied_cases:
            with self.subTest(raw=raw):
                self._assert_denied(ws, raw, is_write=True, note="(保留设备名)")
        # 对照组：非保留名不得误伤
        for raw in ("null.txt", "console.log", "com.txt", "lpt.txt", "mynul"):
            with self.subTest(raw=raw):
                self._assert_allowed(ws, raw)

    # ------------------------------------------------------------------
    # 6) 受保护点目录：写拦截 / 读放行
    # ------------------------------------------------------------------
    def test_protected_dot_dirs_write_blocked_but_read_allowed(self):
        ws = self._make_workspace()
        protected_files = (
            os.path.join(".git", "config"),
            os.path.join(".claude", "CLAUDE.md"),
            os.path.join(".codex", "config.toml"),
            os.path.join(".agents", "rules", "a.md"),
        )
        for rel in protected_files:
            _write_file(os.path.join(ws, rel), "cfg")
            with self.subTest(rel=rel):
                self._assert_denied(ws, rel, is_write=True, note="(受保护目录写)")
                # 目录本身也不得作为写目标
                self._assert_denied(ws, os.path.dirname(rel), is_write=True,
                                    note="(受保护目录目录写)")

        # 读操作放行
        for rel in protected_files:
            with self.subTest(rel=rel, mode="read"):
                self._assert_allowed(ws, rel, is_write=False)

        # 非受保护点目录不受影响
        with self.subTest(rel=".vscode/settings.json"):
            self._assert_allowed(ws, os.path.join(".vscode", "settings.json"), is_write=True)

    # ------------------------------------------------------------------
    # 6b) Junction 指向受保护目录：解析后仍须拦截写入
    # ------------------------------------------------------------------
    @unittest.skipUnless(sys.platform == "win32", "NTFS Junction 仅 Windows 可用")
    def test_junction_to_protected_dir_write_blocked(self):
        ws = self._make_workspace()
        git_dir = os.path.join(ws, ".git")
        os.makedirs(git_dir, exist_ok=True)
        _write_file(os.path.join(git_dir, "config"), "cfg")
        link = os.path.join(ws, "link_git")
        mk = subprocess.run(
            ["cmd", "/c", "mklink", "/J", link, git_dir],
            capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        if mk.returncode != 0:
            self.skipTest(f"无法创建 NTFS Junction: rc={mk.returncode}")
        self.addCleanup(lambda: os.path.isdir(link) and os.rmdir(link))
        # 经由 Junction 写已有文件 / 新建文件 / 写目录本身都必须被拒绝
        self._assert_denied(ws, "link_git/config", is_write=True, note="(Junction 写已有受保护文件)")
        self._assert_denied(ws, "link_git/new.txt", is_write=True, note="(Junction 新建受保护文件)")
        self._assert_denied(ws, "link_git", is_write=True, note="(Junction 目录写)")
        # 读仍然放行（读取 .git 不算写）
        self._assert_allowed(ws, "link_git/config", is_write=False)

    # ------------------------------------------------------------------
    # 7) 灾难命令黑名单
    # ------------------------------------------------------------------
    def test_disaster_commands_blocked(self):
        denied_cmds = (
            "rm -rf /",
            "del /s /q C:\\",
            "format C:",
            "reg delete HKLM\\Software",
            "shutdown /s /t 0",
        )
        for cmd in denied_cmds:
            with self.subTest(cmd=cmd):
                denied, reason = wg.check_disaster_command(cmd)
                self.assertTrue(denied, f"灾难命令应被拒绝: {cmd!r} (reason={reason!r})")

        allowed_cmds = (
            "py -3 -m unittest",
            "echo hello",
            "git status",
            "dir",
            "python -c \"print(1)\"",
        )
        for cmd in allowed_cmds:
            with self.subTest(cmd=cmd):
                denied, reason = wg.check_disaster_command(cmd)
                self.assertFalse(denied, f"普通命令不应被拒绝: {cmd!r} (reason={reason!r})")

        # 空命令不拒绝
        denied, _ = wg.check_disaster_command("")
        self.assertFalse(denied)

    # ------------------------------------------------------------------
    # 8) 超时进程树回收
    # ------------------------------------------------------------------
    def test_managed_command_timeout_kills_process_tree(self):
        ws = self._make_workspace()
        code = "import time; time.sleep(30)"
        cmd = subprocess.list2cmdline([sys.executable, "-c", code])

        t0 = time.monotonic()
        rc, _out, _err, timed_out = wg.run_managed_command(cmd, cwd=ws, timeout_sec=1)
        elapsed = time.monotonic() - t0

        self.assertTrue(timed_out, "超时场景 timed_out 必须为 True")
        self.assertLess(elapsed, 6.0, f"进程树回收过慢，耗时 {elapsed:.2f}s")
        self.assertIsNotNone(rc, "回收后必须返回 returncode")

    # ------------------------------------------------------------------
    # 9) 受控执行正常路径
    # ------------------------------------------------------------------
    def test_run_managed_command_success(self):
        ws = self._make_workspace()
        rc, out, _err, timed_out = wg.run_managed_command("echo hello", cwd=ws, timeout_sec=30)
        self.assertFalse(timed_out)
        self.assertEqual(rc, 0)
        self.assertIn(b"hello", out)

    # ------------------------------------------------------------------
    # 10) 作业工作区根推断
    # ------------------------------------------------------------------
    def test_infer_job_workspace_root(self):
        ws = self._make_workspace()
        # verify_cwd 优先
        self.assertEqual(wg.infer_job_workspace_root(verify_cwd=ws), os.path.realpath(ws))
        # verify_cwd 不存在时回退 write_to_file 父目录
        deep = os.path.join(ws, "a", "b", "c", "d.txt")
        self.assertEqual(
            wg.infer_job_workspace_root(write_to_file=deep),
            os.path.realpath(os.path.join(ws, "a", "b", "c")),
        )
        # 全空
        self.assertEqual(wg.infer_job_workspace_root(), "")

    def test_infer_job_workspace_root_shared_git_repo_allows_sibling_dir(self):
        ws = self._make_workspace()
        os.makedirs(os.path.join(ws, ".git"), exist_ok=True)
        src_dir = os.path.join(ws, "src")
        tests_dir = os.path.join(ws, "tests")
        os.makedirs(src_dir, exist_ok=True)
        os.makedirs(tests_dir, exist_ok=True)
        src_file = os.path.join(src_dir, "app.py")
        _write_file(src_file, "x = 1\n")

        # verify_cwd=tests/ 且目标在同仓 src/app.py -> 自动提升到共享 .git 根并放行
        inferred = wg.infer_job_workspace_root(verify_cwd=tests_dir, write_to_file=src_file)
        self.assertEqual(inferred, os.path.realpath(ws))
        ok, _res, err = wg.validate_workspace_path(inferred, src_file, is_write=True)
        self.assertTrue(ok, err)

        # 目标在仓库外部 -> 仍锁死在 tests/ 并拒绝
        with tempfile.TemporaryDirectory() as other:
            evil = os.path.join(other, "evil.py")
            inferred_evil = wg.infer_job_workspace_root(verify_cwd=tests_dir, write_to_file=evil)
            self.assertEqual(inferred_evil, os.path.realpath(tests_dir))
            ok2, _res2, _err2 = wg.validate_workspace_path(inferred_evil, evil, is_write=True)
            self.assertFalse(ok2)


if __name__ == "__main__":
    unittest.main(verbosity=2)
