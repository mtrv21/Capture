using System.Runtime.InteropServices;
using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

public sealed class Win32ClipboardService : IClipboardService
{
    private readonly IImageCodec _codec;

    public Win32ClipboardService(IImageCodec codec)
    {
        _codec = codec;
    }

    public bool SetImage(RawImage image, byte[]? pngBytes = null)
    {
        pngBytes ??= _codec.EncodePng(image);

        if (!NativeMethods.OpenClipboard(0))
            return false;

        try
        {
            NativeMethods.EmptyClipboard();

            // 1. Set "PNG" format for modern apps (Teams, Slack, Discord, browsers, Office)
            uint pngFormat = NativeMethods.RegisterClipboardFormatW("PNG");
            if (pngFormat != 0)
            {
                SetGlobalBytes(pngFormat, pngBytes);
            }

            // 2. Set CF_DIB (bottom-up 32bpp BGRA) for universal compatibility (Paint, Snipping Tool, legacy apps)
            var dibBytes = BuildBottomUpDib(image);
            bool dibOk = SetGlobalBytes(NativeMethods.CF_DIB, dibBytes);

            return dibOk;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private static bool SetGlobalBytes(uint format, byte[] data)
    {
        nint hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (nuint)data.Length);
        if (hGlobal == 0) return false;

        nint ptr = NativeMethods.GlobalLock(hGlobal);
        if (ptr == 0)
        {
            NativeMethods.GlobalFree(hGlobal);
            return false;
        }

        try
        {
            Marshal.Copy(data, 0, ptr, data.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(hGlobal);
        }

        if (NativeMethods.SetClipboardData(format, hGlobal) == 0)
        {
            NativeMethods.GlobalFree(hGlobal);
            return false;
        }

        // Clipboard owns hGlobal after SetClipboardData succeeds.
        return true;
    }

    private static byte[] BuildBottomUpDib(RawImage image)
    {
        int headerSize = Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>();
        int rowBytes = image.Width * 4;
        int pixelSize = rowBytes * image.Height;
        var dib = new byte[headerSize + pixelSize];

        var header = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)headerSize,
            biWidth = image.Width,
            biHeight = image.Height, // positive = bottom-up DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = NativeMethods.BI_RGB,
            biSizeImage = (uint)pixelSize
        };

        nint tmp = Marshal.AllocHGlobal(headerSize);
        try
        {
            Marshal.StructureToPtr(header, tmp, false);
            Marshal.Copy(tmp, dib, 0, headerSize);
        }
        finally
        {
            Marshal.FreeHGlobal(tmp);
        }

        for (int y = 0; y < image.Height; y++)
        {
            int srcOffset = (image.Height - 1 - y) * image.Stride;
            int dstOffset = headerSize + y * rowBytes;
            Buffer.BlockCopy(image.Pixels, srcOffset, dib, dstOffset, rowBytes);
        }

        return dib;
    }
}
