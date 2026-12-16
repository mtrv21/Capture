namespace ScrollCapture.Core.Models;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public PixelRect Intersect(PixelRect other)
    {
        int x1 = Math.Max(X, other.X);
        int y1 = Math.Max(Y, other.Y);
        int x2 = Math.Min(Right, other.Right);
        int y2 = Math.Min(Bottom, other.Bottom);
        return x2 > x1 && y2 > y1 ? new PixelRect(x1, y1, x2 - x1, y2 - y1) : default;
    }

    public override string ToString() => $"{Width}×{Height} ({X}, {Y})";
}

/// <summary>
/// Platform-agnostic BGRA32 image buffer preserving native capture resolution.
/// </summary>
public sealed class RawImage
{
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public byte[] Pixels { get; }

    public RawImage(int width, int height, byte[] pixels, int? stride = null)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        Stride = stride ?? width * 4;
        if (pixels.Length < Stride * height)
            throw new ArgumentException("Pixel buffer is smaller than width * height * 4.", nameof(pixels));

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public RawImage Crop(PixelRect rect)
    {
        var bounded = rect.Intersect(new PixelRect(0, 0, Width, Height));
        if (bounded.IsEmpty)
            throw new ArgumentException("Crop rectangle is outside image bounds.", nameof(rect));

        var dstStride = bounded.Width * 4;
        var dst = new byte[dstStride * bounded.Height];
        for (int row = 0; row < bounded.Height; row++)
        {
            int srcOffset = (bounded.Y + row) * Stride + bounded.X * 4;
            int dstOffset = row * dstStride;
            Buffer.BlockCopy(Pixels, srcOffset, dst, dstOffset, dstStride);
        }

        return new RawImage(bounded.Width, bounded.Height, dst, dstStride);
    }

    /// <summary>
    /// Computes mean absolute channel difference (0..255) over a strided sample grid.
    /// </summary>
    public double ComputeMeanDiff(RawImage other)
    {
        if (Width != other.Width || Height != other.Height)
            return 255.0;

        long totalDiff = 0;
        long samples = 0;
        int stepY = Math.Max(1, Height / 120);
        int stepX = Math.Max(1, Width / 120);

        for (int y = 0; y < Height; y += stepY)
        {
            int rowA = y * Stride;
            int rowB = y * other.Stride;
            for (int x = 0; x < Width; x += stepX)
            {
                int idxA = rowA + x * 4;
                int idxB = rowB + x * 4;
                totalDiff += Math.Abs(Pixels[idxA] - other.Pixels[idxB]);
                totalDiff += Math.Abs(Pixels[idxA + 1] - other.Pixels[idxB + 1]);
                totalDiff += Math.Abs(Pixels[idxA + 2] - other.Pixels[idxB + 2]);
                samples += 3;
            }
        }

        return samples == 0 ? 0.0 : (double)totalDiff / samples;
    }
}

public sealed record WindowInfo(
    nint Handle,
    string Title,
    string ProcessName,
    PixelRect Bounds,
    PixelRect ClientBounds,
    bool IsMinimized,
    bool IsElevated);

public sealed record ScrollableRegionInfo(
    string Name,
    string AutomationId,
    PixelRect Bounds);

public enum CaptureTargetKind
{
    Window,
    Region,
    ScrollableArea
}

public sealed record CaptureTarget(
    CaptureTargetKind Kind,
    PixelRect Bounds,
    WindowInfo? Window = null,
    ScrollableRegionInfo? ScrollableArea = null)
{
    public string DisplayTitle => Kind switch
    {
        CaptureTargetKind.ScrollableArea when Window is not null && ScrollableArea is not null =>
            $"{Window.Title} — {ScrollableArea.Name}",
        CaptureTargetKind.Window when Window is not null =>
            $"{Window.Title} ({Window.ProcessName})",
        _ => $"{Bounds.Width}×{Bounds.Height} @ ({Bounds.X}, {Bounds.Y})"
    };
}

public enum CaptureMode
{
    Manual,
    Auto
}

public enum CaptureStatus
{
    Idle,
    Capturing,
    Paused,
    Stitching,
    Completed,
    Failed,
    Cancelled
}

public enum ScrollOutcome
{
    Scrolled,
    PermissionDenied,
    TargetUnavailable,
    NotSupported
}

public sealed record ScrollAttemptResult(ScrollOutcome Outcome, string? Detail = null);

public sealed record StitchProgress(
    int FramesCaptured,
    int FramesStitched,
    int CurrentHeightPx,
    int CurrentWidthPx,
    int UnmatchedJumps = 0,
    bool LastFrameSkippedNoOverlap = false);
