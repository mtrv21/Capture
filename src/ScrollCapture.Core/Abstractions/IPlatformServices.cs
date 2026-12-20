using ScrollCapture.Core.Models;

namespace ScrollCapture.Core.Abstractions;

public interface IWindowEnumerator
{
    IReadOnlyList<WindowInfo> GetOpenWindows(nint excludeHandle = 0);
    IReadOnlyList<ScrollableRegionInfo> DetectScrollableAreas(nint windowHandle);
    WindowInfo? GetWindowAtPoint(int screenX, int screenY, nint excludeHandle = 0);
    bool IsWindowValid(nint windowHandle);
    PixelRect GetVirtualScreenBounds();
}

public interface IScreenCapturer
{
    /// <summary>
    /// Captures a screen rectangle in physical pixels.
    /// </summary>
    CaptureFrameResult CaptureRegion(PixelRect screenRect, nint preferredWindowHandle = 0);
}

public sealed record CaptureFrameResult(
    bool Success,
    RawImage? Image = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public interface IScrollController
{
    /// <summary>
    /// Checks whether the target window/area can likely be scrolled automatically (e.g., UIPI elevation check).
    /// </summary>
    ScrollAttemptResult PrepareForAutoScroll(CaptureTarget target);

    /// <summary>
    /// Scrolls down by one step without modifying or clicking interactive controls in the target app.
    /// </summary>
    Task<ScrollAttemptResult> ScrollDownStepAsync(CaptureTarget target, int wheelNotches = 4, CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores the cursor position after automatic scrolling, if the user has not moved it.
    /// </summary>
    void RestoreCursorPosition();
}

public interface IClipboardService
{
    bool SetImage(RawImage image, byte[]? pngBytes = null);
}

public interface IImageCodec
{
    byte[] EncodePng(RawImage image);
    byte[] EncodeJpeg(RawImage image, double quality = 0.92);
}
