# -*- coding: utf-8 -*-
"""patch_engine.py — P1-3 incremental search-replace patch engine for local_worker_mcp.py.

Pure Python 3.10+ standard library. Mirrors the C# IncrementalPatchEngine.cs contract:
SEARCH/REPLACE block parsing, JSON edits parsing, all-or-nothing hunk application,
and encoding/line-ending preserving atomic file IO.
"""

from __future__ import annotations

import json
import os
import re
import tempfile
import uuid
from dataclasses import dataclass, field
from typing import List, Optional, Tuple

try:  # sibling module (script / flat layout)
    from worker_bus import atomic_replace_with_retry
except ImportError:  # package layout
    from .worker_bus import atomic_replace_with_retry  # type: ignore


# ---------------------------------------------------------------------------
# Dataclasses
# ---------------------------------------------------------------------------


@dataclass
class PatchHunk:
    index: int
    search: str
    replace: str
    file_path: str = ""


@dataclass
class PatchParseResult:
    ok: bool
    hunks: List[PatchHunk] = field(default_factory=list)
    truncated: bool = False
    error: str = ""


@dataclass
class PatchApplyResult:
    ok: bool
    patched_text: str = ""
    hunks_applied: int = 0
    lines_added: int = 0
    lines_removed: int = 0
    error: str = ""


@dataclass
class FileEncodingInfo:
    encoding: str  # 'utf-8-sig' | 'utf-8' | 'utf-16-le' | 'utf-16-be' | 'gbk'
    has_bom: bool
    line_ending: str  # '\r\n' or '\n'


# ---------------------------------------------------------------------------
# Prompt hint
# ---------------------------------------------------------------------------


def build_patch_prompt_hint(target_file_path: str) -> str:
    return (
        "To modify the file, output ONLY incremental SEARCH/REPLACE patch blocks "
        "inside a single ```patch fenced code block (or a JSON edits list). "
        "Each block must use exactly this format:\n"
        "<<<<<<< SEARCH\n"
        "<exact existing lines copied verbatim from the file>\n"
        "=======\n"
        "<replacement lines>\n"
        ">>>>>>> REPLACE\n"
        f"Target file: {target_file_path}. "
        "Include enough surrounding context lines so each SEARCH block matches "
        "exactly once in the file. Do not output whole files, diffs, or commentary "
        "outside the patch blocks."
    )


# ---------------------------------------------------------------------------
# Parsing
# ---------------------------------------------------------------------------

_SEARCH_OPEN_RE = re.compile(r"^\s*<{5,}\s*SEARCH\b", re.IGNORECASE)
_SEPARATOR_RE = re.compile(r"^\s*={5,}\s*$")
_REPLACE_CLOSE_RE = re.compile(r"^\s*>{5,}\s*REPLACE\b", re.IGNORECASE)
_FENCE_RE = re.compile(r"^\s*```(\w*)\s*$")


def _normalize_text(text: str) -> str:
    return str(text or "").replace("\r\n", "\n").replace("\r", "\n")


def _parse_search_replace_blocks(model_output: str) -> Tuple[List[PatchHunk], bool]:
    """State-machine scan for SEARCH/REPLACE blocks. Returns (hunks, truncated)."""
    hunks: List[PatchHunk] = []
    lines = _normalize_text(model_output).split("\n")

    state = "idle"  # idle | search | replace
    search_lines: List[str] = []
    replace_lines: List[str] = []

    for line in lines:
        if state == "idle":
            if _SEARCH_OPEN_RE.match(line):
                state = "search"
                search_lines = []
            continue
        if state == "search":
            if _SEPARATOR_RE.match(line):
                state = "replace"
                replace_lines = []
            else:
                search_lines.append(line)
            continue
        if state == "replace":
            if _REPLACE_CLOSE_RE.match(line):
                hunks.append(
                    PatchHunk(
                        index=len(hunks) + 1,
                        search="\n".join(search_lines),
                        replace="\n".join(replace_lines),
                    )
                )
                state = "idle"
            else:
                replace_lines.append(line)

    truncated = state != "idle"
    return hunks, truncated


def _normalize_path_key(path: str) -> str:
    p = str(path or "").strip().replace("\\", "/")
    if not p:
        return ""
    try:
        p = os.path.normpath(p).replace("\\", "/")
    except (OSError, ValueError):
        pass
    return p.casefold()


def _path_matches(candidate: str, expected: str) -> bool:
    cand_key = _normalize_path_key(candidate)
    exp_key = _normalize_path_key(expected)
    if not cand_key or not exp_key:
        return True
    if cand_key == exp_key:
        return True
    if "/" not in cand_key:
        return os.path.basename(cand_key) == os.path.basename(exp_key)
    return False


