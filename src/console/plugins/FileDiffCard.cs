// -*- coding: utf-8 -*-
// FileDiffCard.cs — LoomC Zinc 黑白灰扁平风格「文件改动 Diff」卡片
// （C# 5.0 / .NET Framework 4.x，零第三方依赖，禁用 C# 6+ 语法）
// 职责：单条 FileCheckpointRecord 的折叠 / 展开渲染、+N / -M 统计、撤销按钮、精简 Diff 着色。

using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace LoomC
{
    internal class FileDiffCard : RoundPanel
    {
        // ----- 布局常量 -----
        private const int TopBarHeight = 34;
        private const int SeparatorHeight = 1;
        private const int FooterHeight = 22;
        private const int FooterLabelHeight = 18;
        private const int BottomPadding = 8;
        private const int SidePadding = 10;
        private const int DiffMaxHeight = 200;
        private const int DiffMinHeight = 22;
        private const int RevertWidth = 56;
        private const int RevertHeight = 22;

        private const string FooterText = "快照仅覆盖 edit_file / write_file，run_command 改动由 Git 管理";

        // ----- 状态 -----
        private readonly FileCheckpointRecord _record;
        private readonly Action _onRelayout;
        private readonly Func<FileCheckpointRecord, bool> _onRevertRequested;

        private int _lastWidth;
        private int _maxLineChars;

        // ----- 子控件 -----
        private CleanLabel _title;
        private CleanLabel _addLabel;
        private CleanLabel _removeLabel;
        private PillButton _revert;
        private Panel _separator;
        private ReadOnlyRichTextBox _diff;
        private CleanLabel _footer;

        // -------------------------------------------------------------------
        // 构造
        // -------------------------------------------------------------------
        public FileDiffCard(FileCheckpointRecord record, Action onRelayout, Func<FileCheckpointRecord, bool> onRevertRequested)
        {
            _record = record != null ? record : new FileCheckpointRecord();
            _onRelayout = onRelayout;
            _onRevertRequested = onRevertRequested;
            _lastWidth = 0;
            _maxLineChars = 0;

            Radius = 10;
            FillColor = Palette.FlatSurface;
            BorderColor = Palette.Border;
            BorderWidth = 1f;
            TopHighlight = true;

            BuildChildren();
            ApplyTheme();
            RefreshState();

            LayoutForWidth(320);
        }

        // -------------------------------------------------------------------
        // 公开成员
        // -------------------------------------------------------------------
        public FileCheckpointRecord Record
        {
            get { return _record; }
        }

        public void RefreshState()
        {
            UpdateTitle();
            UpdateStats();
            UpdateRevertButton();
            RenderDiff();

            if (_lastWidth > 0)
            {
                LayoutForWidth(_lastWidth);
            }
        }

        public int LayoutForWidth(int width)
        {
            int w = width;
            if (w < 160)
            {
                w = 160;
            }
            _lastWidth = w;

            int inner = w - SidePadding * 2;
            if (inner < 40)
            {
                inner = 40;
            }

            // ---------- 顶栏 ----------
            _revert.Size = new Size(RevertWidth, RevertHeight);
            _revert.Location = new Point(w - SidePadding - RevertWidth, (TopBarHeight - RevertHeight) / 2);

            int titleW = UiText.MeasureSize(_title.Text ?? "", _title.Font).Width + 10;
            int addW = UiText.MeasureSize(_addLabel.Text ?? "", _addLabel.Font).Width + 8;
            int remW = UiText.MeasureSize(_removeLabel.Text ?? "", _removeLabel.Font).Width + 8;

            int titleMax = w - SidePadding * 2 - RevertWidth - addW - remW - 28;
            if (titleMax < 40)
            {
                titleMax = 40;
            }
            if (titleW > titleMax)
            {
                titleW = titleMax;
            }

            _title.Location = new Point(SidePadding, 0);
            _title.Size = new Size(titleW, TopBarHeight);

            int statsX = SidePadding + titleW + 8;
            int statsLimit = w - SidePadding - RevertWidth - 8;

            _addLabel.Location = new Point(statsX, 0);
            _addLabel.Size = new Size(addW, TopBarHeight);

            int remX = statsX + addW + 6;
            if (remX > statsLimit)
            {
                remX = statsLimit;
            }
            _removeLabel.Location = new Point(remX, 0);
            _removeLabel.Size = new Size(remW, TopBarHeight);

            int total = TopBarHeight;

            // ---------- 展开区 ----------
            if (_record.DiffExpanded)
            {
                _separator.Visible = true;
                _separator.Location = new Point(0, TopBarHeight);
                _separator.Size = new Size(w, SeparatorHeight);

                int boxW = inner;
                _diff.Visible = true;
                _diff.Location = new Point(SidePadding, TopBarHeight + SeparatorHeight);
                _diff.Size = new Size(boxW, DiffMinHeight);

                int raw = DiffMinHeight;
                try
                {
                    raw = MarkdownRichRenderer.MeasureRichTextBoxHeight(_diff, boxW);
                }
                catch
                {
                    raw = DiffMinHeight;
                }
                if (raw < DiffMinHeight)
                {
                    raw = DiffMinHeight;
                }

                bool verticalOverflow = raw > DiffMaxHeight;
                double charW = (_diff.Font != null ? _diff.Font.Size : 9f) * 0.62;
                bool horizontalOverflow = (_maxLineChars * charW) > (boxW - 14);

                if (verticalOverflow)
                {
                    _diff.ScrollBars = RichTextBoxScrollBars.Both;
                }
                else if (horizontalOverflow)
                {
                    _diff.ScrollBars = RichTextBoxScrollBars.Horizontal;
                }
                else
                {
                    _diff.ScrollBars = RichTextBoxScrollBars.None;
                }

                int diffH = raw;
                if (!verticalOverflow && horizontalOverflow)
                {
                    diffH += SystemInformation.HorizontalScrollBarHeight;
                }
                if (diffH > DiffMaxHeight)
                {
                    diffH = DiffMaxHeight;
                }
                _diff.Size = new Size(boxW, diffH);

                int diffBottom = TopBarHeight + SeparatorHeight + diffH;
                _footer.Visible = true;
                _footer.Location = new Point(SidePadding, diffBottom + 4);
                _footer.Size = new Size(inner, FooterLabelHeight);

                total = TopBarHeight + SeparatorHeight + diffH + FooterHeight + BottomPadding;
            }
            else
            {
                _separator.Visible = false;
                _diff.Visible = false;
                _footer.Visible = false;
                total = TopBarHeight;
            }

            Size = new Size(w, total);
            return total;
        }

        public void ApplyTheme()
        {
            FillColor = Palette.FlatSurface;
            BorderColor = Palette.Border;

            _title.ForeColor = Palette.Ink;
            _title.BackColor = Palette.FlatSurface;

            _addLabel.ForeColor = StatAddColor();
            _addLabel.BackColor = Palette.FlatSurface;
            _removeLabel.ForeColor = StatRemoveColor();
            _removeLabel.BackColor = Palette.FlatSurface;

            _separator.BackColor = Palette.BorderSubtle;

            _diff.BackColor = Palette.CodeBg;
            _diff.ForeColor = Palette.InkBody;
            _diff.SelectionBackColor = Palette.SurfaceActive;

            _footer.ForeColor = Palette.Subtle;
            _footer.BackColor = Palette.FlatSurface;

            UpdateRevertButton();
            RenderDiff();
            Invalidate(true);
        }

        // -------------------------------------------------------------------
        // 构建子控件
        // -------------------------------------------------------------------
        private void BuildChildren()
        {
            _title = new CleanLabel();
            _title.Font = UiFonts.SmallBold;
            _title.Cursor = Cursors.Hand;
            _title.Click += new EventHandler(OnTitleClick);
            Controls.Add(_title);

            _addLabel = new CleanLabel();
            _addLabel.Font = UiFonts.TinyBold;
            Controls.Add(_addLabel);

            _removeLabel = new CleanLabel();
            _removeLabel.Font = UiFonts.TinyBold;
            Controls.Add(_removeLabel);

            _separator = new Panel();
            _separator.Height = SeparatorHeight;
            Controls.Add(_separator);

            _diff = new ReadOnlyRichTextBox();
            _diff.WordWrap = false;
            _diff.Font = UiFonts.Code;
            _diff.ScrollBars = RichTextBoxScrollBars.None;
            _diff.HandleCreated += delegate { RenderDiff(); };
            Controls.Add(_diff);

            _footer = new CleanLabel();
            _footer.Font = UiFonts.Tiny;
            _footer.Text = FooterText;
            Controls.Add(_footer);

            _revert = new PillButton();
            _revert.Radius = 6;
            _revert.PaddingX = 4;
            _revert.Font = UiFonts.Tiny;
            _revert.Size = new Size(RevertWidth, RevertHeight);
            _revert.Click += new EventHandler(OnRevertClick);
            Controls.Add(_revert);
        }

        // -------------------------------------------------------------------
        // 事件
        // -------------------------------------------------------------------
        private void OnTitleClick(object sender, EventArgs e)
        {
            _record.DiffExpanded = !_record.DiffExpanded;
            RefreshState();
            if (_onRelayout != null)
            {
                _onRelayout();
            }
        }

        private void OnRevertClick(object sender, EventArgs e)
        {
            if (_record.Reverted)
            {
                return;
            }

            bool ok = false;
            if (_onRevertRequested != null)
            {
                ok = _onRevertRequested(_record);
            }

            if (ok)
            {
                _record.Reverted = true;
            }

            RefreshState();
            if (_onRelayout != null)
            {
                _onRelayout();
            }
        }

        // -------------------------------------------------------------------
        // 状态同步
        // -------------------------------------------------------------------
        private void UpdateTitle()
        {
            string name = "";
            if (!string.IsNullOrEmpty(_record.FilePath))
            {
                try
                {
                    name = Path.GetFileName(_record.FilePath);
                }
                catch
                {
                    name = _record.FilePath;
                }
                if (string.IsNullOrEmpty(name))
                {
                    name = _record.FilePath;
                }
            }
            if (string.IsNullOrEmpty(name))
            {
                name = "(未知文件)";
            }

            string arrow = _record.DiffExpanded ? "▾ " : "▸ ";
            string suffix = _record.ExistedBefore ? "" : " (新建)";
            _title.Text = arrow + name + suffix;
        }

        private void UpdateStats()
        {
            _addLabel.Text = "+" + _record.AddedLines.ToString();
            _removeLabel.Text = "-" + _record.RemovedLines.ToString();
        }

        private void UpdateRevertButton()
        {
            if (_record.Reverted)
            {
                _revert.Text = "已撤销";
                _revert.Enabled = false;
                _revert.TextColor = Palette.Subtle;
            }
            else
            {
                _revert.Text = "撤销";
                _revert.Enabled = true;
                _revert.TextColor = Palette.InkBody;
            }

            _revert.FillColor = Palette.Surface;
            _revert.HoverColor = Palette.SurfaceHover;
            _revert.PressColor = Palette.SurfaceActive;
            _revert.BorderColor = Palette.BorderSubtle;
        }

        // -------------------------------------------------------------------
        // Diff 渲染
        // -------------------------------------------------------------------
        private void RenderDiff()
        {
            if (_diff == null)
            {
                return;
            }
            if (!_diff.IsHandleCreated)
            {
                try { IntPtr _ = _diff.Handle; } catch { }
            }

            _maxLineChars = 0;

            try
            {
                _diff.Clear();
            }
            catch
            {
                // 忽略清空失败
            }

            string preview = _record.DiffPreview;
            if (string.IsNullOrEmpty(preview))
            {
                AppendColored("(无文本行差异)", Palette.InkBody);
                return;
            }

            string normalized = preview.Replace("\r\n", "\n");
            string[] lines = normalized.Split('\n');

            Color addColor = DiffAddColor();
            Color delColor = DiffRemoveColor();

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length > _maxLineChars)
                {
                    _maxLineChars = line.Length;
                }

                Color color;
                if (line.StartsWith("+", StringComparison.Ordinal))
                {
                    color = addColor;
                }
                else if (line.StartsWith("-", StringComparison.Ordinal))
                {
                    color = delColor;
                }
                else if (line.StartsWith("@@", StringComparison.Ordinal))
                {
                    color = Palette.Muted;
                }
                else
                {
                    color = Palette.InkBody;
                }

                AppendColored(line, color);

                if (i < lines.Length - 1)
                {
                    _diff.AppendText("\n");
                }
            }
            try
            {
                _diff.SelectionStart = 0;
                _diff.SelectionLength = 0;
                _diff.ScrollToCaret();
            }
            catch { }
        }

        private void AppendColored(string text, Color color)
        {
            try
            {
                int start = _diff.TextLength;
                _diff.SelectionStart = start;
                _diff.SelectionLength = 0;
                _diff.SelectionColor = color;
                _diff.AppendText(text);
                _diff.SelectionStart = _diff.TextLength;
                _diff.SelectionLength = 0;
                _diff.SelectionColor = Palette.InkBody;
            }
            catch
            {
                _diff.AppendText(text);
            }
        }

        // -------------------------------------------------------------------
        // 颜色 / 度量辅助
        // -------------------------------------------------------------------
        private static Color StatAddColor()
        {
            return Palette.IsDark ? Color.FromArgb(110, 198, 138) : Color.FromArgb(22, 128, 61);
        }

        private static Color StatRemoveColor()
        {
            return Palette.IsDark ? Color.FromArgb(224, 118, 118) : Color.FromArgb(185, 28, 28);
        }

        private static Color DiffAddColor()
        {
            return Palette.IsDark ? Color.FromArgb(134, 214, 158) : Color.FromArgb(22, 118, 56);
        }

        private static Color DiffRemoveColor()
        {
            return Palette.IsDark ? Color.FromArgb(232, 132, 132) : Color.FromArgb(180, 35, 35);
        }

        private static int EstimateTextWidth(string text, float fontSize)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            double width = 0.0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c > 0x2000)
                {
                    width += fontSize;
                }
                else if (c >= 'a' && c <= 'z')
                {
                    width += fontSize * 0.56;
                }
                else
                {
                    width += fontSize * 0.50;
                }
            }

            int px = (int)Math.Ceiling(width) + 2;
            if (px < 1)
            {
                px = 1;
            }
            return px;
        }
    }
}