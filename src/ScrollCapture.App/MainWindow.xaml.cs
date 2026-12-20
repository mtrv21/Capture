using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using ScrollCapture.Core.Abstractions;
using ScrollCapture.Core.Capture;
using ScrollCapture.Core.Export;
using ScrollCapture.Core.Localization;
using ScrollCapture.Core.Models;
using ScrollCapture.Platform.Windows;
using Windows.Graphics;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace ScrollCapture.App;

public sealed partial class MainWindow : Window
{
    private const int VK_F9 = 0x78;
    private const int VK_ESCAPE = 0x1B;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly IWindowEnumerator _windowEnumerator = new Win32WindowEnumerator();
    private readonly IScreenCapturer _screenCapturer = new Win32ScreenCapturer();
    private readonly IScrollController _scrollController = new Win32ScrollController();
    private readonly IImageCodec _imageCodec = new WinRtImageCodec();
    private readonly IClipboardService _clipboardService;

    private readonly nint _hwnd;
    private IReadOnlyList<WindowInfo> _openWindows = [];
    private IReadOnlyList<ScrollableRegionInfo> _detectedScrollAreas = [];
    private CaptureTarget? _activeTarget;

    private ScrollCaptureSession? _activeSession;
    private CaptureHudWindow? _hudWindow;
    private CaptureMode _selectedMode = CaptureMode.Manual;
    private DispatcherTimer? _hotkeyTimer;
    private bool _isUiReady;

    private RawImage? _capturedImage;
    private bool _fitToWidth = true;
    private bool _isDraggingCrop;
    private Windows.Foundation.Point _cropStartDisplay;
    private PixelRect? _cropSelectionImagePx;

