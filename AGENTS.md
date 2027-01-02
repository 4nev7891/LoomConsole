# AGENTS.md — LoomConsole (LoomC) Contributor & Agent Guide

> This file gives any coding agent (Antigravity, Codex, Claude Code, Cursor, Windsurf, DSH, Gemini CLI) the exact project rules, architecture map, and verification commands with zero private paths.

## 1. Project Identity
- **Software name**: `LoomC`
- **Repository name**: `LoomConsole`
- **Positioning**: Ultra-lightweight, zero-VRAM, native Windows orchestrator & MCP token-saver for local AI backends (Ollama, LM Studio, Basalt, llama.cpp, vLLM/SGLang, Jan, TabbyAPI, and custom OpenAI-compatible endpoints).
- **Core UX promise**: After one-click MCP setup, users append **"调用 LoomC"** to any task in any supported Agent. The Agent reads `loomc_guide` / MCP `instructions`, delegates bounded work/digests to the local model according to the user's participation level (`light` / `balanced` / `heavy`), opens the live LoomC visual timeline, and verifies results with `record_worker_verify`.

## 2. Hard Constraints (Do Not Break)
1. **C# 5.0 / .NET Framework 4.x only**: Console and installer compile with `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`. **Forbidden syntax**: `$""` string interpolation, `?.` null-conditional, `nameof`, expression-bodied members `=>`, tuples `(a, b)`, `out var`. Zero external NuGet packages or third-party DLLs.
2. **Python 3.10+ stdlib only**: All files under `src/worker/` and `tests/` must use zero third-party packages (tests use `unittest`, not `pytest`). Use explicit UTF-8 I/O (`errors="replace"` where subprocess output may be GBK on Chinese Windows).
3. **Zero hardcoded personal paths**: Never commit machine-specific absolute user or local model directories into `src/`, `docs/`, `tests/`, or `AGENTS.md`.
4. **Zero-VRAM, low-memory, flat monochrome UI**: Pure GDI+ Zinc palette (white / light gray / charcoal `#18181B`), rounded flat minimalism, single-HWND custom controls where possible, zero Electron/WebView/Node/Docker.
5. **No full-disk scanning**: Local engine discovery probes default HTTP ports plus `PATH`/standard install locations, or inspects **only** the single folder explicitly chosen/dropped by the user (`max_depth=3`).
6. **Zero-Python console autonomy**: Direct chat, multimodal image/Office parsing, web/computer tools, folder-based backend import, and basic engine launching must work cleanly without Python installed.
7. **Timeout-only worker limit**: Do **not** re-introduce an artificial default `max_tokens` output cap in `local_worker_mcp.py` / `local_worker.py` / `LoomC.cs`. When omitted or `0`, omit `max_tokens` from the API payload and bound runaway jobs via `worker_timeout_sec` (default `300s`, configurable in Settings). Task delegation frequency/granularity is controlled by `participation_level`.
8. **Safety**: Never overwrite `write_to_file` targets on non-zero exit, `BLOCKED`, `NEED_INPUT`, unclosed code fences, or prose without a fenced code block. Always validate `job_id` against path traversal and git refs against `-` option injection. Preserve original `.bak` backups on first modification of Agent configs.

## 3. Repository Layout
```text
src/
  console/
    LoomC.cs                         # MainForm, MessageView, PlaceholderTextBox, chat loop, relative timestamps
    UiKit.cs                         # Flat monochrome GDI+ controls, AnimClock, DailySavingsPopoverForm, UsagePill
    loomc.ico / loomc_mark.png       # App icon & embedded brand mark
    plugins/
      AgentConnectPlugin.cs          # ConsolePrefs (incl. worker_timeout_sec), TokenSavingsSummary (21-day), MCP onboarding
      AgentToolsPlugin.cs            # 9 built-in tools (web_search/fetch + permission-gated local ops)
      AttachmentPlugin.cs            # Image/Office (.docx/.xlsx/.pptx)/text parser & attachment strip
      BackendAndMonitor.cs           # AppPaths, BackendRegistry, ContextConfig, AgentJobStore, 3-level workspace UI
      BackendManagerPlugin.cs        # Local AI backend discovery/switcher modal + folder import & drag-drop
      FolderBackendInspector.cs      # Zero-Python single-folder engine & non-default port static parser
      SettingsPlugin.cs              # Settings dialog (participation level, per-job timeout, switches)
  installer/
    LoomCSetup.cs                    # Native single-file GUI installer (embedded ZIP, per-user, uninstall.cmd, silent mode)
  worker/
    worker_bus.py                    # Portable event bus, atomic JSON writes, safe job_id validation, console focus signal
    local_worker.py                  # Streaming OpenAI-compatible worker client, receipt parser, timeout-only budget
    local_worker_mcp.py              # Concurrent JSON-RPC 2.0 MCP server (loomc_guide, dispatch, digest, verify, status, worktree)
    agent_connector.py               # 7 built-in + custom Agent MCP installer & managed routing rules
    backend_discovery.py             # Concurrent HTTP backend prober + inspect-folder / import-folder CLI
    folder_inspector.py              # Stdlib single-folder engine & static config/script port parser
    worktree_mgr.py                  # Safe Git worktree isolation (agent/* branches only)
scripts/
  build.ps1                          # Compile LoomC.exe via csc.exe
  package_release.ps1                # Package portable ZIP (creates portable.flag temporarily inside OutDir)
  build_installer.ps1                # Build single-file LoomCSetup-v<ver>-win64.exe
  install.ps1                        # Portable ZIP initializer
tests/
  test_*.py                          # Zero-dependency unittest suite
.github/workflows/
  ci.yml                             # Push/PR tests, build, package, hygiene check
  release.yml                        # Tag v* automated Release + SHA256SUMS.txt
```

## 4. Standard Verification Commands (PowerShell)
```powershell
# 1. Run all unit & E2E tests (zero external deps)
py -3 -m unittest discover -s tests -p "test_*.py" -v

# 2. Build native WinForms console
.\scripts\build.ps1 -OutDir dist\LoomC

# 3. Package portable ZIP & native GUI installer
.\scripts\package_release.ps1 -Version "1.0.1"
.\scripts\build_installer.ps1 -Version "1.0.1"
# Note: remove dist\LoomC\portable.flag and dist\LoomC\data if you run LoomC from dist\LoomC in per-user mode.

# 4. Privacy / hardcoded-path hygiene check
$hits = Select-String -Path "src\console\*.cs","src\console\plugins\*.cs","src\installer\*.cs","src\worker\*.py","AGENTS.md","README.md" -Pattern "C:\\Users\\[^\\]+\\|[D-Z]:\\(?:AI|Models)\\"
if ($hits) { $hits; exit 1 } else { "HYGIENE_OK" }
```

## 5. Conventions
- Keep changes minimal, clean, and strictly scoped.
- Update `tests/` for every behavioral change or bug fix.
- For UI edits, render offscreen previews or inspect the live window to verify zero clipping, zero overlap, and visual consistency with the flat monochrome palette.
- Never push or overwrite public GitHub Releases without explicit user confirmation.
