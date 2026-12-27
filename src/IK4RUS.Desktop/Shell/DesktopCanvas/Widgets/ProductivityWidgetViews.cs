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

// ==================== 04 — POMODORO (HONEST CANCEL vs PAUSE vs ACTUAL COMPLETION + BREAKS) ====================
internal sealed class PomodoroWidgetView : IWidgetView
{
    private readonly StackPanel _root = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _headerRow = new() { LastChildFill = false };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _statsBadge = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _clock = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 2) };
    private readonly ProgressBar _goalBar = new() { Minimum = 0, Maximum = 100, Height = 5, Margin = new Thickness(0, 2, 0, 6) };
    private readonly WrapPanel _actions = new();
    private readonly Button _startPauseBtn;
    private readonly Button _cancelBtn;
    private readonly Button _shortBreakBtn;
    private readonly Button _longBreakBtn;
    private readonly Button _presetBtn;
    private readonly Button _taskLinkBtn;

    private readonly Ik4rusServiceHub _hub;
    private readonly IDisposable _tickSub;
    private readonly string _id;
    private string? _linkedTaskId;
    private string? _linkedTaskTitle;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "pomodoro";
    public FrameworkElement RootElement => _root;
    public string ClockDisplayText => _clock.Text;
    public string HeaderText => _header.Text;
    public string? LinkedTaskTitle => _linkedTaskTitle;

    public PomodoroWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _hub = hub;

        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_statsBadge, Dock.Right);
        _headerRow.Children.Add(_header);
        _headerRow.Children.Add(_statsBadge);

        _startPauseBtn = WidgetUiFactory.MakeAccentButton(WidgetUiFactory.L("Başlat", "Start"), null, 10);
        _startPauseBtn.Click += (_, _) => TriggerStartOrPauseResume();

        _cancelBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("İptal", "Cancel"), WidgetUiFactory.L("Erken iptal istatistiğe eklenmez", "Early cancel is not counted as completed"), 10);
        _cancelBtn.Click += (_, _) => TriggerCancel();

        _shortBreakBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Mola", "Break"), WidgetUiFactory.L("Kısa mola başlat", "Start short break"), 9.5);
        _shortBreakBtn.Click += (_, _) => { _hub.FocusOrchestrator.StartBreak(isLongBreak: false); Refresh(); };

        _longBreakBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Uzun", "Long"), WidgetUiFactory.L("Uzun mola başlat", "Start long break"), 9.5);
        _longBreakBtn.Click += (_, _) => { _hub.FocusOrchestrator.StartBreak(isLongBreak: true); Refresh(); };

        _presetBtn = WidgetUiFactory.MakeMiniButton("25/5", WidgetUiFactory.L("Süre şablonu: 25/5 · 50/10 · 90/20", "Preset: 25/5 · 50/10 · 90/20"), 9.5);
        _presetBtn.Click += (_, _) => CyclePreset();

        _taskLinkBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Görev: —", "Task: —"), WidgetUiFactory.L("Aktif görevi odak oturumuna bağla", "Link active task to focus session"), 9.5);
        _taskLinkBtn.Click += (_, _) => CycleLinkedTask();

        _actions.Children.Add(_startPauseBtn);
        _actions.Children.Add(_cancelBtn);
        _actions.Children.Add(_shortBreakBtn);
        _actions.Children.Add(_longBreakBtn);
        _actions.Children.Add(_presetBtn);
        _actions.Children.Add(_taskLinkBtn);

        _root.Children.Add(_headerRow);
        _root.Children.Add(_clock);
        _root.Children.Add(_goalBar);
        _root.Children.Add(_actions);

        _hub.FocusOrchestrator.FocusUpdated += OnFocusUpdated;
        LocalizationService.Instance.LanguageChanged += OnLangChanged;
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh();
        _tickSub = hub.WidgetRenderScheduler.Schedule(_id, 1000, () => _root.Dispatcher.BeginInvoke(Refresh), config.IsVisible);
    }

    private void OnFocusUpdated(FocusPersistentState _, FocusAnalyticsSnapshot __) => _root.Dispatcher.BeginInvoke(Refresh);
    private void OnLangChanged() => _root.Dispatcher.BeginInvoke(Refresh);

    public void TriggerStartOrPauseResume()
    {
        var st = _hub.Focus.CurrentState;
        if (st.Phase == FocusPhaseKind.Idle)
        {
            _hub.FocusOrchestrator.StartWorkSession(new FocusStartOptions(
                WorkMinutes: _hub.SettingsStore.Current.FocusDefaultWorkMinutes,
                ShortBreakMinutes: _hub.SettingsStore.Current.FocusShortBreakMinutes,
                LongBreakMinutes: _hub.SettingsStore.Current.FocusLongBreakMinutes,
                SessionsBeforeLongBreak: _hub.SettingsStore.Current.FocusSessionsBeforeLongBreak,
                ProjectTag: string.IsNullOrWhiteSpace(_linkedTaskTitle) ? "Genel" : _linkedTaskTitle,
                AutoTransition: _hub.SettingsStore.Current.FocusAutoTransition,
                FilterNotifications: _hub.SettingsStore.Current.FocusFilterNotifications,
                RestorePriorProfileOnEnd: _hub.SettingsStore.Current.FocusRestorePriorProfile));
        }
        else if (st.IsPaused) _hub.FocusOrchestrator.Resume();
        else _hub.FocusOrchestrator.Pause();
        Refresh();
    }

    public void TriggerCancel()
    {
        // Honest cancellation: early finish NEVER counts as a completed session or daily goal minutes!
        _hub.FocusOrchestrator.CancelSession();
        Refresh();
    }

    public void CycleLinkedTask()
    {
        var active = _hub.Tasks.Query(hideCompleted: true);
        if (active.Count == 0)
        {
            _linkedTaskId = null;
            _linkedTaskTitle = null;
            Refresh();
            return;
        }
        int cur = string.IsNullOrEmpty(_linkedTaskId)
            ? -1
            : active.ToList().FindIndex(t => t.Id.Equals(_linkedTaskId, StringComparison.OrdinalIgnoreCase));
        int next = cur + 1;
        if (next >= active.Count)
        {
            _linkedTaskId = null;
            _linkedTaskTitle = null;
        }
        else
        {
            _linkedTaskId = active[next].Id;
            _linkedTaskTitle = active[next].Title;
        }
        Refresh();
    }

    public void CyclePreset()
    {
        var cur = _hub.SettingsStore.Current.FocusDefaultWorkMinutes;
        var (w, b) = cur switch
        {
            25 => (50, 10),
            50 => (90, 20),
            _ => (25, 5)
        };
        _hub.SettingsStore.Update(s => { s.FocusDefaultWorkMinutes = w; s.FocusShortBreakMinutes = b; });
        Refresh();
    }

    private void Refresh()
    {
        _hub.FocusOrchestrator.CheckExpiration();
        var st = _hub.Focus.CurrentState;
        var rem = _hub.Focus.GetRemaining();
        var analytics = _hub.FocusOrchestrator.GetAnalytics();
        var settings = _hub.SettingsStore.Current;

        _presetBtn.Content = $"{settings.FocusDefaultWorkMinutes}/{settings.FocusShortBreakMinutes}";
        string shortTask = string.IsNullOrWhiteSpace(_linkedTaskTitle)
            ? WidgetUiFactory.L("Görev: —", "Task: —")
            : (_linkedTaskTitle.Length > 14 ? _linkedTaskTitle[..14] + "…" : _linkedTaskTitle);
        _taskLinkBtn.Content = shortTask;
        WidgetUiFactory.StyleButton(_taskLinkBtn, _theme, isActive: !string.IsNullOrWhiteSpace(_linkedTaskTitle));
        _statsBadge.Text = $"{analytics.TodayMinutes}/{analytics.DailyGoalMinutes}m · {analytics.TotalCompletedSessions}✓";

        _header.Text = st.Phase switch
        {
            FocusPhaseKind.Work when st.IsPaused => WidgetUiFactory.L($"DURAKLATILDI · {st.ProjectTag.ToUpperInvariant()}", $"PAUSED · {st.ProjectTag.ToUpperInvariant()}"),
            FocusPhaseKind.Work => WidgetUiFactory.L($"ODAK · {st.ProjectTag.ToUpperInvariant()}", $"FOCUS · {st.ProjectTag.ToUpperInvariant()}"),
            FocusPhaseKind.ShortBreak => WidgetUiFactory.L("KISA MOLA", "SHORT BREAK"),
            FocusPhaseKind.LongBreak => WidgetUiFactory.L("UZUN MOLA", "LONG BREAK"),
            _ => "POMODORO"
        };

        _clock.Text = st.Phase == FocusPhaseKind.Idle
            ? $"{settings.FocusDefaultWorkMinutes:D2}:00"
            : $"{(int)rem.TotalMinutes:D2}:{rem.Seconds:D2}";

        _startPauseBtn.Content = st.Phase == FocusPhaseKind.Idle
            ? WidgetUiFactory.L("Başlat", "Start")
            : st.IsPaused ? WidgetUiFactory.L("Devam", "Resume") : WidgetUiFactory.L("Duraklat", "Pause");
        _cancelBtn.IsEnabled = st.Phase != FocusPhaseKind.Idle;
        _goalBar.Value = analytics.DailyGoalRatio * 100.0;
    }

    public void ApplyConfig(WidgetInstanceConfig config) => _clock.FontSize = 28 * config.FontSizeScale;

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        _statsBadge.Foreground = _theme.SecondaryText;
        _clock.Foreground = _theme.PrimaryText;
        WidgetUiFactory.StyleProgressBar(_goalBar, _theme);
        WidgetUiFactory.StyleButton(_startPauseBtn, _theme, isActive: true);
        WidgetUiFactory.StyleButton(_cancelBtn, _theme, isDanger: true);
        WidgetUiFactory.StyleButton(_shortBreakBtn, _theme);
        WidgetUiFactory.StyleButton(_longBreakBtn, _theme);
        WidgetUiFactory.StyleButton(_presetBtn, _theme);
        WidgetUiFactory.StyleButton(_taskLinkBtn, _theme, isActive: !string.IsNullOrWhiteSpace(_linkedTaskTitle));
    }

    public void Pause() { }
    public void Resume() => Refresh();
    public void Dispose()
    {
        _hub.FocusOrchestrator.FocusUpdated -= OnFocusUpdated;
        LocalizationService.Instance.LanguageChanged -= OnLangChanged;
        _tickSub.Dispose();
    }
}


