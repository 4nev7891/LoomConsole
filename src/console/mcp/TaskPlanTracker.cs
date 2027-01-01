using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace LoomC
{
    public sealed class PlanStepItem
    {
        public string Title;
        public string Status;
    }

    public sealed class TaskPlanState
    {
        public List<PlanStepItem> Steps;
        public bool Expanded;
        public string UpdatedAtUtc;
    }

    public sealed class PlanValidationResult
    {
        public bool Ok;
        public TaskPlanState Plan;
        public string Error;
        public string SummaryLine;
    }

    public static class TaskPlanTracker
    {
        public const int MaxSteps = 30;
        public const int MaxTitleChars = 120;

        public static Dictionary<string, object> BuildToolSchema()
        {
            Dictionary<string, object> statusProp = new Dictionary<string, object>();
            statusProp["type"] = "string";
            statusProp["enum"] = new List<string>(new string[] { "pending", "in_progress", "completed" });

            Dictionary<string, object> itemProps = new Dictionary<string, object>();
            Dictionary<string, object> titleProp = new Dictionary<string, object>();
            titleProp["type"] = "string";
            titleProp["description"] = "简短步骤标题";
            itemProps["title"] = titleProp;
            itemProps["status"] = statusProp;

            Dictionary<string, object> items = new Dictionary<string, object>();
            items["type"] = "object";
            items["properties"] = itemProps;
            items["required"] = new List<string>(new string[] { "title", "status" });

            Dictionary<string, object> stepsProp = new Dictionary<string, object>();
            stepsProp["type"] = "array";
            stepsProp["description"] = "有序步骤列表（1~30项）";
            stepsProp["items"] = items;

            Dictionary<string, object> parameters = new Dictionary<string, object>();
            parameters["type"] = "object";
            parameters["properties"] = new Dictionary<string, object>();
            ((Dictionary<string, object>)parameters["properties"])["steps"] = stepsProp;
            parameters["required"] = new List<string>(new string[] { "steps" });

            Dictionary<string, object> function = new Dictionary<string, object>();
            function["name"] = "update_plan";
            function["description"] = "更新复杂多步骤任务的执行进度清单（在气泡顶部显示折叠进度条，简单问答无需调用）";
            function["parameters"] = parameters;

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["type"] = "function";
            root["function"] = function;
            return root;
        }

        public static PlanValidationResult ParseAndValidate(Dictionary<string, object> args)
        {
            PlanValidationResult fail = new PlanValidationResult();
            if (args == null)
            {
                fail.Ok = false;
                fail.Error = "参数为空 / args is null.";
                return fail;
            }
            if (!args.ContainsKey("steps"))
            {
                fail.Ok = false;
                fail.Error = "缺少 steps 字段 / missing 'steps' field.";
                return fail;
            }

            object stepsObj = args["steps"];
            IList stepsList = stepsObj as IList;
            if (stepsList == null)
            {
                fail.Ok = false;
                fail.Error = "steps 必须是数组 / steps must be an array.";
                return fail;
            }
            if (stepsList.Count < 1)
            {
                fail.Ok = false;
                fail.Error = "steps 至少需要 1 项 / steps must contain at least 1 item.";
                return fail;
            }
            if (stepsList.Count > MaxSteps)
            {
                fail.Ok = false;
                fail.Error = string.Format(CultureInfo.InvariantCulture,
                    "steps 最多 {0} 项，当前 {1} 项 / steps must not exceed {0} items, got {1}.",
                    MaxSteps, stepsList.Count);
                return fail;
            }

            List<PlanStepItem> steps = new List<PlanStepItem>();
            for (int i = 0; i < stepsList.Count; i++)
            {
                object element = stepsList[i];
                Dictionary<string, object> stepDict = element as Dictionary<string, object>;
                if (stepDict == null)
                {
                    fail.Ok = false;
                    fail.Error = string.Format(CultureInfo.InvariantCulture,
                        "第 {0} 步格式错误，必须是对象 / step {1} must be an object.", i + 1, i);
                    return fail;
                }

                string title = null;
                object titleObj = null;
                stepDict.TryGetValue("title", out titleObj);
                if (titleObj != null)
                {
                    title = titleObj as string;
                }
                if (title == null)
                {
                    fail.Ok = false;
                    fail.Error = string.Format(CultureInfo.InvariantCulture,
                        "第 {0} 步缺少 title / step {1} is missing 'title'.", i + 1, i);
                    return fail;
                }
                title = title.Trim();
                if (title.Length == 0)
                {
                    fail.Ok = false;
                    fail.Error = string.Format(CultureInfo.InvariantCulture,
                        "第 {0} 步 title 不能为空 / step {1} has empty 'title'.", i + 1, i);
                    return fail;
                }
                if (title.Length > MaxTitleChars)
                {
                    title = title.Substring(0, MaxTitleChars - 3) + "...";
                }

                object statusObj = null;
                stepDict.TryGetValue("status", out statusObj);
                string statusRaw = statusObj as string;
                if (statusRaw == null)
                {
                    fail.Ok = false;
                    fail.Error = string.Format(CultureInfo.InvariantCulture,
                        "第 {0} 步缺少 status / step {1} is missing 'status'.", i + 1, i);
                    return fail;
                }
                string status = statusRaw.Trim().ToLowerInvariant();
                if (status != "pending" && status != "in_progress" && status != "completed")
                {
                    fail.Ok = false;
                    fail.Error = string.Format(CultureInfo.InvariantCulture,
                        "第 {0} 步 status 无效（仅允许 pending/in_progress/completed）/ step {1} has invalid status '{2}'.",
                        i + 1, i, statusRaw);
                    return fail;
                }

                PlanStepItem item = new PlanStepItem();
                item.Title = title;
                item.Status = status;
                steps.Add(item);
            }

            TaskPlanState plan = new TaskPlanState();
            plan.Steps = steps;
            plan.Expanded = false;
            plan.UpdatedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

            PlanValidationResult ok = new PlanValidationResult();
            ok.Ok = true;
            ok.Plan = plan;
            ok.SummaryLine = BuildCollapsedSummary(plan);
            return ok;
        }

        public static PlanValidationResult ParseAndValidateJson(string json)
        {
            PlanValidationResult fail = new PlanValidationResult();
            if (json == null || json.Trim().Length == 0)
            {
                fail.Ok = false;
                fail.Error = "JSON 为空 / JSON is empty.";
                return fail;
            }

            Dictionary<string, object> args = null;
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                args = serializer.Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception ex)
            {
                fail.Ok = false;
                fail.Error = "JSON 解析失败 / JSON parse failed: " + ex.Message;
                return fail;
            }

            if (args == null)
            {
                fail.Ok = false;
                fail.Error = "JSON 解析结果不是对象 / JSON did not deserialize to an object.";
                return fail;
            }

            return ParseAndValidate(args);
        }

        public static void CountStats(TaskPlanState plan, out int completed, out int inProgress, out int total)
        {
            completed = 0;
            inProgress = 0;
            total = 0;
            if (plan == null || plan.Steps == null)
            {
                return;
            }
            for (int i = 0; i < plan.Steps.Count; i++)
            {
                PlanStepItem step = plan.Steps[i];
                if (step == null)
                {
                    continue;
                }
                total++;
                if (step.Status == "completed")
                {
                    completed++;
                }
                else if (step.Status == "in_progress")
                {
                    inProgress++;
                }
            }
        }

        public static double ComputeProgressRatio(TaskPlanState plan)
        {
            int completed = 0;
            int inProgress = 0;
            int total = 0;
            CountStats(plan, out completed, out inProgress, out total);
            if (total == 0)
            {
                return 0.0;
            }
            return (double)completed / (double)total;
        }

        public static string BuildCollapsedSummary(TaskPlanState plan)
        {
            int completed = 0;
            int inProgress = 0;
            int total = 0;
            CountStats(plan, out completed, out inProgress, out total);
            if (total == 0)
            {
                return "";
            }
            if (completed == total)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}/{1} 已完成 · 全部完成", completed, total);
            }

            PlanStepItem active = null;
            for (int i = 0; i < plan.Steps.Count; i++)
            {
                PlanStepItem step = plan.Steps[i];
                if (step != null && step.Status == "in_progress")
                {
                    active = step;
                    break;
                }
            }
            if (active == null)
            {
                for (int i = 0; i < plan.Steps.Count; i++)
                {
                    PlanStepItem step = plan.Steps[i];
                    if (step != null && step.Status == "pending")
                    {
                        active = step;
                        break;
                    }
                }
            }

            string activeTitle = active != null && active.Title != null ? active.Title : "";
            if (activeTitle.Length > 36)
            {
                activeTitle = activeTitle.Substring(0, 36);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}/{1} 已完成 · {2}", completed, total, activeTitle);
        }

        public static bool IsAllCompleted(TaskPlanState plan)
        {
            int completed = 0;
            int inProgress = 0;
            int total = 0;
            CountStats(plan, out completed, out inProgress, out total);
            return total > 0 && completed == total;
        }

        public static string BuildToolResultJson(PlanValidationResult res)
        {
            StringBuilder sb = new StringBuilder();
            if (res == null)
            {
                sb.Append("{\"ok\":false,\"error\":\"result is null\"}");
                return sb.ToString();
            }
            if (!res.Ok)
            {
                sb.Append("{\"ok\":false,\"error\":");
                sb.Append(QuoteJsonString(res.Error == null ? "unknown error" : res.Error));
                sb.Append("}");
                return sb.ToString();
            }

            int completed = 0;
            int inProgress = 0;
            int total = 0;
            CountStats(res.Plan, out completed, out inProgress, out total);
            sb.Append("{\"ok\":true,\"completed\":");
            sb.Append(completed.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"total\":");
            sb.Append(total.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"summary\":");
            sb.Append(QuoteJsonString(res.SummaryLine == null ? "" : res.SummaryLine));
            sb.Append("}");
            return sb.ToString();
        }

        private static string QuoteJsonString(string value)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("\"");
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '\b':
                        sb.Append("\\b");
                        break;
                    case '\f':
                        sb.Append("\\f");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append(string.Format(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append("\"");
            return sb.ToString();
        }
    }
}