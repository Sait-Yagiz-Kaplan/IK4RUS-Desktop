using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

// ==================== 01 — CLOCK (6 DESIGNS, 12/24H, SECONDS, TZ, TR/EN) ====================
internal sealed class ClockWidgetView : IWidgetView
{
    private readonly Grid _root = new();
    private readonly DockPanel _headerRow = new() { LastChildFill = false, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _designLabel = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _cycleDesignBtn;
    private readonly Button _formatBtn;
    private readonly Button _tzBtn;

    private static readonly (string Id, string ShortLabel)[] QuickTimeZones =
    [
        ("", "LOC"),
        ("UTC", "UTC"),
        ("Turkey Standard Time", "IST"),
        ("GMT Standard Time", "LON"),
        ("Eastern Standard Time", "NYC"),
        ("Tokyo Standard Time", "TYO")
    ];
    private readonly StackPanel _textStack = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DotMatrixDisplay _dotMatrix = new() { DotSize = 2.6, DotSpacing = 1.4, CharSpacing = 4.2, RoundDots = true };
    private readonly TextBlock _digitalText = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 34, FontWeight = FontWeights.SemiBold };
    private readonly StackPanel _flipRow = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    private readonly Border _flipHourTile = new() { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 4, 0) };
    private readonly TextBlock _flipHourText = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 28, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _flipColon = new() { Text = ":", FontFamily = WidgetUiFactory.MonoFont, FontSize = 26, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 2) };
    private readonly Border _flipMinTile = new() { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 8, 4) };
    private readonly TextBlock _flipMinText = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 28, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _dateText = new() { FontSize = 11.5, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Canvas _analogCanvas = new() { Width = 104, Height = 104, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Ellipse _analogRing = new() { Width = 102, Height = 102, StrokeThickness = 1.5 };
    private readonly Line _hourHand = new() { X1 = 52, Y1 = 52, StrokeThickness = 3.0, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Line _minuteHand = new() { X1 = 52, Y1 = 52, StrokeThickness = 2.0, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Line _secondHand = new() { X1 = 52, Y1 = 52, StrokeThickness = 1.2 };

    private readonly Ik4rusServiceHub _hub;
    private readonly IDisposable _tickSub;
    private WidgetInstanceConfig _cfg;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _cfg.InstanceId;
    public string WidgetTypeId => "clock";
    public FrameworkElement RootElement => _root;
    public string ActiveTimeZoneId => ClockWidgetEngine.ResolveTimeZone(_cfg.CustomSettings.GetValueOrDefault("timezone")).Id;
    public string DateTextValue => _dateText.Text;

    public ClockWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _cfg = config;
        _hub = hub;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _cycleDesignBtn = WidgetUiFactory.MakeMiniButton("Stil", WidgetUiFactory.L("Saat tasarımını değiştir", "Switch clock style"), 9.5);
        _cycleDesignBtn.Click += (_, _) => CycleDesign();
        _formatBtn = WidgetUiFactory.MakeMiniButton("24s", WidgetUiFactory.L("12/24 saat", "12/24 hour"), 9.5);
        _formatBtn.Click += (_, _) => Toggle24Hour();
        _tzBtn = WidgetUiFactory.MakeMiniButton("LOC", WidgetUiFactory.L("Saat dilimini değiştir", "Switch time zone"), 9.5);
        _tzBtn.Click += (_, _) => CycleTimeZone();

        DockPanel.SetDock(_designLabel, Dock.Left);
        DockPanel.SetDock(_formatBtn, Dock.Right);
        DockPanel.SetDock(_tzBtn, Dock.Right);
        DockPanel.SetDock(_cycleDesignBtn, Dock.Right);
        _headerRow.Children.Add(_designLabel);
        _headerRow.Children.Add(_formatBtn);
        _headerRow.Children.Add(_tzBtn);
        _headerRow.Children.Add(_cycleDesignBtn);
        Grid.SetRow(_headerRow, 0);
        _root.Children.Add(_headerRow);

        _analogCanvas.Children.Add(_analogRing);
        _analogCanvas.Children.Add(_hourHand);
        _analogCanvas.Children.Add(_minuteHand);
        _analogCanvas.Children.Add(_secondHand);

        _flipHourTile.Child = _flipHourText;
        _flipMinTile.Child = _flipMinText;
        _flipRow.Children.Add(_flipHourTile);
        _flipRow.Children.Add(_flipColon);
        _flipRow.Children.Add(_flipMinTile);

        _textStack.Children.Add(_dotMatrix);
        _textStack.Children.Add(_flipRow);
        _textStack.Children.Add(_digitalText);
        _textStack.Children.Add(_dateText);

        var bodyGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        bodyGrid.Children.Add(_textStack);
        bodyGrid.Children.Add(_analogCanvas);
        Grid.SetRow(bodyGrid, 1);
        _root.Children.Add(bodyGrid);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh();
        _tickSub = hub.WidgetRenderScheduler.Schedule(InstanceId, 1000, () => _root.Dispatcher.BeginInvoke(Refresh), config.IsVisible);
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => _root.Dispatcher.BeginInvoke(Refresh);

    public void CycleDesign()
    {
        var cur = ClockWidgetEngine.ParseDesign(_cfg.CustomSettings.GetValueOrDefault("design"));
        var all = ClockWidgetEngine.AllDesigns;
        int nextIdx = 0;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] == cur) { nextIdx = (i + 1) % all.Count; break; }
        }
        _cfg.CustomSettings["design"] = all[nextIdx].ToString();
        PersistCustomSettings();
        Refresh();
    }

    public void Toggle24Hour()
    {
        bool use24 = !string.Equals(_cfg.CustomSettings.GetValueOrDefault("hourFormat"), "12", StringComparison.OrdinalIgnoreCase);
        _cfg.CustomSettings["hourFormat"] = use24 ? "12" : "24";
        PersistCustomSettings();
        Refresh();
    }

    public string SetTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            _cfg.CustomSettings.Remove("timezone");
        else
            _cfg.CustomSettings["timezone"] = timeZoneId.Trim();

        PersistCustomSettings();
        Refresh();
        return ActiveTimeZoneId;
    }

    public string CycleTimeZone()
    {
        string cur = _cfg.CustomSettings.GetValueOrDefault("timezone") ?? string.Empty;
        int idx = Array.FindIndex(QuickTimeZones, z => z.Id.Equals(cur, StringComparison.OrdinalIgnoreCase));
        var next = QuickTimeZones[(idx + 1) % QuickTimeZones.Length];
        return SetTimeZone(next.Id);
    }

    private void PersistCustomSettings()
    {
        var stored = _hub.WidgetLayout.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(_cfg.InstanceId, StringComparison.OrdinalIgnoreCase));
        if (stored is not null)
        {
            if (!ReferenceEquals(stored.CustomSettings, _cfg.CustomSettings))
            {
                stored.CustomSettings.Clear();
                foreach (var kv in _cfg.CustomSettings) stored.CustomSettings[kv.Key] = kv.Value;
            }
            _hub.WidgetLayout.SaveLayout(_hub.WidgetLayout.ActiveLayout);
        }
    }

    private void Refresh()
    {
        var design = ClockWidgetEngine.ParseDesign(_cfg.CustomSettings.GetValueOrDefault("design"));
        bool use24 = !string.Equals(_cfg.CustomSettings.GetValueOrDefault("hourFormat"), "12", StringComparison.OrdinalIgnoreCase);
        bool showSec = !string.Equals(_cfg.CustomSettings.GetValueOrDefault("showSeconds"), "false", StringComparison.OrdinalIgnoreCase);
        string lang = _cfg.CustomSettings.GetValueOrDefault("language") ?? (WidgetUiFactory.IsTr ? "tr" : "en");
        string? tz = _cfg.CustomSettings.GetValueOrDefault("timezone");
        bool vertical = string.Equals(_cfg.CustomSettings.GetValueOrDefault("orientation"), "vertical", StringComparison.OrdinalIgnoreCase);

        var snap = ClockWidgetEngine.BuildSnapshot(DateTime.UtcNow, design, use24, showSec, lang, tz, vertical);
        _designLabel.Text = design.ToString().ToUpperInvariant();
        _formatBtn.Content = use24 ? "24h" : "12h";
        _cycleDesignBtn.Content = WidgetUiFactory.L("Stil", "Style");
        string tzBadge = ResolveTimeZoneShortLabel(tz);
        _tzBtn.Content = tzBadge;
        _tzBtn.ToolTip = $"{WidgetUiFactory.L("Saat dilimi", "Time zone")}: {snap.TimeZoneLabel}";

        _analogCanvas.Visibility = design == ClockDesignStyle.Analog ? Visibility.Visible : Visibility.Collapsed;
        _textStack.Visibility = design == ClockDesignStyle.Analog ? Visibility.Collapsed : Visibility.Visible;
        _dotMatrix.Visibility = design == ClockDesignStyle.DotMatrix ? Visibility.Visible : Visibility.Collapsed;
        _flipRow.Visibility = design == ClockDesignStyle.FlipClock ? Visibility.Visible : Visibility.Collapsed;
        _digitalText.Visibility = design is ClockDesignStyle.MinimalDigital or ClockDesignStyle.Typography or ClockDesignStyle.Compact
            ? Visibility.Visible : Visibility.Collapsed;

        string timeStr = showSec && design != ClockDesignStyle.Compact ? $"{snap.TimeMain}:{snap.SecondsText}" : snap.TimeMain;
        if (!string.IsNullOrEmpty(snap.AmPmSuffix)) timeStr += " " + snap.AmPmSuffix;

        _dotMatrix.Text = snap.TimeMain;
        if (design == ClockDesignStyle.FlipClock)
        {
            var parts = snap.TimeMain.Split(':');
            _flipHourText.Text = parts.Length > 0 ? parts[0] : "00";
            _flipMinText.Text = parts.Length > 1 ? parts[1] : "00";
        }
        _digitalText.Text = vertical ? snap.TimeMain.Replace(":", "\n") : timeStr;
        if (design == ClockDesignStyle.Typography)
            _digitalText.ClearValue(TextBlock.FontFamilyProperty);
        else
            _digitalText.FontFamily = WidgetUiFactory.MonoFont;
        _digitalText.FontWeight = design == ClockDesignStyle.Typography ? FontWeights.Light : FontWeights.SemiBold;
        _dateText.Text = string.IsNullOrWhiteSpace(tz)
            ? $"{snap.WeekdayText}, {snap.DateText}"
            : $"{snap.WeekdayText}, {snap.DateText} · {tzBadge}";

        if (design == ClockDesignStyle.Analog)
        {
            SetHand(_hourHand, snap.HourAngleDeg, 26);
            SetHand(_minuteHand, snap.MinuteAngleDeg, 38);
            SetHand(_secondHand, snap.SecondAngleDeg, 42);
        }
    }

    private static void SetHand(Line line, double deg, double len)
    {
        double rad = (deg - 90.0) * Math.PI / 180.0;
        line.X2 = 52.0 + Math.Cos(rad) * len;
        line.Y2 = 52.0 + Math.Sin(rad) * len;
    }

    public void ApplyConfig(WidgetInstanceConfig config)
    {
        _cfg = config;
        _digitalText.FontSize = 32 * config.FontSizeScale;
        _flipHourText.FontSize = 26 * config.FontSizeScale;
        _flipMinText.FontSize = 26 * config.FontSizeScale;
        Refresh();
    }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _designLabel.Foreground = _theme.Accent;
        _dotMatrix.LitBrush = _theme.Accent;
        _dotMatrix.UnlitBrush = _theme.Divider;
        _digitalText.Foreground = _theme.PrimaryText;
        _dateText.Foreground = _theme.SecondaryText;
        _flipHourTile.Background = _theme.ElevatedSurface;
        _flipHourTile.BorderBrush = _theme.Border;
        _flipHourText.Foreground = _theme.PrimaryText;
        _flipColon.Foreground = _theme.Accent;
        _flipMinTile.Background = _theme.ElevatedSurface;
        _flipMinTile.BorderBrush = _theme.Border;
        _flipMinText.Foreground = _theme.PrimaryText;
        _analogRing.Stroke = _theme.Border;
        _hourHand.Stroke = _theme.PrimaryText;
        _minuteHand.Stroke = _theme.SecondaryText;
        _secondHand.Stroke = _theme.Accent;
        WidgetUiFactory.StyleButton(_cycleDesignBtn, _theme);
        WidgetUiFactory.StyleButton(_formatBtn, _theme);
        WidgetUiFactory.StyleButton(_tzBtn, _theme, isActive: !string.IsNullOrWhiteSpace(_cfg.CustomSettings.GetValueOrDefault("timezone")));
    }

    private static string ResolveTimeZoneShortLabel(string? tzId)
    {
        if (string.IsNullOrWhiteSpace(tzId)) return WidgetUiFactory.L("YEREL", "LOC");
        foreach (var q in QuickTimeZones)
        {
            if (q.Id.Equals(tzId, StringComparison.OrdinalIgnoreCase)) return q.ShortLabel;
        }
        return tzId.Length <= 5 ? tzId.ToUpperInvariant() : tzId[..3].ToUpperInvariant();
    }

    public void Pause() { }
    public void Resume() => Refresh();
    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _tickSub.Dispose();
    }
}