// ==================== 12 — TASKS (CHECKBOXES, SEARCH, DUE, PRIORITY, TAGS, INLINE SUBTASKS, DRAG SORT) ====================
internal sealed class TasksWidgetView : IWidgetView
{
    private const string TaskDragFormat = "IK4RUS.TaskWidget.TaskId";

    private readonly Grid _root = new();
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _filterBtn;
    private readonly Button _prioFilterBtn;
    private readonly Button _priorityBtn;
    private readonly Button _dueBtn;
    private readonly WrapPanel _tagChipsPanel = new() { Margin = new Thickness(0, 2, 0, 2) };
    private readonly TextBox _searchInput;
    private readonly TextBox _addInput;
    private readonly Button _addBtn;
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly TaskListService _tasks;
    private readonly string _id;
    private bool _hideCompleted;
    private int _dueMode; // 0=None, 1=Today, 2=Tomorrow
    private int _prioFilterMode; // 0=All, 1=High+, 2=Urgent
    private string? _activeTagFilter;
    private string? _addingSubTaskForId;
    private string _searchQuery = string.Empty;
    private TaskPriorityLevel _nextPriority = TaskPriorityLevel.Normal;
    private Point _dragStart;
    private string? _dragTaskId;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "tasks";
    public FrameworkElement RootElement => _root;
    public int FilteredTaskCount => QueryFilteredTasks().Count;
    public string? ActiveTagFilter => _activeTagFilter;

