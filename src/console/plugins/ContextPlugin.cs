// Modular Context Limit Plugin for QwenBasaltConsole (.NET Framework 4.x / C# 5.0).
// Monochrome Zinc UI, zero fluff copy, zero native ComboBox chrome.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LoomC
{
    public class ContextConfig
    {
        public int MaxContext;       // 65536..1048576
        public string KvFormat;      // "nvfp4" or "int8"
        public int KvResident;       // 0 (all VRAM) or 65536 / 131072 (RAM streaming)
        public int MaxRunning;       // 1 or 2
        public int VramReserveMib;   // 2000 / 2500 / 3500

        public ContextConfig()
        {
            MaxContext = 262144;
            KvFormat = "nvfp4";
            KvResident = 0;
            MaxRunning = 2;
            VramReserveMib = 2500;
        }

        public static string FormatCtxShort(int ctx)
        {
            if (ctx >= 1048576) return "1M";
            return (ctx / 1024) + "K";
        }
    }

    public static class ContextConfigStore
    {
        public static string ConfigPath = "";
        public static string BackupPath { get { return string.IsNullOrEmpty(ConfigPath) ? "" : (ConfigPath + ".prev.json"); } }

        public static void SetConfigPath(string path)
        {
            ConfigPath = path ?? "";
        }

        private static JavaScriptSerializer MakeJson()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 8 * 1024 * 1024;
            return js;
        }

        public static ContextConfig Load()
        {
            ContextConfig cfg = new ContextConfig();
            try
            {
                if (!File.Exists(ConfigPath)) return cfg;
                string raw = File.ReadAllText(ConfigPath, Encoding.UTF8);
                Dictionary<string, object> root = MakeJson().Deserialize<Dictionary<string, object>>(raw);
                if (root == null || !root.ContainsKey("models")) return cfg;
                IList models = root["models"] as IList;
                if (models == null || models.Count == 0) return cfg;
                Dictionary<string, object> m = models[0] as Dictionary<string, object>;
                if (m == null) return cfg;

                if (m.ContainsKey("max-context")) cfg.MaxContext = Convert.ToInt32(m["max-context"]);
                if (m.ContainsKey("kv") && m["kv"] != null) cfg.KvFormat = m["kv"].ToString();
                if (m.ContainsKey("kv-resident")) cfg.KvResident = Convert.ToInt32(m["kv-resident"]);
                if (m.ContainsKey("max-running")) cfg.MaxRunning = Convert.ToInt32(m["max-running"]);
                if (m.ContainsKey("vram-reserve-mib")) cfg.VramReserveMib = Convert.ToInt32(m["vram-reserve-mib"]);
            }
            catch { }
            return cfg;
        }

        public static void Save(ContextConfig cfg)
        {
            if (string.IsNullOrEmpty(ConfigPath)) return;
            JavaScriptSerializer js = MakeJson();
            Dictionary<string, object> root = null;
            if (File.Exists(ConfigPath))
            {
                string raw = File.ReadAllText(ConfigPath, Encoding.UTF8);
                root = js.Deserialize<Dictionary<string, object>>(raw);
                if (root == null)
                {
                    throw new InvalidDataException("无法解析现有配置文件（内容为空或非 JSON 对象），已中止保存以防覆写丢失引擎配置。");
                }
                if (!string.IsNullOrEmpty(BackupPath))
                {
                    try { File.Copy(ConfigPath, BackupPath, true); } catch { }
                }
            }
            if (root == null) root = new Dictionary<string, object>();
            root["version"] = 2;

            Dictionary<string, object> m = null;
            if (root.ContainsKey("models") && root["models"] is IList)
            {
                IList arr = (IList)root["models"];
                if (arr.Count > 0 && arr[0] is Dictionary<string, object>)
                    m = (Dictionary<string, object>)arr[0];
            }
            if (m == null)
            {
                m = new Dictionary<string, object>();
                root["models"] = new object[] { m };
            }

            m["max-context"] = cfg.MaxContext;
            m["kv"] = cfg.KvFormat;
            m["max-running"] = cfg.MaxRunning;
            m["vram-reserve-mib"] = cfg.VramReserveMib;
            if (cfg.KvResident > 0) m["kv-resident"] = cfg.KvResident;
            else if (m.ContainsKey("kv-resident")) m.Remove("kv-resident");

            string pretty = FormatPrettyJson(js.Serialize(root));
            AppPaths.AtomicWriteText(ConfigPath, pretty);
        }

        public static bool RestoreBackup()
        {
            if (string.IsNullOrEmpty(BackupPath) || !File.Exists(BackupPath) || string.IsNullOrEmpty(ConfigPath)) return false;
            try
            {
                string raw = File.ReadAllText(BackupPath, Encoding.UTF8);
                AppPaths.AtomicWriteText(ConfigPath, raw);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string FormatPrettyJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            int indent = 0;
            bool inStr = false;
            bool esc = false;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (inStr)
                {
                    sb.Append(ch);
                    if (esc) esc = false;
                    else if (ch == '\\') esc = true;
                    else if (ch == '"') inStr = false;
                    continue;
                }
                if (ch == '"') { inStr = true; sb.Append(ch); }
                else if (ch == '{' || ch == '[')
                {
                    sb.Append(ch).Append('\n');
                    indent++;
                    sb.Append(' ', indent * 2);
                }
                else if (ch == '}' || ch == ']')
                {
                    sb.Append('\n');
                    indent = Math.Max(0, indent - 1);
                    sb.Append(' ', indent * 2).Append(ch);
                }
                else if (ch == ',')
                {
                    sb.Append(ch).Append('\n').Append(' ', indent * 2);
                }
                else if (ch == ':')
                {
                    sb.Append(": ");
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    sb.Append(ch);
                }
            }
            sb.Append('\n');
            return sb.ToString();
        }
    }

    class ContextPreset
    {
        public string Label;
        public string Spec;
        public int Ctx;
        public string Kv;
        public int KvResident;
        public int Slots;
    }

    class ContextPresetRow : Control
    {
        public ContextPreset Preset { get; private set; }
        private bool _selected;
        private float _hoverT = 0f;

        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; Invalidate(); } }
        }

        public ContextPresetRow(ContextPreset preset)
        {
            Preset = preset;
            Cursor = Cursors.Hand;
            Size = new Size(468, 42);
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
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill = _selected ? Palette.CardBg : AnimClock.LerpColor(Palette.FlatSurface, Palette.SurfaceHover, _hoverT);
            Color bc = _selected ? Palette.BorderFocus : AnimClock.LerpColor(Palette.Border, Palette.BorderStrong, _hoverT);
            using (GraphicsPath p = Gfx.RoundRect(r, 11f))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (_selected) Gfx.DrawTopSpecular(g, r, 11f);
                using (Pen pen = new Pen(bc, _selected ? 1.4f : 1f)) g.DrawPath(pen, p);
            }

            UiText.Draw(g, Preset.Label, UiFonts.Bold, new RectangleF(16, 0, 74, Height),
                Palette.Ink, StringAlignment.Near, StringAlignment.Center, false);
            UiText.Draw(g, Preset.Spec, UiFonts.Small, new RectangleF(92, 0, Width - 134, Height),
                Palette.Muted, StringAlignment.Near, StringAlignment.Center, true);

            if (_selected)
            {
                UiIcons.Draw(g, UiIcon.Check, new RectangleF(Width - 30, (Height - 14) / 2f, 14, 14), Palette.Ink);
            }
        }
    }

    class ContextPluginDialog : Form
    {
        public ContextConfig ResultConfig { get; private set; }
        public bool ShouldRestart { get; private set; }

        private ContextConfig _working;
        private List<ContextPresetRow> _presetRows = new List<ContextPresetRow>();
        private ModernDropdown _ddKv;
        private ModernDropdown _ddSlots;
        private ModernDropdown _ddResident;
        private ModernDropdown _ddReserve;
        private CleanLabel _lblForecast;
        private CleanLabel _lblWarn;
        private bool _updatingUi = false;

        private static readonly ContextPreset[] Presets = new ContextPreset[]
        {
            new ContextPreset { Label = "64K",  Spec = "int8 · 双槽",              Ctx = 65536,   Kv = "int8",  KvResident = 0,     Slots = 2 },
            new ContextPreset { Label = "128K", Spec = "int8 · 双槽",              Ctx = 131072,  Kv = "int8",  KvResident = 0,     Slots = 2 },
            new ContextPreset { Label = "256K", Spec = "nvfp4 · 双槽",             Ctx = 262144,  Kv = "nvfp4", KvResident = 0,     Slots = 2 },
            new ContextPreset { Label = "512K", Spec = "nvfp4 · 64K 驻留 · 单槽",  Ctx = 524288,  Kv = "nvfp4", KvResident = 65536, Slots = 1 },
            new ContextPreset { Label = "1M",   Spec = "nvfp4 · 64K 驻留 · 单槽",  Ctx = 1048576, Kv = "nvfp4", KvResident = 65536, Slots = 1 }
        };

        public ContextPluginDialog(ContextConfig current)
        {
            _working = new ContextConfig
            {
                MaxContext = current.MaxContext,
                KvFormat = current.KvFormat,
                KvResident = current.KvResident,
                MaxRunning = current.MaxRunning,
                VramReserveMib = current.VramReserveMib
            };

            Text = "上下文配置";
            ClientSize = new Size(516, 485);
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
            for (int i = 0; i < Presets.Length; i++)
            {
                ContextPreset pr = Presets[i];
                ContextPresetRow row = new ContextPresetRow(pr);
                row.Location = new Point(24, y);
                row.Size = new Size(468, 42);
                row.Click += delegate
                {
                    _working.MaxContext = pr.Ctx;
                    _working.KvFormat = pr.Kv;
                    _working.KvResident = pr.KvResident;
                    _working.MaxRunning = pr.Slots;
                    SyncControlsFromWorking();
                };
                Controls.Add(row);
                _presetRows.Add(row);
                y += 48;
            }

            // Advanced monochrome tuning card
            RoundPanel advCard = new RoundPanel();
            advCard.Radius = 12;
            advCard.FillColor = Palette.FlatSurface;
            advCard.BorderColor = Palette.Border;
            advCard.TopHighlight = true;
            advCard.Location = new Point(24, y + 6);
            advCard.Size = new Size(468, 102);
            Controls.Add(advCard);

            AddFieldLabel(advCard, "KV 精度", 16, 17);
            _ddKv = new ModernDropdown();
            _ddKv.Location = new Point(78, 14);
            _ddKv.Size = new Size(138, 30);
            _ddKv.SetItems(new string[] { "nvfp4", "int8" }, 0);
            _ddKv.SelectedIndexChanged += delegate
            {
                if (_updatingUi) return;
                _working.KvFormat = (_ddKv.SelectedIndex == 0) ? "nvfp4" : "int8";
                UpdateForecast();
            };
            advCard.Controls.Add(_ddKv);

            AddFieldLabel(advCard, "并发槽位", 242, 17);
            _ddSlots = new ModernDropdown();
            _ddSlots.Location = new Point(308, 14);
            _ddSlots.Size = new Size(144, 30);
            _ddSlots.SetItems(new string[] { "1 槽", "2 槽" }, 1);
            _ddSlots.SelectedIndexChanged += delegate
            {
                if (_updatingUi) return;
                _working.MaxRunning = (_ddSlots.SelectedIndex == 1) ? 2 : 1;
                UpdateForecast();
            };
            advCard.Controls.Add(_ddSlots);

            AddFieldLabel(advCard, "流式 KV", 16, 59);
            _ddResident = new ModernDropdown();
            _ddResident.Location = new Point(78, 56);
            _ddResident.Size = new Size(138, 30);
            _ddResident.SetItems(new string[] { "关闭", "64K 驻留", "128K 驻留" }, 0);
            _ddResident.SelectedIndexChanged += delegate
            {
                if (_updatingUi) return;
                _working.KvResident = (_ddResident.SelectedIndex == 1) ? 65536 : (_ddResident.SelectedIndex == 2 ? 131072 : 0);
                UpdateForecast();
            };
            advCard.Controls.Add(_ddResident);

            AddFieldLabel(advCard, "显存预留", 242, 59);
            _ddReserve = new ModernDropdown();
            _ddReserve.Location = new Point(308, 56);
            _ddReserve.Size = new Size(144, 30);
            _ddReserve.SetItems(new string[] { "2000 MiB", "2500 MiB", "3500 MiB" }, 1);
            _ddReserve.SelectedIndexChanged += delegate
            {
                if (_updatingUi) return;
                _working.VramReserveMib = (_ddReserve.SelectedIndex == 0) ? 2000 : (_ddReserve.SelectedIndex == 2 ? 3500 : 2500);
                UpdateForecast();
            };
            advCard.Controls.Add(_ddReserve);

            // Minimal estimate strip
            _lblForecast = new CleanLabel();
            _lblForecast.Font = UiFonts.MonoSmall;
            _lblForecast.ForeColor = Palette.Muted;
            _lblForecast.Location = new Point(26, advCard.Bottom + 12);
            _lblForecast.Size = new Size(464, 20);
            Controls.Add(_lblForecast);

            _lblWarn = new CleanLabel();
            _lblWarn.Font = UiFonts.Tiny;
            _lblWarn.ForeColor = Palette.AmberText;
            _lblWarn.Location = new Point(26, advCard.Bottom + 32);
            _lblWarn.Size = new Size(464, 16);
            _lblWarn.Visible = false;
            Controls.Add(_lblWarn);

            Panel footLine = new Panel();
            footLine.BackColor = Palette.BorderSubtle;
            footLine.Location = new Point(24, 422);
            footLine.Size = new Size(468, 1);
            Controls.Add(footLine);

            // Actions
            int btnY = 434;
            PillButton btnRestore = new PillButton();
            btnRestore.Text = "恢复备份";
            btnRestore.Font = UiFonts.Small;
            btnRestore.Radius = 9;
            btnRestore.Location = new Point(24, btnY);
            btnRestore.Size = new Size(90, 33);
            btnRestore.Enabled = File.Exists(ContextConfigStore.BackupPath);
            btnRestore.Click += delegate
            {
                if (ContextConfigStore.RestoreBackup())
                {
                    _working = ContextConfigStore.Load();
                    SyncControlsFromWorking();
                }
            };
            Controls.Add(btnRestore);

            PillButton btnSaveOnly = new PillButton();
            btnSaveOnly.Text = "保存";
            btnSaveOnly.Font = UiFonts.Small;
            btnSaveOnly.Radius = 9;
            btnSaveOnly.Location = new Point(296, btnY);
            btnSaveOnly.Size = new Size(76, 33);
            btnSaveOnly.Click += delegate
            {
                ResultConfig = _working;
                ShouldRestart = false;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnSaveOnly);

            PillButton btnApply = new PillButton();
            btnApply.Text = "保存并重启";
            btnApply.Font = UiFonts.SmallBold;
            btnApply.Radius = 9;
            btnApply.FillColor = Palette.Primary;
            btnApply.HoverColor = Palette.PrimaryHover;
            btnApply.PressColor = Palette.PrimaryPress;
            btnApply.BorderColor = Color.Transparent;
            btnApply.TextColor = Palette.OnPrimary;
            btnApply.Location = new Point(380, btnY);
            btnApply.Size = new Size(112, 33);
            btnApply.Click += delegate
            {
                ResultConfig = _working;
                ShouldRestart = true;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnApply);

            SyncControlsFromWorking();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyDwmCaption(Handle, Palette.CanvasBg, Palette.Ink, Palette.Border);
        }

        private void AddFieldLabel(Control parent, string text, int x, int y)
        {
            CleanLabel l = new CleanLabel();
            l.Text = text;
            l.Font = UiFonts.Small;
            l.ForeColor = Palette.Muted;
            l.Location = new Point(x, y);
            l.Size = new Size(60, 24);
            parent.Controls.Add(l);
        }

        private void SyncControlsFromWorking()
        {
            _updatingUi = true;
            _ddKv.SelectedIndex = (_working.KvFormat == "int8") ? 1 : 0;
            _ddSlots.SelectedIndex = (_working.MaxRunning >= 2) ? 1 : 0;
            _ddResident.SelectedIndex = (_working.KvResident >= 131072) ? 2 : (_working.KvResident > 0 ? 1 : 0);
            _ddReserve.SelectedIndex = (_working.VramReserveMib <= 2100) ? 0 : (_working.VramReserveMib >= 3200 ? 2 : 1);

            for (int i = 0; i < _presetRows.Count; i++)
            {
                ContextPresetRow row = _presetRows[i];
                row.Selected = (row.Preset.Ctx == _working.MaxContext);
            }
            _updatingUi = false;
            UpdateForecast();
        }

        private void UpdateForecast()
        {
            double kbPerTok = (_working.KvFormat == "int8") ? 11.8 : 7.0;
            double fullKvGib = (_working.MaxContext * kbPerTok) / (1024.0 * 1024.0);
            double vramKvGib;
            double ramKvGib = 0;

            if (_working.KvResident > 0 && _working.MaxContext > _working.KvResident)
            {
                vramKvGib = (_working.KvResident * kbPerTok) / (1024.0 * 1024.0) + (_working.MaxContext / 1048576.0) * 1.25;
                ramKvGib = Math.Max(0, fullKvGib - (_working.KvResident * kbPerTok) / (1024.0 * 1024.0));
            }
            else
            {
                vramKvGib = fullKvGib;
            }

            string ramNote = ramKvGib > 0.05 ? string.Format(" · 流式 KV {0:0.0} GiB", ramKvGib) : "";
            _lblForecast.Text = string.Format("预计单槽 KV {0:0.0} GiB{1} · 预留显存 {2:0.0} GiB",
                vramKvGib, ramNote, _working.VramReserveMib / 1024.0);

            if (_working.MaxContext >= 524288 && _working.KvResident == 0)
            {
                _lblWarn.Text = "512K / 1M 建议开启 64K 驻留与单槽";
                _lblWarn.Visible = true;
            }
            else if (_working.MaxContext >= 524288 && _working.MaxRunning >= 2)
            {
                _lblWarn.Text = "512K / 1M 建议设为单槽";
                _lblWarn.Visible = true;
            }
            else
            {
                _lblWarn.Visible = false;
            }
        }
    }
}
