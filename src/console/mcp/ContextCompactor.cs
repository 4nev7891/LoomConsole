using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LoomC
{
    public sealed class ContextWatermarkInfo
    {
        public int UsedTokens;
        public int MaxTokens;
        public bool IsEstimated;
        public double Ratio;
        public bool IsHighWatermark;
        public bool IsCriticalWatermark;
        public string DisplayText;
    }

    public sealed class CompactMessageItem
    {
        public string Role;
        public string Content;
        public bool HasToolCalls;
        public string ToolCallId;
        public int LastPromptTokens;
        public int LastCompletionTokens;
    }

    public sealed class CompactPlanResult
    {
        public bool CanCompact;
        public string Reason;
        public int CompressStartIndex;
        public int CompressEndIndex;
        public int CompressedMessageCount;
        public string TranscriptToSummarize;
    }

    public static class ContextCompactor
    {
        public const int DefaultContextWindow = 131072;

        public static int EstimateTokens(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            int cjk = 0;
            int other = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (IsCjkOrFullWidth(c))
                {
                    cjk++;
                }
                else
                {
                    other++;
                }
            }
            double est = Math.Ceiling(cjk * 1.3 + other / 3.8);
            if (est < 1.0)
            {
                est = 1.0;
            }
            return (int)est;
        }

        private static bool IsCjkOrFullWidth(char c)
        {
            if (c >= 0x3000 && c <= 0x303F) return true;
            if (c >= 0x3040 && c <= 0x30FF) return true;
            if (c >= 0x3400 && c <= 0x4DBF) return true;
            if (c >= 0x4E00 && c <= 0x9FFF) return true;
            if (c >= 0xAC00 && c <= 0xD7AF) return true;
            if (c >= 0xF900 && c <= 0xFAFF) return true;
            if (c >= 0xFF00 && c <= 0xFFEF) return true;
            return false;
        }

        public static string FormatTokensShort(int tokens)
        {
            if (tokens <= 0)
            {
                return "0";
            }
            if (tokens < 1000)
            {
                return tokens.ToString(CultureInfo.InvariantCulture);
            }
            if (tokens < 10000)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0}k", tokens / 1000.0);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}k", (int)Math.Round(tokens / 1000.0));
        }

        public static ContextWatermarkInfo ComputeWatermark(List<CompactMessageItem> messages, int extraSystemChars, int maxContextTokens)
        {
            int maxTokens = maxContextTokens > 0 ? maxContextTokens : DefaultContextWindow;
            int used = 0;
            bool estimated = true;

            if (messages != null && messages.Count > 0)
            {
                CompactMessageItem last = messages[messages.Count - 1];
                if (last != null && last.Role == "assistant" && last.LastPromptTokens > 0)
                {
                    int completion = last.LastCompletionTokens > 0
                        ? last.LastCompletionTokens
                        : EstimateTokens(last.Content);
                    used = last.LastPromptTokens + completion;
                    estimated = false;
                }
                else
                {
                    int baseline = -1;
                    int baselineIdx = -1;
                    for (int i = messages.Count - 1; i >= 0; i--)
                    {
                        CompactMessageItem m = messages[i];
                        if (m != null && m.Role == "assistant" && m.LastPromptTokens > 0)
                        {
                            int completion = m.LastCompletionTokens > 0
                                ? m.LastCompletionTokens
                                : EstimateTokens(m.Content);
                            baseline = m.LastPromptTokens + completion;
                            baselineIdx = i;
                            break;
                        }
                    }
                    if (baseline >= 0)
                    {
                        used = baseline;
                        for (int i = baselineIdx + 1; i < messages.Count; i++)
                        {
                            CompactMessageItem m = messages[i];
                            if (m != null)
                            {
                                used += EstimateTokens(m.Content);
                            }
                        }
                    }
                    else
                    {
                        used = extraSystemChars / 3;
                        for (int i = 0; i < messages.Count; i++)
                        {
                            CompactMessageItem m = messages[i];
                            if (m != null)
                            {
                                used += EstimateTokens(m.Content);
                            }
                        }
                    }
                }
            }
            else
            {
                used = extraSystemChars / 3;
            }

            double ratio = (double)used / (double)maxTokens;
            ContextWatermarkInfo info = new ContextWatermarkInfo();
            info.UsedTokens = used;
            info.MaxTokens = maxTokens;
            info.IsEstimated = estimated;
            info.Ratio = ratio;
            info.IsHighWatermark = ratio >= 0.75;
            info.IsCriticalWatermark = ratio >= 0.90;

            string prefix = estimated ? "~" : "";
            string display = prefix + FormatTokensShort(used) + " / " + FormatTokensShort(maxTokens);
            if (info.IsHighWatermark)
            {
                display = display + " · /compact";
            }
            info.DisplayText = display;
            return info;
        }

        public static CompactPlanResult BuildSafeCompactPlan(List<CompactMessageItem> messages, int keepRecentMessages)
        {
            CompactPlanResult result = new CompactPlanResult();
            if (messages == null || messages.Count == 0)
            {
                result.CanCompact = false;
                result.Reason = "消息列表为空，无法执行压缩。";
                return result;
            }

            int keep = keepRecentMessages < 2 ? 2 : keepRecentMessages;

            int startIdx = 0;
            if (messages[0] != null && messages[0].Role == "system")
            {
                startIdx = 1;
                while (startIdx < messages.Count && messages[startIdx] != null && messages[startIdx].Role == "system")
                {
                    startIdx++;
                }
            }
            if (startIdx == 0 && messages[0] != null && messages[0].Role == "assistant" && !messages[0].HasToolCalls)
            {
                startIdx = 1;
            }

            int cutIdx = messages.Count - keep;
            while (cutIdx > startIdx && IsInsideToolGroup(messages, cutIdx))
            {
                cutIdx--;
            }

            if (cutIdx <= startIdx)
            {
                result.CanCompact = false;
                result.Reason = "切分点落入工具调用原子组，可压缩区间为空，无法安全压缩。";
                return result;
            }
            if (cutIdx - startIdx < 2)
            {
                result.CanCompact = false;
                result.Reason = "可压缩消息不足 2 条，无法安全压缩。";
                return result;
            }

            StringBuilder sb = new StringBuilder();
            for (int i = startIdx; i < cutIdx; i++)
            {
                CompactMessageItem m = messages[i];
                if (m == null)
                {
                    continue;
                }
                sb.Append(m.Role);
                sb.Append(": ");
                sb.Append(m.Content == null ? string.Empty : m.Content);
                sb.Append("\n");
            }
            string transcript = sb.ToString();
            if (transcript.Length > 36000)
            {
                transcript = transcript.Substring(0, 36000);
            }

            result.CanCompact = true;
            result.Reason = "ok";
            result.CompressStartIndex = startIdx;
            result.CompressEndIndex = cutIdx;
            result.CompressedMessageCount = cutIdx - startIdx;
            result.TranscriptToSummarize = transcript;
            return result;
        }

        private static bool IsInsideToolGroup(List<CompactMessageItem> messages, int cutIdx)
        {
            if (cutIdx <= 0 || cutIdx >= messages.Count)
            {
                return false;
            }
            CompactMessageItem m = messages[cutIdx];
            if (m != null && m.Role == "tool")
            {
                return true;
            }
            CompactMessageItem prev = messages[cutIdx - 1];
            if (prev != null && prev.Role == "assistant" && prev.HasToolCalls)
            {
                CompactMessageItem next = messages[cutIdx];
                if (next != null && next.Role == "tool")
                {
                    return true;
                }
            }
            return false;
        }

        public static string BuildCompactSystemPrompt()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("你是一个对话上下文压缩助手。请阅读下方的历史对话转录，并输出一份精炼的四段式工作摘要：\n");
            sb.Append("1. 当前目标\n");
            sb.Append("2. 关键决策与红线\n");
            sb.Append("3. 已修改文件与状态\n");
            sb.Append("4. 未解决报错与待办\n");
            sb.Append("要求：只总结对话中真实发生的内容，严禁编造任何未发生的事实；保留关键文件路径、错误信息与决策约束；输出必须简洁、结构化，可直接替换历史上下文。\n");
            return sb.ToString();
        }

        public static List<T> ApplyCompactedSummary<T>(List<T> original, int startIdx, int endIdx, T summaryItem, out List<T> backupSnapshot)
        {
            if (original == null)
            {
                backupSnapshot = new List<T>();
                return new List<T>();
            }
            backupSnapshot = new List<T>(original);
            if (summaryItem == null)
            {
                return new List<T>(original);
            }
            if (startIdx < 0 || endIdx > original.Count || startIdx >= endIdx)
            {
                return new List<T>(original);
            }
            List<T> result = new List<T>();
            for (int i = 0; i < startIdx; i++)
            {
                result.Add(original[i]);
            }
            result.Add(summaryItem);
            for (int i = endIdx; i < original.Count; i++)
            {
                result.Add(original[i]);
            }
            return result;
        }
    }
}