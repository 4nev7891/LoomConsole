// One-Click Agent Onboarding & Custom MCP Connector + Console Preferences (.NET 4.x / C# 5.0).
// Portable paths, privacy-safe ~ display, one-click guide prompt copy, monochrome v8 design.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LoomC
{
    public class ConsolePrefs
    {
        public bool ShowUsage;
        public bool WorkerMode;
        public bool PlanFirst;
        public bool StopOnClose;
        public bool EnterToSend;
        public bool AutoOpenOnDispatch;
        public int ReasoningEffortIndex;
        public bool OnboardingDone;
        public bool WebSearchEnabled;
        public bool ComputerUseEnabled;
        public string ParticipationLevel;
        public int WorkerTimeoutSec;

        public ConsolePrefs()
        {
            ShowUsage = true;
            WorkerMode = true;
            PlanFirst = false;
            StopOnClose = true;
            EnterToSend = true;
            AutoOpenOnDispatch = true;
            ReasoningEffortIndex = 0;
            OnboardingDone = false;
            WebSearchEnabled = false;
            ComputerUseEnabled = false;
            ParticipationLevel = "balanced";
            WorkerTimeoutSec = 300;
        }

        private static JavaScriptSerializer MakeJson()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 4 * 1024 * 1024;
            return js;
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool defVal)
        {
            if (d != null && d.ContainsKey(key) && d[key] is bool) return (bool)d[key];
            return defVal;
        }

        public static ConsolePrefs Load()
        {
            ConsolePrefs p = new ConsolePrefs();
            try
            {
                string prefsPath = AppPaths.PrefsPath;
                if (!File.Exists(prefsPath)) return p;
                Dictionary<string, object> d = MakeJson().Deserialize<Dictionary<string, object>>(File.ReadAllText(prefsPath, Encoding.UTF8));
                if (d == null) return p;

                if (d.ContainsKey("show_usage") && d["show_usage"] is bool)
                    p.ShowUsage = (bool)d["show_usage"];
                else if (d.ContainsKey("show_savings_bar") && d["show_savings_bar"] is bool)
                    p.ShowUsage = (bool)d["show_savings_bar"];

                p.WorkerMode = GetBool(d, "worker_mode", true);
                p.PlanFirst = GetBool(d, "plan_first", false);
                p.StopOnClose = GetBool(d, "stop_on_close", true);
                p.EnterToSend = GetBool(d, "enter_to_send", true);
                p.AutoOpenOnDispatch = GetBool(d, "auto_open_on_dispatch", true);
                p.OnboardingDone = GetBool(d, "onboarding_done", false);
                p.WebSearchEnabled = GetBool(d, "web_search_enabled", false);
                p.ComputerUseEnabled = GetBool(d, "computer_use_enabled", false);
                if (d.ContainsKey("participation_level") && d["participation_level"] != null)
                {
                    string pl = d["participation_level"].ToString().Trim().ToLowerInvariant();
                    if (pl == "light" || pl == "balanced" || pl == "heavy") p.ParticipationLevel = pl;
                }
                if (d.ContainsKey("worker_timeout_sec") && d["worker_timeout_sec"] != null)
                {
                    try
                    {
                        int ts = Convert.ToInt32(d["worker_timeout_sec"]);
                        if (ts >= 30 && ts <= 3600) p.WorkerTimeoutSec = ts;
                    }
                    catch { }
                }

                if (d.ContainsKey("reasoning_effort_index") && d["reasoning_effort_index"] != null)
                {
                    try
                    {
                        int idx = Convert.ToInt32(d["reasoning_effort_index"]);
                        if (idx >= 0 && idx <= 3) p.ReasoningEffortIndex = idx;
                    }
                    catch { }
                }
            }
            catch { }
            return p;
        }

        public static void Save(ConsolePrefs p)
        {
            try
            {
                string prefsPath = AppPaths.PrefsPath;
                Directory.CreateDirectory(Path.GetDirectoryName(prefsPath));
                JavaScriptSerializer js = MakeJson();
                Dictionary<string, object> d = null;
                if (File.Exists(prefsPath))
                {
                    try { d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(prefsPath, Encoding.UTF8)); }
                    catch { }
                }
                if (d == null) d = new Dictionary<string, object>();
                d["show_usage"] = p.ShowUsage;
                d["show_savings_bar"] = p.ShowUsage;
                d["worker_mode"] = p.WorkerMode;
                d["plan_first"] = p.PlanFirst;
                d["stop_on_close"] = p.StopOnClose;
                d["enter_to_send"] = p.EnterToSend;
                d["auto_open_on_dispatch"] = p.AutoOpenOnDispatch;
                d["reasoning_effort_index"] = p.ReasoningEffortIndex;
                d["onboarding_done"] = p.OnboardingDone;
                d["web_search_enabled"] = p.WebSearchEnabled;
                d["computer_use_enabled"] = p.ComputerUseEnabled;
                d["participation_level"] = string.IsNullOrEmpty(p.ParticipationLevel) ? "balanced" : p.ParticipationLevel;
                d["worker_timeout_sec"] = (p.WorkerTimeoutSec >= 30 && p.WorkerTimeoutSec <= 3600) ? p.WorkerTimeoutSec : 300;
                if (!d.ContainsKey("custom_agents")) d["custom_agents"] = new object[0];
                AppPaths.AtomicWriteText(prefsPath, js.Serialize(d));
            }
            catch { }
        }
    }

    public class DailySavingsPoint
    {
        public DateTime Date;
        public string DateKey;
        public string ShortDate;
        public long InputTokens;
        public long OutputTokens;
        public int JobCount;
        public bool IsToday;

        public long TotalTokens { get { return InputTokens + OutputTokens; } }
        public double EstUsdSaved { get { return (InputTokens * 3.0 / 1000000.0) + (OutputTokens * 15.0 / 1000000.0); } }
    }

    public class TokenSavingsSummary
    {
        public int TotalJobs;
        public int TodayJobs;
        public long TodayTokens;
        public long Total21DaysTokens;
        public long SavedOutputTokens;
        public long SavedInputTokens;
        public long CachedKvTokens;
        public double EstUsdSaved;
        public List<DailySavingsPoint> Daily21;

        public long TotalTokens { get { return SavedInputTokens + SavedOutputTokens; } }
        public long UncachedInputTokens { get { return Math.Max(0, SavedInputTokens - CachedKvTokens); } }
        public double CacheHitPct { get { return SavedInputTokens > 0 ? (CachedKvTokens * 100.0 / SavedInputTokens) : 0.0; } }

        public TokenSavingsSummary()
        {
            Daily21 = new List<DailySavingsPoint>(21);
        }

        public static TokenSavingsSummary Compute(List<JobSummary> jobs)
        {
            TokenSavingsSummary s = new TokenSavingsSummary();
            DateTime today = DateTime.Today;
            DateTime minDay = today.AddDays(-20);
            Dictionary<string, DailySavingsPoint> byKey = new Dictionary<string, DailySavingsPoint>(21);
            for (int i = 0; i < 21; i++)
            {
                DateTime d = minDay.AddDays(i);
                string key = d.ToString("yyyy-MM-dd");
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

            if (jobs != null)
            {
                string todayKey = today.ToString("yyyy-MM-dd");
                foreach (JobSummary j in jobs)
                {
                    if (j == null) continue;
                    s.TotalJobs++;
                    long inTok = Math.Max(0, j.PromptTokens);
                    long outTok = Math.Max(0, j.CompletionTokens);
                    long cacheTok = Math.Max(0, j.CachedTokens);
                    s.SavedOutputTokens += outTok;
                    s.SavedInputTokens += inTok;
                    s.CachedKvTokens += cacheTok;

                    DateTime jDay = DateTime.MinValue;
                    if (j.LocalTime != DateTime.MinValue) jDay = j.LocalTime.Date;
                    else if (!string.IsNullOrEmpty(j.StartedAt) && j.StartedAt.Length >= 10)
                    {
                        DateTime parsed;
                        if (DateTime.TryParseExact(j.StartedAt.Substring(0, 10), "yyyy-MM-dd",
                            System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.None, out parsed))
                            jDay = parsed.Date;
                    }

                    string jKey = (jDay != DateTime.MinValue) ? jDay.ToString("yyyy-MM-dd") : "";
                    if (jKey == todayKey) s.TodayJobs++;

                    DailySavingsPoint bucket;
                    if (jKey.Length > 0 && byKey.TryGetValue(jKey, out bucket))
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

        public List<UsageRow> ToPopoverRows()
        {
            List<UsageRow> rows = new List<UsageRow>();
            rows.Add(new UsageRow("工单数", string.Format("{0} 单（今日 {1}）", TotalJobs, TodayJobs)));
            rows.Add(new UsageRow("缓存命中", string.Format("{0:0.00}%", CacheHitPct)));
            rows.Add(new UsageRow("未缓存输入", string.Format("{0:N0} tok", UncachedInputTokens)));
            rows.Add(new UsageRow("缓存读取", string.Format("{0:N0} tok", CachedKvTokens)));
            rows.Add(new UsageRow("本地输出", string.Format("{0:N0} tok", SavedOutputTokens)));
            rows.Add(new UsageRow("估算节省", string.Format("${0:0.00}", EstUsdSaved)));
            return rows;
        }

        public static string FormatK(long n)
        {
            if (n >= 1000000) return string.Format("{0:0.0}M", n / 1000000.0);
            if (n >= 1000) return string.Format("{0:0.0}K", n / 1000.0);
            return n.ToString();
        }

        public static string FormatCompactK(long n)
        {
            if (n >= 1000000) return string.Format("{0:0.#}M", n / 1000000.0);
            if (n >= 100000) return string.Format("{0:0}k", Math.Round(n / 1000.0));
            if (n >= 1000) return string.Format("{0:0.#}k", n / 1000.0);
            return n.ToString();
        }
    }

    class DetectedAgent
    {
        public string Id;
        public string Name;
        public string Format;
        public string ConfigPath;
        public string DisplayPath;
        public bool Installed;
        public bool Connected;
        public bool IsCustom;
    }

    class AgentListControl : Control
    {
        private List<DetectedAgent> _agents = new List<DetectedAgent>();
        private List<bool> _checked = new List<bool>();
        private int _hoverIdx = -1;
        private float _scrollY = 0f;
        private float _targetScrollY = 0f;
        private bool _draggingThumb = false;
        private int _dragStartY = 0;
        private float _dragStartScroll = 0f;
        private const int RowHeight = 52;
        private const int RowGap = 6;
        private const int RowStep = 58;

        public AgentListControl()
        {
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetAgents(List<DetectedAgent> agents)
        {
            _agents = agents ?? new List<DetectedAgent>();
            _checked = new List<bool>(_agents.Count);
            for (int i = 0; i < _agents.Count; i++)
                _checked.Add(_agents[i].Installed || _agents[i].Connected);
            _hoverIdx = -1;
            _scrollY = 0f;
            _targetScrollY = 0f;
            Invalidate();
        }

        public List<Tuple<DetectedAgent, bool>> GetCheckedStates()
        {
            List<Tuple<DetectedAgent, bool>> res = new List<Tuple<DetectedAgent, bool>>(_agents.Count);
            for (int i = 0; i < _agents.Count; i++)
                res.Add(Tuple.Create(_agents[i], i < _checked.Count && _checked[i]));
            return res;
        }

        private float TotalContentH() { return _agents.Count == 0 ? 0f : (_agents.Count * RowStep - RowGap); }
        private float MaxScroll() { return Math.Max(0f, TotalContentH() - Height); }

        private void StartScroll()
        {
            if (!IsHandleCreated) { _scrollY = _targetScrollY; Invalidate(); return; }
            AnimClock.RunContinuous(this, delegate
            {
                if (IsDisposed) return false;
                float diff = _targetScrollY - _scrollY;
                if (Math.Abs(diff) < 0.6f) { _scrollY = _targetScrollY; Invalidate(); return false; }
                _scrollY += diff * 0.28f;
                Invalidate();
                return true;
            });
        }

        private RectangleF GetThumbRect()
        {
            float total = TotalContentH();
            if (total <= Height || Height <= 16) return RectangleF.Empty;
            float trackH = Height - 8f;
            float thumbH = Math.Max(26f, trackH * (Height / total));
            float maxS = MaxScroll();
            float ratio = maxS > 0f ? (_scrollY / maxS) : 0f;
            return new RectangleF(Width - 4.5f, 4f + (trackH - thumbH) * ratio, 4f, thumbH);
        }

        private int HitTestRow(int y)
        {
            float adj = y + _scrollY;
            if (adj < 0f) return -1;
            int idx = (int)(adj / RowStep);
            if (idx < 0 || idx >= _agents.Count) return -1;
            return (adj - idx * RowStep) <= RowHeight ? idx : -1;
        }

        protected override void OnResize(EventArgs e)
        {
            float max = MaxScroll();
            if (_targetScrollY > max) _targetScrollY = max;
            if (_scrollY > max) _scrollY = max;
            base.OnResize(e);
        }

        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            float max = MaxScroll();
            if (max > 0f)
            {
                _targetScrollY = Math.Max(0f, Math.Min(max, _targetScrollY - (e.Delta / 120f) * RowStep * 1.15f));
                StartScroll();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_draggingThumb)
            {
                float total = Math.Max(1f, TotalContentH());
                float trackH = Math.Max(1f, Height - 8f);
                float thumbH = Math.Max(26f, trackH * (Height / total));
                float avail = Math.Max(1f, trackH - thumbH);
                _targetScrollY = Math.Max(0f, Math.Min(MaxScroll(), _dragStartScroll + ((e.Y - _dragStartY) / avail) * MaxScroll()));
                _scrollY = _targetScrollY;
                Invalidate();
                return;
            }
            int idx = HitTestRow(e.Y);
            if (_hoverIdx != idx) { _hoverIdx = idx; Invalidate(); }
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { if (!_draggingThumb && _hoverIdx != -1) { _hoverIdx = -1; Invalidate(); } base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            RectangleF thumb = GetThumbRect();
            if (!thumb.IsEmpty && e.X >= Width - 10 && e.Y >= thumb.Y && e.Y <= thumb.Bottom)
            {
                AnimClock.Cancel(this);
                _draggingThumb = true; _dragStartY = e.Y; _dragStartScroll = _scrollY; Capture = true;
                return;
            }
            int idx = HitTestRow(e.Y);
            if (idx >= 0 && idx < _checked.Count) { _checked[idx] = !_checked[idx]; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { if (_draggingThumb) { _draggingThumb = false; Capture = false; } base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.CanvasBg);

            if (_agents.Count == 0)
            {
                UiText.Draw(g, "未检测到 Agent 平台", UiFonts.Small, new RectangleF(0, 20, Width, 30),
                    Palette.Subtle, StringAlignment.Center, StringAlignment.Center, false);
                return;
            }

            RectangleF thumb = GetThumbRect();
            float rowW = thumb.IsEmpty ? (Width - 1f) : (Width - 11f);
            float sy = _scrollY;

            for (int i = 0; i < _agents.Count; i++)
            {
                float ry = i * RowStep - sy;
                if (ry + RowHeight < 0f) continue;
                if (ry > Height) break;

                DetectedAgent a = _agents[i];
                bool chk = i < _checked.Count && _checked[i];
                bool hov = (i == _hoverIdx);

                RectangleF card = new RectangleF(0.5f, ry + 0.5f, Math.Max(40f, rowW - 1f), RowHeight - 1f);
                Color fill = (a.Connected || hov) ? Palette.FlatSurface : Palette.CardBg;
                Color bc = (a.Connected || hov) ? Palette.BorderStrong : Palette.Border;
                using (GraphicsPath cp = Gfx.RoundRect(card, 11f))
                {
                    using (SolidBrush cb = new SolidBrush(fill)) g.FillPath(cb, cp);
                    using (Pen pen = new Pen(bc, 1f)) g.DrawPath(pen, cp);
                }

                RectangleF box = new RectangleF(card.X + 13f, card.Y + 9f, 16f, 16f);
                using (GraphicsPath bp = Gfx.RoundRect(box, 5f))
                {
                    if (chk)
                    {
                        using (SolidBrush fb = new SolidBrush(hov ? Palette.PrimaryHover : Palette.Primary)) g.FillPath(fb, bp);
                        UiIcons.Draw(g, UiIcon.Check, new RectangleF(box.X + 2.5f, box.Y + 2.5f, box.Width - 5f, box.Height - 5f), Color.White);
                    }
                    else
                    {
                        using (SolidBrush fb = new SolidBrush(Palette.CardBg)) g.FillPath(fb, bp);
                        using (Pen pen = new Pen(hov ? Palette.Muted : Palette.BorderStrong, 1.1f)) g.DrawPath(pen, bp);
                    }
                }

                float textX = card.X + 37f;
                float textW = Math.Max(40f, card.Width - 128f);
                string shownPath = string.IsNullOrEmpty(a.DisplayPath) ? a.ConfigPath : a.DisplayPath;
                UiText.Draw(g, a.Name, UiFonts.SmallBold, new RectangleF(textX, card.Y + 7f, textW, 19f),
                    Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);
                UiText.Draw(g, a.Format.ToUpperInvariant() + " · " + shownPath, UiFonts.Tiny,
                    new RectangleF(textX, card.Y + 27f, textW, 16f),
                    Palette.Muted, StringAlignment.Near, StringAlignment.Center, true);

                RectangleF badge = new RectangleF(card.Right - 80f, card.Y + (card.Height - 22f) / 2f, 68f, 22f);
                Color bFill = a.Connected ? Color.FromArgb(236, 236, 240) : (a.Installed ? Palette.Surface : Palette.FlatSurface);
                using (GraphicsPath bgp = Gfx.RoundRect(badge, 11f))
                using (SolidBrush bgb = new SolidBrush(bFill))
                    g.FillPath(bgb, bgp);

                if (a.Connected)
                {
                    UiIcons.Draw(g, UiIcon.Dot, new RectangleF(badge.X + 10f, badge.Y + 8f, 6f, 6f), Palette.GreenDot);
                    UiText.Draw(g, "已接入", UiFonts.Tiny, new RectangleF(badge.X + 20f, badge.Y, badge.Width - 24f, badge.Height),
                        Palette.Ink, StringAlignment.Near, StringAlignment.Center, false);
                }
                else if (a.Installed)
                {
                    UiText.Draw(g, "已检测", UiFonts.Tiny, badge, Palette.InkBody, StringAlignment.Center, StringAlignment.Center, false);
                }
                else
                {
                    UiText.Draw(g, "未安装", UiFonts.Tiny, badge, Palette.Subtle, StringAlignment.Center, StringAlignment.Center, false);
                }
            }

            if (!thumb.IsEmpty)
            {
                using (GraphicsPath tp = Gfx.RoundRect(thumb, 2f))
                using (SolidBrush tb = new SolidBrush(Palette.BorderStrong))
                    g.FillPath(tb, tp);
            }
        }
    }

    class AgentConnectDialog : Form
    {
        private JavaScriptSerializer _json;
        private AgentListControl _agentList;
        private List<DetectedAgent> _agents = new List<DetectedAgent>();
        private CleanLabel _lblStatus;
        private RoundedTextBox _txtName;
        private RoundedTextBox _txtPath;
        private ModernDropdown _ddFmt;

        public AgentConnectDialog(bool isFirstRun)
        {
            _json = new JavaScriptSerializer();
            _json.MaxJsonLength = 8 * 1024 * 1024;

            Text = isFirstRun ? "Agent 接入向导" : "Agent 平台接入";
            ClientSize = new Size(576, 538);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Palette.CanvasBg;
            Font = UiFonts.Body;
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
            };

            CleanLabel sub = new CleanLabel();
            sub.Text = "标准 MCP 配置 · 修改前自动备份 .bak · 连接后自动注入协作规范";
            sub.Font = UiFonts.Tiny;
            sub.ForeColor = Palette.Muted;
            sub.Location = new Point(24, 14);
            sub.Size = new Size(520, 18);
            Controls.Add(sub);

            _agentList = new AgentListControl();
            _agentList.Location = new Point(24, 38);
            _agentList.Size = new Size(528, 286);
            Controls.Add(_agentList);

            RoundPanel custCard = new RoundPanel();
            custCard.Radius = 12;
            custCard.FillColor = Palette.FlatSurface;
            custCard.BorderColor = Palette.Border;
            custCard.Location = new Point(24, 336);
            custCard.Size = new Size(528, 108);
            Controls.Add(custCard);

            CleanLabel cTitle = new CleanLabel();
            cTitle.Text = "添加自定义平台";
            cTitle.Font = UiFonts.SmallBold;
            cTitle.ForeColor = Palette.Ink;
            cTitle.Location = new Point(14, 10);
            cTitle.Size = new Size(200, 20);
            custCard.Controls.Add(cTitle);

            CleanLabel lN = new CleanLabel();
            lN.Text = "名称"; lN.Font = UiFonts.Tiny; lN.ForeColor = Palette.Muted;
            lN.Location = new Point(14, 36); lN.Size = new Size(34, 28);
            custCard.Controls.Add(lN);

            _txtName = new RoundedTextBox();
            _txtName.Location = new Point(48, 35); _txtName.Size = new Size(146, 30);
            custCard.Controls.Add(_txtName);

            CleanLabel lF = new CleanLabel();
            lF.Text = "格式"; lF.Font = UiFonts.Tiny; lF.ForeColor = Palette.Muted;
            lF.Location = new Point(208, 36); lF.Size = new Size(34, 28);
            custCard.Controls.Add(lF);

            _ddFmt = new ModernDropdown();
            _ddFmt.Location = new Point(242, 35); _ddFmt.Size = new Size(174, 30);
            _ddFmt.SetItems(new string[] { "JSON (mcpServers)", "TOML (mcp_servers)" }, 0);
            custCard.Controls.Add(_ddFmt);

            PillButton btnAddCust = new PillButton();
            btnAddCust.Text = "添加"; btnAddCust.Font = UiFonts.Small; btnAddCust.Radius = 9;
            btnAddCust.FillColor = Palette.CardBg; btnAddCust.HoverColor = Palette.SurfaceHover;
            btnAddCust.BorderColor = Palette.BorderStrong; btnAddCust.TextColor = Palette.Ink;
            btnAddCust.Location = new Point(428, 35); btnAddCust.Size = new Size(86, 30);
            btnAddCust.Click += delegate { AddAndInstallCustom(); };
            custCard.Controls.Add(btnAddCust);

            CleanLabel lP = new CleanLabel();
            lP.Text = "配置"; lP.Font = UiFonts.Tiny; lP.ForeColor = Palette.Muted;
            lP.Location = new Point(14, 71); lP.Size = new Size(34, 28);
            custCard.Controls.Add(lP);

            _txtPath = new RoundedTextBox();
            _txtPath.Location = new Point(48, 70); _txtPath.Size = new Size(368, 30);
            custCard.Controls.Add(_txtPath);

            PillButton btnBrowse = new PillButton();
            btnBrowse.Text = "浏览"; btnBrowse.Font = UiFonts.Small; btnBrowse.Radius = 9;
            btnBrowse.Location = new Point(428, 70); btnBrowse.Size = new Size(86, 30);
            btnBrowse.Click += delegate
            {
                using (OpenFileDialog dlg = new OpenFileDialog())
                {
                    dlg.CheckFileExists = false;
                    dlg.Filter = "MCP 配置文件 (*.json;*.toml)|*.json;*.toml|所有文件 (*.*)|*.*";
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        _txtPath.Text = dlg.FileName;
                        _ddFmt.SelectedIndex = dlg.FileName.EndsWith(".toml", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    }
                }
            };
            custCard.Controls.Add(btnBrowse);

            _lblStatus = new CleanLabel();
            _lblStatus.Text = ""; _lblStatus.Font = UiFonts.Tiny; _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Location = new Point(24, 450); _lblStatus.Size = new Size(528, 20);
            Controls.Add(_lblStatus);

            Panel footLine = new Panel();
            footLine.BackColor = Palette.BorderSubtle;
            footLine.Location = new Point(24, 474); footLine.Size = new Size(528, 1);
            Controls.Add(footLine);

            int by = 486;
            PillButton btnCopyPrompt = new PillButton();
            btnCopyPrompt.Text = "复制提示词"; btnCopyPrompt.Font = UiFonts.Small; btnCopyPrompt.Radius = 9;
            btnCopyPrompt.Location = new Point(24, by); btnCopyPrompt.Size = new Size(92, 33);
            btnCopyPrompt.Click += delegate { CopyGuidePrompt(); };
            Controls.Add(btnCopyPrompt);

            PillButton btnCopyJson = new PillButton();
            btnCopyJson.Text = "复制 JSON"; btnCopyJson.Font = UiFonts.Small; btnCopyJson.Radius = 9;
            btnCopyJson.Location = new Point(124, by); btnCopyJson.Size = new Size(90, 33);
            btnCopyJson.Click += delegate { CopySnippet("json"); };
            Controls.Add(btnCopyJson);

            PillButton btnCopyToml = new PillButton();
            btnCopyToml.Text = "复制 TOML"; btnCopyToml.Font = UiFonts.Small; btnCopyToml.Radius = 9;
            btnCopyToml.Location = new Point(222, by); btnCopyToml.Size = new Size(90, 33);
            btnCopyToml.Click += delegate { CopySnippet("toml"); };
            Controls.Add(btnCopyToml);

            PillButton btnClose = new PillButton();
            btnClose.Text = isFirstRun ? "稍后" : "关闭"; btnClose.Font = UiFonts.Small; btnClose.Radius = 9;
            btnClose.Location = new Point(372, by); btnClose.Size = new Size(80, 33);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            PillButton btnApply = new PillButton();
            btnApply.Text = AppPaths.IsPythonAvailable() ? "应用" : "安装 Python";
            btnApply.Font = UiFonts.SmallBold; btnApply.Radius = 9;
            btnApply.FillColor = Palette.Primary; btnApply.HoverColor = Palette.PrimaryHover;
            btnApply.PressColor = Palette.PrimaryPress; btnApply.BorderColor = Color.Transparent;
            btnApply.TextColor = Color.White;
            btnApply.Location = new Point(460, by); btnApply.Size = new Size(92, 33);
            btnApply.Click += delegate
            {
                if (!AppPaths.IsPythonAvailable())
                {
                    try { Process.Start(new ProcessStartInfo("https://www.python.org/downloads/") { UseShellExecute = true }); } catch { }
                    return;
                }
                ApplySelected();
            };
            Controls.Add(btnApply);

            ReloadAgents();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyDwmCaption(Handle, Palette.CanvasBg, Palette.Ink, Palette.Border);
        }

        private string RunConnector(string args)
        {
            if (!AppPaths.IsPythonAvailable()) return "{\"ok\":false,\"no_python\":true,\"error\":\"未检测到 Python 3.10+\"}";
            string pyExe, pyPrefix;
            AppPaths.ResolvePythonCommand(out pyExe, out pyPrefix);
            string script = Path.Combine(AppPaths.WorkerDir, "agent_connector.py");
            if (!File.Exists(script)) return "{\"ok\":false,\"error\":\"agent_connector.py not found\"}";
            ProcessStartInfo psi = new ProcessStartInfo(pyExe, pyPrefix + " \"" + script + "\" " + args);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            using (Process p = Process.Start(psi))
            {
                string outTxt = p.StandardOutput.ReadToEnd();
                p.WaitForExit(15000);
                return outTxt;
            }
        }

        private void ReloadAgents()
        {
            _agents.Clear();
            if (!AppPaths.IsPythonAvailable())
            {
                _agentList.SetAgents(_agents);
                _lblStatus.ForeColor = Palette.AmberText;
                _lblStatus.Text = "未检测到 Python 3.10+（本地对话/识图/工具不受影响；点「安装 Python」可启用 MCP）";
                return;
            }
            try
            {
                string raw = RunConnector("scan");
                object parsed = _json.DeserializeObject(raw);
                IList arr = parsed as IList;
                if (arr == null && parsed is Dictionary<string, object>)
                {
                    Dictionary<string, object> pd = (Dictionary<string, object>)parsed;
                    if (pd.ContainsKey("agents")) arr = pd["agents"] as IList;
                }
                if (arr != null)
                {
                    foreach (object item in arr)
                    {
                        Dictionary<string, object> d = item as Dictionary<string, object>;
                        if (d == null) continue;
                        DetectedAgent a = new DetectedAgent();
                        a.Id = d.ContainsKey("id") && d["id"] != null ? d["id"].ToString() : "";
                        a.Name = d.ContainsKey("name") && d["name"] != null ? d["name"].ToString() : a.Id;
                        a.Format = d.ContainsKey("format") && d["format"] != null ? d["format"].ToString() : "json";
                        a.ConfigPath = d.ContainsKey("config_path") && d["config_path"] != null ? d["config_path"].ToString() : "";
                        a.DisplayPath = d.ContainsKey("display_path") && d["display_path"] != null ? d["display_path"].ToString() : a.ConfigPath;
                        a.Installed = d.ContainsKey("installed") && d["installed"] is bool && (bool)d["installed"];
                        a.Connected = d.ContainsKey("connected") && d["connected"] is bool && (bool)d["connected"];
                        a.IsCustom = d.ContainsKey("is_custom") && d["is_custom"] is bool && (bool)d["is_custom"];
                        _agents.Add(a);
                    }
                }
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Palette.RedText;
                _lblStatus.Text = "扫描失败：" + ex.Message;
            }

            _agents.Sort(delegate(DetectedAgent x, DetectedAgent y)
            {
                int sx = (x.Connected ? 2 : (x.Installed ? 1 : 0));
                int sy = (y.Connected ? 2 : (y.Installed ? 1 : 0));
                return sy.CompareTo(sx);
            });
            _agentList.SetAgents(_agents);
        }

        private void ApplySelected()
        {
            int okCnt = 0;
            List<Tuple<DetectedAgent, bool>> states = _agentList.GetCheckedStates();
            foreach (Tuple<DetectedAgent, bool> st in states)
            {
                DetectedAgent a = st.Item1;
                bool isChecked = st.Item2;
                if (a == null) continue;
                if (isChecked && !a.Connected) { RunConnector("install --id \"" + a.Id + "\""); okCnt++; }
                else if (!isChecked && a.Connected) { RunConnector("uninstall --id \"" + a.Id + "\""); }
            }
            ReloadAgents();
            _lblStatus.ForeColor = Palette.Ink;
            _lblStatus.Text = okCnt > 0
                ? string.Format("已接入 {0} 个平台（含一键调用规则），重启对应 Agent 后直接说「调用 LoomC」即可", okCnt)
                : "状态已同步";
        }

        private void AddAndInstallCustom()
        {
            string name = _txtName.Text.Trim();
            string path = _txtPath.Text.Trim();
            string fmt = _ddFmt.SelectedIndex == 1 ? "toml" : "json";
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path))
            {
                _lblStatus.ForeColor = Palette.AmberText;
                _lblStatus.Text = "请填写名称和配置文件路径";
                return;
            }
            string addOut = RunConnector(string.Format("add-custom --name \"{0}\" --path \"{1}\" --format {2}",
                name.Replace("\"", ""), path.Replace("\"", ""), fmt));
            try
            {
                Dictionary<string, object> d = _json.Deserialize<Dictionary<string, object>>(addOut);
                if (d != null && d.ContainsKey("agent") && d["agent"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> ag = (Dictionary<string, object>)d["agent"];
                    if (ag.ContainsKey("id")) RunConnector("install --id \"" + ag["id"].ToString() + "\"");
                }
            }
            catch { }
            _txtName.Text = ""; _txtPath.Text = "";
            ReloadAgents();
            _lblStatus.ForeColor = Palette.Ink;
            _lblStatus.Text = "已添加并写入配置：" + name;
        }

        private void CopyGuidePrompt()
        {
            try
            {
                string raw = RunConnector("prompt");
                Dictionary<string, object> d = _json.Deserialize<Dictionary<string, object>>(raw);
                string txt = (d != null && d.ContainsKey("prompt") && d["prompt"] != null) ? d["prompt"].ToString() : "";
                if (!string.IsNullOrEmpty(txt))
                {
                    Clipboard.SetText(txt);
                    _lblStatus.ForeColor = Palette.Ink;
                    _lblStatus.Text = "已复制 3 行 Agent 引导提示词";
                }
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Palette.RedText;
                _lblStatus.Text = "复制失败：" + ex.Message;
            }
        }

        private void CopySnippet(string fmt)
        {
            try
            {
                string raw = RunConnector("snippet --format " + fmt);
                Dictionary<string, object> d = _json.Deserialize<Dictionary<string, object>>(raw);
                string txt = (d != null && d.ContainsKey("snippet") && d["snippet"] != null) ? d["snippet"].ToString() : raw;
                Clipboard.SetText(txt);
                _lblStatus.ForeColor = Palette.Ink;
                _lblStatus.Text = "已复制 " + fmt.ToUpperInvariant() + " 配置";
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Palette.RedText;
                _lblStatus.Text = "复制失败：" + ex.Message;
            }
        }
    }
}
