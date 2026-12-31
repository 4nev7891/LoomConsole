#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
worktree_mgr.py — 纯 Python 标准库实现的 Git Worktree 隔离管理工具。

为多 Agent 并行开发提供安全的 worktree 生命周期管理：
    create / list / diff / remove

仅依赖 Python 3.10+ 标准库。Windows 路径大小写与中文路径完全兼容。
安全边界：remove_worktree 只会自动删除以 ``agent/`` 开头的分支。

命令行用法::

    python worktree_mgr.py create --repo D:\\proj --agent coder --task "修复登录 bug"
    python worktree_mgr.py list   --repo D:\\proj
    python worktree_mgr.py diff   --worktree D:\\proj\\.worktrees\\proj\\coder-xxx
    python worktree_mgr.py remove --repo D:\\proj --worktree <path> --delete-branch
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import re
import shutil
import subprocess
import sys
import uuid
from typing import Any, Dict, List, Optional

__all__ = [
    "find_git_exe",
    "sanitize_slug",
    "run_git",
    "list_worktrees",
    "create_worktree",
    "diff_worktree",
    "remove_worktree",
    "main",
]

AGENT_BRANCH_PREFIX = "agent/"
DEFAULT_BASE_REF = "HEAD"
DEFAULT_SLUG_MAX_LEN = 32


# --------------------------------------------------------------------------- #
# 1. git 可执行文件定位
# --------------------------------------------------------------------------- #
def _version_key(path: str):
    """从路径任意层级的 app-X.Y.Z 段中提取版本号元组，用于倒序排序。"""
    m = re.search(r"(?:^|[\\/])app-(\d+(?:\.\d+)*)(?:[\\/]|$)", str(path), re.IGNORECASE)
    if not m:
        return (0,)
    return tuple(int(p) for p in m.group(1).split("."))


def _validate_ref(ref: str) -> str:
    val = str(ref or "").strip()
    if not val or val.startswith("-"):
        raise ValueError(f"invalid git ref: {ref!r}")
    return val


def _local_app_data() -> str:
    return os.environ.get("LOCALAPPDATA") or os.path.expanduser(r"~\AppData\Local")


def find_git_exe() -> str:
    """按优先级定位 git.exe，找不到时抛出 ``FileNotFoundError("git.exe not found")``。

    查找顺序：
    1. 环境变量 ``GIT_EXE``
    2. ``shutil.which("git")``
    3. ``C:\\Program Files\\Git\\cmd\\git.exe`` / ``D:\\git\\cmd\\git.exe``
    4. ``%LOCALAPPDATA%\\GitHubDesktop\\app-*\\resources\\app\\git\\cmd\\git.exe``（版本号倒序取最新）
    5. ``%LOCALAPPDATA%\\Programs\\DeepSeek Harness\\**\\git.exe``
    """
    # 1) 显式环境变量
    env_git = os.environ.get("GIT_EXE")
    if env_git and os.path.isfile(env_git):
        return os.path.abspath(env_git)

    # 2) PATH
    which_git = shutil.which("git")
    if which_git:
        return os.path.abspath(which_git)

    # 3) 常见标准安装路径
    for candidate in (
        r"C:\Program Files\Git\cmd\git.exe",
        r"C:\Program Files (x86)\Git\cmd\git.exe",
    ):
        if os.path.isfile(candidate):
            return os.path.abspath(candidate)

    # 4) GitHub Desktop 内置 git（按版本号倒序选最新）
    lad = _local_app_data()
    desktop_pattern = os.path.join(
        lad, "GitHubDesktop", "app-*", "resources", "app", "git", "cmd", "git.exe"
    )
    desktop_hits = [p for p in glob.glob(desktop_pattern) if os.path.isfile(p)]
    if desktop_hits:
        desktop_hits.sort(key=_version_key, reverse=True)
        return os.path.abspath(desktop_hits[0])

    # 5) DeepSeek Harness 内置 git
    harness_pattern = os.path.join(
        lad, "Programs", "DeepSeek Harness", "**", "git.exe"
    )
    harness_hits = [p for p in glob.glob(harness_pattern, recursive=True) if os.path.isfile(p)]
    if harness_hits:
        harness_hits.sort(key=_version_key, reverse=True)
        return os.path.abspath(harness_hits[0])

    raise FileNotFoundError("git.exe not found")