    public MainWindow()
    {
        _clipboardService = new Win32ClipboardService(_imageCodec);
        InitializeComponent();

        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "capture.ico"));
        appWindow.Resize(new SizeInt32(1320, 840));

        _isUiReady = true;
        Activated += OnWindowActivated;
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnWindowActivated;
        ApplyLocalizedStrings();
        RefreshWindowsList();
    }

    private void ApplyLocalizedStrings()
    {
        TargetSectionTitleText.Text = AppStrings.Get("TargetSectionTitle");
        RefreshWindowsBtn.Content = AppStrings.Get("RefreshWindows");
        SelectWindowLabel.Text = AppStrings.Get("SelectWindow");
        DetectScrollAreaBtn.Content = AppStrings.Get("DetectScrollAreaBtn");
        SelectRegionBtn.Content = AppStrings.Get("SelectRegionBtn");
        ScrollAreaLabel.Text = AppStrings.Get("ScrollAreaLabel");
        ActiveTargetLabel.Text = AppStrings.Get("ActiveTargetLabel");

        CaptureSectionTitleText.Text = AppStrings.Get("CaptureSectionTitle");
        ModeManualRadio.Content = AppStrings.Get("ModeManualLabel");
        ManualHintText.Text = AppStrings.Get("ManualHint");
        ModeAutoRadio.Content = AppStrings.Get("ModeAutoLabel");
        AutoHintText.Text = AppStrings.Get("AutoHint");
        StartCaptureBtn.Content = AppStrings.Get("StartCaptureBtn");
        FlashTargetBtn.Content = AppStrings.Get("FlashTargetBtn");
        SwitchToManualBtn.Content = AppStrings.Get("SwitchToManualBtn");

        PreviewSectionTitleText.Text = AppStrings.Get("PreviewSectionTitle");
        FitWidthBtn.Content = AppStrings.Get("FitWidthBtn");
        ActualSizeBtn.Content = AppStrings.Get("ActualSizeBtn");
        CopyAllBtn.Content = AppStrings.Get("CopyAllBtn");
        SavePngBtn.Content = AppStrings.Get("SavePngBtn");
        ExportPdfPagedBtn.Content = AppStrings.Get("ExportPdfPagedBtn");
        ExportPdfSingleBtn.Content = AppStrings.Get("ExportPdfSingleBtn");
        SaveJpegBtn.Content = AppStrings.Get("SaveJpegBtn");

        CropHintText.Text = AppStrings.Get("CropHint");
        CropCopyBtn.Content = AppStrings.Get("CropCopyBtn");
        CropSaveBtn.Content = AppStrings.Get("CropSaveBtn");
        ClearCropBtn.Content = AppStrings.Get("ClearCropBtn");

        // Helpful tooltips as supplement
        ToolTipService.SetToolTip(RefreshWindowsBtn, AppStrings.Get("RefreshWindows"));
        ToolTipService.SetToolTip(SelectRegionBtn, AppStrings.Get("SelectRegionBtn"));
        ToolTipService.SetToolTip(DetectScrollAreaBtn, AppStrings.Get("DetectScrollAreaBtn"));
        ToolTipService.SetToolTip(FlashTargetBtn, AppStrings.Get("FlashTargetBtn"));
        ToolTipService.SetToolTip(StartCaptureBtn, AppStrings.Get("StartCaptureBtn"));
        ToolTipService.SetToolTip(FitWidthBtn, AppStrings.Get("FitWidthBtn"));
        ToolTipService.SetToolTip(ActualSizeBtn, AppStrings.Get("ActualSizeBtn"));
        ToolTipService.SetToolTip(CopyAllBtn, AppStrings.Get("CopyAllBtn"));
        ToolTipService.SetToolTip(SavePngBtn, AppStrings.Get("SavePngBtn"));
        ToolTipService.SetToolTip(ExportPdfPagedBtn, AppStrings.Get("ExportPdfPagedBtn"));
        ToolTipService.SetToolTip(ExportPdfSingleBtn, AppStrings.Get("ExportPdfSingleBtn"));
        ToolTipService.SetToolTip(SaveJpegBtn, AppStrings.Get("SaveJpegBtn"));
        ToolTipService.SetToolTip(CropCopyBtn, AppStrings.Get("CropCopyBtn"));
        ToolTipService.SetToolTip(CropSaveBtn, AppStrings.Get("CropSaveBtn"));
        ToolTipService.SetToolTip(ClearCropBtn, AppStrings.Get("ClearCropBtn"));

        UpdateActiveTargetDisplay();
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady) return;

        if (LanguageCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            AppStrings.CurrentLanguage = tag == "en" ? AppLanguage.English : AppLanguage.German;
            ApplyLocalizedStrings();
        }
    }

    private void RefreshWindowsList()
    {
        _openWindows = _windowEnumerator.GetOpenWindows(_hwnd);
        WindowsCombo.Items.Clear();

        foreach (var win in _openWindows)
        {
            string label = $"{win.Title} ({win.ProcessName})";
            WindowsCombo.Items.Add(new ComboBoxItem { Content = label, Tag = win });
        }

        if (WindowsCombo.Items.Count > 0 && _activeTarget?.Kind != CaptureTargetKind.Region)
        {
            WindowsCombo.SelectedIndex = 0;
        }
        else
        {
            UpdateActiveTargetDisplay();
        }
    }

    private void OnRefreshWindowsClick(object sender, RoutedEventArgs e) => RefreshWindowsList();

    private void OnWindowSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WindowsCombo.SelectedItem is ComboBoxItem item && item.Tag is WindowInfo win)
        {
            ScrollAreasPanel.Visibility = Visibility.Collapsed;
            ScrollAreasCombo.Items.Clear();
            _detectedScrollAreas = [];

            _activeTarget = new CaptureTarget(CaptureTargetKind.Window, win.ClientBounds, win);
            UpdateActiveTargetDisplay();
        }
    }

    private void OnDetectScrollAreaClick(object sender, RoutedEventArgs e)
    {
        if (_activeTarget?.Window is not { } win)
        {
            ShowCaptureFeedback(AppStrings.Get("NoTargetSelected"), InfoBarSeverity.Warning);
            return;
        }

        _detectedScrollAreas = _windowEnumerator.DetectScrollableAreas(win.Handle);
        ScrollAreasCombo.Items.Clear();

        if (_detectedScrollAreas.Count == 0)
        {
            ScrollAreasPanel.Visibility = Visibility.Collapsed;
            ShowCaptureFeedback(AppStrings.Get("NoScrollAreaFound"), InfoBarSeverity.Informational);
            return;
        }

        ScrollAreasCombo.Items.Add(new ComboBoxItem { Content = AppStrings.Get("FullWindowClient"), Tag = null });
        foreach (var area in _detectedScrollAreas)
        {
            ScrollAreasCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{area.Name} ({area.Bounds.Width}×{area.Bounds.Height})",
                Tag = area
            });
        }

        ScrollAreasPanel.Visibility = Visibility.Visible;
        ScrollAreasCombo.SelectedIndex = _detectedScrollAreas.Count > 0 ? 1 : 0;
    }

    private void OnScrollAreaSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_activeTarget?.Window is not { } win) return;

        if (ScrollAreasCombo.SelectedItem is ComboBoxItem item)
        {
            if (item.Tag is ScrollableRegionInfo area)
            {
                _activeTarget = new CaptureTarget(CaptureTargetKind.ScrollableArea, area.Bounds, win, area);
            }
            else
            {
                _activeTarget = new CaptureTarget(CaptureTargetKind.Window, win.ClientBounds, win);
            }
            UpdateActiveTargetDisplay();
            Win32TargetHighlighter.FlashBounds(_activeTarget.Bounds, 1100);
        }
    }

    private void OnFlashTargetClick(object sender, RoutedEventArgs e)
    {
        if (_activeTarget is not null)
        {
            Win32TargetHighlighter.FlashBounds(_activeTarget.Bounds, 1400);
        }
    }

    private void OnCaptureModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        _selectedMode = ModeAutoRadio.IsChecked == true ? CaptureMode.Auto : CaptureMode.Manual;
    }

    private async void OnSelectRegionClick(object sender, RoutedEventArgs e)
    {
        await SelectRegionInternalAsync();
    }

    private async Task SelectRegionInternalAsync()
    {
        if (_activeSession is not null) return;

        // Minimize ScrollCapture briefly so it doesn't obscure the target area during selection.
        var appWindow = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd));
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Minimize();
        }

        await Task.Delay(180);
        var rect = await Win32RegionSelector.SelectRegionAsync();

        if (appWindow.Presenter is OverlappedPresenter presenter2)
        {
            presenter2.Restore();
        }
        Activate();

        if (rect is { } r)
        {
            var underWindow = _windowEnumerator.GetWindowAtPoint(r.X + r.Width / 2, r.Y + r.Height / 2, _hwnd);
            _activeTarget = new CaptureTarget(CaptureTargetKind.Region, r, underWindow);
            UpdateActiveTargetDisplay();
            Win32TargetHighlighter.FlashBounds(r, 1200);
        }
    }

    private void UpdateActiveTargetDisplay()
    {
        if (_activeTarget is null)
        {
            ActiveTargetValueText.Text = AppStrings.Get("NoTargetSelected");
            ActiveTargetBoundsText.Text = string.Empty;
            ElevatedInfoBar.IsOpen = false;
            return;
        }

        ActiveTargetValueText.Text = _activeTarget.DisplayTitle;
        ActiveTargetBoundsText.Text = _activeTarget.Bounds.ToString();

        bool showElevatedWarning = _activeTarget.Window?.IsElevated == true && !Win32WindowEnumerator.IsCurrentProcessElevated();
        ElevatedInfoBar.Message = AppStrings.Get("ElevatedWarning");
        ElevatedInfoBar.IsOpen = showElevatedWarning;
    }

    private async void OnStartCaptureClick(object sender, RoutedEventArgs e) => await StartCaptureAsync(_selectedMode);

    private async void OnSwitchToManualClick(object sender, RoutedEventArgs e)
    {
        ModeManualRadio.IsChecked = true;
        _selectedMode = CaptureMode.Manual;
        await StartCaptureAsync(CaptureMode.Manual);
    }

    private async void OnStartManualClick(object sender, RoutedEventArgs e) => await StartCaptureAsync(CaptureMode.Manual);
    private async void OnStartAutoClick(object sender, RoutedEventArgs e) => await StartCaptureAsync(CaptureMode.Auto);

    private async Task StartCaptureAsync(CaptureMode mode)
    {
        if (_activeSession is not null) return;
        if (_activeTarget is null)
        {
            ShowCaptureFeedback(AppStrings.Get("NoTargetSelected"), InfoBarSeverity.Warning);
            return;
        }

        CaptureFeedbackInfoBar.IsOpen = false;
        SwitchToManualBtn.Visibility = Visibility.Collapsed;

        // Refresh window bounds right before capture in case the user moved/resized it.
        if (_activeTarget.Kind == CaptureTargetKind.Window && _activeTarget.Window is { } win)
        {
            var refreshed = _windowEnumerator.GetOpenWindows(_hwnd).FirstOrDefault(w => w.Handle == win.Handle);
            if (refreshed is not null)
            {
                _activeTarget = new CaptureTarget(CaptureTargetKind.Window, refreshed.ClientBounds, refreshed);
                UpdateActiveTargetDisplay();
            }
        }

        _activeSession = new ScrollCaptureSession(_screenCapturer, _scrollController);
        SetCaptureUiState(true);

        var screenBounds = _windowEnumerator.GetVirtualScreenBounds();
        _hudWindow = new CaptureHudWindow(_activeSession, _activeTarget, mode, screenBounds);

        _activeSession.CountdownTick += remaining =>
        {
            DispatcherQueue.TryEnqueue(() => _hudWindow?.UpdateCountdown(remaining));
        };

        _activeSession.ProgressChanged += progress =>
        {
            DispatcherQueue.TryEnqueue(() => _hudWindow?.UpdateProgress(progress));
        };

        _activeSession.StatusChanged += status =>
        {
            DispatcherQueue.TryEnqueue(() => _hudWindow?.UpdateStatus(status));
        };

        StartGlobalHotkeyMonitor();

        // Always minimize ScrollCapture during capture so it never obscures or gets captured.
        var appWindow = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd));
        bool minimizedForCapture = false;
        if (appWindow.Presenter is OverlappedPresenter p)
        {
            p.Minimize();
            minimizedForCapture = true;
            await Task.Delay(220);
        }

        // Bring target window to foreground cleanly (without clicking or sending input) if one is targeted.
        if (_activeTarget.Window is { } targetWin)
        {
            _scrollController.PrepareForAutoScroll(_activeTarget);
        }

        _hudWindow.Activate();

        CaptureSessionOutcome outcome;
        try
        {
            outcome = await _activeSession.RunAsync(_activeTarget, mode, startDelaySeconds: 2);
        }
        finally
        {
            _scrollController.RestoreCursorPosition();
            StopGlobalHotkeyMonitor();
            _hudWindow?.Close();
            _hudWindow = null;
            _activeSession = null;
            SetCaptureUiState(false);

            if (minimizedForCapture && appWindow.Presenter is OverlappedPresenter p2)
            {
                p2.Restore();
            }
            Activate();
        }

        HandleCaptureOutcome(outcome);
    }

    private void StartGlobalHotkeyMonitor()
    {
        _hotkeyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _hotkeyTimer.Tick += (_, _) =>
        {
            if (_activeSession is null) return;
            if ((GetAsyncKeyState(VK_F9) & 0x8000) != 0)
            {
                _activeSession.RequestFinish();
            }
            else if ((GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0)
            {
                _activeSession.Cancel();
            }
        };
        _hotkeyTimer.Start();
    }

    private void StopGlobalHotkeyMonitor()
    {
        _hotkeyTimer?.Stop();
        _hotkeyTimer = null;
    }

    private void SetCaptureUiState(bool active)
    {
        StartCaptureBtn.IsEnabled = !active;
        ModeManualRadio.IsEnabled = !active;
        ModeAutoRadio.IsEnabled = !active;
        SelectRegionBtn.IsEnabled = !active;
        DetectScrollAreaBtn.IsEnabled = !active;
        WindowsCombo.IsEnabled = !active;
        FlashTargetBtn.IsEnabled = !active;
    }

    private void HandleCaptureOutcome(CaptureSessionOutcome outcome)
    {
        if (outcome.Status == CaptureStatus.Cancelled)
            return;

        if (outcome.AutoScrollNoMovement)
        {
            SwitchToManualBtn.Visibility = Visibility.Visible;
            ShowCaptureFeedback(AppStrings.Get("AutoScrollNoMovement"), InfoBarSeverity.Warning);
            return;
        }

        if (outcome.Status == CaptureStatus.Failed || outcome.Result is null)
        {
            string msg = outcome.ErrorCode == "TARGET_LOST"
                ? AppStrings.Get("TargetLost")
                : $"{AppStrings.Get("CaptureFailed")} {outcome.ErrorMessage ?? outcome.ErrorCode}";
            ShowCaptureFeedback(msg, InfoBarSeverity.Error);
            return;
        }

        ShowCaptureFeedback(
            $"{AppStrings.Get("StatusCompleted")} ({outcome.Result.FramesUsed} frames, {outcome.Result.Image.Width}×{outcome.Result.Image.Height} px)",
            InfoBarSeverity.Success);

        LoadPreviewImage(outcome.Result);
    }

    private void ShowCaptureFeedback(string message, InfoBarSeverity severity)
    {
        CaptureFeedbackInfoBar.Message = message;
        CaptureFeedbackInfoBar.Severity = severity;
        CaptureFeedbackInfoBar.IsOpen = true;
    }

    private void LoadPreviewImage(Core.Stitching.StitchResult result)
    {
        _capturedImage = result.Image;
        ClearCropSelection();

        var wb = new WriteableBitmap(result.Image.Width, result.Image.Height);
        using (var stream = wb.PixelBuffer.AsStream())
        {
            stream.Write(result.Image.Pixels, 0, result.Image.Pixels.Length);
        }

        PreviewImage.Source = wb;
        ApplyPreviewZoom();

        FitWidthBtn.IsEnabled = true;
        ActualSizeBtn.IsEnabled = true;
        CopyAllBtn.IsEnabled = true;
        SavePngBtn.IsEnabled = true;
        ExportPdfPagedBtn.IsEnabled = true;
        ExportPdfSingleBtn.IsEnabled = true;
        SaveJpegBtn.IsEnabled = true;

        var warnings = new List<string>();
        if (PdfExporter.IsVeryLongImage(result.Image))
            warnings.Add(AppStrings.Get("VeryLongImageWarning"));
        if (result.UnmatchedJumps > 0)
            warnings.Add(AppStrings.Get("UnmatchedJumpWarning"));

        if (warnings.Count > 0)
        {
            PreviewWarningInfoBar.Message = string.Join(" ", warnings);
            PreviewWarningInfoBar.IsOpen = true;
        }
        else
        {
            PreviewWarningInfoBar.IsOpen = false;
        }
    }

    private void ApplyPreviewZoom()
    {
        if (_capturedImage is null) return;

        if (_fitToWidth)
        {
            double availW = Math.Max(320, PreviewScrollViewer.ViewportWidth - 24);
            double scale = Math.Min(1.0, availW / _capturedImage.Width);
            PreviewImage.Width = _capturedImage.Width * scale;
            PreviewImage.Height = _capturedImage.Height * scale;
        }
        else
        {
            PreviewImage.Width = _capturedImage.Width;
            PreviewImage.Height = _capturedImage.Height;
        }

        CropOverlayCanvas.Width = PreviewImage.Width;
        CropOverlayCanvas.Height = PreviewImage.Height;
        UpdateCropVisual();
    }

    private void OnFitWidthClick(object sender, RoutedEventArgs e)
    {
        _fitToWidth = true;
        ApplyPreviewZoom();
    }

    private void OnActualSizeClick(object sender, RoutedEventArgs e)
    {
        _fitToWidth = false;
        ApplyPreviewZoom();
    }

    #region Rectangular Crop Selection on Preview

    private void OnPreviewPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedImage is null) return;
        var pt = e.GetCurrentPoint(PreviewImageContainer).Position;
        _isDraggingCrop = true;
        _cropStartDisplay = ClampToPreview(pt);
        PreviewImageContainer.CapturePointer(e.Pointer);
        UpdateCropFromDisplayPoints(_cropStartDisplay, _cropStartDisplay);
    }

    private void OnPreviewPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingCrop || _capturedImage is null) return;
        var pt = ClampToPreview(e.GetCurrentPoint(PreviewImageContainer).Position);
        UpdateCropFromDisplayPoints(_cropStartDisplay, pt);
    }

    private void OnPreviewPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingCrop) return;
        _isDraggingCrop = false;
        PreviewImageContainer.ReleasePointerCapture(e.Pointer);
        var pt = ClampToPreview(e.GetCurrentPoint(PreviewImageContainer).Position);
        UpdateCropFromDisplayPoints(_cropStartDisplay, pt);

        if (_cropSelectionImagePx is { Width: < 8 } or { Height: < 8 })
        {
            ClearCropSelection();
        }
    }

    private Windows.Foundation.Point ClampToPreview(Windows.Foundation.Point pt)
    {
        double w = PreviewImage.Width > 0 ? PreviewImage.Width : 1;
        double h = PreviewImage.Height > 0 ? PreviewImage.Height : 1;
        return new Windows.Foundation.Point(Math.Clamp(pt.X, 0, w), Math.Clamp(pt.Y, 0, h));
    }

    private void UpdateCropFromDisplayPoints(Windows.Foundation.Point a, Windows.Foundation.Point b)
    {
        if (_capturedImage is null || PreviewImage.Width <= 0 || PreviewImage.Height <= 0) return;

        double scaleX = _capturedImage.Width / PreviewImage.Width;
        double scaleY = _capturedImage.Height / PreviewImage.Height;

        int x = (int)Math.Round(Math.Min(a.X, b.X) * scaleX);
        int y = (int)Math.Round(Math.Min(a.Y, b.Y) * scaleY);
        int w = (int)Math.Round(Math.Abs(b.X - a.X) * scaleX);
        int h = (int)Math.Round(Math.Abs(b.Y - a.Y) * scaleY);

        _cropSelectionImagePx = new PixelRect(x, y, w, h)
            .Intersect(new PixelRect(0, 0, _capturedImage.Width, _capturedImage.Height));

        UpdateCropVisual();
    }

    private void UpdateCropVisual()
    {
        if (_cropSelectionImagePx is not { IsEmpty: false } sel || _capturedImage is null || PreviewImage.Width <= 0)
        {
            CropRectVisual.Visibility = Visibility.Collapsed;
            CropDimensionsText.Text = string.Empty;
            CropCopyBtn.IsEnabled = false;
            CropSaveBtn.IsEnabled = false;
            ClearCropBtn.IsEnabled = false;
            return;
        }

        double scaleX = PreviewImage.Width / _capturedImage.Width;
        double scaleY = PreviewImage.Height / _capturedImage.Height;

        Canvas.SetLeft(CropRectVisual, sel.X * scaleX);
        Canvas.SetTop(CropRectVisual, sel.Y * scaleY);
        CropRectVisual.Width = sel.Width * scaleX;
        CropRectVisual.Height = sel.Height * scaleY;
        CropRectVisual.Visibility = Visibility.Visible;

        CropDimensionsText.Text = $"{sel.Width}×{sel.Height} px";
        bool valid = sel.Width >= 8 && sel.Height >= 8;
        CropCopyBtn.IsEnabled = valid;
        CropSaveBtn.IsEnabled = valid;
        ClearCropBtn.IsEnabled = true;
    }

    private void ClearCropSelection()
    {
        _cropSelectionImagePx = null;
        UpdateCropVisual();
    }

    private void OnClearCropClick(object sender, RoutedEventArgs e) => ClearCropSelection();

    #endregion

    #region Export & Clipboard

    private void OnCopyAllClick(object sender, RoutedEventArgs e)
    {
        if (_capturedImage is null) return;
        if (_clipboardService.SetImage(_capturedImage))
        {
            ShowExportStatus(AppStrings.Get("CopiedToClipboard"), InfoBarSeverity.Success);
        }
    }

    private void OnCropCopyClick(object sender, RoutedEventArgs e)
    {
        if (_capturedImage is null || _cropSelectionImagePx is not { IsEmpty: false } sel) return;
        var cropped = _capturedImage.Crop(sel);
        if (_clipboardService.SetImage(cropped))
        {
            ShowExportStatus(AppStrings.Get("CopiedToClipboard"), InfoBarSeverity.Success);
        }
    }

    private async void OnSavePngClick(object sender, RoutedEventArgs e)
    {
        if (_capturedImage is null) return;
        await SavePngAsync(_capturedImage, $"Capture_{DateTime.Now:yyyyMMdd_HHmmss}");
    }

    private async void OnCropSaveClick(object sender, RoutedEventArgs e)
    {
        if (_capturedImage is null || _cropSelectionImagePx is not { IsEmpty: false } sel) return;
        var cropped = _capturedImage.Crop(sel);
        await SavePngAsync(cropped, $"Capture_Excerpt_{DateTime.Now:yyyyMMdd_HHmmss}");
    }

    private async Task SavePngAsync(RawImage image, string suggestedName)
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _hwnd);
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        picker.SuggestedFileName = suggestedName;
        picker.FileTypeChoices.Add("PNG Image", [".png"]);

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        var bytes = _imageCodec.EncodePng(image);
        await File.WriteAllBytesAsync(file.Path, bytes);
        ShowExportStatus($"{AppStrings.Get("SavedSuccessfully")} {file.Path}", InfoBarSeverity.Success);
    }

    private async void OnExportPdfPagedClick(object sender, RoutedEventArgs e)
    {
        if (_capturedImage is null) return;
        await SavePdfAsync(_capturedImage, PdfLayoutMode.PagedA4);
    }

    private async void OnExportPdfSingleClick(object sender, RoutedEventArgs e)
    {
        if (_capturedImage is null) return;
        await SavePdfAsync(_capturedImage, PdfLayoutMode.SingleLongPage);
    }

    private async void OnSaveJpegClick(object sender, RoutedEventArgs e)
    {
        if (_capturedImage is null) return;
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _hwnd);
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        picker.SuggestedFileName = $"Capture_{DateTime.Now:yyyyMMdd_HHmmss}";
        picker.FileTypeChoices.Add("JPEG Image", [".jpg", ".jpeg"]);

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        var bytes = _imageCodec.EncodeJpeg(_capturedImage);
        await File.WriteAllBytesAsync(file.Path, bytes);
        ShowExportStatus($"{AppStrings.Get("SavedSuccessfully")} {file.Path}", InfoBarSeverity.Success);
    }

    private async Task SavePdfAsync(RawImage image, PdfLayoutMode mode)
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _hwnd);
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        picker.SuggestedFileName = $"Capture_{DateTime.Now:yyyyMMdd_HHmmss}";
        picker.FileTypeChoices.Add("PDF Document", [".pdf"]);

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        await Task.Run(() => PdfExporter.Export(image, file.Path, mode));
        ShowExportStatus($"{AppStrings.Get("SavedSuccessfully")} {file.Path}", InfoBarSeverity.Success);
    }

    private void ShowExportStatus(string message, InfoBarSeverity severity)
    {
        ExportStatusInfoBar.Message = message;
        ExportStatusInfoBar.Severity = severity;
        ExportStatusInfoBar.IsOpen = true;
    }

    #endregion

    #region Keyboard Shortcuts

    private async void OnShortcutSelectRegion(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await SelectRegionInternalAsync();
    }

    private async void OnShortcutStartManual(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await StartCaptureAsync(CaptureMode.Manual);
    }

    private async void OnShortcutStartAuto(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await StartCaptureAsync(CaptureMode.Auto);
    }

    private void OnShortcutSavePng(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_capturedImage is null) return;
        args.Handled = true;
        OnSavePngClick(this, new RoutedEventArgs());
    }

    private void OnShortcutCopyAll(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_capturedImage is null) return;
        args.Handled = true;
        OnCopyAllClick(this, new RoutedEventArgs());
    }

    private void OnShortcutFinish(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_activeSession is null) return;
        args.Handled = true;
        _activeSession.RequestFinish();
    }

    private void OnShortcutCancel(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_activeSession is not null)
        {
            args.Handled = true;
            _activeSession.Cancel();
        }
        else if (_cropSelectionImagePx is not null)
        {
            args.Handled = true;
            ClearCropSelection();
        }
    }

    #endregion
}
