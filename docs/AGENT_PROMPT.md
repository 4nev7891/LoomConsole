# Agent 极简引导提示词

接入 `loomc` MCP 后，Antigravity / Codex / Claude Code / Gemini CLI 会**自动写入轻量路由规则**，其他平台也会直接读取 `# loomc` MCP `instructions`。平时只需一句话：**「调用 LoomC 帮我……」**。

如果想让 Agent **更稳定、更省云端 Token**，也可以直接复制下面引导词发给它（或放进项目根目录的 `AGENTS.md` / `CLAUDE.md` / `.cursorrules`）：

---

## 一、极简通用提示词（含 5 条分工黄金法则）

```text
你已接入 LoomC（简称 loomc）本地 AI 控制台 MCP（loomc）。
当用户提到「调用 LoomC / 用 LoomC / loomc / 本地 AI」时，直接调用 loomc MCP（不确定分工时先调 loomc_guide），不要自己写脚本绕过：
1. 写代码 / 写测试 / 改文档：新建文件、独立模块/单测或 >50 行改动派 dispatch_local_worker（带 write_to_file + verify_cmd + auto_retry=1，大文件设 max_tokens=8192 或 reasoning_effort="none"）；<30 行局部微调由云端直改避免反亏 Token。
2. 契约上下文与并行：依赖项目已有类型/接口时必传 context_files（走本地 KV 缓存，0 云端 Token）防盲猜；多个独立子任务在同一轮并行派发。
3. 预读大文件 / 查日志：>300 行大文件或长日志调用 local_digest（<200 行小文件直读）。
4. 实时可视化与验收：保持 open_console=true 并传 caller / project / title / conversation_id；复核后用 record_worker_verify 回写 pass/retry/fail（最多返工 2 次）。
```

---

## 二、MCP 工具速查

| 工具名 | 作用 | 省哪类 Token |
|---|---|---|
| `loomc_guide` | 不确定任务分工时调用，返回当前参与度、止损阈值、最佳实践与后端状态 | 避免误派浪费 Token |
| `dispatch_local_worker` | 派发有界工单（可配合 `write_to_file` + `verify_cmd` + `auto_retry` 本地直写并自测，只回传简短回执） | 节省**云端输出 Token** |
| `local_digest` | 让本地 AI 预读超大文件/日志，仅返回摘要与关键行号 | 节省**云端输入 Token** |
| `record_worker_verify` | 将验收结果（`pass` / `retry` / `fail`）写回控制台时间线（建议最多返工 2 次） | 防止无效往返 |
| `local_worker_status` | 查看当前本地后端健康状态、模型列表、最近工单与累计省 Token 统计 | 随时排查状态 |
| `manage_worktree` | 用 Git Worktree 隔离多 Agent 并行改动（仅允许自动删除 `agent/*` 分支） | 防止文件冲突 |

---

## 三、在 LoomC 中实时调节参与度

在 LoomC 控制台 **设置 → 对话与协作 → LoomC 参与度** 中，可在三档之间随时切换：

| 档位 | 适用场景 |
|---|---|
| **轻量** | 仅显式提到「调用 LoomC」或独立样板/日志预读时派发 |
| **均衡** | 常规开发（推荐）：独立编码、单测、文档、大文件预读优先派本地 |
| **深度** | 最大化省 Token：除高层规划与终审外，几乎全部编码/单测/预读下沉本地 |

切换后 LoomC 会**自动同步已接入平台的托管规则**，同时每次工具回执都会**实时透传当前 `participation_level`**，无需重启 Agent 即可感知生效。

---

## 四、手动配置示例

如果某个 Agent 平台不在自动扫描列表里，在控制台点击 **设置 → Agent 平台接入 → 复制 JSON / 复制 TOML**，或使用自定义平台添加表单即可。
