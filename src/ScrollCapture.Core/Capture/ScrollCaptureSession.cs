using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Models;
using ScrollCapture.Core.Stitching;

namespace ScrollCapture.Core.Capture;

public sealed record CaptureSessionOutcome(
    CaptureStatus Status,
    StitchResult? Result = null,
    bool AutoScrollNoMovement = false,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed class ScrollCaptureSession
{
    private readonly IScreenCapturer _capturer;
    private readonly IScrollController _scrollController;
    private readonly ImageStitcher _stitcher = new();
    private readonly ManualResetEventSlim _pauseGate = new(true);
    private CancellationTokenSource? _cts;
    private volatile bool _finishRequested;
    private volatile bool _skipCountdownRequested;

    public event Action<StitchProgress>? ProgressChanged;
    public event Action<CaptureStatus>? StatusChanged;
    public event Action<int>? CountdownTick;

    public ScrollCaptureSession(IScreenCapturer capturer, IScrollController scrollController)
    {
        _capturer = capturer;
        _scrollController = scrollController;
    }

    public void Pause()
    {
        _pauseGate.Reset();
        StatusChanged?.Invoke(CaptureStatus.Paused);
    }

    public void Resume()
    {
        _pauseGate.Set();
        StatusChanged?.Invoke(CaptureStatus.Capturing);
    }

    public void SkipCountdown()
    {
        _skipCountdownRequested = true;
    }

    public void RequestFinish()
    {
        _finishRequested = true;
        _pauseGate.Set();
    }

    public void Cancel()
    {
        _cts?.Cancel();
        _pauseGate.Set();
    }

    public async Task<CaptureSessionOutcome> RunAsync(
        CaptureTarget target,
        CaptureMode mode,
        int startDelaySeconds = 2,
        int maxFrames = 140,
        CancellationToken externalCt = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _finishRequested = false;
        _skipCountdownRequested = false;
        _pauseGate.Set();
        var ct = _cts.Token;

        nint hwnd = target.Window?.Handle ?? 0;

        if (mode == CaptureMode.Auto)
        {
            var prep = _scrollController.PrepareForAutoScroll(target);
            if (prep.Outcome == ScrollOutcome.PermissionDenied)
            {
                return new CaptureSessionOutcome(
                    CaptureStatus.Failed,
                    AutoScrollNoMovement: true,
                    ErrorCode: "PERMISSION_DENIED",
                    ErrorMessage: prep.Detail);
            }
            if (prep.Outcome == ScrollOutcome.TargetUnavailable)
            {
                return new CaptureSessionOutcome(
                    CaptureStatus.Failed,
                    ErrorCode: "TARGET_LOST",
                    ErrorMessage: prep.Detail);
            }
        }

        // Visible start delay so the user can switch to / settle in the target window calmly.
        try
        {
            for (int sec = startDelaySeconds; sec > 0; sec--)
            {
                if (ct.IsCancellationRequested || _finishRequested || _skipCountdownRequested)
                    break;
                CountdownTick?.Invoke(sec);
                for (int slice = 0; slice < 10; slice++)
                {
                    if (ct.IsCancellationRequested || _finishRequested || _skipCountdownRequested)
                        break;
                    await Task.Delay(100, ct);
                }
            }
            CountdownTick?.Invoke(0);
        }
        catch (OperationCanceledException)
        {
            StatusChanged?.Invoke(CaptureStatus.Cancelled);
            return new CaptureSessionOutcome(CaptureStatus.Cancelled);
        }

        if (_finishRequested || ct.IsCancellationRequested)
        {
            StatusChanged?.Invoke(CaptureStatus.Cancelled);
            return new CaptureSessionOutcome(CaptureStatus.Cancelled);
        }

        StatusChanged?.Invoke(CaptureStatus.Capturing);

        // Capture initial frame
        var first = _capturer.CaptureRegion(target.Bounds, hwnd);
        if (!first.Success || first.Image is null)
        {
            return new CaptureSessionOutcome(
                CaptureStatus.Failed,
                ErrorCode: first.ErrorCode,
                ErrorMessage: first.ErrorMessage);
        }

        _stitcher.AddFrame(first.Image);
        ProgressChanged?.Invoke(_stitcher.CurrentProgress);

        int noMovementCount = 0;
        RawImage lastPolled = first.Image;

        try
        {
            while (!ct.IsCancellationRequested && !_finishRequested && _stitcher.FramesStitched < maxFrames)
            {
                _pauseGate.Wait(ct);
                if (_finishRequested || ct.IsCancellationRequested) break;

                if (mode == CaptureMode.Auto)
                {
                    var scrollRes = await _scrollController.ScrollDownStepAsync(target, wheelNotches: 4, ct);
                    if (scrollRes.Outcome == ScrollOutcome.PermissionDenied)
                    {
                        return new CaptureSessionOutcome(
                            CaptureStatus.Failed,
                            AutoScrollNoMovement: _stitcher.FramesStitched <= 1,
                            ErrorCode: "PERMISSION_DENIED",
                            ErrorMessage: scrollRes.Detail);
                    }
                    if (scrollRes.Outcome == ScrollOutcome.TargetUnavailable)
                    {
                        return new CaptureSessionOutcome(
                            CaptureStatus.Failed,
                            ErrorCode: "TARGET_LOST",
                            ErrorMessage: scrollRes.Detail);
                    }

                    // Allow slower/high-DPI apps time to finish their scroll animation
                    // before matching frames. A few follow-up samples below wait for
                    // the viewport to settle, avoiding seams from mid-animation frames.
                    await Task.Delay(220, ct);
                }
                else
                {
                    await Task.Delay(110, ct);
                }

                if (_finishRequested || ct.IsCancellationRequested) break;
                _pauseGate.Wait(ct);

                var frameRes = _capturer.CaptureRegion(target.Bounds, hwnd);
                if (!frameRes.Success || frameRes.Image is null)
                {
                    return new CaptureSessionOutcome(
                        CaptureStatus.Failed,
                        ErrorCode: frameRes.ErrorCode,
                        ErrorMessage: frameRes.ErrorMessage);
                }

                var candidate = frameRes.Image;

                if (mode == CaptureMode.Auto)
                {
                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        await Task.Delay(130, ct);
                        var settled = _capturer.CaptureRegion(target.Bounds, hwnd);
                        if (!settled.Success || settled.Image is null)
                        {
                            return new CaptureSessionOutcome(
                                CaptureStatus.Failed,
                                ErrorCode: settled.ErrorCode,
                                ErrorMessage: settled.ErrorMessage);
                        }

                        bool viewportSettled = candidate.ComputeMeanDiff(settled.Image) < 0.9;
                        candidate = settled.Image;
                        if (viewportSettled)
                            break;
                    }
                }

                // In manual mode, if content just changed, wait briefly for scroll/render stabilization.
                if (mode == CaptureMode.Manual && lastPolled.ComputeMeanDiff(candidate) >= 0.9)
                {
                    await Task.Delay(80, ct);
                    if (!_finishRequested && !ct.IsCancellationRequested)
                    {
                        var settled = _capturer.CaptureRegion(target.Bounds, hwnd);
                        if (settled.Success && settled.Image is not null)
                        {
                            candidate = settled.Image;
                        }
                    }
                }

                lastPolled = candidate;
                var outcome = _stitcher.AddFrame(candidate);
                var progress = _stitcher.CurrentProgress with
                {
                    LastFrameSkippedNoOverlap = outcome == FrameStitchOutcome.NoOverlapSkipped
                };
                ProgressChanged?.Invoke(progress);

                if (mode == CaptureMode.Auto)
                {
                    if (outcome == FrameStitchOutcome.Stitched)
                    {
                        noMovementCount = 0;
                    }
                    else
                    {
                        noMovementCount++;
                        if (noMovementCount >= 3)
                        {
                            if (_stitcher.FramesStitched <= 1)
                            {
                                return new CaptureSessionOutcome(
                                    CaptureStatus.Failed,
                                    AutoScrollNoMovement: true,
                                    ErrorCode: "AUTO_SCROLL_NO_MOVEMENT");
                            }
                            break;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            StatusChanged?.Invoke(CaptureStatus.Cancelled);
            return new CaptureSessionOutcome(CaptureStatus.Cancelled);
        }

        StatusChanged?.Invoke(CaptureStatus.Stitching);
        var result = _stitcher.BuildResult();
        StatusChanged?.Invoke(CaptureStatus.Completed);
        return new CaptureSessionOutcome(CaptureStatus.Completed, result);
    }
}