    public TasksWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _tasks = hub.Tasks;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var top = new DockPanel { LastChildFill = false };
        _header.Text = WidgetUiFactory.L("GÖREVLER", "TASKS");
        _filterBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Tümü", "All"), WidgetUiFactory.L("Tamamlananları gizle/göster", "Hide/Show completed"), 9.5);
        _filterBtn.Click += (_, _) => { _hideCompleted = !_hideCompleted; Refresh(); };
        _prioFilterBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Öncelik", "Prio"), WidgetUiFactory.L("Öncelik filtresi: Tümü / Yüksek+ / Acil", "Priority filter: All / High+ / Urgent"), 9.5);
        _prioFilterBtn.Margin = new Thickness(0, 0, 4, 0);
        _prioFilterBtn.Click += (_, _) => { _prioFilterMode = (_prioFilterMode + 1) % 3; Refresh(); };
        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_filterBtn, Dock.Right);
        DockPanel.SetDock(_prioFilterBtn, Dock.Right);
        top.Children.Add(_header);
        top.Children.Add(_filterBtn);
        top.Children.Add(_prioFilterBtn);
        Grid.SetRow(top, 0);
        _root.Children.Add(top);

        string searchPh = WidgetUiFactory.L("Görevlerde ara...", "Search tasks...");
        _searchInput = WidgetUiFactory.MakeInputBox(searchPh, 10.5);
        _searchInput.TextChanged += (_, _) => { _searchQuery = _searchInput.Text ?? string.Empty; Refresh(); };
        var searchHost = WidgetUiFactory.WrapWithPlaceholder(_searchInput, searchPh, new Thickness(0, 4, 0, 2));
        Grid.SetRow(searchHost, 1);
        _root.Children.Add(searchHost);

        Grid.SetRow(_tagChipsPanel, 2);
        _root.Children.Add(_tagChipsPanel);

        var addBar = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        _dueBtn = WidgetUiFactory.MakeMiniButton("—", WidgetUiFactory.L("Son tarih: Yok / Bugün / Yarın", "Due date: None / Today / Tomorrow"), 9.5);
        _dueBtn.Margin = new Thickness(4, 0, 0, 0);
        _dueBtn.Click += (_, _) => { _dueMode = (_dueMode + 1) % 3; UpdateDueButton(); };
        _priorityBtn = WidgetUiFactory.MakeMiniButton("·", WidgetUiFactory.L("Öncelik: Normal / Yüksek / Acil", "Priority: Normal / High / Urgent"), 10.5);
        _priorityBtn.Margin = new Thickness(4, 0, 0, 0);
        _priorityBtn.Click += (_, _) =>
        {
            _nextPriority = _nextPriority switch
            {
                TaskPriorityLevel.Normal => TaskPriorityLevel.High,
                TaskPriorityLevel.High => TaskPriorityLevel.Urgent,
                _ => TaskPriorityLevel.Normal
            };
            UpdatePriorityButton();
        };
        _addBtn = WidgetUiFactory.MakeAccentButton("+", WidgetUiFactory.L("Görev ekle (#etiket destekli)", "Add task (supports #tags)"), 10.5);
        _addBtn.Margin = new Thickness(4, 0, 0, 0);
        _addBtn.Click += (_, _) => AddFromInput();
        string addPh = WidgetUiFactory.L("Görev ekle (#etiket)...", "Add task (#tag)...");
        _addInput = WidgetUiFactory.MakeInputBox(WidgetUiFactory.L("Yeni görev yazıp Enter'a basın (#etiket ekleyebilirsiniz)...", "Type a task and press Enter (optional #tag)..."), 11);
        _addInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddFromInput(); };
        var addInputHost = WidgetUiFactory.WrapWithPlaceholder(_addInput, addPh);
        DockPanel.SetDock(_addBtn, Dock.Right);
        DockPanel.SetDock(_priorityBtn, Dock.Right);
        DockPanel.SetDock(_dueBtn, Dock.Right);
        addBar.Children.Add(_addBtn);
        addBar.Children.Add(_priorityBtn);
        addBar.Children.Add(_dueBtn);
        addBar.Children.Add(addInputHost);
        Grid.SetRow(addBar, 3);
        _root.Children.Add(addBar);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list };
        Grid.SetRow(scroll, 4);
        _root.Children.Add(scroll);

        _tasks.TasksChanged += OnChanged;
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh();
    }

    public void SetSearchQuery(string query) => _searchInput.Text = query ?? string.Empty;
    public void SetTagFilter(string? tag) { _activeTagFilter = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(); Refresh(); }

    public TaskItemModel? AddTaskInteractive(string title, TaskPriorityLevel priority = TaskPriorityLevel.Normal, DateTime? dueDateLocal = null, IEnumerable<string>? tags = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var parsedTags = new List<string>();
        if (tags is not null)
            parsedTags.AddRange(tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim().TrimStart('#')));

        // Extract inline #tags from title text cleanly
        var cleanWords = new List<string>();
        foreach (string tok in title.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (tok.StartsWith('#') && tok.Length > 1)
            {
                string tag = tok[1..].Trim();
                if (!string.IsNullOrWhiteSpace(tag) && !parsedTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    parsedTags.Add(tag);
            }
            else
            {
                cleanWords.Add(tok);
            }
        }
        string cleanTitle = cleanWords.Count > 0 ? string.Join(' ', cleanWords) : title.Trim();
        return _tasks.AddOrUpdate(new TaskItemModel { Title = cleanTitle, Priority = priority, DueDateLocal = dueDateLocal, Tags = parsedTags });
    }

    public bool ReorderTaskInteractive(string draggedId, string targetId) => _tasks.ReorderTask(draggedId, targetId);

    public bool AddSubTaskInteractive(string taskId, string subTaskTitle)
    {
        if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(subTaskTitle)) return false;
        var task = _tasks.Query(hideCompleted: false).FirstOrDefault(t => t.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase));
        if (task is null) return false;
        task.SubTasks.Add(new SubTaskItem { Title = subTaskTitle.Trim() });
        _tasks.AddOrUpdate(task);
        return true;
    }

    private void UpdateDueButton()
    {
        _dueBtn.Content = _dueMode switch
        {
            1 => WidgetUiFactory.L("Bug", "Tod"),
            2 => WidgetUiFactory.L("Yar", "Tom"),
            _ => "—"
        };
        WidgetUiFactory.StyleButton(_dueBtn, _theme, isActive: _dueMode > 0);
    }

    private void UpdatePriorityButton()
    {
        _priorityBtn.Content = _nextPriority switch
        {
            TaskPriorityLevel.Urgent => "!!",
            TaskPriorityLevel.High => "!",
            _ => "·"
        };
        WidgetUiFactory.StyleButton(_priorityBtn, _theme, isActive: _nextPriority == TaskPriorityLevel.High, isDanger: _nextPriority == TaskPriorityLevel.Urgent);
    }

    private void AddFromInput()
    {
        DateTime? due = _dueMode switch
        {
            1 => DateTime.Today,
            2 => DateTime.Today.AddDays(1),
            _ => null
        };
        if (AddTaskInteractive(_addInput.Text, _nextPriority, due) is not null) _addInput.Text = string.Empty;
    }

    private void OnChanged() => _root.Dispatcher.BeginInvoke(Refresh);

    private IReadOnlyList<TaskItemModel> QueryFilteredTasks()
    {
        TaskPriorityLevel? minP = _prioFilterMode switch
        {
            1 => TaskPriorityLevel.High,
            2 => TaskPriorityLevel.Urgent,
            _ => null
        };
        var items = _tasks.Query(hideCompleted: _hideCompleted, tag: _activeTagFilter, minPriority: minP);
        if (string.IsNullOrWhiteSpace(_searchQuery)) return items;
        string q = LocalizationService.FoldTurkish(_searchQuery.Trim());
        return items.Where(t =>
            LocalizationService.FoldTurkish(t.Title).Contains(q, StringComparison.Ordinal) ||
            LocalizationService.FoldTurkish(t.Category).Contains(q, StringComparison.Ordinal) ||
            (t.Tags ?? []).Any(tg => LocalizationService.FoldTurkish(tg).Contains(q, StringComparison.Ordinal)) ||
            t.SubTasks.Any(st => LocalizationService.FoldTurkish(st.Title).Contains(q, StringComparison.Ordinal))).ToList();
    }

    private void Refresh()
    {
        _filterBtn.Content = _hideCompleted ? WidgetUiFactory.L("Aktif", "Active") : WidgetUiFactory.L("Tümü", "All");
        WidgetUiFactory.StyleButton(_filterBtn, _theme, isActive: _hideCompleted);
        _prioFilterBtn.Content = _prioFilterMode switch
        {
            1 => "!",
            2 => "!!",
            _ => WidgetUiFactory.L("Öncelik", "Prio")
        };
        WidgetUiFactory.StyleButton(_prioFilterBtn, _theme, isActive: _prioFilterMode == 1, isDanger: _prioFilterMode == 2);

        // Rebuild dynamic tag filter chips
        _tagChipsPanel.Children.Clear();
        var allTags = _tasks.GetAllTags();
        if (allTags.Count > 0)
        {
            _tagChipsPanel.Visibility = Visibility.Visible;
            var allChip = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("#Tümü", "#All"), null, 9);
            allChip.Padding = new Thickness(5, 1, 5, 1);
            WidgetUiFactory.StyleButton(allChip, _theme, isActive: string.IsNullOrEmpty(_activeTagFilter));
            allChip.Click += (_, _) => SetTagFilter(null);
            _tagChipsPanel.Children.Add(allChip);

            foreach (string tag in allTags.Take(6))
            {
                string tCopy = tag;
                var chip = WidgetUiFactory.MakeMiniButton("#" + tag, null, 9);
                chip.Padding = new Thickness(5, 1, 5, 1);
                WidgetUiFactory.StyleButton(chip, _theme, isActive: string.Equals(_activeTagFilter, tCopy, StringComparison.OrdinalIgnoreCase));
                chip.Click += (_, _) => SetTagFilter(string.Equals(_activeTagFilter, tCopy, StringComparison.OrdinalIgnoreCase) ? null : tCopy);
                _tagChipsPanel.Children.Add(chip);
            }
        }
        else
        {
            _tagChipsPanel.Visibility = Visibility.Collapsed;
        }

        _list.Children.Clear();
        var items = QueryFilteredTasks();
        if (items.Count == 0)
        {
            var emptyCard = new Border { Margin = new Thickness(0, 4, 0, 0) };
            if (Application.Current?.TryFindResource("EmptyStateCardStyle") is Style es) emptyCard.Style = es;
            emptyCard.Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(_searchQuery) && string.IsNullOrEmpty(_activeTagFilter)
                    ? WidgetUiFactory.L("Aktif görev yok", "No active tasks")
                    : WidgetUiFactory.L("Filtreyle eşleşen görev yok", "No matching tasks"),
                FontSize = 11.5,
                Foreground = _theme.MutedText
            };
            _list.Children.Add(emptyCard);
            return;
        }
        foreach (var t in items.Take(8))
        {
            string tid = t.Id;
            var taskBlock = new StackPanel { Margin = new Thickness(0, 2, 0, 3), AllowDrop = true, Tag = tid };
            taskBlock.PreviewMouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(_root); _dragTaskId = tid; };
            taskBlock.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _dragTaskId != tid) return;
                var pos = e.GetPosition(_root);
                if (Math.Abs(pos.Y - _dragStart.Y) >= SystemParameters.MinimumVerticalDragDistance)
                {
                    _dragTaskId = null;
                    DragDrop.DoDragDrop(taskBlock, new DataObject(TaskDragFormat, tid), DragDropEffects.Move);
                }
            };
            taskBlock.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(TaskDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            taskBlock.Drop += (_, e) =>
            {
                if (e.Data.GetDataPresent(TaskDragFormat) && e.Data.GetData(TaskDragFormat) is string draggedId)
                {
                    _tasks.ReorderTask(draggedId, tid);
                    e.Handled = true;
                }
            };

            var row = new DockPanel();
            var del = WidgetUiFactory.MakeMiniButton("×", WidgetUiFactory.L("Sil", "Delete"), 9.5);
            del.Padding = new Thickness(5, 0, 5, 0);
            WidgetUiFactory.StyleButton(del, _theme);
            del.Click += (_, _) => _tasks.Delete(tid);
            DockPanel.SetDock(del, Dock.Right);

            var subAddToggle = WidgetUiFactory.MakeMiniButton("↳+", WidgetUiFactory.L("Alt görev ekle", "Add subtask"), 9);
            subAddToggle.Padding = new Thickness(4, 0, 4, 0);
            subAddToggle.Margin = new Thickness(0, 0, 2, 0);
            WidgetUiFactory.StyleButton(subAddToggle, _theme, isActive: string.Equals(_addingSubTaskForId, tid, StringComparison.OrdinalIgnoreCase));
            subAddToggle.Click += (_, _) =>
            {
                _addingSubTaskForId = string.Equals(_addingSubTaskForId, tid, StringComparison.OrdinalIgnoreCase) ? null : tid;
                Refresh();
            };
            DockPanel.SetDock(subAddToggle, Dock.Right);

            string subBadge = t.SubTasks.Count > 0 ? $" ({t.SubTasks.Count(s => s.IsCompleted)}/{t.SubTasks.Count})" : string.Empty;
            string dueBadge = t.DueDateLocal.HasValue ? $" · {t.DueDateLocal.Value:dd/MM}" : string.Empty;
            string tagsBadge = (t.Tags is { Count: > 0 }) ? " " + string.Join(" ", t.Tags.Take(2).Select(x => "#" + x)) : string.Empty;
            string prioPrefix = t.Priority == TaskPriorityLevel.Urgent ? "!! " : t.Priority == TaskPriorityLevel.High ? "! " : string.Empty;
            var cb = new CheckBox
            {
                IsChecked = t.IsCompleted,
                Content = $"{prioPrefix}{t.Title}{tagsBadge}{subBadge}{dueBadge}",
                Foreground = t.IsCompleted ? _theme.MutedText : _theme.PrimaryText,
                FontSize = 11.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            cb.Click += (_, _) => _tasks.ToggleCompleted(tid);

            row.Children.Add(del);
            row.Children.Add(subAddToggle);
            row.Children.Add(cb);
            taskBlock.Children.Add(row);

            // Inline subtask entry row when toggled open
            if (string.Equals(_addingSubTaskForId, tid, StringComparison.OrdinalIgnoreCase))
            {
                var subRow = new DockPanel { Margin = new Thickness(18, 2, 0, 2) };
                var subInput = WidgetUiFactory.MakeInputBox(WidgetUiFactory.L("Alt görev...", "Subtask..."), 10);
                WidgetUiFactory.StyleInputBox(subInput, _theme);
                var subOk = WidgetUiFactory.MakeAccentButton("+", null, 9.5);
                WidgetUiFactory.StyleButton(subOk, _theme, isActive: true);
                subOk.Margin = new Thickness(4, 0, 0, 0);
                void CommitSub()
                {
                    if (AddSubTaskInteractive(tid, subInput.Text))
                        _addingSubTaskForId = null;
                }
                subOk.Click += (_, _) => CommitSub();
                subInput.KeyDown += (_, ke) => { if (ke.Key == Key.Enter) CommitSub(); };
                DockPanel.SetDock(subOk, Dock.Right);
                subRow.Children.Add(subOk);
                subRow.Children.Add(subInput);
                taskBlock.Children.Add(subRow);
            }

            // Render up to 3 subtasks inline with direct toggle checkboxes
            foreach (var sub in t.SubTasks.Take(3))
            {
                string sid = sub.Id;
                var subCb = new CheckBox
                {
                    IsChecked = sub.IsCompleted,
                    Content = sub.Title,
                    Foreground = sub.IsCompleted ? _theme.MutedText : _theme.SecondaryText,
                    FontSize = 10.5,
                    Margin = new Thickness(18, 1, 0, 1),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                subCb.Click += (_, _) => _tasks.ToggleSubTask(tid, sid);
                taskBlock.Children.Add(subCb);
            }

            _list.Children.Add(taskBlock);
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config) { }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        WidgetUiFactory.StyleButton(_filterBtn, _theme, isActive: _hideCompleted);
        UpdateDueButton();
        UpdatePriorityButton();
        WidgetUiFactory.StyleButton(_addBtn, _theme, isActive: true);
        WidgetUiFactory.StyleInputBox(_searchInput, _theme);
        WidgetUiFactory.StyleInputBox(_addInput, _theme);
        Refresh();
    }

    public void Pause() { }
    public void Resume() => Refresh();
    public void Dispose() => _tasks.TasksChanged -= OnChanged;
}