def _extract_json_candidates(model_output: str) -> List[str]:
    """Yield candidate JSON strings from raw JSON output or fenced json/unlabeled blocks only.

    Avoids scanning arbitrary `[...]` / `{...}` literals embedded inside SEARCH/REPLACE code blocks.
    """
    text = _normalize_text(model_output).strip()
    candidates: List[str] = []
    if text and text[0] in "{[":
        candidates.append(text)

    fence_lines = text.split("\n")
    in_fence = False
    fence_lang = ""
    fence_buf: List[str] = []
    for line in fence_lines:
        m = _FENCE_RE.match(line)
        if m:
            if not in_fence:
                in_fence = True
                fence_lang = m.group(1).strip().lower()
                fence_buf = []
            else:
                if m.group(1).strip() == "":
                    body = "\n".join(fence_buf).strip()
                    if body and (fence_lang == "json" or (fence_lang == "" and body[0] in "{[")):
                        candidates.append(body)
                    in_fence = False
            continue
        if in_fence:
            fence_buf.append(line)

    return candidates


def _parse_json_edits(model_output: str) -> Optional[List[dict]]:
    for cand in _extract_json_candidates(model_output):
        cand = cand.strip()
        if not cand or cand[0] not in "{[":
            continue
        try:
            data = json.loads(cand)
        except ValueError:
            continue

        edits: Optional[List[dict]] = None
        if isinstance(data, dict):
            raw = data.get("edits")
            if isinstance(raw, list):
                edits = [e for e in raw if isinstance(e, dict)]
        elif isinstance(data, list):
            dict_items = [e for e in data if isinstance(e, dict)]
            if dict_items and any(("search" in e or "replace" in e) for e in dict_items):
                edits = dict_items

        if edits is not None:
            return edits
    return None


def parse_patches(model_output: str, expected_file_path: str = "") -> PatchParseResult:
    text = str(model_output or "")
    if not text.strip():
        return PatchParseResult(
            ok=False, hunks=[], error="No SEARCH/REPLACE patch blocks found in worker output"
        )

    # (b) Structured JSON edits take priority when present.
    json_edits = _parse_json_edits(text)
    if json_edits is not None:
        hunks: List[PatchHunk] = []
        for i, edit in enumerate(json_edits):
            search = str(edit.get("search") or "")
            if "replace" not in edit or edit.get("replace") is None:
                return PatchParseResult(
                    ok=False,
                    hunks=[],
                    error=f"Edit #{i + 1} is missing required 'replace' field",
                )
            replace = str(edit.get("replace"))
            file_path = str(edit.get("file_path") or "")
            if not search:
                return PatchParseResult(
                    ok=False,
                    hunks=[],
                    error=f"Edit #{i + 1} has an empty search block",
                )
            if expected_file_path and file_path and not _path_matches(file_path, expected_file_path):
                return PatchParseResult(
                    ok=False,
                    hunks=[],
                    error=(
                        f"Edit #{i + 1} file_path mismatch: got {file_path!r}, "
                        f"expected {expected_file_path!r}"
                    ),
                )
            hunks.append(
                PatchHunk(
                    index=i + 1,
                    search=search,
                    replace=replace,
                    file_path=file_path,
                )
            )
        if not hunks:
            return PatchParseResult(
                ok=False, hunks=[], error="No SEARCH/REPLACE patch blocks found in worker output"
            )
        return PatchParseResult(ok=True, hunks=hunks)

    # (a) SEARCH/REPLACE blocks (fenced or standalone).
    blocks, truncated = _parse_search_replace_blocks(text)
    if truncated:
        return PatchParseResult(
            ok=False, hunks=[], truncated=True, error="Unclosed SEARCH/REPLACE block"
        )
    if not blocks:
        return PatchParseResult(
            ok=False, hunks=[], error="No SEARCH/REPLACE patch blocks found in worker output"
        )

    if expected_file_path:
        for h in blocks:
            if h.file_path and not _path_matches(h.file_path, expected_file_path):
                return PatchParseResult(
                    ok=False,
                    hunks=[],
                    error=(
                        f"Hunk #{h.index} file_path mismatch: got {h.file_path!r}, "
                        f"expected {expected_file_path!r}"
                    ),
                )

    return PatchParseResult(ok=True, hunks=blocks)


# ---------------------------------------------------------------------------
# Application
# ---------------------------------------------------------------------------


def _find_all_occurrences(text: str, needle: str) -> List[int]:
    positions: List[int] = []
    if not needle:
        return positions
    start = 0
    while True:
        idx = text.find(needle, start)
        if idx < 0:
            break
        positions.append(idx)
        start = idx + 1
    return positions


def _line_number_at(text: str, char_index: int) -> int:
    return text.count("\n", 0, char_index) + 1


def _near_match_hint(text: str, search_block: str) -> str:
    """Build a 1-based line hint + ±1 line snippet for the first non-empty search line."""
    probe = ""
    for line in _normalize_text(search_block).split("\n"):
        stripped = line.strip()
        if stripped:
            probe = stripped
            break
    if not probe:
        return ""

    idx = text.find(probe)
    if idx < 0:
        return ""

    lines = text.split("\n")
    ln = _line_number_at(text, idx)
    lo = max(0, ln - 2)  # 1-based ln-1 -> 0-based ln-2
    hi = min(len(lines), ln + 1)  # include 1-based ln+1 line
    snippet = "\n".join(lines[lo:hi])
    if len(snippet) > 240:
        snippet = snippet[:237] + "..."
    return f" (near line {ln}: {snippet})"


