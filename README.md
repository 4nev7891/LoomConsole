<div align="center">
  <img src="assets/loomc_icon.png" width="84" alt="LoomC Logo" />
  <h1>LoomConsole</h1>
  <p><strong>LoomC</strong> — 轻量、零显存、模型无关的 <strong>本地 AI 编排控制台</strong> —— 自动识别本机推理引擎，一键接入多 Agent 平台（MCP），派单时自动打开并实时可视化工作流程，把重活交给本地 AI，实实在在节省云端 Token。</p>
</div>

![主对话界面](docs/images/main_chat.png)

## 为什么做它？

用云端大模型（Claude / GPT / Gemini 等）协作写代码时，大量的**重复编码、单元测试、文档整理、日志排查**其实不需要消耗昂贵的云端 Token。**LoomC** 让你的电脑变成一个**随时待命、全程透明的本地 AI 执行工位**：

- **零显存占用**：纯原生 Windows GDI+（`.NET Framework 4.x`），`~235 KB` 体积、`~29 MB` 内存、`0 MiB` 显存，把每一 MB 显存都留给模型。
- **安装即识别本地 AI**：启动时自动并发探测 Ollama、LM Studio、Basalt、llama.cpp、vLLM/SGLang、Jan、TabbyAPI，也可手动添加任意 OpenAI 兼容端点。
- **多 Agent 统一接入（MCP）**：一键写入 7 大主流 Agent 平台配置（修改前自动 `.bak` 备份），并通过 MCP 协议自带的 `instructions` 自动教导 Agent 正确使用。
- **派单自动唤起可视化**：任何 Agent 派发工单时，默认自动打开/聚焦控制台并定位到该任务；控制台关着也能照常干活，事后打开仍可回放完整时间线。
- **真正省 Token**：支持本地直写文件 + 自动跑测试 + 失败自修（只回传简短回执），以及 `local_digest` 本地预读超大文件。

## 界面预览

| 工单三层工作台（项目 · 对话 · 工单） | 本地 AI 后端自动识别 |
| :---: | :---: |
| ![工单工作台](docs/images/jobs_workspace.png) | ![后端管理](docs/images/backend_manager.png) |

| Agent 平台一键接入（MCP） | 简洁设置 |
| :---: | :---: |
| ![Agent 接入](docs/images/agent_connect.png) | ![设置](docs/images/settings.png) |

## 三层解耦架构

```text
Antigravity / Codex / Claude Code / Cursor / Windsurf / DSH / Gemini CLI / 人类手动
            │  （统一入口：local_worker_mcp.py 或 local_worker.py CLI）
            ▼
  ┌──────────────────────────────────────────────────────────┐
  │ 第 1 层：统一工单调度器（Model-Agnostic，不依赖控制台开启）│
  │ · 读取便携 backend.json（屏蔽底层模型与引擎差异）           │
  │ · SSE 流式请求本地模型，原子写入工单状态/步骤/Token/验收     │
  │ · 触发 console_focus.json 自动唤起或聚焦控制台             │
  └──────────────────────────┬───────────────────────────────┘
                             │ 标准 OpenAI-compatible HTTP
                             ▼
  ┌──────────────────────────────────────────────────────────┐
  │ 第 2 层：可插拔本地推理后端（未来换模型/引擎只改配置）       │
  │ · Ollama / LM Studio / Basalt / llama.cpp / vLLM / Jan   │
  └──────────────────────────┬───────────────────────────────┘
                             ▲ （实时监听 live/jobs/，纯只读）
  ┌──────────────────────────┴───────────────────────────────┐
  │ 第 3 层：原生轻量控制台（LoomC.exe，0 MiB 显存）            │
  │ · 既能直接对话，又实时展示所有 Agent 的工单与验收时间线      │
  └──────────────────────────────────────────────────────────┘
```

## 30 秒快速开始（普通用户）

1. 从 [Releases](../../releases) 下载最新 `LoomC-v1.0.0-win64.zip` 并解压到任意英文/中文目录。
2. 双击 **`install.cmd`**（自动检测 Python 环境、扫描本机 AI 引擎、创建桌面快捷方式并启动 LoomC）。
3. 首次打开会弹出 **Agent 接入向导**，勾选你正在使用的 Agent 平台并点击「应用」（会自动注册 `loomc` MCP 并为支持的平台写入轻量路由规则，重启对应 Agent 后生效）。
4. 之后只需一句大白话：**「调用 LoomC 帮我写 xxx」** 或 **「调用 LoomC 预读 xxx」** 即可自动派单并弹出可视化窗口。
   - 更多说明见 [docs/AGENT_PROMPT.md](docs/AGENT_PROMPT.md)（也可在控制台「Agent 平台接入」弹窗里点击 **「复制提示词」**）。

> **提示**：即使电脑没有安装 Python，控制台的**直接对话**功能仍可独立运行；安装 [Python 3.10+](https://www.python.org/downloads/) 后即可解锁自动发现与 MCP 多 Agent 协作。

## 支持的本地 AI 引擎与 Agent 平台

| 本地 AI 引擎 | 默认探测端口 | 状态 |
|---|---|---|
| Ollama | `127.0.0.1:11434` | ✅ 自动识别（`/v1/models` + `/api/tags`） |
| LM Studio | `127.0.0.1:1234` | ✅ 自动识别 |
| Basalt | `127.0.0.1:8001` | ✅ 自动识别 + 专属上下文配置插件 |
| llama.cpp Server | `127.0.0.1:8080` | ✅ 自动识别 |
| vLLM / SGLang | `127.0.0.1:8000` | ✅ 自动识别（兼容空体 `/health`） |
| Jan Local Server | `127.0.0.1:1337` | ✅ 自动识别 |
| TabbyAPI | `127.0.0.1:5000` | ✅ 自动识别 |
| 任意 OpenAI 兼容端点 | 自定义 | ✅ 界面内手动添加 |

| Agent 平台 | 配置格式 | 一键接入 |
|---|---|---|
| Google Antigravity | JSON (`mcpServers`) | ✅ |
| OpenAI Codex CLI | TOML (`mcp_servers`) | ✅ |
| Claude Code | JSON (`mcpServers`) | ✅ |
| Cursor IDE | JSON (`mcpServers`) | ✅ |
| Windsurf IDE | JSON (`mcpServers`) | ✅ |
| DeepSeek Harness | JSON (`mcpServers`) | ✅ |
| Gemini CLI | JSON (`mcpServers`) | ✅ |
| 其他自定义平台 | JSON / TOML | ✅ |

## 数据存放与隐私说明

- **便携模式**：解压版自带 `portable.flag`，所有配置、聊天历史、工单记录均保存在同目录 `data/` 下，不写系统注册表。
- **标准模式**：删除 `portable.flag` 后，数据保存在 `%LOCALAPPDATA%\LoomC`。
- **零遥测、零云端上传**：所有通信仅发生在你配置的本地/自定义端点，修改 Agent 配置文件前均自动备份 `.bak`。

## 从源码构建与测试

要求：Windows 10/11（自带 `.NET Framework 4.x`）、Python 3.10+。

```powershell
# 运行全部 Python 单元与端到端测试
py -3 -m unittest discover -s tests -p "test_*.py" -v

# 编译原生控制台
.\scripts\build.ps1

# 打包 Windows 发布版 ZIP
.\scripts\package_release.ps1 -Version 1.0.0
```

## 开源协议

基于 [MIT License](LICENSE) 开源。