// ==================== 13 — STICKY NOTES (INLINE EDIT AUTO-SAVE + SAFE MARKDOWN + PIN + COLOR TAG + SEARCH + MD EXPORT) ====================
internal sealed class StickyNotesWidgetView : IWidgetView
{
    private static readonly string[] ColorTagPalette = ["#1E2620", "#1E3A2F", "#3B2F18", "#1B2E42", "#3D1E2E"];

    private readonly Grid _root = new();
    private readonly Border _colorTagPill = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _pinBtn;
    private readonly Button _colorBtn;
    private readonly Button _exportBtn;
    private readonly Button _prevBtn;
    private readonly Button _nextBtn;
    private readonly Button _newBtn;
    private readonly Button _editBtn;
    private readonly TextBox _searchBox;
    private readonly StackPanel _viewBlocks = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox _editorBox;
    private readonly StickyNotesService _notes;
    private readonly Ik4rusServiceHub _hub;
    private WidgetInstanceConfig _cfg;

    private int _noteIndex;
    private bool _isEditing;
    private bool _suppressEditorSave;
    private string _searchFilter = string.Empty;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _cfg.InstanceId;
    public string WidgetTypeId => "sticky-notes";
    public FrameworkElement RootElement => _root;
    public int FilteredNoteCount => GetFilteredNotes().Count;
    public string? SelectedNoteId => ResolveActiveNote(GetFilteredNotes())?.Id;
    public string HeaderTextValue => _header.Text;

