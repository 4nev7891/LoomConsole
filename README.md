<div align="center">
  <img src="assets/loomc_icon.png" width="84" alt="LoomC Logo" />
  <h1>LoomConsole (LoomC)</h1>
  <p><strong>Ultra-lightweight, zero-VRAM Windows orchestrator &amp; MCP token-saver for local AI.</strong></p>
  <p><strong>Windows 原生、超轻量、零显存占用的本地多后端 AI 控制台与 MCP 协同省流底座。</strong></p>

  <p>
    <a href="https://github.com/4nev7891/LoomConsole/releases"><img src="https://img.shields.io/github/v/release/4nev7891/LoomConsole?include_prereleases&style=flat-square&color=18181b" alt="Release" /></a>
    <a href="https://github.com/4nev7891/LoomConsole/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/4nev7891/LoomConsole/ci.yml?branch=main&style=flat-square&label=CI" alt="CI Status" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?style=flat-square" alt="Platform" />
    <img src="https://img.shields.io/badge/VRAM-0%20MiB-16a34a?style=flat-square" alt="0 MiB VRAM" />
    <img src="https://img.shields.io/badge/MCP-Native%20%2B%20Python%20Dual--Track-3776AB?style=flat-square" alt="Native + Python Dual-Track MCP" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-52525b?style=flat-square" alt="MIT License" /></a>
  </p>

  <p>
    <a href="#-核心亮点与使用姿势">核心特性</a> ·
    <a href="#-界面预览">界面预览</a> ·
    <a href="#-v110-实测指标">实测指标</a> ·
    <a href="#-环境要求">环境要求</a> ·
    <a href="#-30-秒快速开始">快速开始</a> ·
    <a href="#-安全隐私与权限边界">安全与隐私</a> ·
    <a href="#-免责声明">免责声明</a>
  </p>
</div>

![主对话界面](docs/images/main_chat.png)

> **一句话省流体验 — 任何任务后面加一句「调用 LoomC」，立刻自动分工省 Token！**  
> 一键接入你正在使用的 Agent（Antigravity / Codex / Claude Code / Cursor / Windsurf / DSH / Gemini CLI）后，无需记复杂提示词、无需提前手动打开软件、**甚至无需安装 Python**（`LoomC.exe --mcp` 原生内置完整 MCP 服务端）：平时在任意任务末尾加上一句 **「调用 LoomC」**，Agent 会自动通过 `loomc` MCP + 内置 `loomc_guide` 分工向导，按你在设置页选定的 **参与度（轻量 / 均衡 / 深度）** 把编码、局部补丁（`edit_file`）、单测、文档、大文件预读派给本地 AI 执行，并**静默浮现窗口（不抢输入焦点）**实时展示工作流程与验收时间线。

`LoomConsole` 不是又一个笨重的 Electron 客户端，也不是试图替代 `dsh` / Cline 的全能型 Agent 平台。它是专门为 **Windows 本地玩家与多后端极客**打造的**极简零开销调度底座**——把 100% 的显存留给模型，用纯原生 Win32 架构解决 **「多后端难管、Agent 太重、云端 Token 烧钱」** 三大痛点。

---

## 🧭 为什么需要 `LoomC`？（生态位对照）

市面上已经有不少优秀的工具，但它们往往各自缺了一块关键拼图：

| 工具类型 | 代表项目 | 它们的强项 | `LoomC` 的错位优势 |
| :--- | :--- | :--- | :--- |
| **重量级 Agent 框架** | **`dsh`** / Cline / Claude Code | 插件生态庞大、多步任务编排强 | 动辄数百 MB 内存与高额固定提示词开销。`LoomC` **不跟它们卷插件数量**——既可作为它们底下的统一本地算力省流入口（一句「调用 LoomC」即接入），也能在你不想开重型框架时提供**低内存原生微内核体验**。 |
| **无头代理 / 多机网关** | **Olla** / **LiteLLM** | 多机负载均衡、高可用 API 路由 | 纯命令行/YAML 驱动，无原生桌面交互且代理本身开销偏重。`LoomC` 提供 **Windows 原生零显存控制台**，直观管理后端、上下文、思考深度与工单时间线。 |
| **单卡热切换代理** | **`llama-swap`** | 单卡按需停旧启新、热切模型 | 主要围绕 `llama-server` 配置文件驱动。`LoomC` 面向 **Ollama / LM Studio / `llama.cpp` / vLLM / Basalt / Jan / TabbyAPI** 多后端统一纳管，并内置 **双轨 MCP 省流 + 增量补丁 + 多模态直拖 + 工作区安全边界**。 |

