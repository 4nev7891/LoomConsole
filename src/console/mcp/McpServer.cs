// -*- coding: utf-8 -*-
// McpServer.cs — LoomC 原生 MCP 服务端入口（C# 5.0 / .NET Framework 4.x，零第三方依赖）
// JSON-RPC 2.0 over stdio；与 src/worker/local_worker_mcp.py 保持同契约。
// 严禁引用 System.Windows.Forms / System.Drawing；stdout 仅输出 JSON-RPC，日志一律走 stderr / --mcp-log。

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LoomC
{
    // -----------------------------------------------------------------------
    // 1. StdioTransport — 串行化 stdout 写出（无 BOM UTF-8，LF，AutoFlush）
    // -----------------------------------------------------------------------
    public class StdioTransport
    {
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        private readonly TextWriter _logWriter;
        private readonly object _stdoutLock = new object();

        public StdioTransport(Stream inputStream, Stream outputStream, TextWriter logWriter)
        {
            UTF8Encoding enc = new UTF8Encoding(false);
            _reader = new StreamReader(inputStream, enc);
            _writer = new StreamWriter(outputStream, enc);
            _writer.NewLine = "\n";
            _writer.AutoFlush = true;
            _logWriter = logWriter;
        }

        public string ReadLine()
        {
            return _reader.ReadLine();
        }

        public void WriteLine(string line)
        {
            lock (_stdoutLock)
            {
                _writer.Write(line ?? "");
                _writer.Write('\n');
                _writer.Flush();
            }
        }

        public void WriteJson(object payload)
        {
            WriteLine(McpJson.Serialize(payload));
        }

        public void Log(string message)
        {
            try
            {
                if (_logWriter != null)
                {
                    _logWriter.WriteLine(message);
                    _logWriter.Flush();
                }
            }
            catch
            {
                // 日志失败绝不影响主流程
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(IntPtr hFile);

        public static bool HasValidStandardHandles(out string reason)
        {
            reason = "";
            IntPtr stdin = GetStdHandle(-10);
            IntPtr stdout = GetStdHandle(-11);
            if (stdin == IntPtr.Zero || stdin == new IntPtr(-1))
            {
                reason = "stdin handle is invalid (zero or negative)";
                return false;
            }
            if (stdout == IntPtr.Zero || stdout == new IntPtr(-1))
            {
                reason = "stdout handle is invalid (zero or negative)";
                return false;
            }
            bool stdinRedirected = false;
            bool stdoutRedirected = false;
            try
            {
                stdinRedirected = Console.IsInputRedirected;
                stdoutRedirected = Console.IsOutputRedirected;
            }
            catch
            {
            }
            if (GetFileType(stdin) == 0 && !stdinRedirected)
            {
                reason = "stdin is not a pipe/character device and is not redirected";
                return false;
            }
            if (GetFileType(stdout) == 0 && !stdoutRedirected)
            {
                reason = "stdout is not a pipe/character device and is not redirected";
                return false;
            }
            return true;
        }
    }

    // -----------------------------------------------------------------------
    // 2. McpJsonRpcRouter — JSON-RPC 2.0 路由 + 6 个内置工具
    // -----------------------------------------------------------------------
    public class McpJsonRpcRouter
    {
        private const string ServerName = "loomc";
        private const string ServerVersion = "3.1.0-native";
        private const string DefaultProtocol = "2025-03-26";

        private static readonly string[] ReasoningEfforts = new string[] { "none", "low", "medium", "high", "xhigh" };

        private readonly Func<string, Dictionary<string, object>, string> _customToolExecutor;
        private readonly List<Dictionary<string, object>> _tools;
        private readonly List<Dictionary<string, object>> _prompts;

        public McpJsonRpcRouter() : this(null)
        {
        }

        public McpJsonRpcRouter(Func<string, Dictionary<string, object>, string> customToolExecutor)
        {
            _customToolExecutor = customToolExecutor;
            _tools = BuildTools();
            _prompts = BuildPrompts();
        }

        // ----- 通用 JSON-RPC 辅助 -----

        private static Dictionary<string, object> AsDict(object o)
        {
            return o as Dictionary<string, object>;
        }

        private static object GetVal(Dictionary<string, object> d, string key)
        {
            object v = null;
            if (d != null && d.TryGetValue(key, out v))
            {
                return v;
            }
            return null;
        }

        private static Dictionary<string, object> MakeResult(object id, object result)
        {
            Dictionary<string, object> resp = new Dictionary<string, object>();
            resp["jsonrpc"] = "2.0";
            resp["id"] = id;
            resp["result"] = result;
            return resp;
        }

        private static Dictionary<string, object> MakeError(object id, int code, string message)
        {
            Dictionary<string, object> err = new Dictionary<string, object>();
            err["code"] = code;
            err["message"] = message ?? "";
            Dictionary<string, object> resp = new Dictionary<string, object>();
            resp["jsonrpc"] = "2.0";
            resp["id"] = id;
            resp["error"] = err;
            return resp;
        }

        private static Dictionary<string, object> MakeToolContent(string text, bool isError)
        {
            Dictionary<string, object> item = new Dictionary<string, object>();
            item["type"] = "text";
            item["text"] = text ?? "";
            List<Dictionary<string, object>> content = new List<Dictionary<string, object>>();
            content.Add(item);
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["content"] = content;
            result["isError"] = isError;
            return result;
        }

        private static string Tail(string s, int max)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }
            s = s.Trim();
            return s.Length > max ? s.Substring(s.Length - max) : s;
        }

        private static string SanitizeSlug(string slug)
        {
            string s = Regex.Replace((slug ?? "").Trim(), @"[^A-Za-z0-9._-]", "-");
            if (s.Length == 0)
            {
                s = "task";
            }
            if (s.Length > 48)
            {
                s = s.Substring(0, 48);
            }
            return s;
        }

        // ----- 消息分发 -----

        public Dictionary<string, object> HandleMessage(Dictionary<string, object> msg)
        {
            if (msg == null)
            {
                return MakeError(null, -32600, "Invalid Request");
            }
            object idObj = GetVal(msg, "id");
            if (idObj == null)
            {
                return null; // notification：不响应
            }
            string method = McpJson.GetString(msg, "method", "");
            Dictionary<string, object> p = AsDict(GetVal(msg, "params"));
            if (p == null)
            {
                p = new Dictionary<string, object>();
            }

            if (method == "initialize")
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                string pv = McpJson.GetString(p, "protocolVersion", "").Trim();
                result["protocolVersion"] = pv.Length > 0 ? pv : DefaultProtocol;
                Dictionary<string, object> caps = new Dictionary<string, object>();
                caps["tools"] = new Dictionary<string, object>();
                caps["prompts"] = new Dictionary<string, object>();
                result["capabilities"] = caps;
                Dictionary<string, object> info = new Dictionary<string, object>();
                info["name"] = ServerName;
                info["version"] = ServerVersion;
                result["serverInfo"] = info;
                result["instructions"] = BuildInstructions();
                return MakeResult(idObj, result);
            }

            if (method == "ping")
            {
                return MakeResult(idObj, new Dictionary<string, object>());
            }

            if (method == "tools/list")
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["tools"] = _tools;
                return MakeResult(idObj, result);
            }

            if (method == "prompts/list")
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["prompts"] = _prompts;
                return MakeResult(idObj, result);
            }

            if (method == "prompts/get")
            {
                try
                {
                    Dictionary<string, object> promptResult = GetPrompt(
                        McpJson.GetString(p, "name", ""),
                        AsDict(GetVal(p, "arguments")));
                    return MakeResult(idObj, promptResult);
                }
                catch (Exception exc)
                {
                    return MakeError(idObj, -32602, exc.Message);
                }
            }

            if (method == "tools/call")
            {
                string name = McpJson.GetString(p, "name", "");
                Dictionary<string, object> arguments = AsDict(GetVal(p, "arguments"));
                if (arguments == null)
                {
                    arguments = new Dictionary<string, object>();
                }
                try
                {
                    string text = ExecuteTool(name, arguments);
                    return MakeResult(idObj, MakeToolContent(text, false));
                }
                catch (Exception exc)
                {
                    Dictionary<string, object> errPayload = new Dictionary<string, object>();
                    errPayload["ok"] = false;
                    errPayload["error"] = exc.GetType().Name + ": " + exc.Message;
                    return MakeResult(idObj, MakeToolContent(McpJson.Serialize(errPayload), true));
                }
            }

            return MakeError(idObj, -32601, "Method not found: " + method);
        }

        // ----- 主循环（并发 tools/call，EOF 前等待活跃任务） -----

        public void Serve(StdioTransport transport)
        {
            using (SemaphoreSlim throttle = new SemaphoreSlim(8, 8))
            {
                object activeLock = new object();
                Dictionary<int, Task> active = new Dictionary<int, Task>();
                int nextTaskId = 0;

                string line;
                while ((line = transport.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    Dictionary<string, object> msg = null;
                    try
                    {
                        object parsed = McpJson.DeserializeObject(line);
                        msg = parsed as Dictionary<string, object>;
                    }
                    catch
                    {
                        msg = null;
                    }
                    if (msg == null)
                    {
                        transport.WriteJson(MakeError(null, -32700, "Parse error"));
                        continue;
                    }

                    string method = McpJson.GetString(msg, "method", "");
                    if (method == "tools/call")
                    {
                        Dictionary<string, object> captured = msg;
                        int taskId = Interlocked.Increment(ref nextTaskId);
                        Task task = new Task(delegate
                        {
                            throttle.Wait();
                            try
                            {
                                Dictionary<string, object> resp = HandleMessage(captured);
                                if (resp != null)
                                {
                                    transport.WriteJson(resp);
                                }
                            }
                            catch (Exception exc)
                            {
                                transport.Log("[loomc-mcp] async tool error: " + exc.Message);
                                if (captured.ContainsKey("id"))
                                {
                                    object idObj = GetVal(captured, "id");
                                    transport.WriteJson(MakeError(idObj, -32603, "Internal error: " + exc.Message));
                                }
                            }
                            finally
                            {
                                throttle.Release();
                                lock (activeLock)
                                {
                                    active.Remove(taskId);
                                }
                            }
                        });
                        lock (activeLock)
                        {
                            active[taskId] = task;
                        }
                        task.Start();
                    }
                    else
                    {
                        Dictionary<string, object> resp = HandleMessage(msg);
                        if (resp != null)
                        {
                            transport.WriteJson(resp);
                        }
                    }
                }

                Task[] pending;
                lock (activeLock)
                {
                    pending = new Task[active.Count];
                    active.Values.CopyTo(pending, 0);
                }
                if (pending.Length > 0)
                {
                    try
                    {
                        Task.WaitAll(pending);
                    }
                    catch
                    {
                    }
                }
            }
        }

        // ----- 工具执行 -----

        private string ExecuteTool(string name, Dictionary<string, object> args)
        {
            if (_customToolExecutor != null)
            {
                return _customToolExecutor(name, args);
            }
            if (name == "loomc_guide")
            {
                return ToolLoomcGuide(args);
            }
            if (name == "dispatch_local_worker")
            {
                return ToolDispatchLocalWorker(args);
            }
            if (name == "local_digest")
            {
                return ToolLocalDigest(args);
            }
            if (name == "record_worker_verify")
            {
                return ToolRecordWorkerVerify(args);
            }
            if (name == "local_worker_status")
            {
                return ToolLocalWorkerStatus(args);
            }
            if (name == "manage_worktree")
            {
                return ToolManageWorktree(args);
            }
            throw new ArgumentException("unknown tool: " + name);
        }

        // ----- 参与度策略 / instructions -----

        private static Dictionary<string, object> ParticipationPolicy(string level)
        {
            Dictionary<string, object> pol = new Dictionary<string, object>();
            if (level == "light")
            {
                pol["label"] = "轻量协助（仅显式指令）";
                pol["summary"] = "Delegate only on explicit LoomC request, large-file digests, or isolated boilerplate/tests.";
                pol["delegate"] = new List<string>(new string[]
                {
                    "Explicit user request for LoomC / local AI",
                    "Large log/source pre-reading via local_digest",
                    "Isolated boilerplate, docstrings, or unit tests",
                });
                pol["keep"] = new List<string>(new string[]
                {
                    "Architecture, complex debugging, final review",
                });
            }
            else if (level == "heavy")
            {
                pol["label"] = "深度主工（最大化省 Token）";
                pol["summary"] = "Maximize cloud savings: delegate almost all coding, tests, docs, and large-file reading in parallel.";
                pol["delegate"] = new List<string>(new string[]
                {
                    "All bounded coding, tests, refactors, scripts, docs via dispatch_local_worker",
                    "All large-file/log reading via local_digest first",
                    "Self-fix loops with verify_cmd + auto_retry=1",
                });
                pol["keep"] = new List<string>(new string[]
                {
                    "High-level planning, work orders, diff review, record_worker_verify",
                });
            }
            else
            {
                level = "balanced";
                pol["label"] = "均衡分工（推荐）";
                pol["summary"] = "Delegate bounded coding, tests, docs, refactoring, and large-file digests; cloud handles design & review.";
                pol["delegate"] = new List<string>(new string[]
                {
                    "Bounded coding/refactoring (edit_file for >=200-line files or write_to_file for new files + verify_cmd + auto_retry=1)",
                    "Unit tests, fixtures, CLI wrappers, and docs",
                    "Large file/log pre-reading via local_digest",
                });
                pol["keep"] = new List<string>(new string[]
                {
                    "Planning, architecture, security review, final verify",
                });
            }
            pol["level"] = level;
            return pol;
        }

        private static string BuildInstructions()
        {
            string lvl = McpPaths.LoadParticipationLevel(null);
            Dictionary<string, object> pol = ParticipationPolicy(lvl);
            StringBuilder sb = new StringBuilder();
            sb.Append("Local AI worker via LoomC (`loomc`, 0 cloud token cost). Level: `").Append(McpJson.GetString(pol, "level", lvl))
              .Append("` (").Append(McpJson.GetString(pol, "label", "")).Append("). ")
              .Append(McpJson.GetString(pol, "summary", "")).Append("\n");
            sb.Append("On '调用 LoomC'/'use LoomC'/'loomc'/'local AI', call `loomc` MCP directly (or `loomc_guide`):\n");
            sb.Append("1. Code/tests/docs: `dispatch_local_worker` — `edit_file` (existing >=200-line files) or `write_to_file` (new files) + `verify_cmd` + `auto_retry:1`.\n");
            sb.Append("2. Contract: pass dependent files via `context_files` (local KV cache, 0 cloud tokens) or exact signatures.\n");
            sb.Append("3. Thresholds: edit <30 lines on cloud; delegate new/standalone/>50-line blocks. `local_digest` for >300-line files/logs; read <200-line files directly.\n");
            sb.Append("4. Fan out independent tasks in parallel. Keep `open_console:true`, pass `caller`/`project`/`title`/`conversation_id`, finish with `record_worker_verify` (max 2 retries).");
            return sb.ToString();
        }

        // ----- 工具 schema 构建辅助 -----

        private static Dictionary<string, object> Prop(string type, string description)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["type"] = type;
            if (description != null)
            {
                d["description"] = description;
            }
            return d;
        }

        private static Dictionary<string, object> StringArrayProp()
        {
            Dictionary<string, object> d = Prop("array", null);
            Dictionary<string, object> items = new Dictionary<string, object>();
            items["type"] = "string";
            d["items"] = items;
            return d;
        }

        private static Dictionary<string, object> MakeTool(string name, string description, Dictionary<string, object> properties, string[] required)
        {
            Dictionary<string, object> schema = new Dictionary<string, object>();
            schema["type"] = "object";
            schema["properties"] = properties;
            schema["required"] = required;
            Dictionary<string, object> tool = new Dictionary<string, object>();
            tool["name"] = name;
            tool["description"] = description;
            tool["inputSchema"] = schema;
            return tool;
        }

        private static List<Dictionary<string, object>> BuildTools()
        {
            List<Dictionary<string, object>> tools = new List<Dictionary<string, object>>();

            // loomc_guide
            Dictionary<string, object> guideProps = new Dictionary<string, object>();
            guideProps["backend"] = Prop("string", null);
            tools.Add(MakeTool("loomc_guide",
                "Get LoomC participation level, division rules, recipes, and backend status.",
                guideProps, new string[0]));

            // dispatch_local_worker
            Dictionary<string, object> dispProps = new Dictionary<string, object>();
            dispProps["task"] = Prop("string", "Bounded work order (goal, constraints, acceptance)");
            dispProps["caller"] = PropWith("string", null, "mcp", null);
            dispProps["project"] = PropWith("string", null, "", null);
            dispProps["conversation_id"] = PropWith("string", null, "", null);
            dispProps["conversation_title"] = PropWith("string", null, "", null);
            dispProps["title"] = PropWith("string", null, "", null);
            dispProps["context_files"] = StringArrayProp();
            dispProps["session_id"] = Prop("string", null);
            dispProps["reasoning_effort"] = PropWith("string", null, "low", ReasoningEfforts);
            dispProps["temperature"] = PropWith("number", null, 0.3, null);
            dispProps["max_tokens"] = Prop("integer", "Optional cap; 0/omitted=unlimited");
            dispProps["timeout_sec"] = Prop("integer", "Optional timeout (default 300s)");
            dispProps["stage"] = PropWith("string", null, "execute", new string[] { "execute", "plan" });
            dispProps["backend"] = Prop("string", null);
            dispProps["auto_start"] = PropWith("boolean", null, true, null);
            dispProps["open_console"] = PropWith("boolean", null, true, null);
            dispProps["write_to_file"] = Prop("string", "Full-file write path (excl. edit_file)");
            dispProps["edit_file"] = Prop("string", "Incremental SEARCH/REPLACE path (excl. write_to_file)");
            dispProps["verify_cmd"] = Prop("string", null);
            dispProps["verify_cwd"] = Prop("string", null);
            dispProps["auto_retry"] = PropWith("integer", null, 0, null);
            dispProps["return_content"] = Prop("boolean", null);
            tools.Add(MakeTool("dispatch_local_worker",
                "Delegate bounded code/test/doc work to LoomC local AI (saves cloud output tokens). Prefer edit_file (>=200-line files) or write_to_file (new files) + verify_cmd + auto_retry:1.",
                dispProps, new string[] { "task" }));

            // local_digest
            Dictionary<string, object> digProps = new Dictionary<string, object>();
            digProps["files"] = StringArrayProp();
            digProps["question"] = Prop("string", null);
            digProps["caller"] = PropWith("string", null, "mcp", null);
            digProps["project"] = PropWith("string", null, "", null);
            digProps["conversation_id"] = PropWith("string", null, "", null);
            digProps["conversation_title"] = PropWith("string", null, "", null);
            digProps["title"] = PropWith("string", null, "", null);
            digProps["max_tokens"] = PropWith("integer", "Default 2048; 0=unlimited", 2048, null);
            digProps["reasoning_effort"] = PropWith("string", null, "none", ReasoningEfforts);
            digProps["auto_start"] = PropWith("boolean", null, true, null);
            digProps["open_console"] = PropWith("boolean", null, true, null);
            digProps["backend"] = Prop("string", null);
            tools.Add(MakeTool("local_digest",
                "Use LoomC local AI to pre-read large files/logs and return dense summary with line numbers (saves cloud input tokens).",
                digProps, new string[] { "files", "question" }));

            // record_worker_verify
            Dictionary<string, object> verProps = new Dictionary<string, object>();
            verProps["job_id"] = Prop("string", null);
            verProps["result"] = PropWith("string", null, null, new string[] { "pass", "retry", "fail" });
            verProps["note"] = PropWith("string", null, "", null);
            verProps["backend"] = Prop("string", null);
            tools.Add(MakeTool("record_worker_verify",
                "Record pass/retry/fail review on LoomC job timeline (max 2 retries).",
                verProps, new string[] { "job_id", "result" }));

            // local_worker_status
            Dictionary<string, object> stProps = new Dictionary<string, object>();
            stProps["limit"] = PropWith("integer", null, 5, null);
            stProps["scan_backends"] = PropWith("boolean", null, false, null);
            stProps["backend"] = Prop("string", null);
            tools.Add(MakeTool("local_worker_status",
                "Check LoomC local AI backend health, recent jobs, and token savings.",
                stProps, new string[0]));

            // manage_worktree
            Dictionary<string, object> wtProps = new Dictionary<string, object>();
            wtProps["action"] = PropWith("string", null, null, new string[] { "create", "list", "diff", "remove" });
            wtProps["repo_dir"] = Prop("string", null);
            wtProps["worktree_path"] = Prop("string", null);
            wtProps["agent_name"] = Prop("string", null);
            wtProps["task_slug"] = Prop("string", null);
            wtProps["base_ref"] = PropWith("string", null, "HEAD", null);
            wtProps["force"] = PropWith("boolean", null, false, null);
            wtProps["delete_branch"] = PropWith("boolean", null, false, null);
            tools.Add(MakeTool("manage_worktree",
                "Manage Git worktrees for LoomC workflows (create/list/diff/remove; only deletes agent/* branches).",
                wtProps, new string[] { "action" }));

            return tools;
        }

        private static Dictionary<string, object> PropWith(string type, string desc, object defVal, string[] enumVals)
        {
            Dictionary<string, object> d = Prop(type, desc);
            if (enumVals != null) d["enum"] = enumVals;
            if (defVal != null) d["default"] = defVal;
            return d;
        }

        private static List<Dictionary<string, object>> BuildPrompts()
        {
            List<Dictionary<string, object>> prompts = new List<Dictionary<string, object>>();

            Dictionary<string, object> argGoal = new Dictionary<string, object>();
            argGoal["name"] = "goal"; argGoal["description"] = "一句话交付目标"; argGoal["required"] = true;
            Dictionary<string, object> argTarget = new Dictionary<string, object>();
            argTarget["name"] = "target_file"; argTarget["description"] = "输出文件路径"; argTarget["required"] = false;
            Dictionary<string, object> argVerify = new Dictionary<string, object>();
            argVerify["name"] = "verify_cmd"; argVerify["description"] = "本地自检命令"; argVerify["required"] = false;
            Dictionary<string, object> p1 = new Dictionary<string, object>();
            p1["name"] = "delegate_work_order";
            p1["description"] = "向本地 AI 派发结构化工程工单并自动本地写入与测试";
            p1["arguments"] = new List<Dictionary<string, object>>(new[] { argGoal, argTarget, argVerify });
            prompts.Add(p1);

            Dictionary<string, object> argFiles = new Dictionary<string, object>();
            argFiles["name"] = "files"; argFiles["description"] = "逗号分隔的文件路径"; argFiles["required"] = true;
            Dictionary<string, object> argQuestion = new Dictionary<string, object>();
            argQuestion["name"] = "question"; argQuestion["description"] = "要排查或总结的问题"; argQuestion["required"] = true;
            Dictionary<string, object> p2 = new Dictionary<string, object>();
            p2["name"] = "digest_large_files";
            p2["description"] = "使用本地 AI 预读大文件或日志并只返回精炼摘要与行号";
            p2["arguments"] = new List<Dictionary<string, object>>(new[] { argFiles, argQuestion });
            prompts.Add(p2);

            return prompts;
        }

        private static Dictionary<string, object> GetPrompt(string name, Dictionary<string, object> arguments)
        {
            if (arguments == null)
            {
                arguments = new Dictionary<string, object>();
            }
            if (name == "delegate_work_order")
            {
                string goal = McpJson.GetString(arguments, "goal", "<目标>");
                string target = McpJson.GetString(arguments, "target_file", "");
                string verify = McpJson.GetString(arguments, "verify_cmd", "");
                StringBuilder text = new StringBuilder();
                text.Append("请调用 loomc.dispatch_local_worker 完成以下工作单：\n");
                text.Append("- 目标：").Append(goal).Append("\n");
                text.Append("- 输出文件：").Append(target.Length > 0 ? target : "直接返回").Append("\n");
                text.Append("- 自检命令：").Append(verify.Length > 0 ? verify : "按验收标准自检").Append("\n");
                text.Append("- 要求：传 caller/project/title，新建文件用 write_to_file、修改大文件优先用 edit_file，配合 verify_cmd + auto_retry=1，完成后用 record_worker_verify 登记结果。");
                return MakePromptMessage("派发本地 AI 工单", text.ToString());
            }
            if (name == "digest_large_files")
            {
                string files = McpJson.GetString(arguments, "files", "");
                string question = McpJson.GetString(arguments, "question", "");
                StringBuilder text = new StringBuilder();
                text.Append("请先调用 loomc.local_digest 在本地预读这些文件，避免消耗云端输入 Token：\n");
                text.Append("- 文件：").Append(files).Append("\n");
                text.Append("- 问题：").Append(question);
                return MakePromptMessage("本地预读大文件", text.ToString());
            }
            throw new ArgumentException("unknown prompt: " + name);
        }

        private static Dictionary<string, object> MakePromptMessage(string description, string text)
        {
            Dictionary<string, object> content = new Dictionary<string, object>();
            content["type"] = "text";
            content["text"] = text;
            List<Dictionary<string, object>> messages = new List<Dictionary<string, object>>();
            Dictionary<string, object> msg = new Dictionary<string, object>();
            msg["role"] = "user";
            msg["content"] = content;
            messages.Add(msg);
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["description"] = description;
            result["messages"] = messages;
            return result;
        }

        // ----- 进程辅助 -----

        private static Dictionary<string, object> RunGit(string repoDir, string gitArgs)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "git";
                psi.Arguments = gitArgs;
                if (!string.IsNullOrEmpty(repoDir) && Directory.Exists(repoDir))
                {
                    psi.WorkingDirectory = repoDir;
                }
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
                ManagedProcessResult mpr = ManagedProcessRunner.Run(psi, 60000, CancellationToken.None, 262144, 65536);
                result["exit_code"] = mpr.TimedOut ? 124 : mpr.ExitCode;
                result["stdout"] = mpr.Stdout ?? "";
                result["stderr"] = mpr.TimedOut ? "git command timed out (60s)" : (mpr.Stderr ?? "");
            }
            catch (Exception exc)
            {
                result["exit_code"] = -1;
                result["stdout"] = "";
                result["stderr"] = exc.Message;
            }
            return result;
        }

        private static void LoadWorkspaceSecurityPrefs(out string permMode, out string wsRoot, out bool strictNoShell)
        {
            permMode = "workspace";
            wsRoot = "";
            strictNoShell = false;
            try
            {
                string prefsPath = McpPaths.PrefsPath;
                if (File.Exists(prefsPath))
                {
                    Dictionary<string, object> prefs = McpJson.DeserializeDict(File.ReadAllText(prefsPath, Encoding.UTF8));
                    permMode = McpJson.GetString(prefs, "permission_mode", "workspace").Trim().ToLowerInvariant();
                    wsRoot = McpJson.GetString(prefs, "workspace_root", "").Trim();
                    strictNoShell = McpJson.GetBool(prefs, "strict_workspace_no_shell", false);
                }
            }
            catch
            {
            }
        }

        private static void RecordVerifySafe(string liveDir, string jobId, string result, string note)
        {
            try
            {
                if (!string.IsNullOrEmpty(jobId))
                {
                    McpBackendClient.RecordVerify(liveDir, jobId, result, note);
                }
            }
            catch
            {
            }
        }

        private static List<string> ToStringList(object val)
        {
            List<string> list = new List<string>();
            IList raw = val as IList;
            if (raw != null)
            {
                foreach (object item in raw)
                {
                    string s = item as string;
                    if (!string.IsNullOrEmpty(s))
                    {
                        list.Add(s);
                    }
                }
            }
            return list;
        }

        // ----- 工具实现：loomc_guide -----

        private string ToolLoomcGuide(Dictionary<string, object> args)
        {
            string lvl = McpPaths.LoadParticipationLevel(null);
            Dictionary<string, object> pol = ParticipationPolicy(lvl);
            McpBackendConfig cfg = McpBackendClient.LoadBackendConfig(null, McpJson.GetString(args, "backend", ""));
            Dictionary<string, object> health = McpBackendClient.ProbeHealth(cfg, 1500);
            bool healthy = McpJson.GetBool(health, "reachable", false);

            Dictionary<string, object> workerLimits = new Dictionary<string, object>();
            workerLimits["timeout_sec"] = McpPaths.LoadWorkerTimeoutSec(null);
            workerLimits["max_tokens"] = "unlimited";
            workerLimits["default_reasoning_effort"] = McpPaths.LoadWorkerReasoningEffort(null);

            Dictionary<string, object> thresholds = new Dictionary<string, object>();
            thresholds["direct_cloud_edit"] = "<30 lines";
            thresholds["dispatch_worker_min"] = "new/standalone/>50 lines";
            thresholds["local_digest_min"] = ">300 lines/logs (<200 direct)";

            Dictionary<string, object> recipes = new Dictionary<string, object>();
            recipes["write_code_or_tests"] = "dispatch_local_worker(task,write_to_file,verify_cmd,auto_retry=1,caller,project,title)";
            recipes["patch_large_file"] = "dispatch_local_worker(task,edit_file,verify_cmd,auto_retry=1,caller,project,title)";
            recipes["digest_large_file"] = "local_digest(files,question,caller,project,title)";
            recipes["record_review"] = "record_worker_verify(job_id,result='pass'|'retry'|'fail',note)";

            Dictionary<string, object> backend = new Dictionary<string, object>();
            backend["id"] = cfg.Id;
            backend["display_name"] = cfg.DisplayName;
            backend["engine"] = cfg.Engine;
            backend["healthy"] = healthy;

            Dictionary<string, object> outDict = new Dictionary<string, object>();
            outDict["participation_level"] = McpJson.GetString(pol, "level", lvl);
            outDict["participation_label"] = McpJson.GetString(pol, "label", "");
            outDict["policy_summary"] = McpJson.GetString(pol, "summary", "");
            outDict["worker_limits"] = workerLimits;
            outDict["delegate_to_loomc"] = GetVal(pol, "delegate");
            outDict["keep_on_cloud"] = GetVal(pol, "keep");
            outDict["anti_overhead_thresholds"] = thresholds;
            outDict["best_practices"] = new List<string>(new string[]
            {
                "Pass dependent files via context_files (local KV cache, 0 cloud tok).",
                "Fan out independent tasks/digests in parallel.",
                "Pair edit_file (>=200 lines) or write_to_file (new) + verify_cmd + auto_retry=1.",
            });
            outDict["quick_recipes"] = recipes;
            outDict["backend"] = backend;
            return McpJson.Serialize(outDict);
        }

        // ----- 工具实现：dispatch_local_worker -----

        private string ToolDispatchLocalWorker(Dictionary<string, object> args)
        {
            string task = McpJson.GetString(args, "task", "").Trim();
            if (task.Length == 0)
            {
                throw new ArgumentException("task is required");
            }

            string writeToFile = McpPaths.ExpandUser(McpJson.GetString(args, "write_to_file", "").Trim());
            string editFile = McpPaths.ExpandUser(McpJson.GetString(args, "edit_file", "").Trim());
            if (writeToFile.Length > 0 && editFile.Length > 0)
            {
                Dictionary<string, object> err = new Dictionary<string, object>();
                err["ok"] = false;
                err["error"] = "edit_file and write_to_file are mutually exclusive";
                return McpJson.Serialize(err);
            }
            bool isPatchMode = editFile.Length > 0;
            string targetFileArg = isPatchMode ? editFile : writeToFile;
            string verifyCmd = McpJson.GetString(args, "verify_cmd", "").Trim();
            string verifyCwd = McpJson.GetString(args, "verify_cwd", "").Trim();

            string permMode, cfgWs;
            bool strictNoShell;
            LoadWorkspaceSecurityPrefs(out permMode, out cfgWs, out strictNoShell);
            // MCP 工单按单次工单自身的 verify_cwd / 目标文件自动锁定工作区，不受桌面端单目录 workspace_root 跨盘误伤
            string enforcedRoot = null;

            // Fail-fast 安全边界预检（在冷启动后端之前执行，避免非法请求空等 45s）
            if (targetFileArg.Length > 0)
            {
                string preWs;
                try { preWs = WorkspacePathGuard.InferJobWorkspaceRoot(verifyCwd, targetFileArg, enforcedRoot); }
                catch (Exception ex) { return PathGuardResult.Deny(ex.Message).ToAccessDeniedJson(); }
                PathGuardResult preGuard = WorkspacePathGuard.ValidatePath(preWs, targetFileArg, true);
                if (!preGuard.Allowed) { return preGuard.ToAccessDeniedJson(); }
                if (isPatchMode && !File.Exists(preGuard.ResolvedPath))
                {
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err["ok"] = false;
                    err["error"] = "edit_file target does not exist; use write_to_file for new files";
                    return McpJson.Serialize(err);
                }
            }
            if (verifyCmd.Length > 0)
            {
                if (strictNoShell)
                {
                    return PathGuardResult.Deny("strict_workspace_no_shell is enabled; verify_cmd blocked").ToAccessDeniedJson();
                }
                if (verifyCwd.Length > 0)
                {
                    PathGuardResult staticCwdCheck = WorkspacePathGuard.ValidateStaticPathOnly(verifyCwd, false);
                    if (!staticCwdCheck.Allowed) { return staticCwdCheck.ToAccessDeniedJson(); }
                }
                string jobWsForCmd = "";
                try
                {
                    jobWsForCmd = WorkspacePathGuard.InferJobWorkspaceRoot(verifyCwd, targetFileArg, enforcedRoot);
                }
                catch { }
                CommandCheckResult preCmd = (permMode != "full")
                    ? CommandSafetyGuard.CheckWorkspaceCommand(verifyCmd, jobWsForCmd)
                    : CommandSafetyGuard.CheckDisasterDeny(verifyCmd);
                if (!preCmd.Allowed) { return PathGuardResult.Deny(preCmd.Reason).ToAccessDeniedJson(); }
                if (verifyCwd.Length > 0 && enforcedRoot != null)
                {
                    PathGuardResult cwdCheck = WorkspacePathGuard.ValidatePath(enforcedRoot, verifyCwd, false);
                    if (!cwdCheck.Allowed) { return cwdCheck.ToAccessDeniedJson(); }
                }
            }

            List<string> contextFiles = ToStringList(GetVal(args, "context_files"));
            if (isPatchMode)
            {
                string editFull = Path.GetFullPath(editFile);
                bool alreadyInCtx = false;
                for (int ci = 0; ci < contextFiles.Count; ci++)
                {
                    try
                    {
                        if (string.Equals(Path.GetFullPath(contextFiles[ci]), editFull, StringComparison.OrdinalIgnoreCase))
                        {
                            alreadyInCtx = true;
                            break;
                        }
                    }
                    catch { }
                }
                if (!alreadyInCtx)
                {
                    contextFiles.Insert(0, editFile);
                }
            }
            for (int ci = 0; ci < contextFiles.Count; ci++)
            {
                string cp = (contextFiles[ci] ?? "").Trim();
                if (cp.Length == 0) { continue; }
                string slashNorm = cp.Replace('/', '\\');
                if (cp.IndexOf('\0') >= 0 || slashNorm.StartsWith(@"\\?\") || slashNorm.StartsWith(@"\\.\") || slashNorm.StartsWith(@"\\"))
                {
                    return PathGuardResult.Deny("forbidden UNC/device/NUL path in context_files").ToAccessDeniedJson();
                }
                if (enforcedRoot != null)
                {
                    PathGuardResult cCheck = WorkspacePathGuard.ValidatePath(enforcedRoot, cp, false);
                    if (!cCheck.Allowed) { return cCheck.ToAccessDeniedJson(); }
                }
            }

            McpBackendConfig cfg = McpBackendClient.LoadBackendConfig(null, McpJson.GetString(args, "backend", ""));
            string liveDir = cfg.LiveJobsDir;

            if (McpJson.GetBool(args, "auto_start", true))
            {
                string reason;
                if (!McpBackendClient.EnsureBackendReady(cfg, 45, out reason))
                {
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err["ok"] = false;
                    err["error"] = "backend not ready: " + reason;
                    return McpJson.Serialize(err);
                }
            }
            int autoRetry = McpJson.GetInt(args, "auto_retry", 0);
            if (autoRetry < 0) { autoRetry = 0; }
            if (autoRetry > 2) { autoRetry = 2; }

            bool returnContent;
            if (GetVal(args, "return_content") == null)
            {
                returnContent = targetFileArg.Length == 0;
            }
            else
            {
                returnContent = McpJson.GetBool(args, "return_content", true);
            }

            int effTimeout = McpJson.GetInt(args, "timeout_sec", McpPaths.LoadWorkerTimeoutSec(null));
            if (effTimeout < 30) { effTimeout = 30; }
            if (effTimeout > 3600) { effTimeout = 3600; }

            string caller = McpJson.GetString(args, "caller", "mcp");
            string project = McpJson.GetString(args, "project", "").Trim();
            string title = McpJson.GetString(args, "title", "");
            string sessionId = McpJson.GetString(args, "session_id", "").Trim();
            string convId = McpJson.GetString(args, "conversation_id", "").Trim();
            if (convId.Length == 0 && sessionId.Length > 0)
            {
                convId = sessionId;
            }
            string convTitle = McpJson.GetString(args, "conversation_title", "").Trim();
            string stage = McpJson.GetString(args, "stage", "execute");
            string rawReasoning = McpJson.GetString(args, "reasoning_effort", "").Trim().ToLowerInvariant();
            string reasoning = rawReasoning.Length > 0 ? rawReasoning : McpPaths.LoadWorkerReasoningEffort(null);
            double temperature = McpJson.GetDouble(args, "temperature", 0.3);
            int maxTokens = McpJson.GetInt(args, "max_tokens", 0);
            bool openConsole = McpJson.GetBool(args, "open_console", true);

            if (project.Length == 0)
            {
                List<string> hints = new List<string>(contextFiles);
                if (targetFileArg.Length > 0) { hints.Add(targetFileArg); }
                if (verifyCwd.Length > 0) { hints.Add(verifyCwd); }
                project = McpPaths.InferProjectName("", hints);
            }

            int retriesUsed = 0;
            string baseTask = isPatchMode
                ? (task + "\n\n" + IncrementalPatchEngine.BuildPatchPromptHint(editFile))
                : task;
            string currentTask = baseTask;
            string jobId = "";
            string content = "";
            string verifyTail = "";
            bool? passed = null;
            string writtenFile = "";
            int linesWritten = 0;
            int hunksApplied = 0;
            int linesAdded = 0;
            int linesRemoved = 0;
            string checkpointId = "";
            string firstCheckpointId = "";
            string writeError = "";
            McpWorkerResult wr = null;

            for (int attempt = 0; attempt <= autoRetry; attempt++)
            {
                passed = null;
                verifyTail = "";
                writtenFile = "";
                linesWritten = 0;
                hunksApplied = 0;
                linesAdded = 0;
                linesRemoved = 0;
                checkpointId = "";
                writeError = "";

                wr = McpBackendClient.RunCompletion(cfg, currentTask, contextFiles, caller, project, title,
                    convId, convTitle, stage, reasoning, temperature, maxTokens, effTimeout, openConsole, liveDir, sessionId);
                jobId = wr.JobId ?? "";
                content = wr.Content ?? "";
                string workerStatus = wr.Status;
                if (string.IsNullOrEmpty(workerStatus))
                {
                    workerStatus = wr.ReturnCode == 0 ? "DONE" : "ERROR";
                }
                workerStatus = workerStatus.ToUpperInvariant();

                if (wr.ReturnCode != 0)
                {
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err["ok"] = false;
                    err["job_id"] = jobId;
                    err["status"] = workerStatus;
                    err["returncode"] = wr.ReturnCode;
                    string errText = wr.Error ?? "";
                    if (string.IsNullOrEmpty(errText)) { errText = content; }
                    err["error"] = Tail(errText, 1200);
                    err["effective_timeout_sec"] = effTimeout;
                    return McpJson.Serialize(err);
                }

                string finishReason = "";
                if (wr.Metrics != null)
                {
                    finishReason = McpJson.GetString(wr.Metrics, "finish_reason", "");
                }
                bool hitLengthCap = finishReason.Trim().ToLowerInvariant() == "length";

                if (isPatchMode)
                {
                    if (workerStatus == "BLOCKED" || workerStatus == "NEED_INPUT" || workerStatus == "ERROR")
                    {
                        writeError = "Worker status is " + workerStatus + "; refused to patch target file";
                        verifyTail = writeError;
                        break;
                    }

                    PatchParseResult parsed = IncrementalPatchEngine.ParsePatches(content, editFile);
                    if (hitLengthCap || parsed.Truncated)
                    {
                        passed = false;
                        writeError = "Patch output truncated before closing markers; refused to modify target file";
                        verifyTail = writeError;
                        if (attempt < autoRetry)
                        {
                            retriesUsed++;
                            RecordVerifySafe(liveDir, jobId, "retry", "auto_retry " + retriesUsed + ": truncated patch");
                            reasoning = "none";
                            currentTask = baseTask + "\n\n--- OUTPUT TRUNCATED ---\n" + verifyTail;
                            continue;
                        }
                        break;
                    }
                    if (!parsed.Ok)
                    {
                        passed = false;
                        writeError = string.IsNullOrEmpty(parsed.Error) ? "No valid SEARCH/REPLACE patch blocks found" : parsed.Error;
                        verifyTail = writeError;
                        if (attempt < autoRetry)
                        {
                            retriesUsed++;
                            RecordVerifySafe(liveDir, jobId, "retry", "auto_retry " + retriesUsed + ": patch parse error");
                            currentTask = baseTask + "\n\n--- PATCH FORMAT ERROR ---\n" + writeError;
                            continue;
                        }
                        break;
                    }

                    string jobWs = WorkspacePathGuard.InferJobWorkspaceRoot(verifyCwd, editFile, enforcedRoot);
                    PathGuardResult guardRes = WorkspacePathGuard.ValidatePath(jobWs, editFile, true);
                    if (!guardRes.Allowed)
                    {
                        Dictionary<string, object> denied = new Dictionary<string, object>();
                        denied["ok"] = false;
                        denied["code"] = "ACCESS_DENIED";
                        denied["job_id"] = jobId;
                        denied["error"] = guardRes.Reason;
                        return McpJson.Serialize(denied);
                    }
                    string target = guardRes.ResolvedPath;
                    FileEncodingInfo encInfo;
                    string origText = IncrementalPatchEngine.ReadFilePreservingEncoding(target, out encInfo);
                    PatchApplyResult applied = IncrementalPatchEngine.ApplyHunks(origText, parsed.Hunks);
                    if (!applied.Ok)
                    {
                        passed = false;
                        writeError = applied.Error ?? "Failed to apply incremental patch";
                        verifyTail = writeError;
                        if (attempt < autoRetry)
                        {
                            retriesUsed++;
                            RecordVerifySafe(liveDir, jobId, "retry", "auto_retry " + retriesUsed + ": patch apply mismatch");
                            currentTask = baseTask + "\n\n--- PATCH APPLY FAILED ---\n" + writeError + "\nFix the SEARCH block to match the exact existing lines uniquely.";
                            continue;
                        }
                        break;
                    }

                    FileCheckpointRecord cpRec = null;
                    string cpRoot = FileCheckpointStore.DefaultCheckpointRoot();
                    try
                    {
                        string cpSess = "mcp-" + (convId.Length > 0 ? convId : "default");
                        cpRec = FileCheckpointStore.CaptureBeforeWrite(cpRoot, cpSess, jobId, target, permMode, jobWs);
                    }
                    catch { cpRec = null; }

                    IncrementalPatchEngine.WriteFilePreservingEncodingAtomic(target, applied.PatchedText, encInfo);

                    if (cpRec != null)
                    {
                        try
                        {
                            FileCheckpointStore.CompleteAfterWrite(cpRec, cpRoot, 50, 100L * 1024L * 1024L, 14);
                            checkpointId = cpRec.CheckpointId ?? "";
                            if (firstCheckpointId.Length == 0 && checkpointId.Length > 0)
                            {
                                firstCheckpointId = checkpointId;
                            }
                        }
                        catch { }
                    }

                    writtenFile = target;
                    hunksApplied = applied.HunksApplied;
                    linesAdded = applied.LinesAdded;
                    linesRemoved = applied.LinesRemoved;
                    linesWritten = applied.LinesAdded;
                }
                else
                {
                    CodeFenceResult fence = McpCodeFence.Extract(content);
                    bool truncated = fence.UnclosedFence || hitLengthCap;

                    if (writeToFile.Length > 0 && truncated)
                    {
                        passed = false;
                        verifyTail = "Output truncated before closing code fence; disabling reasoning on retry";
                        writeError = verifyTail;
                        if (attempt < autoRetry)
                        {
                            retriesUsed++;
                            RecordVerifySafe(liveDir, jobId, "retry", "auto_retry " + retriesUsed + ": truncated output");
                            reasoning = "none";
                            currentTask = baseTask + "\n\n--- OUTPUT TRUNCATED ---\n" + verifyTail;
                            continue;
                        }
                        break;
                    }

                    if (writeToFile.Length > 0 && !fence.HasFencedBlock)
                    {
                        passed = false;
                        writeError = "No fenced code block found in worker output; refused to overwrite target file";
                        verifyTail = writeError;
                        if (attempt < autoRetry)
                        {
                            retriesUsed++;
                            RecordVerifySafe(liveDir, jobId, "retry", "auto_retry " + retriesUsed + ": missing code fence");
                            currentTask = baseTask + "\n\n--- FORMAT ERROR ---\nWrap the complete deliverable in a fenced code block.";
                            continue;
                        }
                        break;
                    }

                    bool safeToWrite = writeToFile.Length > 0 && fence.HasFencedBlock && !truncated &&
                        workerStatus != "BLOCKED" && workerStatus != "NEED_INPUT" && workerStatus != "ERROR";
                    if (safeToWrite)
                    {
                        if (fence.Code.Trim().Length > 0)
                        {
                            string jobWs = WorkspacePathGuard.InferJobWorkspaceRoot(verifyCwd, writeToFile, enforcedRoot);
                            PathGuardResult guardRes = WorkspacePathGuard.ValidatePath(jobWs, writeToFile, true);
                            if (!guardRes.Allowed)
                            {
                                Dictionary<string, object> denied = new Dictionary<string, object>();
                                denied["ok"] = false;
                                denied["code"] = "ACCESS_DENIED";
                                denied["job_id"] = jobId;
                                denied["error"] = guardRes.Reason;
                                return McpJson.Serialize(denied);
                            }
                            string target = guardRes.ResolvedPath;
                            string parent = Path.GetDirectoryName(target);
                            if (!string.IsNullOrEmpty(parent))
                            {
                                Directory.CreateDirectory(parent);
                            }
                            McpPaths.AtomicWriteText(target, fence.Code);
                            writtenFile = target;
                            linesWritten = fence.Code.Split('\n').Length;
                        }
                        else
                        {
                            writeError = "Extracted code block is empty";
                        }
                    }
                }

                if (verifyCmd.Length > 0 && writtenFile.Length > 0)
                {
                    string jobWsExec = "";
                    try { jobWsExec = WorkspacePathGuard.InferJobWorkspaceRoot(verifyCwd, writtenFile, enforcedRoot); } catch { }
                    CommandCheckResult cmdCheck = (permMode != "full")
                        ? CommandSafetyGuard.CheckWorkspaceCommand(verifyCmd, jobWsExec)
                        : CommandSafetyGuard.CheckDisasterDeny(verifyCmd);
                    if (!cmdCheck.Allowed)
                    {
                        Dictionary<string, object> denied = new Dictionary<string, object>();
                        denied["ok"] = false;
                        denied["code"] = "ACCESS_DENIED";
                        denied["job_id"] = jobId;
                        denied["error"] = cmdCheck.Reason;
                        return McpJson.Serialize(denied);
                    }
                    string cwd = verifyCwd.Length > 0 ? verifyCwd : Path.GetDirectoryName(writtenFile);
                    ProcessStartInfo vpsi = new ProcessStartInfo();
                    vpsi.FileName = "cmd.exe";
                    vpsi.Arguments = "/c " + verifyCmd;
                    vpsi.WorkingDirectory = cwd;
                    vpsi.CreateNoWindow = true;
                    vpsi.UseShellExecute = false;
                    vpsi.RedirectStandardInput = true;
                    vpsi.RedirectStandardOutput = true;
                    vpsi.RedirectStandardError = true;
                    vpsi.StandardOutputEncoding = Encoding.UTF8;
                    vpsi.StandardErrorEncoding = Encoding.UTF8;
                    ManagedProcessResult mpr = ManagedProcessRunner.Run(vpsi, 120000, CancellationToken.None, 16000, 16000);
                    if (!mpr.TimedOut && mpr.ExitCode == 0)
                    {
                        passed = true;
                        verifyTail = "";
                    }
                    else
                    {
                        passed = false;
                        string combinedOut = mpr.TimedOut ? "verify_cmd timed out (120s)" : ((mpr.Stderr.Length > 0 ? mpr.Stderr : mpr.Stdout) ?? "");
                        verifyTail = Tail(combinedOut, 1200);
                    }

                    if (passed == false && attempt < autoRetry)
                    {
                        retriesUsed++;
                        RecordVerifySafe(liveDir, jobId, "retry", "auto_retry " + retriesUsed);
                        string patchNote = isPatchMode
                            ? "\nNote: the target file on disk already reflects your previous patch; emit SEARCH/REPLACE hunks against the CURRENT file in REFERENCE CONTEXT."
                            : "";
                        currentTask = baseTask + "\n\n--- VERIFICATION FAILED (tail) ---\n" + verifyTail + patchNote;
                        continue;
                    }
                    break;
                }
                break;
            }

            long localComp = 0;
            if (wr != null && wr.Metrics != null)
            {
                localComp = McpJson.GetInt(wr.Metrics, "completion_tokens", 0);
            }
            string curLevel = McpPaths.LoadParticipationLevel(null);
            string receiptSummary = "";
            if (wr != null && wr.Receipt != null)
            {
                string rs;
                if (wr.Receipt.TryGetValue("summary", out rs) && rs != null) receiptSummary = rs.Trim();
            }
            bool okFlag = wr != null && wr.ReturnCode == 0 &&
                (targetFileArg.Length == 0 || (writtenFile.Length > 0 && writeError.Length == 0)) &&
                !(passed == false);
            string statusBadge = wr != null && !string.IsNullOrEmpty(wr.Status) ? wr.Status : (wr != null && wr.ReturnCode == 0 ? "DONE" : "ERROR");
            if (jobId.Length > 0)
            {
                if (verifyCmd.Length > 0 && passed != null)
                {
                    RecordVerifySafe(liveDir, jobId, passed == true ? "pass" : "fail", Tail(verifyTail, 200));
                }
                else if (!okFlag)
                {
                    string failNote = writeError.Length > 0 ? writeError : (verifyTail.Length > 0 ? verifyTail : statusBadge);
                    RecordVerifySafe(liveDir, jobId, "fail", Tail(failNote, 200));
                }
            }
            long savedOut = okFlag ? localComp : 0;
            string effectiveCheckpointId = firstCheckpointId.Length > 0 ? firstCheckpointId : checkpointId;
            string editModeName = isPatchMode ? "patch" : (writeToFile.Length > 0 ? "write" : "none");
            string compactVerifyTail = (writeError.Length > 0 && verifyTail == writeError) ? "" : verifyTail;
            if (compactVerifyTail.Length > 0)
            {
                compactVerifyTail = Tail(Regex.Replace(compactVerifyTail.Replace("\r\n", "\n"), @"\n{3,}", "\n\n"), 900);
            }
            string shortSummary = receiptSummary.Length > 0 ? receiptSummary : Tail(content, 180);
            if (shortSummary.Length > 180) { shortSummary = shortSummary.Substring(0, 180); }

            Dictionary<string, object> outDict = new Dictionary<string, object>();
            outDict["ok"] = okFlag;
            outDict["job_id"] = jobId;
            outDict["status"] = statusBadge;
            outDict["edit_mode"] = editModeName;
            if (!returnContent && targetFileArg.Length > 0)
            {
                outDict["written_file"] = writtenFile;
                outDict["lines_written"] = linesWritten;
                if (isPatchMode)
                {
                    outDict["hunks_applied"] = hunksApplied;
                    outDict["lines_added"] = linesAdded;
                    outDict["lines_removed"] = linesRemoved;
                    if (effectiveCheckpointId.Length > 0) { outDict["checkpoint_id"] = effectiveCheckpointId; }
                }
                if (passed.HasValue) { outDict["verify_passed"] = passed.Value; }
                if (compactVerifyTail.Length > 0) { outDict["verify_tail"] = compactVerifyTail; }
                string finalError = writeError;
                if (finalError.Length == 0 && passed == false)
                {
                    finalError = "verify_cmd failed";
                }
                if (finalError.Length > 0) { outDict["error"] = finalError; }
                if (retriesUsed > 0) { outDict["retries_used"] = retriesUsed; }
                outDict["summary"] = shortSummary;
                outDict["saved_output_tokens"] = savedOut;
                if (!okFlag && localComp > 0) { outDict["local_completion_tokens"] = localComp; }
                outDict["participation_level"] = curLevel;
                outDict["effective_timeout_sec"] = effTimeout;
            }
            else
            {
                outDict["content"] = content;
                outDict["metrics"] = wr != null ? wr.Metrics : new Dictionary<string, object>();
                outDict["written_file"] = writtenFile;
                if (isPatchMode)
                {
                    outDict["hunks_applied"] = hunksApplied;
                    outDict["lines_added"] = linesAdded;
                    outDict["lines_removed"] = linesRemoved;
                    if (effectiveCheckpointId.Length > 0) { outDict["checkpoint_id"] = effectiveCheckpointId; }
                }
                outDict["verify_passed"] = passed;
                string finalError = writeError;
                if (finalError.Length == 0 && passed == false)
                {
                    finalError = verifyTail;
                }
                outDict["error"] = finalError;
                outDict["saved_output_tokens"] = savedOut;
                outDict["local_completion_tokens"] = localComp;
                outDict["participation_level"] = curLevel;
                outDict["effective_timeout_sec"] = effTimeout;
            }
            return McpJson.Serialize(outDict);
        }

        // ----- 工具实现：local_digest -----

        private string ToolLocalDigest(Dictionary<string, object> args)
        {
            List<string> files = ToStringList(GetVal(args, "files"));
            string question = McpJson.GetString(args, "question", "").Trim();
            if (files.Count == 0)
            {
                throw new ArgumentException("files is required");
            }
            if (question.Length == 0)
            {
                throw new ArgumentException("question is required");
            }

            // MCP local_digest 支持跨盘多项目只读预读，不受桌面端单目录 workspace_root 限制，仍拦截 NUL / UNC / 设备路径
            for (int fi = 0; fi < files.Count; fi++)
            {
                string fp = (files[fi] ?? "").Trim();
                if (fp.Length == 0) { continue; }
                string slashNorm = fp.Replace('/', '\\');
                if (fp.IndexOf('\0') >= 0 || slashNorm.StartsWith(@"\\?\") || slashNorm.StartsWith(@"\\.\") || slashNorm.StartsWith(@"\\"))
                {
                    return PathGuardResult.Deny("forbidden UNC/device/NUL path in files").ToAccessDeniedJson();
                }
            }

            McpBackendConfig cfg = McpBackendClient.LoadBackendConfig(null, McpJson.GetString(args, "backend", ""));
            string liveDir = cfg.LiveJobsDir;

            if (McpJson.GetBool(args, "auto_start", true))
            {
                string reason;
                if (!McpBackendClient.EnsureBackendReady(cfg, 45, out reason))
                {
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err["ok"] = false;
                    err["error"] = "backend not ready: " + reason;
                    return McpJson.Serialize(err);
                }
            }

            string caller = McpJson.GetString(args, "caller", "mcp");
            string project = McpJson.GetString(args, "project", "").Trim();
            string title = McpJson.GetString(args, "title", "");
            string sessionId = McpJson.GetString(args, "session_id", "").Trim();
            string convId = McpJson.GetString(args, "conversation_id", "").Trim();
            if (convId.Length == 0 && sessionId.Length > 0)
            {
                convId = sessionId;
            }
            string convTitle = McpJson.GetString(args, "conversation_title", "").Trim();
            int maxTokens = McpJson.GetInt(args, "max_tokens", 2048);
            string reasoning = McpJson.GetString(args, "reasoning_effort", "none");
            bool openConsole = McpJson.GetBool(args, "open_console", true);

            if (project.Length == 0)
            {
                project = McpPaths.InferProjectName("", files);
            }

            string digestPrompt =
                "[DIGEST MODE: Answer concisely with exact file paths, symbol names, and 1-based line ranges; " +
                "omit filler and do not paste long raw code blocks unless required.]\n" + question;
            Stopwatch sw = Stopwatch.StartNew();
            McpWorkerResult wr = McpBackendClient.RunCompletion(cfg, digestPrompt, files, caller, project, title,
                convId, convTitle, "execute", reasoning, 0.1, maxTokens,
                McpPaths.LoadWorkerTimeoutSec(null), openConsole, liveDir, sessionId);
            double elapsed = Math.Round(sw.Elapsed.TotalSeconds, 2);

            Dictionary<string, object> outDict = new Dictionary<string, object>();
            if (wr.ReturnCode != 0)
            {
                outDict["ok"] = false;
                outDict["job_id"] = wr.JobId ?? "";
                string errText = wr.Error ?? "";
                if (string.IsNullOrEmpty(errText)) { errText = wr.Content ?? ""; }
                outDict["error"] = Tail(errText, 1000);
                outDict["elapsed_sec"] = elapsed;
                return McpJson.Serialize(outDict);
            }

            long savedIn = 0;
            bool truncatedDigest = false;
            if (wr.Metrics != null)
            {
                savedIn = McpJson.GetInt(wr.Metrics, "prompt_tokens", 0);
                string fr = McpJson.GetString(wr.Metrics, "finish_reason", "");
                if (string.Equals(fr, "length", StringComparison.OrdinalIgnoreCase))
                {
                    truncatedDigest = true;
                }
            }
            outDict["ok"] = true;
            outDict["job_id"] = wr.JobId ?? "";
            outDict["digest"] = wr.Content ?? "";
            outDict["saved_input_tokens"] = savedIn;
            if (truncatedDigest) { outDict["truncated"] = true; }
            outDict["elapsed_sec"] = elapsed;
            outDict["participation_level"] = McpPaths.LoadParticipationLevel(null);
            return McpJson.Serialize(outDict);
        }

        // ----- 工具实现：record_worker_verify -----

        private string ToolRecordWorkerVerify(Dictionary<string, object> args)
        {
            string jobId = McpJson.GetString(args, "job_id", "").Trim();
            string result = McpJson.GetString(args, "result", "").Trim();
            if (jobId.Length == 0)
            {
                throw new ArgumentException("job_id is required");
            }
            if (result != "pass" && result != "retry" && result != "fail")
            {
                throw new ArgumentException("result must be one of pass/retry/fail");
            }
            McpBackendConfig cfg = McpBackendClient.LoadBackendConfig(null, McpJson.GetString(args, "backend", ""));
            string liveDir = cfg.LiveJobsDir;
            Dictionary<string, object> data = McpBackendClient.RecordVerify(liveDir, jobId, result, McpJson.GetString(args, "note", ""));
            Dictionary<string, object> outDict = new Dictionary<string, object>();
            outDict["job_id"] = GetVal(data, "job_id");
            outDict["verify"] = GetVal(data, "verify");
            return McpJson.Serialize(outDict);
        }

        // ----- 工具实现：local_worker_status -----

        private string ToolLocalWorkerStatus(Dictionary<string, object> args)
        {
            McpBackendConfig cfg = McpBackendClient.LoadBackendConfig(null, McpJson.GetString(args, "backend", ""));
            string liveDir = cfg.LiveJobsDir;
            int limit = McpJson.GetInt(args, "limit", 5);

            Dictionary<string, object> health = McpBackendClient.ProbeHealth(cfg, 1500);
            bool healthy = McpJson.GetBool(health, "reachable", false);

            string[] summaryKeys = new string[] { "job_id", "caller", "project", "title", "state", "status_badge", "updated_at" };
            List<Dictionary<string, object>> jobs = McpBackendClient.ListJobs(liveDir, limit);
            List<Dictionary<string, object>> recent = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> job in jobs)
            {
                Dictionary<string, object> row = new Dictionary<string, object>();
                foreach (string key in summaryKeys)
                {
                    object val = GetVal(job, key);
                    if (val != null && !(val is string && ((string)val).Length == 0))
                    {
                        row[key] = val;
                    }
                }
                Dictionary<string, object> ver = GetVal(job, "verify") as Dictionary<string, object>;
                if (ver != null)
                {
                    string vr = McpJson.GetString(ver, "result", "");
                    if (vr.Length > 0) { row["verify"] = vr; }
                }
                recent.Add(row);
            }

            Dictionary<string, object> backend = new Dictionary<string, object>();
            backend["id"] = cfg.Id;
            backend["display_name"] = cfg.DisplayName;
            backend["engine"] = cfg.Engine;
            backend["base_url"] = cfg.BaseUrl;
            backend["model_alias"] = cfg.ModelAlias;

            Dictionary<string, object> outDict = new Dictionary<string, object>();
            outDict["backend"] = backend;
            outDict["healthy"] = healthy;
            outDict["models"] = GetVal(health, "models");
            outDict["recent_jobs"] = recent;
            outDict["savings"] = McpBackendClient.SummarizeTokenSavings(liveDir);
            outDict["participation_level"] = McpPaths.LoadParticipationLevel(null);
            if (McpJson.GetBool(args, "scan_backends", false))
            {
                outDict["discovered_backends"] = McpBackendClient.DiscoverLocalBackends(700);
            }
            return McpJson.Serialize(outDict);
        }

        // ----- 工具实现：manage_worktree -----

        private string ToolManageWorktree(Dictionary<string, object> args)
        {
            string action = McpJson.GetString(args, "action", "").Trim();
            string repoDir = McpJson.GetString(args, "repo_dir", ".");
            string wtPath = McpJson.GetString(args, "worktree_path", "").Trim();
            string agentName = McpJson.GetString(args, "agent_name", "agent");
            string taskSlug = McpJson.GetString(args, "task_slug", "task");
            string baseRef = McpJson.GetString(args, "base_ref", "HEAD");
            bool force = McpJson.GetBool(args, "force", false);
            bool deleteBranch = McpJson.GetBool(args, "delete_branch", false);

            if (baseRef.StartsWith("-") || baseRef.Contains("\"") || baseRef.EndsWith("\\") || baseRef.IndexOf('\n') >= 0 || baseRef.IndexOf('\r') >= 0)
            {
                throw new ArgumentException("base_ref contains unsafe characters (option/quote injection blocked)");
            }
            if (wtPath.Length > 0 && (wtPath.StartsWith("-") || wtPath.Contains("\"") || wtPath.IndexOf('\n') >= 0 || wtPath.IndexOf('\r') >= 0))
            {
                throw new ArgumentException("worktree_path contains unsafe characters (option/quote injection blocked)");
            }
            if (!string.IsNullOrEmpty(repoDir))
            {
                PathGuardResult repoCheck = WorkspacePathGuard.ValidateStaticPathOnly(repoDir, false);
                if (!repoCheck.Allowed)
                {
                    throw new UnauthorizedAccessException("repo_dir blocked: " + repoCheck.Reason);
                }
            }
            if (wtPath.Length > 0)
            {
                PathGuardResult wtCheck = WorkspacePathGuard.ValidateStaticPathOnly(wtPath, false);
                if (!wtCheck.Allowed)
                {
                    throw new UnauthorizedAccessException("worktree_path blocked: " + wtCheck.Reason);
                }
            }
            string cleanWtPath = wtPath.TrimEnd('\\');

            Dictionary<string, object> gitResult;
            if (action == "create")
            {
                if (!Directory.Exists(repoDir))
                {
                    throw new DirectoryNotFoundException("repo_dir does not exist: " + repoDir);
                }
                string branch = "agent/" + SanitizeSlug(agentName) + "/" + SanitizeSlug(taskSlug) + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
                if (cleanWtPath.Length == 0)
                {
                    cleanWtPath = Path.Combine(Path.GetTempPath(), "loomc_worktrees", branch.Replace('/', '_'));
                }
                string parent = Path.GetDirectoryName(cleanWtPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }
                gitResult = RunGit(repoDir, "worktree add -b \"" + branch + "\" \"" + cleanWtPath + "\" \"" + baseRef + "\"");
                gitResult["branch"] = branch;
                gitResult["worktree_path"] = cleanWtPath;
            }
            else if (action == "list")
            {
                if (!Directory.Exists(repoDir))
                {
                    throw new DirectoryNotFoundException("repo_dir does not exist: " + repoDir);
                }
                gitResult = RunGit(repoDir, "worktree list --porcelain");
            }
            else if (action == "diff")
            {
                if (cleanWtPath.Length == 0)
                {
                    throw new ArgumentException("worktree_path is required");
                }
                if (!Directory.Exists(cleanWtPath))
                {
                    throw new DirectoryNotFoundException("worktree_path does not exist: " + cleanWtPath);
                }
                string diffArgs = "diff";
                if (baseRef.Length > 0 && !baseRef.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    diffArgs = diffArgs + " \"" + baseRef + "\" --";
                }
                gitResult = RunGit(cleanWtPath, diffArgs);
            }
            else if (action == "remove")
            {
                if (!Directory.Exists(repoDir))
                {
                    throw new DirectoryNotFoundException("repo_dir does not exist: " + repoDir);
                }
                if (cleanWtPath.Length == 0)
                {
                    throw new ArgumentException("worktree_path is required");
                }
                string absRepo = Path.GetFullPath(repoDir).TrimEnd('\\');
                string absWt = Path.GetFullPath(cleanWtPath).TrimEnd('\\');
                if (string.Equals(absRepo, absWt, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("refusing to remove main repository worktree");
                }
                // 先在主仓库查询 worktree list，获取绑定分支并拒绝非 agent/* 工作区，避免删后查分支回退 CWD
                Dictionary<string, object> listRes = RunGit(repoDir, "worktree list --porcelain");
                string listOut = GetVal(listRes, "stdout") as string ?? "";
                string boundBranch = "";
                bool foundWt = false;
                string curWt = "";
                foreach (string rawLine in listOut.Replace("\r\n", "\n").Split('\n'))
                {
                    string ln = rawLine.Trim();
                    if (ln.StartsWith("worktree ", StringComparison.Ordinal))
                    {
                        curWt = Path.GetFullPath(ln.Substring(9).Trim()).TrimEnd('\\');
                    }
                    else if (ln.StartsWith("branch ", StringComparison.Ordinal) && string.Equals(curWt, absWt, StringComparison.OrdinalIgnoreCase))
                    {
                        foundWt = true;
                        string b = ln.Substring(7).Trim();
                        if (b.StartsWith("refs/heads/", StringComparison.Ordinal)) b = b.Substring(11);
                        boundBranch = b;
                    }
                    else if (ln.Length == 0)
                    {
                        if (string.Equals(curWt, absWt, StringComparison.OrdinalIgnoreCase)) foundWt = true;
                        curWt = "";
                    }
                }
                if (string.Equals(curWt, absWt, StringComparison.OrdinalIgnoreCase)) foundWt = true;
                if (!foundWt)
                {
                    throw new ArgumentException("worktree_path is not a registered worktree of repo_dir");
                }
                if (!boundBranch.StartsWith("agent/", StringComparison.Ordinal))
                {
                    throw new ArgumentException("refusing to remove non-agent worktree (branch=" + boundBranch + ")");
                }

                string removeArgs = "worktree remove \"" + absWt + "\"";
                if (force)
                {
                    removeArgs = removeArgs + " --force";
                }
                gitResult = RunGit(repoDir, removeArgs);

                if (deleteBranch && McpJson.GetInt(gitResult, "exit_code", -1) == 0)
                {
                    Dictionary<string, object> del = RunGit(repoDir, "branch -D \"" + boundBranch + "\"");
                    gitResult["branch_deleted"] = boundBranch;
                    gitResult["branch_delete_result"] = GetVal(del, "exit_code");
                }
            }
            else
            {
                throw new ArgumentException("unknown action: " + action);
            }

            Dictionary<string, object> outDict = new Dictionary<string, object>();
            outDict["action"] = action;
            outDict["result"] = gitResult;
            return McpJson.Serialize(outDict);
        }
    }

    // -----------------------------------------------------------------------
    // 3. McpEntry — --mcp / --stdio 入口
    // -----------------------------------------------------------------------
    public static class McpEntry
    {
        public static bool ShouldRunMcp(string[] args)
        {
            if (args == null)
            {
                return false;
            }
            foreach (string a in args)
            {
                if (a == null)
                {
                    continue;
                }
                string lower = a.Trim().ToLowerInvariant();
                if (lower == "--mcp" || lower == "--stdio")
                {
                    return true;
                }
            }
            return false;
        }

        public static int Run(string[] args)
        {
            TextWriter logWriter = Console.Error;
            bool portable = false;
            string logPath = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? "";
                    string lower = a.Trim().ToLowerInvariant();
                    if (lower == "--portable")
                    {
                        portable = true;
                    }
                    else if (lower.StartsWith("--mcp-log="))
                    {
                        logPath = a.Substring("--mcp-log=".Length).Trim();
                    }
                    else if (lower == "--mcp-log" && i + 1 < args.Length)
                    {
                        i++;
                        logPath = args[i].Trim();
                    }
                }
            }

            if (portable || McpPaths.HasPortableFlag(McpPaths.AppDir))
            {
                McpPaths.ForcePortable = true;
            }

            bool ownsLogWriter = false;
            if (logPath != null && logPath.Length > 0)
            {
                try
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(logPath));
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    logWriter = new StreamWriter(
                        new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.Read),
                        new UTF8Encoding(false));
                    ownsLogWriter = true;
                }
                catch
                {
                    logWriter = Console.Error;
                    ownsLogWriter = false;
                }
            }

            string reason;
            if (!StdioTransport.HasValidStandardHandles(out reason))
            {
                try
                {
                    logWriter.WriteLine("[loomc-mcp] invalid standard handles: " + reason);
                    logWriter.Flush();
                }
                catch
                {
                }
                finally
                {
                    if (ownsLogWriter && logWriter != null) { try { logWriter.Dispose(); } catch { } }
                }
                return 2;
            }

            try
            {
                StdioTransport transport = new StdioTransport(
                    Console.OpenStandardInput(), Console.OpenStandardOutput(), logWriter);
                McpJsonRpcRouter router = new McpJsonRpcRouter();
                router.Serve(transport);
                return 0;
            }
            catch (Exception exc)
            {
                try
                {
                    logWriter.WriteLine("[loomc-mcp] fatal: " + exc);
                    logWriter.Flush();
                }
                catch
                {
                }
                return 1;
            }
            finally
            {
                if (ownsLogWriter && logWriter != null)
                {
                    try { logWriter.Dispose(); } catch { }
                }
            }
        }
    }
}