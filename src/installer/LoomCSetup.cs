// Native Zero-Dependency Windows Installer for LoomC (LoomConsole) (.NET Framework 4.x / C# 5.0).
// Monochrome Zinc UI, embedded ZIP payload, per-user install (no UAC), Windows Uninstall entry, silent mode.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LoomCSetup
{
    static class Palette
    {
        public static readonly Color Bg = Color.FromArgb(255, 255, 255);
        public static readonly Color Surface = Color.FromArgb(244, 244, 245);
        public static readonly Color SurfaceHover = Color.FromArgb(234, 234, 238);
        public static readonly Color FlatSurface = Color.FromArgb(248, 248, 250);
        public static readonly Color Border = Color.FromArgb(228, 228, 231);
        public static readonly Color BorderSubtle = Color.FromArgb(240, 240, 242);
        public static readonly Color Primary = Color.FromArgb(24, 24, 27);
        public static readonly Color PrimaryHover = Color.FromArgb(39, 39, 42);
        public static readonly Color PrimaryPress = Color.FromArgb(9, 9, 11);
        public static readonly Color AccentBlue = Color.FromArgb(10, 100, 243);
        public static readonly Color Ink = Color.FromArgb(24, 24, 27);
        public static readonly Color Muted = Color.FromArgb(113, 113, 122);
        public static readonly Color Subtle = Color.FromArgb(161, 161, 170);
        public static readonly Color Green = Color.FromArgb(22, 163, 74);
        public static readonly Color Amber = Color.FromArgb(217, 119, 6);
        public static readonly Color Red = Color.FromArgb(220, 38, 38);
    }

    static class Native
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        public static void ApplyDwmCaption(IntPtr hwnd)
        {
            try
            {
                int pref = 2;
                DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
                int cap = Palette.Bg.R | (Palette.Bg.G << 8) | (Palette.Bg.B << 16);
                DwmSetWindowAttribute(hwnd, 35, ref cap, sizeof(int));
                int txt = Palette.Ink.R | (Palette.Ink.G << 8) | (Palette.Ink.B << 16);
                DwmSetWindowAttribute(hwnd, 36, ref txt, sizeof(int));
                int brd = Palette.Border.R | (Palette.Border.G << 8) | (Palette.Border.B << 16);
                DwmSetWindowAttribute(hwnd, 34, ref brd, sizeof(int));
            }
            catch { }
        }
    }

    static class Gfx
    {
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
    }

    class RoundCard : Panel
    {
        public float Radius = 12f;
        public Color FillColor = Palette.FlatSurface;
        public Color BorderColor = Palette.Border;

        public RoundCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Palette.Bg);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = Gfx.RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(FillColor)) g.FillPath(b, p);
                using (Pen pen = new Pen(BorderColor, 1f)) g.DrawPath(pen, p);
            }
        }
    }

    class FlatButton : Control
    {
        public float Radius = 9f;
        public Color FillColor = Palette.Surface;
        public Color HoverColor = Palette.SurfaceHover;
        public Color PressColor = Palette.Border;
        public Color BorderColor = Palette.Border;
        public Color TextColor = Palette.Ink;
        internal static readonly Font FontUi95 = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        internal static readonly Font FontUi95Bold = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        internal static readonly Font FontUi9 = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
        internal static readonly Font FontUi9Bold = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        internal static readonly Font FontUi85 = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        internal static readonly Font FontTitle14Bold = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);

        private bool _hover, _down;

        public FlatButton()
        {
            Cursor = Cursors.Hand;
            Font = FontUi95;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardClick, false);
        }

        public override string Text { get { return base.Text; } set { base.Text = value; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Enabled) { _down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool fire = (_down && e.Button == MouseButtons.Left && Enabled && ClientRectangle.Contains(e.Location));
            _down = false; Invalidate();
            if (fire) OnClick(EventArgs.Empty);
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Palette.Bg);
            Color fill = !Enabled ? Palette.Surface : (_down ? PressColor : (_hover ? HoverColor : FillColor));
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = Gfx.RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (BorderColor.A > 0) using (Pen pen = new Pen(BorderColor, 1f)) g.DrawPath(pen, p);
            }
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (SolidBrush tb = new SolidBrush(Enabled ? TextColor : Palette.Subtle))
                g.DrawString(Text ?? "", Font, tb, new RectangleF(0, 0, Width, Height), sf);
        }
    }

    class FlatCheck : Control
    {
        private bool _checked = true;
        private bool _hover = false;
        public bool Checked { get { return _checked; } set { if (_checked != value) { _checked = value; Invalidate(); } } }

        public FlatCheck(string text, bool isChecked)
        {
            Text = text;
            _checked = isChecked;
            Cursor = Cursors.Hand;
            Font = FlatButton.FontUi9;
            Size = new Size(420, 24);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Palette.FlatSurface);

            RectangleF box = new RectangleF(1f, (Height - 16f) / 2f, 16f, 16f);
            using (GraphicsPath bp = Gfx.RoundRect(box, 4.5f))
            {
                using (SolidBrush bb = new SolidBrush(_checked ? Palette.Primary : Palette.Bg)) g.FillPath(bb, bp);
                using (Pen pen = new Pen(_checked ? Palette.Primary : (_hover ? Palette.Ink : Palette.Subtle), 1.2f)) g.DrawPath(pen, bp);
            }
            if (_checked)
            {
                using (Pen cp = new Pen(Color.White, 1.7f))
                {
                    cp.StartCap = LineCap.Round; cp.EndCap = LineCap.Round; cp.LineJoin = LineJoin.Round;
                    g.DrawLine(cp, box.X + 3.5f, box.Y + 8.2f, box.X + 6.8f, box.Y + 11.5f);
                    g.DrawLine(cp, box.X + 6.8f, box.Y + 11.5f, box.X + 12.5f, box.Y + 4.8f);
                }
            }
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
            using (SolidBrush tb = new SolidBrush(Palette.Ink))
                g.DrawString(Text ?? "", Font, tb, new RectangleF(24f, 0f, Width - 26f, Height), sf);
        }
    }

    class FlatProgress : Control
    {
        private float _ratio = 0f;
        public float Ratio { get { return _ratio; } set { _ratio = Math.Max(0f, Math.Min(1f, value)); Invalidate(); } }

        public FlatProgress()
        {
            Size = new Size(460, 6);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Palette.Bg);
            RectangleF tr = new RectangleF(0, 0, Width, Height);
            using (GraphicsPath tp = Gfx.RoundRect(tr, Height / 2f))
            using (SolidBrush tb = new SolidBrush(Palette.Border))
                g.FillPath(tb, tp);
            if (_ratio > 0.01f)
            {
                RectangleF fr = new RectangleF(0, 0, Math.Max(Height, Width * _ratio), Height);
                using (GraphicsPath fp = Gfx.RoundRect(fr, Height / 2f))
                using (SolidBrush fb = new SolidBrush(Palette.AccentBlue))
                    g.FillPath(fb, fp);
            }
        }
    }

    public class InstallOptions
    {
        public string InstallDir;
        public bool DesktopShortcut;
        public bool StartMenuShortcut;
        public bool ScanBackends;
        public bool LaunchAfter;
        public bool Silent;

        public static string DefaultDir()
        {
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(lad)) lad = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(lad, "Programs", "LoomC");
        }
    }

    public static class InstallEngine
    {
        public const string AppVersion = "1.1.2";

        private static readonly char[] UnsafeDirChars = new char[] { '&', '|', '<', '>', '^', '%', '"', '\r', '\n', '\0' };

        private static void ValidateInstallDir(string rawDir)
        {
            if (string.IsNullOrEmpty(rawDir) || rawDir.Trim().Length == 0)
            {
                throw new ArgumentException("安装目录不能为空。");
            }
            if (rawDir.IndexOfAny(UnsafeDirChars) >= 0)
            {
                throw new ArgumentException("安装目录包含不安全字符（& | < > ^ % \"），请更换常规路径。");
            }
            string full = Path.GetFullPath(rawDir).TrimEnd('\\');
            string root = (Path.GetPathRoot(full) ?? "").TrimEnd('\\');
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("禁止直接安装到盘符根目录（" + full + "\\），请选择子文件夹（例如 " + full + "\\LoomC）。");
            }
            Environment.SpecialFolder[] protectedFolders = new Environment.SpecialFolder[]
            {
                Environment.SpecialFolder.Windows,
                Environment.SpecialFolder.System,
                Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.UserProfile,
                Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyDocuments,
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.CommonApplicationData
            };
            for (int i = 0; i < protectedFolders.Length; i++)
            {
                string pf = Environment.GetFolderPath(protectedFolders[i]);
                if (!string.IsNullOrEmpty(pf) && string.Equals(full, pf.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("禁止直接安装到系统或用户根目录，请选择独立子文件夹（如 ...\\LoomC）。");
                }
            }
            if (Directory.Exists(full))
            {
                string[] entries = Directory.GetFileSystemEntries(full);
                if (entries.Length > 0 && !File.Exists(Path.Combine(full, "LoomC.exe")))
                {
                    throw new ArgumentException("目标目录非空且不包含 LoomC.exe，请选择空目录或独立子文件夹（例如 " + full + "\\LoomC）。");
                }
            }
        }

        private static void ProbeWritable(string dir)
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".loomc_write_probe_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            File.WriteAllText(probe, "ok", new UTF8Encoding(false));
            File.Delete(probe);
        }

        public static void RunInstall(InstallOptions opts, Action<float, string> onProgress)
        {
            if (opts == null)
            {
                throw new ArgumentException("安装选项无效。");
            }
            ValidateInstallDir(opts.InstallDir);
            string targetDir = Path.GetFullPath(opts.InstallDir).TrimEnd('\\');
            opts.InstallDir = targetDir;

            if (onProgress != null) onProgress(0.08f, "正在检查运行中的进程…");
            StopRunningLoomC(targetDir);

            if (onProgress != null) onProgress(0.18f, "正在校验目录权限…");
            ProbeWritable(targetDir);

            if (onProgress != null) onProgress(0.26f, "正在解压 LoomC 程序文件…");
            List<string> installedRelFiles = ExtractEmbeddedPayloadStaged(targetDir);

            if (onProgress != null) onProgress(0.55f, "正在写入卸载程序与系统注册信息…");
            WriteUninstallScriptAndRegistry(targetDir, installedRelFiles);

            if (onProgress != null) onProgress(0.74f, "正在创建快捷方式…");
            string exePath = Path.Combine(opts.InstallDir, "LoomC.exe");
            string icoPath = Path.Combine(opts.InstallDir, "loomc.ico");
            if (opts.DesktopShortcut)
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desktop, "LoomC.lnk"), exePath, opts.InstallDir, icoPath, "LoomC — 轻量零显存本地 AI 编排控制台");
            }
            if (opts.StartMenuShortcut)
            {
                string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LoomC");
                Directory.CreateDirectory(smDir);
                CreateShortcut(Path.Combine(smDir, "LoomC.lnk"), exePath, opts.InstallDir, icoPath, "LoomC — 轻量零显存本地 AI 编排控制台");
                CreateShortcut(Path.Combine(smDir, "卸载 LoomC.lnk"), Path.Combine(opts.InstallDir, "uninstall.cmd"), opts.InstallDir, icoPath, "卸载 LoomC");
            }

            if (opts.ScanBackends)
            {
                if (onProgress != null) onProgress(0.88f, "正在探测本机 AI 推理引擎…");
                BootstrapLocalBackends();
            }

            if (onProgress != null) onProgress(1.0f, "安装完成！");
        }

        private static void StopRunningLoomC(string installDir)
        {
            try
            {
                string normTarget = Path.GetFullPath(installDir).TrimEnd('\\').ToLowerInvariant();
                Process[] procs = Process.GetProcessesByName("LoomC");
                foreach (Process p in procs)
                {
                    try
                    {
                        string pPath = p.MainModule != null ? Path.GetDirectoryName(p.MainModule.FileName) : "";
                        if (!string.IsNullOrEmpty(pPath) && pPath.TrimEnd('\\').ToLowerInvariant() == normTarget)
                        {
                            try { p.CloseMainWindow(); } catch { }
                            if (!p.WaitForExit(1500))
                            {
                                p.Kill();
                                p.WaitForExit(3000);
                            }
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
        }

        private static List<string> ExtractEmbeddedPayloadStaged(string destDir)
        {
            string stageDir = Path.Combine(destDir, ".loomc_stage_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            List<string> relFiles = new List<string>();
            try
            {
                Directory.CreateDirectory(stageDir);
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("LoomC.payload.zip"))
                {
                    if (s == null) throw new InvalidOperationException("安装包内缺少嵌入式程序载荷 (LoomC.payload.zip)。");
                    string stageRoot = Path.GetFullPath(stageDir).TrimEnd('\\') + "\\";
                    using (ZipArchive zip = new ZipArchive(s, ZipArchiveMode.Read))
                    {
                        foreach (ZipArchiveEntry entry in zip.Entries)
                        {
                            string rel = entry.FullName.Replace('/', '\\').TrimStart('\\');
                            if (string.IsNullOrEmpty(rel)) continue;
                            string outPath = Path.GetFullPath(Path.Combine(stageDir, rel));
                            if (!outPath.StartsWith(stageRoot, StringComparison.OrdinalIgnoreCase)) continue;
                            if (rel.EndsWith("\\")) { Directory.CreateDirectory(outPath); continue; }
                            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                            using (Stream es = entry.Open())
                            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                es.CopyTo(fs);
                            }
                            relFiles.Add(rel);
                        }
                    }
                }

                foreach (string rel in relFiles)
                {
                    string src = Path.Combine(stageDir, rel);
                    string dst = Path.Combine(destDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    if (File.Exists(dst)) File.Delete(dst);
                    File.Move(src, dst);
                }
                return relFiles;
            }
            finally
            {
                try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
            }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir, string iconPath, string desc)
        {
            object shell = null;
            object sc = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                shell = Activator.CreateInstance(shellType);
                sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = sc.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
                if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { iconPath });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            catch { }
            finally
            {
                if (sc != null) { try { Marshal.FinalReleaseComObject(sc); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        private static void WriteUninstallScriptAndRegistry(string installDir, List<string> installedRelFiles)
        {
            string uninstCmd = Path.Combine(installDir, "uninstall.cmd");
            string manifestPath = Path.Combine(installDir, "install_manifest.txt");
            string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "LoomC.lnk");
            string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LoomC");

            string cleanDir = Path.GetFullPath(installDir).TrimEnd('\\');
            List<string> manifest = new List<string>();
            if (installedRelFiles != null)
            {
                foreach (string r in installedRelFiles)
                {
                    if (!string.IsNullOrEmpty(r)) manifest.Add(r);
                }
            }
            manifest.Add("install_manifest.txt");
            manifest.Add("uninstall.cmd");
            File.WriteAllLines(manifestPath, manifest.ToArray(), new UTF8Encoding(false));

            string psDir = cleanDir.Replace("'", "''");
            string psExe = Path.Combine(cleanDir, "LoomC.exe").Replace("'", "''");
            string psDesktop = desktopLnk.Replace("'", "''");
            string psSm = smDir.Replace("'", "''");
            string psManifest = manifestPath.Replace("'", "''");
            string psCleanup =
                "$ErrorActionPreference='SilentlyContinue';" +
                "Get-Process LoomC | Where-Object { $_.Path -eq '" + psExe + "' } | Stop-Process -Force;" +
                "if (Test-Path -LiteralPath '" + psDesktop + "') { Remove-Item -LiteralPath '" + psDesktop + "' -Force };" +
                "if (Test-Path -LiteralPath '" + psSm + "') { Remove-Item -LiteralPath '" + psSm + "' -Recurse -Force };" +
                "Start-Sleep -Seconds 2;" +
                "$root='" + psDir + "';" +
                "$m='" + psManifest + "';" +
                "if (Test-Path -LiteralPath $m) {" +
                "  $lines = Get-Content -LiteralPath $m -Encoding UTF8;" +
                "  foreach ($rel in $lines) {" +
                "    if ([string]::IsNullOrWhiteSpace($rel)) { continue };" +
                "    $p = [System.IO.Path]::GetFullPath((Join-Path $root $rel));" +
                "    if ($p.StartsWith($root + '\\', [System.StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $p -PathType Leaf)) { Remove-Item -LiteralPath $p -Force }" +
                "  }" +
                "};" +
                "Get-ChildItem -LiteralPath $root -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object { if ((Get-ChildItem -LiteralPath $_.FullName -Force).Count -eq 0) { Remove-Item -LiteralPath $_.FullName -Force } };" +
                "if ((Get-ChildItem -LiteralPath $root -Force).Count -eq 0) { Remove-Item -LiteralPath $root -Force }";
            string psEncoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psCleanup));

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("echo 正在卸载 LoomC...");
            sb.AppendLine("reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\LoomC\" /f >nul 2>&1");
            sb.AppendLine("start \"\" /b powershell.exe -NoProfile -WindowStyle Hidden -EncodedCommand " + psEncoded);
            sb.AppendLine("echo 卸载已启动，仅移除 LoomC 安装清单文件与快捷方式。用户数据仍保留在 %%LOCALAPPDATA%%\\LoomC。");
            File.WriteAllText(uninstCmd, sb.ToString(), new UTF8Encoding(false));

            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\LoomC"))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", "LoomC (LoomConsole)");
                        key.SetValue("DisplayVersion", AppVersion);
                        key.SetValue("Publisher", "LoomConsole Contributors");
                        key.SetValue("InstallLocation", installDir);
                        key.SetValue("DisplayIcon", Path.Combine(installDir, "loomc.ico"));
                        key.SetValue("UninstallString", "\"" + uninstCmd + "\"");
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Registry uninstall registration failed: " + ex.Message);
            }
        }

        private static void BootstrapLocalBackends()
        {
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(lad)) return;
            string dataDir = Path.Combine(lad, "LoomC");
            string backendJson = Path.Combine(dataDir, "backend.json");
            if (File.Exists(backendJson)) return;

            try
            {
                string[][] known = new string[][]
                {
                    new string[] { "ollama",   "Ollama",           "http://127.0.0.1:11434", "/api/tags",  "0" },
                    new string[] { "lmstudio", "LM Studio",        "http://127.0.0.1:1234",  "/v1/models", "0" },
                    new string[] { "basalt",   "Basalt",           "http://127.0.0.1:8001",  "/v1/status", "1" },
                    new string[] { "llamacpp", "llama.cpp Server", "http://127.0.0.1:8080",  "/v1/models", "0" },
                    new string[] { "vllm",     "vLLM / SGLang",    "http://127.0.0.1:8000",  "/v1/models", "0" },
                    new string[] { "jan",      "Jan Local Server", "http://127.0.0.1:1337",  "/v1/models", "0" },
                    new string[] { "tabby",    "TabbyAPI",         "http://127.0.0.1:5000",  "/v1/models", "0" }
                };

                Dictionary<string, object> found = new Dictionary<string, object>();
                string firstId = "";
                object lockObj = new object();
                using (System.Threading.CancellationTokenSource cts = new System.Threading.CancellationTokenSource(1200))
                using (HttpClientHandler h = new HttpClientHandler())
                {
                    h.UseProxy = false; h.Proxy = null;
                    using (HttpClient hc = new HttpClient(h))
                    {
                        hc.Timeout = TimeSpan.FromMilliseconds(900);
                        Task[] tasks = new Task[known.Length];
                        for (int i = 0; i < known.Length; i++)
                        {
                            string[] spec = known[i];
                            tasks[i] = Task.Run(delegate
                            {
                                try
                                {
                                    using (HttpResponseMessage r = hc.GetAsync(spec[2] + spec[3], cts.Token).GetAwaiter().GetResult())
                                    {
                                        if ((int)r.StatusCode >= 200 && (int)r.StatusCode < 500)
                                        {
                                            Dictionary<string, object> entry = new Dictionary<string, object>();
                                            entry["display_name"] = spec[1];
                                            entry["subtitle"] = spec[0];
                                            entry["engine"] = spec[0];
                                            entry["base_url"] = spec[2];
                                            entry["model_alias"] = "auto";
                                            entry["supports_reasoning_effort"] = (spec[4] == "1");
                                            entry["default_temperature"] = 0.3;
                                            lock (lockObj)
                                            {
                                                found[spec[0]] = entry;
                                                if (string.IsNullOrEmpty(firstId)) firstId = spec[0];
                                            }
                                        }
                                    }
                                }
                                catch { }
                            });
                        }
                        try { Task.WaitAll(tasks, 1600); } catch { }
                    }
                }
                Dictionary<string, object> foundSnapshot;
                string activeSnapshot;
                lock (lockObj)
                {
                    foundSnapshot = new Dictionary<string, object>(found);
                    activeSnapshot = firstId;
                }
                if (foundSnapshot.Count > 0)
                {
                    Directory.CreateDirectory(dataDir);
                    Dictionary<string, object> root = new Dictionary<string, object>();
                    root["version"] = 1; root["active"] = activeSnapshot; root["backends"] = foundSnapshot;
                    File.WriteAllText(backendJson, new JavaScriptSerializer().Serialize(root), new UTF8Encoding(false));
                }
            }
            catch { }
        }

        public static bool HasPython()
        {
            string pyWin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "py.exe");
            if (File.Exists(pyWin)) return true;
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = pathEnv.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string d = parts[i].Trim();
                if (d.Length == 0 || d.ToLowerInvariant().Contains("windowsapps")) continue;
                if (File.Exists(Path.Combine(d, "py.exe")) || File.Exists(Path.Combine(d, "python.exe"))) return true;
            }
            return false;
        }
    }

    class InstallerForm : Form
    {
        private TextBox _txtDir;
        private FlatCheck _chkDesktop, _chkStartMenu, _chkScan, _chkLaunch;
        private FlatProgress _progress;
        private Label _lblStatus, _lblPyHint;
        private FlatButton _btnInstall, _btnCancel, _btnBrowse;
        private bool _installing = false;
        private bool _done = false;
        private Image _markImg;
        private Icon _formIcon;

        public InstallerForm()
        {
            Text = "安装 LoomC · v" + InstallEngine.AppVersion;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 424);
            BackColor = Palette.Bg;
            Font = FlatButton.FontUi95;

            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("LoomC.mark.png"))
                    if (s != null)
                        using (Image tmp = Image.FromStream(s))
                            _markImg = new Bitmap(tmp);
                _formIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                Icon = _formIcon;
            }
            catch { }

            PictureBox logo = new PictureBox();
            logo.Size = new Size(36, 36);
            logo.Location = new Point(26, 22);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            if (_markImg != null) logo.Image = _markImg;
            Controls.Add(logo);

            Label title = new Label();
            title.Text = "LoomC (LoomConsole)";
            title.Font = FlatButton.FontTitle14Bold;
            title.ForeColor = Palette.Ink;
            title.Location = new Point(72, 18);
            title.Size = new Size(360, 26);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "轻量、零显存本地 AI 编排控制台 · 安装向导 v" + InstallEngine.AppVersion;
            sub.Font = FlatButton.FontUi9;
            sub.ForeColor = Palette.Muted;
            sub.Location = new Point(73, 45);
            sub.Size = new Size(420, 18);
            Controls.Add(sub);

            Label dirLbl = new Label();
            dirLbl.Text = "安装目录（无需管理员权限）";
            dirLbl.Font = FlatButton.FontUi9Bold;
            dirLbl.ForeColor = Palette.Ink;
            dirLbl.Location = new Point(26, 82);
            dirLbl.Size = new Size(300, 18);
            Controls.Add(dirLbl);

            RoundCard dirBox = new RoundCard { Location = new Point(26, 105), Size = new Size(390, 34), Radius = 9f, FillColor = Palette.FlatSurface };
            Controls.Add(dirBox);

            _txtDir = new TextBox();
            _txtDir.Text = InstallOptions.DefaultDir();
            _txtDir.BorderStyle = BorderStyle.None;
            _txtDir.BackColor = Palette.FlatSurface;
            _txtDir.ForeColor = Palette.Ink;
            _txtDir.Font = FlatButton.FontUi9;
            _txtDir.Location = new Point(10, 8);
            _txtDir.Size = new Size(370, 18);
            dirBox.Controls.Add(_txtDir);

            _btnBrowse = new FlatButton { Text = "浏览…", Location = new Point(424, 105), Size = new Size(70, 34), Radius = 9f };
            _btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = _txtDir.Text;
                    if (fbd.ShowDialog(this) == DialogResult.OK)
                    {
                        string picked = (fbd.SelectedPath ?? "").TrimEnd('\\');
                        string leaf = Path.GetFileName(picked);
                        _txtDir.Text = string.Equals(leaf, "LoomC", StringComparison.OrdinalIgnoreCase)
                            ? picked
                            : Path.Combine(picked, "LoomC");
                    }
                }
            };
            Controls.Add(_btnBrowse);

            RoundCard optCard = new RoundCard { Location = new Point(26, 152), Size = new Size(468, 128), Radius = 12f, FillColor = Palette.FlatSurface };
            Controls.Add(optCard);

            _chkDesktop = new FlatCheck("创建桌面快捷方式（LoomC）", true) { Location = new Point(14, 12) };
            _chkStartMenu = new FlatCheck("添加开始菜单快捷方式与卸载入口", true) { Location = new Point(14, 39) };
            _chkScan = new FlatCheck("安装时自动探测本机 AI 引擎（Ollama / LM Studio / Basalt 等）", true) { Location = new Point(14, 66) };
            _chkLaunch = new FlatCheck("安装完成后立即启动 LoomC", true) { Location = new Point(14, 93) };
            optCard.Controls.Add(_chkDesktop);
            optCard.Controls.Add(_chkStartMenu);
            optCard.Controls.Add(_chkScan);
            optCard.Controls.Add(_chkLaunch);

            _lblPyHint = new Label();
            bool hasPy = InstallEngine.HasPython();
            _lblPyHint.Text = hasPy
                ? "✓ 已检测到 Python 环境，安装后可一键接入所有 Agent MCP 协同。"
                : "✓ 已内置原生 --mcp 模式，无 Python 也可直接使用对话、工具与 Agent MCP 协同。";
            _lblPyHint.Font = FlatButton.FontUi85;
            _lblPyHint.ForeColor = Palette.Green;
            _lblPyHint.Location = new Point(26, 290);
            _lblPyHint.Size = new Size(468, 20);
            Controls.Add(_lblPyHint);

            _progress = new FlatProgress { Location = new Point(26, 322), Size = new Size(468, 6), Visible = false };
            Controls.Add(_progress);

            _lblStatus = new Label();
            _lblStatus.Text = "准备就绪，点击「立即安装」开始部署（约 1 秒）。";
            _lblStatus.Font = FlatButton.FontUi85;
            _lblStatus.ForeColor = Palette.Muted;
            _lblStatus.Location = new Point(26, 336);
            _lblStatus.Size = new Size(468, 20);
            Controls.Add(_lblStatus);

            Panel line = new Panel { BackColor = Palette.BorderSubtle, Location = new Point(26, 364), Size = new Size(468, 1) };
            Controls.Add(line);

            _btnCancel = new FlatButton { Text = "取消", Location = new Point(304, 376), Size = new Size(86, 34), Radius = 9f };
            _btnCancel.Click += delegate { if (!_installing) Close(); };
            Controls.Add(_btnCancel);

            _btnInstall = new FlatButton
            {
                Text = "立即安装",
                Location = new Point(398, 376),
                Size = new Size(96, 34),
                Radius = 9f,
                FillColor = Palette.Primary,
                HoverColor = Palette.PrimaryHover,
                PressColor = Palette.PrimaryPress,
                BorderColor = Color.Transparent,
                TextColor = Color.White
            };
            _btnInstall.Font = FlatButton.FontUi95Bold;
            _btnInstall.Click += async delegate
            {
                try { await OnInstallOrFinishAsync(); }
                catch (ObjectDisposedException) { }
                catch (Exception) { }
            };
            Controls.Add(_btnInstall);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_installing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyDwmCaption(Handle);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_markImg != null) { _markImg.Dispose(); _markImg = null; }
                if (_formIcon != null) { _formIcon.Dispose(); _formIcon = null; }
            }
            base.Dispose(disposing);
        }

        private async Task OnInstallOrFinishAsync()
        {
            if (_done)
            {
                if (_chkLaunch.Checked)
                {
                    string exe = Path.Combine(_txtDir.Text.Trim(), "LoomC.exe");
                    if (File.Exists(exe))
                    {
                        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _txtDir.Text.Trim() }); } catch { }
                    }
                }
                Close();
                return;
            }
            if (_installing) return;
            string dir = (_txtDir.Text ?? "").Trim();
            if (string.IsNullOrEmpty(dir)) { _lblStatus.ForeColor = Palette.Red; _lblStatus.Text = "请选择有效的安装目录。"; return; }

            _installing = true;
            _btnInstall.Enabled = false;
            _btnCancel.Enabled = false;
            _btnBrowse.Enabled = false;
            _txtDir.Enabled = false;
            _progress.Visible = true;
            _lblStatus.ForeColor = Palette.Ink;

            InstallOptions opts = new InstallOptions
            {
                InstallDir = dir,
                DesktopShortcut = _chkDesktop.Checked,
                StartMenuShortcut = _chkStartMenu.Checked,
                ScanBackends = _chkScan.Checked,
                LaunchAfter = _chkLaunch.Checked,
                Silent = false
            };

            try
            {
                await Task.Run(delegate
                {
                    InstallEngine.RunInstall(opts, delegate(float r, string msg)
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            try
                            {
                                BeginInvoke((MethodInvoker)delegate
                                {
                                    if (!IsDisposed) { _progress.Ratio = r; _lblStatus.Text = msg; }
                                });
                            }
                            catch (ObjectDisposedException) { }
                            catch (InvalidOperationException) { }
                        }
                    });
                });
                if (IsDisposed) return;
                _done = true;
                _lblStatus.ForeColor = Palette.Green;
                _lblStatus.Text = "安装成功！首次打开将自动弹出 Agent 接入向导。";
                _btnInstall.Text = _chkLaunch.Checked ? "启动 LoomC" : "完成";
                _btnInstall.Enabled = true;
                _btnCancel.Text = "关闭";
                _btnCancel.Enabled = true;
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _lblStatus.ForeColor = Palette.Red;
                _lblStatus.Text = "安装失败：" + ex.Message;
                _btnInstall.Enabled = true;
                _btnCancel.Enabled = true;
                _btnBrowse.Enabled = true;
                _txtDir.Enabled = true;
            }
            finally
            {
                _installing = false;
            }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            InstallOptions opts = new InstallOptions
            {
                InstallDir = InstallOptions.DefaultDir(),
                DesktopShortcut = true,
                StartMenuShortcut = true,
                ScanBackends = true,
                LaunchAfter = true,
                Silent = false
            };

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? "";
                    if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("/S", StringComparison.OrdinalIgnoreCase)) opts.Silent = true;
                    else if (a.Equals("--no-launch", StringComparison.OrdinalIgnoreCase)) opts.LaunchAfter = false;
                    else if (a.Equals("--no-desktop", StringComparison.OrdinalIgnoreCase)) opts.DesktopShortcut = false;
                    else if (a.Equals("--no-startmenu", StringComparison.OrdinalIgnoreCase)) opts.StartMenuShortcut = false;
                    else if (a.Equals("--no-scan", StringComparison.OrdinalIgnoreCase)) opts.ScanBackends = false;
                    else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)) opts.InstallDir = a.Substring(6).Trim().Trim('"');
                }
            }

            if (opts.Silent)
            {
                try
                {
                    InstallEngine.RunInstall(opts, null);
                    if (opts.LaunchAfter)
                    {
                        string exe = Path.Combine(opts.InstallDir, "LoomC.exe");
                        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = opts.InstallDir });
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    try { Console.Error.WriteLine("[LoomCSetup] Install failed: " + ex.Message); } catch { }
                    return 1;
                }
            }

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm());
            return 0;
        }
    }
}
