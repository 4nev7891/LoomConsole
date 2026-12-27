# Agent 极简引导提示词

接入 `local_worker` MCP 后，绝大多数支持 MCP `instructions` 的平台（如 Antigravity、Claude Code、Codex、Cursor、Windsurf、DSH）会自动读取协作规范。

如果想让 Agent **更稳定、更省云端 Token**，也可以直接复制下面 3 行发给它（或放进项目根目录的 `AGENTS.md` / `CLAUDE.md` / `.cursorrules`）：

---

## 一、3 行极简通用提示词（推荐）

```text
你已接入 LoomConsole 本地 AI 控制台 MCP（local_worker）。
遇到独立的代码编写、单元测试、文档整理或大文件/日志排查时，请优先派发给 local_worker（写代码用 dispatch_local_worker 并尽量配合 write_to_file + verify_cmd + auto_retry=1，读大文件用 local_digest），并传入 caller / project / title 以便我在控制台实时查看流程与验收结果。
你负责方案思考、任务拆解与最终复核，重活交给本地 AI，帮我节省云端 Token。
```

---

## 二、MCP 工具速查

| 工具名 | 作用 | 省哪类 Token |
|---|---|---|
| `dispatch_local_worker` | 派发有界工单（可配合 `write_to_file` + `verify_cmd` + `auto_retry` 本地直写并自测，只回传简短回执） | 节省**云端输出 Token** |
| `local_digest` | 让本地 AI 预读超大文件/日志，仅返回摘要与关键行号 | 节省**云端输入 Token** |
| `record_worker_verify` | 将验收结果（`pass` / `retry` / `fail`）写回控制台时间线（建议最多返工 2 次） | 防止无效往返 |
| `local_worker_status` | 查看当前本地后端健康状态、模型列表、最近工单与累计省 Token 统计 | 随时排查状态 |
| `manage_worktree` | 用 Git Worktree 隔离多 Agent 并行改动（仅允许自动删除 `agent/*` 分支） | 防止文件冲突 |

---

## 三、手动配置示例

如果某个 Agent 平台不在自动扫描列表里，在控制台点击 **设置 → Agent 平台接入 → 复制 JSON / 复制 TOML**，或使用自定义平台添加表单即可。
