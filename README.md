<div align="center">
  <img src="assets/loomc_icon.png" width="84" alt="LoomC Logo" />
  <h1>LoomConsole (LoomC)</h1>
  <p><strong>The ~320 KB, zero-VRAM Windows orchestrator &amp; MCP token-saver for local AI.</strong></p>
  <p><strong>Windows 原生、321 KB 体积、零显存占用的本地多后端 AI 控制台与 MCP 协同省流底座。</strong></p>
</div>

![主对话界面](docs/images/main_chat.png)

> **核心亮点 — 任何任务后面加一句「调用 LoomC」，立刻自动分工省 Token！**  
> 一键接入你正在使用的 Agent（Antigravity / Codex / Claude Code / Cursor / Windsurf / DSH / Gemini CLI）后，无需记复杂提示词、无需提前手动打开软件：平时在任意任务末尾加上一句 **「调用 LoomC」**，Agent 会自动通过 `loomc` MCP + 内置 `loomc_guide` 分工向导，按你在 LoomC 设置页选定的 **参与度（轻量 / 均衡 / 深度）** 把编码、单测、文档、大文件预读派给本地 AI 执行，同时自动弹出 LoomC 实时展示工作流程与验收时间线。

`LoomConsole` 不是又一个笨重的 Electron 客户端，也不是试图替代 `dsh` / Cline 的全能型 Agent 平台。它是专门为 **Windows 本地玩家与多后端极客**打造的**极简零开销调度底座**——把 100% 的显存留给模型，用 321 KB 的原生 Win32 体积解决 **「多后端难管、Agent 太重、云端 Token 烧钱」** 三大痛点。

---

## 📊 v1.0.0 实测指标

| 指标 | 实测数据 | 意味着什么 |
| :--- | :--- | :--- |
| **二进制体积** | **321 KB**（`LoomC.exe`） | 双击即用，无 Electron / Node.js / Docker 运行时拖累 |
| **常驻内存** | **~29.2 MB**（GDI 43 / USER 104） | 后台常驻几乎无感，不抢系统内存 |
| **GPU 显存占用** | **0 MiB** | 零显存开销，把每一兆 VRAM 完整留给模型与上下文 |
| **一句话 MCP 协同** | **单次开发实测节省 14,653 云端 tokens** | 任意任务末尾加一句「调用 LoomC」，自动按参与度档位分工省流 |
| **文档与多模态** | **纯 .NET 零依赖原生解析** | 直接拖入 `.docx / .xlsx / .pptx`、代码与截图（支持 `Ctrl+V` 粘贴、自动缩图，历史不塞 Base64） |
| **内置轻量工具** | **9 个分级权限工具** | 零 Key 联网搜索/抓取 + 只读/写入分级弹窗确认（Win32 `system_info` 耗时 **1 ms**） |

---

## 🧭 为什么需要 `LoomC`？（生态位对照）

市面上已经有不少优秀的工具，但它们往往各自缺了一块关键拼图：

| 工具类型 | 代表项目 | 它们的强项 | `LoomC` 的错位优势 |
| :--- | :--- | :--- | :--- |
| **重量级 Agent 框架** | **`dsh`** / Cline / Claude Code | 插件生态庞大、多步任务编排强 | 动辄数百 MB 内存与高额固定提示词开销。`LoomC` **不跟它们卷插件数量**——既可作为它们底下的统一本地算力省流入口（一句「调用 LoomC」即接入），也能在你不想开重型框架时提供 **~29 MB 内存的轻量微内核体验**。 |
| **无头代理 / 多机网关** | **Olla** / **LiteLLM** | 多机负载均衡、高可用 API 路由 | 纯命令行/YAML 驱动，无原生桌面交互且代理本身开销偏重。`LoomC` 提供 **Windows 原生零显存控制台**，直观管理后端、上下文、思考深度与工单时间线。 |
| **单卡热切换代理** | **`llama-swap`** | 单卡按需停旧启新、热切模型 | 主要围绕 `llama-server` 配置文件驱动。`LoomC` 面向 **Ollama / LM Studio / `llama.cpp` / vLLM / Basalt / Jan / TabbyAPI** 多后端统一纳管，并内置 **MCP 协同省流 + Office/图片直拖**。 |

---

## ✨ 三个最核心的使用姿势

1. **一句话唤醒本地 AI 省流中枢（MCP 协同）**  
   在任何 Agent 对话里，只需在任务后加一句 **「调用 LoomC」**（例如：「帮我补全这个模块的单元测试并跑通，调用 LoomC」）。通过内置 `loomc` MCP 协议、自动下发的轻量托管规则与 `loomc_guide` 分工向导，云端大模型把编码、单测、文档、大文件预读派给本地模型，自己只做架构思考与最终复核——你可以在 LoomC 设置页随时切换 **「LoomC 参与度（轻量 / 均衡 / 深度）」**，全局同步生效。