// ==================== 02 — CALENDAR (TODAY / WEEK / MONTH + RECURRING + REMINDERS + ICS IMPORT/EXPORT) ====================
internal sealed class CalendarWidgetView : IWidgetView
{
    private readonly Grid _root = new();
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _modeBtn;
    private readonly Button _addToggleBtn;
    private readonly Button _icsImportBtn;
    private readonly Button _icsExportBtn;
    private readonly StackPanel _addPanel = new() { Orientation = Orientation.Vertical, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBox _titleBox;
    private readonly TextBox _timeBox;
    private readonly Button _saveEventBtn;
    private readonly System.Windows.Controls.Primitives.UniformGrid _monthGrid = new() { Columns = 7, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel _eventsList = new() { Margin = new Thickness(0, 4, 0, 0) };
    private static readonly string[] CategoryFilterCycle = ["All", "General", "Work", "Personal", "Focus"];
    private static readonly CalendarRecurrence[] RecurrenceCycle =
    [
        CalendarRecurrence.None,
        CalendarRecurrence.Daily,
        CalendarRecurrence.Weekly,
        CalendarRecurrence.Monthly,
        CalendarRecurrence.Yearly
    ];
    private static readonly int[] ReminderCycle = [15, 5, 30, 0];
    private readonly Ik4rusServiceHub _hub;
    private readonly CalendarService _cal;
    private readonly string _id;
    private readonly Button _prevPeriodBtn;
    private readonly Button _todayBtn;
    private readonly Button _nextPeriodBtn;
    private readonly Button _catFilterBtn;
    private readonly Button _newCatBtn;
    private readonly Button _newRecurBtn;
    private readonly Button _newRemBtn;

    private DateTime _selectedDate = DateTime.Today;
    private int _viewMode; // 0=Today, 1=Week, 2=Month
    private int _catFilterIndex;
    private int _newEventCatIndex = 1; // General
    private int _newEventRecurIndex;   // None
    private int _newEventRemIndex;     // 15m
    private string? _editingEventId;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "calendar";
    public FrameworkElement RootElement => _root;
    public DateTime SelectedDateValue => _selectedDate;
    public string? EditingEventId => _editingEventId;
    public string ActiveCategoryFilter => CategoryFilterCycle[_catFilterIndex];
    public CalendarRecurrence SelectedNewRecurrence => RecurrenceCycle[_newEventRecurIndex];
    public int SelectedNewReminderMinutes => ReminderCycle[_newEventRemIndex];

    public CalendarWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _hub = hub;
        _cal = hub.Calendar;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var topBar = new DockPanel { LastChildFill = false };
        _prevPeriodBtn = WidgetUiFactory.MakeMiniButton("‹", WidgetUiFactory.L("Önceki gün/hafta/ay", "Previous day/week/month"), 10);
        _prevPeriodBtn.Click += (_, _) => NavigatePeriod(-1);
        _todayBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Bugün", "Today"), WidgetUiFactory.L("Bugüne dön", "Jump to today"), 9.5);
        _todayBtn.Click += (_, _) => { _selectedDate = DateTime.Today; Refresh(); };
        _nextPeriodBtn = WidgetUiFactory.MakeMiniButton("›", WidgetUiFactory.L("Sonraki gün/hafta/ay", "Next day/week/month"), 10);
        _nextPeriodBtn.Click += (_, _) => NavigatePeriod(1);
        _catFilterBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Tümü", "All"), WidgetUiFactory.L("Kategori filtresi", "Category filter"), 9.5);
        _catFilterBtn.Click += (_, _) => CycleCategoryFilter();
        _modeBtn = WidgetUiFactory.MakeMiniButton("Gün", WidgetUiFactory.L("Görünüm: Gün / Hafta / Ay", "View: Day / Week / Month"), 9.5);
        _modeBtn.Click += (_, _) => { _viewMode = (_viewMode + 1) % 3; Refresh(); };
        _icsImportBtn = WidgetUiFactory.MakeMiniButton("ICS↓", WidgetUiFactory.L(".ics takvim içe aktar", "Import .ics calendar"), 9);
        _icsImportBtn.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Title = "Import Calendar (.ics)", Filter = "iCalendar (*.ics)|*.ics" };
            if (dlg.ShowDialog() == true) ImportEventsFromIcsFile(dlg.FileName);
        };
        _icsExportBtn = WidgetUiFactory.MakeMiniButton("ICS↑", WidgetUiFactory.L(".ics takvim dışa aktar", "Export .ics calendar"), 9);
        _icsExportBtn.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { Title = "Export Calendar (.ics)", Filter = "iCalendar (*.ics)|*.ics", FileName = "ik4rus-calendar.ics" };
            if (dlg.ShowDialog() == true) ExportEventsToIcsFile(dlg.FileName);
        };
        _addToggleBtn = WidgetUiFactory.MakeMiniButton("+", WidgetUiFactory.L("Etkinlik ekle", "Add event"), 10);
        _addToggleBtn.Click += (_, _) =>
        {
            _editingEventId = null;
            if (_saveEventBtn is not null) _saveEventBtn.Content = WidgetUiFactory.L("Ekle", "Add");
            _addPanel.Visibility = _addPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (_addPanel.Visibility == Visibility.Visible) _titleBox?.Focus();
        };
        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_addToggleBtn, Dock.Right);
        topBar.Children.Add(_header);
        topBar.Children.Add(_addToggleBtn);
        Grid.SetRow(topBar, 0);
        _root.Children.Add(topBar);

        var actionsBar = new WrapPanel { Margin = new Thickness(0, 4, 0, 2) };
        actionsBar.Children.Add(_prevPeriodBtn);
        actionsBar.Children.Add(_todayBtn);
        actionsBar.Children.Add(_nextPeriodBtn);
        actionsBar.Children.Add(_catFilterBtn);
        actionsBar.Children.Add(_modeBtn);
        actionsBar.Children.Add(_icsImportBtn);
        actionsBar.Children.Add(_icsExportBtn);
        Grid.SetRow(actionsBar, 1);
        _root.Children.Add(actionsBar);

        var addRow1 = new DockPanel();
        _saveEventBtn = WidgetUiFactory.MakeAccentButton(WidgetUiFactory.L("Ekle", "Add"), null, 10);
        _saveEventBtn.Margin = new Thickness(4, 0, 0, 0);
        _saveEventBtn.Click += (_, _) => AddQuickEvent();
        _timeBox = WidgetUiFactory.MakeInputBox("HH:mm", 10.5);
        _timeBox.Width = 52;
        _timeBox.Text = $"{Math.Clamp(DateTime.Now.Hour + 1, 9, 21):D2}:00";
        _timeBox.Margin = new Thickness(4, 0, 0, 0);
        _timeBox.ToolTip = WidgetUiFactory.L("Başlangıç saati (SS:dd)", "Start time (HH:mm)");
        _titleBox = WidgetUiFactory.MakeInputBox(WidgetUiFactory.L("Etkinlik başlığı", "Event title"), 11);
        _titleBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddQuickEvent(); };
        DockPanel.SetDock(_saveEventBtn, Dock.Right);
        DockPanel.SetDock(_timeBox, Dock.Right);
        addRow1.Children.Add(_saveEventBtn);
        addRow1.Children.Add(_timeBox);
        addRow1.Children.Add(_titleBox);

        var addRow2 = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        _newCatBtn = WidgetUiFactory.MakeMiniButton("General", WidgetUiFactory.L("Etkinlik kategorisi", "Event category"), 9.5);
        _newCatBtn.Click += (_, _) =>
        {
            _newEventCatIndex = _newEventCatIndex >= CategoryFilterCycle.Length - 1 ? 1 : _newEventCatIndex + 1;
            _newCatBtn.Content = CategoryFilterCycle[_newEventCatIndex];
        };
        _newRecurBtn = WidgetUiFactory.MakeMiniButton("Tek", WidgetUiFactory.L("Yineleme: Tek / Günlük / Haftalık / Aylık / Yıllık", "Recurrence: Once / Daily / Weekly / Monthly / Yearly"), 9.5);
        _newRecurBtn.Click += (_, _) =>
        {
            CycleNewRecurrence();
            _newRecurBtn.Content = FormatRecurrenceShort(SelectedNewRecurrence);
        };
        _newRemBtn = WidgetUiFactory.MakeMiniButton("⏰15m", WidgetUiFactory.L("Hatırlatma süresi (dk)", "Reminder lead time (min)"), 9.5);
        _newRemBtn.Click += (_, _) =>
        {
            CycleNewReminder();
            _newRemBtn.Content = SelectedNewReminderMinutes > 0 ? $"⏰{SelectedNewReminderMinutes}m" : "⏰Off";
        };
        addRow2.Children.Add(_newCatBtn);
        addRow2.Children.Add(_newRecurBtn);
        addRow2.Children.Add(_newRemBtn);

        _addPanel.Children.Add(addRow1);
        _addPanel.Children.Add(addRow2);
        Grid.SetRow(_addPanel, 2);
        _root.Children.Add(_addPanel);

        Grid.SetRow(_monthGrid, 3);
        _root.Children.Add(_monthGrid);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _eventsList };
        Grid.SetRow(scroll, 4);
        _root.Children.Add(scroll);

        _cal.EventsChanged += OnChanged;
        LocalizationService.Instance.LanguageChanged += OnChanged;
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh();
    }

    public void CycleCategoryFilter()
    {
        _catFilterIndex = (_catFilterIndex + 1) % CategoryFilterCycle.Length;
        Refresh();
    }

    public void CycleNewRecurrence() => _newEventRecurIndex = (_newEventRecurIndex + 1) % RecurrenceCycle.Length;
    public void CycleNewReminder() => _newEventRemIndex = (_newEventRemIndex + 1) % ReminderCycle.Length;

    private static string FormatRecurrenceShort(CalendarRecurrence r) => r switch
    {
        CalendarRecurrence.Daily => WidgetUiFactory.L("↻Gün", "↻Day"),
        CalendarRecurrence.Weekly => WidgetUiFactory.L("↻Hft", "↻Wk"),
        CalendarRecurrence.Monthly => WidgetUiFactory.L("↻Ay", "↻Mo"),
        CalendarRecurrence.Yearly => WidgetUiFactory.L("↻Yıl", "↻Yr"),
        _ => WidgetUiFactory.L("Tek", "Once")
    };

    public CalendarEventItem? AddEventInteractive(
        string title,
        DateTime? startLocal = null,
        string? category = null,
        CalendarRecurrence? recurrence = null,
        int? reminderMinutes = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var st = startLocal ?? _selectedDate.Date.AddHours(Math.Clamp(DateTime.Now.Hour + 1, 9, 21));
        var created = _cal.AddOrUpdateEvent(new CalendarEventItem
        {
            Title = title.Trim(),
            StartLocal = st,
            EndLocal = st.AddHours(1),
            Category = string.IsNullOrWhiteSpace(category) ? CategoryFilterCycle[_newEventCatIndex] : category.Trim(),
            Recurrence = recurrence ?? SelectedNewRecurrence,
            ReminderMinutesBefore = reminderMinutes ?? SelectedNewReminderMinutes
        });
        Refresh();
        return created;
    }

    public bool ExportEventsToIcsFile(string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(destinationPath)) return false;
        try
        {
            string? dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(destinationPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(destinationPath, _cal.ExportIcs());
            return true;
        }
        catch { return false; }
    }

    public int ImportEventsFromIcsFile(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return 0;
        try
        {
            var fi = new FileInfo(sourcePath);
            if (fi.Length == 0 || fi.Length > 2 * 1024 * 1024) return 0;
            int count = _cal.ImportIcs(File.ReadAllText(sourcePath));
            if (count > 0) Refresh();
            return count;
        }
        catch { return 0; }
    }

    public void NavigatePeriod(int delta)
    {
        _selectedDate = _viewMode switch
        {
            1 => _selectedDate.AddDays(delta * 7),
            2 => _selectedDate.AddMonths(delta),
            _ => _selectedDate.AddDays(delta)
        };
        Refresh();
    }

    public bool BeginEditEvent(string eventId)
    {
        var existing = _cal.GetAllEvents().FirstOrDefault(e => e.Id.Equals(eventId, StringComparison.OrdinalIgnoreCase));
        if (existing is null) return false;
        _editingEventId = existing.Id;
        _titleBox.Text = existing.Title;
        _timeBox.Text = existing.StartLocal.ToString("HH:mm");
        int cIdx = Array.FindIndex(CategoryFilterCycle, c => c.Equals(existing.Category, StringComparison.OrdinalIgnoreCase));
        if (cIdx >= 1) _newEventCatIndex = cIdx;
        int rIdx = Array.IndexOf(RecurrenceCycle, existing.Recurrence);
        if (rIdx >= 0) _newEventRecurIndex = rIdx;
        int remIdx = Array.IndexOf(ReminderCycle, existing.ReminderMinutesBefore);
        if (remIdx >= 0) _newEventRemIndex = remIdx;
        _saveEventBtn.Content = WidgetUiFactory.L("Kaydet", "Save");
        _addPanel.Visibility = Visibility.Visible;
        Refresh();
        _titleBox.Focus();
        return true;
    }

    public CalendarEventItem? UpdateEventInteractive(string eventId, string newTitle, string? category = null, CalendarRecurrence? recurrence = null, int? reminderMinutes = null, DateTime? startLocal = null)
    {
        var existing = _cal.GetAllEvents().FirstOrDefault(e => e.Id.Equals(eventId, StringComparison.OrdinalIgnoreCase));
        if (existing is null || string.IsNullOrWhiteSpace(newTitle)) return null;
        existing.Title = newTitle.Trim();
        if (startLocal.HasValue)
        {
            var dur = existing.EndLocal > existing.StartLocal ? existing.EndLocal - existing.StartLocal : TimeSpan.FromHours(1);
            existing.StartLocal = startLocal.Value;
            existing.EndLocal = startLocal.Value + dur;
        }
        if (!string.IsNullOrWhiteSpace(category)) existing.Category = category.Trim();
        if (recurrence.HasValue) existing.Recurrence = recurrence.Value;
        if (reminderMinutes.HasValue) existing.ReminderMinutesBefore = reminderMinutes.Value;
        var saved = _cal.AddOrUpdateEvent(existing);
        _editingEventId = null;
        Refresh();
        return saved;
    }

    public TaskItemModel? LinkEventToTask(string eventId)
    {
        var existing = _cal.GetAllEvents().FirstOrDefault(e => e.Id.Equals(eventId, StringComparison.OrdinalIgnoreCase));
        if (existing is null) return null;
        return _hub.Tasks.AddOrUpdate(new TaskItemModel
        {
            Title = existing.Title,
            DueDateLocal = existing.StartLocal.Date,
            Category = existing.Category,
            Tags = ["calendar"]
        });
    }

    public bool StartFocusForEvent(string eventId)
    {
        var existing = _cal.GetAllEvents().FirstOrDefault(e => e.Id.Equals(eventId, StringComparison.OrdinalIgnoreCase));
        if (existing is null) return false;
        _hub.FocusOrchestrator.StartWorkSession(new FocusStartOptions(
            WorkMinutes: _hub.SettingsStore.Current.FocusDefaultWorkMinutes,
            ProjectTag: existing.Title,
            FilterNotifications: _hub.SettingsStore.Current.FocusFilterNotifications,
            RestorePriorProfileOnEnd: _hub.SettingsStore.Current.FocusRestorePriorProfile));
        return true;
    }

    private DateTime ParseStartTimeOnSelectedDate()
    {
        if (TimeOnly.TryParseExact(_timeBox.Text?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTime))
            return _selectedDate.Date.Add(parsedTime.ToTimeSpan());
        return _selectedDate.Date.AddHours(Math.Clamp(DateTime.Now.Hour + 1, 9, 21));
    }

    private void AddQuickEvent()
    {
        if (string.IsNullOrWhiteSpace(_titleBox.Text)) return;
        DateTime startLocal = ParseStartTimeOnSelectedDate();
        if (!string.IsNullOrWhiteSpace(_editingEventId))
            UpdateEventInteractive(_editingEventId, _titleBox.Text, CategoryFilterCycle[_newEventCatIndex], SelectedNewRecurrence, SelectedNewReminderMinutes, startLocal);
        else
            AddEventInteractive(_titleBox.Text, startLocal: startLocal);
        _titleBox.Text = string.Empty;
        _editingEventId = null;
        _saveEventBtn.Content = WidgetUiFactory.L("Ekle", "Add");
        _addPanel.Visibility = Visibility.Collapsed;
    }

    private void OnChanged() => _root.Dispatcher.BeginInvoke(Refresh);

    private void Refresh()
    {
        var culture = WidgetUiFactory.IsTr ? CultureInfo.GetCultureInfo("tr-TR") : CultureInfo.GetCultureInfo("en-US");
        _modeBtn.Content = _viewMode switch
        {
            1 => WidgetUiFactory.L("Hafta", "Week"),
            2 => WidgetUiFactory.L("Ay", "Month"),
            _ => WidgetUiFactory.L("Gün", "Day")
        };
        _header.Text = $"{WidgetUiFactory.L("TAKVİM", "CALENDAR")} · {_selectedDate.ToString("dd MMM yyyy", culture)}";

        _monthGrid.Visibility = _viewMode == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (_viewMode == 2) RenderMonthGrid();

        string activeCat = CategoryFilterCycle[_catFilterIndex];
        _catFilterBtn.Content = activeCat == "All" ? WidgetUiFactory.L("Tümü", "All") : activeCat;
        WidgetUiFactory.StyleButton(_catFilterBtn, _theme, isActive: _catFilterIndex > 0);
        _newCatBtn.Content = CategoryFilterCycle[_newEventCatIndex];
        _newRecurBtn.Content = FormatRecurrenceShort(SelectedNewRecurrence);
        _newRemBtn.Content = SelectedNewReminderMinutes > 0 ? $"⏰{SelectedNewReminderMinutes}m" : "⏰Off";

        _eventsList.Children.Clear();
        var rawItems = _viewMode == 1
            ? Enumerable.Range(0, 7).SelectMany(d => _cal.GetEventsForDate(_selectedDate.Date.AddDays(d))).DistinctBy(e => e.Id)
            : _cal.GetEventsForDate(_selectedDate);
        var items = (activeCat == "All"
            ? rawItems
            : rawItems.Where(e => string.Equals(e.Category, activeCat, StringComparison.OrdinalIgnoreCase))).Take(6).ToList();

        if (items.Count == 0)
        {
            _eventsList.Children.Add(new TextBlock
            {
                Text = WidgetUiFactory.L("Planlı etkinlik yok", "No scheduled events"),
                FontSize = 11.5,
                Foreground = _theme.MutedText,
                Margin = new Thickness(0, 4, 0, 0)
            });
            return;
        }

        foreach (var e in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var delBtn = WidgetUiFactory.MakeMiniButton("×", WidgetUiFactory.L("Sil", "Delete"), 10);
            delBtn.Padding = new Thickness(5, 0, 5, 0);
            WidgetUiFactory.StyleButton(delBtn, _theme);
            string evtId = e.Id;
            delBtn.Click += (_, _) => _cal.DeleteEvent(evtId);
            DockPanel.SetDock(delBtn, Dock.Right);

            var editBtn = WidgetUiFactory.MakeMiniButton("✎", WidgetUiFactory.L("Düzenle", "Edit"), 9.5);
            editBtn.Padding = new Thickness(4, 0, 4, 0);
            editBtn.Margin = new Thickness(0, 0, 2, 0);
            WidgetUiFactory.StyleButton(editBtn, _theme);
            editBtn.Click += (_, _) => BeginEditEvent(evtId);
            DockPanel.SetDock(editBtn, Dock.Right);

            var taskLinkBtn = WidgetUiFactory.MakeMiniButton("✓+", WidgetUiFactory.L("Görevlere ekle", "Add to Tasks"), 9);
            taskLinkBtn.Padding = new Thickness(3, 0, 3, 0);
            taskLinkBtn.Margin = new Thickness(0, 0, 2, 0);
            WidgetUiFactory.StyleButton(taskLinkBtn, _theme);
            taskLinkBtn.Click += (_, _) => LinkEventToTask(evtId);
            DockPanel.SetDock(taskLinkBtn, Dock.Right);

            var focusBtn = WidgetUiFactory.MakeMiniButton("◎", WidgetUiFactory.L("Bu etkinlik için Pomodoro başlat", "Start Pomodoro for this event"), 9.5);
            focusBtn.Padding = new Thickness(3, 0, 3, 0);
            focusBtn.Margin = new Thickness(0, 0, 2, 0);
            WidgetUiFactory.StyleButton(focusBtn, _theme);
            focusBtn.Click += (_, _) => StartFocusForEvent(evtId);
            DockPanel.SetDock(focusBtn, Dock.Right);

            var catDot = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = ResolveCategoryBrush(e.Category),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            DockPanel.SetDock(catDot, Dock.Left);

            string recurBadge = e.Recurrence != CalendarRecurrence.None ? " ↻" : string.Empty;
            string remBadge = e.ReminderMinutesBefore > 0 ? $" · ⏰{e.ReminderMinutesBefore}m" : string.Empty;
            var txt = new TextBlock
            {
                Text = _viewMode == 1 ? $"{e.StartLocal:dd/MM HH:mm} · {e.Title}{recurBadge}{remBadge}" : $"{e.StartLocal:HH:mm} · {e.Title}{recurBadge}{remBadge}",
                FontSize = 11.5,
                Foreground = _theme.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            row.Children.Add(delBtn);
            row.Children.Add(editBtn);
            row.Children.Add(taskLinkBtn);
            row.Children.Add(focusBtn);
            row.Children.Add(catDot);
            row.Children.Add(txt);
            _eventsList.Children.Add(row);
        }
    }

    private Brush ResolveCategoryBrush(string? cat)
    {
        Color accentCol = (_theme.Accent as SolidColorBrush)?.Color ?? Color.FromRgb(181, 245, 162);
        Color c = (cat ?? string.Empty).ToLowerInvariant() switch
        {
            "work" => Color.FromRgb(96, 165, 250),
            "personal" => Color.FromRgb(244, 114, 182),
            "focus" => Color.FromRgb(245, 158, 11),
            _ => accentCol
        };
        var b = new SolidColorBrush(ThemeColorMath.EnsureMinimumContrast(c, _theme.Surface.Color, 3.0));
        b.Freeze();
        return b;
    }

    private void RenderMonthGrid()
    {
        _monthGrid.Children.Clear();
        var first = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
        int days = DateTime.DaysInMonth(_selectedDate.Year, _selectedDate.Month);
        int offset = ((int)first.DayOfWeek + 6) % 7; // Monday start
        for (int i = 0; i < offset; i++) _monthGrid.Children.Add(new TextBlock());
        for (int d = 1; d <= days; d++)
        {
            var dt = new DateTime(_selectedDate.Year, _selectedDate.Month, d);
            bool isSel = dt.Date == _selectedDate.Date;
            bool isToday = dt.Date == DateTime.Today;
            var btn = new Button
            {
                Content = d.ToString(CultureInfo.InvariantCulture),
                FontSize = 9.5,
                Padding = new Thickness(1),
                Margin = new Thickness(1),
                BorderThickness = new Thickness(isToday ? 1 : 0),
                BorderBrush = _theme.Accent,
                Background = isSel ? _theme.SelectedSurface : Brushes.Transparent,
                Foreground = isSel ? _theme.Accent : _theme.PrimaryText,
                Cursor = Cursors.Hand
            };
            btn.Click += (_, _) => { _selectedDate = dt; Refresh(); };
            _monthGrid.Children.Add(btn);
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config) { }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        WidgetUiFactory.StyleButton(_prevPeriodBtn, _theme);
        WidgetUiFactory.StyleButton(_todayBtn, _theme);
        WidgetUiFactory.StyleButton(_nextPeriodBtn, _theme);
        WidgetUiFactory.StyleButton(_catFilterBtn, _theme, isActive: _catFilterIndex > 0);
        WidgetUiFactory.StyleButton(_newCatBtn, _theme);
        WidgetUiFactory.StyleButton(_newRecurBtn, _theme);
        WidgetUiFactory.StyleButton(_newRemBtn, _theme);
        WidgetUiFactory.StyleButton(_icsImportBtn, _theme);
        WidgetUiFactory.StyleButton(_icsExportBtn, _theme);
        WidgetUiFactory.StyleButton(_modeBtn, _theme);
        WidgetUiFactory.StyleButton(_addToggleBtn, _theme);
        WidgetUiFactory.StyleButton(_saveEventBtn, _theme, isActive: true);
        WidgetUiFactory.StyleInputBox(_titleBox, _theme);
        WidgetUiFactory.StyleInputBox(_timeBox, _theme);
        Refresh();
    }

    public void Pause() { }
    public void Resume() => Refresh();
    public void Dispose()
    {
        _cal.EventsChanged -= OnChanged;
        LocalizationService.Instance.LanguageChanged -= OnChanged;
    }
}


