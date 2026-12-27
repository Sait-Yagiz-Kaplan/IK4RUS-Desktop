using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Capture;
using ScreenCaptureMode = IK4RUS.Desktop.Core.Capture.CaptureMode;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Capture;

public partial class CaptureStudioWindow : Window
{
    private readonly ScreenCaptureService _captureService;
    private readonly MonitorService _monitorService;
    private readonly LocalOcrService _ocrService = new();
    private readonly CaptureEditorEngine _engine = new();
    private readonly ImageFormatSupportReport _formatSupport;

    private CaptureAnnotationTool _activeTool = CaptureAnnotationTool.Arrow;
    private string _activeColorHex = "#B5F5A2";
    private double _strokeThickness = 3.0;
    private bool _isDrawing;
    private Point _dragStart;
    private Shape? _liveDragShape;
    private string? _lastSavedPath;
    private string? _outputDirectory;
    private bool _suppressUiEvents;

    public CaptureEditorEngine Engine => _engine;
    public CaptureAnnotationTool ActiveTool => _activeTool;
    public string? LastSavedFilePath => _lastSavedPath;

    public event Action<string>? SendFileToShelfRequested;
    public event Action<byte[], int, int>? SendImageToClipboardStudioRequested;
    public event Action<string, BitmapSource?>? CoreTransientPreviewRequested;

    public CaptureStudioWindow(ScreenCaptureService captureService, MonitorService monitorService)
    {
        InitializeComponent();
        _captureService = captureService;
        _monitorService = monitorService;
        _formatSupport = ImageFormatSupport.Probe();

        PopulateSupportedFormats();
        ApplyLocalization();
        UpdateToolHighlight();
        _engine.DocumentChanged += OnDocumentChanged;
        LocalizationService.Instance.LanguageChanged += ApplyLocalization;
    }

