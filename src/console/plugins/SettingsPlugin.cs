// Monochrome Settings Modal for LoomC (LoomConsole) (.NET Framework 4.x / C# 5.0).
// Centralizes toggles, dispatch auto-open, backend management, and Agent MCP onboarding.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LoomC
{
    class ParticipationPicker : Control
    {
        private static readonly string[] Labels = new string[] { "轻量", "均衡", "深度" };
        private static readonly string[] Values = new string[] { "light", "balanced", "heavy" };
        private int _selected = 1;
        private int _hover = -1;
        public event Action<string> ValueChanged;

        public string SelectedValue
        {
            get { return Values[_selected]; }
            set
            {
                string v = (value ?? "balanced").Trim().ToLowerInvariant();
                int idx = 1;
                for (int i = 0; i < Values.Length; i++) if (Values[i] == v) { idx = i; break; }
                if (_selected != idx) { _selected = idx; Invalidate(); }
            }
        }

        public ParticipationPicker()
        {
            Size = new Size(138, 26);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        private int HitIndex(int x)
        {
            int segW = Math.Max(1, Width / 3);
            int idx = x / segW;
            if (idx < 0) idx = 0;
            if (idx > 2) idx = 2;
            return idx;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitIndex(e.X);
            if (_hover != h) { _hover = h; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { if (_hover != -1) { _hover = -1; Invalidate(); } base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int idx = HitIndex(e.X);
                if (idx != _selected)
                {
                    _selected = idx;
                    Invalidate();
                    Action<string> cb = ValueChanged;
                    if (cb != null) cb(Values[_selected]);
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.FlatSurface);

            RectangleF outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath op = Gfx.RoundRect(outer, 8f))
            using (SolidBrush ob = new SolidBrush(Palette.Surface))
            using (Pen pen = new Pen(Palette.Border, 1f))
            {
                g.FillPath(ob, op);
                g.DrawPath(pen, op);
            }

            float segW = (Width - 4f) / 3f;
            for (int i = 0; i < 3; i++)
            {
                RectangleF sr = new RectangleF(2f + i * segW, 2f, segW, Height - 4f);
                bool sel = (i == _selected);
                if (sel)
                {
                    using (GraphicsPath sp = Gfx.RoundRect(sr, 6f))
                    using (SolidBrush sb = new SolidBrush(Palette.Primary))
                        g.FillPath(sb, sp);
                }
                else if (i == _hover)
                {
                    using (GraphicsPath sp = Gfx.RoundRect(sr, 6f))
                    using (SolidBrush sb = new SolidBrush(Palette.SurfaceHover))
                        g.FillPath(sb, sp);
                }
                UiText.Draw(g, Labels[i], sel ? UiFonts.TinyBold : UiFonts.Tiny, sr,
                    sel ? Palette.OnPrimary : Palette.Muted, StringAlignment.Center, StringAlignment.Center, false);
            }
        }
    }
    class SettingsLinkRow : Control
    {
        public string Title { get; set; }
        public string ValueText { get; set; }
        public bool ShowDivider { get; set; }
        private float _hoverT = 0f;

        public SettingsLinkRow()
        {
            Title = "";
            ValueText = "";
            ShowDivider = true;
            Cursor = Cursors.Hand;
            Size = new Size(408, 42);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        private void AnimateHover(float target)
        {
            float start = _hoverT;
            if (!IsHandleCreated) { _hoverT = target; Invalidate(); return; }
            AnimClock.Run(this, 100, delegate(float t) { _hoverT = start + (target - start) * t; Invalidate(); }, null);
        }

        protected override void OnMouseEnter(EventArgs e) { AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { AnimateHover(0f); base.OnMouseLeave(e); }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.FlatSurface);

            if (_hoverT > 0.01f)
            {
                RectangleF hr = new RectangleF(2f, 2f, Width - 4f, Height - 4f);
                Color fill = AnimClock.LerpColor(Palette.FlatSurface, Palette.SurfaceHover, _hoverT);
                using (GraphicsPath hp = Gfx.RoundRect(hr, 8f))
                using (SolidBrush hb = new SolidBrush(fill))
                    g.FillPath(hb, hp);
            }

            UiText.Draw(g, Title, UiFonts.SmallBold, new RectangleF(12, 0, 180, Height),
                Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);
            if (!string.IsNullOrEmpty(ValueText))
            {
                UiText.Draw(g, ValueText, UiFonts.Small, new RectangleF(160, 0, Width - 192, Height),
                    Palette.Muted, StringAlignment.Far, StringAlignment.Center, true);
            }
            UiIcons.Draw(g, UiIcon.ChevronRight, new RectangleF(Width - 22, (Height - 12) / 2f, 12, 12), Palette.Subtle);

            if (ShowDivider)
            {
                using (Pen dp = new Pen(Palette.BorderSubtle, 1f))
                    g.DrawLine(dp, 12, Height - 1, Width - 12, Height - 1);
            }
        }
    }

    class SettingsDialog : Form
    {
        private ConsolePrefs _prefs;
        private Action _onPrefsChanged;
        private RoundedTextBox _searxngBox;
        private static readonly object _syncConfigLock = new object();
        public string RequestedAction { get; private set; } // "backends", "connect", "webui", or null

        public SettingsDialog(ConsolePrefs prefs, string backendSummary, string webUrl, bool hasStopCmd, Action onPrefsChanged)
        {
            _prefs = prefs;
            _onPrefsChanged = onPrefsChanged;
            RequestedAction = null;

            Text = "设置";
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

            int y = 16;

            // Section 1: 对话与协作
            AddSectionLabel("对话与协作", 22, y);
            y += 20;

            RoundPanel sec1 = MakeSectionCard(22, y, 416, 390);
            Controls.Add(sec1);
            AddParticipationRow(sec1, 3, true);
            AddWorkerReasoningRow(sec1, 49, true);
            AddTimeoutRow(sec1, 91, true);
            AddJobRetentionRow(sec1, 133, true);
            AddSwitchRow(sec1, 175, "严格工作区模式（禁用 run_command）", "工作区内禁止执行 Shell 命令", _prefs.StrictWorkspaceNoShell, true, delegate(bool v)
            {
                _prefs.StrictWorkspaceNoShell = v;
                SaveAndNotify();
            });
            AddSwitchRow(sec1, 217, "工单协议", "", _prefs.WorkerMode, true, delegate(bool v)
            {
                _prefs.WorkerMode = v;
                SaveAndNotify();
            });
            AddSwitchRow(sec1, 259, "先复述计划", "", _prefs.PlanFirst, true, delegate(bool v)
            {
                _prefs.PlanFirst = v;
                SaveAndNotify();
            });
            AddSwitchRow(sec1, 301, "派单时自动打开控制台", "Agent 派发工单时静默弹出（不抢输入焦点）", _prefs.AutoOpenOnDispatch, true, delegate(bool v)
            {
                _prefs.AutoOpenOnDispatch = v;
                SaveAndNotify();
            });
            AddSwitchRow(sec1, 343, "Enter 直接发送", "Shift+Enter 换行", _prefs.EnterToSend, false, delegate(bool v)
            {
                _prefs.EnterToSend = v;
                SaveAndNotify();
            });
            y += sec1.Height + 12;

            // Section 2: 界面与服务
            AddSectionLabel("界面与服务", 22, y);
            y += 20;

            int sec2H = hasStopCmd ? 178 : 134;
            RoundPanel sec2 = MakeSectionCard(22, y, 416, sec2H);
            Controls.Add(sec2);
            AddThemeRow(sec2, 3, true);
            AddSwitchRow(sec2, 46, "显示用量统计", "", _prefs.ShowUsage, true, delegate(bool v)
            {
                _prefs.ShowUsage = v;
                SaveAndNotify();
            });
            AddSearxngRow(sec2, 88, hasStopCmd);
            if (hasStopCmd)
            {
                AddSwitchRow(sec2, 132, "关闭窗口自动停服", "", _prefs.StopOnClose, false, delegate(bool v)
                {
                    _prefs.StopOnClose = v;
                    SaveAndNotify();
                });
            }
            y += sec2.Height + 14;

            // Section 3: 系统
            AddSectionLabel("系统", 22, y);
            y += 20;

            bool showWeb = !string.IsNullOrEmpty(webUrl);
            int sec3H = showWeb ? 138 : 94;
            RoundPanel sec3 = MakeSectionCard(22, y, 416, sec3H);
            Controls.Add(sec3);

            SettingsLinkRow rBackend = new SettingsLinkRow();
            rBackend.Title = "本地 AI 后端";
            rBackend.ValueText = backendSummary ?? "自动识别";
            rBackend.Location = new Point(4, 4);
            rBackend.Size = new Size(408, 42);
            rBackend.ShowDivider = true;
            rBackend.Click += delegate { RequestedAction = "backends"; DialogResult = DialogResult.OK; Close(); };
            sec3.Controls.Add(rBackend);

            SettingsLinkRow rAgent = new SettingsLinkRow();
            rAgent.Title = "Agent 平台接入";
            string mm = (_prefs != null && !string.IsNullOrEmpty(_prefs.McpMode)) ? _prefs.McpMode : "auto";
            rAgent.ValueText = mm == "native" ? "MCP · 原生" : (mm == "python" ? "MCP · Python" : "MCP · 自动");
            rAgent.Location = new Point(4, 48);
            rAgent.Size = new Size(408, 42);
            rAgent.ShowDivider = showWeb;
            rAgent.Click += delegate { RequestedAction = "connect"; DialogResult = DialogResult.OK; Close(); };
            sec3.Controls.Add(rAgent);

            if (showWeb)
            {
                SettingsLinkRow rWeb = new SettingsLinkRow();
                rWeb.Title = "服务监控页面";
                rWeb.ValueText = webUrl.Replace("http://", "").Replace("https://", "");
                rWeb.Location = new Point(4, 92);
                rWeb.Size = new Size(408, 42);
                rWeb.ShowDivider = false;
                rWeb.Click += delegate { RequestedAction = "webui"; DialogResult = DialogResult.OK; Close(); };
                sec3.Controls.Add(rWeb);
            }

            Panel footLine = new Panel();
            footLine.BackColor = Palette.BorderSubtle;
            footLine.Location = new Point(22, sec3.Bottom + 16);
            footLine.Size = new Size(416, 1);
            Controls.Add(footLine);

            PillButton btnDone = new PillButton();
            btnDone.Text = "完成";
            btnDone.Font = UiFonts.SmallBold;
            btnDone.Radius = 9;
            btnDone.FillColor = Palette.Primary;
            btnDone.HoverColor = Palette.PrimaryHover;
            btnDone.PressColor = Palette.PrimaryPress;
            btnDone.BorderColor = Color.Transparent;
            btnDone.TextColor = Palette.OnPrimary;
            btnDone.Size = new Size(84, 33);
            btnDone.Location = new Point(438 - 84, sec3.Bottom + 28);
            btnDone.Click += delegate { Close(); };
            Controls.Add(btnDone);

            ClientSize = new Size(460, btnDone.Bottom + 18);
        }

        private void AddSectionLabel(string text, int x, int y)
        {
            CleanLabel l = new CleanLabel();
            l.Text = text;
            l.Font = UiFonts.TinyBold;
            l.ForeColor = Palette.Muted;
            l.Location = new Point(x + 2, y);
            l.Size = new Size(200, 16);
            Controls.Add(l);
        }

        private RoundPanel MakeSectionCard(int x, int y, int w, int h)
        {
            RoundPanel p = new RoundPanel();
            p.Radius = 12;
            p.FillColor = Palette.FlatSurface;
            p.BorderColor = Palette.Border;
            p.TopHighlight = true;
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            return p;
        }

        private void AddSearxngRow(RoundPanel parent, int topY, bool divider)
        {
            CleanLabel title = new CleanLabel();
            title.Text = "SearXNG 端点";
            title.Font = UiFonts.Small;
            title.ForeColor = Palette.Ink;
            title.BackColor = Palette.FlatSurface;
            title.Location = new Point(14, topY + 10);
            title.Size = new Size(106, 20);
            parent.Controls.Add(title);

            RoundedTextBox tb = new RoundedTextBox();
            _searxngBox = tb;
            tb.Location = new Point(124, topY + 6);
            tb.Size = new Size(278, 28);
            tb.Text = _prefs != null ? (_prefs.SearxngUrl ?? "") : "";
            tb.InnerBox.Leave += delegate { CommitSearxngUrl(); };
            parent.Controls.Add(tb);

            if (divider)
            {
                Panel line = new Panel();
                line.BackColor = Palette.BorderSubtle;
                line.Location = new Point(14, topY + 41);
                line.Size = new Size(388, 1);
                parent.Controls.Add(line);
            }
        }

        private void AddThemeRow(RoundPanel parent, int topY, bool divider)
        {
            int rowH = 42;
            CleanLabel t = new CleanLabel();
            t.Text = "外观主题";
            t.Font = UiFonts.SmallBold;
            t.ForeColor = Palette.Ink;
            t.Location = new Point(16, topY + 1);
            t.Size = new Size(210, rowH - 2);
            parent.Controls.Add(t);

            bool isLight = string.Equals(_prefs.Theme, "light", StringComparison.OrdinalIgnoreCase);
            ModernDropdown dd = new ModernDropdown();
            dd.Font = UiFonts.Tiny;
            dd.Size = new Size(124, 26);
            dd.Location = new Point(parent.Width - dd.Width - 16, topY + (rowH - 26) / 2);
            dd.SetItems(new string[] { "曜石暗黑", "瓷白浅色" }, isLight ? 1 : 0);
            dd.SelectedIndexChanged += delegate
            {
                _prefs.Theme = (dd.SelectedIndex == 1) ? "light" : "dark";
                SaveAndNotify();
                RefreshDialogTheme(this);
            };
            parent.Controls.Add(dd);

            if (divider)
            {
                Panel line = new Panel();
                line.BackColor = Palette.BorderSubtle;
                line.Location = new Point(16, topY + rowH - 1);
                line.Size = new Size(parent.Width - 32, 1);
                parent.Controls.Add(line);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyDwmCaption(Handle, Palette.CanvasBg, Palette.Ink, Palette.Border);
        }

        private void AddSwitchRow(RoundPanel parent, int topY, string title, string sub, bool initial, bool divider, Action<bool> onChange)
        {
            int rowH = 42;
            if (string.IsNullOrEmpty(sub))
            {
                CleanLabel t = new CleanLabel();
                t.Text = title;
                t.Font = UiFonts.SmallBold;
                t.ForeColor = Palette.Ink;
                t.Location = new Point(16, topY + 1);
                t.Size = new Size(300, rowH - 2);
                parent.Controls.Add(t);
            }
            else
            {
                CleanLabel t = new CleanLabel();
                t.Text = title;
                t.Font = UiFonts.SmallBold;
                t.ForeColor = Palette.Ink;
                t.Location = new Point(16, topY + 5);
                t.Size = new Size(300, 17);
                parent.Controls.Add(t);

                CleanLabel s = new CleanLabel();
                s.Text = sub;
                s.Font = UiFonts.Tiny;
                s.ForeColor = Palette.Muted;
                s.Location = new Point(16, topY + 22);
                s.Size = new Size(300, 15);
                parent.Controls.Add(s);
            }

            PillSwitch sw = new PillSwitch();
            sw.Size = new Size(38, 22);
            sw.Location = new Point(parent.Width - 54, topY + (rowH - 22) / 2);
            sw.Checked = initial;
            sw.CheckedChanged += delegate { if (onChange != null) onChange(sw.Checked); };
            parent.Controls.Add(sw);

            if (divider)
            {
                Panel line = new Panel();
                line.BackColor = Palette.BorderSubtle;
                line.Location = new Point(16, topY + rowH - 1);
                line.Size = new Size(parent.Width - 32, 1);
                parent.Controls.Add(line);
            }
        }

        private void AddParticipationRow(RoundPanel parent, int topY, bool divider)
        {
            CleanLabel t = new CleanLabel();
            t.Text = "LoomC 参与度";
            t.Font = UiFonts.SmallBold;
            t.ForeColor = Palette.Ink;
            t.Location = new Point(16, topY + 6);
            t.Size = new Size(220, 17);
            parent.Controls.Add(t);

            CleanLabel s = new CleanLabel();
            s.Text = "调节所有 Agent 派单给本地 AI 的积极度";
            s.Font = UiFonts.Tiny;
            s.ForeColor = Palette.Muted;
            s.Location = new Point(16, topY + 23);
            s.Size = new Size(240, 15);
            parent.Controls.Add(s);

            ParticipationPicker picker = new ParticipationPicker();
            picker.Location = new Point(parent.Width - picker.Width - 16, topY + 9);
            picker.SelectedValue = _prefs.ParticipationLevel;
            picker.ValueChanged += delegate(string val)
            {
                _prefs.ParticipationLevel = val;
                SaveAndNotify();
                SyncAgentRulesBackground(val);
            };
            parent.Controls.Add(picker);

            if (divider)
            {
                Panel line = new Panel();
                line.BackColor = Palette.BorderSubtle;
                line.Location = new Point(16, topY + 45);
                line.Size = new Size(parent.Width - 32, 1);
                parent.Controls.Add(line);
            }
        }

        private void AddWorkerReasoningRow(RoundPanel parent, int topY, bool divider)
        {
            int rowH = 42;
            CleanLabel t = new CleanLabel();
            t.Text = "工单默认思考深度";
            t.Font = UiFonts.SmallBold;
            t.ForeColor = Palette.Ink;
            t.Location = new Point(16, topY + 5);
            t.Size = new Size(210, 17);
            parent.Controls.Add(t);

            CleanLabel s = new CleanLabel();
            s.Text = "Agent 未指定思考深度时的默认值";
            s.Font = UiFonts.Tiny;
            s.ForeColor = Palette.Muted;
            s.Location = new Point(16, topY + 22);
            s.Size = new Size(245, 15);
            parent.Controls.Add(s);

            string[] vals = new string[] { "none", "low", "medium", "high", "xhigh" };
            string[] labels = new string[] { "关闭 (none)", "低 (推荐)", "中 (medium)", "高 (high)", "极高 (xhigh)" };
            string cur = (_prefs.WorkerReasoningEffort ?? "low").Trim().ToLowerInvariant();
            int selIdx = 1;
            for (int i = 0; i < vals.Length; i++) if (vals[i] == cur) { selIdx = i; break; }

            ModernDropdown dd = new ModernDropdown();
            dd.Font = UiFonts.Tiny;
            dd.Size = new Size(124, 26);
            dd.Location = new Point(parent.Width - dd.Width - 16, topY + (rowH - 26) / 2);
            dd.SetItems(labels, selIdx);
            dd.SelectedIndexChanged += delegate
            {
                int idx = Math.Max(0, Math.Min(vals.Length - 1, dd.SelectedIndex));
                _prefs.WorkerReasoningEffort = vals[idx];
                SaveAndNotify();
            };
            parent.Controls.Add(dd);

            if (divider)
            {
                Panel line = new Panel();
                line.BackColor = Palette.BorderSubtle;
                line.Location = new Point(16, topY + rowH - 1);
                line.Size = new Size(parent.Width - 32, 1);
                parent.Controls.Add(line);
            }
        }

        private void AddTimeoutRow(RoundPanel parent, int topY, bool divider)
        {
            int rowH = 42;
            CleanLabel t = new CleanLabel();
            t.Text = "单次工单超时";
            t.Font = UiFonts.SmallBold;
            t.ForeColor = Palette.Ink;
            t.Location = new Point(16, topY + 5);
            t.Size = new Size(210, 17);
            parent.Controls.Add(t);

            CleanLabel s = new CleanLabel();
            s.Text = "超时自动中止，防止本地模型卡死";
            s.Font = UiFonts.Tiny;
            s.ForeColor = Palette.Muted;
            s.Location = new Point(16, topY + 22);
            s.Size = new Size(245, 15);
            parent.Controls.Add(s);

            int[] secVals = new int[] { 120, 300, 600, 1800 };
            string[] labels = new string[] { "2 分钟", "5 分钟（推荐）", "10 分钟", "30 分钟" };
            int selIdx = 1;
            for (int i = 0; i < secVals.Length; i++) if (secVals[i] == _prefs.WorkerTimeoutSec) { selIdx = i; break; }

            ModernDropdown dd = new ModernDropdown();
            dd.Font = UiFonts.Tiny;
            dd.Size = new Size(124, 26);
            dd.Location = new Point(parent.Width - dd.Width - 16, topY + (rowH - 26) / 2);
            dd.SetItems(labels, selIdx);
            dd.SelectedIndexChanged += delegate
            {
                int idx = Math.Max(0, Math.Min(secVals.Length - 1, dd.SelectedIndex));
                _prefs.WorkerTimeoutSec = secVals[idx];
                SaveAndNotify();
                SyncAgentConfigsBackground(_prefs.McpMode);
            };
            parent.Controls.Add(dd);

            if (divider)
            {
                Panel line = new Panel();
                line.BackColor = Palette.BorderSubtle;
                line.Location = new Point(16, topY + rowH - 1);
                line.Size = new Size(parent.Width - 32, 1);
                parent.Controls.Add(line);
            }
        }

        private void AddJobRetentionRow(RoundPanel parent, int topY, bool divider)
        {
            int rowH = 42;
            CleanLabel t = new CleanLabel();
            t.Text = "工单自动清理";
            t.Font = UiFonts.SmallBold;
            t.ForeColor = Palette.Ink;
            t.Location = new Point(16, topY + 5);
            t.Size = new Size(210, 17);
            parent.Controls.Add(t);

            CleanLabel s = new CleanLabel();
            s.Text = "超期已完结工单自动处理（保留省流统计）";
            s.Font = UiFonts.Tiny;
            s.ForeColor = Palette.Muted;
            s.Location = new Point(16, topY + 22);
            s.Size = new Size(245, 15);
            parent.Controls.Add(s);

            string[] labels = new string[] { "30 天后清理", "7 天后清理", "30 天仅瘦身", "永久保留" };
            int selIdx = 0;
            if (_prefs.JobRetentionDays <= 0) selIdx = 3;
            else if (_prefs.JobRetentionDays <= 7 && !_prefs.JobRetentionSlimOnly) selIdx = 1;
            else if (_prefs.JobRetentionSlimOnly) selIdx = 2;
            else selIdx = 0;

            ModernDropdown dd = new ModernDropdown();
            dd.Font = UiFonts.Tiny;
            dd.Size = new Size(124, 26);
            dd.Location = new Point(parent.Width - dd.Width - 16, topY + (rowH - 26) / 2);
            dd.SetItems(labels, selIdx);
            dd.SelectedIndexChanged += delegate
            {
                if (dd.SelectedIndex == 0) { _prefs.JobRetentionDays = 30; _prefs.JobRetentionSlimOnly = false; }
                else if (dd.SelectedIndex == 1) { _prefs.JobRetentionDays = 7; _prefs.JobRetentionSlimOnly = false; }
                else if (dd.SelectedIndex == 2) { _prefs.JobRetentionDays = 30; _prefs.JobRetentionSlimOnly = true; }
                else { _prefs.JobRetentionDays = 0; _prefs.JobRetentionSlimOnly = false; }
                SaveAndNotify();
            };
            parent.Controls.Add(dd);

            if (divider)
            {
                Panel line = new Panel();
                line.BackColor = Palette.BorderSubtle;
                line.Location = new Point(16, topY + rowH - 1);
                line.Size = new Size(parent.Width - 32, 1);
                parent.Controls.Add(line);
            }
        }

        private void CommitSearxngUrl()
        {
            if (_prefs == null || _searxngBox == null || _searxngBox.IsDisposed) return;
            string v = (_searxngBox.Text ?? "").Trim();
            if (!string.Equals(_prefs.SearxngUrl ?? "", v, StringComparison.Ordinal))
            {
                _prefs.SearxngUrl = v;
                SaveAndNotify();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CommitSearxngUrl();
            base.OnFormClosing(e);
        }

        private static void SyncAgentRulesBackground(string level)
        {
            Task.Run(delegate
            {
                lock (_syncConfigLock)
                {
                    try
                    {
                        AgentConfigWriter.SyncAllConnectedRules(null, AppPaths.PrefsPath, level);
                    }
                    catch { }
                }
            });
        }

        private static void SyncAgentConfigsBackground(string mcpMode)
        {
            Task.Run(delegate
            {
                lock (_syncConfigLock)
                {
                    try
                    {
                        AgentConfigWriter.ReconfigureConnectedAgents(mcpMode, null, AppPaths.PrefsPath);
                    }
                    catch { }
                }
            });
        }

        private void RefreshDialogTheme(Control root)
        {
            BackColor = Palette.CanvasBg;
            Native.ApplyDwmCaption(Handle, Palette.CanvasBg, Palette.Ink, Palette.Border);
            ApplyThemeRecursive(root);
            Invalidate(true);
        }

        private static void ApplyThemeRecursive(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                RoundPanel rp = c as RoundPanel;
                if (rp != null) { rp.FillColor = Palette.FlatSurface; rp.BorderColor = Palette.Border; }
                else if (c is PillButton)
                {
                    PillButton pb = (PillButton)c;
                    pb.FillColor = Palette.Primary; pb.HoverColor = Palette.PrimaryHover; pb.PressColor = Palette.PrimaryPress;
                    pb.TextColor = Palette.OnPrimary;
                }
                else if (c is ModernDropdown)
                {
                    ModernDropdown md = (ModernDropdown)c;
                    md.FillColor = Palette.CardBg; md.BorderColor = Palette.Border;
                }
                else if (c is CleanLabel)
                {
                    CleanLabel cl = (CleanLabel)c;
                    cl.ForeColor = (cl.Font == UiFonts.SmallBold || cl.Font == UiFonts.Heading) ? Palette.Ink : Palette.Muted;
                    if (cl.Parent is RoundPanel) cl.BackColor = Palette.FlatSurface;
                }
                else if (c is RoundedTextBox)
                {
                    RoundedTextBox rtb = (RoundedTextBox)c;
                    rtb.BackColor = Palette.CardBg;
                    if (rtb.InnerBox != null)
                    {
                        rtb.InnerBox.BackColor = Palette.CardBg;
                        rtb.InnerBox.ForeColor = Palette.Ink;
                    }
                }
                else if (c is Panel && c.Height <= 2)
                {
                    c.BackColor = Palette.BorderSubtle;
                }
                if (c.HasChildren) ApplyThemeRecursive(c);
                c.Invalidate();
            }
        }

        private void SaveAndNotify()
        {
            ConsolePrefs.Save(_prefs);
            if (_onPrefsChanged != null) _onPrefsChanged();
        }
    }
}