# --------------------------------------------------------------------------- #
# 2. slug 规范化
# --------------------------------------------------------------------------- #
def sanitize_slug(text: str, max_len: int = 32) -> str:
    """转小写 → 非 ``[a-z0-9_-]`` 替换为 ``-`` → 折叠连续 ``-`` → 去首尾 ``-`` → 截断。

    结果为空时返回 ``"task"``。
    """
    if not isinstance(text, str):
        text = str(text)
    slug = text.lower()
    slug = re.sub(r"[^a-z0-9_-]+", "-", slug)
    slug = re.sub(r"-{2,}", "-", slug)
    slug = slug.strip("-")
    if max_len > 0:
        slug = slug[:max_len].rstrip("-")
    return slug or "task"


# --------------------------------------------------------------------------- #
# 3. git 调用封装
# --------------------------------------------------------------------------- #
def run_git(
    repo_dir: str,
    args: List[str],
    check: bool = True,
    git_exe: Optional[str] = None,
    timeout: int = 60,
) -> subprocess.CompletedProcess:
    """在 ``repo_dir`` 中执行 ``git -C <repo_dir> <args...>``，UTF-8 解码，隔离 stdin 与凭证提示。"""
    exe = git_exe or find_git_exe()
    cmd = [exe, "-C", str(repo_dir)] + [str(a) for a in args]
    env = dict(os.environ)
    env["GIT_TERMINAL_PROMPT"] = "0"
    proc = subprocess.run(
        cmd,
        encoding="utf-8",
        errors="replace",
        stdin=subprocess.DEVNULL,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        timeout=timeout,
        env=env,
    )
    if check and proc.returncode != 0:
        stderr = (proc.stderr or "").strip()
        raise RuntimeError(
            f"git {' '.join(str(a) for a in args)} failed in {repo_dir} "
            f"(exit={proc.returncode}): {stderr}"
        )
    return proc


# --------------------------------------------------------------------------- #
# 4. 列举 worktree
# --------------------------------------------------------------------------- #
def _norm_path(path: str) -> str:
    """Windows 友好的路径归一化（大小写不敏感 + 真实物理路径）。"""
    return os.path.normcase(os.path.realpath(os.path.abspath(os.path.expanduser(str(path)))))


def list_worktrees(repo_dir: str, git_exe: Optional[str] = None) -> List[Dict[str, Any]]:
    """解析 ``git worktree list --porcelain``，返回 worktree 信息字典列表。"""
    proc = run_git(repo_dir, ["worktree", "list", "--porcelain"], git_exe=git_exe)
    worktrees: List[Dict[str, Any]] = []
    current: Optional[Dict[str, Any]] = None

    def flush() -> None:
        nonlocal current
        if current is not None:
            worktrees.append(current)
            current = None

    for raw in (proc.stdout or "").splitlines():
        line = raw.rstrip("\n")
        if not line.strip():
            flush()
            continue
        if " " in line:
            key, value = line.split(" ", 1)
        else:
            key, value = line, ""
        if key == "worktree":
            flush()
            current = {
                "path": value,
                "head": "",
                "branch": "",
                "is_bare": False,
                "is_detached": False,
            }
        elif current is None:
            continue
        elif key == "HEAD":
            current["head"] = value
        elif key == "branch":
            branch = value
            if branch.startswith("refs/heads/"):
                branch = branch[len("refs/heads/"):]
            current["branch"] = branch
        elif key == "detached":
            current["is_detached"] = True
        elif key == "bare":
            current["is_bare"] = True
    flush()
    return worktrees


# --------------------------------------------------------------------------- #
# 5. 创建 worktree
# --------------------------------------------------------------------------- #
def create_worktree(
    repo_dir: str,
    agent_name: str,
    task_slug: str,
    base_ref: str = DEFAULT_BASE_REF,
    worktrees_root: Optional[str] = None,
    git_exe: Optional[str] = None,
) -> Dict[str, Any]:
    """为某个 Agent 创建隔离 worktree 与 ``agent/<agent>/<slug>-<tag>`` 分支。"""
    abs_repo = os.path.abspath(os.path.expanduser(str(repo_dir)))
    if not os.path.isdir(abs_repo):
        raise FileNotFoundError(f"repo_dir not found: {abs_repo}")

    safe_base = _validate_ref(base_ref)
    agent = sanitize_slug(agent_name)
    slug = sanitize_slug(task_slug)
    tag = uuid.uuid4().hex[:4]

    branch = f"{AGENT_BRANCH_PREFIX}{agent}/{slug}-{tag}"

    if worktrees_root:
        root = os.path.abspath(os.path.expanduser(str(worktrees_root)))
    else:
        repo_parent = os.path.dirname(abs_repo)
        repo_name = os.path.basename(abs_repo.rstrip("\\/")) or "repo"
        root = os.path.join(repo_parent, ".worktrees", repo_name)

    wt_path = os.path.join(root, f"{agent}-{slug}-{tag}")
    os.makedirs(root, exist_ok=True)

    run_git(
        abs_repo,
        ["worktree", "add", "-b", branch, wt_path, safe_base],
        git_exe=git_exe,
    )

    return {
        "repo_dir": abs_repo,
        "worktree_path": os.path.abspath(wt_path),
        "branch": branch,
        "base_ref": safe_base,
        "agent": agent,
    }