2. **极简多模态与安全本机操作（轻量工具箱）**  
   不想为了读一个 Word/Excel、截个图问模型、或者搜一下本地文件就启动一套重型 Agent？直接把文件拖进 `LoomC.exe`（或 `Ctrl+V` 粘贴截图）。对话框底部一键开关 **「联网」** 与 **「电脑」**，内置 9 个工具覆盖**零 Key 联网搜索/抓取**与**分级权限电脑操作**（只读自动执行，写入/命令/打开程序弹窗确认，支持本会话自动允许）。
3. **把所有算力还给模型（Zero-VRAM）**  
   没有浏览器内核渲染，没有多余后台守护进程。对话框底部工具栏一键切换**思考深度**与**上下文长度（最高 256K）**，支持删除对话、撤回重编、重新生成、长思考/工具卡片内部滚动，实时掌控本地推理开销。

---

## 界面预览

| 工单三层工作台（项目 · 对话 · 工单） | 本地 AI 后端自动识别 |
| :---: | :---: |
| ![工单工作台](docs/images/jobs_workspace.png) | ![后端管理](docs/images/backend_manager.png) |

| Agent 平台一键接入（MCP） | 设置（含 LoomC 参与度调节） |
| :---: | :---: |
| ![Agent 接入](docs/images/agent_connect.png) | ![设置](docs/images/settings.png) |

---

## 30 秒快速开始

1. **方式 A（推荐 · 单文件图形安装包）**：从 [Releases](../../releases) 下载 **`LoomCSetup-v1.0.1-win64.exe`**（~344 KB），双击直接图形化安装（无需管理员权限、自动创建快捷方式、支持 Windows「应用和功能」卸载）。
2. **方式 B（便携绿色版）**：下载 **`LoomC-v1.0.1-win64.zip`** 解压到任意目录，双击 **`install.cmd`** 初始化。
3. 首次打开自动探测本机 AI 引擎并弹出 **Agent 接入向导**，勾选你正在使用的 Agent 平台并点击「应用」（自动注册 `loomc` MCP 并为支持的平台写入轻量路由规则，重启对应 Agent 后生效）。
4. 之后在任意 Agent 里，只需在任务末尾加一句 **「调用 LoomC」** 即可自动分工并弹出可视化窗口。
   - 更多用法见 [docs/AGENT_PROMPT.md](docs/AGENT_PROMPT.md)。

> **关于 Windows SmartScreen 安全提示**：由于本项目为个人开源发布，安装包未使用付费商业代码签名证书，Windows 首次运行时可能提示「Windows 已保护你的电脑（未知发布者）」。点击 **「更多信息」→「仍要运行」** 即可正常安装；每个版本的安装包均附带 **SHA256 校验值** 且支持通过 GitHub Actions 公开构建或本地 `.\scripts\build.ps1` 自行编译验证。

> **提示**：即使电脑没有安装 Python，控制台的**直接对话、多模态识图、Office 解析、联网与本机工具**仍可 100% 独立运行；安装 [Python 3.10+](https://www.python.org/downloads/) 后即可解锁自动发现与 MCP 多 Agent 协同。

---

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

| Agent 平台 | 配置格式 | 一键接入 MCP + 路由规则 |
|---|---|---|
| Google Antigravity | JSON (`mcpServers.loomc`) | ✅（自动安装 `loomc-router` 规则插件） |
| OpenAI Codex CLI | TOML (`mcp_servers.loomc`) | ✅（自动写入 `~/.codex/AGENTS.md` 托管块） |
| Claude Code | JSON (`mcpServers.loomc`) | ✅（自动写入 `~/.claude/CLAUDE.md` 托管块） |
| Gemini CLI | JSON (`mcpServers.loomc`) | ✅（自动写入 `~/.gemini/GEMINI.md` 托管块） |
| DeepSeek Harness | JSON (`mcpServers.loomc`) | ✅（直读 MCP `instructions` 与 `loomc_guide`） |
| Cursor IDE | JSON (`mcpServers.loomc`) | ✅ |
| Windsurf IDE | JSON (`mcpServers.loomc`) | ✅ |
| 其他自定义平台 | JSON / TOML | ✅ |

---

## ⚡ 隐私与部署

- **完全本地化**：便携版（含 `portable.flag`）数据存于同目录 `data/`；删除 `portable.flag` 后数据存于 `%LOCALAPPDATA%\LoomC`，无强制遥测、不写系统注册表。
- **零外部依赖**：纯原生 Windows `.NET Framework 4.x` 体验，修改任何 Agent 配置文件前均自动创建 `.bak` 备份。

---

## 从源码构建与测试

要求：Windows 10/11（自带 `.NET Framework 4.x`）、Python 3.10+。

```powershell
# 运行全部 Python 单元与端到端测试
py -3 -m unittest discover -s tests -p "test_*.py" -v

# 编译原生控制台
.\scripts\build.ps1

# 打包便携版 ZIP + 单文件图形安装器 (LoomCSetup-v1.0.1-win64.exe)
.\scripts\package_release.ps1 -Version 1.0.1
.\scripts\build_installer.ps1 -Version 1.0.1
```

## 开源协议

基于 [MIT License](LICENSE) 开源。
