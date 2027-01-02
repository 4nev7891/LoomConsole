using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace LoomC
{
    /// <summary>
    /// 当系统缺少 WebP 解码器（WIC 组件）时抛出。
    /// </summary>
    public sealed class WebpCodecMissingException : Exception
    {
        public WebpCodecMissingException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// 通过原生 Windows WIC (windowscodecs.dll) 解码 .webp 图片。
    /// 仅使用轻量级 COM Interop，不依赖任何第三方 DLL。
    /// </summary>
    public static class WicWebpDecoder
    {
        // ---- WIC HRESULT 错误码 ----
        public const int WINCODEC_ERR_COMPONENTNOTFOUND = unchecked((int)0x88982F50);
        public const int WINCODEC_ERR_UNKNOWNIMAGEFORMAT = unchecked((int)0x88982F07);

        private const string FriendlyMissingMessage =
            "当前系统缺少 WebP 解码器，无法读取 .webp 图片。请前往 Microsoft Store 免费安装「WebP 图像扩展」(WebP Image Extensions) 后重试。";

        // ---- CLSID / IID ----
        private static readonly Guid CLSID_WICImagingFactory = new Guid("CACAF262-9370-4615-A13B-9F5539DA4C0A");
        private static readonly Guid IID_IWICImagingFactory = new Guid("EC5EC8A9-C395-4314-9C77-54D7A935FF70");
        private static readonly Guid GUID_WICPixelFormat32bppPBGRA = new Guid("6FDDC324-4E03-4BFE-B185-3D77768DC910");

        // ---- WIC 常量 ----
        private const int WICDecodeMetadataCacheOnLoad = 1;
        private const int WICBitmapDitherTypeNone = 0;
        private const int WICBitmapPaletteTypeCustom = 0;

        // ---- 尺寸安全上限 ----
        private const int MaxBitmapSide = 32768;

        // ---- 单元测试可观测：本次解码调用中释放的 COM 对象数量 ----
        private static int _lastReleasedComCount;

        /// <summary>最近一次解码调用中通过 SafeReleaseCom 释放的 COM 对象数量。</summary>
        public static int LastReleasedComCount
        {
            get { return _lastReleasedComCount; }
            private set { _lastReleasedComCount = value; }
        }

        /// <summary>判断路径是否为 .webp（大小写不敏感）。</summary>
        public static bool IsWebpPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = Path.GetExtension(path);
            return string.Equals(ext, ".webp", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>检查数据是否带有 RIFF/WEBP 魔数（至少 12 字节）。</summary>
        public static bool HasWebpMagic(byte[] data)
        {
            if (data == null || data.Length < 12)
            {
                return false;
            }
            if (data[0] != (byte)'R' || data[1] != (byte)'I' || data[2] != (byte)'F' || data[3] != (byte)'F')
            {
                return false;
            }
            if (data[8] != (byte)'W' || data[9] != (byte)'E' || data[10] != (byte)'B' || data[11] != (byte)'P')
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// 从磁盘文件解码 .webp。文件以只读方式一次性读入内存后立即关闭，
        /// 因此磁盘文件不会被 WIC 锁定。
        /// </summary>
        public static Bitmap DecodeFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                throw new FileNotFoundException("WebP 文件不存在。", filePath);
            }

            byte[] data;
            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length;
                const long MaxWebpFileBytes = 50L * 1024 * 1024;
                if (len <= 0 || len > MaxWebpFileBytes)
                {
                    throw new IOException("WebP 文件为空或超过 50 MiB 上限。");
                }
                data = new byte[(int)len];
                int offset = 0;
                while (offset < data.Length)
                {
                    int read = fs.Read(data, offset, data.Length - offset);
                    if (read <= 0)
                    {
                        break;
                    }
                    offset += read;
                }
                if (offset != data.Length)
                {
                    Array.Resize(ref data, offset);
                }
            }

            return DecodeBytes(data);
        }

        /// <summary>
        /// 从内存字节解码 .webp，返回 32bpp PArgb 的独立 Bitmap。
        /// </summary>
        public static Bitmap DecodeBytes(byte[] data)
        {
            if (data == null || data.Length < 12)
            {
                throw new ArgumentException("无效的 WebP 数据。", "data");
            }

            LastReleasedComCount = 0;

            IWICImagingFactory factory = null;
            IStream comStream = null;
            IWICBitmapDecoder decoder = null;
            IWICBitmapFrameDecode frame = null;
            IWICFormatConverter converter = null;
            Bitmap bmp = null;

            try
            {
                Type factoryType = Type.GetTypeFromCLSID(CLSID_WICImagingFactory);
                if (factoryType == null)
                {
                    throw new WebpCodecMissingException(FriendlyMissingMessage, null);
                }
                factory = (IWICImagingFactory)Activator.CreateInstance(factoryType);

                CreateStreamOnHGlobal(data, out comStream);

                int hr = factory.CreateDecoderFromStream(comStream, IntPtr.Zero, WICDecodeMetadataCacheOnLoad, out decoder);
                Marshal.ThrowExceptionForHR(hr);
                hr = decoder.GetFrame(0, out frame);
                Marshal.ThrowExceptionForHR(hr);

                hr = factory.CreateFormatConverter(out converter);
                Marshal.ThrowExceptionForHR(hr);

                Guid targetFormat = GUID_WICPixelFormat32bppPBGRA;
                hr = converter.Initialize((IWICBitmapSource)frame, ref targetFormat, WICBitmapDitherTypeNone, IntPtr.Zero, 0.0, WICBitmapPaletteTypeCustom);
                Marshal.ThrowExceptionForHR(hr);

                uint width;
                uint height;
                hr = converter.GetSize(out width, out height);
                Marshal.ThrowExceptionForHR(hr);

                const long MaxWebpPixels = 64L * 1024 * 1024;
                if (width == 0 || height == 0 || width > MaxBitmapSide || height > MaxBitmapSide || (long)width * (long)height > MaxWebpPixels)
                {
                    throw new InvalidOperationException("WebP 图片尺寸无效或超出限制。");
                }

                bmp = new Bitmap((int)width, (int)height, PixelFormat.Format32bppPArgb);
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, (int)width, (int)height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    ulong bufSize = (ulong)(uint)bd.Stride * (ulong)(uint)bd.Height;
                    if (bufSize == 0 || bufSize > uint.MaxValue)
                    {
                        throw new InvalidOperationException("WebP 像素缓冲区大小溢出。");
                    }
                    hr = converter.CopyPixels(IntPtr.Zero, (uint)bd.Stride, (uint)bufSize, bd.Scan0);
                    Marshal.ThrowExceptionForHR(hr);
                }
                finally
                {
                    bmp.UnlockBits(bd);
                }

                return bmp;
            }
            catch (COMException cex)
            {
                if (cex.ErrorCode == WINCODEC_ERR_COMPONENTNOTFOUND || cex.ErrorCode == WINCODEC_ERR_UNKNOWNIMAGEFORMAT)
                {
                    if (bmp != null)
                    {
                        bmp.Dispose();
                        bmp = null;
                    }
                    throw new WebpCodecMissingException(FriendlyMissingMessage, cex);
                }

                if (bmp != null)
                {
                    bmp.Dispose();
                    bmp = null;
                }
                throw;
            }
            catch
            {
                if (bmp != null)
                {
                    bmp.Dispose();
                    bmp = null;
                }
                throw;
            }
            finally
            {
                SafeReleaseCom(converter);
                SafeReleaseCom(frame);
                SafeReleaseCom(decoder);
                SafeReleaseCom(comStream);
                SafeReleaseCom(factory);
            }
        }

        /// <summary>
        /// 使用 ole32!CreateStreamOnHGlobal 创建 IStream。
        /// 分配一块 HGlobal 内存并写入数据；CreateStreamOnHGlobal 成功后由 comStream 负责释放该内存。
        /// </summary>
        private static void CreateStreamOnHGlobal(byte[] data, out IStream comStream)
        {
            IntPtr hGlobal = Marshal.AllocHGlobal(data.Length);
            bool ownedByStream = false;
            try
            {
                Marshal.Copy(data, 0, hGlobal, data.Length);

                IntPtr streamPtr;
                int hr = CreateStreamOnHGlobal(hGlobal, true, out streamPtr);
                if (hr != 0)
                {
                    throw Marshal.GetExceptionForHR(hr);
                }
                ownedByStream = true;
                try
                {
                    comStream = (IStream)Marshal.GetObjectForIUnknown(streamPtr);
                }
                finally
                {
                    if (streamPtr != IntPtr.Zero)
                    {
                        Marshal.Release(streamPtr);
                    }
                }
            }
            catch
            {
                if (!ownedByStream && hGlobal != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(hGlobal);
                }
                throw;
            }
        }

        [DllImport("ole32.dll", SetLastError = false)]
        private static extern int CreateStreamOnHGlobal(IntPtr hGlobal, bool fDeleteOnRelease, out IntPtr ppstm);

        /// <summary>安全释放 COM 对象（仅当对象非空且确实是 RCW 时）。</summary>
        private static void SafeReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try
                {
                    Marshal.FinalReleaseComObject(obj);
                    LastReleasedComCount = LastReleasedComCount + 1;
                }
                catch
                {
                    // 释放失败不应影响主流程
                }
            }
        }
    }

    // =====================================================================
    // 轻量级 WIC COM 接口定义（vtable 顺序严格对应 windowscodecs.h）
    // =====================================================================

    [ComImport]
    [Guid("EC5EC8A9-C395-4314-9C77-54D7A935FF70")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICImagingFactory
    {
        // 1. CreateDecoderFromFilename
        [PreserveSig]
        int CreateDecoderFromFilename(
            [MarshalAs(UnmanagedType.LPWStr)] string wzFilename,
            ref Guid pguidVendor,
            int dwOptions,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIDecoder);

        // 2. CreateDecoderFromStream
        [PreserveSig]
        int CreateDecoderFromStream(
            IStream pStream,
            IntPtr pguidVendor,
            int dwOptions,
            out IWICBitmapDecoder ppIDecoder);

        // 3. CreateDecoderFromFileHandle
        [PreserveSig]
        int CreateDecoderFromFileHandle(
            IntPtr hFile,
            ref Guid pguidVendor,
            int dwOptions,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIDecoder);

        // 4. CreateComponentInfo
        [PreserveSig]
        int CreateComponentInfo(
            ref Guid clsidComponent,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIComponentInfo);

        // 5. CreateDecoder
        [PreserveSig]
        int CreateDecoder(
            ref Guid clsidDecoder,
            ref Guid pguidVendor,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIDecoder);

        // 6. CreateEncoder
        [PreserveSig]
        int CreateEncoder(
            ref Guid clsidEncoder,
            ref Guid pguidVendor,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIEncoder);

        // 7. CreatePalette
        [PreserveSig]
        int CreatePalette(
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIPalette);

        // 8. CreateFormatConverter
        [PreserveSig]
        int CreateFormatConverter(
            out IWICFormatConverter ppIFormatConverter);
    }

    [ComImport]
    [Guid("9EDDE9E7-8DEE-47EA-99DF-E6FAF2ED44BF")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapDecoder
    {
        // 1. QueryCapability
        [PreserveSig]
        int QueryCapability(
            ref Guid guidContainerFormat,
            ref Guid pguidVendor,
            int dwOptions,
            [MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszVendorSpecificInfo,
            uint cImageFormats,
            IntPtr pguidFormat,
            IntPtr sizeOffset_x,
            IntPtr sizeOffset_y);

        // 2. Initialize
        [PreserveSig]
        int Initialize(
            IStream pIStream,
            int dwDecodeOptions);

        // 3. GetContainerFormat
        [PreserveSig]
        int GetContainerFormat(
            out Guid pguidContainerFormat);

        // 4. GetDecoderInfo
        [PreserveSig]
        int GetDecoderInfo(
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIDecoderInfo);

        // 5. CopyPalette
        [PreserveSig]
        int CopyPalette(
            IntPtr pIPalette);

        // 6. GetMetadataQueryReader
        [PreserveSig]
        int GetMetadataQueryReader(
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIMetadataQueryReader);

        // 7. GetPreview
        [PreserveSig]
        int GetPreview(
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIBitmapSource);

        // 8. GetColorContexts
        [PreserveSig]
        int GetColorContexts(
            uint cCount,
            IntPtr ppIColorContexts,
            out uint puActualCount);

        // 9. GetThumbnail
        [PreserveSig]
        int GetThumbnail(
            uint cx,
            uint cy,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIThumbnail);

        // 10. GetFrameCount
        [PreserveSig]
        int GetFrameCount(
            out uint pFrameCount);

        // 11. GetFrame
        [PreserveSig]
        int GetFrame(
            uint index,
            out IWICBitmapFrameDecode ppIFrame);
    }

    [ComImport]
    [Guid("00000120-A8F2-4877-BA0A-FD2B6645FB94")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapSource
    {
        // 1. GetSize
        [PreserveSig]
        int GetSize(
            out uint puiWidth,
            out uint puiHeight);

        // 2. GetPixelFormat
        [PreserveSig]
        int GetPixelFormat(
            out Guid pPixelFormat);

        // 3. GetResolution
        [PreserveSig]
        int GetResolution(
            out double pDpiX,
            out double pDpiY);

        // 4. CopyPalette
        [PreserveSig]
        int CopyPalette(
            IntPtr pIPalette);

        // 5. CopyPixels
        [PreserveSig]
        int CopyPixels(
            IntPtr prc,
            uint cbStride,
            uint cbBufferSize,
            IntPtr pbBuffer);
    }

    [ComImport]
    [Guid("3B16811B-6A43-4EC9-A813-3D930C13B940")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapFrameDecode
    {
        // 继承自 IWICBitmapSource 的 5 个槽位（必须按顺序重新声明）
        [PreserveSig]
        int GetSize(
            out uint puiWidth,
            out uint puiHeight);

        [PreserveSig]
        int GetPixelFormat(
            out Guid pPixelFormat);

        [PreserveSig]
        int GetResolution(
            out double pDpiX,
            out double pDpiY);

        [PreserveSig]
        int CopyPalette(
            IntPtr pIPalette);

        [PreserveSig]
        int CopyPixels(
            IntPtr prc,
            uint cbStride,
            uint cbBufferSize,
            IntPtr pbBuffer);

        // IWICBitmapFrameDecode 自身槽位
        [PreserveSig]
        int GetMetadataQueryReader(
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIMetadataQueryReader);

        [PreserveSig]
        int GetColorContexts(
            uint cCount,
            IntPtr ppIColorContexts,
            out uint puActualCount);

        [PreserveSig]
        int GetThumbnail(
            uint cx,
            uint cy,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppIThumbnail);
    }

    [ComImport]
    [Guid("00000301-A8F2-4877-BA0A-FD2B6645FB94")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICFormatConverter
    {
        // 继承自 IWICBitmapSource 的 5 个槽位（必须按顺序重新声明）
        [PreserveSig]
        int GetSize(
            out uint puiWidth,
            out uint puiHeight);

        [PreserveSig]
        int GetPixelFormat(
            out Guid pPixelFormat);

        [PreserveSig]
        int GetResolution(
            out double pDpiX,
            out double pDpiY);

        [PreserveSig]
        int CopyPalette(
            IntPtr pIPalette);

        [PreserveSig]
        int CopyPixels(
            IntPtr prc,
            uint cbStride,
            uint cbBufferSize,
            IntPtr pbBuffer);

        // 6. Initialize
        [PreserveSig]
        int Initialize(
            IWICBitmapSource pISource,
            ref Guid dstFormat,
            int dither,
            IntPtr pIPalette,
            double alphaThresholdPercent,
            int paletteTranslate);

        // 7. CanConvert
        [PreserveSig]
        int CanConvert(
            ref Guid srcPixelFormat,
            ref Guid dstPixelFormat,
            [MarshalAs(UnmanagedType.Bool)] out bool pfCanConvert);
    }
}