using System.Runtime.InteropServices;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

/// <summary>
/// Displays a non-activating, click-through border frame on screen to show the exact capture target bounds.
/// </summary>
public static class Win32TargetHighlighter
{
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint LWA_COLORKEY = 0x01;
    private const int WM_PAINT = 0x000F;
    private const int WM_TIMER = 0x0113;
    private const int WM_DESTROY = 0x0002;
    private const int PS_SOLID = 0;

    private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public NativeMethods.POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public nint hdc;
        public int fErase;
        public NativeMethods.RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, nint hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(nint hWnd, nuint uIDEvent);

    [DllImport("user32.dll")]
    private static extern nint BeginPaint(nint hWnd, out PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(nint hWnd, ref PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    private static extern int FillRect(nint hDC, ref NativeMethods.RECT lprc, nint hbr);

    [DllImport("gdi32.dll")]
    private static extern nint CreateSolidBrush(uint crColor);

    [DllImport("gdi32.dll")]
    private static extern nint CreatePen(int iStyle, int cWidth, uint color);

    [DllImport("gdi32.dll")]
    private static extern bool Rectangle(nint hdc, int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern nint GetStockObject(int i);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    public static void FlashBounds(PixelRect bounds, int durationMs = 1400)
    {
        if (bounds.IsEmpty) return;

        var thread = new Thread(() => ShowOverlay(bounds, durationMs));
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    private static void ShowOverlay(PixelRect bounds, int durationMs)
    {
        const uint transparentKey = 0x00FF00FF; // Magenta color key
        nint hInst = GetModuleHandleW(null);
        string className = $"ScrollCaptureHighlight_{Guid.NewGuid():N}";

        WndProcDelegate wndProc = (hWnd, msg, wParam, lParam) =>
        {
            switch (msg)
            {
                case WM_TIMER:
                    KillTimer(hWnd, 1);
                    DestroyWindow(hWnd);
                    return 0;

                case WM_PAINT:
                    nint hdc = BeginPaint(hWnd, out var ps);
                    var keyBrush = CreateSolidBrush(transparentKey);
                    var full = new NativeMethods.RECT { Left = 0, Top = 0, Right = bounds.Width, Bottom = bounds.Height };
                    FillRect(hdc, ref full, keyBrush);
                    NativeMethods.DeleteObject(keyBrush);

                    var pen = CreatePen(PS_SOLID, 6, 0x00F8BD38); // BGR for #38BDF8 cyan
                    var oldPen = NativeMethods.SelectObject(hdc, pen);
                    var oldBrush = NativeMethods.SelectObject(hdc, GetStockObject(5 /* NULL_BRUSH */));
                    Rectangle(hdc, 2, 2, bounds.Width - 2, bounds.Height - 2);
                    NativeMethods.SelectObject(hdc, oldBrush);
                    NativeMethods.SelectObject(hdc, oldPen);
                    NativeMethods.DeleteObject(pen);

                    EndPaint(hWnd, ref ps);
                    return 0;

                case WM_DESTROY:
                    PostQuitMessage(0);
                    return 0;
            }
            return DefWindowProcW(hWnd, msg, wParam, lParam);
        };

        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
            hInstance = hInst,
            lpszClassName = className
        };

        if (RegisterClassExW(ref wc) == 0) return;

        try
        {
            nint hwnd = CreateWindowExW(
                NativeMethods.WS_EX_LAYERED | WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
                className,
                "TargetHighlight",
                NativeMethods.WS_POPUP | NativeMethods.WS_VISIBLE,
                bounds.X, bounds.Y, bounds.Width, bounds.Height,
                0, 0, hInst, 0);

            if (hwnd == 0) return;

            SetLayeredWindowAttributes(hwnd, transparentKey, 255, LWA_COLORKEY);
            SetTimer(hwnd, 1, (uint)Math.Max(300, durationMs), 0);

            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        finally
        {
            UnregisterClassW(className, hInst);
            GC.KeepAlive(wndProc);
        }
    }
}
