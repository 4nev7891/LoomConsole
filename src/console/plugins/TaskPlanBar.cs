// -*- coding: utf-8 -*-
// TaskPlanBar.cs — LoomC Zinc 黑白灰扁平风格「任务计划步骤进度条」控件
// （C# 5.0 / .NET Framework 4.x，零第三方依赖，禁用 C# 6+ 语法）
// 职责：助手任务气泡顶部的单 HWND 自绘折叠式步骤进度条（P2-1）。
// 说明：仅使用 FileDiffCard.cs 中已确认存在的 Palette 成员；
//       绿色使用低饱和 Color.FromArgb，避免依赖不存在的 Palette 字段。

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace LoomC
{
    public class TaskPlanBar : Control
    {
        // ----- 布局常量 -----
        private const int HeaderHeight = 34;
        private const int DividerHeight = 1;
        private const int TopPad = 6;
        private const int RowHeight = 24;
        private const int BottomPad = 8;
        private const int CardRadius = 8;
        private const int TrackHeight = 2;
        private const int SidePad = 10;

        // ----- 状态 -----
        private readonly Action _onRelayout;
        private bool _headerHovered;

        // -------------------------------------------------------------------
        // 构造
        // -------------------------------------------------------------------
        public TaskPlanBar(Action onRelayout)
        {
            _onRelayout = onRelayout;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            DoubleBuffered = true;
            Cursor = Cursors.Hand;

            Plan = null;
            _headerHovered = false;
            Visible = false;
        }

        // -------------------------------------------------------------------
        // 公开成员
        // -------------------------------------------------------------------
        public TaskPlanState Plan { get; private set; }

        /// <summary>
        /// 更新计划。返回 true 表示高度变化（父级需要重新布局）；
        /// 返回 false 表示高度不变（父级只需让本控件局部重绘，避免闪烁）。
        /// </summary>
        public bool SetPlan(TaskPlanState plan)
        {
            Plan = plan;

            int newHeight = MeasureHeightForWidth(Width);
            if (newHeight != Height)
            {
                Height = newHeight;
                Visible = newHeight > 0;
                Invalidate();
                return true;
            }

            Visible = newHeight > 0;
            Invalidate();
            return false;
        }

        public int MeasureHeightForWidth(int width)
        {
            if (Plan == null || Plan.Steps == null || Plan.Steps.Count == 0)
            {
                return 0;
            }

            if (!Plan.Expanded)
            {
                return HeaderHeight;
            }

            return HeaderHeight + DividerHeight + TopPad + Plan.Steps.Count * RowHeight + BottomPad;
        }

        public int LayoutForWidth(int width)
        {
            int w = width;
            if (w < 120)
            {
                w = 120;
            }

            Width = w;
            int h = MeasureHeightForWidth(w);
            Height = h;
            Visible = h > 0;
            Invalidate();
            return h;
        }

        // -------------------------------------------------------------------
        // 鼠标交互
        // -------------------------------------------------------------------
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);

            if (e.Button != MouseButtons.Left || e.Y >= HeaderHeight)
            {
                return;
            }
            if (Plan == null || Plan.Steps == null || Plan.Steps.Count == 0)
            {
                return;
            }

            Plan.Expanded = !Plan.Expanded;

            int h = MeasureHeightForWidth(Width);
            Height = h;
            Visible = h > 0;
            Invalidate();

            if (_onRelayout != null)
            {
                _onRelayout();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            bool hover = e.Y < HeaderHeight;
            if (hover != _headerHovered)
            {
                _headerHovered = hover;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);

            if (_headerHovered)
            {
                _headerHovered = false;
                Invalidate();
            }
        }

        // -------------------------------------------------------------------
        // 绘制
        // -------------------------------------------------------------------
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0)
            {
                return;
            }

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle card = new Rectangle(0, 0, Width - 1, Height - 1);

            using (GraphicsPath cardPath = RoundedRectPath(card, CardRadius))
            {
                // 卡片底色
                using (SolidBrush fill = new SolidBrush(Palette.FlatSurface))
                {
                    g.FillPath(fill, cardPath);
                }

                // 头部悬停高亮（裁剪到卡片圆角内）
                if (_headerHovered && Plan != null)
                {
                    GraphicsState state = g.Save();
                    try
                    {
                        g.SetClip(cardPath);
                        Rectangle headerRect = new Rectangle(0, 0, Width, HeaderHeight);
                        using (SolidBrush hoverBrush = new SolidBrush(Palette.SurfaceHover))
                        {
                            g.FillRectangle(hoverBrush, headerRect);
                        }
                    }
                    finally
                    {
                        g.Restore(state);
                    }
                }

                // 卡片边框
                using (Pen border = new Pen(Palette.Border, 1f))
                {
                    g.DrawPath(border, cardPath);
                }

                if (Plan == null || Plan.Steps == null || Plan.Steps.Count == 0)
                {
                    return;
                }

                PaintHeader(g);
                PaintProgressTrack(g);

                if (Plan.Expanded)
                {
                    PaintDivider(g);
                    PaintSteps(g);
                }
            }
        }

        private void PaintHeader(Graphics g)
        {
            Font font = UiFonts.SmallBold;
            Font tinyFont = UiFonts.Tiny;

            int cy = HeaderHeight / 2;

            // ----- 折叠箭头 -----
            string chevron = Plan.Expanded ? "▾" : "▸";
            Size chevronSize = TextRenderer.MeasureText(chevron, tinyFont);
            int chevronX = SidePad;
            TextRenderer.DrawText(
                g,
                chevron,
                tinyFont,
                new Point(chevronX, cy - chevronSize.Height / 2),
                Palette.Subtle,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

            int cursorX = chevronX + chevronSize.Width + 6;

            // ----- 状态指示点 -----
            bool allDone = IsAllCompleted(Plan);
            bool anyActive = HasInProgress(Plan);
            PaintStatusIndicator(g, cursorX, cy, allDone, anyActive);
            cursorX += 14;

            // ----- 右侧百分比 -----
            double ratio = 0.0;
            try
            {
                ratio = TaskPlanTracker.ComputeProgressRatio(Plan);
            }
            catch
            {
                ratio = 0.0;
            }
            if (ratio < 0.0)
            {
                ratio = 0.0;
            }
            if (ratio > 1.0)
            {
                ratio = 1.0;
            }

            string pctText = ((int)Math.Round(ratio * 100.0)).ToString() + "%";
            Size pctSize = TextRenderer.MeasureText(pctText, tinyFont);
            int pctX = Width - SidePad - pctSize.Width;

            // ----- 中间摘要 -----
            string summary = "";
            try
            {
                summary = TaskPlanTracker.BuildCollapsedSummary(Plan);
            }
            catch
            {
                summary = "";
            }
            if (string.IsNullOrEmpty(summary))
            {
                summary = "(任务计划)";
            }

            int summaryX = cursorX;
            int summaryW = pctX - SidePad - 8 - summaryX;
            if (summaryW < 20)
            {
                summaryW = 20;
            }

            Rectangle summaryRect = new Rectangle(summaryX, 0, summaryW, HeaderHeight);
            TextRenderer.DrawText(
                g,
                summary,
                font,
                summaryRect,
                Palette.Ink,
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix);

            // ----- 百分比文本 -----
            TextRenderer.DrawText(
                g,
                pctText,
                tinyFont,
                new Point(pctX, cy - pctSize.Height / 2),
                Palette.Subtle,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        private void PaintStatusIndicator(Graphics g, int x, int cy, bool allDone, bool anyActive)
        {
            if (allDone)
            {
                //  crisp 对勾（柔和绿）
                Font checkFont = UiFonts.TinyBold;
                string check = "✓";
                Size checkSize = TextRenderer.MeasureText(check, checkFont);
                TextRenderer.DrawText(
                    g,
                    check,
                    checkFont,
                    new Point(x, cy - checkSize.Height / 2),
                    SoftGreen(),
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            else if (anyActive)
            {
                // 实心圆点（进行中）
                int d = 7;
                Rectangle dot = new Rectangle(x + 2, cy - d / 2, d, d);
                using (SolidBrush brush = new SolidBrush(Palette.InkBody))
                {
                    g.FillEllipse(brush, dot);
                }
            }
            else
            {
                // 空心圆（全部待办）
                int d = 7;
                Rectangle ring = new Rectangle(x + 2, cy - d / 2, d, d);
                using (Pen pen = new Pen(Palette.Subtle, 1f))
                {
                    g.DrawEllipse(pen, ring);
                }
            }
        }

        private void PaintProgressTrack(Graphics g)
        {
            double ratio = 0.0;
            try
            {
                ratio = TaskPlanTracker.ComputeProgressRatio(Plan);
            }
            catch
            {
                ratio = 0.0;
            }
            if (ratio < 0.0)
            {
                ratio = 0.0;
            }
            if (ratio > 1.0)
            {
                ratio = 1.0;
            }

            bool allDone = IsAllCompleted(Plan);

            // 折叠时贴卡片底部；展开时贴头部行底部
            int trackY;
            if (Plan.Expanded)
            {
                trackY = HeaderHeight - TrackHeight;
            }
            else
            {
                trackY = Height - TrackHeight - 1;
            }

            int inset = CardRadius;
            int trackX = inset;
            int trackW = Width - inset * 2;
            if (trackW < 4)
            {
                trackW = 4;
            }

            // 轨道
            Rectangle trackRect = new Rectangle(trackX, trackY, trackW, TrackHeight);
            using (SolidBrush trackBrush = new SolidBrush(Palette.BorderSubtle))
            {
                g.FillRectangle(trackBrush, trackRect);
            }

            // 已填充进度
            int fillW = (int)Math.Round(trackW * ratio);
            if (fillW > 0)
            {
                Rectangle fillRect = new Rectangle(trackX, trackY, fillW, TrackHeight);
                Color fillColor = allDone ? SoftGreen() : Palette.InkBody;
                using (SolidBrush fillBrush = new SolidBrush(fillColor))
                {
                    g.FillRectangle(fillBrush, fillRect);
                }
            }
        }

        private void PaintDivider(Graphics g)
        {
            using (Pen pen = new Pen(Palette.Border, 1f))
            {
                g.DrawLine(pen, 0, HeaderHeight, Width - 1, HeaderHeight);
            }
        }

        private void PaintSteps(Graphics g)
        {
            Font rowFont = UiFonts.Tiny;
            Font rowBoldFont = UiFonts.TinyBold;

            int startY = HeaderHeight + DividerHeight + TopPad;

            for (int i = 0; i < Plan.Steps.Count; i++)
            {
                PlanStepItem step = Plan.Steps[i];
                if (step == null)
                {
                    continue;
                }

                int rowY = startY + i * RowHeight;
                int cy = rowY + RowHeight / 2;
                int iconX = SidePad;

                string title = step.Title;
                if (string.IsNullOrEmpty(title))
                {
                    title = "(未命名步骤)";
                }

                string status = (step.Status ?? "pending").Trim().ToLowerInvariant();

                if (status == "completed")
                {
                    // 柔和绿对勾 + 弱化标题
                    string check = "✓";
                    Size checkSize = TextRenderer.MeasureText(check, rowFont);
                    TextRenderer.DrawText(
                        g,
                        check,
                        rowFont,
                        new Point(iconX, cy - checkSize.Height / 2),
                        SoftGreen(),
                        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

                    DrawStepTitle(g, rowFont, Palette.Subtle, title, iconX + 18, cy, Width - SidePad - (iconX + 18));
                }
                else if (status == "in_progress")
                {
                    // 实心圆点 + 加粗标题 + 右侧「进行中」标签
                    int d = 7;
                    Rectangle dot = new Rectangle(iconX + 2, cy - d / 2, d, d);
                    using (SolidBrush brush = new SolidBrush(Palette.InkBody))
                    {
                        g.FillEllipse(brush, dot);
                    }

                    int textX = iconX + 18;

                    // 右侧标签
                    string tag = "进行中";
                    Size tagSize = TextRenderer.MeasureText(tag, rowFont);
                    int tagW = tagSize.Width + 12;
                    int tagH = 16;
                    int tagX = Width - SidePad - tagW;
                    int tagY = cy - tagH / 2;

                    Rectangle tagRect = new Rectangle(tagX, tagY, tagW, tagH);
                    using (GraphicsPath tagPath = RoundedRectPath(tagRect, 4))
                    using (SolidBrush tagFill = new SolidBrush(Palette.Surface))
                    using (Pen tagPen = new Pen(Palette.BorderSubtle, 1f))
                    {
                        g.FillPath(tagFill, tagPath);
                        g.DrawPath(tagPen, tagPath);
                    }
                    TextRenderer.DrawText(
                        g,
                        tag,
                        rowFont,
                        tagRect,
                        Palette.Subtle,
                        TextFormatFlags.HorizontalCenter |
                        TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPrefix |
                        TextFormatFlags.SingleLine);

                    int maxTitleW = tagX - 8 - textX;
                    DrawStepTitle(g, rowBoldFont, Palette.Ink, title, textX, cy, maxTitleW);
                }
                else
                {
                    // 空心圆 + 弱化标题
                    int d = 7;
                    Rectangle ring = new Rectangle(iconX + 2, cy - d / 2, d, d);
                    using (Pen pen = new Pen(Palette.Subtle, 1f))
                    {
                        g.DrawEllipse(pen, ring);
                    }

                    DrawStepTitle(g, rowFont, Palette.Subtle, title, iconX + 18, cy, Width - SidePad - (iconX + 18));
                }
            }
        }

        private void DrawStepTitle(Graphics g, Font font, Color color, string title, int x, int cy, int maxW)
        {
            if (maxW < 20) return;
            Rectangle rect = new Rectangle(x, cy - RowHeight / 2, maxW, RowHeight);
            TextRenderer.DrawText(
                g,
                title,
                font,
                rect,
                color,
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix);
        }

        // -------------------------------------------------------------------
        // 辅助
        // -------------------------------------------------------------------
        private static bool IsAllCompleted(TaskPlanState plan)
        {
            return TaskPlanTracker.IsAllCompleted(plan);
        }

        private static bool HasInProgress(TaskPlanState plan)
        {
            if (plan == null || plan.Steps == null)
            {
                return false;
            }

            for (int i = 0; i < plan.Steps.Count; i++)
            {
                PlanStepItem step = plan.Steps[i];
                if (step != null && string.Equals(step.Status, "in_progress", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static Color SoftGreen()
        {
            return Color.FromArgb(34, 139, 94);
        }

        private static GraphicsPath RoundedRectPath(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            if (d > bounds.Width)
            {
                d = bounds.Width;
            }
            if (d > bounds.Height)
            {
                d = bounds.Height;
            }
            if (d < 1)
            {
                d = 1;
            }

            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}