    public StickyNotesWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _cfg = config;
        _hub = hub;
        _notes = hub.StickyNotes;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        _header.TextTrimming = TextTrimming.CharacterEllipsis;
        titleLeft.Children.Add(_colorTagPill);
        titleLeft.Children.Add(_header);
        Grid.SetColumn(titleLeft, 0);

        _pinBtn = WidgetUiFactory.MakeMiniButton("☆", WidgetUiFactory.L("Notu sabitle / kaldır", "Pin / Unpin note"), 9.5);
        _pinBtn.Click += (_, _) => TogglePinCurrentNote();
        _colorBtn = WidgetUiFactory.MakeMiniButton("●", WidgetUiFactory.L("Renk etiketi değiştir", "Cycle color tag"), 9.5);
        _colorBtn.Click += (_, _) => CycleColorTagCurrentNote();
        _exportBtn = WidgetUiFactory.MakeMiniButton("↓", WidgetUiFactory.L("Yerel .md olarak dışa aktar", "Export local .md"), 9.5);
        _exportBtn.Click += (_, _) => PromptExportMarkdown();
        _prevBtn = WidgetUiFactory.MakeMiniButton("‹", WidgetUiFactory.L("Önceki not", "Previous note"), 10);
        _prevBtn.Click += (_, _) => StepNote(-1);
        _nextBtn = WidgetUiFactory.MakeMiniButton("›", WidgetUiFactory.L("Sonraki not", "Next note"), 10);
        _nextBtn.Click += (_, _) => StepNote(1);
        _newBtn = WidgetUiFactory.MakeMiniButton("+", WidgetUiFactory.L("Yeni not", "New note"), 10);
        _newBtn.Click += (_, _) => CreateNewNote();
        _editBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Düzenle", "Edit"), null, 9.5);
        _editBtn.Click += (_, _) => ToggleEditMode();

