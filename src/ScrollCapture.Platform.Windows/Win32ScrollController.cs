using System.Runtime.InteropServices;
using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows.Interop;

namespace ScrollCapture.Platform.Windows;

public sealed class Win32ScrollController : IScrollController
{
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

        // Position cursor at center of the target capture area without clicking (never alter app state).
        int cx = target.Bounds.X + target.Bounds.Width / 2;
        int cy = target.Bounds.Y + target.Bounds.Height / 2;
        NativeMethods.SetCursorPos(cx, cy);

        // Send smooth incremental wheel notches so overlap matching stays reliable.
        int steps = Math.Max(1, wheelNotches);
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
}
