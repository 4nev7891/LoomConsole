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
            names.Add("TestWebSearchMultiSourceFallbackAndCircuitBreaker");
            actions.Add(new Action(TestWebSearchMultiSourceFallbackAndCircuitBreaker));
            names.Add("TestFileCheckpointDiffAndSafeRevert");
            actions.Add(new Action(TestFileCheckpointDiffAndSafeRevert));
            names.Add("TestWorkspaceCommandWhitelistAdversarial");
            actions.Add(new Action(TestWorkspaceCommandWhitelistAdversarial));
            names.Add("TestWorkspaceRulesLoaderAndCache");
            actions.Add(new Action(TestWorkspaceRulesLoaderAndCache));
            names.Add("TestContextWatermarkAndSafeCompact");
            actions.Add(new Action(TestContextWatermarkAndSafeCompact));
            names.Add("TestIncrementalPatchEngineAndGuards");
            actions.Add(new Action(TestIncrementalPatchEngineAndGuards));
            names.Add("TestUpdatePlanJsonValidationAndSummary");
            actions.Add(new Action(TestUpdatePlanJsonValidationAndSummary));
            names.Add("TestDshCordisYamlConnectAndUninstall");
            actions.Add(new Action(TestDshCordisYamlConnectAndUninstall));
            names.Add("TestMcpAuditHardeningAndDualTrackParity");
            actions.Add(new Action(TestMcpAuditHardeningAndDualTrackParity));
            names.Add("TestV112AuditHardeningRegressions");
            actions.Add(new Action(TestV112AuditHardeningRegressions));
            names.Add("TestV113FullAuditRegressions");
            actions.Add(new Action(TestV113FullAuditRegressions));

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
                if (!string.IsNullOrEmpty(wr.JobId))
                {
                    string leakedPath = McpPaths.SafeJobFile(McpPaths.LiveJobsDir, wr.JobId, ".json");
                    AssertTrue(!File.Exists(leakedPath), "传入自定义 liveDir 时不得向默认 LiveJobsDir 泄漏测试工单: " + leakedPath);
                }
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

        // ------------------------------------------------------------------
        // 18. WebSearchEngine: 多源降级 / 反爬识别 / SearXNG JSON / 熔断冷却 / 缓存 / 全败提示
        // ------------------------------------------------------------------

        private static void TestWebSearchMultiSourceFallbackAndCircuitBreaker()
        {
            DateTime fakeNow = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            Func<DateTime> clock = delegate { return fakeNow; };

            string bingOkHtml =
                "<ol id=\"b_results\"><li class=\"b_algo\"><h2><a href=\"https://example.com/th08\">TH08 排查指南</a></h2>" +
                "<div class=\"b_caption\"><p>修复 DirectX9 兼容模式与窗口化设置。</p></div></li></ol>";
            string ddgOkHtml =
                "<div class=\"result\"><a class=\"result__a\" href=\"//duckduckgo.com/l/?uddg=https%3A%2F%2Fdocs.example.org%2Ffix\">DDG 命中标题</a>" +
                "<a class=\"result__snippet\">来自 DuckDuckGo 的有效摘要</a></div>";
            string captchaHtml =
                "<html><body><div>Please verify you are human - g-recaptcha challenge</div></body></html>";
            string searxngJson =
                "{\"results\":[" +
                "{\"title\":\"SearXNG 第一条\",\"url\":\"https://sx.example.com/1\",\"content\":\"摘要1\"}," +
                "{\"title\":\"\",\"url\":\"https://sx.example.com/empty\",\"content\":\"应被过滤\"}," +
                "{\"title\":\"SearXNG 第二条\",\"url\":\"https://sx.example.com/2\",\"content\":\"摘要2\"}," +
                "{\"title\":\"SearXNG 第三条\",\"url\":\"https://sx.example.com/3\",\"content\":\"摘要3\"}" +
                "]}";

            // 1) 主源超时自动切备源 + 缓存命中不重复请求
            int fetchCount1 = 0;
            WebSearchEngine eng1 = new WebSearchEngine(
                delegate(string url, int timeoutMs, CancellationToken ct)
                {
                    fetchCount1++;
                    SearchHttpResponse r = new SearchHttpResponse();
                    if (url.IndexOf("cn.bing.com", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        r.TimedOut = true;
                        r.Error = "timeout";
                    }
                    else
                    {
                        r.StatusCode = 200;
                        r.Body = bingOkHtml;
                    }
                    return System.Threading.Tasks.Task.FromResult(r);
                },
                clock, 3000, 10000, 2, 300, 180);

            string res1 = eng1.SearchAsync("th08 打不开", 5, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertTrue(res1.Contains("bing_intl") && res1.Contains("TH08 排查指南") && res1.Contains("https://example.com/th08"),
                "主源超时应切 bing_intl 并解析结果: " + res1);
            int callsAfterFirst = fetchCount1;
            string res1Cached = eng1.SearchAsync("th08 打不开", 5, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertEqual(callsAfterFirst, fetchCount1, "TTL 内重复相同查询应命中缓存不再发请求");
            AssertEqual(res1, res1Cached, "缓存结果应与首次一致");

            // 2) 反爬验证码页 + HTTP 429 识别并切 DuckDuckGo
            WebSearchEngine eng2 = new WebSearchEngine(
                delegate(string url, int timeoutMs, CancellationToken ct)
                {
                    SearchHttpResponse r = new SearchHttpResponse();
                    if (url.IndexOf("cn.bing.com", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        r.StatusCode = 200;
                        r.Body = captchaHtml;
                    }
                    else if (url.IndexOf("www.bing.com", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        r.StatusCode = 429;
                        r.Body = "Too Many Requests";
                    }
                    else
                    {
                        r.StatusCode = 200;
                        r.Body = ddgOkHtml;
                    }
                    return System.Threading.Tasks.Task.FromResult(r);
                },
                clock, 3000, 10000, 2, 300, 180);

            string res2 = eng2.SearchAsync("ddg fallback", 5, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertTrue(res2.Contains("duckduckgo") && res2.Contains("DDG 命中标题") && res2.Contains("https://docs.example.org/fix"),
                "反爬与 429 应自动切 duckduckgo 并解包 uddg: " + res2);

            // 3) 自定义 SearXNG JSON 解析（含空项过滤与 maxResults=2 截断）
            WebSearchEngine eng3 = new WebSearchEngine(
                delegate(string url, int timeoutMs, CancellationToken ct)
                {
                    SearchHttpResponse r = new SearchHttpResponse();
                    if (url.IndexOf("searx.local", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        AssertTrue(url.IndexOf("format=json", StringComparison.OrdinalIgnoreCase) >= 0, "SearXNG 请求应带 format=json");
                        r.StatusCode = 200;
                        r.Body = searxngJson;
                    }
                    else
                    {
                        r.StatusCode = 500;
                    }
                    return System.Threading.Tasks.Task.FromResult(r);
                },
                clock, 3000, 10000, 2, 300, 180);

            string res3 = eng3.SearchAsync("searx test", 2, "http://searx.local:8888/", CancellationToken.None).GetAwaiter().GetResult();
            AssertTrue(res3.Contains("searxng") && res3.Contains("SearXNG 第一条") && res3.Contains("SearXNG 第二条") && !res3.Contains("SearXNG 第三条"),
                "SearXNG 应解析前 2 条有效结果并过滤空标题: " + res3);

            // 4) 连续失败 2 次触发熔断跳过，冷却期满自动恢复
            int cnBingCalls = 0;
            bool cnBingHealthy = false;
            WebSearchEngine eng4 = new WebSearchEngine(
                delegate(string url, int timeoutMs, CancellationToken ct)
                {
                    SearchHttpResponse r = new SearchHttpResponse();
                    if (url.IndexOf("cn.bing.com", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        cnBingCalls++;
                        if (cnBingHealthy) { r.StatusCode = 200; r.Body = bingOkHtml; }
                        else { r.TimedOut = true; r.Error = "timeout"; }
                    }
                    else
                    {
                        r.StatusCode = 200;
                        r.Body = bingOkHtml;
                    }
                    return System.Threading.Tasks.Task.FromResult(r);
                },
                clock, 3000, 10000, 2, 300, 180);

            eng4.SearchAsync("q1", 3, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertTrue(!eng4.IsSourceInCooldown("bing_cn"), "失败 1 次尚未熔断");
            eng4.SearchAsync("q2", 3, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertTrue(eng4.IsSourceInCooldown("bing_cn"), "连续失败 2 次应触发 bing_cn 熔断冷却");
            int beforeCooldownQuery = cnBingCalls;
            eng4.SearchAsync("q3", 3, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertEqual(beforeCooldownQuery, cnBingCalls, "冷却期内应直接跳过 bing_cn 不再发起请求");

            // 时钟推进 301 秒后冷却解除，恢复正常请求
            fakeNow = fakeNow.AddSeconds(301);
            cnBingHealthy = true;
            AssertTrue(!eng4.IsSourceInCooldown("bing_cn"), "冷却期满后应解除熔断");
            string res4Recovered = eng4.SearchAsync("q4", 3, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertEqual(beforeCooldownQuery + 1, cnBingCalls, "冷却期满后应重新尝试 bing_cn");
            AssertTrue(res4Recovered.Contains("bing_cn"), "恢复后应命中 bing_cn: " + res4Recovered);

            // 5) 全源失败返回精简结构化错误信息
            WebSearchEngine eng5 = new WebSearchEngine(
                delegate(string url, int timeoutMs, CancellationToken ct)
                {
                    SearchHttpResponse r = new SearchHttpResponse();
                    r.StatusCode = 503;
                    r.Body = "Service Unavailable";
                    return System.Threading.Tasks.Task.FromResult(r);
                },
                clock, 3000, 10000, 2, 300, 180);

            string res5 = eng5.SearchAsync("all fail", 3, "", CancellationToken.None).GetAwaiter().GetResult();
            AssertTrue(res5.StartsWith("错误:") && res5.Contains("bing_cn") && res5.Contains("duckduckgo") && res5.Contains("请勿反复重试"),
                "全源失败应返回含已尝试源与勿反复重试建议的结构化提示: " + res5);
        }

        // ------------------------------------------------------------------
        // 19. FileCheckpointStore: 修改撤销 / 新建撤销 / 外部修改冲突 / symlink&受保护目录拒写 / 清理上限
        // ------------------------------------------------------------------

        private static void TestFileCheckpointDiffAndSafeRevert()
        {
            string temp = NewTempDir();
            try
            {
                string ws = Path.Combine(temp, "ws");
                string cpRoot = Path.Combine(temp, "checkpoints");
                Directory.CreateDirectory(ws);

                // 1) 修改文件 -> Diff +N/-M -> 撤销恢复精确原字节
                string f1 = Path.Combine(ws, "app.py");
                string origContent = "line1\r\nold_value = 1\r\nline3\r\n";
                File.WriteAllText(f1, origContent, new UTF8Encoding(false));

                FileCheckpointRecord cp1 = FileCheckpointStore.CaptureBeforeWrite(cpRoot, "sess_1", "call_1", f1, "workspace", ws);
                AssertTrue(cp1.ExistedBefore, "原文件应标记 ExistedBefore=true");
                AssertTrue(File.Exists(cp1.BackupPath), "应生成备份文件");

                File.WriteAllText(f1, "line1\r\nnew_value = 2\r\nextra = 3\r\nline3\r\n", new UTF8Encoding(false));
                FileCheckpointStore.CompleteAfterWrite(cp1, cpRoot, 10, 1024 * 1024, 7);
                AssertEqual(2, cp1.AddedLines, "应统计 +2 行");
                AssertEqual(1, cp1.RemovedLines, "应统计 -1 行");
                AssertTrue(cp1.DiffPreview.Contains("-old_value = 1") && cp1.DiffPreview.Contains("+new_value = 2"),
                    "DiffPreview 应包含删除与新增行: " + cp1.DiffPreview);

                RevertResult rv1 = FileCheckpointStore.TryRevert(cp1, false, ws, true, cpRoot);
                AssertEqual(RevertStatus.Success, rv1.Status, "正常撤销应成功: " + rv1.Message);
                AssertEqual(origContent, File.ReadAllText(f1, Encoding.UTF8), "撤销后应精确恢复原文件内容");

                // 2) 新建文件 -> 撤销删除该文件
                string f2 = Path.Combine(ws, "created.txt");
                FileCheckpointRecord cp2 = FileCheckpointStore.CaptureBeforeWrite(cpRoot, "sess_1", "call_2", f2, "workspace", ws);
                AssertTrue(!cp2.ExistedBefore, "新建文件 ExistedBefore 应为 false");
                File.WriteAllText(f2, "hello new\n", new UTF8Encoding(false));
                FileCheckpointStore.CompleteAfterWrite(cp2, cpRoot, 10, 1024 * 1024, 7);

                RevertResult rv2 = FileCheckpointStore.TryRevert(cp2, false, ws, true, cpRoot);
                AssertEqual(RevertStatus.Success, rv2.Status, "新建文件撤销应成功: " + rv2.Message);
                AssertTrue(!File.Exists(f2), "新建文件撤销后应被删除");

                // 3) 外部二次修改冲突保护
                string f3 = Path.Combine(ws, "conflict.txt");
                File.WriteAllText(f3, "v1\n", new UTF8Encoding(false));
                FileCheckpointRecord cp3 = FileCheckpointStore.CaptureBeforeWrite(cpRoot, "sess_1", "call_3", f3, "workspace", ws);
                File.WriteAllText(f3, "v2_agent\n", new UTF8Encoding(false));
                FileCheckpointStore.CompleteAfterWrite(cp3, cpRoot, 10, 1024 * 1024, 7);

                // 模拟外部编辑器改动
                File.WriteAllText(f3, "v3_manual_edit\n", new UTF8Encoding(false));
                RevertResult rv3Conflict = FileCheckpointStore.TryRevert(cp3, false, ws, true, cpRoot);
                AssertEqual(RevertStatus.ConflictExternalModified, rv3Conflict.Status, "外部修改后非强制撤销应拦截冲突");
                AssertEqual("v3_manual_edit\n", File.ReadAllText(f3, Encoding.UTF8), "冲突时绝不能覆写用户手动改动");

                RevertResult rv3Force = FileCheckpointStore.TryRevert(cp3, true, ws, true, cpRoot);
                AssertEqual(RevertStatus.Success, rv3Force.Status, "用户确认 forceOverwrite=true 后应允许撤销");
                AssertEqual("v1\n", File.ReadAllText(f3, Encoding.UTF8), "强制撤销后应恢复 v1");

                // 4) 受保护目录 (.git) 与 NTFS Junction 逃逸目标拒写
                string gitDir = Path.Combine(ws, ".git");
                Directory.CreateDirectory(gitDir);
                string gitCfg = Path.Combine(gitDir, "config");
                File.WriteAllText(gitCfg, "[core]\n", new UTF8Encoding(false));
                FileCheckpointRecord cpGit = new FileCheckpointRecord();
                cpGit.FilePath = gitCfg;
                cpGit.ExistedBefore = true;
                cpGit.BackupPath = cp1.BackupPath;
                cpGit.HashAfter = FileCheckpointStore.ComputeFileSha256(gitCfg);
                cpGit.WorkspaceRoot = ws;
                RevertResult rvGit = FileCheckpointStore.TryRevert(cpGit, true, ws, true, cpRoot);
                AssertEqual(RevertStatus.AccessDenied, rvGit.Status, "受保护目录 .git 撤销必须返回 AccessDenied");

                string outsideDir = Path.Combine(temp, "outside");
                Directory.CreateDirectory(outsideDir);
                string outsideFile = Path.Combine(outsideDir, "secret.txt");
                File.WriteAllText(outsideFile, "secret", new UTF8Encoding(false));
                string juncPath = Path.Combine(ws, "junc_out");
                ProcessStartInfo mkj = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + juncPath + "\" \"" + outsideDir + "\"");
                mkj.CreateNoWindow = true; mkj.UseShellExecute = false;
                using (Process p = Process.Start(mkj)) { p.WaitForExit(3000); }
                if (Directory.Exists(juncPath))
                {
                    FileCheckpointRecord cpJunc = new FileCheckpointRecord();
                    cpJunc.FilePath = Path.Combine(juncPath, "secret.txt");
                    cpJunc.ExistedBefore = true;
                    cpJunc.BackupPath = cp1.BackupPath;
                    cpJunc.HashAfter = FileCheckpointStore.ComputeFileSha256(outsideFile);
                    cpJunc.WorkspaceRoot = ws;
                    RevertResult rvJunc = FileCheckpointStore.TryRevert(cpJunc, true, ws, true, cpRoot);
                    AssertEqual(RevertStatus.AccessDenied, rvJunc.Status, "通过 Junction 指向工作区外目标撤销必须返回 AccessDenied");
                }

                // 5) 快照清理上限（maxSessions=2, maxTotalBytes=4096）
                string pruneRoot = Path.Combine(temp, "prune_cp");
                for (int i = 0; i < 4; i++)
                {
                    string sdir = Path.Combine(pruneRoot, "s_" + i);
                    Directory.CreateDirectory(sdir);
                    string bak = Path.Combine(sdir, "item_" + i + ".bak");
                    File.WriteAllBytes(bak, new byte[2048]);
                    DateTime ts = DateTime.UtcNow.AddMinutes(-10 + i);
                    File.SetLastWriteTimeUtc(bak, ts);
                    Directory.SetLastWriteTimeUtc(sdir, ts);
                }
                int pruned = FileCheckpointStore.PruneCheckpoints(pruneRoot, 2, 4096, 7);
                AssertTrue(pruned >= 2, "超出 maxSessions=2 时应清理最旧快照，实际清理=" + pruned);
                string[] remainingDirs = Directory.GetDirectories(pruneRoot);
                AssertTrue(remainingDirs.Length <= 2, "清理后会话目录数应 <= 2，实际=" + remainingDirs.Length);
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 20. WorkspaceCommandWhitelist: 绕过对抗测试 + 两档白名单精确放行
        // ------------------------------------------------------------------

        private static void TestWorkspaceCommandWhitelistAdversarial()
        {
            // 1) 必须全部拒绝的绕过/注入向量
            string[] blocked = new string[]
            {
                "git status && del x",
                "git status; rm -rf .",
                "git status || calc.exe",
                "git status | findstr foo",
                "git diff > a.txt",
                "git diff >> a.txt",
                "git diff --output=a.txt",
                "git diff --output a.txt",
                "git diff -o a.txt",
                "git diff --ext-diff",
                "git diff --textconv",
                "git diff --no-index a b",
                "git -c core.pager=calc.exe status",
                "git --config core.pager=calc status",
                "git --git-dir=C:/evil status",
                "git log --ext-diff",
                "git branch new_branch",
                "git branch -D main",
                "git status\ndel x",
                "git status\r\ndel x",
                "git status $(calc)",
                "git status `calc`",
                "git status $env:PATH",
                "py -3 -c \"import os; os.system('calc')\"",
                "py -3 -m pip install evil",
                "python -c \"print(1)\"",
                "dotnet test /p:PreBuildEvent=calc",
                "dotnet test --logger:evil.dll",
                "dotnet test --output ../out",
                ".\\git.exe status",
                "C:\\Windows\\System32\\cmd.exe /c dir",
                "rm -rf src",
                "git commit -m test",
                "git push origin main"
            };
            for (int i = 0; i < blocked.Length; i++)
            {
                CommandWhitelistResult r = WorkspaceCommandWhitelist.Classify(blocked[i]);
                AssertEqual(WorkspaceCommandTier.None, r.Tier,
                    "绕过/危险命令必须拒绝白名单 [" + blocked[i] + "]，实际=" + r.Tier);
            }

            // 2) 合法纯只读 git 命令应命中 ReadOnlyInfo
            string[] readOnlyOk = new string[]
            {
                "git status",
                "git status -sb",
                "git diff --stat",
                "git diff --cached",
                "git log -n 5 --oneline",
                "git branch --show-current",
                "git branch -a",
                "git rev-parse --short HEAD"
            };
            for (int i = 0; i < readOnlyOk.Length; i++)
            {
                CommandWhitelistResult r = WorkspaceCommandWhitelist.Classify(readOnlyOk[i]);
                AssertEqual(WorkspaceCommandTier.ReadOnlyInfo, r.Tier,
                    "合法只读 git 应命中 ReadOnlyInfo [" + readOnlyOk[i] + "]，原因=" + r.RejectReason);
            }

            // 3) 合法本地测试命令应命中 LocalTest
            string[] testOk = new string[]
            {
                "py -3 -m unittest",
                "py -3 -m unittest discover -s tests -p \"test_*.py\" -v",
                "python -m unittest tests/test_worker_bus.py",
                "dotnet test",
                "dotnet test --no-build --nologo"
            };
            for (int i = 0; i < testOk.Length; i++)
            {
                CommandWhitelistResult r = WorkspaceCommandWhitelist.Classify(testOk[i]);
                AssertEqual(WorkspaceCommandTier.LocalTest, r.Tier,
                    "合法测试命令应命中 LocalTest [" + testOk[i] + "]，原因=" + r.RejectReason);
            }
        }

        // ------------------------------------------------------------------
        // 21. WorkspaceRulesLoader: 缺失跳过 / 合并顺序 / 超限截断 / symlink拒读 / 切换刷新
        // ------------------------------------------------------------------

        private static void TestWorkspaceRulesLoaderAndCache()
        {
            string temp = NewTempDir();
            try
            {
                string wsEmpty = Path.Combine(temp, "empty_ws");
                Directory.CreateDirectory(wsEmpty);

                // 1) 缺失文件静默跳过
                WorkspaceRulesSnapshot emptySnap = WorkspaceRulesLoader.Load(wsEmpty);
                AssertEqual(0, emptySnap.LoadedFiles.Count, "空目录应静默跳过");
                AssertEqual("", emptySnap.BadgeLabel, "空目录 BadgeLabel 应为空");
                AssertEqual("", emptySnap.BuildSystemPromptBlock(), "空目录不应生成规范块");

                // 2) AGENTS.md 与 .loomc.md 共存按固定顺序合并并附带安全红线声明
                string wsA = Path.Combine(temp, "ws_a");
                Directory.CreateDirectory(wsA);
                File.WriteAllText(Path.Combine(wsA, "AGENTS.md"), "RULE_FROM_AGENTS_MD", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(wsA, ".loomc.md"), "RULE_FROM_LOOMC_MD", new UTF8Encoding(false));

                WorkspaceRulesSnapshot snapA = WorkspaceRulesLoader.Load(wsA);
                AssertEqual(2, snapA.LoadedFiles.Count, "应同时加载 AGENTS.md 与 .loomc.md");
                AssertEqual("AGENTS.md", snapA.LoadedFiles[0], "AGENTS.md 应排在第一位");
                AssertEqual(".loomc.md", snapA.LoadedFiles[1], ".loomc.md 应排在第二位");
                int idxA = snapA.CombinedContent.IndexOf("RULE_FROM_AGENTS_MD", StringComparison.Ordinal);
                int idxL = snapA.CombinedContent.IndexOf("RULE_FROM_LOOMC_MD", StringComparison.Ordinal);
                AssertTrue(idxA >= 0 && idxL > idxA, "合并内容应保持 AGENTS.md 在前、.loomc.md 在后");
                string block = snapA.BuildSystemPromptBlock();
                AssertTrue(block.Contains("严禁覆盖") && block.Contains("RULE_FROM_AGENTS_MD"), "系统提示块应声明不得覆盖安全规则");

                // 3) 超限截断与截断提示
                WorkspaceRulesSnapshot truncSnap = WorkspaceRulesLoader.Load(wsA, 40, 512 * 1024);
                AssertTrue(truncSnap.Truncated, "超出 maxTotalChars 时应标记 Truncated=true");
                AssertTrue(truncSnap.CombinedContent.Contains("已截断"), "截断后应附带截断提示");

                // 4) symlink / Junction 指向工作区外部目标拒读
                string outsideDir = Path.Combine(temp, "outside_rules");
                Directory.CreateDirectory(outsideDir);
                string outsideSecret = Path.Combine(outsideDir, "AGENTS.md");
                File.WriteAllText(outsideSecret, "OUTSIDE_SECRET_DO_NOT_READ", new UTF8Encoding(false));

                string wsSym = Path.Combine(temp, "ws_sym");
                Directory.CreateDirectory(wsSym);
                string linkPath = Path.Combine(wsSym, "AGENTS.md");
                ProcessStartInfo mks = new ProcessStartInfo("cmd.exe", "/c mklink \"" + linkPath + "\" \"" + outsideSecret + "\"");
                mks.CreateNoWindow = true; mks.UseShellExecute = false;
                using (Process p = Process.Start(mks)) { p.WaitForExit(3000); }
                if (File.Exists(linkPath))
                {
                    WorkspaceRulesSnapshot symSnap = WorkspaceRulesLoader.Load(wsSym);
                    AssertEqual(0, symSnap.LoadedFiles.Count, "指向工作区外的 symlink AGENTS.md 必须拒读");
                    AssertTrue(!symSnap.CombinedContent.Contains("OUTSIDE_SECRET_DO_NOT_READ"), "不得泄露工作区外文件内容");
                }

                // 5) 切换工作区与解绑时及时清理旧缓存，避免跨项目串味
                string wsB = Path.Combine(temp, "ws_b");
                Directory.CreateDirectory(wsB);
                File.WriteAllText(Path.Combine(wsB, ".loomc.md"), "ONLY_WS_B_RULE", new UTF8Encoding(false));

                WorkspaceRulesCache cache = new WorkspaceRulesCache();
                WorkspaceRulesSnapshot c1 = cache.GetOrReload(wsA);
                AssertTrue(c1.CombinedContent.Contains("RULE_FROM_AGENTS_MD"), "首次应加载 wsA");
                WorkspaceRulesSnapshot c2 = cache.GetOrReload(wsB);
                AssertTrue(c2.CombinedContent.Contains("ONLY_WS_B_RULE") && !c2.CombinedContent.Contains("RULE_FROM_AGENTS_MD"),
                    "切换至 wsB 后不得残留 wsA 旧规范");
                WorkspaceRulesSnapshot c3 = cache.GetOrReload("");
                AssertEqual(0, c3.LoadedFiles.Count, "解绑工作区后应清空规范缓存");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 22. ContextCompactor: 真实/估算水位切换 / tool_call成对不拆断 / 失败无损回退 / 窗口上限边界
        // ------------------------------------------------------------------

        private static void TestContextWatermarkAndSafeCompact()
        {
            // 1) 估算模式 (~) 与真实 usage 模式切换 + 高水位预警阈值
            List<CompactMessageItem> estMsgs = new List<CompactMessageItem>
            {
                new CompactMessageItem { Role = "user", Content = "帮我分析一下当前项目结构" },
                new CompactMessageItem { Role = "assistant", Content = "好的，我先列出目录内容。" }
            };
            ContextWatermarkInfo wmEst = ContextCompactor.ComputeWatermark(estMsgs, 200, 0);
            AssertTrue(wmEst.IsEstimated, "无真实 usage 时应标记 IsEstimated=true");
            AssertEqual(ContextCompactor.DefaultContextWindow, wmEst.MaxTokens, "窗口上限 <=0 应回退默认 128k");
            AssertTrue(wmEst.DisplayText.StartsWith("~"), "估算模式显示文本应带 ~ 前缀: " + wmEst.DisplayText);

            // 真实 prompt_tokens 返回后切换为精确模式，并在 >=75% 时触发高水位 /compact 提示
            estMsgs[1].LastPromptTokens = 96000;
            estMsgs[1].LastCompletionTokens = 2000;
            ContextWatermarkInfo wmReal = ContextCompactor.ComputeWatermark(estMsgs, 200, 128000);
            AssertTrue(!wmReal.IsEstimated, "末条含真实 prompt_tokens 时应切换为非估算模式");
            AssertEqual(98000, wmReal.UsedTokens, "真实用量应为 96000+2000");
            AssertTrue(wmReal.IsHighWatermark, "98k/128k (>76%) 应触发高水位预警");
            AssertTrue(!wmReal.DisplayText.StartsWith("~") && wmReal.DisplayText.Contains("/compact"),
                "高水位精确显示应无 ~ 且带 /compact 提示: " + wmReal.DisplayText);

            // 2) 严禁拆断成对的 tool_call 与 tool_result 消息
            List<CompactMessageItem> toolMsgs = new List<CompactMessageItem>
            {
                new CompactMessageItem { Role = "system", Content = "sys" },
                new CompactMessageItem { Role = "user", Content = "u1" },
                new CompactMessageItem { Role = "assistant", Content = "a1" },
                new CompactMessageItem { Role = "user", Content = "u2" },
                new CompactMessageItem { Role = "assistant", Content = "", HasToolCalls = true },
                new CompactMessageItem { Role = "tool", Content = "tool_res_1", ToolCallId = "tc1" },
                new CompactMessageItem { Role = "tool", Content = "tool_res_2", ToolCallId = "tc2" },
                new CompactMessageItem { Role = "assistant", Content = "final_a2" }
            };
            // keepRecentMessages=3 原始切点会落在 index 5 (tool_res_1)，必须向左退到 index 4 (assistant[HasToolCalls]) 之前！
            CompactPlanResult plan = ContextCompactor.BuildSafeCompactPlan(toolMsgs, 3);
            AssertTrue(plan.CanCompact, "应可安全压缩早期轮次: " + plan.Reason);
            AssertEqual(1, plan.CompressStartIndex, "应保留开头 system 消息");
            AssertEqual(4, plan.CompressEndIndex, "切点绝不能落在 tool_res_1/2 上，必须完整保留 assistant(HasToolCalls)+tool 组");
            AssertTrue(toolMsgs[plan.CompressEndIndex].Role == "assistant" && toolMsgs[plan.CompressEndIndex].HasToolCalls,
                "切点之后第一条应是完整的 assistant(HasToolCalls)");

            // 3) 压缩失败（null 摘要）无损回退 + 成功压缩生成撤销备份
            List<CompactMessageItem> backup;
            List<CompactMessageItem> unchanged = ContextCompactor.ApplyCompactedSummary(toolMsgs, plan.CompressStartIndex, plan.CompressEndIndex, null, out backup);
            AssertEqual(toolMsgs.Count, unchanged.Count, "摘要为 null 时必须无损回退原消息数");

            CompactMessageItem summary = new CompactMessageItem { Role = "assistant", Content = "摘要内容" };
            List<CompactMessageItem> compacted = ContextCompactor.ApplyCompactedSummary(toolMsgs, plan.CompressStartIndex, plan.CompressEndIndex, summary, out backup);
            AssertEqual(toolMsgs.Count, backup.Count, "备份快照应完整保留原对话");
            AssertEqual(toolMsgs.Count - (plan.CompressEndIndex - plan.CompressStartIndex) + 1, compacted.Count, "压缩后长度应精确缩减");
            AssertEqual("摘要内容", compacted[1].Content, "摘要应插入在 CompressStartIndex 处");
        }

        // ------------------------------------------------------------------
        // 23. P1-3 IncrementalPatchEngine: 多块顺序替换 / 未匹配与重复拒绝 / CRLF+BOM保留 / 守卫与向后兼容
        // ------------------------------------------------------------------

        private static void TestIncrementalPatchEngineAndGuards()
        {
            string temp = NewTempDir();
            try
            {
                // 1) 多块顺序 SEARCH/REPLACE 解析与应用
                string orig = "line1\nalpha = 1\nbeta = 2\nline4\ngamma = 3\n";
                string patchOut =
                    "```patch\n" +
                    "<<<<<<< SEARCH\nalpha = 1\nbeta = 2\n=======\nalpha = 10\nbeta = 20\n>>>>>>> REPLACE\n" +
                    "<<<<<<< SEARCH\nline4\ngamma = 3\n=======\nline4\ngamma = 30\ndelta = 40\n>>>>>>> REPLACE\n" +
                    "```";
                PatchParseResult parsed = IncrementalPatchEngine.ParsePatches(patchOut, "demo.py");
                AssertTrue(parsed.Ok && parsed.Hunks.Count == 2, "应解析出 2 个 SEARCH/REPLACE 块: " + parsed.Error);
                PatchApplyResult applied = IncrementalPatchEngine.ApplyHunks(orig, parsed.Hunks);
                AssertTrue(applied.Ok, "多块顺序替换应成功: " + applied.Error);
                AssertEqual(2, applied.HunksApplied, "应应用 2 个 hunk");
                AssertTrue(applied.PatchedText.Contains("alpha = 10\nbeta = 20") && applied.PatchedText.Contains("delta = 40"),
                    "替换后文本应包含两处新内容");

                // 2) JSON 补丁解析 + file_path 不一致拒绝
                string jsonPatch = "{\"edits\":[{\"file_path\":\"demo.py\",\"search\":\"alpha = 1\",\"replace\":\"alpha = 99\"}]}";
                PatchParseResult jOk = IncrementalPatchEngine.ParsePatches(jsonPatch, Path.Combine(temp, "demo.py"));
                AssertTrue(jOk.Ok && jOk.Hunks.Count == 1, "JSON edits 应解析成功");
                PatchParseResult jBad = IncrementalPatchEngine.ParsePatches(jsonPatch, Path.Combine(temp, "other.py"));
                AssertTrue(!jBad.Ok, "JSON file_path 与目标不一致时应拒绝");

                // 3) 未匹配失败（全有或全无，不改盘）+ 未闭合截断识别
                string badPatch = "<<<<<<< SEARCH\nalpha = 1\n=======\nalpha = 2\n>>>>>>> REPLACE\n" +
                                  "<<<<<<< SEARCH\nnot_in_file_xyz\n=======\nreplaced\n>>>>>>> REPLACE";
                PatchParseResult badParsed = IncrementalPatchEngine.ParsePatches(badPatch, "demo.py");
                AssertTrue(badParsed.Ok && badParsed.Hunks.Count == 2, "两块语法应合法");
                PatchApplyResult badApplied = IncrementalPatchEngine.ApplyHunks(orig, badParsed.Hunks);
                AssertTrue(!badApplied.Ok && badApplied.Error.Contains("#2"), "第 2 块未匹配应整体失败并指出块号");

                PatchParseResult truncParsed = IncrementalPatchEngine.ParsePatches("<<<<<<< SEARCH\nalpha = 1\n=======\nalpha = 2", "demo.py");
                AssertTrue(!truncParsed.Ok && truncParsed.Truncated, "未闭合 REPLACE 标记应标记 Truncated=true");

                // 4) 重复匹配拒绝（附带 1-based 行号）
                string dupText = "head\nfoo = 1\nmid\nfoo = 1\ntail\n";
                PatchParseResult dupParsed = IncrementalPatchEngine.ParsePatches("<<<<<<< SEARCH\nfoo = 1\n=======\nfoo = 2\n>>>>>>> REPLACE", "dup.py");
                PatchApplyResult dupApplied = IncrementalPatchEngine.ApplyHunks(dupText, dupParsed.Hunks);
                AssertTrue(!dupApplied.Ok && dupApplied.Error.Contains("2") && dupApplied.Error.Contains("4"),
                    "重复匹配应拒绝并报告行号 2 与 4: " + dupApplied.Error);

                // 5) CRLF + UTF-8 BOM 精确保留（不得双 BOM），以及 LF 无 BOM 保留
                string bomPath = Path.Combine(temp, "bom_crlf.txt");
                byte[] bomBytes = new UTF8Encoding(true).GetPreamble();
                byte[] bodyBytes = new UTF8Encoding(false).GetBytes("first = 1\r\nsecond = 2\r\n");
                byte[] combined = new byte[bomBytes.Length + bodyBytes.Length];
                Buffer.BlockCopy(bomBytes, 0, combined, 0, bomBytes.Length);
                Buffer.BlockCopy(bodyBytes, 0, combined, bomBytes.Length, bodyBytes.Length);
                File.WriteAllBytes(bomPath, combined);

                FileEncodingInfo encInfo;
                string readText = IncrementalPatchEngine.ReadFilePreservingEncoding(bomPath, out encInfo);
                AssertTrue(encInfo.HasBom && encInfo.LineEnding == "\r\n", "应识别 UTF-8 BOM 与 CRLF");
                AssertTrue(readText.Length > 0 && readText[0] != '\uFEFF', "解码文本不应残留前导 U+FEFF");
                PatchParseResult pBom = IncrementalPatchEngine.ParsePatches("<<<<<<< SEARCH\nsecond = 2\n=======\nsecond = 22\n>>>>>>> REPLACE", bomPath);
                PatchApplyResult aBom = IncrementalPatchEngine.ApplyHunks(readText, pBom.Hunks);
                AssertTrue(aBom.Ok, "BOM 文件补丁应成功");
                IncrementalPatchEngine.WriteFilePreservingEncodingAtomic(bomPath, aBom.PatchedText, encInfo);

                byte[] afterBytes = File.ReadAllBytes(bomPath);
                AssertTrue(afterBytes.Length >= 6 && afterBytes[0] == 0xEF && afterBytes[1] == 0xBB && afterBytes[2] == 0xBF,
                    "写回后应保留单份 UTF-8 BOM");
                AssertTrue(!(afterBytes[3] == 0xEF && afterBytes[4] == 0xBB && afterBytes[5] == 0xBF),
                    "严禁写入双份 BOM");
                string afterDecoded = new UTF8Encoding(false).GetString(afterBytes, 3, afterBytes.Length - 3);
                AssertEqual("first = 1\r\nsecond = 22\r\n", afterDecoded, "应保留 CRLF 换行并精准替换");

                // 6) WorkspacePathGuard 越界与 .git 拒写 + MCP 工具 schema 与互斥/不存在校验
                string wsDir = Path.Combine(temp, "ws");
                Directory.CreateDirectory(Path.Combine(wsDir, ".git"));
                string gitCfg = Path.Combine(wsDir, ".git", "config");
                File.WriteAllText(gitCfg, "[core]\n", new UTF8Encoding(false));
                PathGuardResult gitDeny = WorkspacePathGuard.ValidatePath(wsDir, gitCfg, true);
                AssertTrue(!gitDeny.Allowed, "edit_file 写入 .git 必须被 WorkspacePathGuard 拦截");

                McpJsonRpcRouter srv = new McpJsonRpcRouter();
                MethodInfo dispatchMi = typeof(McpJsonRpcRouter).GetMethod("ToolDispatchLocalWorker", BindingFlags.Instance | BindingFlags.NonPublic);
                AssertTrue(dispatchMi != null, "McpJsonRpcRouter.ToolDispatchLocalWorker 应存在");
                Dictionary<string, object> bothArgs = new Dictionary<string, object>();
                bothArgs["task"] = "t";
                bothArgs["auto_start"] = false;
                bothArgs["write_to_file"] = Path.Combine(wsDir, "a.txt");
                bothArgs["edit_file"] = Path.Combine(wsDir, "b.txt");
                string bothJson = (string)dispatchMi.Invoke(srv, new object[] { bothArgs });
                AssertTrue(bothJson.Contains("mutually exclusive"), "同时传 edit_file 与 write_to_file 应报错: " + bothJson);

                Dictionary<string, object> missingArgs = new Dictionary<string, object>();
                missingArgs["task"] = "t";
                missingArgs["auto_start"] = false;
                missingArgs["edit_file"] = Path.Combine(wsDir, "does_not_exist.txt");
                string missingJson = (string)dispatchMi.Invoke(srv, new object[] { missingArgs });
                AssertTrue(missingJson.Contains("does not exist"), "edit_file 目标不存在时应提示改用 write_to_file: " + missingJson);
            }
            finally
            {
                DeleteTemp(temp);
            }
        }

        // ------------------------------------------------------------------
        // 24. P2-1 update_plan: JSON 校验 / 折叠摘要 / 进度比例 / 边界拒绝
        // ------------------------------------------------------------------

        private static void TestUpdatePlanJsonValidationAndSummary()
        {
            // 1) 合法步骤列表：3/5 已完成 + 进行中步骤摘要 + 进度比例
            string validJson =
                "{\"steps\":[" +
                "{\"title\":\"排查内置工具注册\",\"status\":\"completed\"}," +
                "{\"title\":\"实现状态校验模型\",\"status\":\"completed\"}," +
                "{\"title\":\"补齐单测框架\",\"status\":\"completed\"}," +
                "{\"title\":\"实现折叠进度条\",\"status\":\"in_progress\"}," +
                "{\"title\":\"视觉验收与回归\",\"status\":\"pending\"}" +
                "]}";
            PlanValidationResult okRes = TaskPlanTracker.ParseAndValidateJson(validJson);
            AssertTrue(okRes.Ok && okRes.Plan != null && okRes.Plan.Steps.Count == 5, "合法 update_plan JSON 应通过校验: " + okRes.Error);
            int c, ip, tot;
            TaskPlanTracker.CountStats(okRes.Plan, out c, out ip, out tot);
            AssertEqual(3, c, "已完成步数应为 3");
            AssertEqual(1, ip, "进行中步数应为 1");
            AssertEqual(5, tot, "总步数应为 5");
            AssertTrue(Math.Abs(TaskPlanTracker.ComputeProgressRatio(okRes.Plan) - 0.6) < 0.001, "进度比例应为 0.6");
            AssertTrue(okRes.SummaryLine.Contains("3/5") && okRes.SummaryLine.Contains("实现折叠进度条"),
                "折叠摘要应包含 3/5 与当前步骤名: " + okRes.SummaryLine);
            AssertTrue(!TaskPlanTracker.IsAllCompleted(okRes.Plan), "3/5 不应为全部完成");

            string resultJson = TaskPlanTracker.BuildToolResultJson(okRes);
            AssertTrue(resultJson.Contains("\"ok\":true") && resultJson.Contains("\"completed\":3"),
                "工具回执 JSON 应包含 ok/completed: " + resultJson);

            // 2) 全部完成态
            string doneJson = "{\"steps\":[{\"title\":\"步骤A\",\"status\":\"COMPLETED\"},{\"title\":\"步骤B\",\"status\":\"completed\"}]}";
            PlanValidationResult doneRes = TaskPlanTracker.ParseAndValidateJson(doneJson);
            AssertTrue(doneRes.Ok && TaskPlanTracker.IsAllCompleted(doneRes.Plan), "全部完成态应识别为 IsAllCompleted=true");
            AssertTrue(doneRes.SummaryLine.Contains("2/2") && doneRes.SummaryLine.Contains("全部完成"),
                "全部完成摘要应提示全部完成: " + doneRes.SummaryLine);

            // 3) 非法 JSON 与边界拒绝
            AssertTrue(!TaskPlanTracker.ParseAndValidateJson("{broken").Ok, "损坏 JSON 应拒绝");
            AssertTrue(!TaskPlanTracker.ParseAndValidateJson("{}").Ok, "缺少 steps 字段应拒绝");
            AssertTrue(!TaskPlanTracker.ParseAndValidateJson("{\"steps\":[]}").Ok, "空 steps 数组应拒绝");
            AssertTrue(!TaskPlanTracker.ParseAndValidateJson("{\"steps\":[{\"title\":\"   \",\"status\":\"pending\"}]}").Ok, "空标题应拒绝");
            AssertTrue(!TaskPlanTracker.ParseAndValidateJson("{\"steps\":[{\"title\":\"x\",\"status\":\"running\"}]}").Ok, "非法 status 应拒绝");

            // 超过 MaxSteps (30) 拒绝
            StringBuilder overSb = new StringBuilder("{\"steps\":[");
            for (int i = 0; i < 31; i++)
            {
                if (i > 0) overSb.Append(",");
                overSb.Append("{\"title\":\"s").Append(i).Append("\",\"status\":\"pending\"}");
            }
            overSb.Append("]}");
            AssertTrue(!TaskPlanTracker.ParseAndValidateJson(overSb.ToString()).Ok, "超过 30 步应拒绝");

            // 超长标题自动安全截断
            string longTitle = new string('A', 150);
            PlanValidationResult longRes = TaskPlanTracker.ParseAndValidateJson("{\"steps\":[{\"title\":\"" + longTitle + "\",\"status\":\"pending\"}]}");
            AssertTrue(longRes.Ok && longRes.Plan.Steps[0].Title.Length <= TaskPlanTracker.MaxTitleChars,
                "超长标题应安全截断至 MaxTitleChars 以内");

            // 4) 工具 Schema 核对
            Dictionary<string, object> schema = TaskPlanTracker.BuildToolSchema();
            Dictionary<string, object> fn = schema["function"] as Dictionary<string, object>;
            AssertTrue(fn != null && (string)fn["name"] == "update_plan", "Schema 工具名应为 update_plan");
        }

        // 25. DSH Cordis Patch YAML 接入 / 兄弟 profile 同步 / 卸载与规则核对
        private static void TestDshCordisYamlConnectAndUninstall()
        {
            string temp = Path.Combine(Path.GetTempPath(), "loomc_dsh_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(temp);
            UTF8Encoding utf8 = new UTF8Encoding(false);
            try
            {
                string desktop = Path.Combine(temp, ".dsh", "profiles", "desktop", "cordis.patch.yml");
                string headless = Path.Combine(temp, ".dsh", "profiles", "headless", "cordis.patch.yml");
                Directory.CreateDirectory(Path.GetDirectoryName(desktop));
                Directory.CreateDirectory(Path.GetDirectoryName(headless));
                File.WriteAllText(desktop, "# user comment\n- id: mcp-matlab\n  name: \"@deepseek-ai/dsh-mcp-client\"\n  config:\n    serverName: matlab\n", utf8);
                File.WriteAllText(headless, "# empty\n[]\n", utf8);

                List<AgentConfigInfo> scanned = AgentConfigWriter.ScanAgents(temp, Path.Combine(temp, "prefs.json"));
                AgentConfigInfo dsh = null;
                foreach (AgentConfigInfo a in scanned)
                {
                    if (a.Id == "dsh") { dsh = a; break; }
                }
                AssertTrue(dsh != null && dsh.Format == "yaml" && dsh.Installed && !dsh.Connected,
                    "DSH 应被识别为 yaml 格式且初始未接入");

                McpLaunchSpec spec = new McpLaunchSpec();
                spec.Mode = "native";
                spec.Command = @"C:\LoomC\LoomC.exe";
                spec.Args = new string[] { "--mcp" };

                ConfigOpResult r1 = AgentConfigWriter.InstallAgent(desktop, "yaml", spec);
                ConfigOpResult r2 = AgentConfigWriter.InstallAgent(desktop, "yaml", spec);
                AssertTrue(r1.Ok && r2.Ok, "DSH YAML 安装与幂等重装应成功");
                AssertTrue(File.Exists(desktop + ".bak"), "首次修改应创建 .bak");

                string dTxt = File.ReadAllText(desktop, utf8);
                string hTxt = File.ReadAllText(headless, utf8);
                AssertTrue(dTxt.IndexOf("mcp-matlab", StringComparison.Ordinal) >= 0, "应保留已有 mcp-matlab");
                AssertTrue(AgentConfigWriter.IsDshYamlConnected(dTxt), "desktop 应检测到已接入");
                AssertTrue(AgentConfigWriter.IsDshYamlConnected(hTxt), "headless 兄弟 profile 应同步接入");
                AssertTrue(hTxt.IndexOf("\n[]\n", StringComparison.Ordinal) < 0, "写入后不应残留孤立 []");

                ConfigOpResult u = AgentConfigWriter.UninstallAgent(desktop, "yaml");
                AssertTrue(u.Ok && u.Removed, "卸载应成功");
                string dAfter = File.ReadAllText(desktop, utf8);
                string hAfter = File.ReadAllText(headless, utf8);
                AssertTrue(dAfter.IndexOf("mcp-matlab", StringComparison.Ordinal) >= 0, "卸载后仍保留 mcp-matlab");
                AssertTrue(!AgentConfigWriter.IsDshYamlConnected(dAfter), "desktop 应已清除 loomc");
                AssertTrue(!AgentConfigWriter.IsDshYamlConnected(hAfter) && hAfter.IndexOf("[]", StringComparison.Ordinal) >= 0,
                    "headless 卸载清空后应还原有效空数组 []");

                string ruleBody = AgentConfigWriter.BuildAgentRuleBody("balanced", Path.Combine(temp, "prefs.json"));
                AssertTrue(ruleBody.IndexOf("8192", StringComparison.Ordinal) < 0 && ruleBody.IndexOf("edit_file", StringComparison.Ordinal) >= 0,
                    "规则文本应移除 max_tokens=8192 并包含 edit_file");
            }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            }
        }

        // 26. 原生 MCP 深度审计加固：去死参 out_file / local_digest 2048 / 账本契约与失败排除 / context_files UNC Fail-Fast / Antigravity+Gemini 去重
        private static void TestMcpAuditHardeningAndDualTrackParity()
        {
            string temp = Path.Combine(Path.GetTempPath(), "loomc_audit_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(temp);
            UTF8Encoding utf8 = new UTF8Encoding(false);
            try
            {
                // 1) tools/list 无死参 out_file 且 local_digest 默认 max_tokens == 2048
                McpJsonRpcRouter router = new McpJsonRpcRouter();
                Dictionary<string, object> listReq = new Dictionary<string, object>();
                listReq["jsonrpc"] = "2.0";
                listReq["id"] = 1;
                listReq["method"] = "tools/list";
                Dictionary<string, object> listResp = router.HandleMessage(listReq);
                string listJson = McpJson.Serialize(listResp);
                AssertTrue(listJson.IndexOf("\"out_file\"", StringComparison.Ordinal) < 0,
                    "原生 MCP tools/list 不应残留已废弃的 out_file 参数");
                AssertTrue(listJson.IndexOf("2048", StringComparison.Ordinal) >= 0,
                    "原生 MCP local_digest 默认 max_tokens 应为 2048");

                // 2) Fail-Fast 拦截 context_files UNC（即使 backend 不可用也会立即 ACCESS_DENIED）
                Dictionary<string, object> callArgs = new Dictionary<string, object>();
                callArgs["task"] = "audit";
                callArgs["context_files"] = new List<object>(new object[] { @"\\evil-host\share\secret.txt" });
                Dictionary<string, object> callParams = new Dictionary<string, object>();
                callParams["name"] = "dispatch_local_worker";
                callParams["arguments"] = callArgs;
                Dictionary<string, object> callReq = new Dictionary<string, object>();
                callReq["jsonrpc"] = "2.0";
                callReq["id"] = 2;
                callReq["method"] = "tools/call";
                callReq["params"] = callParams;
                Dictionary<string, object> callResp = router.HandleMessage(callReq);
                string callJson = McpJson.Serialize(callResp);
                AssertTrue(callJson.IndexOf("ACCESS_DENIED", StringComparison.Ordinal) >= 0,
                    "原生 MCP 应 Fail-Fast 拒绝 context_files 中的 UNC 路径");

                // 3) SummarizeTokenSavings 与 Python 轨字段一致且排除 failed / verify=fail 工单
                string liveDir = Path.Combine(temp, "live", "jobs");
                Directory.CreateDirectory(liveDir);
                string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(liveDir, "J-ok.json"),
                    "{\"job_id\":\"J-ok\",\"state\":\"done\",\"started_at\":\"" + today + "T10:00:00\",\"metrics\":{\"prompt_tokens\":1000,\"completion_tokens\":500,\"cached_tokens\":200}}", utf8);
                File.WriteAllText(Path.Combine(liveDir, "J-fail.json"),
                    "{\"job_id\":\"J-fail\",\"state\":\"failed\",\"started_at\":\"" + today + "T10:01:00\",\"metrics\":{\"prompt_tokens\":9000,\"completion_tokens\":4000,\"cached_tokens\":500}}", utf8);
                File.WriteAllText(Path.Combine(liveDir, "J-vfail.json"),
                    "{\"job_id\":\"J-vfail\",\"state\":\"done\",\"verify\":{\"result\":\"fail\"},\"started_at\":\"" + today + "T10:02:00\",\"metrics\":{\"prompt_tokens\":8000,\"completion_tokens\":3000,\"cached_tokens\":400}}", utf8);
                Dictionary<string, object> sum = McpBackendClient.SummarizeTokenSavings(liveDir);
                AssertEqual(1, McpJson.GetInt(sum, "total_jobs", -1), "应仅统计 1 个有效工单");
                AssertEqual(1, McpJson.GetInt(sum, "today_jobs", -1), "today_jobs 应为 1");
                AssertEqual(1000, McpJson.GetInt(sum, "saved_input_tokens", -1), "saved_input_tokens 应为 1000");
                AssertEqual(500, McpJson.GetInt(sum, "saved_output_tokens", -1), "saved_output_tokens 应为 500");
                AssertEqual(200, McpJson.GetInt(sum, "cached_kv_tokens", -1), "cached_kv_tokens 应为 200");

                // 4) Antigravity + Gemini CLI 规则去重与卸载互保
                string agCfg = Path.Combine(temp, ".gemini", "config", "mcp_config.json");
                string gemCfg = Path.Combine(temp, ".gemini", "settings.json");
                McpLaunchSpec spec = new McpLaunchSpec();
                spec.Mode = "native";
                spec.Command = @"C:\LoomC\LoomC.exe";
                spec.Args = new string[] { "--mcp" };
                AgentConfigWriter.InstallAgent(agCfg, "json", spec);
                AgentConfigWriter.InstallAgent(gemCfg, "json", spec);
                string pluginRule = Path.Combine(temp, ".gemini", "config", "plugins", "loomc-router", "rules", "AGENTS.md");
                string geminiMd = Path.Combine(temp, ".gemini", "GEMINI.md");

                AgentConfigWriter.InstallAgentRule("antigravity", temp, "balanced", Path.Combine(temp, "prefs.json"));
                AssertTrue(File.Exists(pluginRule), "单独接入 Antigravity 应生成插件规则");
                AgentConfigWriter.InstallAgentRule("gemini-cli", temp, "balanced", Path.Combine(temp, "prefs.json"));
                AssertTrue(File.Exists(geminiMd) && !File.Exists(pluginRule), "同时接入 Gemini CLI 时应去重移除重复插件规则");
                AgentConfigWriter.UninstallAgent(gemCfg, "json");
                AgentConfigWriter.UninstallAgentRule("gemini-cli", temp);
                AssertTrue(!File.Exists(geminiMd) && File.Exists(pluginRule), "卸载 Gemini CLI 后应为仍接入的 Antigravity 自动恢复插件规则");

                // 5) DefaultMaxTokens == 0 + delegate_work_order 含 edit_file + plan/temperature=0/extra_body 真实回环校验
                AssertEqual(0, new McpBackendConfig().DefaultMaxTokens, "McpBackendConfig.DefaultMaxTokens 默认必须为 0（无人工上限）");
                Dictionary<string, object> pGetReq = new Dictionary<string, object>();
                pGetReq["jsonrpc"] = "2.0";
                pGetReq["id"] = 3;
                pGetReq["method"] = "prompts/get";
                Dictionary<string, object> pGetParams = new Dictionary<string, object>();
                pGetParams["name"] = "delegate_work_order";
                pGetParams["arguments"] = new Dictionary<string, object>();
                pGetReq["params"] = pGetParams;
                string pGetJson = McpJson.Serialize(router.HandleMessage(pGetReq));
                AssertTrue(pGetJson.IndexOf("edit_file", StringComparison.Ordinal) >= 0, "delegate_work_order prompt 应包含 edit_file");

                string capturedBody = "";
                System.Net.Sockets.TcpListener listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                listener.Start();
                int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
                System.Threading.Tasks.Task srvTask = System.Threading.Tasks.Task.Run(delegate
                {
                    try
                    {
                        using (System.Net.Sockets.TcpClient cli = listener.AcceptTcpClient())
                        using (System.Net.Sockets.NetworkStream ns = cli.GetStream())
                        {
                            byte[] buf = new byte[65536];
                            int total = 0;
                            string raw = "";
                            int hdrEnd = -1;
                            int contentLen = -1;
                            while (total < buf.Length)
                            {
                                int n = ns.Read(buf, total, buf.Length - total);
                                if (n <= 0) break;
                                total += n;
                                raw = Encoding.UTF8.GetString(buf, 0, total);
                                if (hdrEnd < 0)
                                {
                                    hdrEnd = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                                    if (hdrEnd >= 0)
                                    {
                                        System.Text.RegularExpressions.Match cm = System.Text.RegularExpressions.Regex.Match(raw.Substring(0, hdrEnd), @"Content-Length:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                                        if (cm.Success) int.TryParse(cm.Groups[1].Value, out contentLen);
                                    }
                                }
                                if (hdrEnd >= 0 && contentLen >= 0 && (total - (hdrEnd + 4)) >= contentLen) break;
                            }
                            if (hdrEnd >= 0) capturedBody = raw.Substring(hdrEnd + 4);
                            string sse = "data: {\"choices\":[{\"delta\":{\"content\":\"PLAN OK\\nSTATUS: NEED_INPUT\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5}}\n\ndata: [DONE]\n\n";
                            byte[] sseBytes = Encoding.UTF8.GetBytes(sse);
                            string hdr = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: " + sseBytes.Length + "\r\nConnection: close\r\n\r\n";
                            byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                            ns.Write(hdrBytes, 0, hdrBytes.Length);
                            ns.Write(sseBytes, 0, sseBytes.Length);
                            ns.Flush();
                        }
                    }
                    catch { }
                    finally { try { listener.Stop(); } catch { } }
                });
                McpBackendConfig loopCfg = new McpBackendConfig();
                loopCfg.Id = "loop";
                loopCfg.BaseUrl = "http://127.0.0.1:" + port;
                loopCfg.ModelAlias = "m1";
                loopCfg.DefaultTemperature = 0.7;
                loopCfg.ExtraBody = new Dictionary<string, object>();
                loopCfg.ExtraBody["top_p"] = 0.9;
                McpWorkerResult loopRes = McpBackendClient.RunCompletion(
                    loopCfg, "plan task", null, "test", "proj", "t", "", "", "plan", "none", 0.0, 0, 15, false, liveDir);
                srvTask.Wait(3000);
                AssertEqual(0, loopRes.ReturnCode, "回环 plan 请求应返回 0");
                AssertTrue(capturedBody.IndexOf("PLAN STAGE", StringComparison.Ordinal) >= 0, "stage=plan 应拼接 PLAN STAGE 提示");
                AssertTrue(capturedBody.IndexOf("\"temperature\":0", StringComparison.Ordinal) >= 0, "temperature=0.0 不应被覆盖为 DefaultTemperature");
                AssertTrue(capturedBody.IndexOf("\"top_p\":0.9", StringComparison.Ordinal) >= 0, "extra_body 应透传至请求体");
                AssertTrue(capturedBody.IndexOf("\"max_tokens\"", StringComparison.Ordinal) < 0, "maxTokens=0 时请求体绝不应出现 max_tokens");

                // 6) Codex/Gemini 超时、Windsurf 全局规则与 VS Code servers 根键兼容
                string codexToml = Path.Combine(temp, ".codex", "config.toml");
                AgentConfigWriter.InstallAgent(codexToml, "toml", spec);
                string codexTxt = File.ReadAllText(codexToml, utf8);
                AssertTrue(codexTxt.IndexOf("startup_timeout_sec = 30", StringComparison.Ordinal) >= 0 &&
                    codexTxt.IndexOf("tool_timeout_sec = 300", StringComparison.Ordinal) >= 0,
                    "Codex TOML 应写入 startup_timeout_sec=30 与 tool_timeout_sec=300");

                string gemSettings = Path.Combine(temp, ".gemini", "settings.json");
                AgentConfigWriter.InstallAgent(gemSettings, "json", spec);
                string gemTxt = File.ReadAllText(gemSettings, utf8);
                AssertTrue(gemTxt.IndexOf("\"timeout\": 300000", StringComparison.Ordinal) >= 0,
                    "Gemini CLI settings.json 应写入 timeout=300000");

                string wsRule = Path.Combine(temp, ".codeium", "windsurf", "memories", "global_rules.md");
                ConfigOpResult wrRule = AgentConfigWriter.InstallAgentRule("windsurf", temp, "balanced", Path.Combine(temp, "prefs.json"));
                AssertTrue(wrRule.Ok && File.Exists(wsRule), "Windsurf 应写入 memories/global_rules.md");
                ConfigOpResult wuRule = AgentConfigWriter.UninstallAgentRule("windsurf", temp);
                AssertTrue(wuRule.Ok && wuRule.Removed && !File.Exists(wsRule), "Windsurf 卸载应清理 global_rules.md");

                string vscMcp = Path.Combine(temp, ".vscode", "mcp.json");
                AgentConfigWriter.InstallAgent(vscMcp, "json", spec);
                string vscTxt = File.ReadAllText(vscMcp, utf8);
                AssertTrue(vscTxt.IndexOf("\"servers\"", StringComparison.Ordinal) >= 0 &&
                    vscTxt.IndexOf("\"type\": \"stdio\"", StringComparison.Ordinal) >= 0,
                    "VS Code mcp.json 应写入 servers 根键并带 type=stdio");
                ConfigOpResult vscUn = AgentConfigWriter.UninstallAgent(vscMcp, "json");
                AssertTrue(vscUn.Ok && vscUn.Removed, "VS Code mcp.json 卸载应成功移除 loomc");
            }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            }
        }

        // ------------------------------------------------------------------
        // 27. v1.1.2 深度审计回归：无尾换行末行补丁 / 引号 PATH 防崩 /
        //     跨目录同仓工作区与非 Git 新建子目录 / 账本 fail 回滚 /
        //     stream_options 降级 + x-session-id + GBK context 解码
        // ------------------------------------------------------------------

        private static void TestV112AuditHardeningRegressions()
        {
            string temp = NewTempDir();
            UTF8Encoding utf8 = new UTF8Encoding(false);
            string origPathEnv = Environment.GetEnvironmentVariable("PATH");
            try
            {
                // 1) 无尾换行文件的末行 SEARCH/REPLACE 补丁必须匹配成功
                string noEofOrig = "first = 1\nlast = 2";
                PatchParseResult pNoEof = IncrementalPatchEngine.ParsePatches(
                    "<<<<<<< SEARCH\nlast = 2\n=======\nlast = 99\n>>>>>>> REPLACE", "noeof.py");
                AssertTrue(pNoEof.Ok && pNoEof.Hunks.Count == 1, "无尾换行末行补丁应解析成功");
                PatchApplyResult aNoEof = IncrementalPatchEngine.ApplyHunks(noEofOrig, pNoEof.Hunks);
                AssertTrue(aNoEof.Ok, "无尾换行末行补丁应应用成功: " + aNoEof.Error);
                AssertEqual("first = 1\nlast = 99", aNoEof.PatchedText, "末行应精准替换且不破坏内容");

                // 2) Windows PATH 含双引号不得抛 ArgumentException
                Environment.SetEnvironmentVariable("PATH", "\"C:\\NonExistent Quoted Dir\\\";" + (origPathEnv ?? ""));
                PythonProbeResult quotedProbe = AgentConfigWriter.DetectPython(null, temp, delegate(string e, string a) { return ""; });
                AssertTrue(quotedProbe != null, "含双引号的 PATH 探测不应崩溃");

                // 3) AddCustomAgent 连续 4 次同名去重 + InstallAgent 透传 prefsPath 超时
                string prefsPath = Path.Combine(temp, "console_prefs.json");
                File.WriteAllText(prefsPath, "{\"worker_timeout_sec\":600,\"custom_agents\":[]}", utf8);
                AgentConfigInfo c1 = AgentConfigWriter.AddCustomAgent("My Tool", Path.Combine(temp, "c1.json"), "json", prefsPath);
                AgentConfigInfo c2 = AgentConfigWriter.AddCustomAgent("My Tool", Path.Combine(temp, "c2.json"), "json", prefsPath);
                AgentConfigInfo c3 = AgentConfigWriter.AddCustomAgent("My Tool", Path.Combine(temp, "c3.json"), "json", prefsPath);
                AgentConfigInfo c4 = AgentConfigWriter.AddCustomAgent("My Tool", Path.Combine(temp, "c4.json"), "json", prefsPath);
                AssertEqual("my-tool", c1.Id, "第 1 个自定义 ID");
                AssertEqual("my-tool-2", c2.Id, "第 2 个自定义 ID");
                AssertEqual("my-tool-3", c3.Id, "第 3 个自定义 ID");
                AssertEqual("my-tool-4", c4.Id, "第 4 个自定义 ID（验证 while 去重）");

                McpLaunchSpec spec = new McpLaunchSpec();
                spec.Mode = "native";
                spec.Command = @"C:\Tools\LoomC.exe";
                spec.Args = new string[] { "--mcp" };
                string codexCfg = Path.Combine(temp, ".codex", "config.toml");
                AgentConfigWriter.InstallAgent(codexCfg, "toml", spec, prefsPath);
                AssertTrue(File.ReadAllText(codexCfg, utf8).IndexOf("tool_timeout_sec = 600", StringComparison.Ordinal) >= 0,
                    "InstallAgent 应按 prefsPath 写入 tool_timeout_sec=600");

                // 4) 同仓跨目录 verify_cwd=tests + write_to_file=src/a.py 应提升至共享 .git 根；非 Git 新建嵌套子目录应放行
                string repoDir = Path.Combine(temp, "repo");
                Directory.CreateDirectory(Path.Combine(repoDir, ".git"));
                string repoSrc = Path.Combine(repoDir, "src");
                string repoTests = Path.Combine(repoDir, "tests");
                Directory.CreateDirectory(repoSrc);
                Directory.CreateDirectory(repoTests);
                string targetInSrc = Path.Combine(repoSrc, "a.py");
                string wsShared = WorkspacePathGuard.InferJobWorkspaceRoot(repoTests, targetInSrc, null);
                PathGuardResult sharedRes = WorkspacePathGuard.ValidatePath(wsShared, targetInSrc, true);
                AssertTrue(sharedRes.Allowed, "同仓跨目录写入应放行: " + sharedRes.Reason);

                string outsideTarget = Path.Combine(temp, "outside.py");
                string wsOut = WorkspacePathGuard.InferJobWorkspaceRoot(repoTests, outsideTarget, null);
                PathGuardResult outRes = WorkspacePathGuard.ValidatePath(wsOut, outsideTarget, true);
                AssertTrue(!outRes.Allowed, "仓外路径仍应被拦截");

                string nonGitNewFile = Path.Combine(temp, "plain_proj", "nested", "deep", "new.txt");
                string wsNew = WorkspacePathGuard.InferJobWorkspaceRoot("", nonGitNewFile, null);
                PathGuardResult newRes = WorkspacePathGuard.ValidatePath(wsNew, nonGitNewFile, true);
                AssertTrue(newRes.Allowed, "非 Git 目录新建不存在的嵌套子目录文件应放行: " + newRes.Reason);

                // 5) RecordVerify("fail") 必须从已记账的 savings_ledger.json 撤回扣减
                string dataDir = Path.Combine(temp, "ledger_data");
                string liveDir = Path.Combine(dataDir, "live", "jobs");
                Directory.CreateDirectory(liveDir);
                string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(liveDir, "J-rev-1.json"),
                    "{\"job_id\":\"J-rev-1\",\"state\":\"done\",\"started_at\":\"" + today + "T10:00:00\",\"metrics\":{\"prompt_tokens\":1000,\"completion_tokens\":500,\"cached_tokens\":200}}",
                    utf8);
                File.WriteAllText(Path.Combine(dataDir, "savings_ledger.json"),
                    "{\"version\":1,\"recorded_job_ids\":[\"J-rev-1\"],\"days\":{\"" + today + "\":{\"jobs\":1,\"input_tokens\":1000,\"output_tokens\":500,\"cached_tokens\":200}}}",
                    utf8);
                McpBackendClient.RecordVerify(liveDir, "J-rev-1", "fail", "bad output");
                Dictionary<string, object> sumAfterFail = McpBackendClient.SummarizeTokenSavings(liveDir);
                AssertEqual(0, McpJson.GetInt(sumAfterFail, "total_jobs", -1), "verify=fail 后账本应扣回工单数");
                AssertEqual(0, McpJson.GetInt(sumAfterFail, "saved_output_tokens", -1), "verify=fail 后账本应扣回输出 token");

                // 6) RunCompletion：stream_options 400 降级重试 + x-session-id 透传 + GBK context 无乱码
                string gbkPath = Path.Combine(temp, "gbk_ctx.txt");
                File.WriteAllBytes(gbkPath, Encoding.GetEncoding(936).GetBytes("你好GBK上下文"));
                int reqCount = 0;
                string secondReqHeaders = "";
                string secondReqBody = "";
                TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                System.Threading.Tasks.Task srvTask = System.Threading.Tasks.Task.Run(delegate
                {
                    try
                    {
                        for (int turn = 0; turn < 2; turn++)
                        {
                            using (TcpClient cli = listener.AcceptTcpClient())
                            using (NetworkStream ns = cli.GetStream())
                            {
                                byte[] buf = new byte[65536];
                                int total = 0;
                                string raw = "";
                                int hdrEnd = -1;
                                int contentLen = -1;
                                while (total < buf.Length)
                                {
                                    int n = ns.Read(buf, total, buf.Length - total);
                                    if (n <= 0) break;
                                    total += n;
                                    raw = Encoding.UTF8.GetString(buf, 0, total);
                                    if (hdrEnd < 0)
                                    {
                                        hdrEnd = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                                        if (hdrEnd >= 0)
                                        {
                                            System.Text.RegularExpressions.Match cm = System.Text.RegularExpressions.Regex.Match(
                                                raw.Substring(0, hdrEnd), @"Content-Length:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                                            if (cm.Success) int.TryParse(cm.Groups[1].Value, out contentLen);
                                        }
                                    }
                                    if (hdrEnd >= 0 && contentLen >= 0 && (total - (hdrEnd + 4)) >= contentLen) break;
                                }
                                reqCount++;
                                if (turn == 0)
                                {
                                    string errBody = "{\"error\":\"unknown field stream_options\"}";
                                    byte[] errBytes = Encoding.UTF8.GetBytes(errBody);
                                    string hdr400 = "HTTP/1.1 400 Bad Request\r\nContent-Type: application/json\r\nContent-Length: " + errBytes.Length + "\r\nConnection: close\r\n\r\n";
                                    byte[] h4 = Encoding.ASCII.GetBytes(hdr400);
                                    ns.Write(h4, 0, h4.Length);
                                    ns.Write(errBytes, 0, errBytes.Length);
                                    ns.Flush();
                                }
                                else
                                {
                                    if (hdrEnd >= 0)
                                    {
                                        secondReqHeaders = raw.Substring(0, hdrEnd);
                                        secondReqBody = raw.Substring(hdrEnd + 4);
                                    }
                                    string sse = "data: {\"choices\":[{\"delta\":{\"content\":\"FALLBACK OK\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":12,\"completion_tokens\":3}}\n\ndata: [DONE]\n\n";
                                    byte[] sseBytes = Encoding.UTF8.GetBytes(sse);
                                    string hdr200 = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: " + sseBytes.Length + "\r\nConnection: close\r\n\r\n";
                                    byte[] h2 = Encoding.ASCII.GetBytes(hdr200);
                                    ns.Write(h2, 0, h2.Length);
                                    ns.Write(sseBytes, 0, sseBytes.Length);
                                    ns.Flush();
                                }
                            }
                        }
                    }
                    catch { }
                    finally { try { listener.Stop(); } catch { } }
                });
                McpBackendConfig fbCfg = new McpBackendConfig();
                fbCfg.Id = "fb";
                fbCfg.BaseUrl = "http://127.0.0.1:" + port;
                fbCfg.ModelAlias = "m1";
                McpWorkerResult fbRes = McpBackendClient.RunCompletion(
                    fbCfg, "check", new string[] { gbkPath }, "test", "proj", "t",
                    "sess-42", "", "execute", "none", 0.1, 0, 15, false, liveDir, "sess-42");
                srvTask.Wait(4000);
                AssertEqual(0, fbRes.ReturnCode, "stream_options 400 降级重试后应成功: " + fbRes.Error);
                AssertEqual(2, reqCount, "应发生 1 次降级重试（共 2 次请求）");
                AssertTrue(secondReqHeaders.IndexOf("x-session-id: sess-42", StringComparison.OrdinalIgnoreCase) >= 0,
                    "应透传 x-session-id 请求头");
                AssertTrue(secondReqBody.IndexOf("stream_options", StringComparison.Ordinal) < 0,
                    "重试请求体不应再包含 stream_options");
                AssertTrue(secondReqBody.IndexOf("你好GBK上下文", StringComparison.Ordinal) >= 0 ||
                    secondReqBody.IndexOf("\\u4f60\\u597dGBK", StringComparison.OrdinalIgnoreCase) >= 0,
                    "GBK context 文件应正确解码无乱码");
            }
            finally
            {
                Environment.SetEnvironmentVariable("PATH", origPathEnv);
                DeleteTemp(temp);
            }
        }
        private static void TestV113FullAuditRegressions()
        {
            string temp = NewTempDir();
            try
            {
                // 1) WorkspaceCommandWhitelist: ^, %, !, --upload-pack=, --exec=
                AssertEqual(WorkspaceCommandTier.None, WorkspaceCommandWhitelist.Classify("git diff ^--output=x").Tier, "caret bypass must be blocked");
                AssertEqual(WorkspaceCommandTier.None, WorkspaceCommandWhitelist.Classify("git log %TEMP%").Tier, "percent env var bypass must be blocked");
                AssertEqual(WorkspaceCommandTier.None, WorkspaceCommandWhitelist.Classify("dotnet test !foo").Tier, "delayed expansion ! must be blocked");
                AssertEqual(WorkspaceCommandTier.None, WorkspaceCommandWhitelist.Classify("git diff --upload-pack=calc").Tier, "--upload-pack= must be blocked");
                AssertEqual(WorkspaceCommandTier.None, WorkspaceCommandWhitelist.Classify("git log --exec=calc").Tier, "--exec= must be blocked");

                // 2) WorkspaceRulesLoader: truncated AGENTS.md must still populate LoadedFiles & BuildSystemPromptBlock
                string rulesWs = Path.Combine(temp, "rules_ws");
                Directory.CreateDirectory(rulesWs);
                string agentsPath = Path.Combine(rulesWs, "AGENTS.md");
                StringBuilder bigSb = new StringBuilder();
                for (int i = 0; i < 600; i++) bigSb.Append("Rule line number ").Append(i).Append(" keep strict checks.\n");
                File.WriteAllText(agentsPath, bigSb.ToString(), new UTF8Encoding(false));
                WorkspaceRulesSnapshot snap = WorkspaceRulesLoader.Load(rulesWs, 200, 1024 * 1024);
                AssertTrue(snap.LoadedFiles.Count > 0, "truncated AGENTS.md must still record LoadedFiles");
                AssertTrue(snap.BuildSystemPromptBlock().Length > 0, "truncated AGENTS.md must produce non-empty system prompt block");

                // 2b) WorkspaceRulesCache invalidation on file update
                WorkspaceRulesCache cache = new WorkspaceRulesCache();
                string smallAgents = Path.Combine(temp, "cache_ws");
                Directory.CreateDirectory(smallAgents);
                string caPath = Path.Combine(smallAgents, "AGENTS.md");
                File.WriteAllText(caPath, "VERSION_ONE_RULE", new UTF8Encoding(false));
                WorkspaceRulesSnapshot s1 = cache.GetOrReload(smallAgents);
                AssertTrue(s1.BuildSystemPromptBlock().Contains("VERSION_ONE_RULE"), "initial rule should be loaded");
                File.WriteAllText(caPath, "VERSION_TWO_RULE_LONGER", new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(caPath, DateTime.UtcNow.AddSeconds(5));
                WorkspaceRulesSnapshot s2 = cache.GetOrReload(smallAgents);
                AssertTrue(s2.BuildSystemPromptBlock().Contains("VERSION_TWO_RULE_LONGER"), "cache must reload when AGENTS.md changes");

                // 3) IncrementalPatchEngine: nested SEARCH / unexpected separator in REPLACE + cross-dir basename mismatch
                string nested = "<<<<<<< SEARCH\nold\n=======\nnew\n<<<<<<< SEARCH\nother\n=======\nx\n>>>>>>> REPLACE\n";
                PatchParseResult prNested = IncrementalPatchEngine.ParsePatches(nested, "src/a/foo.cs");
                AssertTrue(!prNested.Ok && prNested.Truncated, "nested SEARCH inside REPLACE must be rejected");
                string unexpSep = "<<<<<<< SEARCH\nold\n=======\nnew\n=======\nx\n>>>>>>> REPLACE\n";
                PatchParseResult prSep = IncrementalPatchEngine.ParsePatches(unexpSep, "src/a/foo.cs");
                AssertTrue(!prSep.Ok && prSep.Truncated, "unexpected separator inside REPLACE must be rejected");
                string mismatchJson = "{\"edits\":[{\"file_path\":\"src/b/foo.cs\",\"search\":\"a\",\"replace\":\"b\"}]}";
                PatchParseResult prMis = IncrementalPatchEngine.ParsePatches(mismatchJson, "src/a/foo.cs");
                AssertTrue(!prMis.Ok, "cross-directory basename mismatch must be rejected");

                // 4) WebSearchEngine: invalid searxngBaseUrl ignored & caller cancel rethrows without tripping circuit
                int calls = 0;
                List<string> seenUrls = new List<string>();
                WebSearchEngine wse = new WebSearchEngine(
                    delegate(string u, int t, CancellationToken ct)
                    {
                        calls++;
                        seenUrls.Add(u);
                        if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                        SearchHttpResponse r = new SearchHttpResponse();
                        r.StatusCode = 200;
                        r.Body = "<html><body>ok</body></html>";
                        return System.Threading.Tasks.Task.FromResult(r);
                    },
                    delegate { return new DateTime(2027, 1, 3, 0, 0, 0, DateTimeKind.Utc); },
                    2000, 5000, 1, 300, 180);
                wse.SearchAsync("test", 3, "http://", CancellationToken.None).GetAwaiter().GetResult();
                wse.SearchAsync("test2", 3, "ftp://example.com", CancellationToken.None).GetAwaiter().GetResult();
                foreach (string u in seenUrls)
                {
                    AssertTrue(!u.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase), "ftp searxng URL must be ignored");
                    AssertTrue(!string.Equals(u, "http://", StringComparison.OrdinalIgnoreCase), "malformed http:// URL must be ignored");
                }
                CancellationTokenSource cts = new CancellationTokenSource();
                cts.Cancel();
                bool threwCancel = false;
                try
                {
                    wse.SearchAsync("cancelled_q", 3, "", cts.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    threwCancel = true;
                }
                AssertTrue(threwCancel, "caller CancellationToken must rethrow OperationCanceledException");

                // 5) FileCheckpointStore: TryRevert blocks external BackupPath outside allowedCheckpointRoot
                string ws = Path.Combine(temp, "cp_ws");
                string cpRoot = Path.Combine(temp, "cp_root");
                Directory.CreateDirectory(ws);
                Directory.CreateDirectory(cpRoot);
                string extBak = Path.Combine(temp, "outside_secret.txt");
                File.WriteAllText(extBak, "SECRET", new UTF8Encoding(false));
                string target = Path.Combine(ws, "target.txt");
                File.WriteAllText(target, "SAFE", new UTF8Encoding(false));
                FileCheckpointRecord evilRec = new FileCheckpointRecord();
                evilRec.FilePath = target;
                evilRec.ExistedBefore = true;
                evilRec.BackupPath = extBak;
                evilRec.HashAfter = FileCheckpointStore.ComputeFileSha256(target);
                evilRec.WorkspaceRoot = ws;
                RevertResult rvExt = FileCheckpointStore.TryRevert(evilRec, true, ws, true, cpRoot);
                AssertEqual(RevertStatus.AccessDenied, rvExt.Status, "external BackupPath must be denied");
                AssertEqual("SAFE", File.ReadAllText(target, Encoding.UTF8), "target must remain untouched");

                // 6) AgentConfigWriter.ScanAgents: missing optional keys in custom_agents must not throw
                string fakeHome = Path.Combine(temp, "fake_home");
                Directory.CreateDirectory(fakeHome);
                string prefsFile = Path.Combine(temp, "console_prefs.json");
                File.WriteAllText(prefsFile, "{\"custom_agents\":[{\"id\":\"custom-min\",\"config_path\":\"" +
                    Path.Combine(fakeHome, "min.json").Replace("\\", "\\\\") + "\"}]}", new UTF8Encoding(false));
                List<AgentConfigInfo> scanned = AgentConfigWriter.ScanAgents(fakeHome, prefsFile);
                bool foundCustom = false;
                foreach (AgentConfigInfo aci in scanned)
                {
                    if (aci.Id == "custom-min") foundCustom = true;
                }
                AssertTrue(foundCustom, "custom_agents entry with missing optional keys should load cleanly");
            }
            finally
            {
                DeleteTemp(temp);
            }
        }
    }
}