// ==================== 05 — COUNTDOWN (SHARED STORE, MULTIPLE TARGETS, INLINE ADD/DELETE) ====================
internal sealed class CountdownWidgetView : IWidgetView
{
    private readonly StackPanel _root = new();
    private readonly DockPanel _headerRow = new() { LastChildFill = false };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _addBtn;
    private readonly StackPanel _addRow = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBox _titleBox;
    private readonly TextBox _daysBox;
    private readonly Button _confirmBtn;
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly CountdownStore _store;
    private readonly IDisposable _tickSub;
    private readonly string _id;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "countdown";
    public FrameworkElement RootElement => _root;

    public CountdownWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _store = hub.Countdowns;

        _addBtn = WidgetUiFactory.MakeMiniButton("+", WidgetUiFactory.L("Hedef ekle", "Add countdown"), 10);
        _addBtn.Click += (_, _) => _addRow.Visibility = _addRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_addBtn, Dock.Right);
        _headerRow.Children.Add(_header);
        _headerRow.Children.Add(_addBtn);

        _titleBox = WidgetUiFactory.MakeInputBox(WidgetUiFactory.L("Hedef adı", "Title"), 10.5);
        _titleBox.Width = 100;
        _daysBox = WidgetUiFactory.MakeInputBox(WidgetUiFactory.L("Gün", "Days"), 10.5);
        _daysBox.Width = 38;
        _daysBox.Text = "7";
        _daysBox.Margin = new Thickness(4, 0, 4, 0);
        _confirmBtn = WidgetUiFactory.MakeAccentButton(WidgetUiFactory.L("Ekle", "Add"), null, 10);
        _confirmBtn.Click += (_, _) => AddFromInputs();
        _addRow.Children.Add(_titleBox);
        _addRow.Children.Add(_daysBox);
        _addRow.Children.Add(_confirmBtn);

        _root.Children.Add(_headerRow);
        _root.Children.Add(_addRow);
        _root.Children.Add(_list);

        _store.CountdownsChanged += OnChanged;
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh();
        _tickSub = hub.WidgetRenderScheduler.Schedule(_id, 30000, () => _root.Dispatcher.BeginInvoke(Refresh), config.IsVisible);
    }

    public CountdownItem? AddCountdownInteractive(string title, int daysFromNow, bool repeatAnnually = false)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var item = _store.AddOrUpdate(new CountdownItem
        {
            Title = title.Trim(),
            TargetLocal = DateTime.Now.AddDays(Math.Clamp(daysFromNow, 1, 3650)),
            RepeatAnnually = repeatAnnually
        });
        Refresh();
        return item;
    }

    private void AddFromInputs()
    {
        int days = int.TryParse(_daysBox.Text, out int d) ? d : 7;
        if (AddCountdownInteractive(_titleBox.Text, days) is not null)
        {
            _titleBox.Text = string.Empty;
            _addRow.Visibility = Visibility.Collapsed;
        }
    }

    private void OnChanged() => _root.Dispatcher.BeginInvoke(Refresh);

    private void Refresh()
    {
        _header.Text = WidgetUiFactory.L("GERİ SAYIM", "COUNTDOWN");
        _list.Children.Clear();
        var items = _store.GetBreakdowns();
        if (items.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = WidgetUiFactory.L("+ ile hedef tarih ekleyin", "Use + to add a target date"),
                FontSize = 11.5,
                Foreground = _theme.MutedText
            });
            return;
        }

        foreach (var b in items.Take(4))
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var del = WidgetUiFactory.MakeMiniButton("×", WidgetUiFactory.L("Sil", "Delete"), 9.5);
            del.Padding = new Thickness(5, 0, 5, 0);
            WidgetUiFactory.StyleButton(del, _theme);
            string cid = b.Id;
            del.Click += (_, _) => _store.Remove(cid);
            DockPanel.SetDock(del, Dock.Right);

            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = b.Title, FontSize = 11, Foreground = _theme.SecondaryText, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock
            {
                Text = b.IsCompleted
                    ? WidgetUiFactory.L("Tamamlandı", "Completed")
                    : WidgetUiFactory.IsTr ? $"{b.Days}g {b.Hours}s {b.Minutes}dk" : $"{b.Days}d {b.Hours}h {b.Minutes}m",
                FontFamily = WidgetUiFactory.MonoFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.PrimaryText
            });
            row.Children.Add(del);
            row.Children.Add(info);
            _list.Children.Add(row);
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config) { }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        WidgetUiFactory.StyleButton(_addBtn, _theme);
        WidgetUiFactory.StyleButton(_confirmBtn, _theme, isActive: true);
        WidgetUiFactory.StyleInputBox(_titleBox, _theme);
        WidgetUiFactory.StyleInputBox(_daysBox, _theme);
        Refresh();
    }

    public void Pause() { }
    public void Resume() => Refresh();
    public void Dispose()
    {
        _store.CountdownsChanged -= OnChanged;
        _tickSub.Dispose();
    }
}