        var topBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        topBtns.Children.Add(_prevBtn);
        topBtns.Children.Add(_nextBtn);
        topBtns.Children.Add(_newBtn);
        topBtns.Children.Add(_editBtn);
        Grid.SetColumn(topBtns, 1);

        top.Children.Add(titleLeft);
        top.Children.Add(topBtns);
        Grid.SetRow(top, 0);
        _root.Children.Add(top);

        var toolsRow = new Grid { Margin = new Thickness(0, 4, 0, 2) };
        toolsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        string noteSearchPh = WidgetUiFactory.L("Notlarda ara...", "Search notes...");
        _searchBox = WidgetUiFactory.MakeInputBox(noteSearchPh, 10.5);
        _searchBox.TextChanged += (_, _) => { _searchFilter = _searchBox.Text ?? string.Empty; _noteIndex = 0; Refresh(); };
        var noteSearchHost = WidgetUiFactory.WrapWithPlaceholder(_searchBox, noteSearchPh, new Thickness(0, 0, 4, 0));
        Grid.SetColumn(noteSearchHost, 0);

        var utilBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        utilBtns.Children.Add(_pinBtn);
        utilBtns.Children.Add(_colorBtn);
        utilBtns.Children.Add(_exportBtn);
        Grid.SetColumn(utilBtns, 1);

        toolsRow.Children.Add(noteSearchHost);
        toolsRow.Children.Add(utilBtns);
        Grid.SetRow(toolsRow, 1);
        _root.Children.Add(toolsRow);

        _editorBox = WidgetUiFactory.MakeInputBox(WidgetUiFactory.L("Markdown destekli not yazın...", "Write Markdown note..."), 11.5);
        _editorBox.AcceptsReturn = true;
        _editorBox.TextWrapping = TextWrapping.Wrap;
        _editorBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _editorBox.VerticalContentAlignment = VerticalAlignment.Top;
        _editorBox.Visibility = Visibility.Collapsed;
        _editorBox.TextChanged += (_, _) => AutoSaveCurrentEditor();

