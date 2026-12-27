using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Focus;

/// <summary>
/// Interactive WPF Focus System Studio view (Section 9).
/// Connects Pomodoro sessions, project tags, task binding, workspace activation,
/// notification filtering, daily goals, weekly bar chart, 30-day activity heatmap, streaks & history.
/// </summary>
public sealed class FocusStudioView : UserControl, IDisposable
{
    private readonly Ik4rusServiceHub _hub;
    private readonly TextBlock _phaseHeader;
    private readonly TextBlock _timerDisplay;
    private readonly TextBox _projectBox;
    private readonly TextBox _customMinutesBox;
    private readonly TextBox _shortBreakBox;
    private readonly TextBox _longBreakBox;
    private readonly TextBox _dailyGoalBox;
    private readonly ComboBox _taskCombo;
    private readonly ComboBox _workspaceCombo;
    private readonly CheckBox _autoTransitionCheck;
    private readonly CheckBox _filterNotifCheck;
    private readonly CheckBox _restoreProfileCheck;
    private readonly ProgressBar _goalBar;
    private readonly TextBlock _statsSummary;
    private readonly TextBlock _wkHdr;
    private readonly TextBlock _hmHdr;
    private readonly TextBlock _hsHdr;
    private readonly StackPanel _weeklyPanel;
    private readonly WrapPanel _heatmapPanel;
    private readonly ListBox _historyList;
    private readonly Button _startBtn;
    private readonly Button _pauseBtn;
    private readonly Button _stopBtn;
    private readonly Button _shortBreakBtn;
    private readonly Button _longBreakBtn;
    private readonly Button _saveConfigBtn;

    private IDisposable? _tickSub;
    private bool _disposed;

    public string TimerDisplayText => _timerDisplay.Text;
    public string StatsSummaryText => _statsSummary.Text;
    public int HeatmapCellCount => _heatmapPanel.Children.Count;
    public int HistoryItemCount => _historyList.Items.Count;
    public bool IsTickScheduled => _tickSub is not null;

    public FocusStudioView(Ik4rusServiceHub hub, bool startTickImmediately = true)
    {
        _hub = hub;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        var root = new StackPanel { Margin = new Thickness(8) };

        _phaseHeader = new TextBlock
        {
            Text = "FOCUS SYSTEM · HAZIR",
            FontSize = 11
        };
        _phaseHeader.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _phaseHeader.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        _timerDisplay = new TextBlock
        {
            Text = "25:00",
            FontSize = 36,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 8)
        };
        _timerDisplay.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _timerDisplay.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
        root.Children.Add(_phaseHeader);
        root.Children.Add(_timerDisplay);