def apply_hunks(original_content: str, hunks: List[PatchHunk]) -> PatchApplyResult:
    text = _normalize_text(original_content)
    hunks_applied = 0
    lines_added = 0
    lines_removed = 0

    for hunk in hunks or []:
        search = _normalize_text(hunk.search)
        replace = _normalize_text(hunk.replace)

        if not search:
            return PatchApplyResult(
                ok=False,
                error=f"Hunk #{hunk.index} search block is empty",
            )

        positions = _find_all_occurrences(text, search)
        if len(positions) == 0:
            hint = _near_match_hint(text, search)
            return PatchApplyResult(
                ok=False,
                error=f"Hunk #{hunk.index} search block not found in target file{hint}",
            )
        if len(positions) > 1:
            line_nums = ", ".join(str(_line_number_at(text, p)) for p in positions)
            return PatchApplyResult(
                ok=False,
                error=(
                    f"Hunk #{hunk.index} search block matched {len(positions)} times "
                    f"at lines {line_nums}; include more surrounding context"
                ),
            )

        pos = positions[0]
        text = text[:pos] + replace + text[pos + len(search):]
        hunks_applied += 1
        lines_added += len(replace.split("\n")) if replace else 0
        lines_removed += len(search.split("\n")) if search else 0

    return PatchApplyResult(
        ok=True,
        patched_text=text,
        hunks_applied=hunks_applied,
        lines_added=lines_added,
        lines_removed=lines_removed,
    )


# ---------------------------------------------------------------------------
# Encoding-preserving IO
# ---------------------------------------------------------------------------


def _detect_line_ending(text: str) -> str:
    return "\r\n" if "\r\n" in text else "\n"


def read_file_preserving_encoding(file_path: str) -> Tuple[str, FileEncodingInfo]:
    with open(file_path, "rb") as fh:
        raw = fh.read()

    encoding = "utf-8"
    has_bom = False
    body = raw

    if raw.startswith(b"\xef\xbb\xbf"):
        encoding, has_bom, body = "utf-8-sig", True, raw[3:]
    elif raw.startswith(b"\xff\xfe"):
        encoding, has_bom, body = "utf-16-le", True, raw[2:]
    elif raw.startswith(b"\xfe\xff"):
        encoding, has_bom, body = "utf-16-be", True, raw[2:]
    else:
        try:
            raw.decode("utf-8", errors="strict")
            encoding = "utf-8"
        except UnicodeDecodeError:
            try:
                raw.decode("gbk", errors="strict")
                encoding = "gbk"
            except UnicodeDecodeError:
                encoding = "gbk"  # last-resort lossy decode below

    try:
        text = body.decode(encoding, errors="strict")
    except (UnicodeDecodeError, LookupError):
        text = body.decode(encoding, errors="replace")

    return text, FileEncodingInfo(
        encoding=encoding, has_bom=has_bom, line_ending=_detect_line_ending(text)
    )


def write_file_preserving_encoding_atomic(
    file_path: str, normalized_lf_content: str, info: FileEncodingInfo
) -> None:
    target = os.path.abspath(str(file_path))
    parent = os.path.dirname(target)
    if parent:
        os.makedirs(parent, exist_ok=True)

    line_ending = info.line_ending if info.line_ending in ("\r\n", "\n") else "\n"
    out_text = _normalize_text(normalized_lf_content).replace("\n", line_ending)

    encoding = info.encoding or "utf-8"
    prefix = b""
    codec_encoding = encoding
    if encoding == "utf-16-le":
        codec_encoding = "utf-16-le"
        if info.has_bom:
            prefix = b"\xff\xfe"
    elif encoding == "utf-16-be":
        codec_encoding = "utf-16-be"
        if info.has_bom:
            prefix = b"\xfe\xff"

    data = prefix + out_text.encode(codec_encoding, errors="replace")

    fd, tmp_path = tempfile.mkstemp(
        dir=parent or ".", prefix=f".{os.path.basename(target)}.patch.", suffix=".tmp"
    )
    try:
        with os.fdopen(fd, "wb") as fh:
            fh.write(data)
            fh.flush()
            try:
                os.fsync(fh.fileno())
            except OSError:
                pass
        atomic_replace_with_retry(tmp_path, target)
    except BaseException:
        try:
            if os.path.exists(tmp_path):
                os.remove(tmp_path)
        except OSError:
            pass
        raise


__all__ = [
    "PatchHunk",
    "PatchParseResult",
    "PatchApplyResult",
    "FileEncodingInfo",
    "build_patch_prompt_hint",
    "parse_patches",
    "apply_hunks",
    "read_file_preserving_encoding",
    "write_file_preserving_encoding_atomic",
]