---

## ✨ 核心亮点与使用姿势

1. **一句话唤醒本地 AI 省流中枢（原生 `--mcp` + Python 双轨协同）**  
   - 在任何 Agent 对话里，只需在任务后加一句 **「调用 LoomC」**（例如：「帮我补全这个模块的单元测试并跑通，调用 LoomC」）。即使电脑**未安装 Python**，也可自动回落到单文件内嵌的原生 `LoomC.exe --mcp` 服务端，零依赖提供完整 MCP 协同。
   - **增量补丁模式（`edit_file`）**：修改大文件时优先采用精确唯一匹配的 Search/Replace 或 JSON `edits` 增量补丁，自动走本地 KV 缓存并保留原文件编码与换行符，实测较整文件重写**提速 3.3×、输出 Token 减少 87.9%**。
   - **静默浮现不打断输入**：Agent 派单时控制台自动以 `SWP_NOACTIVATE` 方式静默前置展示工单时间线，绝不抢占你正在打字的窗口焦点；顶栏实时显示 **「今日已省 tok」** 并支持点开查看最近 21 天每日柱状图（7 天/页，自动 `k`/`M` 单位）。
   - 支持在设置页随时切换 **「LoomC 参与度（轻量 / 均衡 / 深度）」**、**「工单默认思考深度」** 与 **「单次工单超时（默认 5 分钟，无人工输出 Token 截断）」**。
2. **极简多模态与安全本机 Agent 工具箱**  
   - 直接把图片（含**原生 WIC `.webp` 解码**、`.png`/`.jpg`）或 Office 文档（`.docx`/`.xlsx`/`.pptx`）拖进 `LoomC.exe`，或 `Ctrl+V` 粘贴截图/剪贴板 WebP。
   - 对话框底部一键开关 **「联网」** 与 **「电脑」**：支持多源零 Key 联网搜索与带 SSRF 校验的网页抓取（全局启用 TLS 1.2/1.3）；本机工具支持 `edit_file`（保持 UTF-8 BOM/无 BOM、UTF-16、GBK 原编码）、`grep_search`、**文件改动 Diff 卡片 + 一键安全撤销 Checkpoint**，以及不限轮次的自主工具调用。
   - **工作区上下文体验**：绑定工作区后自动感知项目规范（`AGENTS.md` / `.loomc.md`）；输入框顶栏实时显示**上下文水位胶囊**，支持一键 **`/compact` 压缩**（不拆断 `tool_call` 配对）与 **`/uncompact` 撤销**；内置 `update_plan` 折叠式步骤进度条实时追踪多步任务。
3. **把所有算力还给模型（Zero-VRAM & 原生暗黑/浅色双主题）**  
   - 纯 `.NET Framework 4.x` WinForms + GDI+ 原生架构（**`0 MiB VRAM`**），**曜石暗黑 / 瓷白浅色**一键热切、无缝 Win11 顶栏、无输入光标只读消息卡片、圆角 Markdown 代码块/对齐表格一键复制、零抖动流式输出与无色差自绘滚动条。
   - 「本地 AI 后端」支持并发端口探测以及**选/拖入单个引擎文件夹自动识别（未启动 + 非默认端口同样生效）**；冷启动按需懒加载历史会话与工单面板，60 秒静置稳态私有内存仅 **28.79 MB** 且零句柄漂移。

---

## 🖼️ 界面预览

| 工单三层工作台（项目 · 对话 · 工单） | 本地 AI 后端自动识别 |
| :---: | :---: |
| ![工单工作台](docs/images/jobs_workspace.png) | ![后端管理](docs/images/backend_manager.png) |

| Agent 平台一键接入（MCP） | 设置（参与度 · 思考深度 · 工作区安全 · 主题） |
| :---: | :---: |
| ![Agent 接入](docs/images/agent_connect.png) | ![设置](docs/images/settings.png) |

---

## 📊 v1.1.0 实测指标

> 测试日期：`2027-01-01` · 版本：`v1.1.0`（`97f26c8`） · 系统：`Windows 11 家庭版 中文版 (Build 26100)` · 显卡：`NVIDIA GeForce RTX 5080 Laptop GPU (Driver 616.92)` · 本地后端：`Basalt (qwen4-worker)`

### 二进制体积与原生资源占用