        // Preset buttons: 25/5, 50/10, 90/20 + editable Work / ShortBreak / LongBreak / DailyGoal
        var presetsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        AddPresetBtn(presetsRow, "25 / 5", 25, 5);
        AddPresetBtn(presetsRow, "50 / 10", 50, 10);
        AddPresetBtn(presetsRow, "90 / 20", 90, 20);
        var s = _hub.SettingsStore.Current;
        _customMinutesBox = new TextBox { Text = s.FocusDefaultWorkMinutes.ToString(), Width = 44, Margin = new Thickness(4, 0, 4, 4), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Focus (min)" };
        _shortBreakBox = new TextBox { Text = s.FocusShortBreakMinutes.ToString(), Width = 40, Margin = new Thickness(4, 0, 4, 4), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Short Break (min)" };
        _longBreakBox = new TextBox { Text = s.FocusLongBreakMinutes.ToString(), Width = 40, Margin = new Thickness(4, 0, 4, 4), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Long Break (min)" };
        _dailyGoalBox = new TextBox { Text = s.FocusDailyGoalMinutes.ToString(), Width = 48, Margin = new Thickness(4, 0, 4, 4), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Daily Goal (min)" };
        _saveConfigBtn = new Button { Content = "Kaydet", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(4, 0, 0, 4) };
        _saveConfigBtn.Click += (_, _) => SaveFocusConfigFromInputs();
        presetsRow.Children.Add(_customMinutesBox);
        presetsRow.Children.Add(_shortBreakBox);
        presetsRow.Children.Add(_longBreakBox);
        presetsRow.Children.Add(_dailyGoalBox);
        presetsRow.Children.Add(_saveConfigBtn);
        root.Children.Add(presetsRow);

        // Project tag + Task + Workspace selectors
        var bindRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _projectBox = new TextBox { Text = "Genel", Width = 140, Margin = new Thickness(0, 0, 6, 4) };
        _taskCombo = new ComboBox { Width = 150, DisplayMemberPath = nameof(TaskItemModel.Title), Margin = new Thickness(0, 0, 6, 4) };
        _workspaceCombo = new ComboBox { Width = 120, ItemsSource = new[] { "", "developer", "study", "gaming" }, SelectedIndex = 0, Margin = new Thickness(0, 0, 6, 4) };
        bindRow.Children.Add(_projectBox);
        bindRow.Children.Add(_taskCombo);
        bindRow.Children.Add(_workspaceCombo);
        root.Children.Add(bindRow);

        var optsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _autoTransitionCheck = new CheckBox { IsChecked = s.FocusAutoTransition, Margin = new Thickness(0, 0, 12, 4) };
        _autoTransitionCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _filterNotifCheck = new CheckBox { IsChecked = s.FocusFilterNotifications, Margin = new Thickness(0, 0, 12, 4) };
        _filterNotifCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _restoreProfileCheck = new CheckBox { IsChecked = s.FocusRestorePriorProfile, Margin = new Thickness(0, 0, 12, 4) };
        _restoreProfileCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        optsRow.Children.Add(_autoTransitionCheck);
        optsRow.Children.Add(_filterNotifCheck);
        optsRow.Children.Add(_restoreProfileCheck);
        root.Children.Add(optsRow);

        // Transport controls (distinct Cancel vs Complete so early stop never inflates stats)
        var ctrlRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        _startBtn = new Button { Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0) };
        _startBtn.Click += (_, _) => StartFromInputs();
        _pauseBtn = new Button { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
        _pauseBtn.Click += (_, _) => TogglePauseResume();
        _stopBtn = new Button { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
        _stopBtn.Click += (_, _) => CancelSession();
        _shortBreakBtn = new Button { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
        _shortBreakBtn.Click += (_, _) => { SaveFocusConfigFromInputs(); _hub.FocusOrchestrator.StartBreak(isLongBreak: false); RefreshTasksAndUi(); };
        _longBreakBtn = new Button { Padding = new Thickness(10, 4, 10, 4) };
        _longBreakBtn.Click += (_, _) => { SaveFocusConfigFromInputs(); _hub.FocusOrchestrator.StartBreak(isLongBreak: true); RefreshTasksAndUi(); };
        ctrlRow.Children.Add(_startBtn);
        ctrlRow.Children.Add(_pauseBtn);
        ctrlRow.Children.Add(_stopBtn);
        ctrlRow.Children.Add(_shortBreakBtn);
        ctrlRow.Children.Add(_longBreakBtn);
        root.Children.Add(ctrlRow);

        // Daily goal + analytics
        _goalBar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8, Margin = new Thickness(0, 0, 0, 4) };
        _statsSummary = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 0, 0, 8) };
        _statsSummary.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_goalBar);
        root.Children.Add(_statsSummary);

        // Weekly bars
        _wkHdr = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 10 };
        _wkHdr.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_wkHdr);
        _weeklyPanel = new StackPanel { Orientation = Orientation.Horizontal, Height = 44, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 4, 0, 8) };
        root.Children.Add(_weeklyPanel);

        // 30-day activity heatmap
        _hmHdr = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 10 };
        _hmHdr.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_hmHdr);
        _heatmapPanel = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        root.Children.Add(_heatmapPanel);

        // Session history
        _hsHdr = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 10 };
        _hsHdr.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_hsHdr);
        _historyList = new ListBox { MaxHeight = 96, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        _historyList.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        root.Children.Add(_historyList);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root, primaryAccentButton: _startBtn);
        Content = root;

        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        _hub.FocusOrchestrator.FocusUpdated += OnFocusUpdated;
        IsVisibleChanged += OnIsVisibleChanged;
        RefreshLocalizedUi();
        RefreshTasksAndUi();
        if (startTickImmediately)
            SetTickActive(true);
    }

    private void OnLanguageChanged()
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(() => { RefreshLocalizedUi(); RefreshTasksAndUi(); });
    }

    public void RefreshLocalizedUi()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _customMinutesBox.ToolTip = tr ? "Odak süresi (dk)" : "Focus duration (min)";
        _shortBreakBox.ToolTip = tr ? "Kısa mola (dk)" : "Short break (min)";
        _longBreakBox.ToolTip = tr ? "Uzun mola (dk)" : "Long break (min)";
        _dailyGoalBox.ToolTip = tr ? "Günlük hedef (dk)" : "Daily goal (min)";
        _saveConfigBtn.Content = tr ? "Hedefleri Kaydet" : "Save Goals";
        _autoTransitionCheck.Content = tr ? "Otomatik Mola Geçişi" : "Auto-Transition Breaks";
        _filterNotifCheck.Content = tr ? "Bildirimleri Filtrele" : "Filter Notifications";
        _restoreProfileCheck.Content = tr ? "Bitince Önceki Profile Dön" : "Restore Prior Profile";
        _startBtn.Content = tr ? "Başlat" : "Start";
        _pauseBtn.Content = tr ? "Duraklat / Devam" : "Pause / Resume";
        _stopBtn.Content = tr ? "İptal Et" : "Cancel";
        _stopBtn.ToolTip = tr ? "Erken iptal tamamlanan istatistiğe eklenmez" : "Early cancel is not counted toward stats";
        _shortBreakBtn.Content = tr ? "Kısa Mola" : "Short Break";
        _longBreakBtn.Content = tr ? "Uzun Mola" : "Long Break";
        _wkHdr.Text = tr ? "HAFTALIK İSTATİSTİK" : "WEEKLY STATISTICS";
        _hmHdr.Text = tr ? "AYLIK AKTİVİTE HEATMAP (30 GÜN)" : "MONTHLY ACTIVITY HEATMAP (30 DAYS)";
        _hsHdr.Text = tr ? "OTURUM GEÇMİŞİ" : "SESSION HISTORY";
    }

    public void SaveFocusConfigFromInputs()
    {
        int work = int.TryParse(_customMinutesBox.Text, out int w) ? Math.Clamp(w, 1, 240) : 25;
        int shortB = int.TryParse(_shortBreakBox.Text, out int sb) ? Math.Clamp(sb, 1, 60) : 5;
        int longB = int.TryParse(_longBreakBox.Text, out int lb) ? Math.Clamp(lb, 5, 90) : 15;
        int goal = int.TryParse(_dailyGoalBox.Text, out int g) ? Math.Clamp(g, 10, 960) : 120;
        bool autoT = _autoTransitionCheck.IsChecked == true;
        bool filterN = _filterNotifCheck.IsChecked == true;
        bool restoreP = _restoreProfileCheck.IsChecked == true;

        _hub.SettingsStore.Update(st =>
        {
            st.FocusDefaultWorkMinutes = work;
            st.FocusShortBreakMinutes = shortB;
            st.FocusLongBreakMinutes = longB;
            st.FocusDailyGoalMinutes = goal;
            st.FocusAutoTransition = autoT;
            st.FocusFilterNotifications = filterN;
            st.FocusRestorePriorProfile = restoreP;
        });
        _hub.FocusOrchestrator.ConfigureDefaults(goal, shortB, longB, _hub.SettingsStore.Current.FocusSessionsBeforeLongBreak, autoT, filterN, restoreP);
        RefreshTasksAndUi();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_disposed) return;
        SetTickActive(IsVisible);
    }

    public void SetTickActive(bool active)
    {
        if (_disposed) return;
        if (active)
        {
            RefreshTasksAndUi();
            _tickSub ??= _hub.WidgetRenderScheduler.Schedule("focus-studio-view", 1000, () => Dispatcher.BeginInvoke(RefreshTimerOnly), true);
        }
        else if (_tickSub is not null)
        {
            _tickSub.Dispose();
            _tickSub = null;
        }
    }

    public void SetSessionInputs(int workMinutes, string projectTag, string? workspaceId = null, string? taskId = null)
    {
        _customMinutesBox.Text = workMinutes.ToString();
        _projectBox.Text = projectTag;
        if (workspaceId is not null) _workspaceCombo.SelectedItem = workspaceId;
        if (!string.IsNullOrWhiteSpace(taskId))
        {
            var match = _hub.Tasks.Query().FirstOrDefault(t => t.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase));
            if (match is not null) _taskCombo.SelectedItem = match;
        }
    }

    public void StartFromInputs(string? targetProfileId = null)
    {
        SaveFocusConfigFromInputs();
        int mins = int.TryParse(_customMinutesBox.Text, out int m) ? Math.Clamp(m, 1, 240) : 25;
        string proj = string.IsNullOrWhiteSpace(_projectBox.Text) ? "Genel" : _projectBox.Text.Trim();
        string? taskId = (_taskCombo.SelectedItem as TaskItemModel)?.Id;
        string? wsId = _workspaceCombo.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(wsId)) wsId = null;

        _hub.FocusOrchestrator.StartWorkSession(new FocusStartOptions(
            WorkMinutes: mins,
            ShortBreakMinutes: _hub.SettingsStore.Current.FocusShortBreakMinutes,
            LongBreakMinutes: _hub.SettingsStore.Current.FocusLongBreakMinutes,
            SessionsBeforeLongBreak: _hub.SettingsStore.Current.FocusSessionsBeforeLongBreak,
            AutoTransition: _autoTransitionCheck.IsChecked == true,
            ProjectTag: proj,
            LinkedTaskId: taskId,
            LinkedWorkspaceId: wsId,
            TargetFocusProfileId: targetProfileId,
            FilterNotifications: _filterNotifCheck.IsChecked == true,
            RestorePriorProfileOnEnd: _restoreProfileCheck.IsChecked == true));
        RefreshTasksAndUi();
    }

    public void TogglePauseResume()
    {
        if (_hub.Focus.CurrentState.IsPaused) _hub.FocusOrchestrator.Resume();
        else _hub.FocusOrchestrator.Pause();
        RefreshTimerOnly();
    }

    public void CompleteSession(bool completedFull)
    {
        _hub.FocusOrchestrator.StopOrComplete(completedFull);
        RefreshTasksAndUi();
    }

    public void CancelSession()
    {
        _hub.FocusOrchestrator.CancelSession();
        RefreshTasksAndUi();
    }

    private void AddPresetBtn(Panel parent, string label, int workMin, int breakMin)
    {
        var b = new Button { Content = label, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 4) };
        b.Click += (_, _) =>
        {
            _customMinutesBox.Text = workMin.ToString();
            _hub.SettingsStore.Update(s => { s.FocusDefaultWorkMinutes = workMin; s.FocusShortBreakMinutes = breakMin; });
        };
        parent.Children.Add(b);
    }

    private void OnFocusUpdated(FocusPersistentState state, FocusAnalyticsSnapshot analytics)
    {
        Dispatcher.BeginInvoke(() => RenderAll(state, analytics));
    }

    private void RefreshTasksAndUi()
    {
        _taskCombo.ItemsSource = _hub.Tasks.Query(hideCompleted: true);
        RenderAll(_hub.Focus.CurrentState, _hub.FocusOrchestrator.GetAnalytics());
    }

    private void RefreshTimerOnly()
    {
        _hub.FocusOrchestrator.CheckExpiration();
        var st = _hub.Focus.CurrentState;
        var rem = _hub.Focus.GetRemaining();
        bool tr = LocalizationService.Instance.IsTurkish;
        _phaseHeader.Text = st.Phase switch
        {
            FocusPhaseKind.Work => st.IsPaused
                ? (tr ? $"ODAK (DURAKLATILDI) · {st.ProjectTag.ToUpperInvariant()}" : $"FOCUS (PAUSED) · {st.ProjectTag.ToUpperInvariant()}")
                : (tr ? $"ODAK · {st.ProjectTag.ToUpperInvariant()}" : $"FOCUS · {st.ProjectTag.ToUpperInvariant()}"),
            FocusPhaseKind.ShortBreak => tr ? "KISA MOLA" : "SHORT BREAK",
            FocusPhaseKind.LongBreak => tr ? "UZUN MOLA" : "LONG BREAK",
            _ => tr ? "FOCUS SYSTEM · HAZIR" : "FOCUS SYSTEM · READY"
        };
        _timerDisplay.Text = st.Phase == FocusPhaseKind.Idle
            ? $"{st.PlannedDurationMinutes:D2}:00"
            : $"{(int)rem.TotalMinutes:D2}:{rem.Seconds:D2}";
    }

    private void RenderAll(FocusPersistentState st, FocusAnalyticsSnapshot analytics)
    {
        RefreshTimerOnly();
        _goalBar.Value = analytics.DailyGoalRatio * 100.0;
        bool tr = LocalizationService.Instance.IsTurkish;
        _statsSummary.Text = tr
            ? $"Bugün: {analytics.TodayMinutes}/{analytics.DailyGoalMinutes} dk · Seri: {analytics.CurrentStreakDays} gün (En uzun: {analytics.LongestStreakDays}) · Oturum: {analytics.TotalCompletedSessions}"
            : $"Today: {analytics.TodayMinutes}/{analytics.DailyGoalMinutes}m · Streak: {analytics.CurrentStreakDays}d (Best: {analytics.LongestStreakDays}d) · Sessions: {analytics.TotalCompletedSessions}";

        var pal = DesignSystem.Themes.ThemeManager.Instance.CurrentPalette;
        var accentColor = pal.PrimaryAccent;
        var emptyBarBrush = new SolidColorBrush(pal.ElevatedSurface);
        var accentBarBrush = new SolidColorBrush(accentColor);

        _weeklyPanel.Children.Clear();
        int maxW = Math.Max(15, analytics.WeeklyStats.Max(w => w.Minutes));
        foreach (var day in analytics.WeeklyStats)
        {
            double barH = Math.Max(4, (day.Minutes / (double)maxW) * 32.0);
            var col = new StackPanel { Width = 34, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 4, 0) };
            col.Children.Add(new Border
            {
                Height = barH,
                CornerRadius = new CornerRadius(3),
                Background = day.Minutes > 0 ? accentBarBrush : emptyBarBrush
            });
            var dayTxt = new TextBlock { Text = day.DayLabel, FontSize = 9, HorizontalAlignment = HorizontalAlignment.Center };
            dayTxt.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            col.Children.Add(dayTxt);
            _weeklyPanel.Children.Add(col);
        }

        _heatmapPanel.Children.Clear();
        Color[] heatColors =
        [
            pal.ElevatedSurface,
            Color.FromArgb(90, accentColor.R, accentColor.G, accentColor.B),
            Color.FromArgb(145, accentColor.R, accentColor.G, accentColor.B),
            Color.FromArgb(205, accentColor.R, accentColor.G, accentColor.B),
            accentColor
        ];
        foreach (var cell in analytics.MonthlyHeatmap)
        {
            _heatmapPanel.Children.Add(new Border
            {
                Width = 11,
                Height = 11,
                Margin = new Thickness(1.5),
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(heatColors[Math.Clamp(cell.IntensityLevel, 0, 4)]),
                ToolTip = $"{cell.Date:dd.MM}: {cell.Minutes} dk"
            });
        }

        _historyList.Items.Clear();
        foreach (var h in st.History.TakeLast(8).Reverse())
        {
            _historyList.Items.Add($"{h.EndedUtc.ToLocalTime():dd.MM HH:mm} · {h.ProjectTag} · {h.CompletedMinutes} dk");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsVisibleChanged -= OnIsVisibleChanged;
        _tickSub?.Dispose();
        _tickSub = null;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _hub.FocusOrchestrator.FocusUpdated -= OnFocusUpdated;
    }
}