# --------------------------------------------------------------------------- #
# 6. 查看 diff / 状态
# --------------------------------------------------------------------------- #
def _parse_status_paths(status_short: str) -> List[str]:
    """从 ``git status --short`` 输出中提取变更路径（含未跟踪文件、重命名）。"""
    paths: List[str] = []
    for line in status_short.splitlines():
        if not line.strip():
            continue
        entry = line[3:] if len(line) > 3 else ""
        entry = entry.strip()
        if not entry:
            continue
        if " -> " in entry:  # 重命名/复制：取新路径
            entry = entry.split(" -> ")[-1].strip()
        if entry.startswith('"') and entry.endswith('"') and len(entry) > 1:
            entry = entry[1:-1]
        paths.append(entry)
    return paths


def diff_worktree(
    worktree_path: str,
    base_ref: Optional[str] = None,
    git_exe: Optional[str] = None,
) -> Dict[str, Any]:
    """返回 worktree 的 ``status --short``、``diff --stat`` 与变更文件列表。"""
    abs_wt = os.path.abspath(os.path.expanduser(str(worktree_path)))
    if not os.path.isdir(abs_wt):
        raise FileNotFoundError(f"worktree_path not found: {abs_wt}")

    status_short = (run_git(abs_wt, ["-c", "core.quotepath=false", "status", "--short"], git_exe=git_exe).stdout or "").rstrip("\r\n")

    diff_target = _validate_ref(base_ref) if base_ref else "HEAD"
    diff_args = ["-c", "core.quotepath=false", "diff", "--stat", diff_target, "--"]
    diff_stat = (run_git(abs_wt, diff_args, git_exe=git_exe).stdout or "").strip()

    changed_files = _parse_status_paths(status_short)
    return {
        "worktree_path": abs_wt,
        "status_short": status_short,
        "diff_stat": diff_stat,
        "changed_files": changed_files,
        "is_dirty": bool(status_short),
    }


# --------------------------------------------------------------------------- #
# 7. 安全清理 worktree
# --------------------------------------------------------------------------- #
def remove_worktree(
    repo_dir: str,
    worktree_path: str,
    force: bool = False,
    delete_branch: bool = False,
    branch_name: Optional[str] = None,
    git_exe: Optional[str] = None,
) -> Dict[str, Any]:
    """移除 worktree；仅当分支以 ``agent/`` 开头时才允许自动删除分支。"""
    abs_repo = os.path.abspath(os.path.expanduser(str(repo_dir)))
    abs_wt = os.path.abspath(os.path.expanduser(str(worktree_path)))
    if _norm_path(abs_wt) == _norm_path(abs_repo):
        raise ValueError(f"refusing to remove main repository worktree: {abs_wt}")

    bound_branch: Optional[str] = None
    found_wt = False
    target = _norm_path(abs_wt)
    for wt in list_worktrees(abs_repo, git_exe=git_exe):
        if _norm_path(wt.get("path", "")) == target:
            found_wt = True
            bound_branch = wt.get("branch") or None
            break

    if not found_wt:
        raise ValueError(f"worktree_path is not a registered worktree of {abs_repo}: {abs_wt}")
    if not bound_branch or not bound_branch.startswith(AGENT_BRANCH_PREFIX):
        raise ValueError(f"refusing to remove non-agent worktree (branch={bound_branch!r}): {abs_wt}")

    branch = bound_branch
    if branch_name and bound_branch and branch_name == bound_branch:
        branch = branch_name
    elif branch_name and bound_branch and branch_name != bound_branch:
        branch = None

    remove_args = ["worktree", "remove"]
    if force:
        remove_args.append("--force")
    remove_args.append(abs_wt)
    run_git(abs_repo, remove_args, git_exe=git_exe)

    deleted_branch: Optional[str] = None
    if delete_branch and branch and branch.startswith(AGENT_BRANCH_PREFIX):
        run_git(abs_repo, ["branch", "-D", branch], git_exe=git_exe)
        deleted_branch = branch

    return {
        "removed": True,
        "worktree_path": abs_wt,
        "branch_deleted": deleted_branch,
    }


