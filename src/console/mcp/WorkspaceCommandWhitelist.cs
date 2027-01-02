// ---------------------------------------------------------------------------
// LoomC.WorkspaceCommandWhitelist
// 严格工作区命令分类白名单（Fail-Closed / 默认拒绝）
// 目标框架：.NET Framework 4.x（csc.exe 零错误编译）
// 语言版本：C# 5.0（禁止 $""、?.、nameof、表达式体成员、值元组、out var）
// 依赖：仅 mscorlib / System.Core 标准库，零第三方 DLL
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Text;

namespace LoomC
{
    /// <summary>命令风险档位。</summary>
    public enum WorkspaceCommandTier
    {
        /// <summary>未命中白名单，默认拒绝。</summary>
        None,
        /// <summary>只读信息类命令（只读 git）。</summary>
        ReadOnlyInfo,
        /// <summary>本地测试类命令。</summary>
        LocalTest
    }

    /// <summary>分类结果。</summary>
    public sealed class CommandWhitelistResult
    {
        /// <summary>命中的档位。</summary>
        public WorkspaceCommandTier Tier;

        /// <summary>命中标签："只读 git 命令" / "本地测试命令" / ""。</summary>
        public string Label;

        /// <summary>未命中时的明确拒绝原因（命中时为 ""）。</summary>
        public string RejectReason;
    }

    /// <summary>工作区命令白名单分类器（纯静态、无状态、默认拒绝）。</summary>
    public static class WorkspaceCommandWhitelist
    {
        private const string LabelReadOnlyGit = "只读 git 命令";
        private const string LabelLocalTest = "本地测试命令";

        // ---- 阶段 1：shell 元字符 / 连接符 / 管道 / 重定向 / 替换 ----
        private static readonly string[] ForbiddenShellSequences = new string[]
        {
            "\r",
            "\n",
            "\0",
            ";",
            "|",
            "&",
            ">",
            "<",
            "`",
            "$(",
            "${",
            "@(",
            "@{",
            "$",
            "^",
            "%",
            "!"
        };

        // ---- 档位 1：只读 git ----
        private static readonly string[] GitReadOnlySubcommands = new string[]
        {
            "status",
            "diff",
            "log",
            "show",
            "rev-parse",
            "describe",
            "branch"
        };

        // 任何子命令下都禁止的全局/危险选项（含 -c/--config 等可注入执行的内容）
        private static readonly string[] GitForbiddenOptions = new string[]
        {
            "-c",
            "--config",
            "--ext-diff",
            "--textconv",
            "--output",
            "--exec",
            "--exec-path",
            "--upload-pack",
            "--no-index",
            "--paginate",
            "--pager",
            "--work-tree",
            "--git-dir"
        };

        // git branch 仅允许的只读查询参数（其余一律拒绝，含裸位置参数）
        private static readonly string[] GitBranchReadOnlyOptions = new string[]
        {
            "-a",
            "--all",
            "-r",
            "--remotes",
            "-v",
            "-vv",
            "--list",
            "--show-current",
            "--merged",
            "--no-merged"
        };

        // ---- 档位 2：本地测试 ----
        private static readonly string[] UnittestSafeOptions = new string[]
        {
            "discover",
            "-s",
            "-p",
            "-t",
            "-v",
            "--verbose",
            "-q",
            "--quiet",
            "-f",
            "--failfast",
            "-b",
            "--buffer",
            "-k",
            "--locals"
        };

        private static readonly string[] DotnetTestForbiddenOptions = new string[]
        {
            "--property",
            "/property:",
            "--logger",
            "-l",
            "--test-adapter-path",
            "--settings",
            "-s",
            "--run-settings",
            "--blame",
            "--collect",
            "--output",
            "-o",
            "--results-directory",
            "-r",
            "--"
        };

        private static readonly string[] DotnetTestSafeOptions = new string[]
        {
            "--no-build",
            "--no-restore",
            "--nologo",
            "-v",
            "--verbosity",
            "--filter",
            "-c",
            "--configuration",
            "--list-tests"
        };

