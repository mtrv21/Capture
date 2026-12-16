using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

/// <summary>
/// Keeps ScrollCapture's own overlay out of Windows screen captures.
/// </summary>
public static class CaptureOverlayExclusion
{
    /// <summary>
    /// Excludes a top-level window from supported Windows capture APIs.
    /// Requires DWM composition; WDA_EXCLUDEFROMCAPTURE is supported on Windows 10 2004 and later.
    /// </summary>
    public static bool TryExcludeFromCapture(nint windowHandle)
    {
        if (windowHandle == 0 || !NativeMethods.IsWindow(windowHandle))
            return false;

        return NativeMethods.SetWindowDisplayAffinity(windowHandle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }
}