        var bodyGrid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        bodyGrid.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _viewBlocks });
        bodyGrid.Children.Add(_editorBox);
        Grid.SetRow(bodyGrid, 2);
        _root.Children.Add(bodyGrid);

        _notes.NotesChanged += OnChanged;
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh();
    }

    public IReadOnlyList<StickyNoteModel> GetFilteredNotes()
    {
        var all = _notes.GetAllNotes();
        if (string.IsNullOrWhiteSpace(_searchFilter)) return all;
        string q = LocalizationService.FoldTurkish(_searchFilter.Trim());
        return all.Where(n =>
            LocalizationService.FoldTurkish(n.Title).Contains(q, StringComparison.Ordinal) ||
            LocalizationService.FoldTurkish(n.MarkdownBody).Contains(q, StringComparison.Ordinal)).ToList();
    }

    public void SetSearchQuery(string query)
    {
        _searchBox.Text = query ?? string.Empty;
    }

    private StickyNoteModel? ResolveActiveNote(IReadOnlyList<StickyNoteModel> all)
    {
        if (all.Count == 0) return null;
        string? pinnedId = _cfg.CustomSettings.GetValueOrDefault("noteId");
        if (!string.IsNullOrWhiteSpace(pinnedId))
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Id.Equals(pinnedId, StringComparison.OrdinalIgnoreCase))
                {
                    _noteIndex = i;
                    return all[i];
                }
            }
        }
        _noteIndex = Math.Clamp(_noteIndex, 0, all.Count - 1);
        return all[_noteIndex];
    }

    private void StepNote(int delta)
    {
        var all = GetFilteredNotes();
        if (all.Count == 0) return;
        ResolveActiveNote(all);
        int nextIdx = (_noteIndex + delta + all.Count) % all.Count;
        _noteIndex = nextIdx;
        SelectNoteById(all[nextIdx].Id);
    }

    public void SelectNoteById(string? noteId)
    {
        if (string.IsNullOrWhiteSpace(noteId))
            _cfg.CustomSettings.Remove("noteId");
        else
            _cfg.CustomSettings["noteId"] = noteId.Trim();

        var stored = _hub.WidgetLayout.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(_cfg.InstanceId, StringComparison.OrdinalIgnoreCase));
        if (stored is not null)
        {
            if (string.IsNullOrWhiteSpace(noteId))
                stored.CustomSettings.Remove("noteId");
            else
                stored.CustomSettings["noteId"] = noteId.Trim();
            _hub.WidgetLayout.SaveLayout(_hub.WidgetLayout.ActiveLayout);
        }
        Refresh();
    }

    public bool TogglePinCurrentNote()
    {
        var note = ResolveActiveNote(GetFilteredNotes());
        if (note is null) return false;
        note.IsPinned = !note.IsPinned;
        _notes.SaveNote(note);
        Refresh();
        return note.IsPinned;
    }

    public string? CycleColorTagCurrentNote()
    {
        var note = ResolveActiveNote(GetFilteredNotes());
        if (note is null) return null;
        int idx = Array.FindIndex(ColorTagPalette, c => c.Equals(note.ColorHex, StringComparison.OrdinalIgnoreCase));
        note.ColorHex = ColorTagPalette[(idx + 1) % ColorTagPalette.Length];
        _notes.SaveNote(note);
        Refresh();
        return note.ColorHex;
    }

    public bool ExportCurrentNoteMarkdown(string targetFilePath)
    {
        var note = ResolveActiveNote(GetFilteredNotes());
        if (note is null || string.IsNullOrWhiteSpace(targetFilePath)) return false;
        string md = $"# {note.Title}\n\n{note.MarkdownBody}\n";
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(targetFilePath))!);
        File.WriteAllText(targetFilePath, md);
        return true;
    }

    private void PromptExportMarkdown()
    {
        var note = ResolveActiveNote(GetFilteredNotes());
        if (note is null) return;
        string safeName = string.Concat(note.Title.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "ik4rus-note";
        var dlg = new SaveFileDialog
        {
            Filter = "Markdown (*.md)|*.md",
            FileName = $"{safeName}.md",
            Title = WidgetUiFactory.L("Notu Markdown olarak dışa aktar", "Export note as Markdown")
        };
        if (dlg.ShowDialog() == true)
            ExportCurrentNoteMarkdown(dlg.FileName);
    }

    public StickyNoteModel CreateNewNote(string? title = null, string? body = null)
    {
        var created = _notes.SaveNote(new StickyNoteModel
        {
            Title = string.IsNullOrWhiteSpace(title) ? WidgetUiFactory.L("Hızlı Not", "Quick Note") : title.Trim(),
            MarkdownBody = body ?? string.Empty
        });
        _isEditing = string.IsNullOrEmpty(body);
        SelectNoteById(created.Id);
        return created;
    }

    public void ToggleEditMode()
    {
        var all = _notes.GetAllNotes();
        if (all.Count == 0) CreateNewNote();
        _isEditing = !_isEditing;
        Refresh();
        if (_isEditing) _editorBox.Focus();
    }

    private void AutoSaveCurrentEditor()
    {
        if (_suppressEditorSave) return;
        var current = ResolveActiveNote(GetFilteredNotes());
        if (current is null) return;
        current.MarkdownBody = _editorBox.Text;
        _notes.SaveNote(current);
    }

    private void OnChanged() => _root.Dispatcher.BeginInvoke(Refresh);

    private void Refresh()
    {
        var all = GetFilteredNotes();
        _prevBtn.Visibility = all.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _nextBtn.Visibility = all.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _editBtn.Content = _isEditing ? WidgetUiFactory.L("Görünüm", "View") : WidgetUiFactory.L("Düzenle", "Edit");

        if (all.Count == 0)
        {
            _header.Text = WidgetUiFactory.L("YAPIŞKAN NOT", "STICKY NOTE");
            _pinBtn.Content = "☆";
            _colorTagPill.Background = _theme.Accent;
            _editorBox.Visibility = Visibility.Collapsed;
            _viewBlocks.Visibility = Visibility.Visible;
            _viewBlocks.Children.Clear();
            _viewBlocks.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(_searchFilter)
                    ? WidgetUiFactory.L("+ ile hızlı not oluşturun", "Click + to create a quick note")
                    : WidgetUiFactory.L("Aramayla eşleşen not yok", "No notes match search"),
                FontSize = 11.5,
                Foreground = _theme.MutedText
            });
            return;
        }

        var note = ResolveActiveNote(all);
        if (note is null) return;
        _pinBtn.Content = note.IsPinned ? "★" : "☆";
        WidgetUiFactory.StyleButton(_pinBtn, _theme, isActive: note.IsPinned);
        _colorTagPill.Background = ResolveTagBrush(note.ColorHex);
        var upperCulture = WidgetUiFactory.IsTr ? CultureInfo.GetCultureInfo("tr-TR") : CultureInfo.InvariantCulture;
        _header.Text = $"{(note.IsPinned ? "★ " : "")}{note.Title.ToUpper(upperCulture)}{(all.Count > 1 ? $" ({_noteIndex + 1}/{all.Count})" : "")}";

        if (_isEditing)
        {
            _viewBlocks.Visibility = Visibility.Collapsed;
            _editorBox.Visibility = Visibility.Visible;
            if (_editorBox.Text != note.MarkdownBody)
            {
                _suppressEditorSave = true;
                _editorBox.Text = note.MarkdownBody;
                _suppressEditorSave = false;
            }
            return;
        }

        _editorBox.Visibility = Visibility.Collapsed;
        _viewBlocks.Visibility = Visibility.Visible;
        _viewBlocks.Children.Clear();
        var blocks = StickyNotesService.ParseBasicMarkdown(note.MarkdownBody);
        if (blocks.Count == 0)
        {
            _viewBlocks.Children.Add(new TextBlock { Text = WidgetUiFactory.L("Boş not · Düzenle'ye tıklayın", "Empty note · Click Edit"), FontSize = 11.5, Foreground = _theme.MutedText });
            return;
        }
        foreach (var b in blocks.Take(10))
        {
            if (b.Kind == MarkdownBlockKind.CheckItem)
            {
                var cb = new CheckBox
                {
                    IsChecked = b.IsChecked,
                    Content = b.Text,
                    Foreground = b.IsChecked ? _theme.MutedText : _theme.PrimaryText,
                    FontSize = 11.5,
                    Margin = new Thickness(0, 1, 0, 1)
                };
                string itemText = b.Text;
                bool wasChecked = b.IsChecked;
                cb.Click += (_, _) =>
                {
                    string from = wasChecked ? $"- [x] {itemText}" : $"- [ ] {itemText}";
                    string to = wasChecked ? $"- [ ] {itemText}" : $"- [x] {itemText}";
                    note.MarkdownBody = note.MarkdownBody.Replace(from, to, StringComparison.OrdinalIgnoreCase);
                    _notes.SaveNote(note);
                };
                _viewBlocks.Children.Add(cb);
            }
            else
            {
                _viewBlocks.Children.Add(new TextBlock
                {
                    Text = b.Kind == MarkdownBlockKind.BulletItem ? "• " + b.Text : b.Text,
                    FontWeight = b.Kind == MarkdownBlockKind.Heading ? FontWeights.SemiBold : FontWeights.Normal,
                    FontSize = b.Kind == MarkdownBlockKind.Heading ? 12.5 : 11.5,
                    Foreground = b.Kind == MarkdownBlockKind.Heading ? _theme.Accent : _theme.PrimaryText,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 1)
                });
            }
        }
    }

    private Brush ResolveTagBrush(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Equals("#1E2620", StringComparison.OrdinalIgnoreCase))
            return _theme.Accent;
        Color accentCol = (_theme.Accent as SolidColorBrush)?.Color ?? Color.FromRgb(181, 245, 162);
        var color = hex.ToUpperInvariant() switch
        {
            "#1E3A2F" => Color.FromRgb(110, 231, 183),
            "#3B2F18" => Color.FromRgb(245, 158, 11),
            "#1B2E42" => Color.FromRgb(96, 165, 250),
            "#3D1E2E" => Color.FromRgb(244, 114, 182),
            _ => accentCol
        };
        var safe = ThemeColorMath.EnsureMinimumContrast(color, _theme.Surface.Color, 3.0);
        var b = new SolidColorBrush(safe);
        b.Freeze();
        return b;
    }

    public void ApplyConfig(WidgetInstanceConfig config)
    {
        _cfg = config;
        Refresh();
    }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        WidgetUiFactory.StyleButton(_pinBtn, _theme);
        WidgetUiFactory.StyleButton(_colorBtn, _theme);
        WidgetUiFactory.StyleButton(_exportBtn, _theme);
        WidgetUiFactory.StyleButton(_prevBtn, _theme);
        WidgetUiFactory.StyleButton(_nextBtn, _theme);
        WidgetUiFactory.StyleButton(_newBtn, _theme);
        WidgetUiFactory.StyleButton(_editBtn, _theme, isActive: _isEditing);
        WidgetUiFactory.StyleInputBox(_searchBox, _theme);
        WidgetUiFactory.StyleInputBox(_editorBox, _theme);
        Refresh();
    }

    public void Pause() { }
    public void Resume() => Refresh();
    public void Dispose() => _notes.NotesChanged -= OnChanged;
}