| 指标 | 实测值 | 备注 |
| :--- | :--- | :--- |
| `LoomC.exe` 体积 | **615.5 KB** (`630,272 B`) | 原生单 EXE（零第三方 DLL，内置 `--mcp` 服务端、安全守卫、WIC `.webp`、Diff 撤销与双主题 UI） |
| `LoomCSetup-v1.1.0-win64.exe` | **491.0 KB** (`502,784 B`) | 单文件免管理员图形安装器（支持 `--silent` 静默安装） |
| `LoomC-v1.1.0-win64.zip` | **403.7 KB** (`413,348 B`) | 便携绿色版 ZIP |
| 启动内存（T+3s） | Private WS **28.84 MB** / Total WS **77.16 MB** | GDI `56` · USER `116`（懒加载历史会话与工单面板） |
| 静置稳态（T+60s） | Private WS **28.79 MB** / Total WS **77.23 MB** | GDI `56` · USER `116`（60s 零句柄增长，内存稳定无漂移） |
| GPU 显存占用 | **0 MiB** | `nvidia-smi` 核验（0 GPU 上下文） |
| 自动化测试套件 | Python **143/143 OK** · C# **24/24 PASS** | 零第三方依赖（含路径逃逸/Junction/白名单对抗、JobObject 进程树回收、WIC `.webp` 与增量补丁测试） |

> 内存说明：**Private WorkingSet** 为任务管理器默认口径的进程活动私有工作集；**Total WorkingSet** 包含系统共享 DLL 页（如 `.NET Framework` / GDI+）。

### 真实 `loomc` MCP 协同省流实测

| 任务 | 模式 | 本地模型 | 输出规模 | 节省云端输入 / 输出 | 推理耗时 / 吞吐 | 验收状态 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| 353 行 Python 文件局部 18 行修改（对比 `write_to_file` 整文件重写 `10.40 s / 4,696 tok`） | `edit_file` 增量补丁 | `qwen4-worker` | 2 hunks (`+18/-12`) | 相比整写**输出减少 87.9%**（仅 **566** tok） | **3.16 s**（**提速 3.3×**） | ✅ 一次通过 `py_compile` |
| 从零编写线程安全令牌桶限流器与 13 项并发单测（无 `max_tokens` 上限 + 300s 超时） | `write_to_file` 新建 | `qwen4-worker` | 532 行 | **944** / **23,858** tok | **72.82 s**（首字 0.40 s · **329.3 tok/s**） | ✅ 通过（13/13 OK，0.054 s） |

---

## 💻 环境要求

### 运行环境

| 项目 | 最低要求（纯原生模式，免 Python） | 推荐要求（原生 + Python 双轨模式） | 说明 |
| :--- | :--- | :--- | :--- |
| **操作系统** | Windows 10 (1809+) / Windows 11 **64 位 (x64)** | Windows 10 / 11 **64 位 (x64)** | 原生 WinForms 架构，暂不支持 macOS / Linux / ARM64 原生构建 |
| **运行时** | `.NET Framework 4.7.2+`（推荐 `4.8`） | `.NET Framework 4.8` | Windows 10/11 系统自带，无需额外安装 |
| **Python** | **无需安装**（含内置 `LoomC.exe --mcp`） | **Python 3.10+**（仅标准库，零第三方依赖） | 无 Python 时对话、识图、Office/`.webp` 解析、本机工具与原生 MCP 均 100% 独立可用；安装 Python 后自动启用双轨协同与完整单测 |
| **本地推理后端** | 任意 OpenAI 兼容本地服务 | Ollama / LM Studio / `llama.cpp` / vLLM / Basalt 等 | **LoomC 不内置推理引擎与模型权重**，需用户自备本地或局域网推理服务 |
| **硬件资源** | 内存 `> 50 MB` 可用，**0 MiB 显存** | 视所加载本地模型而定 | LoomC 本体极低占用，实际 CPU / 内存 / GPU 显存需求完全取决于本地模型与后端 |
| **可选工具** | — | `Git 2.20+` | 仅在使用 `manage_worktree` 多 Agent 分支隔离功能时需要 |

### 从源码编译环境

- Windows 10/11 x64（系统自带 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，无需安装 Visual Studio 或 .NET SDK）
- PowerShell 5.1+ 或 PowerShell 7+
- Python 3.10+（用于运行 `unittest` 自动化测试套件）

---

## 🚀 30 秒快速开始

