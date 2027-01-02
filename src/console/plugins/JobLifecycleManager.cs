// JobLifecycleManager: savings ledger sync, safe deletion, content slimming,
// retention policy, secret sanitization and Markdown export.
// Target: .NET Framework 4.x / C# 5.0 compatible, zero third-party dependencies.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LoomC
{
    public static class JobLifecycleManager
    {
        private static readonly object _ledgerLock = new object();
        private const int MaxRecordedIds = 5000;
        private const int SlimSkipBytes = 6144;
        private const int SlimMaxChars = 4000;

        private static readonly Regex[] _secretPatterns = new Regex[]
        {
            new Regex(@"Bearer\s+[A-Za-z0-9._~+/=-]{12,}", RegexOptions.Compiled),
            new Regex(@"sk-[A-Za-z0-9_-]{16,}", RegexOptions.Compiled),
            new Regex(@"ghp_[A-Za-z0-9]{20,}", RegexOptions.Compiled),
            new Regex(@"github_pat_[A-Za-z0-9_]{20,}", RegexOptions.Compiled),
            new Regex(@"AKIA[0-9A-Z]{16}", RegexOptions.Compiled),
            new Regex(@"AIza[0-9A-Za-z_-]{30,}", RegexOptions.Compiled),
            new Regex(@"xoxb-[A-Za-z0-9-]{20,}", RegexOptions.Compiled)
        };

        private static string GetLedgerMutexName(string ledgerPath)
        {
            string norm = Path.GetFullPath(ledgerPath).ToLowerInvariant();
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(norm));
                StringBuilder sb = new StringBuilder("Local\\LoomC_Ledger_");
                for (int i = 0; i < 12; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static JavaScriptSerializer MakeJson()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 8 * 1024 * 1024;
            return js;
        }

        private static long ToLong(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToInt64(o, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }

        private static int ToInt(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToInt32(o, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }

        private static string OrEmpty(string s) { return s ?? ""; }

        private static string DayKey(DateTime d)
        {
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static DateTime JobDate(JobSummary j)
        {
            if (j.LocalTime != DateTime.MinValue) return j.LocalTime.Date;
            if (!string.IsNullOrEmpty(j.StartedAt) && j.StartedAt.Length >= 10)
            {
                DateTime parsed;
                if (DateTime.TryParseExact(j.StartedAt.Substring(0, 10), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                    return parsed.Date;
            }
            return DateTime.Today;
        }

        public static string GetDefaultLedgerPath()
        {
            return Path.Combine(AppPaths.DataDir, "savings_ledger.json");
        }

        public static string ValidateSafeJobId(string jobId)
        {
            if (jobId == null) return null;
            string t = jobId.Trim();
            if (t.Length == 0) return null;
            if (t.Contains("..")) return null;
            if (t.IndexOf('\\') >= 0 || t.IndexOf('/') >= 0 || t.IndexOf(':') >= 0 || t.IndexOf('\0') >= 0) return null;
            if (Path.GetFileName(t) != t) return null;
            return t;
        }

        private static Dictionary<string, object> NewLedgerRoot()
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["version"] = 1;
            root["recorded_job_ids"] = new List<string>();
            root["days"] = new Dictionary<string, object>();
            return root;
        }

        private static bool TryLoadLedgerRoot(string ledgerPath, out Dictionary<string, object> root)
        {
            root = null;
            if (string.IsNullOrEmpty(ledgerPath)) return false;
            if (!File.Exists(ledgerPath))
            {
                root = NewLedgerRoot();
                return true;
            }
            try
            {
                string raw = File.ReadAllText(ledgerPath, Encoding.UTF8);
                Dictionary<string, object> d = MakeJson().Deserialize<Dictionary<string, object>>(raw);
                if (d == null) return false;
                if (!d.ContainsKey("recorded_job_ids") || !(d["recorded_job_ids"] is IList)) d["recorded_job_ids"] = new List<string>();
                if (!d.ContainsKey("days") || !(d["days"] is Dictionary<string, object>)) d["days"] = new Dictionary<string, object>();
                root = d;
                return true;
            }
            catch (FileNotFoundException)
            {
                root = NewLedgerRoot();
                return true;
            }
            catch
            {
                // Transient read lock / corrupt JSON: refuse to overwrite historical ledger!
                return false;
            }
        }

        private static Dictionary<string, object> LoadLedgerRoot(string ledgerPath)
        {
            Dictionary<string, object> d;
            if (TryLoadLedgerRoot(ledgerPath, out d) && d != null) return d;
            return NewLedgerRoot();
        }

        private static bool IsFailedJob(JobSummary j)
        {
            if (j == null) return true;
            string st = (j.State ?? "").Trim().ToLowerInvariant();
            string vr = (j.VerifyResult ?? "").Trim().ToLowerInvariant();
            return st == "failed" || st == "cancelled" || st == "error" || vr == "fail";
        }

        public static bool SyncJobsToLedger(string ledgerPath, List<JobSummary> jobs)
        {
            try
            {
                if (string.IsNullOrEmpty(ledgerPath) || jobs == null || jobs.Count == 0) return false;
                lock (_ledgerLock)
                {
                    using (System.Threading.Mutex mtx = new System.Threading.Mutex(false, GetLedgerMutexName(ledgerPath)))
                    {
                        bool held = false;
                        try
                        {
                            try { held = mtx.WaitOne(3000); }
                            catch (System.Threading.AbandonedMutexException) { held = true; }
                            if (!held) return false;

                            Dictionary<string, object> root;
                            if (!TryLoadLedgerRoot(ledgerPath, out root) || root == null) return false;
                            List<string> orderedIds = new List<string>();
                            HashSet<string> recorded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            IList recList = root["recorded_job_ids"] as IList;
                            if (recList != null)
                            {
                                foreach (object o in recList)
                                {
                                    if (o == null) continue;
                                    string id = o.ToString();
                                    if (id.Length == 0 || recorded.Contains(id)) continue;
                                    recorded.Add(id);
                                    orderedIds.Add(id);
                                }
                            }
                            Dictionary<string, object> days = root["days"] as Dictionary<string, object>;

                            int changed = 0;
                            HashSet<string> liveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            foreach (JobSummary j in jobs)
                            {
                                if (j == null || string.IsNullOrEmpty(j.JobId)) continue;
                                liveIds.Add(j.JobId);
                                if (j.IsActive()) continue;
                                if (IsFailedJob(j))
                                {
                                    if (recorded.Contains(j.JobId))
                                    {
                                        recorded.Remove(j.JobId);
                                        for (int oi = orderedIds.Count - 1; oi >= 0; oi--)
                                        {
                                            if (string.Equals(orderedIds[oi], j.JobId, StringComparison.OrdinalIgnoreCase))
                                                orderedIds.RemoveAt(oi);
                                        }
                                        string fKey = DayKey(JobDate(j));
                                        Dictionary<string, object> fBucket = days.ContainsKey(fKey) ? days[fKey] as Dictionary<string, object> : null;
                                        if (fBucket != null)
                                        {
                                            fBucket["jobs"] = Math.Max(0, ToInt(fBucket["jobs"]) - 1);
                                            fBucket["input_tokens"] = Math.Max(0L, ToLong(fBucket["input_tokens"]) - Math.Max(0, (long)j.PromptTokens));
                                            fBucket["output_tokens"] = Math.Max(0L, ToLong(fBucket["output_tokens"]) - Math.Max(0, (long)j.CompletionTokens));
                                            fBucket["cached_tokens"] = Math.Max(0L, ToLong(fBucket["cached_tokens"]) - Math.Max(0, (long)j.CachedTokens));
                                        }
                                        changed++;
                                    }
                                    continue;
                                }
                                if (recorded.Contains(j.JobId)) continue;
                                recorded.Add(j.JobId);
                                orderedIds.Add(j.JobId);

                                string key = DayKey(JobDate(j));
                                Dictionary<string, object> bucket = days.ContainsKey(key) ? days[key] as Dictionary<string, object> : null;
                                if (bucket == null)
                                {
                                    bucket = new Dictionary<string, object>();
                                    bucket["jobs"] = 0;
                                    bucket["input_tokens"] = 0L;
                                    bucket["output_tokens"] = 0L;
                                    bucket["cached_tokens"] = 0L;
                                    days[key] = bucket;
                                }
                                bucket["jobs"] = ToInt(bucket["jobs"]) + 1;
                                bucket["input_tokens"] = ToLong(bucket["input_tokens"]) + Math.Max(0, (long)j.PromptTokens);
                                bucket["output_tokens"] = ToLong(bucket["output_tokens"]) + Math.Max(0, (long)j.CompletionTokens);
                                bucket["cached_tokens"] = ToLong(bucket["cached_tokens"]) + Math.Max(0, (long)j.CachedTokens);
                                changed++;
                            }
                            if (changed == 0) return false;

                            if (orderedIds.Count > MaxRecordedIds)
                            {
                                int excess = orderedIds.Count - MaxRecordedIds;
                                List<string> pruned = new List<string>(orderedIds.Count);
                                for (int oi = 0; oi < orderedIds.Count; oi++)
                                {
                                    string id = orderedIds[oi];
                                    if (excess > 0 && !liveIds.Contains(id))
                                    {
                                        excess--;
                                        continue;
                                    }
                                    pruned.Add(id);
                                }
                                orderedIds = pruned;
                            }

                            Dictionary<string, object> outRoot = new Dictionary<string, object>();
                            outRoot["version"] = 1;
                            outRoot["recorded_job_ids"] = orderedIds;
                            outRoot["days"] = days;
                            AppPaths.AtomicWriteText(ledgerPath, MakeJson().Serialize(outRoot));
                            return true;
                        }
                        finally
                        {
                            if (held)
                            {
                                try { mtx.ReleaseMutex(); } catch { }
                            }
                        }
                    }
                }
            }
            catch { return false; }
        }

        public static TokenSavingsSummary ComputeMergedSavings(string ledgerPath, List<JobSummary> liveJobs)
        {
            TokenSavingsSummary s = new TokenSavingsSummary();
            DateTime today = DateTime.Today;
            DateTime minDay = today.AddDays(-20);
            Dictionary<string, DailySavingsPoint> byKey = new Dictionary<string, DailySavingsPoint>();
            for (int i = 0; i < 21; i++)
            {
                DateTime d = minDay.AddDays(i);
                string key = DayKey(d);
                bool isToday = (i == 20);
                DailySavingsPoint pt = new DailySavingsPoint
                {
                    Date = d,
                    DateKey = key,
                    ShortDate = isToday ? "今天" : d.ToString("MM/dd"),
                    IsToday = isToday
                };
                s.Daily21.Add(pt);
                byKey[key] = pt;
            }
            string todayKey = DayKey(today);

            HashSet<string> recorded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!string.IsNullOrEmpty(ledgerPath) && File.Exists(ledgerPath))
                {
                    Dictionary<string, object> root;
                    lock (_ledgerLock) { root = LoadLedgerRoot(ledgerPath); }
                    IList recList = root["recorded_job_ids"] as IList;
                    if (recList != null)
                        foreach (object o in recList)
                            if (o != null) recorded.Add(o.ToString());

                    Dictionary<string, object> days = root["days"] as Dictionary<string, object>;
                    if (days != null)
                    {
                        foreach (KeyValuePair<string, object> kv in days)
                        {
                            Dictionary<string, object> b = kv.Value as Dictionary<string, object>;
                            if (b == null) continue;
                            long inTok = Math.Max(0, ToLong(b.ContainsKey("input_tokens") ? b["input_tokens"] : null));
                            long outTok = Math.Max(0, ToLong(b.ContainsKey("output_tokens") ? b["output_tokens"] : null));
                            long cacheTok = Math.Max(0, ToLong(b.ContainsKey("cached_tokens") ? b["cached_tokens"] : null));
                            int jobCnt = Math.Max(0, ToInt(b.ContainsKey("jobs") ? b["jobs"] : null));
                            s.TotalJobs += jobCnt;
                            s.SavedInputTokens += inTok;
                            s.SavedOutputTokens += outTok;
                            s.CachedKvTokens += cacheTok;
                            if (kv.Key == todayKey) s.TodayJobs += jobCnt;
                            DailySavingsPoint bucket;
                            if (byKey.TryGetValue(kv.Key, out bucket))
                            {
                                bucket.InputTokens += inTok;
                                bucket.OutputTokens += outTok;
                                bucket.JobCount += jobCnt;
                            }
                        }
                    }
                }
            }
            catch { }

            if (liveJobs != null)
            {
                foreach (JobSummary j in liveJobs)
                {
                    if (j == null || string.IsNullOrEmpty(j.JobId)) continue;
                    if (IsFailedJob(j)) continue;
                    if (recorded.Contains(j.JobId)) continue;
                    long inTok = Math.Max(0, (long)j.PromptTokens);
                    long outTok = Math.Max(0, (long)j.CompletionTokens);
                    long cacheTok = Math.Max(0, (long)j.CachedTokens);
                    s.TotalJobs++;
                    s.SavedInputTokens += inTok;
                    s.SavedOutputTokens += outTok;
                    s.CachedKvTokens += cacheTok;
                    string jKey = DayKey(JobDate(j));
                    if (jKey == todayKey) s.TodayJobs++;
                    DailySavingsPoint bucket;
                    if (byKey.TryGetValue(jKey, out bucket))
                    {
                        bucket.InputTokens += inTok;
                        bucket.OutputTokens += outTok;
                        bucket.JobCount++;
                    }
                }
            }

            long sum21 = 0;
            for (int i = 0; i < s.Daily21.Count; i++) sum21 += s.Daily21[i].TotalTokens;
            s.Total21DaysTokens = sum21;
            s.TodayTokens = s.Daily21.Count > 0 ? s.Daily21[s.Daily21.Count - 1].TotalTokens : 0;
            s.EstUsdSaved = (s.SavedInputTokens * 3.0 / 1000000.0) + (s.SavedOutputTokens * 15.0 / 1000000.0);
            return s;
        }

        private static bool TryDeleteFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;
                if (!File.Exists(path)) return false;
                File.Delete(path);
                return true;
            }
            catch { return false; }
        }

        public static bool DeleteJob(string liveDir, string ledgerPath, JobSummary job, out string error)
        {
            error = null;
            try
            {
                if (job == null) { error = "工单不存在"; return false; }
                string safeId = ValidateSafeJobId(job.JobId);
                if (safeId == null) { error = "工单 ID 无效"; return false; }
                if (job.IsActive()) { error = "执行中的工单不可删除，请先中止"; return false; }

                SyncJobsToLedger(ledgerPath, new List<JobSummary> { job });

                if (!string.IsNullOrEmpty(liveDir))
                {
                    TryDeleteFile(Path.Combine(liveDir, safeId + ".json"));
                    TryDeleteFile(Path.Combine(liveDir, safeId + ".cancel"));
                    if (!string.IsNullOrEmpty(job.FilePath))
                    {
                        try
                        {
                            string fp = Path.GetFullPath(job.FilePath);
                            string dirFull = Path.GetFullPath(liveDir);
                            if (!dirFull.EndsWith("\\", StringComparison.Ordinal)) dirFull += "\\";
                            if (fp.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase))
                                TryDeleteFile(fp);
                        }
                        catch { }
                    }
                }
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public static int DeleteJobsBatch(string liveDir, string ledgerPath, List<JobSummary> jobs, out int skippedActiveCount)
        {
            skippedActiveCount = 0;
            int deleted = 0;
            try
            {
                if (jobs == null || jobs.Count == 0) return 0;
                List<JobSummary> terminal = new List<JobSummary>();
                foreach (JobSummary j in jobs)
                {
                    if (j == null) continue;
                    if (j.IsActive()) { skippedActiveCount++; continue; }
                    terminal.Add(j);
                }
                SyncJobsToLedger(ledgerPath, terminal);
                if (string.IsNullOrEmpty(liveDir)) return 0;
                foreach (JobSummary j in terminal)
                {
                    string safeId = ValidateSafeJobId(j.JobId);
                    if (safeId == null) continue;
                    bool rm = TryDeleteFile(Path.Combine(liveDir, safeId + ".json"));
                    TryDeleteFile(Path.Combine(liveDir, safeId + ".cancel"));
                    if (rm) deleted++;
                }
                return deleted;
            }
            catch { return deleted; }
        }

        public static bool SlimJobContent(string liveDir, string jobId, int maxContentChars, out string error)
        {
            error = null;
            try
            {
                string safeId = ValidateSafeJobId(jobId);
                if (safeId == null) { error = "工单 ID 无效"; return false; }
                if (string.IsNullOrEmpty(liveDir)) { error = "工作目录无效"; return false; }
                string path = Path.Combine(liveDir, safeId + ".json");
                if (!File.Exists(path)) { error = "工单文件不存在"; return false; }

                Dictionary<string, object> d = MakeJson().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                if (d == null) { error = "工单文件解析失败"; return false; }

                string state = (d.ContainsKey("state") && d["state"] != null) ? d["state"].ToString() : "";
                if (state == "running" || state == "queued") { error = "执行中的工单不可瘦身"; return false; }

                bool alreadyTrimmed = d.ContainsKey("body_trimmed") && d["body_trimmed"] is bool && (bool)d["body_trimmed"];
                if (alreadyTrimmed) return true;

                d["reasoning"] = "";
                string content = (d.ContainsKey("content") && d["content"] != null) ? d["content"].ToString() : "";
                if (content.Length > maxContentChars)
                    content = content.Substring(0, maxContentChars) + "\n\n[已清理冗余正文以释放空间]";
                d["content"] = content;
                d["body_trimmed"] = true;
                AppPaths.AtomicWriteText(path, MakeJson().Serialize(d));
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public static int ApplyRetentionPolicy(string liveDir, string ledgerPath, int retentionDays, bool slimOnly, List<JobSummary> jobs)
        {
            try
            {
                if (retentionDays <= 0 || jobs == null || jobs.Count == 0) return 0;
                DateTime cutoff = DateTime.Now.AddDays(-retentionDays);
                List<JobSummary> expired = new List<JobSummary>();
                foreach (JobSummary j in jobs)
                {
                    if (j == null || j.IsActive()) continue;
                    if (j.LocalTime != DateTime.MinValue && j.LocalTime < cutoff) expired.Add(j);
                }
                if (expired.Count == 0) return 0;

                SyncJobsToLedger(ledgerPath, expired);

                int affected = 0;
                foreach (JobSummary j in expired)
                {
                    string safeId = ValidateSafeJobId(j.JobId);
                    if (safeId == null) continue;
                    if (slimOnly)
                    {
                        string path = Path.Combine(liveDir, safeId + ".json");
                        try
                        {
                            if (File.Exists(path))
                            {
                                FileInfo fi = new FileInfo(path);
                                if (fi.Length <= SlimSkipBytes) continue;
                                Dictionary<string, object> d = MakeJson().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                                if (d != null && d.ContainsKey("body_trimmed") && d["body_trimmed"] is bool && (bool)d["body_trimmed"]) continue;
                            }
                        }
                        catch { }
                        string err;
                        if (SlimJobContent(liveDir, j.JobId, SlimMaxChars, out err)) affected++;
                    }
                    else
                    {
                        string err;
                        if (DeleteJob(liveDir, ledgerPath, j, out err)) affected++;
                    }
                }
                return affected;
            }
            catch { return 0; }
        }

        public static string SanitizeSecrets(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            string t = text;
            for (int i = 0; i < _secretPatterns.Length; i++)
                t = _secretPatterns[i].Replace(t, "[REDACTED]");
            return t;
        }

        public static string ExportJobToMarkdown(AgentJobInfo job)
        {
            if (job == null) return "";
            StringBuilder sb = new StringBuilder();
            string title = string.IsNullOrEmpty(job.Title) ? OrEmpty(job.JobId) : job.Title;
            sb.Append("# ").Append(title).Append("\r\n\r\n");

            sb.Append("## 元数据\r\n\r\n");
            sb.Append("- Job ID: ").Append(OrEmpty(job.JobId)).Append("\r\n");
            sb.Append("- 来源 Agent: ").Append(AgentJobStore.FormatCallerDisplay(job.Caller)).Append("\r\n");
            sb.Append("- 项目: ").Append(OrEmpty(job.Project)).Append("\r\n");
            sb.Append("- 模型: ").Append(string.IsNullOrEmpty(job.Model) ? OrEmpty(job.BackendId) : job.Model).Append("\r\n");
            string timeStr = !string.IsNullOrEmpty(job.UpdatedAt) ? job.UpdatedAt : OrEmpty(job.StartedAt);
            sb.Append("- 时间: ").Append(timeStr.Replace('T', ' ')).Append("\r\n");
            string stateStr = OrEmpty(job.State);
            if (!string.IsNullOrEmpty(job.VerifyResult)) stateStr += " / 验收 " + job.VerifyResult;
            sb.Append("- 状态: ").Append(stateStr).Append("\r\n");
            sb.Append("- 耗时与 Token 用量: ")
              .Append(string.Format("{0:0.0}s · 输入 {1:N0} tok · 输出 {2:N0} tok · 缓存 {3:N0} tok",
                  job.ElapsedSec, job.PromptTokens, job.CompletionTokens, job.CachedTokens));
            if (job.Tps > 0) sb.Append(" · ").Append(string.Format("{0:0.0} tok/s", job.Tps));
            sb.Append("\r\n");
            if (job.ContextFiles != null && job.ContextFiles.Count > 0)
                sb.Append("- 上下文文件: ").Append(string.Join(", ", job.ContextFiles.ToArray())).Append("\r\n");
            sb.Append("\r\n");

            if (job.Steps != null && job.Steps.Count > 0)
            {
                sb.Append("## 执行步骤\r\n\r\n");
                foreach (JobStepInfo st in job.Steps)
                {
                    if (st == null) continue;
                    string line = "- [" + OrEmpty(st.Status) + "] " + OrEmpty(st.Label);
                    if (!string.IsNullOrEmpty(st.Detail)) line += " · " + st.Detail;
                    sb.Append(line).Append("\r\n");
                }
                sb.Append("\r\n");
            }

            if (!string.IsNullOrEmpty(job.PromptPreview))
            {
                sb.Append("## 提示词摘要\r\n\r\n");
                sb.Append(SanitizeSecrets(job.PromptPreview).Replace("\r\n", "\r\n> ")).Append("\r\n\r\n");
            }

            sb.Append("## 输出内容\r\n\r\n");
            string body = string.IsNullOrEmpty(job.Error) ? OrEmpty(job.Content) : ("错误：" + job.Error + "\r\n\r\n" + OrEmpty(job.Content));
            sb.Append(SanitizeSecrets(body)).Append("\r\n\r\n");

            if (!string.IsNullOrEmpty(job.Reasoning))
            {
                sb.Append("<details>\r\n<summary>思考过程</summary>\r\n\r\n");
                sb.Append(SanitizeSecrets(job.Reasoning)).Append("\r\n\r\n");
                sb.Append("</details>\r\n");
            }

            return sb.ToString();
        }
    }
}