        /// <summary>
        /// 对命令进行严格分类。任何不确定情形一律返回 <see cref="WorkspaceCommandTier.None"/>。
        /// </summary>
        public static CommandWhitelistResult Classify(string command)
        {
            // ---- 阶段 1：空命令与 shell 元字符 ----
            if (string.IsNullOrWhiteSpace(command))
            {
                return Reject("命令为空或仅包含空白字符");
            }

            string metachar = FindForbiddenShellSequence(command);
            if (metachar != null)
            {
                return Reject("命令包含 shell 元字符/连接符/重定向/变量展开，禁止放行：" + DescribeSequence(metachar));
            }

            // ---- 阶段 2：严格引号分词 ----
            List<string> tokens = TokenizeStrict(command);
            if (tokens == null)
            {
                return Reject("引号未闭合或分词失败");
            }
            if (tokens.Count == 0)
            {
                return Reject("分词结果为空");
            }

            string executable = NormalizeExecutable(tokens[0]);
            if (executable.IndexOf('\\') >= 0 || executable.IndexOf('/') >= 0)
            {
                return Reject("可执行文件名不得包含路径分隔符：" + tokens[0]);
            }
            if (executable.Length == 0)
            {
                return Reject("可执行文件名为空");
            }

            // ---- 阶段 3：两档白名单精确匹配 ----
            if (string.Equals(executable, "git", StringComparison.Ordinal))
            {
                return ClassifyGit(tokens);
            }
            if (string.Equals(executable, "py", StringComparison.Ordinal)
                || string.Equals(executable, "python", StringComparison.Ordinal))
            {
                return ClassifyPythonTest(tokens, executable);
            }
            if (string.Equals(executable, "dotnet", StringComparison.Ordinal))
            {
                return ClassifyDotnetTest(tokens);
            }

            return Reject("命令不在白名单内：" + executable);
        }

        // -------------------------------------------------------------------
        // 档位 1：只读 git
        // -------------------------------------------------------------------
        private static CommandWhitelistResult ClassifyGit(List<string> tokens)
        {
            if (tokens.Count < 2)
            {
                return Reject("git 命令缺少子命令");
            }

            string sub = tokens[1];
            if (!ContainsOrdinal(GitReadOnlySubcommands, sub))
            {
                return Reject("git 子命令不在只读白名单内（且不允许 -c/--git-dir 等全局选项前置）：" + sub);
            }

            for (int i = 2; i < tokens.Count; i++)
            {
                string arg = tokens[i];
                if (arg.Length == 0)
                {
                    return Reject("git 命令存在空参数");
                }

                if (IsForbiddenGitOption(arg))
                {
                    return Reject("git 参数被禁止（可能触发写操作、外部命令或输出重定向）：" + arg);
                }

                if (string.Equals(sub, "branch", StringComparison.Ordinal))
                {
                    if (!ContainsOrdinal(GitBranchReadOnlyOptions, arg))
                    {
                        return Reject("git branch 仅允许只读查询参数，禁止任何写参数或裸位置参数：" + arg);
                    }
                }
                else
                {
                    if (!IsSafeGitArgument(arg))
                    {
                        return Reject("git 参数包含越界路径或非法盘符冒号：" + arg);
                    }
                }
            }

            return Accept(WorkspaceCommandTier.ReadOnlyInfo, LabelReadOnlyGit);
        }

