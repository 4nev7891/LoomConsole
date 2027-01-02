// Shared Flat Monochrome UI Kit v7 (Antigravity x Linear x DSH) for QwenBasaltConsole.
// Unified outer shell, zero-idle-CPU 60 FPS AnimClock, zero native ComboBox/CheckBox chrome.
// Target: .NET Framework 4.x csc.exe (C# 5.0 compatible).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LoomC
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS
        {
            public int Left, Right, Top, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct NCCALCSIZE_PARAMS
        {
            public RECT rgrc0, rgrc1, rgrc2;
            public IntPtr lppos;
        }

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern bool HideCaret(IntPtr hWnd);

        public const int SW_SHOWNOACTIVATE = 4;
        public const int SW_RESTORE = 9;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public static void SurfaceWithoutActivation(IntPtr hWnd, bool wasMinimized, bool keepTopMost)
        {
            if (hWnd == IntPtr.Zero) return;
            try
            {
                if (wasMinimized) ShowWindow(hWnd, SW_SHOWNOACTIVATE);
                SetWindowPos(hWnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                if (!keepTopMost)
                    SetWindowPos(hWnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX() { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        public const int EM_GETLINECOUNT = 0x00BA;
        public const int WM_SETREDRAW = 0x000B;
        public const int WM_NCCALCSIZE = 0x0083;
        public const int WM_NCHITTEST = 0x0084;
        public const int SM_CXSIZEFRAME = 32;
        public const int SM_CYSIZEFRAME = 33;
        public const int SM_CXPADDEDBORDER = 92;

        public const int HTCLIENT = 1;
        public const int HTCAPTION = 2;
        public const int HTLEFT = 10;
        public const int HTRIGHT = 11;
        public const int HTTOP = 12;
        public const int HTTOPLEFT = 13;
        public const int HTTOPRIGHT = 14;
        public const int HTBOTTOM = 15;
        public const int HTBOTTOMLEFT = 16;
        public const int HTBOTTOMRIGHT = 17;

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern int SetPreferredAppMode(int preferredAppMode);

        [DllImport("uxtheme.dll", EntryPoint = "#133", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool AllowDarkModeForWindow(IntPtr hWnd, bool allow);

        public static void ApplyAppDarkMode(bool dark)
        {
            try { SetPreferredAppMode(dark ? 2 : 3); } // 2 = ForceDark, 3 = ForceLight
            catch { }
        }

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWA_BORDER_COLOR = 34;
        public const int DWMWA_CAPTION_COLOR = 35;
        public const int DWMWA_TEXT_COLOR = 36;
        public const int DWMWCP_ROUND = 2;
        public const int DWMWCP_ROUNDSMALL = 3;
        public const int CS_DROPSHADOW = 0x00020000;

        public static int ToColorRef(Color c)
        {
            return (c.B << 16) | (c.G << 8) | c.R;
        }

        public static void ApplyDwmDarkMode(IntPtr handle, bool dark)
        {
            if (handle == IntPtr.Zero) return;
            try
            {
                int val = dark ? 1 : 0;
                DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref val, sizeof(int));
            }
            catch { }
        }

        public static void ApplyScrollTheme(Control c)
        {
            if (c == null || !c.IsHandleCreated) return;
            try
            {
                AllowDarkModeForWindow(c.Handle, Palette.IsDark);
                SetWindowTheme(c.Handle, Palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch { }
        }

        public static bool TryApplyRoundedWindow(IntPtr handle, bool smallRadius)
        {
            try
            {
                ApplyDwmDarkMode(handle, Palette.IsDark);
                int pref = smallRadius ? DWMWCP_ROUNDSMALL : DWMWCP_ROUND;
                int hr = DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                int brd = ToColorRef(Palette.Border);
                DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref brd, sizeof(int));
                return hr == 0;
            }
            catch { return false; }
        }

        public static void ApplyDwmCaption(IntPtr handle, Color captionBg, Color textColor, Color borderColor)
        {
            try
            {
                ApplyDwmDarkMode(handle, Palette.IsDark);
                int cap = ToColorRef(captionBg);
                int txt = ToColorRef(textColor);
                int brd = ToColorRef(borderColor);
                DwmSetWindowAttribute(handle, DWMWA_CAPTION_COLOR, ref cap, sizeof(int));
                DwmSetWindowAttribute(handle, DWMWA_TEXT_COLOR, ref txt, sizeof(int));
                DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref brd, sizeof(int));
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }

        public static void EnableDwmShadowAndRound(IntPtr handle, Color borderColor)
        {
            try
            {
                ApplyDwmDarkMode(handle, Palette.IsDark);
                MARGINS m = new MARGINS { Left = 0, Right = 0, Top = 1, Bottom = 0 };
                DwmExtendFrameIntoClientArea(handle, ref m);
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                int brd = ToColorRef(borderColor);
                DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref brd, sizeof(int));
            }
            catch { }
        }
    }

    static class Palette
    {
        public static bool IsDark { get; private set; }

        // Layered neutral shell & workspace surfaces (Obsidian Dark default / Porcelain Light)
        public static Color ShellBg;
        public static Color ShellHover;
        public static Color ShellActive;
        public static Color SidebarBg;

        public static Color CanvasBg;
        public static Color TrayBg;
        public static Color CardBg;
        public static Color FlatSurface;
        public static Color RowHover;
        public static Color Surface;
        public static Color SurfaceHover;
        public static Color SurfaceActive;

        public static Color Border;
        public static Color BorderSubtle;
        public static Color BorderStrong;
        public static Color BorderFocus;
        public static Color TopHighlight;

        public static Color Primary;
        public static Color PrimaryHover;
        public static Color PrimaryPress;
        public static Color OnPrimary;

        public static Color Ink;
        public static Color InkBody;
        public static Color Muted;
        public static Color Subtle;

        public static Color CodeBg;
        public static Color ThinkBg;
        public static Color UserBubbleBg;
        public static Color BarMuted;

        public static Color CloseHover;
        public static Color AccentBlue;
        public static Color AccentViolet;

        // Restrained semantic state tokens
        public static Color GreenDot;
        public static Color GreenText;
        public static Color GreenFill;
        public static Color GreenBorder;

        public static Color AmberDot;
        public static Color AmberText;
        public static Color AmberFill;

        public static Color RedDot;
        public static Color RedText;
        public static Color RedFill;
        public static Color RedHover;
        public static Color RedBorder;

        static Palette()
        {
            ApplyTheme(true);
        }

        public static void ApplyTheme(bool dark)
        {
            IsDark = dark;
            Native.ApplyAppDarkMode(dark);
            CloseHover = Color.FromArgb(232, 17, 35); // #E81123

            if (dark)
            {
                // Obsidian Dark — layered cool graphite (zero dead #000 crush, high-craft contrast)
                ShellBg       = Color.FromArgb(12, 13, 16);    // #0C0D10
                ShellHover    = Color.FromArgb(22, 24, 29);    // #16181D
                ShellActive   = Color.FromArgb(30, 32, 39);    // #1E2027
                SidebarBg     = ShellBg;

                CanvasBg      = Color.FromArgb(17, 18, 22);    // #111216
                TrayBg        = Color.FromArgb(22, 24, 29);    // #16181D
                CardBg        = Color.FromArgb(27, 29, 36);    // #1B1D24
                FlatSurface   = Color.FromArgb(23, 25, 31);    // #17191F
                RowHover      = Color.FromArgb(25, 27, 34);    // #191B22
                Surface       = Color.FromArgb(29, 32, 39);    // #1D2027
                SurfaceHover  = Color.FromArgb(38, 41, 50);    // #262932
                SurfaceActive = Color.FromArgb(46, 50, 61);    // #2E323D

                Border        = Color.FromArgb(37, 40, 50);    // #252832
                BorderSubtle  = Color.FromArgb(28, 30, 38);    // #1C1E26
                BorderStrong  = Color.FromArgb(54, 58, 72);    // #363A48
                BorderFocus   = Color.FromArgb(88, 95, 118);   // #585F76
                TopHighlight  = Color.FromArgb(20, 255, 255, 255);

                Primary       = Color.FromArgb(241, 242, 245); // #F1F2F5
                PrimaryHover  = Color.FromArgb(255, 255, 255); // #FFFFFF
                PrimaryPress  = Color.FromArgb(214, 218, 226); // #D6DAE2
                OnPrimary     = Color.FromArgb(12, 13, 16);    // #0C0D10

                Ink           = Color.FromArgb(237, 239, 244); // #EDEFF4
                InkBody       = Color.FromArgb(206, 211, 222); // #CED3DE
                Muted         = Color.FromArgb(142, 148, 163); // #8E94A3
                Subtle        = Color.FromArgb(110, 116, 132); // #6E7484

                CodeBg        = Color.FromArgb(27, 30, 39);    // #1B1E27
                ThinkBg       = Color.FromArgb(21, 23, 29);    // #15171D
                UserBubbleBg  = Color.FromArgb(29, 32, 41);    // #1D2029
                BarMuted      = Color.FromArgb(54, 58, 72);    // #363A48

                AccentBlue    = Color.FromArgb(96, 165, 250);  // #60A5FA
                AccentViolet  = Color.FromArgb(167, 139, 250); // #A78BFA

                GreenDot      = Color.FromArgb(52, 211, 153);  // #34D399
                GreenText     = Color.FromArgb(74, 222, 128);  // #4ADE80
                GreenFill     = Color.FromArgb(20, 38, 31);    // #14261F
                GreenBorder   = Color.FromArgb(35, 74, 57);    // #234A39

                AmberDot      = Color.FromArgb(251, 191, 36);  // #FBBF24
                AmberText     = Color.FromArgb(252, 211, 77);  // #FCD34D
                AmberFill     = Color.FromArgb(41, 34, 20);    // #292214

                RedDot        = Color.FromArgb(248, 113, 113); // #F87171
                RedText       = Color.FromArgb(252, 165, 165); // #FCA5A5
                RedFill       = Color.FromArgb(44, 23, 26);    // #2C171A
                RedHover      = Color.FromArgb(60, 30, 34);    // #3C1E22
                RedBorder     = Color.FromArgb(127, 45, 51);   // #7F2D33
            }
            else
            {
                // Porcelain Light — warm stone shell & crisp white paper sheet
                ShellBg       = Color.FromArgb(243, 243, 241); // #F3F3F1
                ShellHover    = Color.FromArgb(232, 232, 229); // #E8E8E5
                ShellActive   = Color.FromArgb(223, 223, 219); // #DFDFDB
                SidebarBg     = ShellBg;

                CanvasBg      = Color.FromArgb(255, 255, 255); // #FFFFFF
                TrayBg        = Color.FromArgb(246, 246, 244); // #F6F6F4
                CardBg        = Color.FromArgb(255, 255, 255); // #FFFFFF
                FlatSurface   = Color.FromArgb(248, 248, 247); // #F8F8F7
                RowHover      = Color.FromArgb(245, 245, 243); // #F5F5F3
                Surface       = Color.FromArgb(241, 241, 239); // #F1F1EF
                SurfaceHover  = Color.FromArgb(232, 232, 229); // #E8E8E5
                SurfaceActive = Color.FromArgb(222, 222, 218); // #DEDEBA

                Border        = Color.FromArgb(228, 228, 225); // #E4E4E1
                BorderSubtle  = Color.FromArgb(239, 239, 236); // #EFEFEC
                BorderStrong  = Color.FromArgb(209, 209, 204); // #D1D1CC
                BorderFocus   = Color.FromArgb(136, 136, 145); // #888891
                TopHighlight  = Color.FromArgb(0, 255, 255, 255);

                Primary       = Color.FromArgb(24, 24, 27);    // #18181B
                PrimaryHover  = Color.FromArgb(39, 39, 42);    // #27272A
                PrimaryPress  = Color.FromArgb(9, 9, 11);      // #09090B
                OnPrimary     = Color.FromArgb(255, 255, 255); // #FFFFFF

                Ink           = Color.FromArgb(24, 24, 27);    // #18181B
                InkBody       = Color.FromArgb(46, 46, 51);    // #2E2E33
                Muted         = Color.FromArgb(108, 108, 117); // #6C6C75
                Subtle        = Color.FromArgb(142, 142, 152); // #8E8E98

                CodeBg        = Color.FromArgb(244, 244, 242);
                ThinkBg       = Color.FromArgb(249, 249, 248);
                UserBubbleBg  = Color.FromArgb(243, 243, 241);
                BarMuted      = Color.FromArgb(212, 212, 216);

                AccentBlue    = Color.FromArgb(37, 99, 235);
                AccentViolet  = Color.FromArgb(124, 58, 237);

                GreenDot      = Color.FromArgb(22, 163, 74);
                GreenText     = Color.FromArgb(21, 128, 61);
                GreenFill     = Color.FromArgb(236, 253, 245);
                GreenBorder   = Color.FromArgb(167, 243, 208);

                AmberDot      = Color.FromArgb(217, 119, 6);
                AmberText     = Color.FromArgb(180, 83, 9);
                AmberFill     = Color.FromArgb(255, 251, 235);

                RedDot        = Color.FromArgb(220, 38, 38);
                RedText       = Color.FromArgb(185, 28, 28);
                RedFill       = Color.FromArgb(254, 242, 242);
                RedHover      = Color.FromArgb(254, 226, 226);
                RedBorder     = Color.FromArgb(254, 202, 202);
            }
        }
    }

    // Zero-idle-CPU shared 60 FPS animation clock (timer STOPS completely when idle!)
    static class AnimClock
    {
        private class Entry
        {
            public object Key;
            public bool Continuous;
            public long StartTicks;
            public double DurationMs;
            public Action<float> OnFrame;
            public Action OnDone;
            public Func<bool> Step;
        }

        private static readonly Stopwatch _sw = Stopwatch.StartNew();
        private static readonly List<Entry> _entries = new List<Entry>();
        private static System.Windows.Forms.Timer _timer;

        public static bool IsRunning
        {
            get { return _timer != null && _timer.Enabled; }
        }

        private static void EnsureTimer()
        {
            if (_timer == null)
            {
                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 15; // ~66 Hz smooth micro-animations
                _timer.Tick += Tick;
            }
            if (!_timer.Enabled) _timer.Start();
        }

        public static void Run(object key, int durationMs, Action<float> onFrame, Action onDone)
        {
            Cancel(key);
            if (durationMs <= 0)
            {
                if (onFrame != null) onFrame(1f);
                if (onDone != null) onDone();
                return;
            }
            _entries.Add(new Entry
            {
                Key = key,
                Continuous = false,
                StartTicks = _sw.ElapsedMilliseconds,
                DurationMs = durationMs,
                OnFrame = onFrame,
                OnDone = onDone
            });
            EnsureTimer();
        }

        public static void RunContinuous(object key, Func<bool> step)
        {
            Cancel(key);
            _entries.Add(new Entry { Key = key, Continuous = true, Step = step });
            EnsureTimer();
        }

        public static void Cancel(object key)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_entries[i].Key, key)) _entries.RemoveAt(i);
            }
            if (_entries.Count == 0 && _timer != null && _timer.Enabled) _timer.Stop();
        }

        private static void Tick(object sender, EventArgs e)
        {
            long now = _sw.ElapsedMilliseconds;
            List<Entry> snapshot = new List<Entry>(_entries);
            for (int i = 0; i < snapshot.Count; i++)
            {
                Entry en = snapshot[i];
                if (!_entries.Contains(en)) continue;
                try
                {
                    if (en.Continuous)
                    {
                        bool keep = en.Step != null && en.Step();
                        if (!keep) _entries.Remove(en);
                    }
                    else
                    {
                        float raw = (float)((now - en.StartTicks) / en.DurationMs);
                        if (raw >= 1f)
                        {
                            _entries.Remove(en);
                            if (en.OnFrame != null) en.OnFrame(1f);
                            if (en.OnDone != null) en.OnDone();
                        }
                        else if (raw > 0f)
                        {
                            if (en.OnFrame != null) en.OnFrame(EaseOutCubic(raw));
                        }
                    }
                }
                catch
                {
                    _entries.Remove(en);
                }
            }
            if (_entries.Count == 0 && _timer != null && _timer.Enabled) _timer.Stop();
        }

        public static float EaseOutCubic(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        public static Color LerpColor(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            int A = (int)(a.A + (b.A - a.A) * t);
            int R = (int)(a.R + (b.R - a.R) * t);
            int G = (int)(a.G + (b.G - a.G) * t);
            int B = (int)(a.B + (b.B - a.B) * t);
            return Color.FromArgb(A, R, G, B);
        }
    }

    static class UiFonts
    {
        private static readonly string SansFamily = PickFamily(new string[] { "Microsoft YaHei UI", "Segoe UI", "Microsoft YaHei" }, "Microsoft YaHei");
        private static readonly string MonoFamily = PickFamily(new string[] { "Cascadia Mono", "Consolas" }, "Consolas");

        private static string PickFamily(string[] candidates, string fallback)
        {
            try
            {
                using (InstalledFontCollection ifc = new InstalledFontCollection())
                {
                    HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < ifc.Families.Length; i++) names.Add(ifc.Families[i].Name);
                    for (int i = 0; i < candidates.Length; i++) if (names.Contains(candidates[i])) return candidates[i];
                }
            }
            catch { }
            return fallback;
        }

        public static readonly Font Display   = new Font(SansFamily, 20f, FontStyle.Bold, GraphicsUnit.Pixel);
        public static readonly Font Title     = new Font(SansFamily, 16f, FontStyle.Bold, GraphicsUnit.Pixel);
        public static readonly Font Heading   = new Font(SansFamily, 14f, FontStyle.Bold, GraphicsUnit.Pixel);
        public static readonly Font Bold      = new Font(SansFamily, 13f, FontStyle.Bold, GraphicsUnit.Pixel);
        public static readonly Font Body      = new Font(SansFamily, 13f, FontStyle.Regular, GraphicsUnit.Pixel);
        public static readonly Font Input     = new Font(SansFamily, 13f, FontStyle.Regular, GraphicsUnit.Pixel);
        public static readonly Font SmallBold = new Font(SansFamily, 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        public static readonly Font Small     = new Font(SansFamily, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
        public static readonly Font Tiny      = new Font(SansFamily, 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        public static readonly Font TinyBold  = new Font(SansFamily, 11f, FontStyle.Bold, GraphicsUnit.Pixel);
        public static readonly Font Code      = new Font(MonoFamily, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
        public static readonly Font MonoSmall = new Font(MonoFamily, 11f, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    static class Gfx
    {
        public static Color ResolveParentBg(Control c, Color fallback)
        {
            Control p = c != null ? c.Parent : null;
            while (p != null)
            {
                RoundPanel rp = p as RoundPanel;
                if (rp != null && rp.FillColor.A == 255) return rp.FillColor;
                if (p.BackColor.A == 255 && p.BackColor != Color.Transparent) return p.BackColor;
                p = p.Parent;
            }
            return fallback;
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0.5f) { p.AddRectangle(r); return p; }
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void DrawTopSpecular(Graphics g, RectangleF r, float radius)
        {
            if (Palette.TopHighlight.A == 0 || r.Width < radius * 2f + 4f) return;
            using (Pen hp = new Pen(Palette.TopHighlight, 1f))
                g.DrawLine(hp, r.X + radius, r.Y + 1f, r.Right - radius, r.Y + 1f);
        }
    }

    static class UiText
    {
        private static readonly object _measureLock = new object();
        private static Bitmap _scratchBmp;
        private static Graphics _scratchG;

        public static StringFormat MakeFormat(StringAlignment hAlign, StringAlignment vAlign, bool ellipsis)
        {
            StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.LineLimit;
            sf.Alignment = hAlign;
            sf.LineAlignment = vAlign;
            sf.Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None;
            return sf;
        }

        public static void Draw(Graphics g, string text, Font f, RectangleF rect, Color color,
            StringAlignment hAlign, StringAlignment vAlign, bool ellipsis)
        {
            if (string.IsNullOrEmpty(text)) return;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (StringFormat sf = MakeFormat(hAlign, vAlign, ellipsis))
            using (SolidBrush b = new SolidBrush(color))
                g.DrawString(text, f ?? UiFonts.Small, b, rect, sf);
        }

        public static int MeasureWidth(Graphics g, string text, Font f)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (StringFormat sf = MakeFormat(StringAlignment.Near, StringAlignment.Near, false))
            {
                SizeF sz = g.MeasureString(text, f ?? UiFonts.Small, new PointF(0, 0), sf);
                return (int)Math.Ceiling(sz.Width) + 2;
            }
        }

        public static Size MeasureSize(string text, Font f)
        {
            if (string.IsNullOrEmpty(text)) return new Size(0, (int)Math.Ceiling((f ?? UiFonts.Small).GetHeight()));
            lock (_measureLock)
            {
                if (_scratchBmp == null)
                {
                    _scratchBmp = new Bitmap(4, 4);
                    _scratchG = Graphics.FromImage(_scratchBmp);
                    _scratchG.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                }
                using (StringFormat sf = MakeFormat(StringAlignment.Near, StringAlignment.Near, false))
                {
                    SizeF sz = _scratchG.MeasureString(text, f ?? UiFonts.Small, new PointF(0, 0), sf);
                    return new Size((int)Math.Ceiling(sz.Width) + 2, (int)Math.Ceiling(sz.Height) + 2);
                }
            }
        }
    }

    public enum UiIcon
    {
        None, Plus, Gear, Database, ChevronDown, ChevronRight, Check, Copy,
        Paperclip, Template, Sliders, Plug, Power, Close, ExternalLink, Dot,
        RingDot, BrandMark, Send, Stop, Bot, Folder, Message, FileTask,
        WinMin, WinMax, WinRestore, Server,
        Trash, Undo, Refresh, Globe, Terminal, Image,
        Shield, Sparkle, Sun, Moon, Monitor
    }

    static class UiIcons
    {
        public static void Draw(Graphics g, UiIcon icon, RectangleF r, Color color)
        {
            if (icon == UiIcon.None) return;
            SmoothingMode prevSm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = Math.Min(r.Width, r.Height);

            using (Pen pen = new Pen(color, Math.Max(1.15f, s * 0.09f)))
            using (SolidBrush br = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                switch (icon)
                {
                    case UiIcon.Plus:
                        {
                            float h = s * 0.34f;
                            g.DrawLine(pen, cx - h, cy, cx + h, cy);
                            g.DrawLine(pen, cx, cy - h, cx, cy + h);
                            break;
                        }
                    case UiIcon.Close:
                        {
                            float h = s * 0.30f;
                            g.DrawLine(pen, cx - h, cy - h, cx + h, cy + h);
                            g.DrawLine(pen, cx + h, cy - h, cx - h, cy + h);
                            break;
                        }
                    case UiIcon.WinMin:
                        {
                            float h = s * 0.38f;
                            g.DrawLine(pen, cx - h, cy, cx + h, cy);
                            break;
                        }
                    case UiIcon.WinMax:
                        {
                            float sd = s * 0.68f;
                            using (GraphicsPath p = Gfx.RoundRect(new RectangleF(cx - sd / 2f, cy - sd / 2f, sd, sd), 1.5f))
                                g.DrawPath(pen, p);
                            break;
                        }
                    case UiIcon.WinRestore:
                        {
                            float sd = s * 0.56f;
                            RectangleF back = new RectangleF(cx - sd / 2f + 1.5f, cy - sd / 2f - 1.5f, sd, sd);
                            RectangleF front = new RectangleF(cx - sd / 2f - 1.5f, cy - sd / 2f + 1.5f, sd, sd);
                            using (GraphicsPath pb = Gfx.RoundRect(back, 1.2f))
                            using (GraphicsPath pf = Gfx.RoundRect(front, 1.2f))
                            {
                                g.DrawPath(pen, pb);
                                using (SolidBrush bg = new SolidBrush(Palette.ShellBg)) g.FillPath(bg, pf);
                                g.DrawPath(pen, pf);
                            }
                            break;
                        }
                    case UiIcon.Check:
                        {
                            PointF[] pts = new PointF[]
                            {
                                new PointF(cx - s * 0.30f, cy + s * 0.02f),
                                new PointF(cx - s * 0.08f, cy + s * 0.24f),
                                new PointF(cx + s * 0.32f, cy - s * 0.22f)
                            };
                            g.DrawLines(pen, pts);
                            break;
                        }
                    case UiIcon.ChevronDown:
                        {
                            PointF[] pts = new PointF[]
                            {
                                new PointF(cx - s * 0.26f, cy - s * 0.12f),
                                new PointF(cx, cy + s * 0.15f),
                                new PointF(cx + s * 0.26f, cy - s * 0.12f)
                            };
                            g.DrawLines(pen, pts);
                            break;
                        }
                    case UiIcon.ChevronRight:
                        {
                            PointF[] pts = new PointF[]
                            {
                                new PointF(cx - s * 0.12f, cy - s * 0.26f),
                                new PointF(cx + s * 0.15f, cy),
                                new PointF(cx - s * 0.12f, cy + s * 0.26f)
                            };
                            g.DrawLines(pen, pts);
                            break;
                        }
                    case UiIcon.Dot:
                        {
                            float d = Math.Max(6f, s * 0.56f);
                            g.FillEllipse(br, cx - d / 2f, cy - d / 2f, d, d);
                            break;
                        }
                    case UiIcon.RingDot:
                        {
                            float d = Math.Max(6f, s * 0.58f);
                            g.DrawEllipse(pen, cx - d / 2f, cy - d / 2f, d, d);
                            break;
                        }
                    case UiIcon.Database:
                        {
                            float w = s * 0.72f, eh = s * 0.24f;
                            float left = cx - w / 2f, top = cy - s * 0.36f, bot = cy + s * 0.24f;
                            using (Pen thin = new Pen(color, Math.Max(1.1f, s * 0.082f)))
                            {
                                g.DrawEllipse(thin, left, top, w, eh);
                                g.DrawLine(thin, left, top + eh / 2f, left, bot + eh / 2f);
                                g.DrawLine(thin, left + w, top + eh / 2f, left + w, bot + eh / 2f);
                                g.DrawArc(thin, left, cy - eh * 0.35f, w, eh, 0, 180);
                                g.DrawArc(thin, left, bot, w, eh, 0, 180);
                            }
                            break;
                        }
                    case UiIcon.Copy:
                        {
                            float bw = s * 0.48f, bh = s * 0.54f;
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                RectangleF back = new RectangleF(cx - s * 0.34f, cy - s * 0.36f, bw, bh);
                                RectangleF front = new RectangleF(cx - s * 0.14f, cy - s * 0.18f, bw, bh);
                                using (GraphicsPath pBack = Gfx.RoundRect(back, s * 0.1f))
                                using (GraphicsPath pFront = Gfx.RoundRect(front, s * 0.1f))
                                {
                                    g.DrawPath(thin, pBack);
                                    using (SolidBrush bg = new SolidBrush(Palette.CanvasBg)) g.FillPath(bg, pFront);
                                    g.DrawPath(thin, pFront);
                                }
                            }
                            break;
                        }
                    case UiIcon.Gear:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                float innerR = s * 0.16f, outerR = s * 0.31f, toothR = s * 0.41f;
                                g.DrawEllipse(thin, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                                g.DrawEllipse(thin, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                                for (int i = 0; i < 8; i++)
                                {
                                    double ang = i * Math.PI / 4.0;
                                    g.DrawLine(thin, cx + (float)Math.Cos(ang) * outerR, cy + (float)Math.Sin(ang) * outerR,
                                                     cx + (float)Math.Cos(ang) * toothR, cy + (float)Math.Sin(ang) * toothR);
                                }
                            }
                            break;
                        }
                    case UiIcon.Sliders:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.082f)))
                            {
                                float l = cx - s * 0.36f, rr = cx + s * 0.36f;
                                float y1 = cy - s * 0.22f, y2 = cy, y3 = cy + s * 0.22f;
                                g.DrawLine(thin, l, y1, rr, y1);
                                g.DrawLine(thin, l, y2, rr, y2);
                                g.DrawLine(thin, l, y3, rr, y3);
                                float kr = s * 0.095f;
                                using (SolidBrush bg = new SolidBrush(Palette.CanvasBg))
                                {
                                    float k1 = cx - s * 0.10f, k2 = cx + s * 0.14f, k3 = cx - s * 0.02f;
                                    g.FillEllipse(bg, k1 - kr, y1 - kr, kr * 2, kr * 2); g.DrawEllipse(thin, k1 - kr, y1 - kr, kr * 2, kr * 2);
                                    g.FillEllipse(bg, k2 - kr, y2 - kr, kr * 2, kr * 2); g.DrawEllipse(thin, k2 - kr, y2 - kr, kr * 2, kr * 2);
                                    g.FillEllipse(bg, k3 - kr, y3 - kr, kr * 2, kr * 2); g.DrawEllipse(thin, k3 - kr, y3 - kr, kr * 2, kr * 2);
                                }
                            }
                            break;
                        }
                    case UiIcon.Paperclip:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                float w = s * 0.34f, h = s * 0.68f, x = cx - w / 2f, y = cy - h / 2f;
                                g.DrawArc(thin, x, y, w, w, 180, 180);
                                g.DrawLine(thin, x, y + w / 2f, x, y + h - w * 0.35f);
                                g.DrawLine(thin, x + w, y + w / 2f, x + w, y + h - w * 0.6f);
                                g.DrawArc(thin, x, y + h - w * 0.7f, w, w * 0.7f, 0, 180);
                                g.DrawLine(thin, x + w * 0.32f, y + h - w * 0.35f, x + w * 0.32f, y + w * 0.45f);
                            }
                            break;
                        }
                    case UiIcon.Template:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.082f)))
                            {
                                RectangleF doc = new RectangleF(cx - s * 0.30f, cy - s * 0.36f, s * 0.60f, s * 0.72f);
                                using (GraphicsPath dp = Gfx.RoundRect(doc, s * 0.08f)) g.DrawPath(thin, dp);
                                float lx = doc.X + s * 0.13f, rx = doc.Right - s * 0.13f;
                                g.DrawLine(thin, lx, cy - s * 0.12f, rx, cy - s * 0.12f);
                                g.DrawLine(thin, lx, cy + s * 0.05f, rx, cy + s * 0.05f);
                                g.DrawLine(thin, lx, cy + s * 0.22f, lx + s * 0.22f, cy + s * 0.22f);
                            }
                            break;
                        }
                    case UiIcon.Plug:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                float x1 = cx - s * 0.12f, x2 = cx + s * 0.12f;
                                g.DrawLine(thin, x1, cy - s * 0.34f, x1, cy - s * 0.12f);
                                g.DrawLine(thin, x2, cy - s * 0.34f, x2, cy - s * 0.12f);
                                RectangleF body = new RectangleF(cx - s * 0.26f, cy - s * 0.12f, s * 0.52f, s * 0.28f);
                                using (GraphicsPath bp = Gfx.RoundRect(body, s * 0.08f)) g.DrawPath(thin, bp);
                                g.DrawLine(thin, cx, cy + s * 0.16f, cx, cy + s * 0.36f);
                            }
                            break;
                        }
                    case UiIcon.Power:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.2f, s * 0.09f)))
                            {
                                float rad = s * 0.30f;
                                g.DrawArc(thin, cx - rad, cy - rad + s * 0.03f, rad * 2f, rad * 2f, -52f, 284f);
                                g.DrawLine(thin, cx, cy - s * 0.36f, cx, cy - s * 0.02f);
                            }
                            break;
                        }
                    case UiIcon.ExternalLink:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                g.DrawLine(thin, cx - s * 0.22f, cy + s * 0.22f, cx + s * 0.26f, cy - s * 0.26f);
                                g.DrawLine(thin, cx - s * 0.02f, cy - s * 0.26f, cx + s * 0.26f, cy - s * 0.26f);
                                g.DrawLine(thin, cx + s * 0.26f, cy - s * 0.26f, cx + s * 0.26f, cy + s * 0.02f);
                            }
                            break;
                        }
                    case UiIcon.Send:
                        {
                            float h = s * 0.28f;
                            g.DrawLine(pen, cx, cy + h, cx, cy - h);
                            PointF[] head = new PointF[]
                            {
                                new PointF(cx - s * 0.22f, cy - s * 0.06f),
                                new PointF(cx, cy - h),
                                new PointF(cx + s * 0.22f, cy - s * 0.06f)
                            };
                            g.DrawLines(pen, head);
                            break;
                        }
                    case UiIcon.Stop:
                        {
                            float sd = s * 0.44f;
                            using (GraphicsPath sp = Gfx.RoundRect(new RectangleF(cx - sd / 2f, cy - sd / 2f, sd, sd), s * 0.09f))
                                g.FillPath(br, sp);
                            break;
                        }
                    case UiIcon.BrandMark:
                        {
                            RectangleF tile = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                            using (GraphicsPath tp = Gfx.RoundRect(tile, Math.Max(4f, s * 0.26f)))
                            using (SolidBrush tb = new SolidBrush(Palette.Primary))
                                g.FillPath(tb, tp);
                            float qd = s * 0.44f;
                            using (Pen qp = new Pen(Palette.OnPrimary, Math.Max(1.5f, s * 0.11f)))
                            {
                                qp.StartCap = LineCap.Round;
                                qp.EndCap = LineCap.Round;
                                g.DrawEllipse(qp, cx - qd / 2f, cy - qd / 2f - s * 0.01f, qd, qd);
                                g.DrawLine(qp, cx + s * 0.06f, cy + s * 0.06f, cx + s * 0.24f, cy + s * 0.24f);
                            }
                            break;
                        }
                    case UiIcon.Bot:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                RectangleF head = new RectangleF(cx - s * 0.34f, cy - s * 0.20f, s * 0.68f, s * 0.50f);
                                using (GraphicsPath hp = Gfx.RoundRect(head, s * 0.14f)) g.DrawPath(thin, hp);
                                g.DrawLine(thin, cx, cy - s * 0.36f, cx, cy - s * 0.20f);
                                float er = Math.Max(1.1f, s * 0.07f);
                                g.FillEllipse(br, cx - s * 0.14f - er, cy + s * 0.04f - er, er * 2f, er * 2f);
                                g.FillEllipse(br, cx + s * 0.14f - er, cy + s * 0.04f - er, er * 2f, er * 2f);
                            }
                            break;
                        }
                    case UiIcon.Folder:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                float l = cx - s * 0.38f, rr = cx + s * 0.38f;
                                float t = cy - s * 0.28f, b = cy + s * 0.30f;
                                GraphicsPath fp = new GraphicsPath();
                                fp.AddLine(l, t + s * 0.10f, l + s * 0.06f, t);
                                fp.AddLine(l + s * 0.06f, t, l + s * 0.30f, t);
                                fp.AddLine(l + s * 0.30f, t, l + s * 0.38f, t + s * 0.12f);
                                fp.AddLine(l + s * 0.38f, t + s * 0.12f, rr - s * 0.06f, t + s * 0.12f);
                                fp.AddLine(rr - s * 0.06f, t + s * 0.12f, rr, t + s * 0.20f);
                                fp.AddLine(rr, t + s * 0.20f, rr, b - s * 0.06f);
                                fp.AddLine(rr, b - s * 0.06f, rr - s * 0.06f, b);
                                fp.AddLine(rr - s * 0.06f, b, l + s * 0.06f, b);
                                fp.AddLine(l + s * 0.06f, b, l, b - s * 0.06f);
                                fp.CloseFigure();
                                using (fp) g.DrawPath(thin, fp);
                            }
                            break;
                        }
                    case UiIcon.Message:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.082f)))
                            {
                                RectangleF box = new RectangleF(cx - s * 0.34f, cy - s * 0.30f, s * 0.68f, s * 0.48f);
                                using (GraphicsPath bp = Gfx.RoundRect(box, s * 0.12f)) g.DrawPath(thin, bp);
                                g.DrawLine(thin, cx - s * 0.14f, box.Bottom, cx - s * 0.22f, cy + s * 0.32f);
                                g.DrawLine(thin, cx - s * 0.22f, cy + s * 0.32f, cx + s * 0.04f, box.Bottom);
                            }
                            break;
                        }
                    case UiIcon.FileTask:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.1f, s * 0.082f)))
                            {
                                RectangleF doc = new RectangleF(cx - s * 0.28f, cy - s * 0.35f, s * 0.56f, s * 0.70f);
                                using (GraphicsPath dp = Gfx.RoundRect(doc, s * 0.08f)) g.DrawPath(thin, dp);
                                float lx = doc.X + s * 0.12f, rx = doc.Right - s * 0.12f;
                                g.DrawLine(thin, lx, cy - s * 0.10f, rx, cy - s * 0.10f);
                                g.DrawLine(thin, lx, cy + s * 0.09f, lx + s * 0.20f, cy + s * 0.09f);
                            }
                            break;
                        }
                    case UiIcon.Server:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.1f, s * 0.085f)))
                            {
                                RectangleF r1 = new RectangleF(cx - s * 0.36f, cy - s * 0.34f, s * 0.72f, s * 0.28f);
                                RectangleF r2 = new RectangleF(cx - s * 0.36f, cy + s * 0.06f, s * 0.72f, s * 0.28f);
                                using (GraphicsPath p1 = Gfx.RoundRect(r1, s * 0.07f)) g.DrawPath(thin, p1);
                                using (GraphicsPath p2 = Gfx.RoundRect(r2, s * 0.07f)) g.DrawPath(thin, p2);
                                float dot = Math.Max(1.4f, s * 0.10f);
                                g.FillEllipse(br, r1.X + s * 0.10f, r1.Y + (r1.Height - dot) / 2f, dot, dot);
                                g.FillEllipse(br, r2.X + s * 0.10f, r2.Y + (r2.Height - dot) / 2f, dot, dot);
                            }
                            break;
                        }
                    case UiIcon.Trash:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.1f, s * 0.085f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round;
                                g.DrawLine(thin, cx - s * 0.32f, cy - s * 0.22f, cx + s * 0.32f, cy - s * 0.22f);
                                g.DrawLine(thin, cx - s * 0.12f, cy - s * 0.34f, cx + s * 0.12f, cy - s * 0.34f);
                                RectangleF bin = new RectangleF(cx - s * 0.24f, cy - s * 0.20f, s * 0.48f, s * 0.54f);
                                using (GraphicsPath bp = Gfx.RoundRect(bin, s * 0.07f)) g.DrawPath(thin, bp);
                                g.DrawLine(thin, cx - s * 0.08f, cy - s * 0.06f, cx - s * 0.08f, cy + s * 0.20f);
                                g.DrawLine(thin, cx + s * 0.08f, cy - s * 0.06f, cx + s * 0.08f, cy + s * 0.20f);
                            }
                            break;
                        }
                    case UiIcon.Undo:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.088f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round; thin.LineJoin = LineJoin.Round;
                                g.DrawLine(thin, cx - s * 0.34f, cy - s * 0.08f, cx - s * 0.14f, cy - s * 0.28f);
                                g.DrawLine(thin, cx - s * 0.34f, cy - s * 0.08f, cx - s * 0.14f, cy + s * 0.12f);
                                g.DrawLine(thin, cx - s * 0.32f, cy - s * 0.08f, cx + s * 0.14f, cy - s * 0.08f);
                                g.DrawArc(thin, cx - s * 0.04f, cy - s * 0.08f, s * 0.38f, s * 0.38f, -90, 180);
                                g.DrawLine(thin, cx - s * 0.04f, cy + s * 0.30f, cx + s * 0.15f, cy + s * 0.30f);
                            }
                            break;
                        }
                    case UiIcon.Refresh:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.088f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round;
                                float d = s * 0.64f;
                                g.DrawArc(thin, cx - d / 2f, cy - d / 2f, d, d, -55, 290);
                                g.DrawLine(thin, cx + s * 0.14f, cy - s * 0.34f, cx + s * 0.32f, cy - s * 0.22f);
                                g.DrawLine(thin, cx + s * 0.32f, cy - s * 0.22f, cx + s * 0.16f, cy - s * 0.10f);
                            }
                            break;
                        }
                    case UiIcon.Globe:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.1f, s * 0.082f)))
                            {
                                float d = s * 0.68f;
                                g.DrawEllipse(thin, cx - d / 2f, cy - d / 2f, d, d);
                                g.DrawEllipse(thin, cx - d * 0.24f, cy - d / 2f, d * 0.48f, d);
                                g.DrawLine(thin, cx - d / 2f, cy, cx + d / 2f, cy);
                            }
                            break;
                        }
                    case UiIcon.Terminal:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round; thin.LineJoin = LineJoin.Round;
                                RectangleF box = new RectangleF(cx - s * 0.36f, cy - s * 0.28f, s * 0.72f, s * 0.56f);
                                using (GraphicsPath bp = Gfx.RoundRect(box, s * 0.10f)) g.DrawPath(thin, bp);
                                g.DrawLine(thin, cx - s * 0.20f, cy - s * 0.08f, cx - s * 0.06f, cy + s * 0.02f);
                                g.DrawLine(thin, cx - s * 0.06f, cy + s * 0.02f, cx - s * 0.20f, cy + s * 0.12f);
                                g.DrawLine(thin, cx + s * 0.02f, cy + s * 0.12f, cx + s * 0.20f, cy + s * 0.12f);
                            }
                            break;
                        }
                    case UiIcon.Image:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.1f, s * 0.082f)))
                            {
                                RectangleF box = new RectangleF(cx - s * 0.34f, cy - s * 0.28f, s * 0.68f, s * 0.56f);
                                using (GraphicsPath bp = Gfx.RoundRect(box, s * 0.09f)) g.DrawPath(thin, bp);
                                g.FillEllipse(br, cx - s * 0.18f, cy - s * 0.16f, s * 0.11f, s * 0.11f);
                                g.DrawLine(thin, box.X + s * 0.08f, box.Bottom - s * 0.08f, cx - s * 0.04f, cy + s * 0.02f);
                                g.DrawLine(thin, cx - s * 0.04f, cy + s * 0.02f, cx + s * 0.08f, cy + s * 0.12f);
                                g.DrawLine(thin, cx + s * 0.08f, cy + s * 0.12f, cx + s * 0.18f, cy - s * 0.02f);
                                g.DrawLine(thin, cx + s * 0.18f, cy - s * 0.02f, box.Right - s * 0.06f, box.Bottom - s * 0.08f);
                            }
                            break;
                        }
                    case UiIcon.Shield:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round; thin.LineJoin = LineJoin.Round;
                                PointF[] pts = new PointF[]
                                {
                                    new PointF(cx, cy - s * 0.36f),
                                    new PointF(cx + s * 0.30f, cy - s * 0.22f),
                                    new PointF(cx + s * 0.28f, cy + s * 0.06f),
                                    new PointF(cx, cy + s * 0.38f),
                                    new PointF(cx - s * 0.28f, cy + s * 0.06f),
                                    new PointF(cx - s * 0.30f, cy - s * 0.22f)
                                };
                                g.DrawPolygon(thin, pts);
                            }
                            break;
                        }
                    case UiIcon.Sparkle:
                        {
                            using (GraphicsPath sp = new GraphicsPath())
                            {
                                float big = s * 0.38f;
                                float mid = s * 0.11f;
                                sp.AddLine(cx, cy - big, cx + mid, cy - mid);
                                sp.AddLine(cx + mid, cy - mid, cx + big, cy);
                                sp.AddLine(cx + big, cy, cx + mid, cy + mid);
                                sp.AddLine(cx + mid, cy + mid, cx, cy + big);
                                sp.AddLine(cx, cy + big, cx - mid, cy + mid);
                                sp.AddLine(cx - mid, cy + mid, cx - big, cy);
                                sp.AddLine(cx - big, cy, cx - mid, cy - mid);
                                sp.CloseFigure();
                                g.FillPath(br, sp);
                            }
                            break;
                        }
                    case UiIcon.Sun:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round;
                                float cr = s * 0.18f;
                                g.DrawEllipse(thin, cx - cr, cy - cr, cr * 2f, cr * 2f);
                                float r1 = s * 0.29f, r2 = s * 0.39f;
                                for (int i = 0; i < 8; i++)
                                {
                                    double ang = i * Math.PI / 4.0;
                                    g.DrawLine(thin, cx + (float)Math.Cos(ang) * r1, cy + (float)Math.Sin(ang) * r1,
                                                     cx + (float)Math.Cos(ang) * r2, cy + (float)Math.Sin(ang) * r2);
                                }
                            }
                            break;
                        }
                    case UiIcon.Moon:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.088f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round;
                                float d = s * 0.64f;
                                g.DrawArc(thin, cx - d / 2f, cy - d / 2f, d, d, 35, 225);
                                g.DrawArc(thin, cx - d * 0.14f, cy - d * 0.44f, d * 0.62f, d * 0.62f, 95, 130);
                            }
                            break;
                        }
                    case UiIcon.Monitor:
                        {
                            using (Pen thin = new Pen(color, Math.Max(1.15f, s * 0.085f)))
                            {
                                thin.StartCap = LineCap.Round; thin.EndCap = LineCap.Round;
                                RectangleF scr = new RectangleF(cx - s * 0.36f, cy - s * 0.30f, s * 0.72f, s * 0.46f);
                                using (GraphicsPath sp = Gfx.RoundRect(scr, s * 0.08f)) g.DrawPath(thin, sp);
                                g.DrawLine(thin, cx, scr.Bottom, cx, cy + s * 0.32f);
                                g.DrawLine(thin, cx - s * 0.18f, cy + s * 0.32f, cx + s * 0.18f, cy + s * 0.32f);
                            }
                            break;
                        }
                }
            }
            g.SmoothingMode = prevSm;
        }
    }

    class BrandAvatarBox : Control
    {
        private static Image _markImg;
        private static bool _markLoaded;

        private static Image LoadEmbeddedMark()
        {
            if (_markLoaded) return _markImg;
            _markLoaded = true;
            try
            {
                System.IO.Stream s = typeof(BrandAvatarBox).Assembly.GetManifestResourceStream("LoomC.mark.png");
                if (s != null)
                {
                    using (s)
                    using (Image tmp = Image.FromStream(s))
                        _markImg = new Bitmap(tmp);
                }
            }
            catch { _markImg = null; }
            return _markImg;
        }

        public BrandAvatarBox()
        {
            Size = new Size(22, 22);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Gfx.ResolveParentBg(this, Palette.ShellBg));
            Image img = LoadEmbeddedMark();
            if (img != null)
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(img, new RectangleF(0f, 0f, Width, Height));
            }
            else
            {
                UiIcons.Draw(g, UiIcon.BrandMark, new RectangleF(0, 0, Width, Height), Palette.Primary);
            }
        }
    }

    // Single-HWND razor-sharp full-capsule badge (zero child Label overpaint!)
    class CapsuleBadge : Control
    {
        private string _text = "";
        private Color _fillColor = Palette.Surface;
        private Color _textColor = Palette.InkBody;

        public override string Text { get { return _text; } set { if (_text != value) { _text = value ?? ""; Invalidate(); } } }
        public Color FillColor { get { return _fillColor; } set { if (_fillColor != value) { _fillColor = value; Invalidate(); } } }
        public Color TextColor { get { return _textColor; } set { if (_textColor != value) { _textColor = value; Invalidate(); } } }

        public CapsuleBadge()
        {
            Font = UiFonts.TinyBold;
            Size = new Size(64, 20);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public void FitWidth(int minW, int padX)
        {
            int tw = UiText.MeasureSize(_text, Font).Width;
            Width = Math.Max(minW, tw + padX * 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = Gfx.RoundRect(r, r.Height / 2f))
            using (SolidBrush b = new SolidBrush(_fillColor))
                g.FillPath(b, p);
            UiText.Draw(g, _text, Font, new RectangleF(0f, 0f, Width, Height), _textColor,
                StringAlignment.Center, StringAlignment.Center, false);
        }
    }

    class CleanLabel : Control
    {
        private string _text = "";
        private UiIcon _leftIcon = UiIcon.None;
        private Color _iconColor = Palette.Muted;
        private int _iconSize = 12;
        private int _iconGap = 6;
        private StringAlignment _hAlign = StringAlignment.Near;
        private StringAlignment _vAlign = StringAlignment.Center;
        private bool _ellipsis = true;

        public override string Text { get { return _text; } set { if (_text != value) { _text = value ?? ""; Invalidate(); } } }
        public UiIcon LeftIcon { get { return _leftIcon; } set { if (_leftIcon != value) { _leftIcon = value; Invalidate(); } } }
        public Color IconColor { get { return _iconColor; } set { if (_iconColor != value) { _iconColor = value; Invalidate(); } } }
        public int IconSize { get { return _iconSize; } set { if (_iconSize != value) { _iconSize = value; Invalidate(); } } }
        public int IconGap { get { return _iconGap; } set { if (_iconGap != value) { _iconGap = value; Invalidate(); } } }
        public StringAlignment HAlign { get { return _hAlign; } set { if (_hAlign != value) { _hAlign = value; Invalidate(); } } }
        public StringAlignment VAlign { get { return _vAlign; } set { if (_vAlign != value) { _vAlign = value; Invalidate(); } } }
        public bool Ellipsis { get { return _ellipsis; } set { if (_ellipsis != value) { _ellipsis = value; Invalidate(); } } }

        public CleanLabel()
        {
            Font = UiFonts.Small;
            ForeColor = Palette.Ink;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color bg = BackColor.A == 255 && BackColor != Color.Transparent
                ? BackColor : Gfx.ResolveParentBg(this, Palette.CanvasBg);
            g.Clear(bg);

            float tx = Padding.Left;
            if (_leftIcon != UiIcon.None)
            {
                float iy = (Height - _iconSize) / 2f;
                UiIcons.Draw(g, _leftIcon, new RectangleF(tx, iy, _iconSize, _iconSize), _iconColor);
                tx += _iconSize + _iconGap;
            }
            RectangleF tr = new RectangleF(tx, Padding.Top, Math.Max(4, Width - tx - Padding.Right), Math.Max(4, Height - Padding.Top - Padding.Bottom));
            UiText.Draw(g, _text, Font, tr, ForeColor, _hAlign, _vAlign, _ellipsis);
        }
    }

    class RoundPanel : Panel
    {
        public int Radius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }
        public float BorderWidth { get; set; }
        public bool TopHighlight { get; set; }

        public RoundPanel()
        {
            Radius = 10;
            FillColor = Palette.CardBg;
            BorderColor = Palette.Border;
            BorderWidth = 1f;
            TopHighlight = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.ShellBg));
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Gfx.RoundRect(r, Radius))
            {
                if (FillColor.A > 0)
                {
                    using (SolidBrush b = new SolidBrush(FillColor)) g.FillPath(b, path);
                }
                if (TopHighlight) Gfx.DrawTopSpecular(g, r, Radius);
                if (BorderColor.A > 0 && BorderWidth > 0f)
                {
                    using (Pen pen = new Pen(BorderColor, BorderWidth)) g.DrawPath(pen, path);
                }
            }
            base.OnPaint(e);
        }
    }

    // Flat animated button with smooth hover crossfade
    class PillButton : Control
    {
        public int Radius { get; set; }
        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color PressColor { get; set; }
        public Color BorderColor { get; set; }
        public Color TextColor { get; set; }
        public Color HoverIconColor { get; set; }
        public StringAlignment HAlign { get; set; }
        public UiIcon LeftIcon { get; set; }
        public UiIcon RightIcon { get; set; }
        public int IconSize { get; set; }
        public Color IconColor { get; set; }
        public int PaddingX { get; set; }
        public int IconGap { get; set; }
        public string RightHint { get; set; }
        public Color IndicatorDotColor { get; set; }
        public bool TopHighlight { get; set; }
        private bool _hover, _press;
        private float _hoverT = 0f;

        public PillButton()
        {
            Radius = 9;
            FillColor = Palette.CardBg;
            HoverColor = Palette.SurfaceHover;
            PressColor = Palette.SurfaceActive;
            BorderColor = Palette.Border;
            TextColor = Palette.Ink;
            HoverIconColor = Color.Empty;
            HAlign = StringAlignment.Center;
            LeftIcon = UiIcon.None;
            RightIcon = UiIcon.None;
            IconSize = 14;
            IconColor = Color.Empty;
            PaddingX = 11;
            IconGap = 6;
            RightHint = "";
            IndicatorDotColor = Color.Empty;
            TopHighlight = false;
            Cursor = Cursors.Hand;
            Font = UiFonts.Small;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // 由 OnMouseUp 自己按“按下并在按钮内抬起”触发 Click；
            // 关闭基类的 StandardClick，否则基类 WmMouseUp 还会再触发一次，导致一次点击执行两遍。
            SetStyle(ControlStyles.StandardClick, false);
        }

        public override string Text { get { return base.Text; } set { if (base.Text != value) { base.Text = value; Invalidate(); } } }

        private void AnimateHover(float target)
        {
            float start = _hoverT;
            if (!IsHandleCreated) { _hoverT = target; Invalidate(); return; }
            AnimClock.Run(this, 110, delegate(float t) { _hoverT = start + (target - start) * t; Invalidate(); }, null);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _press = false; AnimateHover(0f); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Enabled) { _press = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool wasPress = _press;
            _press = false;
            Invalidate();
            base.OnMouseUp(e);
            if (wasPress && Enabled && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location))
                OnClick(EventArgs.Empty);
        }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Gfx.ResolveParentBg(this, Palette.CanvasBg);
            g.Clear(parentBg);

            Color restFill = FillColor.A == 0 ? parentBg : FillColor;
            Color fill = !Enabled ? Palette.Surface
                       : (_press ? PressColor : AnimClock.LerpColor(restFill, HoverColor, _hoverT));
            Color tc = !Enabled ? Palette.Subtle : TextColor;
            Color baseIc = IconColor.IsEmpty ? tc : IconColor;
            Color ic = !Enabled ? Palette.Subtle : ((_hover && !HoverIconColor.IsEmpty) ? HoverIconColor : baseIc);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Gfx.RoundRect(r, Radius))
            {
                if (fill != parentBg || Radius > 0)
                {
                    using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                }
                if (TopHighlight) Gfx.DrawTopSpecular(g, r, Radius);
                if (BorderColor.A > 0)
                {
                    using (Pen pen = new Pen(BorderColor, 1f)) g.DrawPath(pen, path);
                }
            }

            bool hasText = !string.IsNullOrEmpty(Text);
            float iy = (Height - IconSize) / 2f;

            if (!hasText && LeftIcon != UiIcon.None)
            {
                UiIcons.Draw(g, LeftIcon, new RectangleF((Width - IconSize) / 2f, iy, IconSize, IconSize), ic);
                return;
            }

            if (HAlign == StringAlignment.Center && LeftIcon != UiIcon.None && RightIcon == UiIcon.None && string.IsNullOrEmpty(RightHint) && IndicatorDotColor.IsEmpty && hasText)
            {
                int tw = UiText.MeasureWidth(g, Text, Font);
                float totalW = IconSize + IconGap + tw;
                float sx = Math.Max(PaddingX, (Width - totalW) / 2f);
                UiIcons.Draw(g, LeftIcon, new RectangleF(sx, iy, IconSize, IconSize), ic);
                UiText.Draw(g, Text, Font, new RectangleF(sx + IconSize + IconGap, 0, Math.Max(8, Width - (sx + IconSize + IconGap) - PaddingX), Height),
                    tc, StringAlignment.Near, StringAlignment.Center, true);
                return;
            }

            float leftX = PaddingX;
            float rightX = Width - PaddingX;
            if (LeftIcon != UiIcon.None)
            {
                UiIcons.Draw(g, LeftIcon, new RectangleF(leftX, iy, IconSize, IconSize), ic);
                leftX += IconSize + IconGap;
            }
            if (!IndicatorDotColor.IsEmpty)
            {
                float dotD = 5.5f;
                using (SolidBrush db = new SolidBrush(IndicatorDotColor))
                    g.FillEllipse(db, rightX - dotD, (Height - dotD) / 2f, dotD, dotD);
                rightX -= dotD + 5f;
            }
            if (RightIcon != UiIcon.None)
            {
                int rsz = Math.Min(IconSize, 11);
                UiIcons.Draw(g, RightIcon, new RectangleF(rightX - rsz, (Height - rsz) / 2f, rsz, rsz), Palette.Muted);
                rightX -= rsz + 4f;
            }
            if (!string.IsNullOrEmpty(RightHint))
            {
                int hw = UiText.MeasureWidth(g, RightHint, UiFonts.MonoSmall);
                UiText.Draw(g, RightHint, UiFonts.MonoSmall, new RectangleF(rightX - hw, 0, hw, Height),
                    Palette.Subtle, StringAlignment.Far, StringAlignment.Center, false);
                rightX -= hw + 6f;
            }
            if (hasText)
            {
                UiText.Draw(g, Text, Font, new RectangleF(leftX, 0, Math.Max(8, rightX - leftX), Height),
                    tc, HAlign, StringAlignment.Center, true);
            }
        }
    }

    class IconButton : PillButton
    {
        public IconButton(UiIcon icon, int size)
        {
            LeftIcon = icon;
            IconSize = Math.Max(12, size - 14);
            Size = new Size(size, size);
            Radius = 8;
            PaddingX = 0;
            FillColor = Color.Transparent;
            HoverColor = Palette.Surface;
            PressColor = Palette.SurfaceHover;
            BorderColor = Color.Transparent;
            TextColor = Palette.Muted;
            IconColor = Palette.Muted;
        }
    }

    // Silky animated PillSwitch (EaseOutCubic knob slide + track color crossfade)
    class PillSwitch : Control
    {
        private bool _checked;
        private float _slideT;
        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    float target = _checked ? 1f : 0f;
                    if (IsHandleCreated)
                    {
                        float start = _slideT;
                        AnimClock.Run(this, 160, delegate(float t) { _slideT = start + (target - start) * t; Invalidate(); }, null);
                    }
                    else
                    {
                        _slideT = target;
                        Invalidate();
                    }
                    OnCheckedChanged();
                }
            }
        }
        public string LabelText { get; set; }
        public event EventHandler CheckedChanged;

        public PillSwitch()
        {
            LabelText = "";
            Cursor = Cursors.Hand;
            Font = UiFonts.Small;
            Size = new Size(36, 22);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected void OnCheckedChanged() { EventHandler h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));

            int trackW = 34, trackH = 18;
            int ty = (Height - trackH) / 2;
            RectangleF tr = new RectangleF(1f, ty, trackW, trackH);
            Color trackColor = AnimClock.LerpColor(Palette.BorderStrong, Palette.Primary, _slideT);
            using (GraphicsPath tp = Gfx.RoundRect(tr, trackH / 2f))
            using (SolidBrush tb = new SolidBrush(trackColor))
                g.FillPath(tb, tp);

            float knobD = 14f;
            float kx = 3f + (trackW - knobD - 4f) * _slideT;
            using (SolidBrush kb = new SolidBrush(_checked ? Palette.OnPrimary : Color.White))
                g.FillEllipse(kb, kx, ty + 2f, knobD, knobD);

            if (!string.IsNullOrEmpty(LabelText))
            {
                RectangleF lr = new RectangleF(trackW + 8, 0, Math.Max(8, Width - trackW - 8), Height);
                UiText.Draw(g, LabelText, Font, lr, _checked ? Palette.Ink : Palette.Muted,
                    StringAlignment.Near, StringAlignment.Center, true);
            }
        }
    }

    class ModernCheckBox : Control
    {
        private bool _checked;
        private float _hoverT = 0f;
        public bool Checked { get { return _checked; } set { if (_checked != value) { _checked = value; Invalidate(); OnCheckedChanged(); } } }
        public event EventHandler CheckedChanged;

        public ModernCheckBox()
        {
            Cursor = Cursors.Hand;
            Font = UiFonts.SmallBold;
            ForeColor = Palette.Ink;
            Size = new Size(180, 22);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        private void AnimateHover(float target)
        {
            float start = _hoverT;
            if (!IsHandleCreated) { _hoverT = target; Invalidate(); return; }
            AnimClock.Run(this, 100, delegate(float t) { _hoverT = start + (target - start) * t; Invalidate(); }, null);
        }

        protected void OnCheckedChanged() { EventHandler h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        protected override void OnMouseEnter(EventArgs e) { AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { AnimateHover(0f); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));

            float boxSz = 16f, by = (Height - boxSz) / 2f;
            RectangleF box = new RectangleF(0.5f, by, boxSz, boxSz);
            using (GraphicsPath bp = Gfx.RoundRect(box, 5f))
            {
                if (_checked)
                {
                    Color fill = AnimClock.LerpColor(Palette.Primary, Palette.PrimaryHover, _hoverT);
                    using (SolidBrush fb = new SolidBrush(fill)) g.FillPath(fb, bp);
                    UiIcons.Draw(g, UiIcon.Check, new RectangleF(box.X + 2.5f, box.Y + 2.5f, box.Width - 5f, box.Height - 5f), Palette.OnPrimary);
                }
                else
                {
                    Color fill = AnimClock.LerpColor(Palette.CardBg, Palette.Surface, _hoverT);
                    Color bc = AnimClock.LerpColor(Palette.BorderStrong, Palette.Muted, _hoverT);
                    using (SolidBrush fb = new SolidBrush(fill)) g.FillPath(fb, bp);
                    using (Pen pen = new Pen(bc, 1.1f)) g.DrawPath(pen, bp);
                }
            }

            if (!string.IsNullOrEmpty(Text))
            {
                RectangleF tr = new RectangleF(boxSz + 8f, 0, Math.Max(8, Width - boxSz - 8f), Height);
                UiText.Draw(g, Text, Font, tr, ForeColor, StringAlignment.Near, StringAlignment.Center, true);
            }
        }
    }

    // Flat animated SegmentedControl (gliding white indicator pill on #E8E8EC track)
    class SegmentedControl : Control
    {
        private string _leftText = "对话";
        private string _rightText = "工单";
        private int _selectedIndex = 0;
        private float _slideT = 0f;
        private int _rightBadgeCount = 0;
        private int _hoverIndex = -1;

        public string LeftText { get { return _leftText; } set { _leftText = value ?? ""; Invalidate(); } }
        public string RightText { get { return _rightText; } set { _rightText = value ?? ""; Invalidate(); } }
        public int RightBadgeCount { get { return _rightBadgeCount; } set { if (_rightBadgeCount != value) { _rightBadgeCount = value; Invalidate(); } } }
        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                if (_selectedIndex != value)
                {
                    _selectedIndex = value;
                    float target = _selectedIndex == 0 ? 0f : 1f;
                    if (IsHandleCreated)
                    {
                        float start = _slideT;
                        AnimClock.Run(this, 170, delegate(float t) { _slideT = start + (target - start) * t; Invalidate(); }, null);
                    }
                    else
                    {
                        _slideT = target;
                        Invalidate();
                    }
                    OnSelectedIndexChanged();
                }
            }
        }
        public event EventHandler SelectedIndexChanged;

        public SegmentedControl()
        {
            Size = new Size(214, 30);
            Font = UiFonts.Small;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected void OnSelectedIndexChanged() { EventHandler h = SelectedIndexChanged; if (h != null) h(this, EventArgs.Empty); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = e.X < Width / 2 ? 0 : 1;
            if (_hoverIndex != idx) { _hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { _hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) SelectedIndex = e.X < Width / 2 ? 0 : 1;
            base.OnMouseDown(e);
        }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.ShellBg));

            RectangleF track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath tp = Gfx.RoundRect(track, 9f))
            {
                using (SolidBrush tb = new SolidBrush(Palette.IsDark ? Palette.TrayBg : Palette.ShellHover))
                    g.FillPath(tb, tp);
                if (Palette.IsDark)
                {
                    using (Pen tpen = new Pen(Palette.BorderSubtle, 1f))
                        g.DrawPath(tpen, tp);
                }
            }

            float pad = 2.5f;
            float segW = (Width - 1f - pad * 2f) / 2f;
            RectangleF pill = new RectangleF(pad + segW * _slideT, pad, segW, Height - 1f - pad * 2f);
            using (GraphicsPath pp = Gfx.RoundRect(pill, 7f))
            {
                using (SolidBrush pb = new SolidBrush(Palette.IsDark ? Palette.SurfaceHover : Palette.CardBg))
                    g.FillPath(pb, pp);
                Gfx.DrawTopSpecular(g, pill, 7f);
                using (Pen bp = new Pen(Palette.Border, 1f))
                    g.DrawPath(bp, pp);
            }

            RectangleF r0 = new RectangleF(pad, 0, segW, Height - 1f);
            RectangleF r1 = new RectangleF(pad + segW, 0, segW, Height - 1f);

            UiText.Draw(g, _leftText, _selectedIndex == 0 ? UiFonts.SmallBold : UiFonts.Small, r0,
                AnimClock.LerpColor(_hoverIndex == 0 ? Palette.InkBody : Palette.Muted, Palette.Ink, 1f - _slideT),
                StringAlignment.Center, StringAlignment.Center, false);

            string rightDisp = _rightBadgeCount > 0 ? (_rightText + " " + _rightBadgeCount) : _rightText;
            Color targetActive = _rightBadgeCount > 0 ? Palette.GreenText : Palette.Ink;
            Color targetRest = _rightBadgeCount > 0 ? Palette.GreenText : (_hoverIndex == 1 ? Palette.InkBody : Palette.Muted);
            UiText.Draw(g, rightDisp, _selectedIndex == 1 ? UiFonts.SmallBold : UiFonts.Small, r1,
                AnimClock.LerpColor(targetRest, targetActive, _slideT),
                StringAlignment.Center, StringAlignment.Center, false);
        }
    }

    class RoundedTextBox : Panel
    {
        public TextBox InnerBox { get; private set; }
        public int Radius { get; set; }
        private bool _focused;

        public override string Text { get { return InnerBox.Text; } set { InnerBox.Text = value ?? ""; } }

        public RoundedTextBox()
        {
            Radius = 9;
            Size = new Size(180, 30);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;

            InnerBox = new TextBox();
            InnerBox.BorderStyle = BorderStyle.None;
            InnerBox.Font = UiFonts.Small;
            InnerBox.BackColor = Palette.CardBg;
            InnerBox.ForeColor = Palette.Ink;
            InnerBox.GotFocus += delegate { _focused = true; Invalidate(); };
            InnerBox.LostFocus += delegate { _focused = false; Invalidate(); };
            Controls.Add(InnerBox);
            LayoutInner();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutInner(); }
        private void LayoutInner()
        {
            if (InnerBox == null) return;
            int ih = InnerBox.PreferredHeight;
            InnerBox.Location = new Point(10, Math.Max(4, (Height - ih) / 2));
            InnerBox.Width = Math.Max(20, Width - 20);
        }
        protected override void OnClick(EventArgs e) { base.OnClick(e); InnerBox.Focus(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = Gfx.RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(Palette.CardBg)) g.FillPath(b, p);
                using (Pen pen = new Pen(_focused ? Palette.BorderFocus : Palette.Border, _focused ? 1.15f : 1f))
                    g.DrawPath(pen, p);
            }
        }
    }

    // Ultra-slim flat animated progress bar
    class SlimProgress : Control
    {
        private double _targetRatio = 0.0;
        private double _displayRatio = 0.0;
        public Color BarColor { get; set; }
        public Color TrackColor { get; set; }

        public double Ratio
        {
            get { return _targetRatio; }
            set
            {
                double clamped = Math.Max(0.0, Math.Min(1.0, value));
                if (Math.Abs(_targetRatio - clamped) < 0.002) return;
                _targetRatio = clamped;
                if (IsHandleCreated)
                {
                    double start = _displayRatio;
                    AnimClock.Run(this, 240, delegate(float t) { _displayRatio = start + (clamped - start) * t; Invalidate(); }, null);
                }
                else
                {
                    _displayRatio = clamped;
                    Invalidate();
                }
            }
        }

        public SlimProgress()
        {
            BarColor = Palette.Primary;
            TrackColor = Color.Empty;
            Size = new Size(180, 4);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.ShellBg));
            float rad = Math.Max(1.5f, (Height - 0.5f) / 2f);
            RectangleF track = new RectangleF(0f, 0f, Width - 1f, Height - 0.5f);
            Color trk = TrackColor.IsEmpty ? (Palette.IsDark ? Palette.SurfaceHover : Palette.ShellActive) : TrackColor;
            using (GraphicsPath tp = Gfx.RoundRect(track, rad))
            {
                using (SolidBrush tb = new SolidBrush(trk)) g.FillPath(tb, tp);
                if (_displayRatio > 0.004)
                {
                    float fw = Math.Max((float)Height, (float)((Width - 1f) * _displayRatio));
                    if (fw > Width - 1f) fw = Width - 1f;
                    g.SetClip(tp);
                    using (SolidBrush fb = new SolidBrush(BarColor))
                    using (GraphicsPath fp = Gfx.RoundRect(new RectangleF(0f, 0f, fw, Height - 0.5f), rad))
                        g.FillPath(fb, fp);
                    g.ResetClip();
                }
            }
        }
    }

    // ---- Animated Flat Dropdown (fade-in rounded popup + native DWM shadow) ----
    class PopupMenuForm : Form
    {
        private string[] _items;
        private int _selectedIndex;
        private int _hoverIndex = -1;
        private const int RowHeight = 32;
        private const int PadY = 6;
        private const int PadX = 6;
        public event Action<int> ItemPicked;
        public event Action PopupDismissed;
        private bool _closing = false;
        private bool _dwmRounded = false;

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ClassStyle |= Native.CS_DROPSHADOW; return cp; }
        }

        private static bool IsSeparator(string s) { return s == "---"; }

        private int RowY(int index)
        {
            int y = PadY;
            for (int i = 0; i < index && i < _items.Length; i++) y += IsSeparator(_items[i]) ? 9 : RowHeight;
            return y;
        }

        private int HitIndex(int y)
        {
            int cur = PadY;
            for (int i = 0; i < _items.Length; i++)
            {
                int h = IsSeparator(_items[i]) ? 9 : RowHeight;
                if (y >= cur && y < cur + h) return IsSeparator(_items[i]) ? -1 : i;
                cur += h;
            }
            return -1;
        }

        public PopupMenuForm(string[] items, int selectedIndex, int minWidth)
        {
            _items = items ?? new string[0];
            _selectedIndex = selectedIndex;
            _hoverIndex = selectedIndex;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Palette.CardBg;
            TopMost = true;
            KeyPreview = true;
            Opacity = 0.0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            int w = minWidth;
            int totalH = PadY * 2;
            for (int i = 0; i < _items.Length; i++)
            {
                if (IsSeparator(_items[i])) { totalH += 9; continue; }
                totalH += RowHeight;
                int iw = UiText.MeasureSize(_items[i], UiFonts.Small).Width + 48;
                if (iw > w) w = iw;
            }
            ClientSize = new Size(w, Math.Max(RowHeight + PadY * 2, totalH));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _dwmRounded = Native.TryApplyRoundedWindow(Handle, false);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            AnimClock.Run(this, 105, delegate(float t) { if (!IsDisposed) Opacity = t; }, null);
        }

        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Dismiss(); }

        private void Dismiss()
        {
            if (_closing) return;
            _closing = true;
            AnimClock.Cancel(this);
            Action d = PopupDismissed;
            if (d != null) d();
            Close();
        }

        private int NextSelectable(int from, int dir)
        {
            if (_items.Length == 0) return -1;
            int idx = from;
            for (int step = 0; step < _items.Length; step++)
            {
                idx = (idx + dir + _items.Length) % _items.Length;
                if (!IsSeparator(_items[idx])) return idx;
            }
            return -1;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Dismiss(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down && _items.Length > 0) { _hoverIndex = NextSelectable(_hoverIndex < 0 ? _items.Length - 1 : _hoverIndex, 1); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Up && _items.Length > 0) { _hoverIndex = NextSelectable(_hoverIndex < 0 ? 0 : _hoverIndex, -1); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && _hoverIndex >= 0 && _hoverIndex < _items.Length && !IsSeparator(_items[_hoverIndex]))
            {
                Action<int> p = ItemPicked; int picked = _hoverIndex; Dismiss(); if (p != null) p(picked); e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitIndex(e.Y);
            if (_hoverIndex != idx) { _hoverIndex = idx; Invalidate(); }
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int idx = HitIndex(e.Y);
            if (idx >= 0 && idx < _items.Length)
            {
                Action<int> p = ItemPicked; Dismiss(); if (p != null) p(idx);
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.CardBg);
            using (GraphicsPath brd = Gfx.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), _dwmRounded ? 10f : 8f))
            using (Pen bp = new Pen(Palette.Border, 1f))
                g.DrawPath(bp, brd);

            int y = PadY;
            for (int i = 0; i < _items.Length; i++)
            {
                if (IsSeparator(_items[i]))
                {
                    using (Pen sp = new Pen(Palette.BorderSubtle, 1f))
                        g.DrawLine(sp, PadX + 6f, y + 4.5f, Width - PadX - 6f, y + 4.5f);
                    y += 9;
                    continue;
                }
                RectangleF row = new RectangleF(PadX, y, Width - PadX * 2, RowHeight);
                if (i == _hoverIndex)
                {
                    using (GraphicsPath hp = Gfx.RoundRect(row, 7f))
                    using (SolidBrush hb = new SolidBrush(Palette.SurfaceHover))
                        g.FillPath(hb, hp);
                }
                bool sel = (i == _selectedIndex);
                UiText.Draw(g, _items[i], sel ? UiFonts.SmallBold : UiFonts.Small,
                    new RectangleF(row.X + 10, row.Y, row.Width - 34, row.Height),
                    sel ? Palette.Ink : Palette.InkBody, StringAlignment.Near, StringAlignment.Center, true);
                if (sel) UiIcons.Draw(g, UiIcon.Check, new RectangleF(row.Right - 22, row.Y + (row.Height - 13) / 2f, 13, 13), Palette.Ink);
                y += RowHeight;
            }
        }
    }

    class ModernDropdown : Control
    {
        private List<string> _items = new List<string>();
        private int _selectedIndex = 0;
        private bool _hover = false;
        private float _hoverT = 0f;
        private bool _open = false;
        private PopupMenuForm _popup;
        private DateTime _lastClosedUtc = DateTime.MinValue;
        public int Radius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }
        public UiIcon LeftIcon { get; set; }
        public Color IconColor { get; set; }
        public Color TextColor { get; set; }
        public event EventHandler SelectedIndexChanged;

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                int nv = Math.Max(-1, Math.Min(_items.Count - 1, value));
                if (_selectedIndex != nv)
                {
                    _selectedIndex = nv; Invalidate();
                    EventHandler h = SelectedIndexChanged; if (h != null) h(this, EventArgs.Empty);
                }
            }
        }
        public string SelectedText { get { return (_selectedIndex >= 0 && _selectedIndex < _items.Count) ? _items[_selectedIndex] : ""; } }

        public ModernDropdown()
        {
            Radius = 8;
            FillColor = Palette.CardBg;
            BorderColor = Palette.Border;
            LeftIcon = UiIcon.None;
            IconColor = Color.Empty;
            TextColor = Color.Empty;
            Size = new Size(108, 28);
            Font = UiFonts.Small;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetItems(string[] items, int selectedIndex)
        {
            _items.Clear();
            if (items != null) _items.AddRange(items);
            _selectedIndex = Math.Max(0, Math.Min(_items.Count - 1, selectedIndex));
            Invalidate();
        }

        private void AnimateHover(float target)
        {
            float start = _hoverT;
            if (!IsHandleCreated) { _hoverT = target; Invalidate(); return; }
            AnimClock.Run(this, 100, delegate(float t) { _hoverT = start + (target - start) * t; Invalidate(); }, null);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; AnimateHover(_open ? 1f : 0f); base.OnMouseLeave(e); }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                AnimClock.Cancel(this);
                if (_popup != null && !_popup.IsDisposed) { try { _popup.Close(); } catch { } }
            }
            base.Dispose(disposing);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled || _items.Count == 0) return;
            if (_open) { if (_popup != null && !_popup.IsDisposed) _popup.Close(); return; }
            if ((DateTime.UtcNow - _lastClosedUtc).TotalMilliseconds < 220) return;
            OpenPopup();
        }

        public void OpenPopup()
        {
            if (_open || _items.Count == 0) return;
            _open = true; AnimateHover(1f);
            _popup = new PopupMenuForm(_items.ToArray(), _selectedIndex, Math.Max(Width, 118));
            Point scr = PointToScreen(new Point(0, Height + 4));
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            if (scr.X + _popup.Width > wa.Right - 6) scr.X = Math.Max(wa.Left + 6, PointToScreen(new Point(Width, 0)).X - _popup.Width);
            if (scr.Y + _popup.Height > wa.Bottom - 6) scr.Y = Math.Max(wa.Top + 6, PointToScreen(new Point(0, -_popup.Height - 4)).Y);
            _popup.Location = scr;
            _popup.ItemPicked += delegate(int idx) { SelectedIndex = idx; };
            _popup.PopupDismissed += delegate { _open = false; _popup = null; _lastClosedUtc = DateTime.UtcNow; if (!IsDisposed) AnimateHover(_hover ? 1f : 0f); };
            _popup.Show(FindForm());
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color parentBg = Gfx.ResolveParentBg(this, Palette.CanvasBg);
            Color restFill = FillColor.A == 0 ? parentBg : FillColor;
            Color fill = AnimClock.LerpColor(restFill, Palette.SurfaceHover, _hoverT);
            Color bc = _open ? Palette.BorderFocus : BorderColor;
            using (GraphicsPath path = Gfx.RoundRect(r, Radius))
            {
                if (fill != parentBg || Radius > 0)
                    using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                if (bc.A > 0) using (Pen p = new Pen(bc, 1f)) g.DrawPath(p, path);
            }

            float tx = 9f;
            if (LeftIcon != UiIcon.None)
            {
                Color ic = IconColor.IsEmpty ? Palette.Muted : IconColor;
                UiIcons.Draw(g, LeftIcon, new RectangleF(tx, (Height - 13f) / 2f, 13f, 13f), ic);
                tx += 18f;
            }
            Color tc = TextColor.IsEmpty ? Palette.InkBody : TextColor;
            UiText.Draw(g, SelectedText, Font, new RectangleF(tx, 0, Math.Max(8, Width - tx - 20f), Height),
                _hover || _open ? Palette.Ink : tc, StringAlignment.Near, StringAlignment.Center, true);
            UiIcons.Draw(g, UiIcon.ChevronDown, new RectangleF(Width - 17, (Height - 10) / 2f, 10, 10), Palette.Muted);
        }
    }

    // ---- DSH-Style Usage Pill & Fade-In Popover Card ----
    public class UsageRow
    {
        public string Label;
        public string Value;
        public UsageRow(string label, string value) { Label = label; Value = value; }
    }

    class UsagePopoverForm : Form
    {
        private string _title;
        private string _totalText;
        private List<UsageRow> _rows;
        private bool _closing = false;
        private bool _dwmRounded = false;
        public event Action PopoverDismissed;

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ClassStyle |= Native.CS_DROPSHADOW; return cp; }
        }

        public UsagePopoverForm(string title, string totalText, List<UsageRow> rows)
        {
            _title = title ?? "本轮用量";
            _totalText = totalText ?? "0 tok";
            _rows = rows ?? new List<UsageRow>();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Palette.CardBg;
            TopMost = true;
            KeyPreview = true;
            Opacity = 0.0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            ClientSize = new Size(296, 44 + 1 + 10 + (_rows.Count * 27) + 12);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); _dwmRounded = Native.TryApplyRoundedWindow(Handle, false); }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            AnimClock.Run(this, 115, delegate(float t) { if (!IsDisposed) Opacity = t; }, null);
        }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Dismiss(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { Dismiss(); e.Handled = true; } base.OnKeyDown(e); }

        private void Dismiss()
        {
            if (_closing) return;
            _closing = true;
            AnimClock.Cancel(this);
            Action d = PopoverDismissed;
            if (d != null) d();
            Close();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.CardBg);

            if (!_dwmRounded)
            {
                using (GraphicsPath brd = Gfx.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8f))
                using (Pen bp = new Pen(Palette.Border, 1f))
                    g.DrawPath(bp, brd);
            }
            UiIcons.Draw(g, UiIcon.Database, new RectangleF(16, 15, 14, 14), Palette.Ink);
            UiText.Draw(g, _title, UiFonts.SmallBold, new RectangleF(36, 0, 118, 44), Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);
            UiText.Draw(g, _totalText, UiFonts.SmallBold, new RectangleF(150, 0, Width - 166, 44), Palette.Ink, StringAlignment.Far, StringAlignment.Center, false);
            using (Pen dp = new Pen(Palette.BorderSubtle, 1f)) g.DrawLine(dp, 16, 44, Width - 16, 44);

            int y = 54;
            for (int i = 0; i < _rows.Count; i++)
            {
                UsageRow row = _rows[i];
                UiText.Draw(g, row.Label, UiFonts.Small, new RectangleF(16, y, 116, 26), Palette.Muted, StringAlignment.Near, StringAlignment.Center, true);
                UiText.Draw(g, row.Value, UiFonts.Small, new RectangleF(126, y, Width - 142, 26), Palette.InkBody, StringAlignment.Far, StringAlignment.Center, true);
                y += 27;
            }
        }
    }

    class DailySavingsPopoverForm : Form
    {
        private readonly TokenSavingsSummary _summary;
        private readonly List<DailySavingsPoint> _days;
        private int _page = 0; // 0 = latest 7 days, 1 = prev 7, 2 = oldest 7 (21 days total)
        private int _hoverBar = -1;
        private int _hoverNav = 0; // -1 = prev (<), 1 = next (>)
        private bool _closing = false;
        private bool _dwmRounded = false;
        private RectangleF _prevBtnRect = new RectangleF(294f, 57f, 24f, 22f);
        private RectangleF _nextBtnRect = new RectangleF(336f, 57f, 24f, 22f);
        private readonly RectangleF[] _barHitRects = new RectangleF[7];
        public event Action PopoverDismissed;

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ClassStyle |= Native.CS_DROPSHADOW; return cp; }
        }

        public DailySavingsPopoverForm(TokenSavingsSummary summary)
        {
            _summary = summary ?? new TokenSavingsSummary();
            _days = (_summary.Daily21 != null && _summary.Daily21.Count == 21)
                ? _summary.Daily21
                : TokenSavingsSummary.Compute(null).Daily21;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Palette.CardBg;
            TopMost = true;
            KeyPreview = true;
            Opacity = 0.0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            ClientSize = new Size(376, 278);
        }

        public void SetPage(int page)
        {
            int next = Math.Max(0, Math.Min(2, page));
            if (next != _page) { _page = next; _hoverBar = -1; Invalidate(); }
        }

        private int PageStartIndex() { return Math.Max(0, 14 - _page * 7); }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); _dwmRounded = Native.TryApplyRoundedWindow(Handle, false); }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            AnimClock.Run(this, 115, delegate(float t) { if (!IsDisposed) Opacity = t; }, null);
        }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Dismiss(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Dismiss(); e.Handled = true; }
            else if (e.KeyCode == Keys.Left) { SetPage(_page + 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { SetPage(_page - 1); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (e.Delta > 0) SetPage(_page - 1);
            else if (e.Delta < 0) SetPage(_page + 1);
            base.OnMouseWheel(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int hNav = 0;
            if (_prevBtnRect.Contains(e.Location) && _page < 2) hNav = -1;
            else if (_nextBtnRect.Contains(e.Location) && _page > 0) hNav = 1;

            int hBar = -1;
            if (hNav == 0)
            {
                for (int i = 0; i < 7; i++)
                {
                    if (_barHitRects[i].Contains(e.Location)) { hBar = i; break; }
                }
            }

            if (hNav != _hoverNav || hBar != _hoverBar)
            {
                _hoverNav = hNav;
                _hoverBar = hBar;
                Cursor = (hNav != 0 || hBar >= 0) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverNav != 0 || _hoverBar != -1) { _hoverNav = 0; _hoverBar = -1; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_prevBtnRect.Contains(e.Location) && _page < 2) { SetPage(_page + 1); return; }
                if (_nextBtnRect.Contains(e.Location) && _page > 0) { SetPage(_page - 1); return; }
            }
            base.OnMouseDown(e);
        }

        private void Dismiss()
        {
            if (_closing) return;
            _closing = true;
            AnimClock.Cancel(this);
            Action d = PopoverDismissed;
            if (d != null) d();
            Close();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.CardBg);

            if (!_dwmRounded)
            {
                using (GraphicsPath brd = Gfx.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10f))
                using (Pen bp = new Pen(Palette.Border, 1f))
                    g.DrawPath(bp, brd);
            }

            // 1. Header: 今日已省 + 总量（近21天）
            UiIcons.Draw(g, UiIcon.Database, new RectangleF(16f, 16f, 14f, 14f), Palette.Ink);
            UiText.Draw(g, "今日已省", UiFonts.SmallBold, new RectangleF(36f, 0f, 66f, 46f),
                Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);
            string todayStr = TokenSavingsSummary.FormatCompactK(_summary.TodayTokens) + " tok";
            UiText.Draw(g, todayStr, UiFonts.Heading, new RectangleF(100f, 0f, 130f, 46f),
                Palette.Ink, StringAlignment.Near, StringAlignment.Center, false);
            string total21Str = "近21天 " + TokenSavingsSummary.FormatCompactK(_summary.Total21DaysTokens);
            UiText.Draw(g, total21Str, UiFonts.Tiny, new RectangleF(220f, 0f, Width - 236f, 46f),
                Palette.Muted, StringAlignment.Far, StringAlignment.Center, false);
            using (Pen dp = new Pen(Palette.BorderSubtle, 1f)) g.DrawLine(dp, 16f, 46f, Width - 16f, 46f);

            // 2. Pagination bar: Date range  |  < 1/3 >
            int start = PageStartIndex();
            DailySavingsPoint firstD = _days[start];
            DailySavingsPoint lastD = _days[start + 6];
            string rangeTxt = string.Format("{0} – {1}", firstD.Date.ToString("MM/dd"), lastD.Date.ToString("MM/dd"));
            UiText.Draw(g, rangeTxt, UiFonts.Tiny, new RectangleF(16f, 56f, 180f, 24f),
                Palette.Muted, StringAlignment.Near, StringAlignment.Center, true);

            bool canOlder = (_page < 2);
            bool canNewer = (_page > 0);
            _prevBtnRect = new RectangleF(Width - 88f, 57f, 22f, 22f);
            _nextBtnRect = new RectangleF(Width - 38f, 57f, 22f, 22f);

            if (_hoverNav == -1 && canOlder)
            {
                using (GraphicsPath hp = Gfx.RoundRect(_prevBtnRect, 6f))
                using (SolidBrush hb = new SolidBrush(Palette.Surface)) g.FillPath(hb, hp);
            }
            if (_hoverNav == 1 && canNewer)
            {
                using (GraphicsPath hp = Gfx.RoundRect(_nextBtnRect, 6f))
                using (SolidBrush hb = new SolidBrush(Palette.Surface)) g.FillPath(hb, hp);
            }
            using (Pen chevPen = new Pen(canOlder ? Palette.Ink : Palette.BorderStrong, 1.5f))
            {
                chevPen.StartCap = LineCap.Round; chevPen.EndCap = LineCap.Round; chevPen.LineJoin = LineJoin.Round;
                float cx = _prevBtnRect.X + 11f, cy = _prevBtnRect.Y + 11f;
                g.DrawLines(chevPen, new PointF[] { new PointF(cx + 2f, cy - 3.5f), new PointF(cx - 2f, cy), new PointF(cx + 2f, cy + 3.5f) });
            }
            UiText.Draw(g, string.Format("{0}/3", _page + 1), UiFonts.Tiny,
                new RectangleF(_prevBtnRect.Right, 57f, _nextBtnRect.Left - _prevBtnRect.Right, 22f),
                Palette.Muted, StringAlignment.Center, StringAlignment.Center, false);
            UiIcons.Draw(g, UiIcon.ChevronRight, new RectangleF(_nextBtnRect.X + 6f, _nextBtnRect.Y + 6f, 10f, 10f),
                canNewer ? Palette.Ink : Palette.BorderStrong);

            // 3. 7-day monochrome bar chart
            float chartLeft = 18f;
            float chartRight = Width - 18f;
            float chartTop = 108f;
            float chartBottom = 204f;
            float chartH = chartBottom - chartTop;
            float slotW = (chartRight - chartLeft) / 7f;
            float barW = 24f;

            long maxVal = 0;
            long pageTokens = 0;
            int pageJobs = 0;
            double pageUsd = 0;
            for (int i = 0; i < 7; i++)
            {
                DailySavingsPoint p = _days[start + i];
                if (p.TotalTokens > maxVal) maxVal = p.TotalTokens;
                pageTokens += p.TotalTokens;
                pageJobs += p.JobCount;
                pageUsd += p.EstUsdSaved;
            }
            long scaleMax = maxVal > 0 ? maxVal : 1;

            // Midline guide & bottom axis
            using (Pen midPen = new Pen(Palette.BorderSubtle, 1f))
            {
                midPen.DashStyle = DashStyle.Dot;
                float midY = chartTop + chartH * 0.5f;
                g.DrawLine(midPen, chartLeft, midY, chartRight, midY);
            }
            using (Pen axisPen = new Pen(Palette.Border, 1f))
                g.DrawLine(axisPen, chartLeft, chartBottom, chartRight, chartBottom);

            for (int i = 0; i < 7; i++)
            {
                DailySavingsPoint p = _days[start + i];
                float sx = chartLeft + i * slotW;
                float bx = sx + (slotW - barW) / 2f;
                _barHitRects[i] = new RectangleF(sx, 86f, slotW, chartBottom - 86f + 22f);

                bool isHov = (i == _hoverBar);
                if (isHov)
                {
                    using (GraphicsPath hr = Gfx.RoundRect(new RectangleF(sx + 2f, 88f, slotW - 4f, 138f), 7f))
                    using (SolidBrush hb = new SolidBrush(Palette.RowHover))
                        g.FillPath(hb, hr);
                }

                long v = p.TotalTokens;
                if (v > 0)
                {
                    float bh = Math.Max(6f, (float)((double)v / scaleMax) * chartH);
                    RectangleF br = new RectangleF(bx, chartBottom - bh, barW, bh);
                    Color bCol = (p.IsToday || isHov) ? Palette.Primary : Palette.BarMuted;
                    float r = Math.Min(5f, bh / 2f);
                    using (GraphicsPath bp = new GraphicsPath())
                    {
                        float d = r * 2f;
                        bp.AddArc(br.X, br.Y, d, d, 180, 90);
                        bp.AddArc(br.Right - d, br.Y, d, d, 270, 90);
                        bp.AddLine(br.Right, br.Bottom, br.X, br.Bottom);
                        bp.CloseFigure();
                        using (SolidBrush bb = new SolidBrush(bCol)) g.FillPath(bb, bp);
                    }
                    string valTxt = TokenSavingsSummary.FormatCompactK(v);
                    UiText.Draw(g, valTxt, UiFonts.Tiny,
                        new RectangleF(sx - 2f, br.Y - 17f, slotW + 4f, 15f),
                        (p.IsToday || isHov) ? Palette.Ink : Palette.Muted,
                        StringAlignment.Center, StringAlignment.Center, false);
                }
                else
                {
                    using (SolidBrush zb = new SolidBrush(Palette.Border))
                        g.FillRectangle(zb, bx, chartBottom - 2f, barW, 2f);
                }

                Font df = p.IsToday ? UiFonts.TinyBold : UiFonts.Tiny;
                Color dc = (p.IsToday || isHov) ? Palette.Ink : Palette.Subtle;
                UiText.Draw(g, p.ShortDate, df,
                    new RectangleF(sx - 2f, chartBottom + 5f, slotW + 4f, 16f),
                    dc, StringAlignment.Center, StringAlignment.Center, false);
            }

            // 4. Footer summary capsule (switches to hovered day detail)
            RectangleF foot = new RectangleF(16f, 232f, Width - 32f, 32f);
            using (GraphicsPath fp = Gfx.RoundRect(foot, 8f))
            using (SolidBrush fb = new SolidBrush(Palette.FlatSurface))
                g.FillPath(fb, fp);

            string footTxt;
            if (_hoverBar >= 0 && _hoverBar < 7)
            {
                DailySavingsPoint hp = _days[start + _hoverBar];
                footTxt = string.Format("{0} · {1} tok（入 {2} / 出 {3}）· {4} 单",
                    hp.IsToday ? "今天" : hp.Date.ToString("MM/dd"),
                    TokenSavingsSummary.FormatCompactK(hp.TotalTokens),
                    TokenSavingsSummary.FormatCompactK(hp.InputTokens),
                    TokenSavingsSummary.FormatCompactK(hp.OutputTokens),
                    hp.JobCount);
            }
            else
            {
                footTxt = string.Format("本页 7 天 · {0} tok · {1} 单 · 约省 ${2:0.00}",
                    TokenSavingsSummary.FormatCompactK(pageTokens), pageJobs, pageUsd);
            }
            UiText.Draw(g, footTxt, UiFonts.Tiny, foot,
                Palette.InkBody, StringAlignment.Center, StringAlignment.Center, true);
        }
    }

    class UsagePill : Control
    {
        private bool _hover;
        private float _hoverT;
        private bool _open;
        private Form _popover;
        private DateTime _lastClosedUtc = DateTime.MinValue;
        public bool PreferAbove { get; set; }
        public Func<Tuple<string, string, List<UsageRow>>> DataProvider { get; set; }
        public Func<Form> CustomPopoverFactory { get; set; }

        public UsagePill()
        {
            PreferAbove = true;
            Font = UiFonts.Tiny;
            ForeColor = Palette.Muted;
            Cursor = Cursors.Hand;
            Size = new Size(106, 24);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public override string Text
        {
            get { return base.Text; }
            set
            {
                if (base.Text != value)
                {
                    base.Text = value;
                    Size sz = UiText.MeasureSize(value ?? "", Font);
                    Width = Math.Max(68, sz.Width + 32);
                    Invalidate();
                }
            }
        }

        private void AnimateHover(float target)
        {
            float start = _hoverT;
            if (!IsHandleCreated) { _hoverT = target; Invalidate(); return; }
            AnimClock.Run(this, 100, delegate(float t) { _hoverT = start + (target - start) * t; Invalidate(); }, null);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; AnimateHover(_open ? 1f : 0f); base.OnMouseLeave(e); }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                AnimClock.Cancel(this);
                if (_popover != null && !_popover.IsDisposed) { try { _popover.Close(); } catch { } }
            }
            base.Dispose(disposing);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || (DataProvider == null && CustomPopoverFactory == null)) return;
            if (_open) { if (_popover != null && !_popover.IsDisposed) _popover.Close(); return; }
            if ((DateTime.UtcNow - _lastClosedUtc).TotalMilliseconds < 220) return;
            OpenPopover();
        }

        public void OpenPopover()
        {
            if (_open || (DataProvider == null && CustomPopoverFactory == null)) return;
            if (CustomPopoverFactory != null)
            {
                Form custom = CustomPopoverFactory();
                if (custom == null) return;
                _open = true; AnimateHover(1f);
                _popover = custom;
                DailySavingsPopoverForm ds = custom as DailySavingsPopoverForm;
                if (ds != null) ds.PopoverDismissed += delegate { _open = false; _popover = null; _lastClosedUtc = DateTime.UtcNow; if (!IsDisposed) AnimateHover(_hover ? 1f : 0f); };
                else custom.FormClosed += delegate { _open = false; _popover = null; _lastClosedUtc = DateTime.UtcNow; if (!IsDisposed) AnimateHover(_hover ? 1f : 0f); };
            }
            else
            {
                Tuple<string, string, List<UsageRow>> data = DataProvider();
                if (data == null) return;
                _open = true; AnimateHover(1f);
                UsagePopoverForm up = new UsagePopoverForm(data.Item1, data.Item2, data.Item3);
                up.PopoverDismissed += delegate { _open = false; _popover = null; _lastClosedUtc = DateTime.UtcNow; if (!IsDisposed) AnimateHover(_hover ? 1f : 0f); };
                _popover = up;
            }

            Rectangle wa = Screen.FromControl(this).WorkingArea;
            Point bl = PointToScreen(new Point(0, Height + 6));
            Point tl = PointToScreen(new Point(0, -_popover.Height - 6));

            int px = bl.X;
            if (px + _popover.Width > wa.Right - 8) px = Math.Max(wa.Left + 8, PointToScreen(new Point(Width, 0)).X - _popover.Width);
            int py = (PreferAbove && tl.Y >= wa.Top + 8) ? tl.Y : (bl.Y + _popover.Height <= wa.Bottom - 8 ? bl.Y : Math.Max(wa.Top + 8, wa.Bottom - _popover.Height - 8));

            _popover.Location = new Point(px, py);
            _popover.Show(FindForm());
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = Gfx.ResolveParentBg(this, Palette.CanvasBg);
            g.Clear(bg);

            if (_hoverT > 0.01f)
            {
                RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                Color fill = AnimClock.LerpColor(bg, _open ? Palette.SurfaceHover : Palette.Surface, _hoverT);
                using (GraphicsPath rp = Gfx.RoundRect(r, r.Height / 2f))
                using (SolidBrush rb = new SolidBrush(fill))
                    g.FillPath(rb, rp);
            }

            Color c = AnimClock.LerpColor(Palette.Muted, Palette.Ink, _hoverT);
            UiIcons.Draw(g, UiIcon.Database, new RectangleF(7, (Height - 12) / 2f, 12, 12), c);
            UiText.Draw(g, Text, Font, new RectangleF(24, 0, Math.Max(8, Width - 29), Height), c,
                StringAlignment.Near, StringAlignment.Center, false);
        }
    }

    // ---- Single-HWND Virtualized Tree (Variable Row Heights + 2-Line Project Date/Time + Kinetic Smooth Scroll) ----
    public class TreeItem
    {
        public string Id;
        public int Level;
        public string Label;
        public string SubLabel;     // Optional 2nd line (e.g. local date/time on Project rows)
        public int CustomHeight;    // 0 = use control RowHeight
        public string RightBadge;
        public bool PillBadge;
        public UiIcon Icon;
        public Color IconColor;
        public Color DotColor;
        public bool HasChildren;
        public bool Expanded;
        public bool BoldText;
        public object Tag;

        public TreeItem()
        {
            Id = ""; Label = ""; SubLabel = ""; RightBadge = "";
            Icon = UiIcon.None; IconColor = Palette.Muted; DotColor = Color.Empty;
        }
    }

    class HierarchyTreeView : Control
    {
        private List<TreeItem> _items = new List<TreeItem>();
        private int[] _rowTops = new int[0];
        private int[] _rowHeights = new int[0];
        private int _totalContentH = 0;

        private string _selectedId = null;
        private int _hoverIdx = -1;
        private float _scrollY = 0f;
        private float _targetScrollY = 0f;
        private bool _draggingThumb = false;
        private int _dragStartY = 0;
        private float _dragStartScroll = 0f;

        public int RowHeight { get; set; }
        public int IndentPx { get; set; }
        public Color BgColor { get; set; }
        public string EmptyText { get; set; }

        public event Action<TreeItem> ItemSelected;
        public event Action<TreeItem> ExpandToggled;

        public string SelectedId
        {
            get { return _selectedId; }
            set { if (_selectedId != value) { _selectedId = value; EnsureSelectedVisible(); Invalidate(); } }
        }

        public bool ShowDeleteOnHover { get; set; }
        public event Action<TreeItem> ItemDeleteClicked;
        private int _hoverDelIdx = -1;

        public HierarchyTreeView()
        {
            RowHeight = 29;
            IndentPx = 12;
            BgColor = Palette.ShellBg;
            EmptyText = "";
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
        }

        public void SetItems(List<TreeItem> items)
        {
            _items = items ?? new List<TreeItem>();
            RebuildMetrics();
            ClampTargets();
            _scrollY = Math.Min(_scrollY, MaxScroll());
            Invalidate();
        }

        private void RebuildMetrics()
        {
            int n = _items.Count;
            _rowTops = new int[n];
            _rowHeights = new int[n];
            int y = 2;
            for (int i = 0; i < n; i++)
            {
                int h = _items[i].CustomHeight > 0 ? _items[i].CustomHeight : RowHeight;
                _rowTops[i] = y;
                _rowHeights[i] = h;
                y += h;
            }
            _totalContentH = y + 6;
        }

        private int HitTestRow(int y)
        {
            int adj = y + (int)_scrollY;
            for (int i = 0; i < _items.Count; i++)
            {
                if (adj >= _rowTops[i] && adj < _rowTops[i] + _rowHeights[i]) return i;
            }
            return -1;
        }

        public void EnsureSelectedVisible()
        {
            if (string.IsNullOrEmpty(_selectedId)) return;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Id == _selectedId)
                {
                    int top = _rowTops[i];
                    int bot = top + _rowHeights[i];
                    if (top < _scrollY) _targetScrollY = top;
                    else if (bot > _scrollY + Height) _targetScrollY = Math.Max(0f, bot - Height);
                    ClampTargets();
                    StartSmoothScroll();
                    break;
                }
            }
        }

        private float MaxScroll() { return Math.Max(0f, _totalContentH - Height); }
        private void ClampTargets()
        {
            float max = MaxScroll();
            if (_targetScrollY < 0f) _targetScrollY = 0f;
            if (_targetScrollY > max) _targetScrollY = max;
        }

        private void StartSmoothScroll()
        {
            if (!IsHandleCreated) { _scrollY = _targetScrollY; Invalidate(); return; }
            AnimClock.RunContinuous(this, delegate
            {
                if (IsDisposed) return false;
                float diff = _targetScrollY - _scrollY;
                if (Math.Abs(diff) < 0.6f)
                {
                    _scrollY = _targetScrollY;
                    Invalidate();
                    return false;
                }
                _scrollY += diff * 0.28f;
                Invalidate();
                return true;
            });
        }

        private RectangleF GetThumbRect()
        {
            if (_totalContentH <= Height || Height <= 16) return RectangleF.Empty;
            float trackH = Height - 8f;
            float thumbH = Math.Max(22f, trackH * ((float)Height / _totalContentH));
            float maxS = MaxScroll();
            float ratio = maxS > 0f ? (_scrollY / maxS) : 0f;
            return new RectangleF(Width - 5f, 4f + (trackH - thumbH) * ratio, 3.5f, thumbH);
        }

        protected override void OnResize(EventArgs e) { ClampTargets(); _scrollY = Math.Min(_scrollY, MaxScroll()); base.OnResize(e); }
        protected override void Dispose(bool disposing) { if (disposing) AnimClock.Cancel(this); base.Dispose(disposing); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (MaxScroll() > 0f)
            {
                _targetScrollY -= (e.Delta / 120f) * RowHeight * 2.2f;
                ClampTargets();
                StartSmoothScroll();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_draggingThumb)
            {
                float trackH = Math.Max(1f, Height - 8f);
                float thumbH = Math.Max(22f, trackH * ((float)Height / Math.Max(1, _totalContentH)));
                float avail = Math.Max(1f, trackH - thumbH);
                _targetScrollY = _dragStartScroll + ((e.Y - _dragStartY) / avail) * MaxScroll();
                ClampTargets();
                _scrollY = _targetScrollY;
                Invalidate();
                return;
            }
            int idx = HitTestRow(e.Y);
            int delIdx = -1;
            if (ShowDeleteOnHover && idx >= 0 && idx < _items.Count)
            {
                RectangleF delR = GetDeleteRect(idx);
                if (delR.Contains(e.X, e.Y)) delIdx = idx;
            }
            if (_hoverIdx != idx || _hoverDelIdx != delIdx) { _hoverIdx = idx; _hoverDelIdx = delIdx; Invalidate(); }
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        private RectangleF GetDeleteRect(int idx)
        {
            if (idx < 0 || idx >= _items.Count) return RectangleF.Empty;
            RectangleF thumb = GetThumbRect();
            float rightPad = thumb.IsEmpty ? 6f : 11f;
            float rowRight = Math.Max(24f, Width - rightPad);
            float ry = _rowTops[idx] - _scrollY;
            float rh = _rowHeights[idx];
            return new RectangleF(rowRight - 22f, ry + (rh - 18f) / 2f, 18f, 18f);
        }

        protected override void OnMouseLeave(EventArgs e) { if (!_draggingThumb) { _hoverIdx = -1; _hoverDelIdx = -1; Invalidate(); } base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Focus();
            RectangleF thumb = GetThumbRect();
            if (!thumb.IsEmpty && e.X >= Width - 10 && e.Y >= thumb.Y && e.Y <= thumb.Bottom)
            {
                AnimClock.Cancel(this);
                _draggingThumb = true; _dragStartY = e.Y; _dragStartScroll = _scrollY; Capture = true;
                return;
            }
            int idx = HitTestRow(e.Y);
            if (idx < 0) return;
            TreeItem item = _items[idx];
            if (ShowDeleteOnHover && GetDeleteRect(idx).Contains(e.X, e.Y))
            {
                Action<TreeItem> del = ItemDeleteClicked; if (del != null) del(item);
                return;
            }
            float chevX = 6f + item.Level * IndentPx;
            if (item.HasChildren && e.X >= chevX - 4 && e.X <= chevX + 18)
            {
                Action<TreeItem> et = ExpandToggled; if (et != null) et(item);
                return;
            }
            _selectedId = item.Id; Invalidate();
            Action<TreeItem> sel = ItemSelected; if (sel != null) sel(item);
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { if (_draggingThumb) { _draggingThumb = false; Capture = false; } base.OnMouseUp(e); }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            int idx = HitTestRow(e.Y);
            if (idx >= 0 && _items[idx].HasChildren) { Action<TreeItem> et = ExpandToggled; if (et != null) et(_items[idx]); }
            base.OnMouseDoubleClick(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_items.Count == 0) return;
            int curIdx = -1;
            for (int i = 0; i < _items.Count; i++) if (_items[i].Id == _selectedId) { curIdx = i; break; }

            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                int next = e.KeyCode == Keys.Down
                    ? Math.Min(_items.Count - 1, curIdx < 0 ? 0 : curIdx + 1)
                    : Math.Max(0, curIdx <= 0 ? 0 : curIdx - 1);
                _selectedId = _items[next].Id;
                EnsureSelectedVisible(); Invalidate();
                Action<TreeItem> sel = ItemSelected; if (sel != null) sel(_items[next]);
                e.Handled = true;
            }
            else if ((e.KeyCode == Keys.Right && curIdx >= 0 && _items[curIdx].HasChildren && !_items[curIdx].Expanded) ||
                     (e.KeyCode == Keys.Left && curIdx >= 0 && _items[curIdx].HasChildren && _items[curIdx].Expanded))
            {
                Action<TreeItem> et = ExpandToggled; if (et != null) et(_items[curIdx]);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BgColor);

            if (_items.Count == 0)
            {
                if (!string.IsNullOrEmpty(EmptyText))
                    UiText.Draw(g, EmptyText, UiFonts.Small, new RectangleF(8, 18, Width - 16, 28),
                        Palette.Subtle, StringAlignment.Center, StringAlignment.Center, true);
                return;
            }

            RectangleF thumb = GetThumbRect();
            float rightPad = thumb.IsEmpty ? 6f : 11f;
            float sy = _scrollY;

            for (int i = 0; i < _items.Count; i++)
            {
                int rh = _rowHeights[i];
                float ry = _rowTops[i] - sy;
                if (ry + rh < 0) continue;
                if (ry > Height) break;

                TreeItem item = _items[i];
                bool sel = (item.Id == _selectedId);
                bool hov = (i == _hoverIdx);
                bool twoLine = !string.IsNullOrEmpty(item.SubLabel);

                RectangleF rowRect = new RectangleF(4f, ry + 1f, Math.Max(20f, Width - rightPad - 4f), rh - 2f);
                if (sel || hov)
                {
                    using (GraphicsPath rp = Gfx.RoundRect(rowRect, 8f))
                    {
                        using (SolidBrush rb = new SolidBrush(sel ? Palette.ShellActive : Palette.ShellHover))
                            g.FillPath(rb, rp);
                        if (sel && Palette.IsDark)
                            using (Pen sp = new Pen(Palette.Border, 1f)) g.DrawPath(sp, rp);
                    }
                }

                float x = 8f + item.Level * IndentPx;
                float cy1 = twoLine ? (ry + 14f) : (ry + rh / 2f);

                if (item.HasChildren)
                {
                    UiIcons.Draw(g, item.Expanded ? UiIcon.ChevronDown : UiIcon.ChevronRight,
                        new RectangleF(x, cy1 - 5f, 10f, 10f), Palette.Subtle);
                    x += 13f;
                }
                else if (item.Level > 0)
                {
                    x += 10f;
                }

                if (!item.DotColor.IsEmpty)
                {
                    UiIcons.Draw(g, UiIcon.Dot, new RectangleF(x, cy1 - 3.5f, 7f, 7f), item.DotColor);
                    x += 12f;
                }
                else if (item.Icon != UiIcon.None)
                {
                    UiIcons.Draw(g, item.Icon, new RectangleF(x, cy1 - 6.5f, 13f, 13f), sel ? Palette.Ink : item.IconColor);
                    x += 18f;
                }

                float badgeW = 0f;
                bool hideBadgeForDel = (ShowDeleteOnHover && hov);
                if (!hideBadgeForDel && !string.IsNullOrEmpty(item.RightBadge))
                {
                    if (item.PillBadge)
                    {
                        int tw = UiText.MeasureWidth(g, item.RightBadge, UiFonts.Tiny);
                        float pw = Math.Min(68f, tw + 12f);
                        badgeW = pw + 6f;
                        RectangleF pr = new RectangleF(rowRect.Right - pw - 5f, cy1 - 8f, pw, 16f);
                        using (GraphicsPath pp = Gfx.RoundRect(pr, pr.Height / 2f))
                        using (SolidBrush pb = new SolidBrush(sel ? Palette.SurfaceHover : Palette.Surface))
                            g.FillPath(pb, pp);
                        UiText.Draw(g, item.RightBadge, UiFonts.Tiny, new RectangleF(pr.X + 4f, pr.Y, pr.Width - 8f, pr.Height), sel ? Palette.Ink : Palette.Muted,
                            StringAlignment.Center, StringAlignment.Center, true);
                    }
                    else
                    {
                        badgeW = UiText.MeasureWidth(g, item.RightBadge, UiFonts.MonoSmall) + 6f;
                        UiText.Draw(g, item.RightBadge, UiFonts.MonoSmall,
                            new RectangleF(rowRect.Right - badgeW - 5f, twoLine ? ry + 4f : ry, badgeW, twoLine ? 20f : rh),
                            Palette.Subtle, StringAlignment.Far, StringAlignment.Center, false);
                    }
                }

                float delReserve = (ShowDeleteOnHover && hov) ? 24f : 0f;
                float textW = Math.Max(12f, rowRect.Right - x - badgeW - delReserve - 8f);
                Font tf = (sel || item.BoldText || item.Level == 0) ? UiFonts.SmallBold : UiFonts.Small;
                Color tc = sel ? Palette.Ink : (item.Level == 0 ? Palette.Ink : (item.Level == 2 ? Palette.Muted : Palette.InkBody));

                if (twoLine)
                {
                    UiText.Draw(g, item.Label, tf, new RectangleF(x, ry + 4f, textW, 20f),
                        tc, StringAlignment.Near, StringAlignment.Center, true);
                    UiText.Draw(g, item.SubLabel, UiFonts.Tiny, new RectangleF(x, ry + 23f, Math.Max(12f, rowRect.Right - x - 6f), 16f),
                        Palette.Subtle, StringAlignment.Near, StringAlignment.Center, true);
                }
                else
                {
                    UiText.Draw(g, item.Label, tf, new RectangleF(x, ry, textW, rh),
                        tc, StringAlignment.Near, StringAlignment.Center, true);
                }

                if (ShowDeleteOnHover && hov)
                {
                    RectangleF dr = new RectangleF(rowRect.Right - 22f, ry + (rh - 18f) / 2f, 18f, 18f);
                    bool delHov = (_hoverDelIdx == i);
                    if (delHov)
                    {
                        using (GraphicsPath dp = Gfx.RoundRect(dr, 5f))
                        using (SolidBrush db = new SolidBrush(Palette.RedFill))
                            g.FillPath(db, dp);
                    }
                    UiIcons.Draw(g, UiIcon.Trash, new RectangleF(dr.X + 3f, dr.Y + 3f, 12f, 12f),
                        delHov ? Palette.RedDot : Palette.Muted);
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

    public class BreadcrumbSegment
    {
        public string Label;
        public object Tag;
        public BreadcrumbSegment(string label, object tag) { Label = label; Tag = tag; }
    }

    class BreadcrumbBar : Control
    {
        private List<BreadcrumbSegment> _segments = new List<BreadcrumbSegment>();
        private List<RectangleF> _hitRects = new List<RectangleF>();
        private int _hoverIdx = -1;
        public event Action<int, object> SegmentClicked;

        public BreadcrumbBar()
        {
            Height = 28;
            Font = UiFonts.Small;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetSegments(List<BreadcrumbSegment> segments)
        {
            _segments = segments ?? new List<BreadcrumbSegment>();
            _hitRects.Clear();
            _hoverIdx = -1;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int hit = -1;
            int limit = Math.Min(_hitRects.Count - 1, _segments.Count - 1);
            for (int i = 0; i < limit; i++) if (_hitRects[i].Contains(e.Location)) { hit = i; break; }
            if (_hoverIdx != hit) { _hoverIdx = hit; Invalidate(); }
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { if (_hoverIdx != -1) { _hoverIdx = -1; Invalidate(); } base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int limit = Math.Min(_hitRects.Count - 1, _segments.Count - 1);
            for (int i = 0; i < limit; i++)
            {
                if (_hitRects[i].Contains(e.Location))
                {
                    Action<int, object> h = SegmentClicked;
                    if (h != null) h(i, _segments[i].Tag);
                    break;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.CanvasBg));

            _hitRects.Clear();
            float x = 0f;
            for (int i = 0; i < _segments.Count; i++)
            {
                bool isLast = (i == _segments.Count - 1);
                Font f = isLast ? UiFonts.SmallBold : UiFonts.Small;
                int maxW = Math.Max(48, Math.Min(230, Width - (int)x - 10));
                int tw = Math.Min(maxW, UiText.MeasureWidth(g, _segments[i].Label, f));
                RectangleF r = new RectangleF(x, 2f, tw + 8f, Height - 4f);
                _hitRects.Add(r);

                if (i == _hoverIdx && !isLast)
                {
                    using (GraphicsPath hp = Gfx.RoundRect(r, 6f))
                    using (SolidBrush hb = new SolidBrush(Palette.Surface))
                        g.FillPath(hb, hp);
                }
                UiText.Draw(g, _segments[i].Label, f, new RectangleF(r.X + 4f, r.Y, Math.Max(8f, tw), r.Height),
                    isLast ? Palette.Ink : (i == _hoverIdx ? Palette.Ink : Palette.Muted),
                    StringAlignment.Near, StringAlignment.Center, true);

                x = r.Right;
                if (!isLast)
                {
                    UiText.Draw(g, "/", UiFonts.Tiny, new RectangleF(x, 2f, 10f, Height - 4f),
                        Palette.Subtle, StringAlignment.Center, StringAlignment.Center, false);
                    x += 10f;
                }
                if (x > Width - 16f) break;
            }
        }
    }

    // Quiet Editorial Welcome Canvas (Obsidian Dark / Porcelain Light, zero card clutter)
    class WelcomeStarterItem
    {
        public UiIcon Icon;
        public Color AccentColor;
        public string Label;
        public string Hint;
        public WelcomeStarterItem(UiIcon icon, Color accent, string label, string hint)
        {
            Icon = icon; AccentColor = accent; Label = label; Hint = hint;
        }
    }

    class WelcomeSurface : Control
    {
        private static Image _markImg;
        private static bool _markLoaded;

        private string _headline = "LoomC";
        private string _statusText = "正在检测本地 AI 引擎…";
        private Color _statusDotColor = Palette.Subtle;
        private List<WelcomeStarterItem> _starters = new List<WelcomeStarterItem>();
        private RectangleF[] _rowRects = new RectangleF[0];
        private int _hoverIdx = -1;

        public event Action<int> StarterClicked;

        public WelcomeSurface()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Palette.CanvasBg;
            AllowDrop = true;
        }

        private static Image GetMark()
        {
            if (_markLoaded) return _markImg;
            _markLoaded = true;
            try
            {
                System.IO.Stream s = typeof(WelcomeSurface).Assembly.GetManifestResourceStream("LoomC.mark.png");
                if (s != null) { using (s) using (Image tmp = Image.FromStream(s)) _markImg = new Bitmap(tmp); }
            }
            catch { _markImg = null; }
            return _markImg;
        }

        public void SetHeader(string headline, string statusText, Color statusDotColor)
        {
            _headline = headline ?? "LoomC";
            _statusText = statusText ?? "";
            _statusDotColor = statusDotColor;
            Invalidate();
        }

        public void SetStarters(List<WelcomeStarterItem> starters)
        {
            _starters = starters ?? new List<WelcomeStarterItem>();
            _rowRects = new RectangleF[_starters.Count];
            _hoverIdx = -1;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int hit = -1;
            for (int i = 0; i < _rowRects.Length; i++)
                if (_rowRects[i].Contains(e.Location)) { hit = i; break; }
            if (_hoverIdx != hit) { _hoverIdx = hit; Invalidate(); }
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIdx != -1) { _hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                for (int i = 0; i < _rowRects.Length; i++)
                {
                    if (_rowRects[i].Contains(e.Location))
                    {
                        Action<int> h = StarterClicked;
                        if (h != null) h(i);
                        break;
                    }
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.CanvasBg);

            int colW = Math.Min(748, Math.Max(420, Width - 56));
            float colX = Math.Max(24f, (Width - colW) / 2f);
            float rowH = 40f;
            float rowGap = 3f;
            float headerH = 66f;
            float listGap = 20f;
            float totalH = headerH + listGap + _starters.Count * (rowH + rowGap);
            float startY = Math.Max(24f, Math.Min((Height - totalH) * 0.72f, Height - totalH - 28f));

            // 1. Calm brand mark + headline + live readiness indicator
            Image mark = GetMark();
            float markSz = 26f;
            float tx = colX + 8f;
            if (mark != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(mark, new RectangleF(tx, startY + 2f, markSz, markSz));
            }
            else
            {
                UiIcons.Draw(g, UiIcon.BrandMark, new RectangleF(tx, startY + 2f, markSz, markSz), Palette.Primary);
            }

            UiText.Draw(g, _headline, UiFonts.Display,
                new RectangleF(tx + markSz + 12f, startY, colW - markSz - 28f, 30f),
                Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);

            float subY = startY + 38f;
            UiIcons.Draw(g, UiIcon.Dot, new RectangleF(tx + 2f, subY + 5f, 7f, 7f), _statusDotColor);
            UiText.Draw(g, _statusText, UiFonts.Small,
                new RectangleF(tx + 16f, subY, colW - 30f, 18f),
                Palette.Muted, StringAlignment.Near, StringAlignment.Center, true);

            // 2. Quiet borderless starter rows (zero card boxes, soft hover elevation)
            float y = startY + headerH + listGap;
            if (_rowRects.Length != _starters.Count) _rowRects = new RectangleF[_starters.Count];
            for (int i = 0; i < _starters.Count; i++)
            {
                WelcomeStarterItem item = _starters[i];
                RectangleF rr = new RectangleF(colX, y, colW, rowH);
                _rowRects[i] = rr;
                bool hov = (i == _hoverIdx);

                if (hov)
                {
                    using (GraphicsPath hp = Gfx.RoundRect(rr, 10f))
                    using (SolidBrush hb = new SolidBrush(Palette.RowHover))
                        g.FillPath(hb, hp);
                }

                // Subtle 26x26 icon badge with quiet semantic tint
                RectangleF ib = new RectangleF(rr.X + 8f, rr.Y + (rowH - 26f) / 2f, 26f, 26f);
                Color badgeBg = Color.FromArgb(Palette.IsDark ? 26 : 22, item.AccentColor);
                using (GraphicsPath ip = Gfx.RoundRect(ib, 7f))
                using (SolidBrush ibr = new SolidBrush(badgeBg))
                    g.FillPath(ibr, ip);
                UiIcons.Draw(g, item.Icon, new RectangleF(ib.X + 6f, ib.Y + 6f, 14f, 14f), item.AccentColor);

                float rightPad = 14f;
                if (hov && !string.IsNullOrEmpty(item.Hint))
                {
                    int hw = UiText.MeasureWidth(g, item.Hint, UiFonts.Tiny);
                    UiText.Draw(g, item.Hint, UiFonts.Tiny,
                        new RectangleF(rr.Right - hw - 14f, rr.Y, hw, rowH),
                        Palette.Subtle, StringAlignment.Far, StringAlignment.Center, false);
                    rightPad = hw + 22f;
                }

                UiText.Draw(g, item.Label, UiFonts.Body,
                    new RectangleF(ib.Right + 12f, rr.Y, Math.Max(40f, rr.Right - ib.Right - rightPad - 16f), rowH),
                    hov ? Palette.Ink : Palette.InkBody, StringAlignment.Near, StringAlignment.Center, true);

                y += rowH + rowGap;
            }
        }
    }

    // ---- Caret-free ReadOnly Text Controls (selectable & Ctrl+C copyable, never show blinking input caret) ----
    class ReadOnlyRichTextBox : RichTextBox
    {
        private const int WM_SETFOCUS = 0x0007;
        private const int WM_PAINT = 0x000F;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_RBUTTONDOWN = 0x0204;

        public ReadOnlyRichTextBox()
        {
            ReadOnly = true;
            BorderStyle = BorderStyle.None;
            TabStop = false;
            DetectUrls = false;
            ShortcutsEnabled = true;
            HideSelection = false;
            // Clear AutoFont (0x0002) so RichEdit does not corrupt monospace/box-drawing/CJK alignment mid-line.
            try { LanguageOption = RichTextBoxLanguageOptions.UIFonts; } catch { }
            HandleCreated += delegate
            {
                try { LanguageOption = RichTextBoxLanguageOptions.UIFonts; } catch { }
                Native.ApplyScrollTheme(this);
                SafeHideCaret();
            };
        }

        private void SafeHideCaret()
        {
            if (IsHandleCreated && !IsDisposed)
            {
                try { Native.HideCaret(Handle); } catch { }
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            SafeHideCaret();
        }

        protected override void OnSelectionChanged(EventArgs e)
        {
            base.OnSelectionChanged(e);
            SafeHideCaret();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            int msg = m.Msg;
            if (msg == WM_SETFOCUS || msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP ||
                msg == WM_MOUSEMOVE || msg == WM_RBUTTONDOWN || msg == WM_PAINT)
            {
                SafeHideCaret();
            }
        }
    }

    class ReadOnlyTextBox : TextBox
    {
        private const int WM_SETFOCUS = 0x0007;
        private const int WM_PAINT = 0x000F;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_RBUTTONDOWN = 0x0204;

        public ReadOnlyTextBox()
        {
            ReadOnly = true;
            BorderStyle = BorderStyle.None;
            TabStop = false;
            ShortcutsEnabled = true;
            HandleCreated += delegate
            {
                Native.ApplyScrollTheme(this);
                SafeHideCaret();
            };
        }

        private void SafeHideCaret()
        {
            if (IsHandleCreated && !IsDisposed)
            {
                try { Native.HideCaret(Handle); } catch { }
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            SafeHideCaret();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            int msg = m.Msg;
            if (msg == WM_SETFOCUS || msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP ||
                msg == WM_MOUSEMOVE || msg == WM_RBUTTONDOWN || msg == WM_PAINT)
            {
                SafeHideCaret();
            }
        }
    }
}
