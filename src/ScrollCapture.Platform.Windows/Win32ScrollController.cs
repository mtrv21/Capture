using System.Runtime.InteropServices;
using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

public sealed class Win32ScrollController : IScrollController
{
    private NativeMethods.POINT? _cursorPositionBeforeAutoScroll;
    private NativeMethods.POINT? _autoScrollCursorPosition;

    public ScrollAttemptResult PrepareForAutoScroll(CaptureTarget target)
    {
        if (target.Window is { } win)
        {
            if (!NativeMethods.IsWindow(win.Handle))
                return new ScrollAttemptResult(ScrollOutcome.TargetUnavailable, "Window closed.");

            if (win.IsElevated && !Win32WindowEnumerator.IsCurrentProcessElevated())
                return new ScrollAttemptResult(ScrollOutcome.PermissionDenied, "Target window is elevated (UIPI).");

            if (NativeMethods.IsIconic(win.Handle))
                NativeMethods.ShowWindow(win.Handle, NativeMethods.SW_RESTORE);

            NativeMethods.SetForegroundWindow(win.Handle);
        }

        return new ScrollAttemptResult(ScrollOutcome.Scrolled);
    }

    public async Task<ScrollAttemptResult> ScrollDownStepAsync(
        CaptureTarget target,
        int wheelNotches = 4,
        CancellationToken cancellationToken = default)
    {
        if (target.Window is { } win)
        {
            if (!NativeMethods.IsWindow(win.Handle) || NativeMethods.IsIconic(win.Handle))
                return new ScrollAttemptResult(ScrollOutcome.TargetUnavailable, "Target window is unavailable.");

            if (win.IsElevated && !Win32WindowEnumerator.IsCurrentProcessElevated())
                return new ScrollAttemptResult(ScrollOutcome.PermissionDenied, "UIPI blocks SendInput to elevated window.");

            if (NativeMethods.GetForegroundWindow() != win.Handle)
            {
                NativeMethods.SetForegroundWindow(win.Handle);
                await Task.Delay(60, cancellationToken);
            }
        }

        // Keep the wheel over the target, but near its top edge. Centering it over
        // content creates persistent hover highlights (for example on Spotify rows).
        int cx = target.Bounds.X + target.Bounds.Width / 2;
        int topInset = Math.Clamp(target.Bounds.Height / 36, 16, 48);
        int cy = target.Bounds.Y + Math.Min(topInset, Math.Max(0, target.Bounds.Height - 1));
        if (_cursorPositionBeforeAutoScroll is null && NativeMethods.GetCursorPos(out var originalPosition))
            _cursorPositionBeforeAutoScroll = originalPosition;

        NativeMethods.SetCursorPos(cx, cy);
        _autoScrollCursorPosition = new NativeMethods.POINT { X = cx, Y = cy };

        // High-DPI displays often turn one wheel notch into a larger physical-pixel
        // jump. Use smaller steps there to preserve enough overlap for stitching.
        int steps = Math.Max(1, wheelNotches);
        if (target.Window is { } dpiWindow && NativeMethods.GetDpiForWindow(dpiWindow.Handle) >= 144)
            steps = Math.Min(steps, 1);

        // Send incremental wheel notches so overlap matching stays reliable.
        for (int i = 0; i < steps; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var input = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                mi = new NativeMethods.MOUSEINPUT
                {
                    mouseData = -NativeMethods.WHEEL_DELTA,
                    dwFlags = NativeMethods.MOUSEEVENTF_WHEEL
                }
            };

            uint sent = NativeMethods.SendInput(1, [input], Marshal.SizeOf<NativeMethods.INPUT>());
            if (sent == 0)
            {
                int err = Marshal.GetLastWin32Error();
                return new ScrollAttemptResult(ScrollOutcome.PermissionDenied, $"SendInput blocked (error {err}).");
            }

            await Task.Delay(28, cancellationToken);
        }

        return new ScrollAttemptResult(ScrollOutcome.Scrolled);
    }

    public void RestoreCursorPosition()
    {
        if (_cursorPositionBeforeAutoScroll is not { } original || _autoScrollCursorPosition is not { } scrollPosition)
            return;

        if (NativeMethods.GetCursorPos(out var current) &&
            current.X == scrollPosition.X && current.Y == scrollPosition.Y)
        {
            NativeMethods.SetCursorPos(original.X, original.Y);
        }

        _cursorPositionBeforeAutoScroll = null;
        _autoScrollCursorPosition = null;
    }
}
