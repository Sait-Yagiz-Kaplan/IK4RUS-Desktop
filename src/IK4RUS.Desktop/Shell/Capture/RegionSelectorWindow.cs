using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Capture;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Capture;

/// <summary>
/// Explicit user-triggered translucent crosshair region selection overlay spanning the target/virtual desktop.
/// Esc cancels immediately with zero capture performed. Never invoked automatically in headless tests.
/// </summary>
public sealed class RegionSelectorWindow : Window
{
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Color.FromArgb(72, 8, 12, 10)) };
    private readonly Rectangle _selectionRect = new()
    {
        Stroke = new SolidColorBrush(Color.FromRgb(181, 245, 162)),
        StrokeThickness = 2,
        Fill = new SolidColorBrush(Color.FromArgb(32, 181, 245, 162)),
        Visibility = Visibility.Collapsed
    };
    private readonly Border _dimBadge;
    private readonly TextBlock _dimText;
    private Point _startDip;
    private bool _dragging;
    private readonly double _dpiScaleX;
    private readonly double _dpiScaleY;
    private readonly int _originPxX;
    private readonly int _originPxY;

    public CapturePixelRect? SelectedRegion { get; private set; }

    public RegionSelectorWindow(MonitorInfoModel monitor)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.Cross;

        _dpiScaleX = monitor.DpiX > 0 ? monitor.DpiX / 96.0 : 1.0;
        _dpiScaleY = monitor.DpiY > 0 ? monitor.DpiY / 96.0 : 1.0;
        _originPxX = monitor.PixelLeft;
        _originPxY = monitor.PixelTop;

        Left = monitor.PixelLeft / _dpiScaleX;
        Top = monitor.PixelTop / _dpiScaleY;
        Width = monitor.PixelWidth / _dpiScaleX;
        Height = monitor.PixelHeight / _dpiScaleY;

        _dimText = new TextBlock
        {
            Text = LocalizationService.Instance.IsTurkish
                ? "Bölge seçmek için sürükle · Esc iptal"
                : "Drag to select region · Esc to cancel",
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold
        };
        _dimBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(215, 14, 18, 16)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 181, 245, 162)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            Child = _dimText
        };
        Canvas.SetLeft(_dimBadge, 20);
        Canvas.SetTop(_dimBadge, 20);

        _canvas.Children.Add(_selectionRect);
        _canvas.Children.Add(_dimBadge);
        Content = _canvas;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                SelectedRegion = null;
                DialogResult = false;
                Close();
            }
        };

        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            _startDip = e.GetPosition(_canvas);
            _dragging = true;
            _canvas.CaptureMouse();
            _selectionRect.Visibility = Visibility.Visible;
            UpdateRect(_startDip, _startDip);
        };

        _canvas.MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            UpdateRect(_startDip, e.GetPosition(_canvas));
        };

        _canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            _canvas.ReleaseMouseCapture();
            var end = e.GetPosition(_canvas);
            int x = _originPxX + (int)Math.Round(Math.Min(_startDip.X, end.X) * _dpiScaleX);
            int y = _originPxY + (int)Math.Round(Math.Min(_startDip.Y, end.Y) * _dpiScaleY);
            int w = (int)Math.Round(Math.Abs(end.X - _startDip.X) * _dpiScaleX);
            int h = (int)Math.Round(Math.Abs(end.Y - _startDip.Y) * _dpiScaleY);
            if (w >= 8 && h >= 8)
            {
                SelectedRegion = new CapturePixelRect(x, y, w, h);
                DialogResult = true;
            }
            else
            {
                SelectedRegion = null;
                DialogResult = false;
            }
            Close();
        };
    }

    private void UpdateRect(Point a, Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double w = Math.Abs(b.X - a.X);
        double h = Math.Abs(b.Y - a.Y);
        Canvas.SetLeft(_selectionRect, x);
        Canvas.SetTop(_selectionRect, y);
        _selectionRect.Width = w;
        _selectionRect.Height = h;
        int pw = (int)Math.Round(w * _dpiScaleX);
        int ph = (int)Math.Round(h * _dpiScaleY);
        _dimText.Text = $"{pw} × {ph} px · Esc iptal";
        Canvas.SetLeft(_dimBadge, Math.Max(12, Math.Min(Width - 190, x)));
        Canvas.SetTop(_dimBadge, Math.Max(12, y - 36));
    }
}