# --------------------------------------------------------------------------- #
# 8. CLI
# --------------------------------------------------------------------------- #
def _build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="worktree_mgr.py",
        description="多 Agent 并行开发的安全 Git Worktree 管理工具（JSON 输出）",
    )
    sub = parser.add_subparsers(dest="command", required=True)

    p_create = sub.add_parser("create", help="创建隔离 worktree 与 agent 分支")
    p_create.add_argument("--repo", required=True, help="主仓库目录")
    p_create.add_argument("--agent", required=True, help="Agent 名称")
    p_create.add_argument("--task", required=True, help="任务描述（将规范化为 slug）")
    p_create.add_argument("--base-ref", default=DEFAULT_BASE_REF, help="基线 ref，默认 HEAD")
    p_create.add_argument("--worktrees-root", default=None, help="worktree 根目录")
    p_create.add_argument("--git-exe", default=None, help="git.exe 路径")

    p_list = sub.add_parser("list", help="列举所有 worktree")
    p_list.add_argument("--repo", required=True, help="主仓库目录")
    p_list.add_argument("--git-exe", default=None, help="git.exe 路径")

    p_diff = sub.add_parser("diff", help="查看 worktree 的变更")
    p_diff.add_argument("--worktree", required=True, help="worktree 目录")
    p_diff.add_argument("--base-ref", default=None, help="对比基线 ref")
    p_diff.add_argument("--git-exe", default=None, help="git.exe 路径")

    p_remove = sub.add_parser("remove", help="安全移除 worktree")
    p_remove.add_argument("--repo", required=True, help="主仓库目录")
    p_remove.add_argument("--worktree", required=True, help="worktree 目录")
    p_remove.add_argument("--force", action="store_true", help="强制移除")
    p_remove.add_argument("--delete-branch", action="store_true", help="同时删除分支（仅 agent/ 前缀）")
    p_remove.add_argument("--branch", default=None, help="显式指定分支名")
    p_remove.add_argument("--git-exe", default=None, help="git.exe 路径")

    return parser


def _emit(payload: Dict[str, Any]) -> None:
    text = json.dumps(payload, ensure_ascii=False, indent=2)
    try:
        sys.stdout.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
    except Exception:
        pass
    sys.stdout.write(text + "\n")
    sys.stdout.flush()


def main(argv: Optional[List[str]] = None) -> int:
    parser = _build_parser()
    args = parser.parse_args(argv)

    try:
        git_exe = args.git_exe or find_git_exe()

        if args.command == "create":
            result = create_worktree(
                repo_dir=args.repo,
                agent_name=args.agent,
                task_slug=args.task,
                base_ref=args.base_ref,
                worktrees_root=args.worktrees_root,
                git_exe=git_exe,
            )
            _emit({"ok": True, "action": "create", "result": result})

        elif args.command == "list":
            worktrees = list_worktrees(args.repo, git_exe=git_exe)
            _emit({"ok": True, "action": "list", "count": len(worktrees), "worktrees": worktrees})

        elif args.command == "diff":
            result = diff_worktree(args.worktree, base_ref=args.base_ref, git_exe=git_exe)
            _emit({"ok": True, "action": "diff", "result": result})

        elif args.command == "remove":
            result = remove_worktree(
                repo_dir=args.repo,
                worktree_path=args.worktree,
                force=args.force,
                delete_branch=args.delete_branch,
                branch_name=args.branch,
                git_exe=git_exe,
            )
            _emit({"ok": True, "action": "remove", "result": result})

        else:  # pragma: no cover - argparse 已保证
            parser.error(f"unknown command: {args.command}")
            return 2

    except Exception as exc:  # noqa: BLE001
        try:
            sys.stderr.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
        except Exception:
            pass
        sys.stderr.write(json.dumps(
            {"ok": False, "action": getattr(args, "command", None), "error": str(exc)},
            ensure_ascii=False,
        ) + "\n")
        return 1

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
