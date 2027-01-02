using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LoomC
{
    internal static class ScrollNative
    {
        public const int SB_VERT = 1;
        public const uint SIF_ALL = 0x17;

        public const int EM_GETSCROLLPOS = 0x04DD;
        public const int EM_SETSCROLLPOS = 0x04DE;
        public const int WM_VSCROLL = 0x0115;
        public const int SB_BOTTOM = 7;

        [StructLayout(LayoutKind.Sequential)]
        public struct SCROLLINFO
        {
            public int cbSize;
            public uint fMask;
            public int nMin;
            public int nMax;
            public int nPage;
            public int nPos;
            public int nTrackPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = false)]
        public static extern bool GetScrollInfo(IntPtr hwnd, int fnBar, ref SCROLLINFO lpsi);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = false)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref POINT lParam);

        public static bool IsRichBoxNearBottom(RichTextBox box, int tolerancePx)
        {
            if (box == null)
            {
                return true;
            }

            if (!box.IsHandleCreated)
            {
                return true;
            }

            SCROLLINFO si = new SCROLLINFO();
            si.cbSize = Marshal.SizeOf(typeof(SCROLLINFO));
            si.fMask = SIF_ALL;
            si.nMin = 0;
            si.nMax = 0;
            si.nPage = 0;
            si.nPos = 0;
            si.nTrackPos = 0;

            if (!GetScrollInfo(box.Handle, SB_VERT, ref si))
            {
                return true;
            }

            if (si.nMax <= si.nPage)
            {
                return true;
            }

            int tol = Math.Max(4, tolerancePx);
            return (si.nPos + si.nPage) >= (si.nMax - tol);
        }

        public static POINT GetRichScrollPos(RichTextBox box)
        {
            POINT pt = new POINT();
            pt.X = 0;
            pt.Y = 0;

            if (box == null || !box.IsHandleCreated)
            {
                return pt;
            }

            SendMessage(box.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref pt);
            return pt;
        }

        public static void SetRichScrollPos(RichTextBox box, POINT pt)
        {
            if (box == null || !box.IsHandleCreated)
            {
                return;
            }

            POINT local = pt;
            SendMessage(box.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref local);
        }

        public static void ScrollRichBoxToBottom(RichTextBox box)
        {
            if (box == null || !box.IsHandleCreated)
            {
                return;
            }

            Native.SendMessage(box.Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, IntPtr.Zero);
        }

        public static void AppendStreamingTextSmart(RichTextBox box, string newText, bool isSameDoc, bool forceBottom)
        {
            if (box == null)
            {
                return;
            }

            string prev = (box.Text ?? string.Empty).Replace("\r\n", "\n");
            string normNew = (newText ?? string.Empty).Replace("\r\n", "\n");

            bool follow = forceBottom || IsRichBoxNearBottom(box, 36);
            POINT saved = GetRichScrollPos(box);

            bool handleOk = box.IsHandleCreated;

            if (handleOk)
            {
                Native.SendMessage(box.Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            }

            try
            {
                bool incremental = false;
                if (isSameDoc
                    && normNew.Length > prev.Length
                    && normNew.StartsWith(prev, StringComparison.Ordinal))
                {
                    string delta = normNew.Substring(prev.Length);
                    if (delta.Length > 0)
                    {
                        box.AppendText(delta);
                        incremental = true;
                    }
                }

                if (!incremental)
                {
                    box.Text = normNew;
                }
            }
            finally
            {
                if (handleOk)
                {
                    Native.SendMessage(box.Handle, Native.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                }

                box.Invalidate();
            }

            if (follow)
            {
                ScrollRichBoxToBottom(box);
            }
            else
            {
                SetRichScrollPos(box, saved);
            }
        }

        private static POINT CreateZeroPoint()
        {
            POINT pt = new POINT();
            pt.X = 0;
            pt.Y = 0;
            return pt;
        }
    }

    internal class SlimOverlayScrollBar : Control
    {
        private const int BaseThumbWidth = 4;
        private const int HoverThumbWidth = 6;
        private const int MinThumbHeight = 26;

        private bool _hover;
        private bool _dragging;
        private int _dragStartMouseY;
        private int _dragStartOffset;
        private float _thumbWidth;
        private float _targetThumbWidth;
        private Timer _animTimer;

        private Color _trackColor;
        private int _contentHeight;
        private int _viewportHeight;
        private int _scrollOffset;

        public SlimOverlayScrollBar()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);

            UpdateStyles();

            _trackColor = Palette.CanvasBg;
            _thumbWidth = BaseThumbWidth;
            _targetThumbWidth = BaseThumbWidth;

            Width = 10;
            BackColor = _trackColor;

            _animTimer = new Timer();
            _animTimer.Interval = 16;
            _animTimer.Enabled = false;
            _animTimer.Tick += new EventHandler(AnimTimer_Tick);
        }

        public Color TrackColor
        {
            get { return _trackColor; }
            set
            {
                if (_trackColor.Equals(value))
                {
                    return;
                }

                _trackColor = value;
                try
                {
                    BackColor = value;
                }
                catch
                {
                }

                Invalidate();
            }
        }

        public int ContentHeight
        {
            get { return _contentHeight; }
        }

        public int ViewportHeight
        {
            get { return _viewportHeight; }
        }

        public int ScrollOffset
        {
            get { return _scrollOffset; }
        }

        public bool HasOverflow
        {
            get { return _contentHeight > _viewportHeight && _viewportHeight > 0; }
        }

        public event Action<int> ScrollRequested;

        public void Sync(int contentHeight, int viewportHeight, int scrollOffset)
        {
            int maxOffset = contentHeight - viewportHeight;
            if (maxOffset < 0)
            {
                maxOffset = 0;
            }

            if (scrollOffset < 0)
            {
                scrollOffset = 0;
            }

            if (scrollOffset > maxOffset)
            {
                scrollOffset = maxOffset;
            }

            bool changed = false;

            if (_contentHeight != contentHeight)
            {
                _contentHeight = contentHeight;
                changed = true;
            }

            if (_viewportHeight != viewportHeight)
            {
                _viewportHeight = viewportHeight;
                changed = true;
            }

            if (_scrollOffset != scrollOffset)
            {
                _scrollOffset = scrollOffset;
                changed = true;
            }

            if (changed)
            {
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            _targetThumbWidth = HoverThumbWidth;
            StartAnim();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            if (!_dragging)
            {
                _targetThumbWidth = BaseThumbWidth;
                StartAnim();
            }

            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (!HasOverflow)
            {
                return;
            }

            Rectangle thumb = GetThumbRect();

            if (e.Button == MouseButtons.Left)
            {
                if (thumb.Contains(e.Location))
                {
                    _dragging = true;
                    _dragStartMouseY = e.Y;
                    _dragStartOffset = _scrollOffset;
                    _targetThumbWidth = HoverThumbWidth;
                    StartAnim();
                    Capture = true;
                    Invalidate();
                }
                else
                {
                    int maxOffset = Math.Max(0, _contentHeight - _viewportHeight);
                    int maxTravel = Math.Max(1, Height - thumb.Height);
                    int targetY = e.Y - (thumb.Height / 2);
                    if (targetY < 0)
                    {
                        targetY = 0;
                    }

                    if (targetY > maxTravel)
                    {
                        targetY = maxTravel;
                    }

                    int newOffset = (int)((long)targetY * maxOffset / maxTravel);
                    RaiseScroll(newOffset);

                    _dragging = true;
                    _dragStartMouseY = e.Y;
                    _dragStartOffset = newOffset;
                    _targetThumbWidth = HoverThumbWidth;
                    StartAnim();
                    Capture = true;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_dragging)
            {
                int maxOffset = Math.Max(0, _contentHeight - _viewportHeight);
                int maxTravel = Math.Max(1, Height - GetThumbRect().Height);
                int dy = e.Y - _dragStartMouseY;
                int newOffset = _dragStartOffset + (int)((long)dy * maxOffset / maxTravel);
                RaiseScroll(newOffset);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                if (!_hover)
                {
                    _targetThumbWidth = BaseThumbWidth;
                    StartAnim();
                }

                Invalidate();
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_dragging && !Capture)
            {
                _dragging = false;
                if (!_hover)
                {
                    _targetThumbWidth = BaseThumbWidth;
                    StartAnim();
                }
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle full = new Rectangle(0, 0, Width, Height);
            using (SolidBrush trackBrush = new SolidBrush(_trackColor))
            {
                g.FillRectangle(trackBrush, full);
            }

            if (!HasOverflow)
            {
                return;
            }

            Rectangle thumb = GetThumbRect();
            if (thumb.Height <= 0)
            {
                return;
            }

            Color thumbColor = ThumbColor();
            float radius = Math.Min(thumb.Width, thumb.Height) / 2f;

            using (GraphicsPath path = Gfx.RoundRect(new RectangleF(thumb.X, thumb.Y, thumb.Width, thumb.Height), radius))
            using (SolidBrush brush = new SolidBrush(thumbColor))
            {
                g.FillPath(brush, path);
            }
        }

        private Color ThumbColor()
        {
            bool active = _hover || _dragging;

            if (Palette.IsDark)
            {
                return active ? Color.FromArgb(113, 113, 122) : Color.FromArgb(63, 63, 70);
            }

            return active ? Color.FromArgb(161, 161, 170) : Color.FromArgb(209, 209, 214);
        }

        private Rectangle GetThumbRect()
        {
            int h = Height;
            int thumbHeight = (int)Math.Round((double)_viewportHeight * h / Math.Max(1, _contentHeight));
            if (thumbHeight < MinThumbHeight)
            {
                thumbHeight = MinThumbHeight;
            }

            if (thumbHeight > h)
            {
                thumbHeight = h;
            }

            int maxOffset = Math.Max(0, _contentHeight - _viewportHeight);
            int maxTravel = Math.Max(0, h - thumbHeight);

            int y = 0;
            if (maxOffset > 0 && maxTravel > 0)
            {
                y = (int)((long)_scrollOffset * maxTravel / maxOffset);
            }

            if (y < 0)
            {
                y = 0;
            }

            if (y > maxTravel)
            {
                y = maxTravel;
            }

            int w = (int)Math.Round(_thumbWidth);
            if (w < 1)
            {
                w = 1;
            }

            if (w > Width)
            {
                w = Width;
            }

            int x = (Width - w) / 2;
            return new Rectangle(x, y, w, thumbHeight);
        }

        private void RaiseScroll(int newOffset)
        {
            int maxOffset = Math.Max(0, _contentHeight - _viewportHeight);
            if (newOffset < 0)
            {
                newOffset = 0;
            }

            if (newOffset > maxOffset)
            {
                newOffset = maxOffset;
            }

            if (newOffset == _scrollOffset)
            {
                return;
            }

            Action<int> handler = ScrollRequested;
            if (handler != null)
            {
                handler(newOffset);
            }
        }

        private void StartAnim()
        {
            if (_animTimer != null && !_animTimer.Enabled)
            {
                _animTimer.Start();
            }
        }

        private void AnimTimer_Tick(object sender, EventArgs e)
        {
            float diff = _targetThumbWidth - _thumbWidth;

            if (Math.Abs(diff) < 0.05f)
            {
                _thumbWidth = _targetThumbWidth;
                _animTimer.Stop();
            }
            else
            {
                _thumbWidth += diff * 0.35f;
            }

            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_animTimer != null)
                {
                    _animTimer.Stop();
                    _animTimer.Dispose();
                    _animTimer = null;
                }
            }

            base.Dispose(disposing);
        }
    }

    internal class SeamlessRichTextHost : Panel
    {
        private const int OverlayWidth = 10;

        private ReadOnlyRichTextBox _innerBox;
        private SlimOverlayScrollBar _bar;
        private bool _layoutGuard;

        public SeamlessRichTextHost()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);

            UpdateStyles();

            BackColor = Palette.CanvasBg;

            _innerBox = new ReadOnlyRichTextBox();
            _innerBox.BorderStyle = BorderStyle.None;
            _innerBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            _innerBox.DetectUrls = false;
            _innerBox.WordWrap = true;
            _innerBox.BackColor = Palette.CanvasBg;
            _innerBox.ForeColor = Palette.InkBody;
            _innerBox.Dock = DockStyle.None;
            _innerBox.Location = new Point(0, 0);
            _innerBox.VScroll += new EventHandler(InnerBox_VScroll);
            _innerBox.TextChanged += new EventHandler(InnerBox_TextChanged);
            _innerBox.Resize += new EventHandler(InnerBox_Resize);
            Controls.Add(_innerBox);

            _bar = new SlimOverlayScrollBar();
            _bar.TrackColor = Palette.CanvasBg;
            _bar.ScrollRequested += new Action<int>(Bar_ScrollRequested);
            Controls.Add(_bar);
            _bar.BringToFront();

            this.Resize += new EventHandler(SeamlessRichTextHost_Resize);
        }

        public ReadOnlyRichTextBox InnerBox
        {
            get { return _innerBox; }
        }

        public SlimOverlayScrollBar OverlayBar
        {
            get { return _bar; }
        }

        public void SetSurfaceColors(Color bg, Color fg)
        {
            BackColor = bg;
            _innerBox.BackColor = bg;
            _innerBox.ForeColor = fg;
            _bar.TrackColor = bg;
            _bar.Invalidate();
            _innerBox.Invalidate();
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LayoutChildren();
            SyncOverlay();
        }

        private void SeamlessRichTextHost_Resize(object sender, EventArgs e)
        {
            LayoutChildren();
            SyncOverlay();
        }

        private void InnerBox_VScroll(object sender, EventArgs e)
        {
            SyncOverlay();
        }

        private void InnerBox_TextChanged(object sender, EventArgs e)
        {
            SyncOverlay();
        }

        private void InnerBox_Resize(object sender, EventArgs e)
        {
            SyncOverlay();
        }

        private void Bar_ScrollRequested(int newOffset)
        {
            if (_layoutGuard)
            {
                return;
            }

            if (_innerBox == null || !_innerBox.IsHandleCreated)
            {
                return;
            }

            ScrollNative.POINT pt = new ScrollNative.POINT();
            pt.X = 0;
            pt.Y = newOffset;
            ScrollNative.SetRichScrollPos(_innerBox, pt);
            SyncOverlay();
        }

        private void LayoutChildren()
        {
            if (_layoutGuard)
            {
                return;
            }

            _layoutGuard = true;
            try
            {
                int w = Width;
                int h = Height;

                int innerWidth = w + SystemInformation.VerticalScrollBarWidth;
                if (innerWidth < 1)
                {
                    innerWidth = 1;
                }

                if (h < 1)
                {
                    h = 1;
                }

                _innerBox.Bounds = new Rectangle(0, 0, innerWidth, h);

                int barX = w - OverlayWidth;
                if (barX < 0)
                {
                    barX = 0;
                }

                _bar.Bounds = new Rectangle(barX, 0, OverlayWidth, h);
            }
            finally
            {
                _layoutGuard = false;
            }
        }

        private void SyncOverlay()
        {
            if (_bar == null || _innerBox == null || !_innerBox.IsHandleCreated)
            {
                return;
            }

            ScrollNative.SCROLLINFO si = new ScrollNative.SCROLLINFO();
            si.cbSize = Marshal.SizeOf(typeof(ScrollNative.SCROLLINFO));
            si.fMask = ScrollNative.SIF_ALL;
            si.nMin = 0;
            si.nMax = 0;
            si.nPage = 0;
            si.nPos = 0;
            si.nTrackPos = 0;

            if (!ScrollNative.GetScrollInfo(_innerBox.Handle, ScrollNative.SB_VERT, ref si))
            {
                return;
            }

            _bar.Sync(si.nMax, si.nPage, si.nPos);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_innerBox != null)
                {
                    _innerBox.VScroll -= new EventHandler(InnerBox_VScroll);
                    _innerBox.TextChanged -= new EventHandler(InnerBox_TextChanged);
                    _innerBox.Resize -= new EventHandler(InnerBox_Resize);
                }

                if (_bar != null)
                {
                    _bar.ScrollRequested -= new Action<int>(Bar_ScrollRequested);
                }
            }

            base.Dispose(disposing);
        }
    }
}