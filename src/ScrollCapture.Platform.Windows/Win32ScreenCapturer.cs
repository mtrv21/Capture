using System.Runtime.InteropServices;
using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

public sealed class Win32ScreenCapturer : IScreenCapturer
{
    public CaptureFrameResult CaptureRegion(PixelRect screenRect, nint preferredWindowHandle = 0)
    {
        if (screenRect.IsEmpty)
        {
            return new CaptureFrameResult(false, ErrorCode: "INVALID_BOUNDS", ErrorMessage: "Capture bounds are empty.");
        }

        if (preferredWindowHandle != 0 && (!NativeMethods.IsWindow(preferredWindowHandle) || NativeMethods.IsIconic(preferredWindowHandle)))
        {
            return new CaptureFrameResult(false, ErrorCode: "TARGET_LOST", ErrorMessage: "Target window is closed or minimized.");
        }

        nint hdcScreen = NativeMethods.GetDC(0);
        if (hdcScreen == 0)
        {
            return new CaptureFrameResult(false, ErrorCode: "DC_FAILED", ErrorMessage: "Could not acquire screen device context.");
        }

        nint hdcMem = 0;
        nint hBitmap = 0;
        nint oldObj = 0;

        try
        {
            hdcMem = NativeMethods.CreateCompatibleDC(hdcScreen);
            if (hdcMem == 0)
            {
                return new CaptureFrameResult(false, ErrorCode: "DC_FAILED", ErrorMessage: "Could not create compatible DC.");
            }

            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = screenRect.Width,
                    biHeight = -screenRect.Height, // Top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeMethods.BI_RGB
                }
            };

            hBitmap = NativeMethods.CreateDIBSection(hdcMem, ref bmi, NativeMethods.DIB_RGB_COLORS, out nint bitsPtr, 0, 0);
            if (hBitmap == 0 || bitsPtr == 0)
            {
                return new CaptureFrameResult(false, ErrorCode: "DIB_FAILED", ErrorMessage: "Could not allocate DIB section.");
            }

            oldObj = NativeMethods.SelectObject(hdcMem, hBitmap);

            bool ok = NativeMethods.BitBlt(
                hdcMem,
                0,
                0,
                screenRect.Width,
                screenRect.Height,
                hdcScreen,
                screenRect.X,
                screenRect.Y,
                NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);

            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                return new CaptureFrameResult(false, ErrorCode: "BITBLT_FAILED", ErrorMessage: $"BitBlt failed with Win32 error {err}.");
            }

            int byteCount = screenRect.Width * screenRect.Height * 4;
            var pixels = new byte[byteCount];
            Marshal.Copy(bitsPtr, pixels, 0, byteCount);

            // Force opaque alpha channel (GDI BitBlt can leave alpha at 0 on some windows).
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }

            return new CaptureFrameResult(true, new RawImage(screenRect.Width, screenRect.Height, pixels));
        }
        finally
        {
            if (oldObj != 0 && hdcMem != 0) NativeMethods.SelectObject(hdcMem, oldObj);
            if (hBitmap != 0) NativeMethods.DeleteObject(hBitmap);
            if (hdcMem != 0) NativeMethods.DeleteDC(hdcMem);
            NativeMethods.ReleaseDC(0, hdcScreen);
        }
    }
}