        private static bool IsForbiddenGitOption(string arg)
        {
            if (ContainsOrdinal(GitForbiddenOptions, arg))
            {
                return true;
            }
            if (arg.StartsWith("--output=", StringComparison.Ordinal))
            {
                return true;
            }
            if (arg.StartsWith("-o", StringComparison.Ordinal))
            {
                return true;
            }
            if (arg.StartsWith("--config", StringComparison.Ordinal)
                || arg.StartsWith("--git-dir", StringComparison.Ordinal)
                || arg.StartsWith("--work-tree", StringComparison.Ordinal)
                || arg.StartsWith("--exec-path", StringComparison.Ordinal)
                || arg.StartsWith("--upload-pack=", StringComparison.OrdinalIgnoreCase)
                || arg.StartsWith("--exec=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static bool IsSafeGitArgument(string arg)
        {
            // 越界逃逸：.. 后跟路径分隔符，或裸 ..
            if (string.Equals(arg, "..", StringComparison.Ordinal))
            {
                return false;
            }
            if (arg.IndexOf("../", StringComparison.Ordinal) >= 0
                || arg.IndexOf("..\\", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            int colon = arg.IndexOf(':');
            if (colon >= 0)
            {
                if (arg.StartsWith("--format=", StringComparison.Ordinal)
                    || arg.StartsWith("--pretty=", StringComparison.Ordinal))
                {
                    return true;
                }

                string prefix = arg.Substring(0, colon);
                if (!IsRevisionLikeToken(prefix))
                {
                    return false;
                }
            }

            return true;
        }

        // 形如 HEAD~1:file / v1.0:file 的修订号前缀；拒绝单字母盘符与路径式前缀
        private static bool IsRevisionLikeToken(string prefix)
        {
            if (prefix.Length < 2)
            {
                return false;
            }
            if (prefix.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            for (int i = 0; i < prefix.Length; i++)
            {
                char c = prefix[i];
                bool ok = (c >= 'a' && c <= 'z')
                    || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9')
                    || c == '_' || c == '~' || c == '^' || c == '.' || c == '-';
                if (!ok)
                {
                    return false;
                }
            }
            return true;
        }

        // -------------------------------------------------------------------
        // 档位 2：本地测试（unittest / dotnet test）
        // -------------------------------------------------------------------
        private static CommandWhitelistResult ClassifyPythonTest(List<string> tokens, string executable)
        {
            int startIndex;

            if (string.Equals(executable, "py", StringComparison.Ordinal))
            {
                if (tokens.Count < 4)
                {
                    return Reject("仅允许精确形式：py -3 -m unittest ...");
                }
                if (!string.Equals(tokens[1], "-3", StringComparison.Ordinal)
                    || !string.Equals(tokens[2], "-m", StringComparison.Ordinal)
                    || !string.Equals(tokens[3], "unittest", StringComparison.Ordinal))
                {
                    return Reject("仅允许精确形式：py -3 -m unittest ...");
                }
                startIndex = 4;
            }
            else
            {
                if (tokens.Count < 3)
                {
                    return Reject("仅允许精确形式：python -m unittest ...");
                }
                if (!string.Equals(tokens[1], "-m", StringComparison.Ordinal)
                    || !string.Equals(tokens[2], "unittest", StringComparison.Ordinal))
                {
                    return Reject("仅允许精确形式：python -m unittest ...");
                }
                startIndex = 3;
            }

            for (int i = startIndex; i < tokens.Count; i++)
            {
                string arg = tokens[i];
                if (arg.Length == 0)
                {
                    return Reject("unittest 命令存在空参数");
                }
                if (string.Equals(arg, "-c", StringComparison.Ordinal))
                {
                    return Reject("严禁 unittest -c（内联代码执行）");
                }
                if (string.Equals(arg, "-m", StringComparison.Ordinal))
                {
                    return Reject("严禁额外的 -m <module>（仅允许 unittest 模块）");
                }
                if (ContainsOrdinal(UnittestSafeOptions, arg))
                {
                    continue;
                }
                if (arg.StartsWith("-", StringComparison.Ordinal))
                {
                    return Reject("unittest 参数不被允许：" + arg);
                }
                if (!IsSafeRelativePathToken(arg))
                {
                    return Reject("测试路径/模块名不安全（禁止 .. 、绝对路径、盘符或反斜杠）：" + arg);
                }
            }

            return Accept(WorkspaceCommandTier.LocalTest, LabelLocalTest);
        }

        private static CommandWhitelistResult ClassifyDotnetTest(List<string> tokens)
        {
            if (tokens.Count < 2 || !string.Equals(tokens[1], "test", StringComparison.Ordinal))
            {
                return Reject("仅允许精确形式：dotnet test ...");
            }

            for (int i = 2; i < tokens.Count; i++)
            {
                string arg = tokens[i];
                if (arg.Length == 0)
                {
                    return Reject("dotnet test 命令存在空参数");
                }

                if (arg.StartsWith("/p:", StringComparison.Ordinal)
                    || arg.StartsWith("-p:", StringComparison.Ordinal)
                    || arg.StartsWith("/property:", StringComparison.Ordinal)
                    || arg.StartsWith("-property:", StringComparison.Ordinal))
                {
                    return Reject("禁止 MSBuild 属性注入：" + arg);
                }
                if (ContainsOrdinal(DotnetTestForbiddenOptions, arg))
                {
                    return Reject("dotnet test 参数被禁止（自定义执行器/输出/收集器注入）：" + arg);
                }
                if (ContainsOrdinal(DotnetTestSafeOptions, arg))
                {
                    continue;
                }
                if (arg.StartsWith("-", StringComparison.Ordinal))
                {
                    return Reject("dotnet test 参数不被允许：" + arg);
                }
                if (!IsSafeRelativePathToken(arg))
                {
                    return Reject("项目/解决方案路径不安全（禁止 .. 、绝对路径、盘符或反斜杠）：" + arg);
                }
            }

            return Accept(WorkspaceCommandTier.LocalTest, LabelLocalTest);
        }

        // -------------------------------------------------------------------
        // 阶段 2：严格分词器
        // -------------------------------------------------------------------
        /// <summary>
        /// 严格分词：支持单引号与双引号；未闭合引号返回 null（调用方拒绝）。
        /// </summary>
        private static List<string> TokenizeStrict(string command)
        {
            List<string> tokens = new List<string>();
            StringBuilder current = new StringBuilder();
            bool hasToken = false;
            char quote = '\0';

            for (int i = 0; i < command.Length; i++)
            {
                char c = command[i];

                if (quote != '\0')
                {
                    if (c == quote)
                    {
                        quote = '\0';
                    }
                    else
                    {
                        current.Append(c);
                    }
                    continue;
                }

                if (c == ' ' || c == '\t')
                {
                    if (hasToken)
                    {
                        tokens.Add(current.ToString());
                        current.Length = 0;
                        hasToken = false;
                    }
                    continue;
                }

                if (c == '\'' || c == '"')
                {
                    quote = c;
                    hasToken = true;
                    continue;
                }

                current.Append(c);
                hasToken = true;
            }

            if (quote != '\0')
            {
                return null;
            }
            if (hasToken)
            {
                tokens.Add(current.ToString());
            }
            return tokens;
        }

        /// <summary>可执行名规范化：小写 + 精确去除一次 .exe 后缀。</summary>
        private static string NormalizeExecutable(string token)
        {
            if (token == null)
            {
                return string.Empty;
            }

            string value = token.ToLowerInvariant();
            if (value.EndsWith(".exe", StringComparison.Ordinal))
            {
                value = value.Substring(0, value.Length - 4);
            }
            return value;
        }

        // -------------------------------------------------------------------
        // 辅助
        // -------------------------------------------------------------------
        private static string FindForbiddenShellSequence(string command)
        {
            for (int i = 0; i < ForbiddenShellSequences.Length; i++)
            {
                if (command.IndexOf(ForbiddenShellSequences[i], StringComparison.Ordinal) >= 0)
                {
                    return ForbiddenShellSequences[i];
                }
            }
            return null;
        }

        private static string DescribeSequence(string sequence)
        {
            if (sequence == "\r" || sequence == "\n")
            {
                return "换行符";
            }
            if (sequence == "\0")
            {
                return "空字符";
            }
            if (sequence == "$")
            {
                return "变量/子表达式展开 $";
            }
            if (sequence == "`")
            {
                return "反引号命令替换";
            }
            return "'" + sequence + "'";
        }

        private static bool ContainsOrdinal(string[] values, string value)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (string.Equals(values[i], value, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>安全相对路径/模块名：禁止 ..、盘符冒号、反斜杠、绝对路径与前导 '-'。</summary>
        private static bool IsSafeRelativePathToken(string token)
        {
            if (token.Length == 0)
            {
                return false;
            }
            if (token.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return false;
            }
            if (token.IndexOf(':') >= 0)
            {
                return false;
            }
            if (token.IndexOf('\\') >= 0)
            {
                return false;
            }
            if (token[0] == '/' || token[0] == '-')
            {
                return false;
            }
            return true;
        }

        private static CommandWhitelistResult Accept(WorkspaceCommandTier tier, string label)
        {
            CommandWhitelistResult result = new CommandWhitelistResult();
            result.Tier = tier;
            result.Label = label;
            result.RejectReason = string.Empty;
            return result;
        }

        private static CommandWhitelistResult Reject(string reason)
        {
            CommandWhitelistResult result = new CommandWhitelistResult();
            result.Tier = WorkspaceCommandTier.None;
            result.Label = string.Empty;
            result.RejectReason = reason;
            return result;
        }
    }
}