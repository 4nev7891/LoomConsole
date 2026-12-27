// Plug-and-Play Local AI Backend Discovery & Switcher Modal (C# 5.0 / .NET Framework 4.x).
// Single-HWND smooth-scrolling list, monochrome v8 rounded design, zero hardcoded paths.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace QwenBasaltConsole
{
    class DiscoveredBackend
    {
        public string Id;
        public string DisplayName;
        public string Engine;
        public string BaseUrl;
        public string ModelAlias;
        public List<string> Models;
        public bool Reachable;
        public bool Loaded;
        public bool Installed;
        public bool IsSaved;
        public bool IsActive;
        public bool SupportsReasoning;

        public DiscoveredBackend()
        {
            Id = ""; DisplayName = ""; Engine = "openai"; BaseUrl = ""; ModelAlias = "auto";
            Models = new List<string>();
        }
    }

    class BackendListControl : Control
    {
        private List<DiscoveredBackend> _items = new List<DiscoveredBackend>();
        private int _selectedIdx = -1;
        private int _hoverIdx = -1;
        private float _scrollY = 0f;
        private float _targetScrollY = 0f;
        private bool _draggingThumb = false;
        private int _dragStartY = 0;
        private float _dragStartScroll = 0f;
        private const int RowHeight = 56;
        private const int RowGap = 6;
        private const int RowStep = 62;

        public event Action<DiscoveredBackend> SelectionChanged;

        public DiscoveredBackend SelectedItem
        {
            get { return (_selectedIdx >= 0 && _selectedIdx < _items.Count) ? _items[_selectedIdx] : null; }
        }

        public BackendListControl()
        {
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetItems(List<DiscoveredBackend> items)
        {
            _items = items ?? new List<DiscoveredBackend>();
            _selectedIdx = -1;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsActive) { _selectedIdx = i; break; }
            }
            if (_selectedIdx < 0 && _items.Count > 0) _selectedIdx = 0;
            _hoverIdx = -1;
            _scrollY = 0f;
            _targetScrollY = 0f;
            Invalidate();
            FireSelection();
        }

        private void FireSelection()
        {
            Action<DiscoveredBackend> h = SelectionChanged;
            if (h != null) h(SelectedItem);
        }

        private float TotalH() { return _items.Count == 0 ? 0f : (_items.Count * RowStep - RowGap); }
        private float MaxScroll() { return Math.Max(0f, TotalH() - Height); }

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
            float total = TotalH();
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
            if (idx < 0 || idx >= _items.Count) return -1;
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
                float total = Math.Max(1f, TotalH());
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

        protected override void OnMouseLeave(EventArgs e)
        {
            if (!_draggingThumb && _hoverIdx != -1) { _hoverIdx = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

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
            if (idx >= 0)
            {
                _selectedIdx = idx;
                Invalidate();
                FireSelection();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_draggingThumb) { _draggingThumb = false; Capture = false; }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.CanvasBg);

            if (_items.Count == 0)
            {
                UiText.Draw(g, "正在扫描本机推理引擎…", UiFonts.Small, new RectangleF(0, 24, Width, 30),
                    Palette.Subtle, StringAlignment.Center, StringAlignment.Center, false);
                return;
            }

            RectangleF thumb = GetThumbRect();
            float rowW = thumb.IsEmpty ? (Width - 1f) : (Width - 11f);
            float sy = _scrollY;

            for (int i = 0; i < _items.Count; i++)
            {
                float ry = i * RowStep - sy;
                if (ry + RowHeight < 0f) continue;
                if (ry > Height) break;

                DiscoveredBackend b = _items[i];
                bool sel = (i == _selectedIdx);
                bool hov = (i == _hoverIdx);

                RectangleF card = new RectangleF(0.5f, ry + 0.5f, Math.Max(40f, rowW - 1f), RowHeight - 1f);
                Color fill = sel ? Palette.FlatSurface : (hov ? Palette.RowHover : Palette.CardBg);
                Color bc = sel ? Palette.BorderFocus : (hov ? Palette.BorderStrong : Palette.Border);
                using (GraphicsPath cp = Gfx.RoundRect(card, 11f))
                {
                    using (SolidBrush cb = new SolidBrush(fill)) g.FillPath(cb, cp);
                    using (Pen pen = new Pen(bc, sel ? 1.4f : 1f)) g.DrawPath(pen, cp);
                }

                // Online status dot
                Color dotCol = b.Reachable ? Palette.GreenDot : (b.Installed ? Palette.AmberDot : Palette.Subtle);
                UiIcons.Draw(g, UiIcon.Dot, new RectangleF(card.X + 14f, card.Y + 14f, 7f, 7f), dotCol);

                float tx = card.X + 29f;
                float tw = Math.Max(40f, card.Width - 122f);
                UiText.Draw(g, b.DisplayName, UiFonts.SmallBold, new RectangleF(tx, card.Y + 8f, tw, 19f),
                    Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);

                string mNote = b.Models.Count > 0 ? string.Format(" · {0} 个模型", b.Models.Count) : "";
                string sub = string.Format("{0} · {1}{2}", b.Engine, b.BaseUrl, mNote);
                UiText.Draw(g, sub, UiFonts.Tiny, new RectangleF(tx, card.Y + 29f, tw, 16f),
                    Palette.Muted, StringAlignment.Near, StringAlignment.Center, true);

                // Full-capsule badge
                string badgeTxt = b.IsActive ? "当前使用" : (b.Reachable ? "在线" : (b.Installed ? "未启动" : "离线"));
                float bw = b.IsActive ? 68f : 56f;
                RectangleF badge = new RectangleF(card.Right - bw - 12f, card.Y + (card.Height - 22f) / 2f, bw, 22f);
                Color bFill = b.IsActive ? Color.FromArgb(236, 236, 240) : (b.Reachable ? Palette.Surface : Palette.FlatSurface);
                Color bText = b.IsActive ? Palette.Ink : (b.Reachable ? Palette.InkBody : Palette.Subtle);
                using (GraphicsPath bp = Gfx.RoundRect(badge, 11f))
                using (SolidBrush bb = new SolidBrush(bFill))
                    g.FillPath(bb, bp);
                UiText.Draw(g, badgeTxt, UiFonts.Tiny, badge, bText, StringAlignment.Center, StringAlignment.Center, false);
            }

            if (!thumb.IsEmpty)
            {
                using (GraphicsPath tp = Gfx.RoundRect(thumb, 2f))
                using (SolidBrush tb = new SolidBrush(Palette.BorderStrong))
                    g.FillPath(tb, tp);
            }
        }
    }

    class BackendManagerDialog : Form
    {
        private JavaScriptSerializer _json;
        private BackendListControl _list;
        private PillButton _btnScan;
        private ModernDropdown _ddModel;
        private CleanLabel _lblModelHint;
        private CleanLabel _lblStatus;
        private PillButton _btnRemove;
        private RoundedTextBox _txtName;
        private RoundedTextBox _txtUrl;
        private RoundedTextBox _txtModel;
        private RoundedTextBox _txtKey;
        private ModernCheckBox _chkReasoning;
        private List<DiscoveredBackend> _backends = new List<DiscoveredBackend>();
        public bool Changed { get; private set; }

        public BackendManagerDialog()
        {
            Changed = false;
            _json = new JavaScriptSerializer();
            _json.MaxJsonLength = 8 * 1024 * 1024;

            Text = "本地 AI 后端";
            ClientSize = new Size(576, 566);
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
            sub.Text = "自动识别 Ollama / LM Studio / Basalt / llama.cpp / vLLM";
            sub.Font = UiFonts.Tiny;
            sub.ForeColor = Palette.Muted;
            sub.Location = new Point(24, 15);
            sub.Size = new Size(410, 20);
            Controls.Add(sub);

            _btnScan = new PillButton();
            _btnScan.Text = "重新扫描";
            _btnScan.Font = UiFonts.Tiny;
            _btnScan.Radius = 8;
            _btnScan.Location = new Point(468, 11);
            _btnScan.Size = new Size(84, 26);
            _btnScan.Click += async delegate { await ScanAsync(); };
            Controls.Add(_btnScan);

            _list = new BackendListControl();
            _list.Location = new Point(24, 44);
            _list.Size = new Size(528, 242);
            _list.SelectionChanged += OnSelectionChanged;
            Controls.Add(_list);

            // Model selector row
            CleanLabel lm = new CleanLabel();
            lm.Text = "默认模型";
            lm.Font = UiFonts.Small;
            lm.ForeColor = Palette.Muted;
            lm.Location = new Point(24, 297);
            lm.Size = new Size(60, 28);
            Controls.Add(lm);

            _ddModel = new ModernDropdown();
            _ddModel.Location = new Point(88, 296);
            _ddModel.Size = new Size(270, 30);
            _ddModel.SetItems(new string[] { "auto" }, 0);
            Controls.Add(_ddModel);

            _lblModelHint = new CleanLabel();
            _lblModelHint.Text = "";
            _lblModelHint.Font = UiFonts.Tiny;
            _lblModelHint.ForeColor = Palette.Subtle;
            _lblModelHint.Location = new Point(368, 297);
            _lblModelHint.Size = new Size(184, 28);
            Controls.Add(_lblModelHint);

            // Custom OpenAI-compatible backend card
            RoundPanel cust = new RoundPanel();
            cust.Radius = 12;
            cust.FillColor = Palette.FlatSurface;
            cust.BorderColor = Palette.Border;
            cust.Location = new Point(24, 338);
            cust.Size = new Size(528, 134);
            Controls.Add(cust);

            CleanLabel cTitle = new CleanLabel();
            cTitle.Text = "添加自定义 OpenAI 兼容端点";
            cTitle.Font = UiFonts.SmallBold;
            cTitle.ForeColor = Palette.Ink;
            cTitle.Location = new Point(14, 10);
            cTitle.Size = new Size(260, 20);
            cust.Controls.Add(cTitle);

            AddLbl(cust, "名称", 14, 38);
            _txtName = new RoundedTextBox(); _txtName.Location = new Point(48, 36); _txtName.Size = new Size(156, 30);
            cust.Controls.Add(_txtName);

            AddLbl(cust, "地址", 218, 38);
            _txtUrl = new RoundedTextBox(); _txtUrl.Location = new Point(252, 36); _txtUrl.Size = new Size(262, 30);
            _txtUrl.Text = "http://127.0.0.1:8000";
            cust.Controls.Add(_txtUrl);

            AddLbl(cust, "模型", 14, 74);
            _txtModel = new RoundedTextBox(); _txtModel.Location = new Point(48, 72); _txtModel.Size = new Size(156, 30);
            _txtModel.Text = "auto";
            cust.Controls.Add(_txtModel);

            AddLbl(cust, "密钥", 218, 74);
            _txtKey = new RoundedTextBox(); _txtKey.Location = new Point(252, 72); _txtKey.Size = new Size(176, 30);
            _txtKey.InnerBox.UseSystemPasswordChar = true;
            cust.Controls.Add(_txtKey);

            PillButton btnAdd = new PillButton();
            btnAdd.Text = "添加";
            btnAdd.Font = UiFonts.Small;
            btnAdd.Radius = 9;
            btnAdd.Location = new Point(438, 72);
            btnAdd.Size = new Size(76, 30);
            btnAdd.Click += async delegate { await AddCustomAsync(); };
            cust.Controls.Add(btnAdd);

            _chkReasoning = new ModernCheckBox();
            _chkReasoning.Text = "支持 reasoning_effort 参数";
            _chkReasoning.Font = UiFonts.Tiny;
            _chkReasoning.ForeColor = Palette.Muted;
            _chkReasoning.Location = new Point(14, 106);
            _chkReasoning.Size = new Size(240, 20);
            cust.Controls.Add(_chkReasoning);

            _lblStatus = new CleanLabel();
            _lblStatus.Text = "";
            _lblStatus.Font = UiFonts.Tiny;
            _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Location = new Point(24, 480);
            _lblStatus.Size = new Size(528, 18);
            Controls.Add(_lblStatus);

            Panel foot = new Panel();
            foot.BackColor = Palette.BorderSubtle;
            foot.Location = new Point(24, 504);
            foot.Size = new Size(528, 1);
            Controls.Add(foot);

            int by = 516;
            _btnRemove = new PillButton();
            _btnRemove.Text = "删除配置";
            _btnRemove.Font = UiFonts.Small;
            _btnRemove.Radius = 9;
            _btnRemove.Location = new Point(24, by);
            _btnRemove.Size = new Size(88, 33);
            _btnRemove.Enabled = false;
            _btnRemove.Click += async delegate { await RemoveSelectedAsync(); };
            Controls.Add(_btnRemove);

            PillButton btnClose = new PillButton();
            btnClose.Text = "关闭";
            btnClose.Font = UiFonts.Small;
            btnClose.Radius = 9;
            btnClose.Location = new Point(358, by);
            btnClose.Size = new Size(78, 33);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            PillButton btnUse = new PillButton();
            btnUse.Text = "切换并应用";
            btnUse.Font = UiFonts.SmallBold;
            btnUse.Radius = 9;
            btnUse.FillColor = Palette.Primary;
            btnUse.HoverColor = Palette.PrimaryHover;
            btnUse.PressColor = Palette.PrimaryPress;
            btnUse.BorderColor = Color.Transparent;
            btnUse.TextColor = Color.White;
            btnUse.Location = new Point(444, by);
            btnUse.Size = new Size(108, 33);
            btnUse.Click += async delegate { await ApplySelectedAsync(); };
            Controls.Add(btnUse);

            Shown += async delegate { await ScanAsync(); };
        }

        private void AddLbl(Control parent, string txt, int x, int y)
        {
            CleanLabel l = new CleanLabel();
            l.Text = txt; l.Font = UiFonts.Tiny; l.ForeColor = Palette.Muted;
            l.Location = new Point(x, y); l.Size = new Size(34, 26);
            parent.Controls.Add(l);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyDwmCaption(Handle, Palette.CanvasBg, Palette.Ink, Palette.Border);
        }

        private void OnSelectionChanged(DiscoveredBackend b)
        {
            if (b == null)
            {
                _ddModel.SetItems(new string[] { "auto" }, 0);
                _lblModelHint.Text = "";
                _btnRemove.Enabled = false;
                return;
            }
            List<string> models = new List<string>();
            if (b.Models != null && b.Models.Count > 0) models.AddRange(b.Models);
            if (!string.IsNullOrEmpty(b.ModelAlias) && !models.Contains(b.ModelAlias)) models.Insert(0, b.ModelAlias);
            if (models.Count == 0) models.Add("auto");
            int selIdx = Math.Max(0, models.IndexOf(b.ModelAlias));
            _ddModel.SetItems(models.ToArray(), selIdx);
            _lblModelHint.Text = b.Reachable ? "已实时拉取模型列表" : "未连接（可手动指定）";
            _btnRemove.Enabled = b.IsSaved && !b.IsActive;
        }

        private static string RunDiscovery(string args)
        {
            string pyExe, pyPrefix;
            AppPaths.ResolvePythonCommand(out pyExe, out pyPrefix);
            string script = System.IO.Path.Combine(AppPaths.WorkerDir, "backend_discovery.py");
            if (!System.IO.File.Exists(script)) return "{\"ok\":false,\"error\":\"backend_discovery.py not found\"}";
            string fullArgs = pyPrefix + " \"" + script + "\" --backend-file \"" + AppPaths.BackendJsonPath + "\" " + args;
            ProcessStartInfo psi = new ProcessStartInfo(pyExe, fullArgs);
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

        private async Task ScanAsync()
        {
            _btnScan.Enabled = false;
            _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Text = "正在并发探测本机引擎…";
            string raw = await Task.Run(delegate { return RunDiscovery("scan"); });
            _btnScan.Enabled = true;
            if (IsDisposed) return;

            _backends.Clear();
            try
            {
                Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(raw);
                IList arr = (root != null && root.ContainsKey("backends")) ? root["backends"] as IList : null;
                if (arr != null)
                {
                    foreach (object item in arr)
                    {
                        Dictionary<string, object> d = item as Dictionary<string, object>;
                        if (d == null) continue;
                        DiscoveredBackend b = new DiscoveredBackend();
                        b.Id = d.ContainsKey("id") && d["id"] != null ? d["id"].ToString() : "";
                        b.DisplayName = d.ContainsKey("display_name") && d["display_name"] != null ? d["display_name"].ToString() : b.Id;
                        b.Engine = d.ContainsKey("engine") && d["engine"] != null ? d["engine"].ToString() : "openai";
                        b.BaseUrl = d.ContainsKey("base_url") && d["base_url"] != null ? d["base_url"].ToString() : "";
                        b.ModelAlias = d.ContainsKey("model_alias") && d["model_alias"] != null ? d["model_alias"].ToString() : "auto";
                        b.Reachable = d.ContainsKey("reachable") && d["reachable"] is bool && (bool)d["reachable"];
                        b.Loaded = d.ContainsKey("loaded") && d["loaded"] is bool && (bool)d["loaded"];
                        b.Installed = d.ContainsKey("installed") && d["installed"] is bool && (bool)d["installed"];
                        b.IsSaved = d.ContainsKey("is_saved") && d["is_saved"] is bool && (bool)d["is_saved"];
                        b.IsActive = d.ContainsKey("is_active") && d["is_active"] is bool && (bool)d["is_active"];
                        b.SupportsReasoning = d.ContainsKey("supports_reasoning_effort") && d["supports_reasoning_effort"] is bool && (bool)d["supports_reasoning_effort"];
                        IList ms = d.ContainsKey("models") ? d["models"] as IList : null;
                        if (ms != null) foreach (object m in ms) if (m != null) b.Models.Add(m.ToString());
                        _backends.Add(b);
                    }
                }
                int online = 0;
                foreach (DiscoveredBackend x in _backends) if (x.Reachable) online++;
                _lblStatus.Text = online > 0
                    ? string.Format("发现 {0} 个在线本地推理服务", online)
                    : "未检测到运行中的本地服务，请先启动 Ollama / LM Studio 或添加自定义端点";
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Palette.RedText;
                _lblStatus.Text = "扫描失败：" + ex.Message;
            }
            _list.SetItems(_backends);
        }

        private async Task ApplySelectedAsync()
        {
            DiscoveredBackend b = _list.SelectedItem;
            if (b == null) return;
            string model = _ddModel.SelectedText;
            if (string.IsNullOrEmpty(model)) model = "auto";
            string bid = b.Id;
            string args = string.Format("select --id \"{0}\" --model \"{1}\"", bid.Replace("\"", ""), model.Replace("\"", ""));
            await Task.Run(delegate { return RunDiscovery(args); });
            Changed = true;
            _lblStatus.ForeColor = Palette.Ink;
            _lblStatus.Text = "已切换到：" + b.DisplayName + " (" + model + ")";
            await ScanAsync();
        }

        private async Task AddCustomAsync()
        {
            string name = _txtName.Text.Trim();
            string url = _txtUrl.Text.Trim();
            string model = _txtModel.Text.Trim();
            string key = _txtKey.Text.Trim();
            bool reason = _chkReasoning.Checked;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
            {
                _lblStatus.ForeColor = Palette.AmberText;
                _lblStatus.Text = "请填写名称与接口地址";
                return;
            }
            if (string.IsNullOrEmpty(model)) model = "auto";
            string id = "custom-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            string args = string.Format(
                "upsert --id \"{0}\" --name \"{1}\" --engine openai --url \"{2}\" --model \"{3}\" --api-key \"{4}\" {5} --activate",
                id,
                name.Replace("\"", ""),
                url.Replace("\"", ""),
                model.Replace("\"", ""),
                key.Replace("\"", ""),
                reason ? "--reasoning" : "");
            await Task.Run(delegate { return RunDiscovery(args); });
            Changed = true;
            _txtName.Text = "";
            _txtKey.Text = "";
            _lblStatus.ForeColor = Palette.Ink;
            _lblStatus.Text = "已添加并切换至：" + name;
            await ScanAsync();
        }

        private async Task RemoveSelectedAsync()
        {
            DiscoveredBackend b = _list.SelectedItem;
            if (b == null || !b.IsSaved || b.IsActive) return;
            string args = "remove --id \"" + b.Id.Replace("\"", "") + "\"";
            await Task.Run(delegate { return RunDiscovery(args); });
            Changed = true;
            _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Text = "已移除：" + b.DisplayName;
            await ScanAsync();
        }
    }
}