    public void ConfigureDefaults(string? outputDirectory, string defaultFormat, int jpegQuality, bool includeCursor)
    {
        _outputDirectory = outputDirectory;
        _suppressUiEvents = true;
        try
        {
            CursorCheck.IsChecked = includeCursor;
            QualitySlider.Value = Math.Clamp(jpegQuality, 50, 100);
            QualityValText.Text = $"{(int)QualitySlider.Value}%";
            for (int i = 0; i < FormatCombo.Items.Count; i++)
            {
                if (FormatCombo.Items[i] is ComboBoxItem cbi &&
                    string.Equals(cbi.Tag?.ToString(), defaultFormat, StringComparison.OrdinalIgnoreCase))
                {
                    FormatCombo.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    public void LoadCapturedImage(BitmapSource image, string? statusMessage = null)
    {
        _engine.LoadImage(image);
        _lastSavedPath = null;
        if (!string.IsNullOrWhiteSpace(statusMessage))
            StatusText.Text = statusMessage;
    }

    /// <summary>
    /// Prepares a 100% synthetic preview state for controlled visual verification (zero personal desktop capture).
    /// </summary>
    public void PrepareForCapture(bool enableBeautifier = true, string templateId = "pistachio-glow")
    {
        var synth = CaptureEditorEngine.CreateSyntheticCaptureFixture(640, 360);
        _engine.LoadImage(synth);
        _engine.AddAnnotation(new CaptureAnnotation("a1", CaptureAnnotationTool.PermanentRedact, 44, 90, 264, 138, "#0A0C0B"));
        _engine.AddAnnotation(new CaptureAnnotation("a2", CaptureAnnotationTool.Arrow, 240, 200, 320, 150, "#B5F5A2", 4));
        _engine.AddAnnotation(new CaptureAnnotation("a3", CaptureAnnotationTool.NumberedStep, 330, 118, 330, 118, "#5BB8FF", 4));
        _engine.AddAnnotation(new CaptureAnnotation("a4", CaptureAnnotationTool.Rectangle, 296, 86, 584, 254, "#FFD166", 3));
        _engine.AddAnnotation(new CaptureAnnotation("a5", CaptureAnnotationTool.Text, 56, 178, 56, 178, "#FFFFFF", 3, 1.0, "Sentetik Önizleme", 15));

        if (enableBeautifier)
        {
            var cfg = CaptureBeautifierConfig.FromTemplate(templateId);
            _engine.SetBeautifier(cfg);
            _suppressUiEvents = true;
            BeautifierCheck.IsChecked = true;
            PaddingSlider.Value = cfg.PaddingPx;
            RadiusSlider.Value = cfg.CornerRadiusPx;
            PaddingValText.Text = $"{cfg.PaddingPx} px";
            RadiusValText.Text = $"{cfg.CornerRadiusPx} px";
            _suppressUiEvents = false;
        }

        OcrResultCard.Visibility = Visibility.Visible;
        OcrOutputBox.Text = "IK4RUS Synthetic Capture Fixture · 2026 (OCR Preview)";
        StatusText.Text = LocalizationService.Instance.IsTurkish
            ? "Sentetik önizleme · 5 düzenleme · Kalıcı sansür aktif (pikseller dışa aktarımda silinir)"
            : "Synthetic preview · 5 edits · Permanent redaction active";
        RefreshCanvas();
    }

    private void PopulateSupportedFormats()
    {
        FormatCombo.Items.Clear();
        FormatCombo.Items.Add(new ComboBoxItem { Content = "PNG (Kayıpsız)", Tag = "Png" });
        FormatCombo.Items.Add(new ComboBoxItem { Content = "JPEG (Sıkıştırılmış)", Tag = "Jpeg" });
        if (_formatSupport.WebpSupported)
        {
            FormatCombo.Items.Add(new ComboBoxItem { Content = "WebP (WIC)", Tag = "Webp" });
            FormatSupportHint.Text = "PNG · JPEG · WebP";
        }
        else
        {
            FormatSupportHint.Text = "PNG · JPEG (WebP codec yok)";
        }
        FormatCombo.SelectedIndex = 0;
    }

    private void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        TitleText.Text = tr ? "Screen Capture Studio" : "Screen Capture Studio";
        SubtitleText.Text = tr
            ? "Açık kullanıcı tetiklemeli · Kalıcı sansür · Yerel OCR"
            : "Explicit user-triggered · Permanent redaction · Local OCR";
        BtnUndo.Content = tr ? "↶ Geri Al" : "↶ Undo";
        BtnRedo.Content = tr ? "↷ Yinele" : "↷ Redo";
        BtnOcr.Content = tr ? "OCR Metin" : "Local OCR";
    }

    private void OnDocumentChanged()
    {
        RefreshCanvas();
    }

    private void RefreshCanvas()
    {
        if (!_engine.HasImage)
        {
            EmptyCanvasHint.Visibility = Visibility.Visible;
            CanvasViewbox.Visibility = Visibility.Collapsed;
            ImageDimensionsText.Text = LocalizationService.Instance.IsTurkish ? "Görsel yok" : "No image";
            BtnUndo.IsEnabled = false;
            BtnRedo.IsEnabled = false;
            return;
        }

        var pal = ThemeManager.Instance.CurrentPalette;
        var rendered = _engine.RenderFlattened(pal.PrimaryAccent, pal.Background);
        PreviewImage.Source = rendered;
        ImageCanvasHost.Width = rendered.PixelWidth;
        ImageCanvasHost.Height = rendered.PixelHeight;
        OverlayCanvas.Width = rendered.PixelWidth;
        OverlayCanvas.Height = rendered.PixelHeight;
        EmptyCanvasHint.Visibility = Visibility.Collapsed;
        CanvasViewbox.Visibility = Visibility.Visible;

        var raw = _engine.CurrentImage!;
        ImageDimensionsText.Text = $"{rendered.PixelWidth}×{rendered.PixelHeight} px · {_engine.Annotations.Count} katman";
        if (!_suppressUiEvents)
        {
            ResizeWBox.Text = raw.PixelWidth.ToString();
            ResizeHBox.Text = raw.PixelHeight.ToString();
        }
        BtnUndo.IsEnabled = _engine.CanUndo;
        BtnRedo.IsEnabled = _engine.CanRedo;
    }

    private int SelectedDelaySeconds() =>
        DelayCombo.SelectedItem is ComboBoxItem cbi && int.TryParse(cbi.Tag?.ToString(), out int s) ? s : 0;

    private async Task ExecuteExplicitCaptureAsync(CaptureRequest req)
    {
        bool wasVisible = IsVisible;
        if (wasVisible && req.Mode != ScreenCaptureMode.RepeatLastRegion)
        {
            Hide();
            await Task.Delay(140);
        }

        try
        {
            var res = await _captureService.CaptureAsync(req);
            if (res.Success && res.Image is not null)
            {
                _engine.LoadImage(res.Image);
                _lastSavedPath = null;
                StatusText.Text = res.Message;
            }
            else
            {
                StatusText.Text = res.ProtectedContentBlocked
                    ? "Korumalı DRM içerik tespit edildi — yakalama engellendi."
                    : res.Message;
            }
        }
        finally
        {
            if (wasVisible)
            {
                Show();
                Activate();
            }
        }
    }

    private async void BtnCapRegion_Click(object sender, RoutedEventArgs e)
    {
        var mon = _monitorService.GetPrimaryMonitor();
        Hide();
        await Task.Delay(120);
        var selector = new RegionSelectorWindow(mon);
        bool? ok = selector.ShowDialog();
        if (ok == true && selector.SelectedRegion is not null)
        {
            await ExecuteExplicitCaptureAsync(new CaptureRequest(ScreenCaptureMode.Region, SelectedDelaySeconds(), CursorCheck.IsChecked == true, RegionRect: selector.SelectedRegion));
        }
        Show();
        Activate();
    }

    private async void BtnCapFull_Click(object sender, RoutedEventArgs e) =>
        await ExecuteExplicitCaptureAsync(new CaptureRequest(ScreenCaptureMode.FullScreen, SelectedDelaySeconds(), CursorCheck.IsChecked == true));

    private async void BtnCapWindow_Click(object sender, RoutedEventArgs e) =>
        await ExecuteExplicitCaptureAsync(new CaptureRequest(ScreenCaptureMode.Window, SelectedDelaySeconds(), CursorCheck.IsChecked == true));

    private async void BtnCapAllMon_Click(object sender, RoutedEventArgs e) =>
        await ExecuteExplicitCaptureAsync(new CaptureRequest(ScreenCaptureMode.AllMonitors, SelectedDelaySeconds(), CursorCheck.IsChecked == true));

    private async void BtnCapRepeat_Click(object sender, RoutedEventArgs e) =>
        await ExecuteExplicitCaptureAsync(new CaptureRequest(ScreenCaptureMode.RepeatLastRegion, SelectedDelaySeconds(), CursorCheck.IsChecked == true));

    private void ToolBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && Enum.TryParse<CaptureAnnotationTool>(btn.Tag?.ToString(), out var tool))
        {
            _activeTool = tool;
            UpdateToolHighlight();
        }
    }

    private void UpdateToolHighlight()
    {
        foreach (var child in ToolRailPanel.Children)
        {
            if (child is Button b && b.Tag is string tag && Enum.TryParse<CaptureAnnotationTool>(tag, out var tool))
            {
                b.BorderBrush = tool == _activeTool
                    ? (Brush)TryFindResource("AccentBrush")
                    : Brushes.Transparent;
                b.BorderThickness = new Thickness(tool == _activeTool ? 1.2 : 0);
            }
        }
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
            _activeColorHex = hex;
    }

    private void StrokeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _strokeThickness = Math.Round(e.NewValue);
        if (StrokeValueText is not null) StrokeValueText.Text = $"{_strokeThickness:0} px";
    }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_engine.HasImage) return;
        _dragStart = MapDisplayPointToRawImage(e.GetPosition(ImageCanvasHost));

        if (_activeTool is CaptureAnnotationTool.Text or CaptureAnnotationTool.NumberedStep)
        {
            _engine.AddAnnotation(new CaptureAnnotation(
                Guid.NewGuid().ToString("N")[..8],
                _activeTool,
                _dragStart.X, _dragStart.Y, _dragStart.X, _dragStart.Y,
                _activeColorHex,
                _strokeThickness,
                Text: AnnotationTextInput.Text));
            return;
        }

        _isDrawing = true;
        ImageCanvasHost.CaptureMouse();
        var disp = e.GetPosition(ImageCanvasHost);
        _liveDragShape = new Rectangle
        {
            Stroke = new SolidColorBrush(ImageFormatSupport.ParseHexOrDefault(_activeColorHex, Colors.LimeGreen)),
            StrokeThickness = 2,
            StrokeDashArray = _activeTool == CaptureAnnotationTool.Crop ? new DoubleCollection([4, 3]) : null
        };
        Canvas.SetLeft(_liveDragShape, disp.X);
        Canvas.SetTop(_liveDragShape, disp.Y);
        OverlayCanvas.Children.Clear();
        OverlayCanvas.Children.Add(_liveDragShape);
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDrawing || _liveDragShape is null) return;
        var curr = e.GetPosition(ImageCanvasHost);
        var startDisp = MapRawPointToDisplay(_dragStart);
        Canvas.SetLeft(_liveDragShape, Math.Min(startDisp.X, curr.X));
        Canvas.SetTop(_liveDragShape, Math.Min(startDisp.Y, curr.Y));
        _liveDragShape.Width = Math.Abs(curr.X - startDisp.X);
        _liveDragShape.Height = Math.Abs(curr.Y - startDisp.Y);
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDrawing) return;
        _isDrawing = false;
        ImageCanvasHost.ReleaseMouseCapture();
        OverlayCanvas.Children.Clear();
        _liveDragShape = null;

        var end = MapDisplayPointToRawImage(e.GetPosition(ImageCanvasHost));
        if (Math.Abs(end.X - _dragStart.X) < 3 && Math.Abs(end.Y - _dragStart.Y) < 3) return;

        if (_activeTool == CaptureAnnotationTool.Crop)
        {
            int x = (int)Math.Min(_dragStart.X, end.X);
            int y = (int)Math.Min(_dragStart.Y, end.Y);
            int w = (int)Math.Abs(end.X - _dragStart.X);
            int h = (int)Math.Abs(end.Y - _dragStart.Y);
            if (_engine.Crop(x, y, w, h))
                StatusText.Text = $"Kırpıldı: {w}×{h} px (Ctrl+Z ile geri alınabilir)";
            return;
        }

        string color = _activeTool == CaptureAnnotationTool.PermanentRedact ? "#0A0C0B" : _activeColorHex;
        _engine.AddAnnotation(new CaptureAnnotation(
            Guid.NewGuid().ToString("N")[..8],
            _activeTool,
            _dragStart.X, _dragStart.Y, end.X, end.Y,
            color,
            _strokeThickness));
    }

    private Point MapDisplayPointToRawImage(Point p)
    {
        if (!_engine.Beautifier.Enabled) return p;
        int pad = Math.Clamp(_engine.Beautifier.PaddingPx, 0, 160);
        int hdr = _engine.Beautifier.FrameStyle == BeautifierFrameStyle.WindowBar ? 32 : 0;
        return new Point(p.X - pad, p.Y - pad - hdr);
    }

    private Point MapRawPointToDisplay(Point p)
    {
        if (!_engine.Beautifier.Enabled) return p;
        int pad = Math.Clamp(_engine.Beautifier.PaddingPx, 0, 160);
        int hdr = _engine.Beautifier.FrameStyle == BeautifierFrameStyle.WindowBar ? 32 : 0;
        return new Point(p.X + pad, p.Y + pad + hdr);
    }

    private void BtnUndo_Click(object sender, RoutedEventArgs e) => _engine.Undo();
    private void BtnRedo_Click(object sender, RoutedEventArgs e) => _engine.Redo();
    private void BtnClearAnn_Click(object sender, RoutedEventArgs e) => _engine.ClearAnnotations();

    private void BtnApplyResize_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        if (int.TryParse(ResizeWBox.Text, out int w) && int.TryParse(ResizeHBox.Text, out int h))
        {
            if (_engine.Resize(w, h))
                StatusText.Text = $"Yeniden boyutlandırıldı: {w}×{h} px";
        }
    }

    private void Beautifier_Changed(object sender, RoutedEventArgs e) => ApplyBeautifierFromUi();
    private void TemplateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyBeautifierFromUi();
    private void BeautifierSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PaddingValText is not null) PaddingValText.Text = $"{(int)PaddingSlider.Value} px";
        if (RadiusValText is not null) RadiusValText.Text = $"{(int)RadiusSlider.Value} px";
        ApplyBeautifierFromUi();
    }

    private void ApplyBeautifierFromUi()
    {
        if (_suppressUiEvents || !_engine.HasImage || BeautifierCheck is null) return;
        string tpl = (TemplateCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "pistachio-glow";
        var baseCfg = CaptureBeautifierConfig.FromTemplate(tpl);
        _engine.SetBeautifier(baseCfg with
        {
            Enabled = BeautifierCheck.IsChecked == true,
            PaddingPx = (int)(PaddingSlider?.Value ?? 44),
            CornerRadiusPx = (int)(RadiusSlider?.Value ?? 14)
        });
    }

    private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
    private void QualitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (QualityValText is not null) QualityValText.Text = $"{(int)e.NewValue}%";
    }

    private CaptureExportOptions BuildExportOptions()
    {
        string fmtTag = (FormatCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Png";
        _ = Enum.TryParse<CaptureImageFormat>(fmtTag, out var fmt);
        return new CaptureExportOptions(fmt, (int)QualitySlider.Value, "IK4RUS_Capture_{timestamp}", _outputDirectory);
    }

    private CaptureExportResult EnsureSavedToFile()
    {
        var pal = ThemeManager.Instance.CurrentPalette;
        var res = _engine.ExportToFile(BuildExportOptions(), pal.PrimaryAccent, pal.Background);
        if (res.Success) _lastSavedPath = res.FilePath;
        StatusText.Text = res.Message;
        return res;
    }

    private void BtnSaveFile_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        EnsureSavedToFile();
    }

    private void BtnCopyClip_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        var pal = ThemeManager.Instance.CurrentPalette;
        var bmp = _engine.RenderFlattened(pal.PrimaryAccent, pal.Background);
        try
        {
            System.Windows.Clipboard.SetImage(bmp);
            byte[] png = CaptureEditorEngine.EncodeBitmap(bmp, CaptureImageFormat.Png);
            SendImageToClipboardStudioRequested?.Invoke(png, bmp.PixelWidth, bmp.PixelHeight);
            StatusText.Text = "Görsel panoya ve Clipboard Studio'ya kopyalandı.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Pano hatası: {ex.Message}";
        }
    }

    private void BtnSendShelf_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        var res = EnsureSavedToFile();
        if (res.Success && !string.IsNullOrWhiteSpace(res.FilePath))
        {
            SendFileToShelfRequested?.Invoke(res.FilePath);
            StatusText.Text = $"File Shelf'e gönderildi: {System.IO.Path.GetFileName(res.FilePath)}";
        }
    }

    private void BtnSendCore_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        var pal = ThemeManager.Instance.CurrentPalette;
        var bmp = _engine.RenderFlattened(pal.PrimaryAccent, pal.Background);
        CoreTransientPreviewRequested?.Invoke($"Ekran Görüntüsü · {bmp.PixelWidth}×{bmp.PixelHeight}", bmp);
        StatusText.Text = "Dynamic Core geçici önizleme gönderildi.";
    }

    private void BtnDragExport_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || !_engine.HasImage) return;
        if (string.IsNullOrWhiteSpace(_lastSavedPath) || !File.Exists(_lastSavedPath))
        {
            var res = EnsureSavedToFile();
            if (!res.Success || string.IsNullOrWhiteSpace(res.FilePath)) return;
        }

        var data = new DataObject(DataFormats.FileDrop, new[] { _lastSavedPath! });
        DragDrop.DoDragDrop(BtnDragExport, data, DragDropEffects.Copy);
    }

    private async void BtnOcr_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        StatusText.Text = "Yerel Windows OCR çalıştırılıyor...";
        var res = await _ocrService.RecognizeAsync(_engine.RenderFlattened());
        OcrResultCard.Visibility = Visibility.Visible;
        if (res.Success && !string.IsNullOrWhiteSpace(res.Text))
        {
            OcrOutputBox.Text = res.Text;
            try { System.Windows.Clipboard.SetText(res.Text); } catch { }
            StatusText.Text = $"OCR tamamlandı ({res.Text.Length} karakter panoya kopyalandı).";
        }
        else
        {
            OcrOutputBox.Text = res.Diagnostic;
            StatusText.Text = res.Diagnostic;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Hide();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Hide(); e.Handled = true; return; }
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (e.Key == Key.Z) { _engine.Undo(); e.Handled = true; }
            else if (e.Key == Key.Y) { _engine.Redo(); e.Handled = true; }
            else if (e.Key == Key.S) { BtnSaveFile_Click(this, new RoutedEventArgs()); e.Handled = true; }
            else if (e.Key == Key.C && !(Keyboard.FocusedElement is TextBox)) { BtnCopyClip_Click(this, new RoutedEventArgs()); e.Handled = true; }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _engine.DocumentChanged -= OnDocumentChanged;
        LocalizationService.Instance.LanguageChanged -= ApplyLocalization;
        base.OnClosed(e);
    }
}