// ==================== 06 — TIMER (STOPWATCH + COUNTDOWN + LAPS + SOUND/NOTIFY + RESTART STATE) ====================
internal sealed class TimerWidgetView : IWidgetView
{
    private static readonly int[] CountdownPresetsMin = [1, 5, 10, 15, 30];

    private readonly Grid _root = new();
    private readonly DockPanel _headerRow = new() { LastChildFill = false };
    private readonly TextBlock _label = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _modeBtn;
    private readonly Button _soundBtn;
    private readonly Button _durBtn;
    private readonly TextBlock _time = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 4) };
    private readonly WrapPanel _controls = new() { Margin = new Thickness(0, 0, 0, 4) };
    private readonly Button _startPauseBtn;
    private readonly Button _lapBtn;
    private readonly Button _resetBtn;
    private readonly StackPanel _lapsPanel = new();

    private readonly Ik4rusServiceHub _hub;
    private readonly TimerInstance _timer;
    private readonly IDisposable _tickSub;
    private readonly string _id;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "timer";
    public FrameworkElement RootElement => _root;
    public TimerInstance ActiveTimer => _timer;
    public string TimeDisplayText => _time.Text;

    public TimerWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _hub = hub;
        _timer = hub.Timers.GetOrCreateById(_id, "Kronometre", TimerMode.Stopwatch);

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _modeBtn = WidgetUiFactory.MakeMiniButton("SW", WidgetUiFactory.L("Kronometre / Geri Sayım", "Stopwatch / Countdown"), 9.5);
        _modeBtn.Click += (_, _) => ToggleMode();

        _durBtn = WidgetUiFactory.MakeMiniButton("5m", WidgetUiFactory.L("Geri sayım süresi", "Countdown duration"), 9.5);
        _durBtn.Click += (_, _) => CycleCountdownDuration();

        _soundBtn = WidgetUiFactory.MakeMiniButton("🔊", WidgetUiFactory.L("Sesli / Sessiz uyarı", "Sound / Silent alert"), 9.5);
        _soundBtn.Click += (_, _) => ToggleSoundAlert();

        DockPanel.SetDock(_label, Dock.Left);
        DockPanel.SetDock(_soundBtn, Dock.Right);
        DockPanel.SetDock(_durBtn, Dock.Right);
        DockPanel.SetDock(_modeBtn, Dock.Right);
        _headerRow.Children.Add(_label);
        _headerRow.Children.Add(_soundBtn);
        _headerRow.Children.Add(_durBtn);
        _headerRow.Children.Add(_modeBtn);
        Grid.SetRow(_headerRow, 0);
        _root.Children.Add(_headerRow);

        Grid.SetRow(_time, 1);
        _root.Children.Add(_time);

        _startPauseBtn = WidgetUiFactory.MakeAccentButton(WidgetUiFactory.L("Başlat", "Start"), null, 10);
        _startPauseBtn.Click += (_, _) => ToggleStartPause();

        _lapBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Tur", "Lap"), null, 10);
        _lapBtn.Click += (_, _) => RecordLap();

        _resetBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Sıfırla", "Reset"), null, 10);
        _resetBtn.Click += (_, _) => ResetTimer();

        _controls.Children.Add(_startPauseBtn);
        _controls.Children.Add(_lapBtn);
        _controls.Children.Add(_resetBtn);
        Grid.SetRow(_controls, 2);
        _root.Children.Add(_controls);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _lapsPanel };
        Grid.SetRow(scroll, 3);
        _root.Children.Add(scroll);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh(checkAlert: false);
        _tickSub = hub.WidgetRenderScheduler.Schedule(_id, 200, () => _root.Dispatcher.BeginInvoke(() => Refresh(checkAlert: true)), config.IsVisible);
    }

    public void ToggleStartPause()
    {
        if (_timer.IsRunning) _timer.Pause();
        else _timer.Start();
        _hub.Timers.Save();
        Refresh(checkAlert: false);
    }

    public void ResetTimer()
    {
        _timer.Reset();
        _hub.Timers.Save();
        Refresh(checkAlert: false);
    }

    public TimerLapRecord? RecordLap()
    {
        if (_timer.Mode != TimerMode.Stopwatch) return null;
        var lap = _timer.RecordLap();
        _hub.Timers.Save();
        Refresh(checkAlert: false);
        return lap;
    }

    public void ToggleMode()
    {
        var next = _timer.Mode == TimerMode.Stopwatch ? TimerMode.Countdown : TimerMode.Stopwatch;
        _timer.SetMode(next, _timer.InitialCountdown);
        _hub.Timers.Save();
        Refresh(checkAlert: false);
    }

    public void SetCountdownDuration(TimeSpan duration)
    {
        _timer.SetMode(TimerMode.Countdown, duration);
        _hub.Timers.Save();
        Refresh(checkAlert: false);
    }

    public void CycleCountdownDuration()
    {
        int curMin = (int)Math.Round(_timer.InitialCountdown.TotalMinutes);
        int idx = Array.IndexOf(CountdownPresetsMin, curMin);
        int nextMin = CountdownPresetsMin[(idx + 1) % CountdownPresetsMin.Length];
        SetCountdownDuration(TimeSpan.FromMinutes(nextMin));
    }

    public void ToggleSoundAlert()
    {
        _timer.SilentAlert = !_timer.SilentAlert;
        _hub.Timers.Save();
        Refresh(checkAlert: false);
    }

    private void Refresh(bool checkAlert)
    {
        var t = _timer.GetDisplayTime();
        bool isCd = _timer.Mode == TimerMode.Countdown;

        if (checkAlert && isCd && _timer.AlertTriggered && !_timer.AlertNotificationDispatched)
        {
            _timer.AlertNotificationDispatched = true;
            _hub.Timers.Save();
            _hub.Notifications.Publish(
                WidgetUiFactory.L($"Zamanlayıcı tamamlandı ({_timer.Label})", $"Timer finished ({_timer.Label})"),
                CoreNotificationKind.TimerEvent,
                CoreNotificationPriority.High,
                "TimerWidget");
            if (!_timer.SilentAlert)
            {
                try { SystemSounds.Exclamation.Play(); } catch { }
            }
        }

        _label.Text = isCd
            ? WidgetUiFactory.L("GERİ SAYIM", "COUNTDOWN")
            : WidgetUiFactory.L("KRONOMETRE", "STOPWATCH");
        _modeBtn.Content = isCd ? WidgetUiFactory.L("Sayaç", "Timer") : WidgetUiFactory.L("Krono", "SW");
        _durBtn.Visibility = isCd ? Visibility.Visible : Visibility.Collapsed;
        _durBtn.Content = $"{(int)Math.Max(1, Math.Round(_timer.InitialCountdown.TotalMinutes))}m";
        _soundBtn.Visibility = isCd ? Visibility.Visible : Visibility.Collapsed;
        _soundBtn.Content = _timer.SilentAlert ? WidgetUiFactory.L("Sessiz", "Mute") : WidgetUiFactory.L("Sesli", "Sound");

        _time.Text = t.TotalHours >= 1
            ? $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{(int)t.TotalMinutes:D2}:{t.Seconds:D2}.{t.Milliseconds / 100}";

        _startPauseBtn.Content = _timer.IsRunning
            ? WidgetUiFactory.L("Duraklat", "Pause")
            : _timer.GetElapsed() > TimeSpan.Zero && !_timer.AlertTriggered
                ? WidgetUiFactory.L("Devam", "Resume")
                : WidgetUiFactory.L("Başlat", "Start");
        _lapBtn.Visibility = isCd ? Visibility.Collapsed : Visibility.Visible;
        _lapBtn.IsEnabled = _timer.IsRunning || _timer.GetElapsed() > TimeSpan.Zero;

        _lapsPanel.Children.Clear();
        if (isCd && _timer.AlertTriggered)
        {
            _lapsPanel.Children.Add(new TextBlock
            {
                Text = WidgetUiFactory.L("Süre doldu!", "Time is up!"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.Warning
            });
        }
        else if (!isCd && _timer.Laps.Count > 0)
        {
            foreach (var lap in _timer.Laps.Reverse().Take(5))
            {
                _lapsPanel.Children.Add(new TextBlock
                {
                    Text = $"#{lap.LapIndex}  {(int)lap.SplitElapsed.TotalMinutes:D2}:{lap.SplitElapsed.Seconds:D2}.{lap.SplitElapsed.Milliseconds / 100}  (+{lap.LapDelta.TotalSeconds:F1}s)",
                    FontFamily = WidgetUiFactory.MonoFont,
                    FontSize = 10.5,
                    Foreground = _theme.SecondaryText
                });
            }
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config) => _time.FontSize = 26 * config.FontSizeScale;

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _label.Foreground = _theme.Accent;
        _time.Foreground = _theme.PrimaryText;
        WidgetUiFactory.StyleButton(_startPauseBtn, _theme, isActive: true);
        WidgetUiFactory.StyleButton(_lapBtn, _theme);
        WidgetUiFactory.StyleButton(_resetBtn, _theme);
        WidgetUiFactory.StyleButton(_modeBtn, _theme);
        WidgetUiFactory.StyleButton(_durBtn, _theme);
        WidgetUiFactory.StyleButton(_soundBtn, _theme, isActive: !_timer.SilentAlert);
        Refresh(checkAlert: false);
    }

    public void Pause() { }
    public void Resume() => Refresh(checkAlert: false);
    public void Dispose() => _tickSub.Dispose();
}

