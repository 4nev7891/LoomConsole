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

namespace LoomC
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
                Color fill = sel ? Palette.CardBg : (hov ? Palette.Surface : Palette.FlatSurface);
                Color bc = sel ? Palette.BorderFocus : (hov ? Palette.BorderStrong : Palette.Border);
                using (GraphicsPath cp = Gfx.RoundRect(card, 11f))
                {
                    using (SolidBrush cb = new SolidBrush(fill)) g.FillPath(cb, cp);
                    if (sel) Gfx.DrawTopSpecular(g, card, 11f);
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
                Color bFill = b.IsActive ? Palette.GreenFill : (b.Reachable ? Palette.Surface : Palette.FlatSurface);
                Color bText = b.IsActive ? Palette.GreenText : (b.Reachable ? Palette.InkBody : Palette.Subtle);
                using (GraphicsPath bp = Gfx.RoundRect(badge, 11f))
                {
                    using (SolidBrush bb = new SolidBrush(bFill)) g.FillPath(bb, bp);
                    if (b.IsActive) using (Pen gpen = new Pen(Palette.GreenBorder, 1f)) g.DrawPath(gpen, bp);
                }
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
        private PillButton _btnImportDir;
        private PillButton _btnUse;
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
            sub.Text = "自动识别本机引擎，或拖入/选择引擎文件夹";
            sub.Font = UiFonts.Tiny;
            sub.ForeColor = Palette.Muted;
            sub.Location = new Point(24, 15);
            sub.Size = new Size(340, 20);
            Controls.Add(sub);

            _btnImportDir = new PillButton();
            _btnImportDir.Text = "从文件夹导入";
            _btnImportDir.Font = UiFonts.Tiny;
            _btnImportDir.Radius = 8;
            _btnImportDir.Location = new Point(372, 11);
            _btnImportDir.Size = new Size(96, 26);
            _btnImportDir.Click += async delegate { await BrowseAndImportFolderAsync(); };
            Controls.Add(_btnImportDir);

            _btnScan = new PillButton();
            _btnScan.Text = "重新扫描";
            _btnScan.Font = UiFonts.Tiny;
            _btnScan.Radius = 8;
            _btnScan.Location = new Point(476, 11);
            _btnScan.Size = new Size(76, 26);
            _btnScan.Click += async delegate { await ScanAsync(); };
            Controls.Add(_btnScan);

            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] drop = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (drop != null && drop.Length > 0 && System.IO.Directory.Exists(drop[0]))
                    {
                        e.Effect = DragDropEffects.Copy;
                        _lblStatus.ForeColor = Palette.Ink;
                        _lblStatus.Text = "松开以识别文件夹：" + drop[0];
                    }
                }
            };
            DragDrop += async delegate(object s, DragEventArgs e)
            {
                string[] drop = e.Data != null ? (e.Data.GetData(DataFormats.FileDrop) as string[]) : null;
                if (drop != null && drop.Length > 0 && System.IO.Directory.Exists(drop[0]))
                    await ImportFolderAsync(drop[0]);
            };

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
            cust.TopHighlight = true;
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

            _btnUse = new PillButton();
            _btnUse.Text = "切换并应用";
            _btnUse.Font = UiFonts.SmallBold;
            _btnUse.Radius = 9;
            _btnUse.FillColor = Palette.Primary;
            _btnUse.HoverColor = Palette.PrimaryHover;
            _btnUse.PressColor = Palette.PrimaryPress;
            _btnUse.BorderColor = Color.Transparent;
            _btnUse.TextColor = Palette.OnPrimary;
            _btnUse.Location = new Point(444, by);
            _btnUse.Size = new Size(108, 33);
            _btnUse.Click += async delegate { await ApplySelectedAsync(); };
            Controls.Add(_btnUse);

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
            ManagedProcessResult mpr = ManagedProcessRunner.Run(psi, 15000, System.Threading.CancellationToken.None, 512 * 1024, 64 * 1024);
            return mpr.Stdout ?? "";
        }

        private static Dictionary<string, object> LoadBackendRootSafe()
        {
            Dictionary<string, object> root = null;
            if (System.IO.File.Exists(AppPaths.BackendJsonPath))
            {
                string raw = System.IO.File.ReadAllText(AppPaths.BackendJsonPath, Encoding.UTF8);
                root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);
            }
            if (root == null) root = new Dictionary<string, object>();
            if (!root.ContainsKey("version")) root["version"] = 1;
            Dictionary<string, object> map = root.ContainsKey("backends") ? root["backends"] as Dictionary<string, object> : null;
            if (map == null)
            {
                map = new Dictionary<string, object>();
                root["backends"] = map;
            }
            return root;
        }

        private static void SaveBackendRootSafe(Dictionary<string, object> root)
        {
            string json = new JavaScriptSerializer().Serialize(root);
            AppPaths.AtomicWriteText(AppPaths.BackendJsonPath, json);
        }

        private async Task BrowseAndImportFolderAsync()
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择本地 AI 引擎或模型启动目录（仅扫描该目录内，不扫全盘）";
                fbd.ShowNewFolderButton = false;
                if (fbd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(fbd.SelectedPath))
                {
                    await ImportFolderAsync(fbd.SelectedPath);
                }
            }
        }

        private void PopulateFallbackFromRegistry()
        {
            try
            {
                _backends.Clear();
                if (!System.IO.File.Exists(AppPaths.BackendJsonPath)) return;
                Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(
                    System.IO.File.ReadAllText(AppPaths.BackendJsonPath, Encoding.UTF8));
                if (root == null) return;
                string activeId = root.ContainsKey("active") && root["active"] != null ? root["active"].ToString() : "";
                Dictionary<string, object> map = root.ContainsKey("backends") ? root["backends"] as Dictionary<string, object> : null;
                if (map == null) return;
                foreach (KeyValuePair<string, object> kv in map)
                {
                    Dictionary<string, object> d = kv.Value as Dictionary<string, object>;
                    if (d == null) continue;
                    DiscoveredBackend b = new DiscoveredBackend();
                    b.Id = kv.Key;
                    b.DisplayName = d.ContainsKey("display_name") && d["display_name"] != null ? d["display_name"].ToString() : kv.Key;
                    b.Engine = d.ContainsKey("engine") && d["engine"] != null ? d["engine"].ToString() : "openai";
                    b.BaseUrl = d.ContainsKey("base_url") && d["base_url"] != null ? d["base_url"].ToString() : "";
                    b.ModelAlias = d.ContainsKey("model_alias") && d["model_alias"] != null ? d["model_alias"].ToString() : "auto";
                    b.IsSaved = true;
                    b.Installed = true;
                    b.IsActive = (kv.Key == activeId);
                    b.SupportsReasoning = d.ContainsKey("supports_reasoning_effort") && d["supports_reasoning_effort"] is bool && (bool)d["supports_reasoning_effort"];
                    _backends.Add(b);
                }
            }
            catch { }
        }

        private async Task ImportFolderAsync(string folder)
        {
            _btnImportDir.Enabled = false;
            _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Text = "正在识别文件夹内的引擎与端口…";
            FolderInspectResult res = await Task.Run(delegate { return FolderBackendInspector.Inspect(folder); });
            if (IsDisposed) return;
            _btnImportDir.Enabled = true;

            if (res == null || !res.Found)
            {
                _lblStatus.ForeColor = Palette.AmberText;
                _lblStatus.Text = res != null ? res.Summary : "未识别到已知本地 AI 引擎";
                return;
            }

            if (!string.IsNullOrEmpty(res.StartCmd) || !string.IsNullOrEmpty(res.StopCmd))
            {
                StringBuilder prompt = new StringBuilder();
                prompt.AppendLine("检测到该目录包含自动启停命令，请确认来源可信后再启用：");
                if (!string.IsNullOrEmpty(res.StartCmd)) prompt.AppendLine("\n启动命令：\n" + res.StartCmd);
                if (!string.IsNullOrEmpty(res.StopCmd)) prompt.AppendLine("\n停止命令：\n" + res.StopCmd);
                prompt.AppendLine("\n选「是」保存并允许自动启停；选「否」仅保存连接地址（禁用自动启停）；选「取消」放弃导入。");
                DialogResult dr = MessageBox.Show(this, prompt.ToString(), "导入后端安全确认", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (dr == DialogResult.Cancel)
                {
                    _lblStatus.ForeColor = Palette.Muted;
                    _lblStatus.Text = "已取消目录导入";
                    return;
                }
                if (dr == DialogResult.No)
                {
                    res.StartCmd = "";
                    res.StopCmd = "";
                }
            }

            try
            {
                FolderBackendInspector.SaveAndActivate(res, 0);
                Changed = true;
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Palette.RedText;
                _lblStatus.Text = "保存配置失败：" + ex.Message;
                return;
            }

            // 回填到下方表单方便用户核对或直接修改非默认端口
            _txtName.Text = res.DisplayName;
            _txtUrl.Text = res.BaseUrl;
            _txtModel.Text = string.IsNullOrEmpty(res.ModelAlias) ? "auto" : res.ModelAlias;
            _chkReasoning.Checked = res.SupportsReasoning;

            await ScanAsync();
            if (IsDisposed) return;

            if (res.PortSource == "default")
            {
                _lblStatus.ForeColor = Palette.Ink;
                _lblStatus.Text = res.Summary + " — 已切换；若改过端口可在下方「地址」修改";
                _txtUrl.InnerBox.Focus();
            }
            else
            {
                _lblStatus.ForeColor = Palette.Ink;
                _lblStatus.Text = res.Summary + " — 已导入并切换";
            }
        }

        private async Task ScanAsync()
        {
            _btnScan.Enabled = false;
            _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Text = "正在并发探测本机引擎…";
            string raw = await Task.Run(delegate { return RunDiscovery("scan"); });
            if (IsDisposed) return;
            _btnScan.Enabled = true;

            _backends.Clear();
            try
            {
                Dictionary<string, object> root = _json.Deserialize<Dictionary<string, object>>(raw);
                bool ok = root != null && root.ContainsKey("ok") && root["ok"] is bool && (bool)root["ok"];
                IList arr = (root != null && root.ContainsKey("backends")) ? root["backends"] as IList : null;
                if (!ok && arr == null)
                {
                    PopulateFallbackFromRegistry();
                    _lblStatus.ForeColor = Palette.Muted;
                    _lblStatus.Text = _backends.Count > 0
                        ? "已加载已保存后端（未检测到 Python，仅跳过自动端口扫描）"
                        : "未检测到 Python，可直接点击「从文件夹导入」配置引擎";
                    _list.SetItems(_backends);
                    return;
                }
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
                    : "未检测到运行中的本地服务，可点击「从文件夹导入」或手动添加端点";
            }
            catch (Exception ex)
            {
                PopulateFallbackFromRegistry();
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
            _btnUse.Enabled = false;
            _btnUse.Text = "切换中…";
            _lblStatus.ForeColor = Palette.AmberText;
            _lblStatus.Text = "正在切换至 " + b.DisplayName + "…";
            try
            {
                await Task.Run(delegate
                {
                    Dictionary<string, object> root = LoadBackendRootSafe();
                    Dictionary<string, object> map = (Dictionary<string, object>)root["backends"];
                    Dictionary<string, object> entry = map.ContainsKey(bid) ? map[bid] as Dictionary<string, object> : null;
                    if (entry == null)
                    {
                        entry = new Dictionary<string, object>();
                        entry["display_name"] = b.DisplayName;
                        entry["subtitle"] = b.Engine;
                        entry["engine"] = b.Engine;
                        entry["base_url"] = b.BaseUrl;
                        entry["supports_reasoning_effort"] = b.SupportsReasoning;
                        entry["default_temperature"] = 0.3;
                        map[bid] = entry;
                    }
                    entry["model_alias"] = model;
                    root["active"] = bid;
                    SaveBackendRootSafe(root);
                });
                if (IsDisposed) return;
                Changed = true;
                await ScanAsync();
                if (IsDisposed) return;
                _lblStatus.ForeColor = Palette.Ink;
                _lblStatus.Text = "已切换到：" + b.DisplayName + " (" + model + ")";
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _lblStatus.ForeColor = Palette.RedText;
                    _lblStatus.Text = "切换失败：" + ex.Message;
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    _btnUse.Text = "切换并应用";
                    _btnUse.Enabled = true;
                }
            }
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
            Uri parsedUri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsedUri) ||
                (!string.Equals(parsedUri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(parsedUri.Scheme, "https", StringComparison.OrdinalIgnoreCase)))
            {
                _lblStatus.ForeColor = Palette.RedText;
                _lblStatus.Text = "接口地址必须是合法的 http:// 或 https:// URL";
                return;
            }
            if (string.IsNullOrEmpty(model)) model = "auto";
            string id = "custom-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            try
            {
                await Task.Run(delegate
                {
                    Dictionary<string, object> root = LoadBackendRootSafe();
                    Dictionary<string, object> map = (Dictionary<string, object>)root["backends"];
                    Dictionary<string, object> entry = new Dictionary<string, object>();
                    entry["display_name"] = name;
                    entry["subtitle"] = "openai";
                    entry["engine"] = "openai";
                    entry["base_url"] = url.TrimEnd('/');
                    entry["model_alias"] = model;
                    entry["supports_reasoning_effort"] = reason;
                    entry["default_temperature"] = 0.3;
                    if (!string.IsNullOrEmpty(key)) entry["api_key"] = key;
                    map[id] = entry;
                    root["active"] = id;
                    SaveBackendRootSafe(root);
                });
                if (IsDisposed) return;
                Changed = true;
                _txtName.Text = "";
                _txtKey.Text = "";
                _lblStatus.ForeColor = Palette.Ink;
                _lblStatus.Text = "已添加并切换至：" + name;
                await ScanAsync();
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _lblStatus.ForeColor = Palette.RedText;
                    _lblStatus.Text = "添加失败：" + ex.Message;
                }
            }
        }

        private async Task RemoveSelectedAsync()
        {
            DiscoveredBackend b = _list.SelectedItem;
            if (b == null || !b.IsSaved || b.IsActive) return;
            string bid = b.Id;
            try
            {
                await Task.Run(delegate
                {
                    Dictionary<string, object> root = LoadBackendRootSafe();
                    Dictionary<string, object> map = (Dictionary<string, object>)root["backends"];
                    if (map.ContainsKey(bid))
                    {
                        map.Remove(bid);
                        SaveBackendRootSafe(root);
                    }
                });
                if (IsDisposed) return;
                Changed = true;
                _lblStatus.ForeColor = Palette.Muted;
                _lblStatus.Text = "已移除：" + b.DisplayName;
                await ScanAsync();
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _lblStatus.ForeColor = Palette.RedText;
                    _lblStatus.Text = "移除失败：" + ex.Message;
                }
            }
        }
    }
}
