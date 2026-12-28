# Changelog

## v1.0.0 — 首个开源预发布版

- **三层解耦、模型无关架构**：统一工单调度器 (`worker_bus.py` / `local_worker.py` / `local_worker_mcp.py`) + 可插拔本地推理后端 + 零显存原生轻量控制台 (`LoomC.exe`)。
- **开箱即用本地 AI 自动识别**：新增并发探测引擎 (`backend_discovery.py`) 与「本地 AI 后端」管理弹窗，自动识别 Ollama、LM Studio、Basalt、llama.cpp、vLLM/SGLang、Jan、TabbyAPI 及自定义 OpenAI 兼容端点。
- **零门槛多 Agent 接入**：支持 Antigravity、Codex CLI、Claude Code、Cursor、Windsurf、DeepSeek Harness、Gemini CLI 一键配置；通过 MCP `initialize.instructions` 与 `prompts` 自动注入协作规范，并内置一键复制 3 行引导提示词。
- **派单自动唤起与单实例聚焦**：Agent 派发工单时自动拉起或聚焦已运行的控制台并定位到该工单，设置中可一键开关。
- **全面代码审计与修复**：
  - 修复 Windows NTFS 并发读写 `PermissionError` 竞态（增加指数退避重试）。
  - 修复 `local_worker_mcp.py` 传入 `write_to_file` 时因运算符优先级丢失 `verify_cwd`/`context_files` 的问题。
  - 修复健康探测不兼容 Ollama（`/api/tags`）、LM Studio、vLLM（空响应 `/health`）的问题。
  - 修复 `write_to_file` 在非零退出或 `BLOCKED`/`NEED_INPUT` 状态下误覆盖源码的风险。
  - 修复标准 OpenAI 接口因非标参数导致 HTTP 400/422 的兼容性问题（按需传递 `reasoning_effort`，自动回退 `stream_options`）。
  - 彻底清除全部硬编码个人路径、模型名与硬件常量，支持便携模式与 `%LOCALAPPDATA%` 标准模式。
- **原生单文件图形安装器（`LoomCSetup`）**：新增零依赖 WinForms 图形安装器（`LoomCSetup-v1.0.0-win64.exe`，~339 KB），支持自定义路径（默认当前用户无需管理员权限）、桌面/开始菜单快捷方式、自动探测本机引擎、Windows「应用和功能」标准卸载与 `--silent` 静默安装。
- **一句话「调用 LoomC」与参与度调节**：MCP 服务名升级为 `loomc`，自动为支持的 Agent 平台写入轻量托管路由规则；新增 `loomc_guide` 动态分工向导与设置页「LoomC 参与度（轻量 / 均衡 / 深度）」三段切换。
- **对话体验、多模态与轻量工具箱**：新增删除对话、撤回并回填、重新生成、拖拽导入图片/Office（`.docx/.xlsx/.pptx`）与 `Ctrl+V` 贴图、9 个分级权限联网与本机工具、全局滚轮与长内容内部滚动，并根治中文命令与 GBK 文件乱码。
