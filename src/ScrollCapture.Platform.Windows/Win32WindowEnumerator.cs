using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

public sealed class Win32WindowEnumerator : IWindowEnumerator
{
    private const int UIA_ScrollPatternId = 10004;
    private const int UIA_IsScrollPatternAvailablePropertyId = 30041;
    private const int UIA_BoundingRectanglePropertyId = 30001;
    private const int UIA_NamePropertyId = 30005;
    private const int UIA_AutomationIdPropertyId = 30011;

    public IReadOnlyList<WindowInfo> GetOpenWindows(nint excludeHandle = 0)
    {
        var result = new List<WindowInfo>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (hWnd == excludeHandle) return true;
            if (!IsCapturableWindow(hWnd)) return true;

            var info = BuildWindowInfo(hWnd);
            if (info is not null)
            {
                result.Add(info);
            }
            return true;
        }, 0);

        return result;
    }

    public WindowInfo? GetWindowAtPoint(int screenX, int screenY, nint excludeHandle = 0)
    {
        var pt = new NativeMethods.POINT { X = screenX, Y = screenY };
        nint child = NativeMethods.WindowFromPoint(pt);
        if (child == 0) return null;

        nint root = NativeMethods.GetAncestor(child, 2 /* GA_ROOT */);
        if (root == 0) root = child;
        if (root == excludeHandle || !IsCapturableWindow(root)) return null;

        return BuildWindowInfo(root);
    }

    public bool IsWindowValid(nint windowHandle)
    {
        return windowHandle != 0 &&
               NativeMethods.IsWindow(windowHandle) &&
               NativeMethods.IsWindowVisible(windowHandle) &&
               !NativeMethods.IsIconic(windowHandle);
    }

    public PixelRect GetVirtualScreenBounds()
    {
        int x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int w = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int h = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        return new PixelRect(x, y, w, h);
    }

    public IReadOnlyList<ScrollableRegionInfo> DetectScrollableAreas(nint windowHandle)
    {
        var regions = new List<ScrollableRegionInfo>();
        if (windowHandle == 0 || !NativeMethods.IsWindow(windowHandle))
            return regions;

        try
        {
            var uia = (IUIAutomation)new CUIAutomationClass();
            var root = uia.ElementFromHandle(windowHandle);
            if (root is null) return regions;

            var cond = uia.CreatePropertyCondition(UIA_IsScrollPatternAvailablePropertyId, true);
            var matches = root.FindAll(TreeScope.TreeScope_Subtree, cond);
            if (matches is null) return regions;

            int count = Math.Min(matches.Length, 20);
            for (int i = 0; i < count; i++)
            {
                var el = matches.GetElement(i);
                var rectObj = el.GetCurrentPropertyValue(UIA_BoundingRectanglePropertyId);
                if (rectObj is double[] arr && arr.Length == 4)
                {
                    int rx = (int)Math.Round(arr[0]);
                    int ry = (int)Math.Round(arr[1]);
                    int rw = (int)Math.Round(arr[2]);
                    int rh = (int)Math.Round(arr[3]);
                    if (rw < 180 || rh < 180) continue;

                    var rect = new PixelRect(rx, ry, rw, rh);
                    if (regions.Any(r => r.Bounds == rect)) continue;

                    string name = el.GetCurrentPropertyValue(UIA_NamePropertyId) as string ?? string.Empty;
                    string autoId = el.GetCurrentPropertyValue(UIA_AutomationIdPropertyId) as string ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = string.IsNullOrWhiteSpace(autoId) ? $"Scrollable #{regions.Count + 1}" : autoId;
                    }

                    regions.Add(new ScrollableRegionInfo(name.Trim(), autoId.Trim(), rect));
                }
            }
        }
        catch
        {
            // UI Automation can fail on protected or non-UIA windows; return whatever we found.
        }

        // Order largest first so the main content pane is first.
        return regions
            .OrderByDescending(r => (long)r.Bounds.Width * r.Bounds.Height)
            .ToList();
    }

    private static bool IsCapturableWindow(nint hWnd)
    {
        if (!NativeMethods.IsWindowVisible(hWnd)) return false;
        if (NativeMethods.GetWindow(hWnd, NativeMethods.GW_OWNER) != 0) return false;

        int exStyle = NativeMethods.GetWindowLongW(hWnd, NativeMethods.GWL_EXSTYLE);
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return false;

        if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;

        int len = NativeMethods.GetWindowTextLengthW(hWnd);
        if (len <= 0) return false;

        return true;
    }

    private static WindowInfo? BuildWindowInfo(nint hWnd)
    {
        int len = NativeMethods.GetWindowTextLengthW(hWnd);
        var sb = new StringBuilder(len + 2);
        NativeMethods.GetWindowTextW(hWnd, sb, sb.Capacity);
        string title = sb.ToString().Trim();
        if (string.IsNullOrEmpty(title)) return null;

        var classSb = new StringBuilder(128);
        NativeMethods.GetClassNameW(hWnd, classSb, classSb.Capacity);
        string cls = classSb.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow")
            return null;

        var bounds = GetExtendedBounds(hWnd);
        if (bounds.Width < 40 || bounds.Height < 40) return null;

        var clientBounds = GetClientScreenBounds(hWnd, bounds);

        NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
        string procName = "app";
        bool isElevated = false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            procName = proc.ProcessName;
            isElevated = IsProcessElevated(pid);
        }
        catch
        {
            // Access denied can indicate an elevated/protected process.
            isElevated = true;
        }

        return new WindowInfo(
            hWnd,
            title,
            procName,
            bounds,
            clientBounds,
            NativeMethods.IsIconic(hWnd),
            isElevated);
    }

    private static PixelRect GetExtendedBounds(nint hWnd)
    {
        if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeMethods.RECT dwmRect, Marshal.SizeOf<NativeMethods.RECT>()) == 0)
        {
            return new PixelRect(dwmRect.Left, dwmRect.Top, dwmRect.Right - dwmRect.Left, dwmRect.Bottom - dwmRect.Top);
        }

        NativeMethods.GetWindowRect(hWnd, out var rect);
        return new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    private static PixelRect GetClientScreenBounds(nint hWnd, PixelRect fallback)
    {
        if (!NativeMethods.GetClientRect(hWnd, out var client))
            return fallback;

        var topLeft = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(hWnd, ref topLeft))
            return fallback;

        int w = client.Right - client.Left;
        int h = client.Bottom - client.Top;
        return w > 20 && h > 20 ? new PixelRect(topLeft.X, topLeft.Y, w, h) : fallback;
    }

    public static bool IsProcessElevated(uint pid)
    {
        nint hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == 0) return true; // If we cannot open even for limited query, treat as elevated.
        try
        {
            if (!NativeMethods.OpenProcessToken(hProc, NativeMethods.TOKEN_QUERY, out nint hToken))
                return false;
            try
            {
                if (NativeMethods.GetTokenInformation(hToken, NativeMethods.TokenElevation, out int elevated, sizeof(int), out _))
                {
                    return elevated != 0;
                }
                return false;
            }
            finally
            {
                NativeMethods.CloseHandle(hToken);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(hProc);
        }
    }

    public static bool IsCurrentProcessElevated()
    {
        return IsProcessElevated((uint)Environment.ProcessId);
    }

    #region Minimal UIAutomation COM Interop

    private enum TreeScope
    {
        TreeScope_Subtree = 7
    }

    [ComImport, Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")]
    private class CUIAutomationClass { }

    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        int CompareElements(IUIAutomationElement el1, IUIAutomationElement el2);
        int CompareRuntimeIds(int[] runtimeId1, int[] runtimeId2);
        IUIAutomationElement GetRootElement();
        IUIAutomationElement ElementFromHandle(nint hwnd);
        IUIAutomationElement ElementFromPoint(NativeMethods.POINT pt);
        IUIAutomationElement GetFocusedElement();
        IUIAutomationElement GetRootElementBuildCache(nint cacheRequest);
        IUIAutomationElement ElementFromHandleBuildCache(nint hwnd, nint cacheRequest);
        IUIAutomationElement ElementFromPointBuildCache(NativeMethods.POINT pt, nint cacheRequest);
        IUIAutomationElement GetFocusedElementBuildCache(nint cacheRequest);
        nint CreateTreeWalker(nint pCondition);
        nint get_ControlViewWalker();
        nint get_ContentViewWalker();
        nint get_RawViewWalker();
        nint get_RawViewCondition();
        nint get_ControlViewCondition();
        nint get_ContentViewCondition();
        nint CreateCacheRequest();
        nint CreateTrueCondition();
        nint CreateFalseCondition();
        nint CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        int[] GetRuntimeId();
        IUIAutomationElement FindFirst(TreeScope scope, nint condition);
        IUIAutomationElementArray FindAll(TreeScope scope, nint condition);
        IUIAutomationElement FindFirstBuildCache(TreeScope scope, nint condition, nint cacheRequest);
        IUIAutomationElementArray FindAllBuildCache(TreeScope scope, nint condition, nint cacheRequest);
        IUIAutomationElement BuildUpdatedCache(nint cacheRequest);
        [return: MarshalAs(UnmanagedType.Struct)]
        object GetCurrentPropertyValue(int propertyId);
    }

    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElementArray
    {
        int Length { get; }
        IUIAutomationElement GetElement(int index);
    }

    #endregion
}
