using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;

namespace LoomC
{
    public class ChatAttachment
    {
        public string Path;
        public string Name;
        public string Kind;
        public long SizeBytes;
        public string MimeType;
        public string MetaText;
        public bool IsTemp;

        public string ToDisplayBadge()
        {
            if (Kind == "image")
            {
                return "\u56FE\u7247 " + Name;
            }
            if (Kind == "office")
            {
                return "\u6587\u6863 " + Name;
            }
            return Name;
        }
    }

    public static class AttachmentProcessor
    {
        private static readonly string[] ImageExtensions = new string[]
        {
            ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"
        };

        private static readonly string[] OfficeExtensions = new string[]
        {
            ".docx", ".xlsx", ".pptx"
        };

        public static bool IsImagePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            for (int i = 0; i < ImageExtensions.Length; i++)
            {
                if (ext == ImageExtensions[i])
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsOfficePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            for (int i = 0; i < OfficeExtensions.Length; i++)
            {
                if (ext == OfficeExtensions[i])
                {
                    return true;
                }
            }
            return false;
        }

        private const long MaxImageFileBytes = 50L * 1024 * 1024;
        private const long MaxImagePixels = 64L * 1024 * 1024;

        public static Image LoadImageSafe(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("图片文件不存在", path);
            }
            FileInfo fi = new FileInfo(path);
            if (fi.Length <= 0 || fi.Length > MaxImageFileBytes)
            {
                throw new IOException("图片文件为空或超过 50 MiB 安全上限。");
            }
            bool isWebp = WicWebpDecoder.IsWebpPath(path);
            if (!isWebp)
            {
                try
                {
                    byte[] hdr = new byte[12];
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        if (fs.Read(hdr, 0, 12) == 12 && WicWebpDecoder.HasWebpMagic(hdr))
                        {
                            isWebp = true;
                        }
                    }
                }
                catch { }
            }
            if (isWebp)
            {
                return WicWebpDecoder.DecodeFile(path);
            }
            Image img = Image.FromFile(path);
            if ((long)img.Width * (long)img.Height > MaxImagePixels)
            {
                img.Dispose();
                throw new InvalidOperationException("图片像素总数超出安全上限（64M 像素）。");
            }
            return img;
        }

        public static bool HasClipboardWebpOrImageFile()
        {
            try
            {
                if (Clipboard.ContainsImage()) return true;
                if (Clipboard.ContainsData("image/webp")) return true;
                if (Clipboard.ContainsFileDropList())
                {
                    System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
                    if (files != null && files.Count > 0)
                    {
                        for (int i = 0; i < files.Count; i++)
                        {
                            if (IsImagePath(files[i])) return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static ChatAttachment CreateFromPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            ChatAttachment att = new ChatAttachment();
            att.Path = path;
            att.Name = Path.GetFileName(path);
            att.IsTemp = false;

            FileInfo fi = new FileInfo(path);
            att.SizeBytes = fi.Length;

            string ext = Path.GetExtension(path).ToLowerInvariant();

            if (IsImagePath(path))
            {
                att.Kind = "image";
                att.MimeType = GetImageMimeType(ext);
                using (Image img = LoadImageSafe(path))
                {
                    att.MetaText = img.Width.ToString() + "x" + img.Height.ToString();
                }
            }
            else if (IsOfficePath(path))
            {
                att.Kind = "office";
                att.MimeType = GetOfficeMimeType(ext);
                att.MetaText = FormatFileSize(att.SizeBytes);
            }
            else
            {
                att.Kind = "binary";
                att.MimeType = "application/octet-stream";
                att.MetaText = FormatFileSize(att.SizeBytes);
            }

            return att;
        }

        public static ChatAttachment SaveClipboardImage()
        {
            // 1) 资源管理器复制的 .webp 或图片文件（Ctrl+V 粘贴）
            if (!Clipboard.ContainsImage() && Clipboard.ContainsFileDropList())
            {
                System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
                if (files != null)
                {
                    for (int i = 0; i < files.Count; i++)
                    {
                        if (IsImagePath(files[i]) && File.Exists(files[i]))
                        {
                            return CreateFromPath(files[i]);
                        }
                    }
                }
            }

            // 2) 剪贴板直接包含原始 image/webp 流
            if (!Clipboard.ContainsImage() && Clipboard.ContainsData("image/webp"))
            {
                using (MemoryStream webpMs = Clipboard.GetData("image/webp") as MemoryStream)
                {
                    if (webpMs != null)
                    {
                        byte[] raw = webpMs.ToArray();
                        if (WicWebpDecoder.HasWebpMagic(raw))
                        {
                            using (Bitmap decoded = WicWebpDecoder.DecodeBytes(raw))
                            {
                                string wName = "LoomC_paste_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
                                string wPath = Path.Combine(Path.GetTempPath(), wName);
                                decoded.Save(wPath, ImageFormat.Png);
                                ChatAttachment watt = new ChatAttachment();
                                watt.Path = wPath;
                                watt.Name = wName;
                                watt.Kind = "image";
                                watt.MimeType = "image/png";
                                watt.IsTemp = true;
                                watt.SizeBytes = new FileInfo(wPath).Length;
                                watt.MetaText = decoded.Width.ToString() + "x" + decoded.Height.ToString();
                                return watt;
                            }
                        }
                    }
                }
            }

            if (!Clipboard.ContainsImage())
            {
                return null;
            }

            Image img = Clipboard.GetImage();
            if (img == null)
            {
                return null;
            }

            string fileName = "LoomC_paste_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
            string tempPath = Path.Combine(Path.GetTempPath(), fileName);
            int imgW;
            int imgH;

            try
            {
                imgW = img.Width;
                imgH = img.Height;
                img.Save(tempPath, ImageFormat.Png);
            }
            finally
            {
                img.Dispose();
            }

            ChatAttachment att = new ChatAttachment();
            att.Path = tempPath;
            att.Name = fileName;
            att.Kind = "image";
            att.MimeType = "image/png";
            att.IsTemp = true;
            att.SizeBytes = new FileInfo(tempPath).Length;
            att.MetaText = imgW.ToString() + "x" + imgH.ToString();

            return att;
        }

        public static string EncodeImageDataUrl(string path, int maxSide)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            string ext = Path.GetExtension(path).ToLowerInvariant();
            bool isPng = (ext == ".png");

            if (isPng)
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Length < 250 * 1024)
                {
                    using (Image img = LoadImageSafe(path))
                    {
                        if (img.RawFormat.Equals(ImageFormat.Png) && img.Width <= maxSide && img.Height <= maxSide)
                        {
                            byte[] bytes = File.ReadAllBytes(path);
                            string b64 = Convert.ToBase64String(bytes);
                            return "data:image/png;base64," + b64;
                        }
                    }
                }
            }

            using (Image original = LoadImageSafe(path))
            {
                int srcW = original.Width;
                int srcH = original.Height;
                int dstW = srcW;
                int dstH = srcH;

                if (srcW > maxSide || srcH > maxSide)
                {
                    float ratio = (float)srcW / (float)srcH;
                    if (srcW >= srcH)
                    {
                        dstW = maxSide;
                        dstH = (int)(maxSide / ratio);
                    }
                    else
                    {
                        dstH = maxSide;
                        dstW = (int)(maxSide * ratio);
                    }
                    if (dstW < 1) { dstW = 1; }
                    if (dstH < 1) { dstH = 1; }
                }

                using (Bitmap resized = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(resized))
                    {
                        g.Clear(Color.White);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.DrawImage(original, 0, 0, dstW, dstH);
                    }

                    ImageCodecInfo jpegCodec = GetImageCodecInfo("image/jpeg");
                    using (MemoryStream ms = new MemoryStream())
                    {
                        if (jpegCodec != null)
                        {
                            using (EncoderParameters ep = new EncoderParameters(1))
                            {
                                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)85);
                                resized.Save(ms, jpegCodec, ep);
                            }
                        }
                        else
                        {
                            resized.Save(ms, ImageFormat.Jpeg);
                        }
                        byte[] jpegBytes = ms.ToArray();
                        string b64 = Convert.ToBase64String(jpegBytes);
                        return "data:image/jpeg;base64," + b64;
                    }
                }
            }
        }

        public static string ExtractTextContent(string path, int maxChars)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            string ext = Path.GetExtension(path).ToLowerInvariant();
            string raw = null;

            try
            {
                if (ext == ".docx")
                {
                    raw = ExtractDocxText(path, maxChars);
                }
                else if (ext == ".xlsx")
                {
                    raw = ExtractXlsxText(path, maxChars);
                }
                else if (ext == ".pptx")
                {
                    raw = ExtractPptxText(path, maxChars);
                }
                else
                {
                    raw = TryReadAsText(path);
                }
            }
            catch
            {
                raw = null;
            }

            if (raw == null)
            {
                string name = Path.GetFileName(path);
                long size = new FileInfo(path).Length;
                return "[\u4E8C\u8FDB\u5236\u6587\u4EF6: " + name + ", " + FormatFileSize(size) + "]";
            }

            int total = raw.Length;
            if (total > maxChars)
            {
                raw = raw.Substring(0, maxChars) + "\n... [\u5DF2\u622A\u65AD\uFF0C\u539F\u6587\u5171 " + total.ToString() + " \u5B57\u7B26]";
            }

            return raw;
        }

        private const long MaxOoxmlEntryBytes = 16 * 1024 * 1024; // 16MB 单条上限
        private const long MaxOoxmlTotalBytes = 32 * 1024 * 1024; // 32MB 总解压预算防累积 Zip Bomb
        private const int MaxOoxmlEntries = 200;

        private static XDocument LoadXmlSafe(Stream entryStream, ref long remainingBytes)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[16384];
                long total = 0;
                int n;
                while ((n = entryStream.Read(buf, 0, buf.Length)) > 0)
                {
                    total += n;
                    remainingBytes -= n;
                    if (total > MaxOoxmlEntryBytes)
                    {
                        throw new InvalidDataException("OOXML XML entry exceeds 16 MiB safety limit");
                    }
                    if (remainingBytes < 0)
                    {
                        throw new InvalidDataException("OOXML archive exceeds 32 MiB cumulative decompression limit");
                    }
                    ms.Write(buf, 0, n);
                }
                ms.Position = 0;
                XmlReaderSettings settings = new XmlReaderSettings();
                settings.DtdProcessing = DtdProcessing.Prohibit;
                settings.XmlResolver = null;
                settings.MaxCharactersInDocument = MaxOoxmlEntryBytes;
                settings.MaxCharactersFromEntities = 1024;
                using (XmlReader xr = XmlReader.Create(ms, settings))
                {
                    return XDocument.Load(xr);
                }
            }
        }

        private static string ExtractDocxText(string path, int maxChars)
        {
            StringBuilder sb = new StringBuilder();
            long budget = MaxOoxmlTotalBytes;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                ZipArchiveEntry entry = archive.GetEntry("word/document.xml");
                if (entry == null)
                {
                    return null;
                }

                using (Stream entryStream = entry.Open())
                {
                    XDocument doc = LoadXmlSafe(entryStream, ref budget);
                    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

                    IEnumerable<XElement> paragraphs = doc.Descendants(w + "p");
                    foreach (XElement p in paragraphs)
                    {
                        if (maxChars > 0 && sb.Length > maxChars) break;
                        IEnumerable<XElement> textNodes = p.Descendants(w + "t");
                        StringBuilder paraSb = new StringBuilder();
                        foreach (XElement t in textNodes)
                        {
                            paraSb.Append(t.Value);
                        }
                        if (paraSb.Length > 0)
                        {
                            sb.Append(paraSb.ToString());
                            sb.Append("\n");
                        }
                    }
                }
            }
            return sb.ToString();
        }

        private static string ExtractXlsxText(string path, int maxChars)
        {
            StringBuilder sb = new StringBuilder();
            long budget = MaxOoxmlTotalBytes;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                List<string> sharedStrings = new List<string>();
                ZipArchiveEntry ssEntry = archive.GetEntry("xl/sharedStrings.xml");
                if (ssEntry != null)
                {
                    using (Stream ssStream = ssEntry.Open())
                    {
                        XDocument ssDoc = LoadXmlSafe(ssStream, ref budget);
                        if (ssDoc.Root != null)
                        {
                            XNamespace ns = ssDoc.Root.Name.Namespace;
                            IEnumerable<XElement> siElements = ssDoc.Root.Elements(ns + "si");
                            foreach (XElement si in siElements)
                            {
                                IEnumerable<XElement> tElements = si.Descendants(ns + "t");
                                StringBuilder valSb = new StringBuilder();
                                foreach (XElement t in tElements)
                                {
                                    valSb.Append(t.Value);
                                }
                                sharedStrings.Add(valSb.ToString());
                            }
                        }
                    }
                }

                List<ZipArchiveEntry> sheetEntries = new List<ZipArchiveEntry>();
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (entry.FullName.StartsWith("xl/worksheets/sheet") && entry.FullName.EndsWith(".xml"))
                    {
                        sheetEntries.Add(entry);
                        if (sheetEntries.Count >= MaxOoxmlEntries) break;
                    }
                }
                sheetEntries.Sort(delegate(ZipArchiveEntry a, ZipArchiveEntry b)
                {
                    return ExtractEntryIndex(a.FullName).CompareTo(ExtractEntryIndex(b.FullName));
                });

                foreach (ZipArchiveEntry entry in sheetEntries)
                {
                    if (maxChars > 0 && sb.Length > maxChars) break;
                    if (budget <= 0) break;
                    using (Stream sheetStream = entry.Open())
                    {
                        XDocument sheetDoc = LoadXmlSafe(sheetStream, ref budget);
                        if (sheetDoc.Root == null) continue;
                        XNamespace ws = sheetDoc.Root.Name.Namespace;

                        IEnumerable<XElement> rows = sheetDoc.Descendants(ws + "row");
                        foreach (XElement row in rows)
                        {
                            if (maxChars > 0 && sb.Length > maxChars) break;
                            IEnumerable<XElement> cells = row.Elements(ws + "c");
                            StringBuilder rowSb = new StringBuilder();
                            foreach (XElement cell in cells)
                            {
                                string cellType = (string)cell.Attribute("t");
                                XElement vElement = cell.Element(ws + "v");
                                string cellValue = "";

                                if (vElement != null)
                                {
                                    if (cellType == "s")
                                    {
                                        int idx;
                                        if (int.TryParse(vElement.Value, out idx) && idx >= 0 && idx < sharedStrings.Count)
                                        {
                                            cellValue = sharedStrings[idx];
                                        }
                                    }
                                    else
                                    {
                                        cellValue = vElement.Value;
                                    }
                                }
                                else
                                {
                                    IEnumerable<XElement> inlineStr = cell.Descendants(ws + "t");
                                    StringBuilder isSb = new StringBuilder();
                                    foreach (XElement t in inlineStr)
                                    {
                                        isSb.Append(t.Value);
                                    }
                                    cellValue = isSb.ToString();
                                }

                                if (rowSb.Length > 0)
                                {
                                    rowSb.Append("\t");
                                }
                                rowSb.Append(cellValue);
                            }
                            if (rowSb.Length > 0)
                            {
                                sb.Append(rowSb.ToString());
                                sb.Append("\n");
                            }
                        }
                    }
                }
            }
            return sb.ToString();
        }

        private static int ExtractEntryIndex(string name)
        {
            int end = name.LastIndexOf(".xml", StringComparison.OrdinalIgnoreCase);
            if (end <= 0) return int.MaxValue;
            int start = end - 1;
            while (start >= 0 && char.IsDigit(name[start])) start--;
            int num;
            if (start + 1 < end && int.TryParse(name.Substring(start + 1, end - start - 1), out num))
                return num;
            return int.MaxValue;
        }

        private static string ExtractPptxText(string path, int maxChars)
        {
            StringBuilder sb = new StringBuilder();
            long budget = MaxOoxmlTotalBytes;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                List<ZipArchiveEntry> slideEntries = new List<ZipArchiveEntry>();
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (entry.FullName.StartsWith("ppt/slides/slide") && entry.FullName.EndsWith(".xml"))
                    {
                        slideEntries.Add(entry);
                        if (slideEntries.Count >= MaxOoxmlEntries) break;
                    }
                }

                slideEntries.Sort(delegate(ZipArchiveEntry a, ZipArchiveEntry b)
                {
                    return ExtractEntryIndex(a.FullName).CompareTo(ExtractEntryIndex(b.FullName));
                });

                foreach (ZipArchiveEntry entry in slideEntries)
                {
                    if (maxChars > 0 && sb.Length > maxChars) break;
                    if (budget <= 0) break;
                    using (Stream slideStream = entry.Open())
                    {
                        XDocument slideDoc = LoadXmlSafe(slideStream, ref budget);
                        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";

                        IEnumerable<XElement> paragraphs = slideDoc.Descendants(a + "p");
                        foreach (XElement p in paragraphs)
                        {
                            if (maxChars > 0 && sb.Length > maxChars) break;
                            IEnumerable<XElement> textNodes = p.Descendants(a + "t");
                            StringBuilder paraSb = new StringBuilder();
                            foreach (XElement t in textNodes)
                            {
                                paraSb.Append(t.Value);
                            }
                            if (paraSb.Length > 0)
                            {
                                sb.Append(paraSb.ToString());
                                sb.Append("\n");
                            }
                        }
                    }
                }
            }
            return sb.ToString();
        }

        private static string TryReadAsText(string path)
        {
            const int maxReadBytes = 256 * 1024;
            byte[] buf;
            int bytesRead;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                int toRead = (int)Math.Min(fs.Length, maxReadBytes);
                buf = new byte[toRead];
                bytesRead = 0;
                while (bytesRead < toRead)
                {
                    int n = fs.Read(buf, bytesRead, toRead - bytesRead);
                    if (n <= 0) break;
                    bytesRead += n;
                }
            }
            int probeLen = Math.Min(bytesRead, 2048);
            for (int i = 0; i < probeLen; i++)
            {
                if (buf[i] == 0)
                {
                    return null;
                }
            }
            try
            {
                return new UTF8Encoding(false, true).GetString(buf, 0, bytesRead);
            }
            catch
            {
                try { return Encoding.GetEncoding(936).GetString(buf, 0, bytesRead); }
                catch { return Encoding.UTF8.GetString(buf, 0, bytesRead); }
            }
        }

        private static string GetImageMimeType(string ext)
        {
            switch (ext)
            {
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".webp": return "image/webp";
                case ".bmp": return "image/bmp";
                case ".gif": return "image/gif";
                default: return "image/*";
            }
        }

        private static string GetOfficeMimeType(string ext)
        {
            switch (ext)
            {
                case ".docx": return "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
                case ".xlsx": return "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
                case ".pptx": return "application/vnd.openxmlformats-officedocument.presentationml.presentation";
                default: return "application/octet-stream";
            }
        }

        private static string FormatFileSize(long bytes)
        {
            if (bytes < 1024)
            {
                return bytes.ToString() + " B";
            }
            else if (bytes < 1024 * 1024)
            {
                return (bytes / 1024.0).ToString("F1") + " KB";
            }
            else if (bytes < 1024 * 1024 * 1024)
            {
                return (bytes / (1024.0 * 1024.0)).ToString("F1") + " MB";
            }
            else
            {
                return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("F1") + " GB";
            }
        }

        private static ImageCodecInfo GetImageCodecInfo(string mimeType)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            foreach (ImageCodecInfo codec in codecs)
            {
                if (codec.MimeType == mimeType)
                {
                    return codec;
                }
            }
            return null;
        }
    }

    class AttachmentStripControl : Control
    {
        private List<ChatAttachment> _items;
        private List<Bitmap> _thumbnails;
        private int _hoverCloseIndex;
        private Rectangle[] _closeRects;

        public event Action<int> RemoveRequested;

        public AttachmentStripControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            _items = new List<ChatAttachment>();
            _thumbnails = new List<Bitmap>();
            _hoverCloseIndex = -1;
            _closeRects = new Rectangle[0];
        }

        public int DesiredHeight
        {
            get { return _items.Count > 0 ? 38 : 0; }
        }

        public void SetAttachments(List<ChatAttachment> items)
        {
            DisposeThumbnails();

            if (items == null)
            {
                _items = new List<ChatAttachment>();
            }
            else
            {
                _items = new List<ChatAttachment>(items);
            }

            _thumbnails = new List<Bitmap>();
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Kind == "image" && !string.IsNullOrEmpty(_items[i].Path) && File.Exists(_items[i].Path))
                {
                    try
                    {
                        using (Image src = AttachmentProcessor.LoadImageSafe(_items[i].Path))
                        {
                            Bitmap thumb = new Bitmap(24, 24, PixelFormat.Format32bppArgb);
                            using (Graphics g = Graphics.FromImage(thumb))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.SmoothingMode = SmoothingMode.HighQuality;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                g.DrawImage(src, new Rectangle(0, 0, 24, 24));
                            }
                            _thumbnails.Add(thumb);
                        }
                    }
                    catch
                    {
                        _thumbnails.Add(null);
                    }
                }
                else
                {
                    _thumbnails.Add(null);
                }
            }

            _hoverCloseIndex = -1;
            RecalculateLayout();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int newHover = -1;
            for (int i = 0; i < _closeRects.Length; i++)
            {
                if (_closeRects[i].Contains(e.Location))
                {
                    newHover = i;
                    break;
                }
            }
            if (newHover != _hoverCloseIndex)
            {
                _hoverCloseIndex = newHover;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverCloseIndex != -1)
            {
                _hoverCloseIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                for (int i = 0; i < _closeRects.Length; i++)
                {
                    if (_closeRects[i].Contains(e.Location))
                    {
                        if (RemoveRequested != null)
                        {
                            RemoveRequested(i);
                        }
                        break;
                    }
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Gfx.ResolveParentBg(this, Palette.FlatSurface));

            if (_items.Count == 0)
            {
                return;
            }

            int chipY = 5;
            int chipH = 28;
            int radius = 8;
            int x = 2;

            _closeRects = new Rectangle[_items.Count];

            for (int i = 0; i < _items.Count; i++)
            {
                ChatAttachment att = _items[i];
                string badge = att.ToDisplayBadge();
                if (badge.Length > 22) badge = badge.Substring(0, 20) + "…";

                int textWidth = UiText.MeasureWidth(g, badge, UiFonts.Tiny);
                int iconArea = 18;
                int closeArea = 16;
                int padding = 8;
                int chipW = padding + iconArea + 4 + textWidth + 6 + closeArea + 4;

                if (x + chipW > Width - 4)
                {
                    break;
                }

                Rectangle chipRect = new Rectangle(x, chipY, chipW, chipH);

                using (GraphicsPath path = CreateRoundedRectPath(chipRect, radius))
                using (SolidBrush fillBrush = new SolidBrush(Palette.Surface))
                using (Pen borderPen = new Pen(Palette.Border, 1f))
                {
                    g.FillPath(fillBrush, path);
                    g.DrawPath(borderPen, path);
                }

                int contentX = x + padding;

                if (att.Kind == "image" && i < _thumbnails.Count && _thumbnails[i] != null)
                {
                    Rectangle thumbRect = new Rectangle(contentX, chipY + (chipH - 20) / 2, 20, 20);
                    using (GraphicsPath thumbPath = CreateRoundedRectPath(thumbRect, 4))
                    {
                        System.Drawing.Drawing2D.GraphicsState state = g.Save();
                        g.SetClip(thumbPath);
                        g.DrawImage(_thumbnails[i], thumbRect);
                        g.Restore(state);
                    }
                    contentX += 20 + 5;
                }
                else
                {
                    RectangleF iconRect = new RectangleF(contentX, chipY + (chipH - 13) / 2f, 13, 13);
                    UiIcons.Draw(g, UiIcon.FileTask, iconRect, Palette.Muted);
                    contentX += 16 + 3;
                }

                UiText.Draw(g, badge, UiFonts.Tiny, new RectangleF(contentX, chipY, textWidth + 2, chipH),
                    Palette.Ink, StringAlignment.Near, StringAlignment.Center, true);

                contentX += textWidth + 4;

                Rectangle closeRect = new Rectangle(contentX, chipY + (chipH - 16) / 2, 16, 16);
                _closeRects[i] = closeRect;

                bool isHovered = (_hoverCloseIndex == i);
                Color closeColor = isHovered ? Palette.RedDot : Palette.Muted;
                UiIcons.Draw(g, UiIcon.Close, new RectangleF(closeRect.X + 3, closeRect.Y + 3, 10, 10), closeColor);

                x += chipW + 6;
            }
        }

        private void RecalculateLayout()
        {
            _closeRects = new Rectangle[_items.Count];
            for (int i = 0; i < _closeRects.Length; i++)
            {
                _closeRects[i] = Rectangle.Empty;
            }
        }

        private void DisposeThumbnails()
        {
            if (_thumbnails != null)
            {
                for (int i = 0; i < _thumbnails.Count; i++)
                {
                    if (_thumbnails[i] != null)
                    {
                        _thumbnails[i].Dispose();
                        _thumbnails[i] = null;
                    }
                }
                _thumbnails.Clear();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeThumbnails();
            }
            base.Dispose(disposing);
        }

        private static GraphicsPath CreateRoundedRectPath(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            if (d > rect.Width) { d = rect.Width; }
            if (d > rect.Height) { d = rect.Height; }
            if (d < 1) { d = 1; }

            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}