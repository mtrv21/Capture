using System.Runtime.InteropServices;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

/// <summary>
/// Full-virtual-screen semi-transparent Win32 overlay for selecting a rectangular screen region.
/// </summary>
public static class Win32RegionSelector
{
    private const int WM_PAINT = 0x000F;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_DESTROY = 0x0002;
    private const int VK_ESCAPE = 0x1B;
    private const uint LWA_ALPHA = 0x02;
    private const uint IDC_CROSS = 32515;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, nint hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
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
    private static extern nint LoadCursorW(nint hInstance, nint lpCursorName);

    [DllImport("user32.dll")]
    private static extern nint SetCapture(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(nint hWnd, nint lpRect, bool bErase);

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

    public static Task<PixelRect?> SelectRegionAsync()
    {
        var tcs = new TaskCompletionSource<PixelRect?>();

        var thread = new Thread(() =>
        {
            try
            {
                var result = RunModalSelector();
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        return tcs.Task;
    }

    private static PixelRect? RunModalSelector()
    {
        int vx = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int vy = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int vw = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int vh = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

        nint hInst = GetModuleHandleW(null);
        string className = $"ScrollCaptureRegionOverlay_{Guid.NewGuid():N}";

        bool dragging = false;
        int startX = 0, startY = 0, currX = 0, currY = 0;
        PixelRect? selected = null;

        WndProcDelegate wndProc = (hWnd, msg, wParam, lParam) =>
        {
            switch (msg)
            {
                case WM_KEYDOWN when wParam == VK_ESCAPE:
                    selected = null;
                    DestroyWindow(hWnd);
                    return 0;

                case WM_RBUTTONDOWN:
                    selected = null;
                    DestroyWindow(hWnd);
                    return 0;

                case WM_LBUTTONDOWN:
                    dragging = true;
                    startX = (short)(lParam.ToInt64() & 0xFFFF);
                    startY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    currX = startX;
                    currY = startY;
                    SetCapture(hWnd);
                    InvalidateRect(hWnd, 0, true);
                    return 0;

                case WM_MOUSEMOVE when dragging:
                    currX = (short)(lParam.ToInt64() & 0xFFFF);
                    currY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    InvalidateRect(hWnd, 0, true);
                    return 0;

                case WM_LBUTTONUP when dragging:
                    dragging = false;
                    ReleaseCapture();
                    currX = (short)(lParam.ToInt64() & 0xFFFF);
                    currY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

                    int x = Math.Min(startX, currX) + vx;
                    int y = Math.Min(startY, currY) + vy;
                    int w = Math.Abs(currX - startX);
                    int h = Math.Abs(currY - startY);
                    if (w >= 24 && h >= 24)
                    {
                        selected = new PixelRect(x, y, w, h);
                    }
                    DestroyWindow(hWnd);
                    return 0;

                case WM_PAINT:
                    nint hdc = BeginPaint(hWnd, out var ps);
                    var bgBrush = CreateSolidBrush(0x00181210);
                    var fullRect = new NativeMethods.RECT { Left = 0, Top = 0, Right = vw, Bottom = vh };
                    FillRect(hdc, ref fullRect, bgBrush);
                    NativeMethods.DeleteObject(bgBrush);

                    if (dragging)
                    {
                        int rx1 = Math.Min(startX, currX);
                        int ry1 = Math.Min(startY, currY);
                        int rx2 = Math.Max(startX, currX);
                        int ry2 = Math.Max(startY, currY);

                        var selBrush = CreateSolidBrush(0x00554422);
                        var selRect = new NativeMethods.RECT { Left = rx1, Top = ry1, Right = rx2, Bottom = ry2 };
                        FillRect(hdc, ref selRect, selBrush);
                        NativeMethods.DeleteObject(selBrush);

                        var pen = CreatePen(PS_SOLID, 3, 0x00FFCC33);
                        var oldPen = NativeMethods.SelectObject(hdc, pen);
                        var oldBrush = NativeMethods.SelectObject(hdc, GetStockObject(5 /* NULL_BRUSH */));
                        Rectangle(hdc, rx1, ry1, rx2, ry2);
                        NativeMethods.SelectObject(hdc, oldBrush);
                        NativeMethods.SelectObject(hdc, oldPen);
                        NativeMethods.DeleteObject(pen);
                    }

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
            hCursor = LoadCursorW(0, (nint)IDC_CROSS),
            lpszClassName = className
        };

        if (RegisterClassExW(ref wc) == 0)
            return null;

        try
        {
            nint hwnd = CreateWindowExW(
                NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW,
                className,
                "RegionSelector",
                NativeMethods.WS_POPUP | NativeMethods.WS_VISIBLE,
                vx, vy, vw, vh,
                0, 0, hInst, 0);

            if (hwnd == 0)
                return null;

            SetLayeredWindowAttributes(hwnd, 0, 115, LWA_ALPHA);
            NativeMethods.SetForegroundWindow(hwnd);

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

        return selected;
    }
}
