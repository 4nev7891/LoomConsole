// ---------------------------------------------------------------------------
// LoomC.MarkdownView.cs
// WinForms Markdown rendering + code block cards. C# 5.0 compatible.
// No third-party dependencies. Compiles with .NET Framework 4.x csc.exe.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace LoomC
{
    /// <summary>Pure rendering helpers for Markdown prose / documents.</summary>
    internal static class MarkdownRichRenderer
    {
        private const string HRule = "────────────────────────────";

        // -------------------------------------------------------------------
        // Measure
        // -------------------------------------------------------------------

        public static int MeasureRichTextBoxHeight(RichTextBox box, int width)
        {
            if (box == null)
            {
                return 22;
            }
            if (width < 60)
            {
                width = 60;
            }
            box.Width = width;

            if (box.TextLength == 0)
            {
                return 22;
            }

            int fontH = box.Font.Height;
            if (fontH <= 0)
            {
                fontH = 16;
            }

            Point pt0 = box.GetPositionFromCharIndex(0);
            Point ptEnd = box.GetPositionFromCharIndex(box.TextLength);
            int hByPos = (ptEnd.Y - pt0.Y) + fontH + 12;

            int lines = 1;
            try
            {
                lines = (int)Native.SendMessage(
                    box.Handle,
                    Native.EM_GETLINECOUNT,
                    IntPtr.Zero,
                    IntPtr.Zero);
            }
            catch
            {
                lines = 1;
            }
            if (lines < 1)
            {
                lines = 1;
            }
            int hByLines = lines * (fontH + 3) + 10;

            if (!box.WordWrap)
            {
                return Math.Max(hByPos, hByLines);
            }
            return Math.Max(hByPos, fontH + 12);
        }

        // -------------------------------------------------------------------
        // Prose
        // -------------------------------------------------------------------

        public static void RenderProse(RichTextBox box, string proseText, Color bgColor)
        {
            if (box == null)
            {
                return;
            }

            Native.SendMessage(box.Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            try
            {
            box.BackColor = bgColor;
            box.SelectionBackColor = bgColor;
            box.Clear();

            Font bodyFont = UiFonts.Body;
            Color bodyColor = Palette.InkBody;

            box.SelectionFont = bodyFont;
            box.SelectionColor = bodyColor;

            string text = (proseText == null) ? string.Empty : proseText;
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (i > 0)
                {
                    AppendText(box, "\n", bodyFont, bodyColor);
                }

                string t = line.TrimEnd();

                // ---- heading ------------------------------------------------
                int level = HeadingLevel(t);
                if (level > 0)
                {
                    string body = t.Substring(level).Trim();
                    AppendText(box, body, UiFonts.Heading, Palette.Ink);
                    continue;
                }

                // ---- horizontal rule ----------------------------------------
                if (IsHorizontalRule(t))
                {
                    AppendText(box, HRule, bodyFont, Palette.Border);
                    continue;
                }

                // ---- block quote --------------------------------------------
                string q = t.TrimStart();
                if (q.StartsWith(">"))
                {
                    AppendText(box, "│ ", bodyFont, Palette.Muted);
                    string inner = q.Substring(1);
                    if (inner.StartsWith(" "))
                    {
                        inner = inner.Substring(1);
                    }
                    AppendInline(box, inner, bodyFont, Palette.Muted, Palette.Muted, Palette.Muted);
                    continue;
                }

                // ---- unordered list -----------------------------------------
                string l = t.TrimStart();
                if (l.StartsWith("- ") || l.StartsWith("* "))
                {
                    int indent = t.Length - t.TrimStart().Length;
                    AppendText(box, new string(' ', indent), bodyFont, bodyColor);
                    AppendText(box, "• ", bodyFont, Palette.Muted);
                    AppendInline(box, l.Substring(2), bodyFont, bodyColor, Palette.Ink, Palette.Ink);
                    continue;
                }

                // ---- ordered list -------------------------------------------
                int dot = OrderedMarkerLength(l);
                if (dot > 0)
                {
                    AppendText(box, l.Substring(0, dot), bodyFont, bodyColor);
                    AppendInline(box, l.Substring(dot), bodyFont, bodyColor, Palette.Ink, Palette.Ink);
                    continue;
                }

                // ---- plain ---------------------------------------------------
                AppendInline(box, t, bodyFont, bodyColor, Palette.Ink, Palette.Ink);
            }

            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
            box.SelectionFont = bodyFont;
            box.SelectionColor = bodyColor;

            box.SelectionBackColor = bgColor;
            box.SelectionStart = 0;
            box.SelectionLength = 0;
            }
            finally
            {
                Native.SendMessage(box.Handle, Native.WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                box.Invalidate();
            }
        }

        // -------------------------------------------------------------------
        // Whole document (single control scenarios)
        // -------------------------------------------------------------------

        public static void RenderDocument(RichTextBox box, string fullMarkdown, Color bgColor)
        {
            if (box == null)
            {
                return;
            }

            Native.SendMessage(box.Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            try
            {
            box.BackColor = bgColor;
            box.SelectionBackColor = bgColor;
            box.Clear();

            List<MarkdownBlock> blocks = MarkdownBlockParser.Parse(fullMarkdown);
            bool first = true;

            for (int i = 0; i < blocks.Count; i++)
            {
                MarkdownBlock block = blocks[i];

                if (!first)
                {
                    AppendText(box, "\n", UiFonts.Body, Palette.InkBody);
                }
                first = false;

                if (block.Kind == MarkdownBlockKind.Prose)
                {
                    RenderProseInlineSegment(box, block.Content, bgColor);
                    continue;
                }

                // Code / Table : single font, single ink color, no per line hacks.
                string label = CardLabel(block);
                AppendText(box, label, UiFonts.Tiny, Palette.Muted);
                AppendText(box, "\n", UiFonts.Tiny, Palette.Muted);
                AppendText(box, HRule, UiFonts.Code, Palette.BorderSubtle);
                AppendText(box, "\n", UiFonts.Code, Palette.Ink);

                box.SelectionFont = UiFonts.Code;
                box.SelectionColor = Palette.Ink;
                box.SelectionBackColor = bgColor;
                box.SelectionStart = box.TextLength;
                box.SelectionLength = 0;
                box.SelectedText = (block.Content == null) ? string.Empty : block.Content;

                box.SelectionBackColor = bgColor;
            }

            box.SelectionStart = 0;
            box.SelectionLength = 0;
            }
            finally
            {
                Native.SendMessage(box.Handle, Native.WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                box.Invalidate();
            }
        }

        // -------------------------------------------------------------------
        // Internals
        // -------------------------------------------------------------------

        private static void RenderProseInlineSegment(RichTextBox box, string content, Color bgColor)
        {
            Font bodyFont = UiFonts.Body;
            Color bodyColor = Palette.InkBody;

            box.SelectionFont = bodyFont;
            box.SelectionColor = bodyColor;
            box.SelectionBackColor = bgColor;

            string text = (content == null) ? string.Empty : content;
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    AppendText(box, "\n", bodyFont, bodyColor);
                }

                string t = lines[i].TrimEnd();
                int level = HeadingLevel(t);
                if (level > 0)
                {
                    AppendText(box, t.Substring(level).Trim(), UiFonts.Heading, Palette.Ink);
                    continue;
                }
                if (IsHorizontalRule(t))
                {
                    AppendText(box, HRule, bodyFont, Palette.Border);
                    continue;
                }

                string q = t.TrimStart();
                if (q.StartsWith(">"))
                {
                    AppendText(box, "│ ", bodyFont, Palette.Muted);
                    string inner = q.Substring(1);
                    if (inner.StartsWith(" "))
                    {
                        inner = inner.Substring(1);
                    }
                    AppendInline(box, inner, bodyFont, Palette.Muted, Palette.Muted, Palette.Muted);
                    continue;
                }

                string l = t.TrimStart();
                if (l.StartsWith("- ") || l.StartsWith("* "))
                {
                    int indent = t.Length - t.TrimStart().Length;
                    AppendText(box, new string(' ', indent), bodyFont, bodyColor);
                    AppendText(box, "• ", bodyFont, Palette.Muted);
                    AppendInline(box, l.Substring(2), bodyFont, bodyColor, Palette.Ink, Palette.Ink);
                    continue;
                }

                int dot = OrderedMarkerLength(l);
                if (dot > 0)
                {
                    AppendText(box, l.Substring(0, dot), bodyFont, bodyColor);
                    AppendInline(box, l.Substring(dot), bodyFont, bodyColor, Palette.Ink, Palette.Ink);
                    continue;
                }

                AppendInline(box, t, bodyFont, bodyColor, Palette.Ink, Palette.Ink);
            }

            box.SelectionBackColor = bgColor;
        }

        private static void AppendInline(
            RichTextBox box,
            string text,
            Font baseFont,
            Color baseColor,
            Color codeColor,
            Color linkColor)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            int i = 0;
            int plainStart = 0;

            while (i < text.Length)
            {
                char c = text[i];

                if (c == '`')
                {
                    int end = text.IndexOf('`', i + 1);
                    if (end > i + 1)
                    {
                        FlushPlain(box, text, plainStart, i, baseFont, baseColor);
                        AppendText(box, text.Substring(i + 1, end - i - 1), UiFonts.Code, codeColor);
                        i = end + 1;
                        plainStart = i;
                        continue;
                    }
                }

                if (c == '*' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    int end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (end > i + 1)
                    {
                        FlushPlain(box, text, plainStart, i, baseFont, baseColor);
                        using (Font bold = new Font(baseFont, FontStyle.Bold))
                        {
                            AppendText(box, text.Substring(i + 2, end - i - 2), bold, baseColor);
                        }
                        i = end + 2;
                        plainStart = i;
                        continue;
                    }
                }

                if (c == '~' && i + 1 < text.Length && text[i + 1] == '~')
                {
                    int end = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                    if (end > i + 1)
                    {
                        FlushPlain(box, text, plainStart, i, baseFont, baseColor);
                        Font strike = new Font(baseFont, FontStyle.Strikeout);
                        AppendText(box, text.Substring(i + 2, end - i - 2), strike, baseColor);
                        strike.Dispose();
                        i = end + 2;
                        plainStart = i;
                        continue;
                    }
                }

                if (c == '[')
                {
                    int close = text.IndexOf(']', i + 1);
                    if (close > i + 1 && close + 1 < text.Length && text[close + 1] == '(')
                    {
                        int rp = text.IndexOf(')', close + 2);
                        if (rp > close + 1)
                        {
                            FlushPlain(box, text, plainStart, i, baseFont, baseColor);
                            AppendText(box, text.Substring(i + 1, close - i - 1), baseFont, linkColor);
                            i = rp + 1;
                            plainStart = i;
                            continue;
                        }
                    }
                }

                i = i + 1;
            }

            FlushPlain(box, text, plainStart, text.Length, baseFont, baseColor);
        }

        private static void FlushPlain(
            RichTextBox box,
            string text,
            int start,
            int end,
            Font baseFont,
            Color baseColor)
        {
            if (end <= start)
            {
                return;
            }
            AppendText(box, text.Substring(start, end - start), baseFont, baseColor);
        }

        private static void AppendText(RichTextBox box, string s, Font font, Color color)
        {
            if (string.IsNullOrEmpty(s))
            {
                return;
            }
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
            box.SelectionFont = font;
            box.SelectionColor = color;
            box.SelectedText = s;
        }

        private static int HeadingLevel(string trimmed)
        {
            if (string.IsNullOrEmpty(trimmed))
            {
                return 0;
            }
            int n = 0;
            while (n < trimmed.Length && n < 6 && trimmed[n] == '#')
            {
                n = n + 1;
            }
            if (n == 0)
            {
                return 0;
            }
            if (n >= trimmed.Length)
            {
                return n;
            }
            if (trimmed[n] != ' ')
            {
                return 0;
            }
            return n;
        }

        private static bool IsHorizontalRule(string trimmed)
        {
            if (string.IsNullOrEmpty(trimmed) || trimmed.Length < 3)
            {
                return false;
            }
            char c = trimmed[0];
            if (c != '-' && c != '*' && c != '_')
            {
                return false;
            }
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (trimmed[i] != c)
                {
                    return false;
                }
            }
            return true;
        }

        private static int OrderedMarkerLength(string trimmed)
        {
            if (string.IsNullOrEmpty(trimmed))
            {
                return 0;
            }
            int i = 0;
            while (i < trimmed.Length && char.IsDigit(trimmed[i]))
            {
                i = i + 1;
            }
            if (i == 0)
            {
                return 0;
            }
            if (i + 1 >= trimmed.Length)
            {
                return 0;
            }
            if (trimmed[i] != '.' && trimmed[i] != ')')
            {
                return 0;
            }
            if (trimmed[i + 1] != ' ')
            {
                return 0;
            }
            return i + 2;
        }

        internal static string CardLabel(MarkdownBlock block)
        {
            if (block == null)
            {
                return "代码";
            }
            if (block.Kind == MarkdownBlockKind.Table)
            {
                return "表格";
            }
            if (string.IsNullOrEmpty(block.Language))
            {
                return "代码";
            }
            return block.Language;
        }
    }

    /// <summary>Streaming / block Markdown message body.</summary>
    internal class MarkdownMessageBody : Panel
    {
        private const int BlockGap = 8;
        private const int CardHeaderH = 28;
        private const int CardPadBottom = 10;
        private const int CardPadSide = 12;

        private sealed class CodeCard
        {
            public RoundPanel Card;
            public CleanLabel Lang;
            public IconButton Copy;
            public ReadOnlyRichTextBox Code;
            public MarkdownBlock Block;
            public Font CodeFont;
            public Timer RestoreTimer;
        }

        private readonly ReadOnlyRichTextBox _streamBox;
        private readonly List<Control> _blocks;
        private readonly List<CodeCard> _codeCards;

        private string _lastText;
        private bool _lastStreaming;
        private bool _lastDark;
        private bool _hasContent;

        public MarkdownMessageBody()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);

            BackColor = Palette.CanvasBg;
            Margin = Padding.Empty;
            Padding = Padding.Empty;

            _blocks = new List<Control>();
            _codeCards = new List<CodeCard>();

            _streamBox = new ReadOnlyRichTextBox();
            _streamBox.WordWrap = true;
            _streamBox.ScrollBars = RichTextBoxScrollBars.None;
            _streamBox.BorderStyle = BorderStyle.None;
            _streamBox.BackColor = Palette.CanvasBg;
            _streamBox.ForeColor = Palette.InkBody;
            _streamBox.Font = UiFonts.Body;
            _streamBox.Visible = true;
            Controls.Add(_streamBox);
        }

        // -------------------------------------------------------------------
        // Public API
        // -------------------------------------------------------------------

        public void SetContent(string markdown, bool streaming)
        {
            bool dark = Palette.IsDark;
            if (_hasContent
                && string.Equals(markdown, _lastText, StringComparison.Ordinal)
                && streaming == _lastStreaming
                && dark == _lastDark)
            {
                return;
            }

            _lastText = markdown;
            _lastStreaming = streaming;
            _lastDark = dark;
            _hasContent = true;

            BackColor = Palette.CanvasBg;

            if (streaming)
            {
                ClearBlocks();
                _streamBox.Visible = true;
                _streamBox.BackColor = Palette.CanvasBg;
                _streamBox.ForeColor = Palette.InkBody;
                _streamBox.Font = UiFonts.Body;
                _streamBox.Text = (markdown == null) ? string.Empty : markdown;
                return;
            }

            List<MarkdownBlock> blocks = MarkdownBlockParser.Parse(markdown ?? string.Empty);

            bool simple = true;
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blocks[i].Kind != MarkdownBlockKind.Prose)
                {
                    simple = false;
                    break;
                }
            }

            if (simple && blocks.Count <= 1)
            {
                ClearBlocks();
                _streamBox.Visible = true;
                MarkdownRichRenderer.RenderProse(
                    _streamBox,
                    (blocks.Count == 1) ? blocks[0].Content : string.Empty,
                    Palette.CanvasBg);
                return;
            }

            _streamBox.Visible = false;
            ClearBlocks();

            for (int i = 0; i < blocks.Count; i++)
            {
                Control ctl = CreateBlockControl(blocks[i]);
                if (ctl == null)
                {
                    continue;
                }
                _blocks.Add(ctl);
                Controls.Add(ctl);
            }
        }

        public int LayoutForWidth(int width)
        {
            if (width < 120)
            {
                width = 120;
            }

            if (_streamBox.Visible)
            {
                int h = MarkdownRichRenderer.MeasureRichTextBoxHeight(_streamBox, width);
                _streamBox.SetBounds(0, 0, width, h);
                Size = new Size(width, h);
                return h;
            }

            int y = 0;
            for (int i = 0; i < _blocks.Count; i++)
            {
                Control ctl = _blocks[i];

                ReadOnlyRichTextBox rtb = ctl as ReadOnlyRichTextBox;
                if (rtb != null)
                {
                    int h = MarkdownRichRenderer.MeasureRichTextBoxHeight(rtb, width);
                    rtb.SetBounds(0, y, width, h);
                    y = y + h + BlockGap;
                    continue;
                }

                CodeCard card = FindCard(ctl);
                if (card == null)
                {
                    y = y + BlockGap;
                    continue;
                }

                int maxLineW = 0;
                string content = (card.Block == null || card.Block.Content == null)
                    ? string.Empty
                    : card.Block.Content;
                string[] lines = content.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                for (int k = 0; k < lines.Length; k++)
                {
                    int w = TextRenderer.MeasureText(lines[k], card.CodeFont).Width;
                    if (w > maxLineW)
                    {
                        maxLineW = w;
                    }
                }

                bool needHScroll = maxLineW > (width - (CardPadSide * 2));
                card.Code.ScrollBars = needHScroll
                    ? RichTextBoxScrollBars.Horizontal
                    : RichTextBoxScrollBars.None;

                int codeH = MarkdownRichRenderer.MeasureRichTextBoxHeight(card.Code, width - (CardPadSide * 2));
                if (needHScroll)
                {
                    codeH = codeH + 20;
                }

                int cardH = CardHeaderH + codeH + CardPadBottom;
                card.Card.SetBounds(0, y, width, cardH);

                const int btnSize = 22;
                card.Copy.SetBounds(width - btnSize - 8, 3, btnSize, btnSize);
                card.Lang.SetBounds(10, 6, Math.Max(40, width - btnSize - 24), 18);

                card.Code.SetBounds(
                    CardPadSide,
                    CardHeaderH + 2,
                    width - (CardPadSide * 2),
                    Math.Max(18, codeH - 2));

                y = y + cardH + BlockGap;
            }

            int totalH = (_blocks.Count == 0) ? 0 : (y - BlockGap);
            if (totalH < 0)
            {
                totalH = 0;
            }
            Size = new Size(width, totalH);
            return totalH;
        }

        public void ApplyTheme()
        {
            _lastDark = !Palette.IsDark;
            if (!_hasContent)
            {
                return;
            }
            SetContent(_lastText, _lastStreaming);
            if (Width > 0)
            {
                LayoutForWidth(Width);
            }
        }

        // -------------------------------------------------------------------
        // Internals
        // -------------------------------------------------------------------

        private Control CreateBlockControl(MarkdownBlock block)
        {
            if (block == null)
            {
                return null;
            }

            if (block.Kind == MarkdownBlockKind.Prose)
            {
                ReadOnlyRichTextBox rtb = new ReadOnlyRichTextBox();
                rtb.WordWrap = true;
                rtb.ScrollBars = RichTextBoxScrollBars.None;
                rtb.BorderStyle = BorderStyle.None;
                rtb.BackColor = Palette.CanvasBg;
                rtb.Font = UiFonts.Body;
                MarkdownRichRenderer.RenderProse(rtb, block.Content, Palette.CanvasBg);
                return rtb;
            }

            CodeCard card = new CodeCard();
            card.Block = block;
            card.CodeFont = UiFonts.Code;

            card.Card = new RoundPanel();
            card.Card.Radius = 10;
            card.Card.FillColor = Palette.CodeBg;
            card.Card.BorderColor = Palette.BorderSubtle;
            card.Card.BorderWidth = 1f;
            card.Card.TopHighlight = true;

            card.Lang = new CleanLabel();
            card.Lang.Text = MarkdownRichRenderer.CardLabel(block);
            card.Lang.Font = UiFonts.Tiny;
            card.Lang.ForeColor = Palette.Muted;
            card.Lang.BackColor = Palette.CodeBg;
            card.Lang.Location = new Point(10, 6);
            card.Lang.Size = new Size(160, 18);

            card.Copy = new IconButton(UiIcon.Copy, 22);
            card.Copy.HoverColor = Palette.SurfaceHover;
            card.Copy.PressColor = Palette.SurfaceActive;
            card.Copy.IconColor = Palette.Muted;
            card.Copy.Location = new Point(0, 3);

            string content = (block.Content == null) ? string.Empty : block.Content;
            card.Copy.Click += delegate
            {
                CopyToClipboard(content, card);
            };

            card.Code = new ReadOnlyRichTextBox();
            card.Code.WordWrap = false;
            card.Code.ScrollBars = RichTextBoxScrollBars.None;
            card.Code.BorderStyle = BorderStyle.None;
            card.Code.BackColor = Palette.CodeBg;
            card.Code.ForeColor = Palette.Ink;
            card.Code.SelectionBackColor = Palette.CodeBg;
            card.Code.Font = UiFonts.Code;
            card.Code.Text = content;

            card.Card.Controls.Add(card.Lang);
            card.Card.Controls.Add(card.Copy);
            card.Card.Controls.Add(card.Code);

            _codeCards.Add(card);
            return card.Card;
        }

        private static void CopyToClipboard(string content, CodeCard card)
        {
            try
            {
                Clipboard.SetText(content ?? string.Empty);
            }
            catch
            {
                return;
            }

            if (card.Copy == null)
            {
                return;
            }

            card.Copy.LeftIcon = UiIcon.Check;
            card.Copy.IconColor = Palette.Ink;
            card.Copy.Invalidate();

            if (card.RestoreTimer != null)
            {
                card.RestoreTimer.Stop();
                card.RestoreTimer.Dispose();
                card.RestoreTimer = null;
            }

            Timer timer = new Timer();
            timer.Interval = 1200;
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                if (card.Copy != null && !card.Copy.IsDisposed)
                {
                    card.Copy.LeftIcon = UiIcon.Copy;
                    card.Copy.IconColor = Palette.Muted;
                    card.Copy.Invalidate();
                }
                if (card.RestoreTimer == timer)
                {
                    card.RestoreTimer = null;
                }
            };
            card.RestoreTimer = timer;
            timer.Start();
        }

        private CodeCard FindCard(Control ctl)
        {
            for (int i = 0; i < _codeCards.Count; i++)
            {
                if (_codeCards[i].Card == ctl)
                {
                    return _codeCards[i];
                }
            }
            return null;
        }

        private void ClearBlocks()
        {
            for (int i = 0; i < _blocks.Count; i++)
            {
                Control ctl = _blocks[i];
                if (ctl == null)
                {
                    continue;
                }
                Controls.Remove(ctl);
                ctl.Dispose();
            }
            _blocks.Clear();

            for (int i = 0; i < _codeCards.Count; i++)
            {
                CodeCard card = _codeCards[i];
                if (card.RestoreTimer != null)
                {
                    card.RestoreTimer.Stop();
                    card.RestoreTimer.Dispose();
                    card.RestoreTimer = null;
                }
            }
            _codeCards.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearBlocks();
            }
            base.Dispose(disposing);
        }
    }
}