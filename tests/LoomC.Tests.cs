// -*- coding: utf-8 -*-
// tests/LoomC.Tests.cs — LoomC 零依赖纯 C# 5.0 单元测试套件
// 编译：csc.exe /nologo /target:exe /out:tests\LoomC.Tests.exe
//        tests\LoomC.Tests.cs src\console\mcp\McpCore.cs src\console\mcp\McpServer.cs src\console\mcp\AgentConfigWriter.cs
// 运行：全部通过返回 0；任意失败打印堆栈并返回 1。
// 严格 C# 5.0：无插值字符串 / ?. / nameof / 表达式体成员 / 值元组 / out var / 模式匹配 / using var / catch when。
// 严禁 WinForms / Drawing；临时文件统一位于 %TEMP%\loomc_cs_test_<guid> 并在 finally 清理。

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;

namespace LoomC.Tests
{
    public static class TestProgram
    {
        // ------------------------------------------------------------------
        // 断言辅助
        // ------------------------------------------------------------------

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception("断言失败: " + message);
            }
        }

        private static void AssertEqual(object expected, object actual, string message)
        {
            if (!Equals(expected, actual))
            {
                throw new Exception(string.Format(CultureInfo.InvariantCulture,
                    "断言失败: {0}（期望 [{1}]，实际 [{2}]）", message,
                    Convert.ToString(expected, CultureInfo.InvariantCulture),
                    Convert.ToString(actual, CultureInfo.InvariantCulture)));
            }
        }

        private static void ExpectArgumentException(Action action, string message)
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                return;
            }
            catch (Exception exc)
            {
                throw new Exception(message + "：期望 ArgumentException，实际 " + exc.GetType().Name);
            }
            throw new Exception(message + "：未抛出任何异常");
        }

        private static string NewTempDir()
        {
            string p = Path.Combine(Path.GetTempPath(), "loomc_cs_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(p);
            return p;
        }

        private static void DeleteTemp(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
                // 清理失败绝不影响测试结果
            }
        }

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        public static int Main(string[] args)
        {
            List<string> names = new List<string>();
            List<Action> actions = new List<Action>();

            names.Add("TestNoBomUtf8StdioLoopback");
            actions.Add(new Action(TestNoBomUtf8StdioLoopback));
            names.Add("TestLargeJsonRpcCodec");
            actions.Add(new Action(TestLargeJsonRpcCodec));
            names.Add("TestNestedCodeFenceExtraction");
            actions.Add(new Action(TestNestedCodeFenceExtraction));
            names.Add("TestTomlMultilineAndCommentsPreserved");
            actions.Add(new Action(TestTomlMultilineAndCommentsPreserved));
            names.Add("TestFirstModificationBackupOnly");
            actions.Add(new Action(TestFirstModificationBackupOnly));
            names.Add("TestPythonStubFilteringAndDualTrack");
            actions.Add(new Action(TestPythonStubFilteringAndDualTrack));
            names.Add("TestSafeJobFileTraversalGuard");
            actions.Add(new Action(TestSafeJobFileTraversalGuard));
            names.Add("TestNoWinFormsAssemblyLoaded");
            actions.Add(new Action(TestNoWinFormsAssemblyLoaded));
            names.Add("TestWorkerReasoningEffortPref");
            actions.Add(new Action(TestWorkerReasoningEffortPref));
            names.Add("TestWorkspacePathGuardAdversarial");
            actions.Add(new Action(TestWorkspacePathGuardAdversarial));
            names.Add("TestWin32JobObjectKillsGrandchild");
            actions.Add(new Action(TestWin32JobObjectKillsGrandchild));
            names.Add("TestAgentLoopHelperEditGrepCompactAndStuck");
            actions.Add(new Action(TestAgentLoopHelperEditGrepCompactAndStuck));
            names.Add("TestMarkdownBlockParserAndTableAlignment");
            actions.Add(new Action(TestMarkdownBlockParserAndTableAlignment));
            names.Add("TestEditFilePreservesEncoding");
            actions.Add(new Action(TestEditFilePreservesEncoding));
            names.Add("TestNativeCompletionTimeoutAfterHeaders");
            actions.Add(new Action(TestNativeCompletionTimeoutAfterHeaders));
            names.Add("TestSecurityP0Regressions");
            actions.Add(new Action(TestSecurityP0Regressions));
            names.Add("TestBatch2ReliabilityRegressions");
            actions.Add(new Action(TestBatch2ReliabilityRegressions));

            int failed = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                try
                {
                    actions[i]();
                    Console.WriteLine("[PASS] " + names[i]);
                }
                catch (Exception exc)
                {
                    failed++;
                    Console.WriteLine("[FAIL] " + names[i]);
                    Console.WriteLine(exc.ToString());
                }
            }

            if (failed == 0)
            {
                Console.WriteLine("ALL TESTS PASSED (" + actions.Count + ")");
                return 0;
            }
            Console.WriteLine(failed + " TEST(S) FAILED");
            return 1;
        }

        // ------------------------------------------------------------------
        // 1. 无 BOM UTF-8 stdio 回环
        // ------------------------------------------------------------------

        private static void TestNoBomUtf8StdioLoopback()
        {
            MemoryStream input = new MemoryStream();
            MemoryStream output = new MemoryStream();
            UTF8Encoding enc = new UTF8Encoding(false);

            List<string> msgs = new List<string>();

            Dictionary<string, object> m1 = new Dictionary<string, object>();
            m1["jsonrpc"] = "2.0";
            m1["id"] = 1;
            m1["method"] = "initialize";
            Dictionary<string, object> p1 = new Dictionary<string, object>();
            p1["protocolVersion"] = "2025-03-26";
            m1["params"] = p1;
            msgs.Add(McpJson.Serialize(m1));

            Dictionary<string, object> m2 = new Dictionary<string, object>();
            m2["jsonrpc"] = "2.0";
            m2["id"] = 2;
            m2["method"] = "ping";
            msgs.Add(McpJson.Serialize(m2));

            Dictionary<string, object> m3 = new Dictionary<string, object>();
            m3["jsonrpc"] = "2.0";
            m3["id"] = 3;
            m3["method"] = "tools/list";
            msgs.Add(McpJson.Serialize(m3));

            Dictionary<string, object> m4 = new Dictionary<string, object>();
            m4["jsonrpc"] = "2.0";
            m4["id"] = 4;
            m4["method"] = "tools/call";
            Dictionary<string, object> p4 = new Dictionary<string, object>();
            p4["name"] = "echo";
            p4["arguments"] = new Dictionary<string, object>();
            m4["params"] = p4;
            msgs.Add(McpJson.Serialize(m4));

            StreamWriter writer = new StreamWriter(input, enc);
            for (int i = 0; i < msgs.Count; i++)
            {
                writer.Write(msgs[i]);
                writer.Write('\n');
            }
            writer.Flush();
            input.Position = 0;

            Func<string, Dictionary<string, object>, string> executor =
                delegate(string toolName, Dictionary<string, object> toolArgs)
                {
                    Dictionary<string, object> r = new Dictionary<string, object>();
                    r["echo"] = toolName;
                    return McpJson.Serialize(r);
                };

            McpJsonRpcRouter router = new McpJsonRpcRouter(executor);
            StdioTransport transport = new StdioTransport(input, output, TextWriter.Null);
            router.Serve(transport);

            byte[] bytes = output.ToArray();
            AssertTrue(bytes.Length > 3, "输出流不应为空");

            // 绝对不含 UTF-8 BOM (0xEF 0xBB 0xBF)
            for (int i = 0; i + 2 < bytes.Length; i++)
            {
                AssertTrue(!(bytes[i] == 0xEF && bytes[i + 1] == 0xBB && bytes[i + 2] == 0xBF),
                    "输出流在偏移 " + i + " 处包含 UTF-8 BOM");
            }
            AssertEqual((byte)0x7B, bytes[0], "输出应以 '{' 开头（无 BOM）");

            string text = enc.GetString(bytes);
            AssertTrue(!text.Contains("\r"), "行分隔必须为 \\n，不得出现 \\r");

            List<string> nonEmpty = new List<string>();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length > 0)
                {
                    nonEmpty.Add(lines[i]);
                }
            }
            AssertEqual(4, nonEmpty.Count, "应收到 4 条 JSON-RPC 响应");

            Dictionary<int, Dictionary<string, object>> byId = new Dictionary<int, Dictionary<string, object>>();
            for (int i = 0; i < nonEmpty.Count; i++)
            {
                Dictionary<string, object> resp = McpJson.DeserializeDict(nonEmpty[i]);
                AssertEqual("2.0", McpJson.GetString(resp, "jsonrpc", ""), "响应 jsonrpc 字段");
                int rid = McpJson.GetInt(resp, "id", -1);
                AssertTrue(!byId.ContainsKey(rid), "响应 id 重复: " + rid);
                byId[rid] = resp;
            }
            AssertEqual(4, byId.Count, "4 个不同 id 的响应");

            // initialize → serverInfo.name == "loomc"
            AssertTrue(byId.ContainsKey(1), "缺少 initialize 响应");
            Dictionary<string, object> r1 = byId[1]["result"] as Dictionary<string, object>;
            AssertTrue(r1 != null, "initialize 响应缺少 result");
            Dictionary<string, object> serverInfo = r1["serverInfo"] as Dictionary<string, object>;
            AssertTrue(serverInfo != null, "initialize 响应缺少 serverInfo");
            AssertEqual("loomc", McpJson.GetString(serverInfo, "name", ""), "serverInfo.name");

            // ping → 有 result
            AssertTrue(byId.ContainsKey(2), "缺少 ping 响应");
            AssertTrue(byId[2].ContainsKey("result"), "ping 响应缺少 result");

            // tools/list → 6 个工具
            AssertTrue(byId.ContainsKey(3), "缺少 tools/list 响应");
            Dictionary<string, object> r3 = byId[3]["result"] as Dictionary<string, object>;
            AssertTrue(r3 != null, "tools/list 响应缺少 result");
            IList tools = r3["tools"] as IList;
            AssertTrue(tools != null, "tools/list 响应缺少 tools 数组");
            AssertEqual(6, tools.Count, "应注册 6 个内置工具");

            // tools/call → mock executor 回显
            AssertTrue(byId.ContainsKey(4), "缺少 tools/call 响应");
            Dictionary<string, object> r4 = byId[4]["result"] as Dictionary<string, object>;
            AssertTrue(r4 != null, "tools/call 响应缺少 result");
            IList content = r4["content"] as IList;
            AssertTrue(content != null && content.Count > 0, "tools/call 响应缺少 content");
            Dictionary<string, object> first = content[0] as Dictionary<string, object>;
            AssertTrue(first != null, "content[0] 不是对象");
            string toolText = McpJson.GetString(first, "text", "");
            AssertTrue(toolText.Contains("echo"), "mock executor 未生效，text=" + toolText);
        }

        // ------------------------------------------------------------------
        // 2. 大体积 JSON-RPC 编解码（> 5 MB）
        // ------------------------------------------------------------------

        private static void TestLargeJsonRpcCodec()
        {
            int bigLen = 5500000;
            string big = new string('A', bigLen);

            Dictionary<string, object> arguments = new Dictionary<string, object>();
            arguments["task"] = big;
            Dictionary<string, object> p = new Dictionary<string, object>();
            p["name"] = "echo";
            p["arguments"] = arguments;
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["jsonrpc"] = "2.0";
            payload["id"] = 1;
            payload["method"] = "tools/call";
            payload["params"] = p;

            string json = McpJson.Serialize(payload);
            AssertTrue(json.Length >= bigLen, "序列化后长度应不小于 " + bigLen + "，实际 " + json.Length);
            AssertTrue(json.Length > 5 * 1024 * 1024, "载荷应超过 5 MB");

            Dictionary<string, object> back = McpJson.DeserializeDict(json);
            AssertTrue(back != null, "反序列化返回 null");
            AssertEqual("2.0", McpJson.GetString(back, "jsonrpc", ""), "jsonrpc 字段");
            AssertEqual(1, McpJson.GetInt(back, "id", -1), "id 字段");
            AssertEqual("tools/call", McpJson.GetString(back, "method", ""), "method 字段");

            Dictionary<string, object> backParams = back["params"] as Dictionary<string, object>;
            AssertTrue(backParams != null, "params 反序列化失败");
            Dictionary<string, object> backArgs = backParams["arguments"] as Dictionary<string, object>;
            AssertTrue(backArgs != null, "arguments 反序列化失败");
            string roundTripped = McpJson.GetString(backArgs, "task", "");
            AssertEqual(bigLen, roundTripped.Length, "大字符串长度无损");
            AssertTrue(string.Equals(big, roundTripped, StringComparison.Ordinal), "大字符串内容完全无损");
        }

        // ------------------------------------------------------------------
        // 3. 嵌套 / 未闭合 / 无围栏提取 + 回执解析
        // ------------------------------------------------------------------

        private static void TestNestedCodeFenceExtraction()
        {
            // 3a. 嵌套围栏：外层 4 反引号内含 3 反引号块
            string nested = "````markdown\n```python\nprint('hi')\n```\n````";
            CodeFenceResult nestedResult = McpCodeFence.Extract(nested);
            AssertTrue(nestedResult.HasFencedBlock, "嵌套围栏应识别为有围栏块");
            AssertTrue(!nestedResult.UnclosedFence, "嵌套围栏不应判定为未闭合");
            AssertTrue(nestedResult.Code.Contains("```python"), "外层块应完整包含内层 ```python 行");
            AssertTrue(nestedResult.Code.Contains("print('hi')"), "外层块应完整包含内层代码");
            AssertTrue(nestedResult.Code.Contains("```"), "外层块应完整包含内层闭合围栏");
            AssertTrue(!nestedResult.Code.Contains("````markdown"), "外层围栏标记本身不应进入代码");

            // 3b. 未闭合尾部围栏
            string unclosed = "```\nline1\nline2\n";
            CodeFenceResult unclosedResult = McpCodeFence.Extract(unclosed);
            AssertTrue(unclosedResult.HasFencedBlock, "未闭合围栏仍应标记 HasFencedBlock");
            AssertTrue(unclosedResult.UnclosedFence, "未闭合围栏应判定 UnclosedFence == true");

            // 3c. 无围栏纯文本 + STATUS: DONE
            string plain = "intro line\nSTATUS: DONE\nignored tail";
            CodeFenceResult plainResult = McpCodeFence.Extract(plain);
            AssertTrue(!plainResult.HasFencedBlock, "纯文本不应有围栏块");
            AssertTrue(!plainResult.Code.Contains("STATUS:"), "无围栏模式应截断到 STATUS: 之前");
            AssertTrue(!plainResult.Code.Contains("ignored tail"), "STATUS: 之后的内容不应进入结果");
            AssertEqual("intro line", plainResult.Code.Trim(), "无围栏模式应只保留 STATUS: 之前的正文");

            // 3d. ParseReceipt 跳过代码块内假 STATUS，提取末尾真实 STATUS
            string receiptText = "```text\nSTATUS: BLOCKED\nfake receipt inside fence\n```\n\n" +
                "STATUS: DONE\nSUMMARY: all good\nCHECKS: ok";
            string status;
            Dictionary<string, string> fields;
            McpCodeFence.ParseReceipt(receiptText, out status, out fields);
            AssertEqual("DONE", status, "应提取末尾真实 STATUS: DONE 而非围栏内假 BLOCKED");
            AssertTrue(fields != null, "回执字段字典不应为 null");
            AssertEqual("all good", fields["summary"], "SUMMARY 字段解析");
            AssertEqual("ok", fields["checks"], "CHECKS 字段解析");
        }

        // ------------------------------------------------------------------
        // 4. TOML 多行字符串 / 注释保留 + 安装 / 卸载
        // ------------------------------------------------------------------

        private static void TestTomlMultilineAndCommentsPreserved()
        {
            string temp = NewTempDir();
            try
            {
                string configPath = Path.Combine(temp, "config.toml");
                StringBuilder sb = new StringBuilder();
                sb.Append("# 顶部注释\n");
                sb.Append("key = \"\"\"\n");
                sb.Append("[mcp_servers.loomc]\n");
                sb.Append("fake = true\n");
                sb.Append("\"\"\"\n");
                sb.Append("single = '''\n");
                sb.Append("hello world\n");
                sb.Append("'''\n");
                sb.Append("\n");
                sb.Append("[mcp_servers.local_worker]\n");
                sb.Append("command = \"old-cmd\"\n");
                sb.Append("args = [\"a\"]\n");
                File.WriteAllText(configPath, sb.ToString(), new UTF8Encoding(false));

                AssertTrue(AgentConfigWriter.IsTomlConnected(File.ReadAllText(configPath)),
                    "旧 [mcp_servers.local_worker] 段应被识别为已连接");

                McpLaunchSpec spec = new McpLaunchSpec();
                spec.Mode = "native";
                spec.Command = "new-cmd";
                spec.Args = new string[] { "--mcp" };

                ConfigOpResult install = AgentConfigWriter.InstallAgent(configPath, "toml", spec);
                AssertTrue(install.Ok, "InstallAgent 应成功: " + install.Error);

                string afterInstall = File.ReadAllText(configPath);
                AssertTrue(afterInstall.Contains("# 顶部注释"), "顶部注释应原样保留");
                AssertTrue(afterInstall.Contains("[mcp_servers.loomc]\nfake = true"),
                    "三引号多行字符串内容应原样保留");
                AssertTrue(afterInstall.Contains("hello world"), "单引号多行字符串内容应原样保留");
                AssertTrue(afterInstall.Contains("'''"), "单引号多行字符串定界符应原样保留");
                AssertTrue(!afterInstall.Contains("old-cmd"), "旧 [mcp_servers.local_worker] 段应被清理");
                AssertTrue(afterInstall.Contains("new-cmd"), "新 [mcp_servers.loomc] 段应被写入");
                AssertTrue(AgentConfigWriter.IsTomlConnected(afterInstall),
                    "安装后应识别为已连接（多行字符串内的假段不得误判）");

                ConfigOpResult uninstall = AgentConfigWriter.UninstallAgent(configPath, "toml");
                AssertTrue(uninstall.Ok, "UninstallAgent 应成功: " + uninstall.Error);
                AssertTrue(uninstall.Removed, "卸载应报告已移除");

                string afterUninstall = File.ReadAllText(configPath);
                AssertTrue(afterUninstall.Contains("# 顶部注释"), "卸载后顶部注释仍应保留");
                AssertTrue(afterUninstall.Contains("[mcp_servers.loomc]\nfake = true"),
                    "卸载后三引号多行字符串仍应保留");
                AssertTrue(afterUninstall.Contains("hello world"), "卸载后单引号多行字符串仍应保留");
                AssertTrue(!afterUninstall.Contains("new-cmd"), "卸载后新段应被清理");
                AssertTrue(!AgentConfigWriter.IsTomlConnected(afterUninstall),
                    "卸载后不应识别为已连接（多行字符串内假段不得误判）");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 5. 首次修改备份，二次修改绝不覆盖 .bak
        // ------------------------------------------------------------------

        private static void TestFirstModificationBackupOnly()
        {
            string temp = NewTempDir();
            try
            {
                string original = "{\"theme\": \"dark\", \"mcpServers\": {\"other\": {\"command\": \"x\"}}}";
                string jsonPath = Path.Combine(temp, "mcp_config.json");
                File.WriteAllText(jsonPath, original, new UTF8Encoding(false));

                McpLaunchSpec spec1 = new McpLaunchSpec();
                spec1.Mode = "native";
                spec1.Command = "cmd-a";
                spec1.Args = new string[] { "--mcp" };

                McpLaunchSpec spec2 = new McpLaunchSpec();
                spec2.Mode = "native";
                spec2.Command = "cmd-b";
                spec2.Args = new string[] { "--stdio" };

                ConfigOpResult first = AgentConfigWriter.InstallAgent(jsonPath, "json", spec1);
                AssertTrue(first.Ok, "第一次 InstallAgent 应成功: " + first.Error);
                string bakPath = jsonPath + ".bak";
                AssertTrue(File.Exists(bakPath), "第一次修改应创建 .bak");
                AssertEqual(original, File.ReadAllText(bakPath), ".bak 内容应等于最初原文");

                ConfigOpResult second = AgentConfigWriter.InstallAgent(jsonPath, "json", spec2);
                AssertTrue(second.Ok, "第二次 InstallAgent 应成功: " + second.Error);
                AssertTrue(File.Exists(bakPath), ".bak 应仍然存在");
                AssertEqual(original, File.ReadAllText(bakPath), "第二次修改绝不允许覆盖 .bak");

                string current = File.ReadAllText(jsonPath);
                AssertTrue(current.Contains("cmd-b"), "当前文件应包含第二次写入的 cmd-b");
                AssertTrue(!current.Contains("cmd-a"), "当前文件不应再包含第一次写入的 cmd-a");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 6. Python 存根过滤 / 版本门槛 / 双轨回落
        // ------------------------------------------------------------------

        private static void TestPythonStubFilteringAndDualTrack()
        {
            // 6a. WindowsApps 存根路径过滤
            AssertTrue(
                AgentConfigWriter.IsWindowsAppsStubPath(
                    @"C:\Users\u\AppData\Local\Microsoft\WindowsApps\python.exe",
                    FileAttributes.ReparsePoint),
                "WindowsApps 存根路径 + ReparsePoint 应判定为存根");

            // 6b. 版本解析与 3.10 门槛
            int major;
            int minor;
            string versionText;
            AssertTrue(AgentConfigWriter.TryParsePythonVersion("Python 3.9.18", out major, out minor, out versionText),
                "应能解析 Python 3.9.18");
            AssertEqual(3, major, "3.9.18 主版本");
            AssertEqual(9, minor, "3.9.18 次版本");
            AssertTrue(!(major > 3 || (major == 3 && minor >= 10)), "3.9.18 应低于 3.10 门槛（被拒）");

            AssertTrue(AgentConfigWriter.TryParsePythonVersion("Python 3.12.4", out major, out minor, out versionText),
                "应能解析 Python 3.12.4");
            AssertEqual(3, major, "3.12.4 主版本");
            AssertEqual(12, minor, "3.12.4 次版本");
            AssertTrue(major > 3 || (major == 3 && minor >= 10), "3.12.4 应通过 3.10 门槛");

            string temp = NewTempDir();
            string oldPath = Environment.GetEnvironmentVariable("PATH");
            string oldWindir = Environment.GetEnvironmentVariable("WINDIR");
            try
            {
                // 6c. mock versionRunner：低版本被拒，高版本通过
                string dummyPy = Path.Combine(temp, "py.exe");
                Func<string, string, string> lowRunner =
                    delegate(string exe, string procArgs) { return "Python 3.9.18"; };
                PythonProbeResult low = AgentConfigWriter.DetectPython(dummyPy, temp, lowRunner);
                AssertTrue(!low.PythonFound, "Python 3.9.18 应被版本门槛拒绝");
                AssertTrue(!low.Available, "低版本时 Available 应为 false");

                Func<string, string, string> highRunner =
                    delegate(string exe, string procArgs) { return "Python 3.12.4"; };
                PythonProbeResult high = AgentConfigWriter.DetectPython(dummyPy, temp, highRunner);
                AssertTrue(high.PythonFound, "Python 3.12.4 应通过版本门槛");

                // 6d. 仅含 WindowsApps 存根 + 空 WINDIR → 无可用 Python
                string waDir = Path.Combine(temp, "Microsoft", "WindowsApps");
                Directory.CreateDirectory(waDir);
                File.WriteAllText(Path.Combine(waDir, "python.exe"), "stub");
                string emptyDir = Path.Combine(temp, "empty_windir");
                Directory.CreateDirectory(emptyDir);
                Environment.SetEnvironmentVariable("PATH", waDir);
                Environment.SetEnvironmentVariable("WINDIR", emptyDir);
                PythonProbeResult stubOnly = AgentConfigWriter.DetectPython(null, temp, null);
                AssertTrue(!stubOnly.PythonFound, "仅含 WindowsApps 存根时不应找到 Python");
                AssertTrue(!stubOnly.Available, "仅含存根时 Available 应为 false");

                // 6e. ResolveLaunchSpec：无 Python 时 auto 回落 native
                string nope = Path.Combine(temp, "definitely_not_python.exe");
                string selfExe = Path.Combine(temp, "LoomC.exe");
                McpLaunchSpec autoSpec = AgentConfigWriter.ResolveLaunchSpec("auto", nope, temp, selfExe);
                AssertEqual("native", autoSpec.Mode, "无 Python 时 auto 应回落 native");
                AssertEqual(selfExe, autoSpec.Command, "native 模式命令应为 selfExe");
                AssertEqual(1, autoSpec.Args.Length, "native 模式应只有 --mcp 一个参数");
                AssertEqual("--mcp", autoSpec.Args[0], "native 模式参数应为 --mcp");

                // 6f. 同目录含 portable.flag → 自动追加 --portable
                string temp2 = NewTempDir();
                try
                {
                    File.WriteAllText(Path.Combine(temp2, "portable.flag"), "");
                    string selfExe2 = Path.Combine(temp2, "LoomC.exe");
                    McpLaunchSpec portableSpec = AgentConfigWriter.ResolveLaunchSpec("auto", nope, temp, selfExe2);
                    AssertEqual("native", portableSpec.Mode, "portable 场景仍为 native");
                    AssertEqual(2, portableSpec.Args.Length, "portable 场景应有两个参数");
                    AssertEqual("--mcp", portableSpec.Args[0], "第一个参数应为 --mcp");
                    AssertEqual("--portable", portableSpec.Args[1], "第二个参数应为 --portable");
                }
                finally
                {
                    DeleteTemp(temp2);
                }

                // 6g. mcpMode == "native" 强制使用 LoomC.exe --mcp
                McpLaunchSpec nativeSpec = AgentConfigWriter.ResolveLaunchSpec("native", nope, temp, selfExe);
                AssertEqual("native", nativeSpec.Mode, "native 模式应强制 native");
                AssertEqual(selfExe, nativeSpec.Command, "native 模式命令应为 selfExe");
                AssertTrue(nativeSpec.Args.Length >= 1 && nativeSpec.Args[0] == "--mcp",
                    "native 模式首个参数应为 --mcp");

                // 6h. python 模式但 Python 不可用 → 同样回落 native（双轨兜底）
                McpLaunchSpec pythonFallback = AgentConfigWriter.ResolveLaunchSpec("python", nope, temp, selfExe);
                AssertEqual("native", pythonFallback.Mode, "python 不可用时 python 模式应回落 native");
            }
            finally
            {
                Environment.SetEnvironmentVariable("PATH", oldPath);
                Environment.SetEnvironmentVariable("WINDIR", oldWindir);
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 7. SafeJobFile 路径穿越防护
        // ------------------------------------------------------------------

        private static void TestSafeJobFileTraversalGuard()
        {
            string temp = NewTempDir();
            try
            {
                string liveDir = Path.Combine(temp, "live");
                Directory.CreateDirectory(liveDir);
                string fullLive = Path.GetFullPath(liveDir);

                string ok = McpPaths.SafeJobFile(liveDir, "J-20261229-001", ".json");
                AssertTrue(ok.StartsWith(fullLive, StringComparison.OrdinalIgnoreCase),
                    "合法 job_id 结果应位于 live_dir 内: " + ok);
                AssertTrue(ok.EndsWith("J-20261229-001.json", StringComparison.OrdinalIgnoreCase),
                    "合法 job_id 结果应带正确后缀: " + ok);

                ExpectArgumentException(
                    delegate { McpPaths.SafeJobFile(liveDir, "../evil", ".json"); },
                    "../evil 应被拦截");
                ExpectArgumentException(
                    delegate { McpPaths.SafeJobFile(liveDir, "a\\b", ".json"); },
                    "a\\b 应被拦截");
                ExpectArgumentException(
                    delegate { McpPaths.SafeJobFile(liveDir, "..\\..\\evil", ".json"); },
                    "..\\..\\evil 应被拦截");
                ExpectArgumentException(
                    delegate { McpPaths.SafeJobFile(liveDir, "a..b", ".json"); },
                    "含 .. 的 job_id 应被拦截");
                ExpectArgumentException(
                    delegate { McpPaths.SafeJobFile(liveDir, "", ".json"); },
                    "空 job_id 应被拦截");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 8. 未加载 WinForms / Drawing 程序集
        // ------------------------------------------------------------------

        private static void TestNoWinFormsAssemblyLoaded()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            AssertTrue(assemblies.Length > 0, "应至少加载了当前程序集");
            for (int i = 0; i < assemblies.Length; i++)
            {
                string name = assemblies[i].GetName().Name;
                AssertTrue(!string.Equals(name, "System.Windows.Forms", StringComparison.OrdinalIgnoreCase),
                    "不应加载 System.Windows.Forms（实际已加载: " + name + "）");
                AssertTrue(!string.Equals(name, "System.Drawing", StringComparison.OrdinalIgnoreCase),
                    "不应加载 System.Drawing（实际已加载: " + name + "）");
            }
        }

        // ------------------------------------------------------------------
        // 9. 工单默认思考深度偏好读取与回落
        // ------------------------------------------------------------------

        private static void TestWorkerReasoningEffortPref()
        {
            string temp = NewTempDir();
            try
            {
                AssertEqual("low", McpPaths.LoadWorkerReasoningEffort(temp), "缺省应返回 low");
                string prefsPath = Path.Combine(temp, "console_prefs.json");
                McpPaths.AtomicWriteText(prefsPath, "{\"worker_reasoning_effort\": \"none\"}");
                AssertEqual("none", McpPaths.LoadWorkerReasoningEffort(temp), "应读取 none");
                McpPaths.AtomicWriteText(prefsPath, "{\"worker_reasoning_effort\": \"high\"}");
                AssertEqual("high", McpPaths.LoadWorkerReasoningEffort(temp), "应读取 high");
                McpPaths.AtomicWriteText(prefsPath, "{\"worker_reasoning_effort\": \"invalid_val\"}");
                AssertEqual("low", McpPaths.LoadWorkerReasoningEffort(temp), "非法值应回落 low");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 10. 路径防逃逸对抗（Junction / .. / 兄弟目录 / ADS / NUL.txt / .git 写保护）
        // ------------------------------------------------------------------

        private static void TestWorkspacePathGuardAdversarial()
        {
            string temp = NewTempDir();
            string junctionPath = "";
            try
            {
                string ws = Path.Combine(temp, "proj");
                string sibling = Path.Combine(temp, "proj2");
                string outside = Path.Combine(temp, "outside");
                Directory.CreateDirectory(ws);
                Directory.CreateDirectory(sibling);
                Directory.CreateDirectory(outside);
                Directory.CreateDirectory(Path.Combine(ws, ".git"));
                File.WriteAllText(Path.Combine(ws, ".git", "config"), "[core]\n", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(sibling, "secret.txt"), "sib", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(outside, "secret.txt"), "out", new UTF8Encoding(false));

                // 合法工作区内新文件
                PathGuardResult okNew = WorkspacePathGuard.ValidatePath(ws, @"sub\new_dir\ok.txt", true);
                AssertTrue(okNew.Allowed, "工作区内新建文件应允许: " + okNew.Reason);

                // 兄弟目录绕过
                PathGuardResult sibRes = WorkspacePathGuard.ValidatePath(ws, Path.Combine(sibling, "secret.txt"), false);
                AssertTrue(!sibRes.Allowed && sibRes.Code == "ACCESS_DENIED", "兄弟目录 proj2 应被拒绝");

                // .. 路径穿越
                PathGuardResult travRes = WorkspacePathGuard.ValidatePath(ws, @"sub\..\..\outside\secret.txt", false);
                AssertTrue(!travRes.Allowed && travRes.Code == "ACCESS_DENIED", ".. 路径穿越应被拒绝");

                // NTFS Junction 逃逸（已存在目标 + 新建子目录祖先回溯）
                junctionPath = Path.Combine(ws, "junc_out");
                ProcessStartInfo mk = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + junctionPath + "\" \"" + outside + "\"");
                mk.CreateNoWindow = true;
                mk.UseShellExecute = false;
                using (Process mp = Process.Start(mk)) { mp.WaitForExit(5000); }
                if (Directory.Exists(junctionPath))
                {
                    PathGuardResult jExist = WorkspacePathGuard.ValidatePath(ws, @"junc_out\secret.txt", false);
                    AssertTrue(!jExist.Allowed && jExist.Code == "ACCESS_DENIED", "NTFS Junction 已存在文件逃逸应被拒绝");
                    PathGuardResult jNew = WorkspacePathGuard.ValidatePath(ws, @"junc_out\newsub\evil.txt", true);
                    AssertTrue(!jNew.Allowed && jNew.Code == "ACCESS_DENIED", "NTFS Junction 新建文件回溯祖先应被拒绝");
                }

                // ADS / 命名空间前缀 / UNC / 末尾空格点号 / 保留设备名
                string[] badPaths = new string[]
                {
                    "foo.txt:hidden",
                    @"\\?\C:\Windows\win.ini",
                    @"\\.\pipe\test",
                    @"\\server\share\a.txt",
                    "foo.txt ",
                    "foo.txt.",
                    "NUL",
                    "NUL.txt",
                    @"sub\con.py",
                    "COM1.log",
                    "LPT9.dat"
                };
                for (int i = 0; i < badPaths.Length; i++)
                {
                    PathGuardResult br = WorkspacePathGuard.ValidatePath(ws, badPaths[i], true);
                    AssertTrue(!br.Allowed && br.Code == "ACCESS_DENIED", "恶意路径应被拒绝: " + badPaths[i]);
                }

                // .git / .claude / .codex / .agents 写保护（读 .git 允许）
                AssertTrue(!WorkspacePathGuard.ValidatePath(ws, @".git\config", true).Allowed, ".git 写入应被拒绝");
                AssertTrue(WorkspacePathGuard.ValidatePath(ws, @".git\config", false).Allowed, ".git 只读应允许");
                AssertTrue(!WorkspacePathGuard.ValidatePath(ws, @".claude\CLAUDE.md", true).Allowed, ".claude 写入应被拒绝");
                AssertTrue(!WorkspacePathGuard.ValidatePath(ws, @".codex\config.toml", true).Allowed, ".codex 写入应被拒绝");
                AssertTrue(!WorkspacePathGuard.ValidatePath(ws, @".agents\rules\a.md", true).Allowed, ".agents 写入应被拒绝");

                // 灾难命令永久黑名单
                AssertTrue(!CommandSafetyGuard.CheckDisasterDeny("rm -rf /").Allowed, "rm -rf / 应被拦截");
                AssertTrue(!CommandSafetyGuard.CheckDisasterDeny("del /s /q C:\\").Allowed, "del /s /q C:\\ 应被拦截");
                AssertTrue(CommandSafetyGuard.CheckDisasterDeny("echo hello").Allowed, "正常命令应放行");
            }
            finally
            {
                if (!string.IsNullOrEmpty(junctionPath) && Directory.Exists(junctionPath))
                {
                    try { Directory.Delete(junctionPath, false); } catch { }
                }
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 11. Win32 JobObject 内核级终结孙进程验证
        // ------------------------------------------------------------------

        private static void TestWin32JobObjectKillsGrandchild()
        {
            string temp = NewTempDir();
            try
            {
                string pidFile = Path.Combine(temp, "grandchild.pid");
                string psScript =
                    "$gp = Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile -Command Start-Sleep -Seconds 60' -PassThru -WindowStyle Hidden; " +
                    "[System.IO.File]::WriteAllText('" + pidFile.Replace("'", "''") + "', [string]$gp.Id); " +
                    "Start-Sleep -Seconds 60";
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));

                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + encoded);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                // 2.5s 超时触发 JobObject.TerminateAll + Dispose，应连同孙进程一起终结
                ManagedProcessResult res = ManagedProcessRunner.Run(psi, 2500, CancellationToken.None, 4000, 4000);
                AssertTrue(res.TimedOut, "父进程应触发超时");

                if (File.Exists(pidFile))
                {
                    int grandPid = int.Parse(File.ReadAllText(pidFile).Trim(), CultureInfo.InvariantCulture);
                    Thread.Sleep(300);
                    bool stillAlive = false;
                    try
                    {
                        using (Process gp = Process.GetProcessById(grandPid))
                        {
                            stillAlive = !gp.HasExited;
                            if (stillAlive) { try { gp.Kill(); } catch { } }
                        }
                    }
                    catch (ArgumentException) { stillAlive = false; }
                    AssertTrue(!stillAlive, "JobObject 关闭后孙进程 PID=" + grandPid + " 必须已被内核终结");
                }
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 12. AgentLoopHelper: edit_file / grep_search / 上下文压缩 / 卡死检测 / XML清理
        // ------------------------------------------------------------------

        private static void TestAgentLoopHelperEditGrepCompactAndStuck()
        {
            string temp = NewTempDir();
            try
            {
                // 1) EditFileContent: CRLF 保留 + 唯一性校验 + replaceAll
                string f1 = Path.Combine(temp, "sample.py");
                File.WriteAllText(f1, "def foo():\r\n    return 1\r\n\r\ndef bar():\r\n    return 1\r\n", new UTF8Encoding(false));

                string multiErr = AgentLoopHelper.EditFileContent(f1, "return 1", "return 2", false);
                AssertTrue(multiErr.StartsWith("错误:"), "多处命中且 replaceAll=false 应报错: " + multiErr);

                string singleOk = AgentLoopHelper.EditFileContent(f1, "def foo():\n    return 1", "def foo():\n    return 42", false);
                AssertTrue(singleOk.StartsWith("成功修改文件:"), "LF 归一化编辑应成功: " + singleOk);
                string after1 = File.ReadAllText(f1, Encoding.UTF8);
                AssertTrue(after1.Contains("return 42\r\n"), "编辑后应保留原 CRLF 换行风格");
                AssertTrue(!after1.Contains("\r\r\n"), "不应产生双重 CR");

                string allOk = AgentLoopHelper.EditFileContent(f1, "return", "yield", true);
                AssertTrue(allOk.StartsWith("成功修改文件:"), "replaceAll 应成功: " + allOk);

                // 2) GrepSearchDir: 跳过 .git 与二进制文件，支持 filePattern 和正则
                Directory.CreateDirectory(Path.Combine(temp, ".git"));
                File.WriteAllText(Path.Combine(temp, ".git", "secret.py"), "yield 42\n", new UTF8Encoding(false));
                File.WriteAllBytes(Path.Combine(temp, "bin.dat"), new byte[] { 0, 1, 2, 121, 105, 101, 108, 100 });

                string grepRes = AgentLoopHelper.GrepSearchDir(temp, "yield\\s+42", "*.py", true, 20);
                AssertTrue(grepRes.Contains("sample.py:2:"), "grep 应命中 sample.py:2: " + grepRes);
                AssertTrue(!grepRes.Contains(".git"), "grep 不应扫描 .git 目录: " + grepRes);
                AssertTrue(!grepRes.Contains("bin.dat"), "grep 不应扫描二进制文件: " + grepRes);

                // 3) CompactOldToolMessages: 模拟 15 轮大工具输出，只压缩早期消息并保留最近 6 条
                List<Dictionary<string, object>> msgs = new List<Dictionary<string, object>>();
                for (int i = 0; i < 15; i++)
                {
                    Dictionary<string, object> tm = new Dictionary<string, object>();
                    tm["role"] = "tool";
                    tm["tool_call_id"] = "call_" + i;
                    tm["content"] = "ROUND_" + i + "_" + new string('A', 4500) + "_END_" + i;
                    msgs.Add(tm);
                }
                int compacted = AgentLoopHelper.CompactOldToolMessages(msgs, 6, 48000);
                AssertEqual(9, compacted, "15 条大工具消息应压缩前 9 条");
                AssertTrue(((string)msgs[0]["content"]).Contains("早期工具输出已自动压缩"), "第 0 条应被压缩");
                AssertTrue(((string)msgs[14]["content"]).Length > 4500, "最近 6 条应保持完整");

                // 4) StripXmlToolCallTags: 清理闭合与未闭合流式 XML 标签
                string cleaned = AgentLoopHelper.StripXmlToolCallTags("先查看文件\n<tool_call>{\"name\":\"read_file\"}</tool_call>\n再修改<tool_call>{\"name\":\"edit");
                AssertTrue(cleaned.Contains("先查看文件") && cleaned.Contains("再修改") && !cleaned.Contains("<tool_call>"),
                    "应剥离闭合与未闭合 tool_call 标签: " + cleaned);

                // 5) ToolLoopStuckDetector: 连续 3 次相同调用触发提醒
                ToolLoopStuckDetector det = new ToolLoopStuckDetector();
                AssertEqual(1, det.RecordCall("read_file", "{\"path\":\"a.py\"}"), "第 1 次调用");
                AssertEqual(2, det.RecordCall("read_file", "{ \"path\" : \"a.py\" }"), "空白差异仍视为重复");
                AssertEqual(3, det.RecordCall("read_file", "{\"path\":\"a.py\"}"), "第 3 次连续重复");
                AssertTrue(ToolLoopStuckDetector.BuildRepeatNudge("read_file", 3).Contains("连续 3 次"), "应生成防卡死提示");
                AssertEqual(1, det.RecordCall("edit_file", "{\"path\":\"a.py\"}"), "换工具应重置计数");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 13. edit_file 编码保持：GBK / UTF-8 BOM / UTF-16 LE 编辑后字节编码不变
        // ------------------------------------------------------------------

        private static void TestEditFilePreservesEncoding()
        {
            string temp = NewTempDir();
            try
            {
                // GBK
                string gbkPath = Path.Combine(temp, "gbk.txt");
                Encoding gbk = Encoding.GetEncoding(936);
                string gbkText = "中文注释\r\nvalue = 1\r\n";
                File.WriteAllText(gbkPath, gbkText, gbk);
                string r1 = AgentLoopHelper.EditFileContent(gbkPath, "value = 1", "value = 2", false);
                AssertTrue(r1.StartsWith("成功修改文件:"), "GBK 文件编辑应成功: " + r1);
                byte[] gbkBytes = File.ReadAllBytes(gbkPath);
                AssertTrue(!(gbkBytes.Length >= 3 && gbkBytes[0] == 0xEF && gbkBytes[1] == 0xBB && gbkBytes[2] == 0xBF),
                    "GBK 文件不应被写成 UTF-8 BOM");
                AssertEqual("中文注释\r\nvalue = 2\r\n", gbk.GetString(gbkBytes), "GBK 文件内容/编码应保持不变");

                // UTF-8 with BOM
                string bomPath = Path.Combine(temp, "bom.txt");
                File.WriteAllText(bomPath, "中文\r\nvalue = 1\r\n", new UTF8Encoding(true));
                string r2 = AgentLoopHelper.EditFileContent(bomPath, "value = 1", "value = 2", false);
                AssertTrue(r2.StartsWith("成功修改文件:"), "UTF-8 BOM 文件编辑应成功: " + r2);
                byte[] bomBytes = File.ReadAllBytes(bomPath);
                AssertTrue(bomBytes.Length >= 3 && bomBytes[0] == 0xEF && bomBytes[1] == 0xBB && bomBytes[2] == 0xBF,
                    "UTF-8 BOM 应保留");
                AssertTrue(new UTF8Encoding(false).GetString(bomBytes, 3, bomBytes.Length - 3) == "中文\r\nvalue = 2\r\n",
                    "UTF-8 BOM 文件内容应正确");

                // UTF-16 LE with BOM
                string u16Path = Path.Combine(temp, "u16.txt");
                File.WriteAllText(u16Path, "中文注释\r\nvalue = 1\r\n", new UnicodeEncoding(false, true));
                string r3 = AgentLoopHelper.EditFileContent(u16Path, "value = 1", "value = 2", false);
                AssertTrue(r3.StartsWith("成功修改文件:"), "UTF-16 LE 文件编辑应成功: " + r3);
                byte[] u16Bytes = File.ReadAllBytes(u16Path);
                AssertTrue(u16Bytes.Length >= 2 && u16Bytes[0] == 0xFF && u16Bytes[1] == 0xFE, "UTF-16 LE BOM 应保留");
                AssertEqual("中文注释\r\nvalue = 2\r\n", Encoding.Unicode.GetString(u16Bytes, 2, u16Bytes.Length - 2),
                    "UTF-16 LE 文件内容应正确");

                // UTF-8 without BOM stays without BOM
                string u8Path = Path.Combine(temp, "u8.txt");
                File.WriteAllText(u8Path, "中文\r\nvalue = 1\r\n", new UTF8Encoding(false));
                string r4 = AgentLoopHelper.EditFileContent(u8Path, "value = 1", "value = 2", false);
                AssertTrue(r4.StartsWith("成功修改文件:"), "UTF-8 无 BOM 文件编辑应成功: " + r4);
                byte[] u8Bytes = File.ReadAllBytes(u8Path);
                AssertTrue(!(u8Bytes.Length >= 3 && u8Bytes[0] == 0xEF && u8Bytes[1] == 0xBB && u8Bytes[2] == 0xBF),
                    "原本无 BOM 的 UTF-8 不应新增 BOM");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 14. 原生 MCP 流式超时：收到响应头后模型停滞也必须按 timeout_sec 返回 124
        // ------------------------------------------------------------------

        private static void TestNativeCompletionTimeoutAfterHeaders()
        {
            string temp = NewTempDir();
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Thread server = new Thread(delegate()
                {
                    try
                    {
                        using (TcpClient cl = listener.AcceptTcpClient())
                        using (NetworkStream ns = cl.GetStream())
                        {
                            // 读完请求头
                            byte[] buf = new byte[4096];
                            StringBuilder req = new StringBuilder();
                            while (req.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
                            {
                                int n = ns.Read(buf, 0, buf.Length);
                                if (n <= 0) { break; }
                                req.Append(Encoding.ASCII.GetString(buf, 0, n));
                            }
                            string respHead = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n";
                            byte[] rb = Encoding.UTF8.GetBytes(respHead + "data: {\"choices\":[{\"delta\":{\"content\":\"hello \"}}]}\n\n");
                            ns.Write(rb, 0, rb.Length);
                            ns.Flush();
                            Thread.Sleep(30000); // 发送首块后停滞，模拟后端卡死
                        }
                    }
                    catch
                    {
                    }
                });
                server.IsBackground = true;
                server.Start();

                McpBackendConfig cfg = new McpBackendConfig();
                cfg.Id = "mock";
                cfg.Engine = "openai";
                cfg.BaseUrl = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
                cfg.ModelAlias = "mock-model";
                cfg.DefaultTemperature = 0.3;
                cfg.SupportsReasoningEffort = false;
                cfg.LiveJobsDir = temp;
                List<string> ctx = new List<string>();
                Stopwatch sw = Stopwatch.StartNew();
                McpWorkerResult wr = McpBackendClient.RunCompletion(cfg, "hi", ctx, "test", "", "", "", "",
                    "execute", "none", 0.3, 0, 2, false, temp);
                sw.Stop();
                AssertEqual(124, wr.ReturnCode, "流式停滞必须按超时返回 124，实际 error=" + (wr.Error ?? ""));
                AssertTrue(sw.Elapsed.TotalSeconds < 10.0, "超时后应及时返回，实际耗时 " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s");
            }
            finally
            {
                try { listener.Stop(); } catch { }
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 15. MarkdownBlockParser: 围栏代码块 / 嵌套围栏 / 中英混排表格视觉对齐
        // ------------------------------------------------------------------

        private static void TestMarkdownBlockParserAndTableAlignment()
        {
            string md =
                "## 电路图\n\n" +
                "```ascii\n" +
                "┌───────┐\n" +
                "| NAND1 | ──► F = A + B\n" +
                "└───────┘\n" +
                "```\n\n" +
                "| 输入 A | 输入 B | 输出 F |\n" +
                "| --- | --- | --- |\n" +
                "| 0 | 0 | 0 |\n" +
                "| 1 | 0 | 1 |\n\n" +
                "总结完毕。";

            List<MarkdownBlock> blocks = MarkdownBlockParser.Parse(md);
            AssertEqual(4, blocks.Count, "应拆分为 4 个块 (Prose/Code/Table/Prose)");
            AssertEqual(MarkdownBlockKind.Prose, blocks[0].Kind, "第 1 块为 Prose");
            AssertEqual(MarkdownBlockKind.Code, blocks[1].Kind, "第 2 块为 Code");
            AssertEqual("ascii", blocks[1].Language, "代码块语言应为 ascii");
            AssertTrue(blocks[1].Content.Contains("NAND1"), "代码块内容应保留原样");
            AssertEqual(MarkdownBlockKind.Table, blocks[2].Kind, "第 3 块为 Table");
            AssertTrue(blocks[2].Content.Contains("输入 A") && blocks[2].Content.Contains("│"), "表格应格式化对齐");
            AssertEqual(MarkdownBlockKind.Prose, blocks[3].Kind, "第 4 块为 Prose");

            // 验证 CJK 视觉宽度计算
            AssertEqual(4, MarkdownBlockParser.GetDisplayWidth("中文"), "2 个汉字视觉宽度应为 4");
            AssertEqual(4, MarkdownBlockParser.GetDisplayWidth("A中B"), "A(1)+中(2)+B(1) 视觉宽度应为 4");
        }

        // ------------------------------------------------------------------
        // 16. Batch 1 P0 安全与核心回归测试
        // ------------------------------------------------------------------

        private static void TestSecurityP0Regressions()
        {
            string temp = NewTempDir();
            try
            {
                // 1) WorkspacePathGuard: NUL / 正斜杠 UNC / //./ / .:stream / "CON .txt"
                AssertTrue(!WorkspacePathGuard.ValidateStaticPathOnly("a\0b", false).Allowed, "应拦截 NUL 字节");
                AssertTrue(!WorkspacePathGuard.ValidateStaticPathOnly("//evil-server/share/a.txt", false).Allowed, "应拦截正斜杠 UNC");
                AssertTrue(!WorkspacePathGuard.ValidateStaticPathOnly("//./pipe/test", false).Allowed, "应拦截 //./ 设备前缀");
                AssertTrue(!WorkspacePathGuard.ValidateStaticPathOnly(".:hidden", true).Allowed, "应拦截 .:hidden ADS");
                AssertTrue(!WorkspacePathGuard.ValidateStaticPathOnly("CON .txt", true).Allowed, "应拦截 CON .txt 保留设备名");

                // 2) InferJobWorkspaceRoot: configuredRoot 硬边界 + Worktree .git 文件兼容
                string wtDir = Path.Combine(temp, "wt");
                Directory.CreateDirectory(wtDir);
                File.WriteAllText(Path.Combine(wtDir, ".git"), "gitdir: ../main/.git/worktrees/wt", Encoding.UTF8);
                string inferredWt = WorkspacePathGuard.InferJobWorkspaceRoot("", Path.Combine(wtDir, "a.cs"));
                AssertTrue(inferredWt.TrimEnd('\\').Equals(Path.GetFullPath(wtDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
                    "InferJobWorkspaceRoot 应识别 Worktree .git 文件");
                string locked = WorkspacePathGuard.InferJobWorkspaceRoot("", "C:\\outside\\x.cs", temp);
                AssertTrue(locked.TrimEnd('\\').Equals(Path.GetFullPath(temp).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
                    "configuredRoot 存在时禁止用 writeToFile 自举");

                // 3) ProcessGuard: \\.\ 设备路径 + 灾难黑名单变形 + ".git" 引号保护
                AssertTrue(!CommandSafetyGuard.CheckWorkspaceCommand("type \\\\.\\PhysicalDrive0", temp).Allowed, "应拦截 \\\\.\\PhysicalDrive0");
                AssertTrue(!CommandSafetyGuard.CheckWorkspaceCommand("del /q /s C:\\*", temp).Allowed, "应拦截 del /q /s C:\\*");
                AssertTrue(!CommandSafetyGuard.CheckWorkspaceCommand("rmdir /s /q \".git\"", temp).Allowed, "应拦截引号包裹的 .git 删除");
                AssertTrue(!CommandSafetyGuard.CheckWorkspaceCommand("Remove-Item -r -fo C:/Windows", temp).Allowed, "应拦截正斜杠 C:/Windows 删除");

                // 4) McpJson.GetDouble 支持 decimal；McpCodeFence 取最长块与缩进闭合
                Dictionary<string, object> jd = McpJson.DeserializeDict("{\"temperature\": 0.75, \"count\": 3}");
                AssertTrue(Math.Abs(McpJson.GetDouble(jd, "temperature", 0.3) - 0.75) < 0.0001, "GetDouble 必须支持 System.Decimal");
                CodeFenceResult cf = McpCodeFence.Extract("示例：\n```bash\necho 1\n```\n主代码：\n```csharp\npublic class Alpha { public int X = 42; }\n  ```\nSTATUS: DONE");
                AssertTrue(cf.HasFencedBlock && !cf.UnclosedFence, "缩进闭合围栏应正常闭合");
                AssertTrue(cf.Code.Contains("public class Alpha") && !cf.Code.Contains("echo 1"), "多代码块应取最长块而非拼接");

                // 5) RecordVerify 保留已有 steps（兼容 object[] 反序列化）
                string jobPath = McpPaths.SafeJobFile(temp, "J-20270101-test", ".json");
                File.WriteAllText(jobPath,
                    "{\"job_id\":\"J-20270101-test\",\"steps\":[{\"id\":\"accept\",\"label\":\"接收工单\",\"status\":\"done\",\"detail\":\"\"},{\"id\":\"generate\",\"label\":\"流式生成\",\"status\":\"done\",\"detail\":\"ok\"}]}",
                    new UTF8Encoding(false));
                Dictionary<string, object> updated = McpBackendClient.RecordVerify(temp, "J-20270101-test", "pass", "verified");
                IList steps = updated["steps"] as IList;
                AssertTrue(steps != null && steps.Count == 3, "RecordVerify 不得清空已有 steps，期望 3 步");
                AssertTrue((ServicePointManager.SecurityProtocol & (SecurityProtocolType)3072) != 0,
                    "McpBackendClient 初始化后必须启用 TLS 1.2 (3072)");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 17. Batch 2 可靠性回归：TOML [[array_of_tables]] / CustomAgents / 表格防 OOM
        // ------------------------------------------------------------------

        private static void TestBatch2ReliabilityRegressions()
        {
            string temp = NewTempDir();
            try
            {
                // 1) TOML [[projects]] 数组表不得被 RemoveTomlServerSections 误删
                string toml =
                    "[mcp_servers.loomc]\n" +
                    "command = \"py\"\n" +
                    "args = [\"-3\"]\n\n" +
                    "[[projects]]\n" +
                    "name = \"keep-me\"\n";
                bool removed;
                string cleaned = AgentConfigWriter.RemoveTomlServerSections(toml, out removed);
                AssertTrue(removed, "应移除 [mcp_servers.loomc]");
                AssertTrue(cleaned.Contains("[[projects]]") && cleaned.Contains("keep-me"),
                    "RemoveTomlServerSections 不得误删后续 [[projects]] 数组表");

                // 2) AddCustomAgent 连续添加 2 个自定义平台后 ScanAgents 均可读回（修复 object[] 清空 Bug）
                string prefsPath = Path.Combine(temp, "console_prefs.json");
                string cfg1 = Path.Combine(temp, "a1.json");
                string cfg2 = Path.Combine(temp, "a2.json");
                AgentConfigWriter.AddCustomAgent("MyAgent1", cfg1, "json", prefsPath);
                AgentConfigWriter.AddCustomAgent("MyAgent2", cfg2, "json", prefsPath);
                List<AgentConfigInfo> scanned = AgentConfigWriter.ScanAgents(temp, prefsPath);
                int customCount = 0;
                for (int i = 0; i < scanned.Count; i++)
                {
                    if (scanned[i].IsCustom) customCount++;
                }
                AssertEqual(2, customCount, "两次 AddCustomAgent 后应完整保留 2 个自定义 Agent");

                // 3) FormatAlignedTable 超宽单元格不得导致内存放大 OOM
                List<string> bigTable = new List<string>();
                bigTable.Add("| col1 | col2 |");
                bigTable.Add("| --- | --- |");
                bigTable.Add("| " + new string('X', 20000) + " | ok |");
                for (int i = 0; i < 50; i++) bigTable.Add("| a | b |");
                string formatted = MarkdownBlockParser.FormatAlignedTable(bigTable);
                AssertTrue(formatted.Length < 100000, "表格列宽受限后输出不应膨胀为数百 KB，实际=" + formatted.Length);
            }
            finally
            {
                DeleteTemp(temp);
            }
        }
    }
}
