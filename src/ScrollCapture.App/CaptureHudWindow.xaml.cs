using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using ScrollCapture.Core.Capture;
using ScrollCapture.Core.Localization;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows;
using Windows.Graphics;
using WinRT.Interop;

namespace ScrollCapture.App;

public sealed partial class CaptureHudWindow : Window
{
    private readonly ScrollCaptureSession _session;
    private readonly CaptureMode _mode;
    private bool _isPaused;
    private bool _overlayExcludedFromCapture;

    public CaptureHudWindow(ScrollCaptureSession session, CaptureTarget target, CaptureMode mode, PixelRect screenBounds)
    {
        _session = session;
        _mode = mode;
        InitializeComponent();

        var hwnd = WindowNative.GetWindowHandle(this);
        _overlayExcludedFromCapture = CaptureOverlayExclusion.TryExcludeFromCapture(hwnd);
        if (!_overlayExcludedFromCapture)
        {
            ShowCaptureExclusionWarning();
        }

        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        const int hudW = 620;
        const int hudH = 128;
        var pos = ComputeSafeHudPosition(target.Bounds, screenBounds, hudW, hudH);
        appWindow.MoveAndResize(new RectInt32(pos.X, pos.Y, hudW, hudH));

        StartNowBtn.Content = AppStrings.Get("StartNowBtn");
        PauseResumeBtn.Content = AppStrings.Get("PauseBtn");
        FinishBtn.Content = AppStrings.Get("FinishBtn");
        CancelBtn.Content = AppStrings.Get("CancelBtn");

        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(StartNowBtn, AppStrings.Get("StartNowBtn"));
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(PauseResumeBtn, AppStrings.Get("PauseBtn"));
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(FinishBtn, AppStrings.Get("FinishBtn"));
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(CancelBtn, AppStrings.Get("CancelBtn"));

        HudStatusText.Text = mode == CaptureMode.Manual
            ? AppStrings.Get("StatusCapturingManual")
            : AppStrings.Get("StatusCapturingAuto");
    }

    private static PointInt32 ComputeSafeHudPosition(PixelRect target, PixelRect screen, int hudW, int hudH)
    {
        const int gap = 14;
        int x = Math.Clamp(target.X + (target.Width - hudW) / 2, screen.X + 8, Math.Max(screen.X + 8, screen.Right - hudW - 8));

        // Prefer above target bounds
        if (target.Y - hudH - gap >= screen.Y)
            return new PointInt32(x, target.Y - hudH - gap);

        // Otherwise below target bounds
        if (target.Bottom + hudH + gap <= screen.Bottom)
            return new PointInt32(x, target.Bottom + gap);

        // Otherwise top-right corner of screen
        return new PointInt32(Math.Max(screen.X + 8, screen.Right - hudW - 16), screen.Y + 16);
    }

    public void UpdateCountdown(int secondsRemaining)
    {
        if (secondsRemaining > 0)
        {
            HudStatusText.Text = $"{AppStrings.Get("CountdownMessage")} {secondsRemaining}s";
            HudStatsText.Text = string.Empty;
            StartNowBtn.Visibility = Visibility.Visible;
            PauseResumeBtn.Visibility = Visibility.Collapsed;
            FinishBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            StartNowBtn.Visibility = Visibility.Collapsed;
            PauseResumeBtn.Visibility = Visibility.Visible;
            FinishBtn.Visibility = Visibility.Visible;
            HudStatusText.Text = _mode == CaptureMode.Manual
                ? AppStrings.Get("StatusCapturingManual")
                : AppStrings.Get("StatusCapturingAuto");
        }
    }

    public void UpdateProgress(StitchProgress progress)
    {
        HudStatsText.Text = $"Abschnitte: {progress.FramesStitched} · Höhe: {progress.CurrentWidthPx}×{progress.CurrentHeightPx} px";
        if (progress.LastFrameSkippedNoOverlap)
        {
            HudWarningText.Text = AppStrings.Get("TooFastWarning");
            HudWarningText.Visibility = Visibility.Visible;
        }
        else
        {
            if (_overlayExcludedFromCapture)
            {
                HudWarningText.Visibility = Visibility.Collapsed;
            }
            else
            {
                ShowCaptureExclusionWarning();
            }
        }
    }

    private void ShowCaptureExclusionWarning()
    {
        HudWarningText.Text = AppStrings.Get("HudCaptureExclusionWarning");
        HudWarningText.Visibility = Visibility.Visible;
    }

    public void UpdateStatus(CaptureStatus status)
    {
        if (status == CaptureStatus.Paused)
        {
            HudStatusText.Text = AppStrings.Get("StatusPaused");
        }
        else if (status == CaptureStatus.Capturing)
        {
            HudStatusText.Text = _mode == CaptureMode.Manual
                ? AppStrings.Get("StatusCapturingManual")
                : AppStrings.Get("StatusCapturingAuto");
        }
    }

    private void OnStartNowClick(object sender, RoutedEventArgs e) => _session.SkipCountdown();

    private void OnPauseResumeClick(object sender, RoutedEventArgs e)
    {
        _isPaused = !_isPaused;
        if (_isPaused)
        {
            _session.Pause();
            PauseResumeBtn.Content = AppStrings.Get("ResumeBtn");
        }
        else
        {
            _session.Resume();
            PauseResumeBtn.Content = AppStrings.Get("PauseBtn");
        }
    }

    private void OnFinishClick(object sender, RoutedEventArgs e) => _session.RequestFinish();
    private void OnCancelClick(object sender, RoutedEventArgs e) => _session.Cancel();
}