1. **方式 A（推荐 · 单文件图形安装包）**：从 [Releases](../../releases) 下载 **`LoomCSetup-v1.1.2-win64.exe`**，双击直接图形化安装（无需管理员权限、自动创建快捷方式、支持 `--silent` 静默更新与 Windows「应用和功能」标准卸载）。
2. **方式 B（便携绿色版）**：下载 **`LoomC-v1.1.2-win64.zip`** 解压到任意目录，双击 **`install.cmd`** 初始化。
3. 首次打开自动探测本机 AI 引擎并弹出 **Agent 接入向导**，勾选你正在使用的 Agent 平台并点击「应用」（自动注册 `loomc` MCP 并为支持的平台写入轻量路由规则，无 Python 环境自动配置原生 `LoomC.exe --mcp`，重启对应 Agent 后生效）。
4. 之后在任意 Agent 里，只需在任务末尾加一句 **「调用 LoomC」** 即可自动分工并静默浮现可视化窗口。
   - 更多用法见 [docs/AGENT_PROMPT.md](docs/AGENT_PROMPT.md)。

> **关于 Windows SmartScreen 安全提示**：由于本项目为个人开源发布，安装包未使用付费商业代码签名证书，Windows 首次运行时可能提示「Windows 已保护你的电脑（未知发布者）」。点击 **「更多信息」→「仍要运行」** 即可正常安装；每个版本的发布物均附带 **`SHA256SUMS.txt` 校验值**，你也可以随时通过 GitHub Actions 公开构建记录核验，或在本地执行 `.\scripts\build.ps1` 自行编译。

---

## 🔌 支持的本地 AI 引擎与 Agent 平台

### 本地 AI 引擎

| 本地 AI 引擎 | 默认探测端口 | 状态 |
| :--- | :--- | :--- |
| Ollama | `127.0.0.1:11434` | ✅ 自动识别（`/v1/models` + `/api/tags`） |
| LM Studio | `127.0.0.1:1234` | ✅ 自动识别 |
| Basalt | `127.0.0.1:8001` | ✅ 自动识别 + 专属上下文配置插件 |
| llama.cpp Server | `127.0.0.1:8080` | ✅ 自动识别 |
| vLLM / SGLang | `127.0.0.1:8000` | ✅ 自动识别（兼容空体 `/health`） |
| Jan Local Server | `127.0.0.1:1337` | ✅ 自动识别 |
| TabbyAPI | `127.0.0.1:5000` | ✅ 自动识别 |
| 任意 OpenAI 兼容端点 | 自定义 | ✅ 界面内手动添加 |

### Agent 平台一键接入

| Agent 平台 | 配置格式 | 一键接入 MCP + 路由规则 |
| :--- | :--- | :--- |
| Google Antigravity | JSON (`mcpServers.loomc`) | ✅（自动安装 `loomc-router` 规则插件；与 Gemini CLI 共存时自动去重） |
| OpenAI Codex CLI | TOML (`mcp_servers.loomc`，含 30s/300s 超时) | ✅（自动写入 `~/.codex/AGENTS.md` 托管块） |
| Claude Code | JSON (`mcpServers.loomc`) | ✅（自动写入 `~/.claude/CLAUDE.md` 托管块） |
| Gemini CLI | JSON (`mcpServers.loomc`，含 300s 超时) | ✅（自动写入 `~/.gemini/GEMINI.md` 托管块） |
| DeepSeek Harness | YAML (`cordis.patch.yml` `@deepseek-ai/dsh-mcp-client`) | ✅（自动同步多 profile，直读 MCP `instructions` 与 `loomc_guide`） |
| Cursor IDE | JSON (`mcpServers.loomc`) | ✅ |
| Windsurf IDE | JSON (`mcpServers.loomc`) | ✅（自动写入 `~/.codeium/windsurf/memories/global_rules.md` 托管块） |
| 其他自定义平台（含 VS Code） | JSON (`mcpServers`/`servers`) / TOML / YAML | ✅ |

---

## 🔐 安全、隐私与权限边界

