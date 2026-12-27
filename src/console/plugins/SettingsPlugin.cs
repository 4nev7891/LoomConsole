// Monochrome Settings Modal for LocalAI Console (.NET Framework 4.x / C# 5.0).
// Centralizes toggles, dispatch auto-open, backend management, and Agent MCP onboarding.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QwenBasaltConsole
{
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

            int y = 20;

            // Section 1: 对话与协作
            AddSectionLabel("对话与协作", 22, y);
            y += 20;

            RoundPanel sec1 = MakeSectionCard(22, y, 416, 176);
            Controls.Add(sec1);
            AddSwitchRow(sec1, 3, "工单协议", "", _prefs.WorkerMode, true, delegate(bool v)
            {
                _prefs.WorkerMode = v;
                SaveAndNotify();
            });
            AddSwitchRow(sec1, 45, "先复述计划", "", _prefs.PlanFirst, true, delegate(bool v)
            {
                _prefs.PlanFirst = v;
                SaveAndNotify();
            });
            AddSwitchRow(sec1, 87, "派单时自动打开控制台", "Agent 派发工单时自动聚焦", _prefs.AutoOpenOnDispatch, true, delegate(bool v)
            {
                _prefs.AutoOpenOnDispatch = v;
                SaveAndNotify();
            });
            AddSwitchRow(sec1, 129, "Enter 直接发送", "Shift+Enter 换行", _prefs.EnterToSend, false, delegate(bool v)
            {
                _prefs.EnterToSend = v;
                SaveAndNotify();
            });
            y += sec1.Height + 14;

            // Section 2: 界面与服务
            AddSectionLabel("界面与服务", 22, y);
            y += 20;

            int sec2H = hasStopCmd ? 92 : 48;
            RoundPanel sec2 = MakeSectionCard(22, y, 416, sec2H);
            Controls.Add(sec2);
            AddSwitchRow(sec2, 3, "显示用量统计", "", _prefs.ShowUsage, hasStopCmd, delegate(bool v)
            {
                _prefs.ShowUsage = v;
                SaveAndNotify();
            });
            if (hasStopCmd)
            {
                AddSwitchRow(sec2, 46, "关闭窗口自动停服", "", _prefs.StopOnClose, false, delegate(bool v)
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
            rAgent.ValueText = "MCP";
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
            btnDone.TextColor = Color.White;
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
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            return p;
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

        private void SaveAndNotify()
        {
            ConsolePrefs.Save(_prefs);
            if (_onPrefsChanged != null) _onPrefsChanged();
        }
    }
}
