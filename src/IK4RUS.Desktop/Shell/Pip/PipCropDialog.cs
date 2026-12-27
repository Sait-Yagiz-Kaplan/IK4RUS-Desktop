using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Pip;

/// <summary>
/// Safe visual & numeric crop-region selector for Universal PiP (DWM `rcSource` coordinates).
/// Operates strictly in source-window pixel coordinates without capturing the desktop or modifying the target app.
/// </summary>
public sealed class PipCropDialog : Window
{
    private readonly DwmPixelSize _sourceSize;
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent, ClipToBounds = true, Cursor = Cursors.Cross };
    private readonly Rectangle _selectionRect = new() { StrokeThickness = 1.6, Visibility = Visibility.Collapsed };
    private readonly TextBlock _coordReadout = new() { FontSize = 11, Margin = new Thickness(0, 6, 0, 8) };
    private Point _dragStart;
    private bool _dragging;

    public DwmPixelRect? SelectedCrop { get; private set; }

    public PipCropDialog(DwmPixelSize sourceSize, string sourceTitle)
    {
        _sourceSize = sourceSize.IsValid ? sourceSize : new DwmPixelSize(1280, 720);
        bool tr = LocalizationService.Instance.IsTurkish;

        Title = tr ? "Universal PiP · Kırpma Bölgesi Seç" : "Universal PiP · Select Crop Region";
        Width = 480;
        Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;

        var accent = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen;
        var accentWash = TryFindResource("AccentWashBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(64, 181, 245, 162));
        _selectionRect.Stroke = accent;
        _selectionRect.Fill = accentWash;

        var rootBorder = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = TryFindResource("OverlaySurfaceBrush") as Brush ?? Brushes.Black,
            BorderBrush = TryFindResource("SpecularBorderBrush") as Brush ?? Brushes.Gray,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            Margin = new Thickness(8)
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock
        {
            Text = tr ? "Kırpma Bölgesini Sürükleyerek Seçin" : "Drag to Select Source Crop Region",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = TryFindResource("TextBrush") as Brush ?? Brushes.White
        });
        header.Children.Add(new TextBlock
        {
            Text = $"{sourceTitle} ({_sourceSize.Width}×{_sourceSize.Height} px)",
            FontSize = 11,
            Foreground = TryFindResource("MutedTextBrush") as Brush ?? Brushes.Gray,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        var canvasFrame = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = TryFindResource("ElevatedBrush") as Brush ?? Brushes.DimGray,
            BorderBrush = TryFindResource("HairlineSubtleBrush") as Brush ?? Brushes.Gray,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = _canvas
        };
        _canvas.Children.Add(_selectionRect);
        _canvas.MouseLeftButtonDown += Canvas_MouseDown;
        _canvas.MouseMove += Canvas_MouseMove;
        _canvas.MouseLeftButtonUp += Canvas_MouseUp;
        Grid.SetRow(canvasFrame, 1);
        grid.Children.Add(canvasFrame);

        _coordReadout.Text = tr ? "Bölge seçilmedi (tüm pencere)" : "No region selected (full window)";
        _coordReadout.Foreground = TryFindResource("SecondaryTextBrush") as Brush ?? Brushes.LightGray;
        Grid.SetRow(_coordReadout, 2);
        grid.Children.Add(_coordReadout);

        var btnRow = new DockPanel();
        var presets = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(presets, Dock.Left);

        presets.Children.Add(MakePresetButton(tr ? "Sol Yarı" : "Left Half", () => SetNormalizedCrop(0, 0, 0.5, 1)));
        presets.Children.Add(MakePresetButton(tr ? "Sağ Yarı" : "Right Half", () => SetNormalizedCrop(0.5, 0, 1, 1)));
        presets.Children.Add(MakePresetButton(tr ? "Orta 16:9" : "Center 16:9", () => SetNormalizedCrop(0.15, 0.15, 0.85, 0.85)));

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        var btnCancel = new Button { Content = tr ? "İptal" : "Cancel", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), Style = TryFindResource("GhostButtonStyle") as Style };
        btnCancel.Click += (_, _) => { DialogResult = false; Close(); };
        var btnApply = new Button { Content = tr ? "Kırpmayı Uygula" : "Apply Crop", Padding = new Thickness(12, 4, 12, 4), Style = TryFindResource("AccentButtonStyle") as Style };
        btnApply.Click += (_, _) =>
        {
            if (!SelectedCrop.HasValue) SetNormalizedCrop(0.15, 0.15, 0.85, 0.85);
            DialogResult = true;
            Close();
        };
        actions.Children.Add(btnCancel);
        actions.Children.Add(btnApply);

        btnRow.Children.Add(actions);
        btnRow.Children.Add(presets);
        Grid.SetRow(btnRow, 3);
        grid.Children.Add(btnRow);

        rootBorder.Child = grid;
        Content = rootBorder;
    }

    private Button MakePresetButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = 10.5,
            Padding = new Thickness(7, 3, 7, 3),
            Margin = new Thickness(0, 0, 4, 0),
            Style = TryFindResource("SurfaceButtonStyle") as Style
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void SetNormalizedCrop(double nx1, double ny1, double nx2, double ny2)
    {
        int l = (int)Math.Round(_sourceSize.Width * nx1);
        int t = (int)Math.Round(_sourceSize.Height * ny1);
        int r = (int)Math.Round(_sourceSize.Width * nx2);
        int b = (int)Math.Round(_sourceSize.Height * ny2);
        SelectedCrop = new DwmPixelRect(l, t, r, b);
        _coordReadout.Text = $"Crop: ({l}, {t}) → {r - l}×{b - t} px";

        if (_canvas.ActualWidth > 10 && _canvas.ActualHeight > 10)
        {
            Canvas.SetLeft(_selectionRect, _canvas.ActualWidth * nx1);
            Canvas.SetTop(_selectionRect, _canvas.ActualHeight * ny1);
            _selectionRect.Width = _canvas.ActualWidth * (nx2 - nx1);
            _selectionRect.Height = _canvas.ActualHeight * (ny2 - ny1);
            _selectionRect.Visibility = Visibility.Visible;
        }
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _dragStart = e.GetPosition(_canvas);
        _canvas.CaptureMouse();
        _selectionRect.Visibility = Visibility.Visible;
        UpdateDragRect(_dragStart);
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragging) UpdateDragRect(e.GetPosition(_canvas));
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _canvas.ReleaseMouseCapture();
        UpdateDragRect(e.GetPosition(_canvas));
    }

    private void UpdateDragRect(Point current)
    {
        double cw = Math.Max(1, _canvas.ActualWidth);
        double ch = Math.Max(1, _canvas.ActualHeight);
        double x1 = Math.Clamp(Math.Min(_dragStart.X, current.X), 0, cw);
        double y1 = Math.Clamp(Math.Min(_dragStart.Y, current.Y), 0, ch);
        double x2 = Math.Clamp(Math.Max(_dragStart.X, current.X), 0, cw);
        double y2 = Math.Clamp(Math.Max(_dragStart.Y, current.Y), 0, ch);

        Canvas.SetLeft(_selectionRect, x1);
        Canvas.SetTop(_selectionRect, y1);
        _selectionRect.Width = Math.Max(1, x2 - x1);
        _selectionRect.Height = Math.Max(1, y2 - y1);

        int l = (int)Math.Round((x1 / cw) * _sourceSize.Width);
        int t = (int)Math.Round((y1 / ch) * _sourceSize.Height);
        int r = (int)Math.Round((x2 / cw) * _sourceSize.Width);
        int b = (int)Math.Round((y2 / ch) * _sourceSize.Height);
        if (r - l >= 16 && b - t >= 16)
        {
            SelectedCrop = new DwmPixelRect(l, t, r, b);
            _coordReadout.Text = $"Crop: ({l}, {t}) → {r - l}×{b - t} px";
        }
    }
}