- **完全本地化，零遥测**：便携版（含 `portable.flag`）数据存于同目录 `data/`；安装版数据存于 `%LOCALAPPDATA%\LoomC`。软件本身不收集任何使用统计、不主动上传本地对话或代码、不写系统注册表（安装器仅在用户确认后注册当前用户卸载项）。
- **工作区 / 完全权限双模式 + 五道安全边界**：
  - **路径防逃逸守卫（C# + Python 双轨等价）**：基于 Win32 `GetFinalPathNameByHandleW` 解析最终物理路径，硬拒绝路径穿越、兄弟目录绕过、NTFS Symlink/Junction 逃逸、UNC/设备前缀、ADS、Windows 保留设备名，并默认写保护工作区内的 `.git` / `.claude` / `.codex` / `.agents` 目录。
  - **进程树托管与灾难命令拦截**：Shell 子进程由 Win32 `JobObject`（`KILL_ON_JOB_CLOSE`）托管整棵进程树，超时或取消时彻底回收孙进程；内置永久不可覆写的灾难命令黑名单。
  - **细粒度两档命令白名单**：工作区模式下仅对只读 `git` 查询与本地单元测试提供纯内存态会话信任（冷启动自动归零，严格拦截 `; && || | > <` 等 Shell 注入），其余命令一律弹窗人工确认；亦可在设置中开启「严格工作区模式（禁用 `run_command`）」。
  - **文件改动 Checkpoint 与防误写**：内置 `edit_file`/`write_file` 落盘前自动按 SHA-256 备份并支持一键撤销（拦截外部二次修改冲突）；MCP `write_to_file` / `edit_file` 在异常退出、`BLOCKED`/`NEED_INPUT`、非完整代码块或匹配不唯一时绝不覆写源码；首次修改任何第三方 Agent 配置文件前均自动创建 `.bak` 备份。
  - **网络与文档防护**：`web_fetch` 阻断私网/回环地址 SSRF（含多跳重定向逐跳校验）；OOXML 解析内置 DTD 禁用与 16 MB Zip Bomb 防护；后端发现零全盘扫描（仅常规端口或用户手动指定目录，深度上限 3 层）。

---

## 🛠️ 从源码构建与测试

```powershell
# 1. 运行全部 Python 单元与端到端测试（零第三方依赖，149 项）
py -3 -m unittest discover -s tests -p "test_*.py" -v

# 2. 编译原生 WinForms 控制台（自动执行 26 项 C# 单元测试）
.\scripts\build.ps1

# 3. 打包便携版 ZIP + 单文件图形安装器 (LoomCSetup-v1.1.2-win64.exe)
.\scripts\package_release.ps1 -Version 1.1.2
.\scripts\build_installer.ps1 -Version 1.1.2
```

---

## ⚠️ 免责声明

使用本软件即表示你已阅读并同意以下条款：

1. **按「现状」提供（AS-IS）**：本项目基于 [MIT License](LICENSE) 开源，按「现状」提供，不附带任何明示或暗示的担保（包括但不限于适销性、特定用途适用性、稳定性或不侵权担保）。
2. **AI 输出与本机操作风险**：LoomC 仅作为本地 AI 调度与交互控制台，所有文本生成、代码变更与命令建议均来自你自行部署的本地模型或接入的第三方 Agent。AI 模型可能产生错误、遗漏或潜在破坏性操作。**在允许写入文件、执行本机命令或自动修改代码仓库前，请务必人工复核并做好 Git 提交或重要数据备份**；因使用本软件或其调度/执行结果造成的任何数据丢失、文件损坏、系统异常、财务或其他间接损失，作者与贡献者概不承担责任。
3. **联网功能与模型合规性**：用户需自行确保所使用的本地模型权重、第三方 API 服务及通过联网工具检索/访问的内容符合对应许可证、服务条款与所在地区法律法规，请勿将本工具用于任何违法违规或未经授权的自动化行为。
4. **性能与省流指标说明**：本文档展示的资源占用与 Token 省流数据均在特定软硬件环境与基准任务下测得，实际表现会因本地模型规模、推理框架、上下文长度、任务复杂度与参与度设置而异，不构成对所有场景的固定效果承诺。
5. **第三方商标与独立性声明**：文中提及的 Windows、Ollama、LM Studio、llama.cpp、vLLM、Claude Code、Codex、Cursor、Windsurf、Antigravity、Gemini 等名称及商标均归其各自权利人所有。LoomConsole 为独立开源项目，与上述任何公司、组织或产品均无官方隶属、合作或背书关系。

---

## 🤝 参与贡献与开源协议

- 欢迎通过 [Issues](../../issues) 反馈 Bug、兼容性问题或新后端适配建议，也欢迎直接提交 Pull Request。
- 本项目基于 [MIT License](LICENSE) 开源。如果 LoomC 帮你省下了可观的云端 Token，欢迎点一颗 ⭐ **Star** 支持项目持续维护！
