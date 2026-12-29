using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.QuickWheel;

/// <summary>
/// Interactive V3.0 Pointer &amp; Gestures Studio hosted inside SettingsWindow:
/// - Quick Wheel (#16) Visual Editor &amp; Live Preview (4/6/8/12 wedges, submenus, app profiles, icons/labels/blur/accent/hold/animation)
/// - Shared Mouse Gestures (#8) Binding Editor &amp; Interactive Gesture Capture Pad (conflict-checked, zero keylogging)
/// - Smart Corners (#3) Per-Monitor Corner Assignments, Dwell/Cooldown &amp; Shared-Seam Guard
/// - Spotlight Cursor (#9) Shake Sensitivity, Radius, Duration, Style &amp; Appearance Controls
/// Fully TR/EN localized, theme-aware, and operates strictly on local config &amp; synthetic preview.
/// </summary>
public sealed class QuickWheelStudioView : UserControl
{
    private readonly QuickWheelService _wheelService;
    private readonly MouseGestureService _gestureService;
    private readonly SmartCornersService? _cornersService;
    private readonly SpotlightCursorService? _spotlightService;
    private readonly MonitorService? _monitorService;

    private readonly QuickWheelCanvasControl _previewCanvas = new();

    // Quick Wheel controls
    private readonly CheckBox _chkEnableWheel = new();
    private readonly CheckBox _chkEnableGestures = new();
    private readonly CheckBox _chkEnableCorners = new();
    private readonly CheckBox _chkEnableSpotlight = new();
    private readonly ComboBox _profileCombo = new();
    private readonly TextBox _newProfileProcessBox = new();
    private readonly Button _btnAddProfile = new();
    private readonly Button _btnDeleteProfile = new();
    private readonly ComboBox _wedgeCountCombo = new();
    private readonly ComboBox _triggerCombo = new();
    private readonly Slider _radiusSlider = new() { Minimum = 96, Maximum = 200, TickFrequency = 8, IsSnapToTickEnabled = true };
    private readonly Slider _opacitySlider = new() { Minimum = 0.65, Maximum = 1.0, TickFrequency = 0.05, IsSnapToTickEnabled = true };
    private readonly Slider _holdSlider = new() { Minimum = 80, Maximum = 500, TickFrequency = 20, IsSnapToTickEnabled = true };
    private readonly Slider _animSlider = new() { Minimum = 0, Maximum = 280, TickFrequency = 20, IsSnapToTickEnabled = true };
    private readonly CheckBox _chkShowIcons = new();
    private readonly CheckBox _chkShowLabels = new();
    private readonly CheckBox _chkEnableBlur = new();
    private readonly TextBox _accentHexBox = new();
    private readonly TextBlock _selectedWedgeHeader = new();
    private readonly Border _submenuNavBar = new();
    private readonly Button _btnSubmenuBack = new();
    private readonly WrapPanel _breadcrumbPanel = new();
    private readonly TextBlock _submenuDepthBadge = new();
    private readonly TextBox _wedgeLabelBox = new();
    private readonly ComboBox _wedgeIconCombo = new();
    private readonly ComboBox _wedgeActionKindCombo = new();
    private readonly TextBox _wedgeTargetBox = new();
    private readonly Button _btnSaveWedge = new();
    private readonly Button _btnEnterSubmenu = new();
    private readonly Button _btnCreateSubmenu = new();
    private readonly Button _btnAddChildWedge = new();
    private readonly Button _btnClearWedge = new();
    private readonly TextBlock _statusText = new();

    // Mouse Gestures section
    private readonly TextBlock _gesturesHeader = new();
    private readonly ComboBox _gestureTriggerCombo = new();
    private readonly Border _gestureCapturePad = new();
    private readonly TextBlock _gesturePadLabel = new();
    private readonly List<GesturePoint> _padStrokePoints = [];
    private bool _padDrawing;
    private readonly TextBox _gesturePatternBox = new();
    private readonly ComboBox _gestureActionKindCombo = new();
    private readonly TextBox _gestureTargetBox = new();
    private readonly TextBox _gestureAppFilterBox = new();
    private readonly Button _btnAddGesture = new();
    private readonly TextBlock _gesturesSummaryText = new();

    // Smart Corners section
    private readonly TextBlock _cornersHeader = new();
    private readonly ComboBox _cornerMonitorCombo = new();
    private readonly ComboBox _cornerSlotCombo = new();
    private readonly ComboBox _cornerActionKindCombo = new();
    private readonly TextBox _cornerTargetBox = new();
    private readonly Button _btnSaveCorner = new();
    private readonly Slider _cornerDwellSlider = new() { Minimum = 120, Maximum = 900, TickFrequency = 20, IsSnapToTickEnabled = true };
    private readonly CheckBox _chkCornerSeamGuard = new();
    private readonly TextBlock _cornersStatusText = new();

    // Spotlight Cursor section
    private readonly TextBlock _spotlightHeader = new();
    private readonly ComboBox _spotlightSensitivityCombo = new();
    private readonly ComboBox _spotlightStyleCombo = new();
    private readonly Slider _spotlightRadiusSlider = new() { Minimum = 40, Maximum = 140, TickFrequency = 4, IsSnapToTickEnabled = true };
    private readonly Slider _spotlightDurationSlider = new() { Minimum = 800, Maximum = 5000, TickFrequency = 200, IsSnapToTickEnabled = true };
    private readonly TextBlock _spotlightStatusText = new();

    private QuickWheelProfile? _activeProfile;
    private readonly List<int> _submenuPathIndices = [];
    private int _selectedWedgeIndex;
    private bool _loading;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public QuickWheelCanvasControl PreviewCanvas => _previewCanvas;
    public int SelectedWedgeIndex => _selectedWedgeIndex;
    public int CurrentSubmenuDepth => _submenuPathIndices.Count;
    public int CurrentLevelWedgeCount => GetCurrentLevelWedgeCount();
    public string CurrentBreadcrumbText { get; private set; } = string.Empty;
    public string StatusText => _statusText.Text;
    public QuickWheelProfile? ActiveProfileSnapshot => _activeProfile?.DeepClone();

    public QuickWheelStudioView(
        QuickWheelService wheelService,
        MouseGestureService gestureService,
        SmartCornersService? cornersService = null,
        SpotlightCursorService? spotlightService = null,
        MonitorService? monitorService = null)
    {
        _wheelService = wheelService;
        _gestureService = gestureService;
        _cornersService = cornersService;
        _spotlightService = spotlightService;
        _monitorService = monitorService;

        BuildLayout();
        LoadFromServices();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public void RefreshFromServices() => LoadFromServices();

    public void SelectWedgeForEdit(int index)
    {
        var wedges = GetCurrentLevelWedges();
        int count = GetCurrentLevelWedgeCount();
        if (_activeProfile is null || wedges is null || index < 0 || index >= count) return;
        _selectedWedgeIndex = index;
        PopulateSelectedWedgeEditor();
        RefreshPreview();
    }

    public IReadOnlyList<QuickWheelWedge> GetCurrentLevelWedgesSnapshot()
    {
        var wedges = GetCurrentLevelWedges();
        if (wedges is null) return [];
        int count = GetCurrentLevelWedgeCount();
        return wedges.Take(count).Select(w => w.DeepClone()).ToList();
    }

    public QuickWheelWedge? GetSelectedWedgeSnapshot()
    {
        var wedges = GetCurrentLevelWedges();
        if (wedges is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= wedges.Count)
            return null;
        return wedges[_selectedWedgeIndex].DeepClone();
    }

    public bool EnterSubmenuAtWedge(int index)
    {
        SelectWedgeForEdit(index);
        return EnterSelectedSubmenu();
    }

    public bool EnterSelectedSubmenu()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var wedges = GetCurrentLevelWedges();
        if (_activeProfile is null || wedges is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= wedges.Count)
            return false;

        if (_submenuPathIndices.Count >= QuickWheelService.MaxSubmenuDepth)
        {
            _statusText.Text = tr
                ? $"Maksimum alt menü derinliğine ({QuickWheelService.MaxSubmenuDepth}) ulaşıldı"
                : $"Maximum submenu depth ({QuickWheelService.MaxSubmenuDepth}) reached";
            return false;
        }

        var selected = wedges[_selectedWedgeIndex];
        if (selected.ActionKind != QuickWheelActionKind.Submenu)
        {
            _statusText.Text = tr
                ? "Seçili dilim bir alt menü değil"
                : "Selected wedge is not a submenu";
            return false;
        }

        if (selected.SubmenuWedges.Count == 0)
        {
            QuickWheelService.EnsureSubmenuWedgeCount(selected, 4);
            if (_wheelService.TrySaveProfile(_activeProfile, out var saved, out string? err) && saved is not null)
            {
                _activeProfile = saved;
            }
            else
            {
                _statusText.Text = tr ? $"Kaydetme hatası: {err}" : $"Save failed: {err}";
                return false;
            }
        }

        _submenuPathIndices.Add(_selectedWedgeIndex);
        _selectedWedgeIndex = 0;
        SyncLevelControlsAndPreview();
        _statusText.Text = tr
            ? $"Alt menü açıldı · Derinlik {_submenuPathIndices.Count}/{QuickWheelService.MaxSubmenuDepth}"
            : $"Entered submenu · Depth {_submenuPathIndices.Count}/{QuickWheelService.MaxSubmenuDepth}";
        return true;
    }

    public bool NavigateSubmenuBack()
    {
        if (_submenuPathIndices.Count == 0) return false;
        int parentIdx = _submenuPathIndices[^1];
        _submenuPathIndices.RemoveAt(_submenuPathIndices.Count - 1);
        int count = GetCurrentLevelWedgeCount();
        _selectedWedgeIndex = count > 0 ? Math.Clamp(parentIdx, 0, count - 1) : 0;
        SyncLevelControlsAndPreview();
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = _submenuPathIndices.Count == 0
            ? (tr ? "Ana çark düzeyine dönüldü" : "Returned to root wheel")
            : (tr ? $"Üst alt menüye dönüldü · Derinlik {_submenuPathIndices.Count}" : $"Returned to parent submenu · Depth {_submenuPathIndices.Count}");
        return true;
    }

    public void NavigateToSubmenuDepth(int targetDepth)
    {
        int clamped = Math.Clamp(targetDepth, 0, _submenuPathIndices.Count);
        if (clamped == _submenuPathIndices.Count) return;
        int nextSelected = _submenuPathIndices[clamped];
        _submenuPathIndices.RemoveRange(clamped, _submenuPathIndices.Count - clamped);
        int count = GetCurrentLevelWedgeCount();
        _selectedWedgeIndex = count > 0 ? Math.Clamp(nextSelected, 0, count - 1) : 0;
        SyncLevelControlsAndPreview();
    }

    public bool CreateNestedSubmenuOnSelectedWedge(
        string label,
        string? iconKey = null,
        int childWedgeCount = 4,
        bool enterImmediately = true)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_activeProfile is null) return false;

        if (_submenuPathIndices.Count >= QuickWheelService.MaxSubmenuDepth)
        {
            _statusText.Text = tr
                ? $"Maksimum alt menü derinliğine ({QuickWheelService.MaxSubmenuDepth}) ulaşıldı"
                : $"Maximum submenu depth ({QuickWheelService.MaxSubmenuDepth}) reached";
            return false;
        }

        if (!QuickWheelGeometry.SupportedWedgeCounts.Contains(childWedgeCount))
        {
            _statusText.Text = tr
                ? $"Geçersiz alt menü dilim sayısı ({childWedgeCount}); 4, 6, 8 veya 12 olmalı"
                : $"Invalid submenu wedge count ({childWedgeCount}); must be 4, 6, 8, or 12";
            return false;
        }

        var wedges = GetCurrentLevelWedges();
        if (wedges is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= wedges.Count)
            return false;

        var draftProfile = _activeProfile.DeepClone();
        var draftWedges = ResolveWedgesForPath(draftProfile, _submenuPathIndices);
        if (draftWedges is null || _selectedWedgeIndex >= draftWedges.Count) return false;

        var candidate = draftWedges[_selectedWedgeIndex];
        string cleanLabel = string.IsNullOrWhiteSpace(label)
            ? (tr ? "Alt Menü ▸" : "Submenu ▸")
            : label.Trim();
        if (tr) candidate.LabelTr = cleanLabel;
        else candidate.LabelEn = cleanLabel;
        if (string.IsNullOrWhiteSpace(candidate.LabelEn)) candidate.LabelEn = candidate.LabelTr;
        if (string.IsNullOrWhiteSpace(candidate.LabelTr)) candidate.LabelTr = candidate.LabelEn;
        if (!string.IsNullOrWhiteSpace(iconKey)) candidate.IconKey = iconKey.Trim();
        candidate.ActionKind = QuickWheelActionKind.Submenu;
        candidate.ActionTarget = string.Empty;
        QuickWheelService.EnsureSubmenuWedgeCount(candidate, childWedgeCount);

        if (!_wheelService.TrySaveProfile(draftProfile, out var saved, out string? err) || saved is null)
        {
            _statusText.Text = tr ? $"Alt menü reddedildi: {err}" : $"Submenu rejected: {err}";
            return false;
        }

        _activeProfile = saved;
        ConfigUpdated?.Invoke();

        if (enterImmediately)
        {
            return EnterSelectedSubmenu();
        }

        SyncLevelControlsAndPreview();
        _statusText.Text = tr ? "Alt menü oluşturuldu" : "Nested submenu created";
        NotificationRequested?.Invoke(_statusText.Text);
        return true;
    }

    public bool SetCurrentLevelWedgeCount(int wedgeCount)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_activeProfile is null) return false;

        if (!QuickWheelGeometry.SupportedWedgeCounts.Contains(wedgeCount))
        {
            _statusText.Text = tr
                ? $"Desteklenmeyen dilim sayısı ({wedgeCount}); yalnızca 4, 6, 8 veya 12"
                : $"Unsupported wedge count ({wedgeCount}); must be 4, 6, 8, or 12";
            return false;
        }

        var draft = _activeProfile.DeepClone();
        if (_submenuPathIndices.Count == 0)
        {
            draft.WedgeCount = wedgeCount;
            while (draft.Wedges.Count < wedgeCount)
                draft.Wedges.Add(QuickWheelService.CreateEmptyWedge(draft.Wedges.Count + 1));
            if (draft.Wedges.Count > wedgeCount)
                draft.Wedges.RemoveRange(wedgeCount, draft.Wedges.Count - wedgeCount);
        }
        else
        {
            var parent = ResolveParentWedgeForPath(draft, _submenuPathIndices);
            if (parent is null) return false;
            QuickWheelService.EnsureSubmenuWedgeCount(parent, wedgeCount);
        }

        if (!_wheelService.TrySaveProfile(draft, out var saved, out string? err) || saved is null)
        {
            _statusText.Text = tr ? $"Dilim sayısı güncellenemedi: {err}" : $"Failed to update wedge count: {err}";
            return false;
        }

        _activeProfile = saved;
        int newCount = GetCurrentLevelWedgeCount();
        _selectedWedgeIndex = Math.Clamp(_selectedWedgeIndex, 0, Math.Max(0, newCount - 1));
        SyncLevelControlsAndPreview();
        _statusText.Text = tr
            ? $"Düzey dilim sayısı güncellendi: {wedgeCount}"
            : $"Level wedge count updated: {wedgeCount}";
        ConfigUpdated?.Invoke();
        return true;
    }

    public int SelectOrExpandEmptyChildSlot()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var wedges = GetCurrentLevelWedges();
        if (_activeProfile is null || wedges is null) return -1;

        int currentCount = GetCurrentLevelWedgeCount();
        int emptyIdx = -1;
        for (int i = 0; i < Math.Min(currentCount, wedges.Count); i++)
        {
            if (wedges[i].ActionKind == QuickWheelActionKind.None)
            {
                emptyIdx = i;
                break;
            }
        }

        if (emptyIdx < 0)
        {
            int nextCount = currentCount switch
            {
                4 => 6,
                6 => 8,
                8 => 12,
                _ => -1
            };
            if (nextCount < 0)
            {
                _statusText.Text = tr
                    ? "Bu düzey maksimum 12 dilime ulaştı"
                    : "This level has reached the maximum of 12 wedges";
                return -1;
            }
            if (!SetCurrentLevelWedgeCount(nextCount))
                return -1;
            emptyIdx = currentCount;
        }

        SelectWedgeForEdit(emptyIdx);
        _statusText.Text = tr
            ? $"Dilim #{emptyIdx + 1} düzenlemeye hazır"
            : $"Slot #{emptyIdx + 1} ready to configure";
        return emptyIdx;
    }

    public bool ClearSelectedWedge()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_activeProfile is null) return false;

        var draft = _activeProfile.DeepClone();
        var wedges = ResolveWedgesForPath(draft, _submenuPathIndices);
        if (wedges is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= wedges.Count)
            return false;

        wedges[_selectedWedgeIndex] = QuickWheelService.CreateEmptyWedge(_selectedWedgeIndex + 1);
        if (!_wheelService.TrySaveProfile(draft, out var saved, out string? err) || saved is null)
        {
            _statusText.Text = tr ? $"Silme başarısız: {err}" : $"Delete failed: {err}";
            return false;
        }

        _activeProfile = saved;
        SyncLevelControlsAndPreview();
        _statusText.Text = _submenuPathIndices.Count > 0
            ? (tr ? "Alt menü dilimi silindi" : "Child wedge deleted")
            : (tr ? "Dilim temizlendi" : "Wedge cleared");
        ConfigUpdated?.Invoke();
        NotificationRequested?.Invoke(_statusText.Text);
        return true;
    }

    public bool ApplyWedgeEdits(string label, QuickWheelActionKind kind, string target, string? iconKey = null)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_activeProfile is null) return false;

        var draftProfile = _activeProfile.DeepClone();
        var wedges = ResolveWedgesForPath(draftProfile, _submenuPathIndices);
        if (wedges is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= wedges.Count)
            return false;

        if (kind == QuickWheelActionKind.Submenu && _submenuPathIndices.Count >= QuickWheelService.MaxSubmenuDepth)
        {
            _statusText.Text = tr
                ? $"Güvenlik reddi: Maksimum alt menü derinliği ({QuickWheelService.MaxSubmenuDepth})"
                : $"Safety rejected: Maximum submenu depth ({QuickWheelService.MaxSubmenuDepth})";
            return false;
        }

        var candidate = wedges[_selectedWedgeIndex].DeepClone();
        if (tr) candidate.LabelTr = label.Trim();
        else candidate.LabelEn = label.Trim();
        if (string.IsNullOrWhiteSpace(candidate.LabelEn)) candidate.LabelEn = candidate.LabelTr;
        if (string.IsNullOrWhiteSpace(candidate.LabelTr)) candidate.LabelTr = candidate.LabelEn;

        if (!string.IsNullOrWhiteSpace(iconKey))
            candidate.IconKey = iconKey.Trim();

        candidate.ActionKind = kind;
        candidate.ActionTarget = kind == QuickWheelActionKind.Submenu ? string.Empty : target.Trim();
        if (kind == QuickWheelActionKind.Submenu && candidate.SubmenuWedges.Count == 0)
            QuickWheelService.EnsureSubmenuWedgeCount(candidate, 4);
        else if (kind != QuickWheelActionKind.Submenu)
            candidate.SubmenuWedges.Clear();

        var safety = QuickWheelActionSafetyValidator.Validate(candidate);
        if (!safety.IsAllowed)
        {
            _statusText.Text = tr
                ? $"Güvenlik reddi: {safety.RejectionReason}"
                : $"Safety rejected: {safety.RejectionReason}";
            return false;
        }

        wedges[_selectedWedgeIndex] = candidate;
        if (!_wheelService.TrySaveProfile(draftProfile, out var saved, out string? err) || saved is null)
        {
            _statusText.Text = tr
                ? $"Güvenlik reddi: {err}"
                : $"Safety rejected: {err}";
            return false;
        }

        _activeProfile = saved;
        SyncLevelControlsAndPreview();
        _statusText.Text = _submenuPathIndices.Count > 0
            ? (tr ? "Alt menü dilimi güncellendi" : "Child wedge updated")
            : (tr ? "Dilim güncellendi" : "Wedge updated");
        ConfigUpdated?.Invoke();
        NotificationRequested?.Invoke(_statusText.Text);
        return true;
    }

    private List<QuickWheelWedge>? GetCurrentLevelWedges() =>
        _activeProfile is null ? null : ResolveWedgesForPath(_activeProfile, _submenuPathIndices);

    private QuickWheelWedge? GetCurrentParentWedge() =>
        _activeProfile is null ? null : ResolveParentWedgeForPath(_activeProfile, _submenuPathIndices);

    private int GetCurrentLevelWedgeCount()
    {
        if (_activeProfile is null) return 8;
        if (_submenuPathIndices.Count == 0) return QuickWheelGeometry.NormalizeWedgeCount(_activeProfile.WedgeCount);
        var wedges = GetCurrentLevelWedges();
        return wedges is { Count: > 0 } ? QuickWheelGeometry.NormalizeWedgeCount(wedges.Count) : 4;
    }

    private static QuickWheelWedge? ResolveParentWedgeForPath(QuickWheelProfile profile, IReadOnlyList<int> path)
    {
        if (path.Count == 0) return null;
        var wedges = profile.Wedges;
        QuickWheelWedge? current = null;
        for (int i = 0; i < path.Count; i++)
        {
            int idx = path[i];
            if (idx < 0 || idx >= wedges.Count) return null;
            current = wedges[idx];
            if (i < path.Count - 1)
                wedges = current.SubmenuWedges;
        }
        return current;
    }

    private static List<QuickWheelWedge>? ResolveWedgesForPath(QuickWheelProfile profile, IReadOnlyList<int> path)
    {
        if (path.Count == 0) return profile.Wedges;
        var parent = ResolveParentWedgeForPath(profile, path);
        return parent?.SubmenuWedges;
    }

    private void SyncLevelControlsAndPreview()
    {
        bool prevLoading = _loading;
        _loading = true;
        try
        {
            _wedgeCountCombo.SelectedItem = GetCurrentLevelWedgeCount();
            RebuildBreadcrumbBar();
            PopulateSelectedWedgeEditor();
            RefreshPreview();
        }
        finally
        {
            _loading = prevLoading;
        }
    }

    private void RebuildBreadcrumbBar()
    {
        _breadcrumbPanel.Children.Clear();
        bool tr = LocalizationService.Instance.IsTurkish;
        int depth = _submenuPathIndices.Count;

        _btnSubmenuBack.IsEnabled = depth > 0;
        _submenuDepthBadge.Text = depth > 0
            ? (tr ? $"Alt Menü {depth}/{QuickWheelService.MaxSubmenuDepth}" : $"Submenu {depth}/{QuickWheelService.MaxSubmenuDepth}")
            : (tr ? "Ana Çark (0/3)" : "Root Wheel (0/3)");

        var segments = new List<string>();
        string rootName = _activeProfile?.Name ?? (tr ? "Ana Çark" : "Root");
        segments.Add(rootName);

        var rootBtn = CreateBreadcrumbButton(rootName, targetDepth: 0, isCurrent: depth == 0);
        _breadcrumbPanel.Children.Add(rootBtn);

        if (_activeProfile is not null && depth > 0)
        {
            var wedges = _activeProfile.Wedges;
            for (int level = 0; level < depth; level++)
            {
                int idx = _submenuPathIndices[level];
                if (idx < 0 || idx >= wedges.Count) break;
                var w = wedges[idx];
                string segTitle = w.GetDisplayLabel(tr);
                if (string.IsNullOrWhiteSpace(segTitle))
                    segTitle = tr ? $"Alt Menü {idx + 1}" : $"Submenu {idx + 1}";
                segments.Add(segTitle);

                var sep = new TextBlock
                {
                    Text = " › ",
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 11
                };
                sep.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
                _breadcrumbPanel.Children.Add(sep);

                int targetDepth = level + 1;
                _breadcrumbPanel.Children.Add(CreateBreadcrumbButton(segTitle, targetDepth, isCurrent: targetDepth == depth));
                wedges = w.SubmenuWedges;
            }
        }

        CurrentBreadcrumbText = string.Join(" › ", segments);
        AutomationProperties.SetName(_submenuNavBar, CurrentBreadcrumbText);
    }

    private Button CreateBreadcrumbButton(string label, int targetDepth, bool isCurrent)
    {
        var btn = new Button
        {
            Content = label,
            Padding = new Thickness(6, 2, 6, 2),
            FontSize = 11,
            FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
            IsEnabled = !isCurrent,
            Margin = new Thickness(0, 0, 2, 0)
        };
        AutomationProperties.SetName(btn, label);
        btn.Click += (_, _) => NavigateToSubmenuDepth(targetDepth);
        return btn;
    }

    public bool AddAppProfile(string processName, int wedgeCount = 6)
    {
        string proc = (processName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(proc)) return false;

        var profile = new QuickWheelProfile
        {
            Name = proc,
            MatchProcessName = proc,
            WedgeCount = QuickWheelGeometry.NormalizeWedgeCount(wedgeCount),
            Wedges = QuickWheelService.CreateDefaultGlobalProfile().Wedges.Take(QuickWheelGeometry.NormalizeWedgeCount(wedgeCount)).ToList()
        };
        var saved = _wheelService.SaveProfile(profile);
        LoadFromServices();
        var match = (_profileCombo.ItemsSource as IEnumerable<QuickWheelProfile>)?.FirstOrDefault(p => p.Id == saved.Id);
        if (match is not null) _profileCombo.SelectedItem = match;
        ConfigUpdated?.Invoke();
        return true;
    }

    public bool SelectProfileById(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return false;
        var match = (_profileCombo.ItemsSource as IEnumerable<QuickWheelProfile>)?.FirstOrDefault(p =>
            p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (match is null) return false;
        _profileCombo.SelectedItem = match;
        return true;
    }

    public (bool Saved, string? ConflictId) ApplyGestureBinding(string pattern, string actionKind, string target, string? appFilter = null)
    {
        var binding = new MouseGestureBinding
        {
            Name = $"{pattern.Trim().ToUpperInvariant()} → {target.Trim()}",
            Pattern = pattern,
            ActionKind = actionKind,
            ActionTarget = target.Trim(),
            AppProcessFilter = (appFilter ?? string.Empty).Trim(),
            Enabled = true
        };
        var res = _gestureService.AddOrUpdateBinding(binding);
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = res.Saved
            ? (tr ? $"Hareket eklendi: {binding.Pattern}" : $"Gesture saved: {binding.Pattern}")
            : (tr ? $"Hareket reddedildi ({res.ConflictBindingId ?? "geçersiz"})" : $"Gesture rejected ({res.ConflictBindingId ?? "invalid"})");
        UpdateGesturesSummary();
        if (res.Saved) ConfigUpdated?.Invoke();
        return res;
    }

    public (bool Saved, string? Reason) ApplyCornerBinding(string? monitorDevice, ScreenCorner corner, QuickWheelActionKind kind, string target)
    {
        if (_cornersService is null) return (false, "ServiceUnavailable");
        var res = _cornersService.SetCornerBinding(monitorDevice, corner, kind, target, enabled: kind != QuickWheelActionKind.None);
        bool tr = LocalizationService.Instance.IsTurkish;
        _cornersStatusText.Text = res.Saved
            ? (tr ? $"Köşe güncellendi: {corner}" : $"Corner updated: {corner}")
            : (tr ? $"Güvenlik reddi: {res.RejectionReason}" : $"Safety rejected: {res.RejectionReason}");
        if (res.Saved) ConfigUpdated?.Invoke();
        return res;
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };

        // Top opt-in switches row (strictly OFF by default)
        var switchesRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var chk in new[] { _chkEnableWheel, _chkEnableGestures, _chkEnableCorners, _chkEnableSpotlight })
        {
            chk.Margin = new Thickness(0, 0, 16, 4);
            chk.Checked += (_, _) => OnToggleChanged();
            chk.Unchecked += (_, _) => OnToggleChanged();
            switchesRow.Children.Add(chk);
        }
        if (_cornersService is null) _chkEnableCorners.Visibility = Visibility.Collapsed;
        if (_spotlightService is null) _chkEnableSpotlight.Visibility = Visibility.Collapsed;
        root.Children.Add(switchesRow);

        // Two-column Quick Wheel Visual Editor + Live Interactive Preview
        var mainGrid = new Grid();
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var previewBorder = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top
        };
        previewBorder.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        previewBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
        previewBorder.Child = _previewCanvas;
        Grid.SetColumn(previewBorder, 0);
        mainGrid.Children.Add(previewBorder);

        _previewCanvas.WedgeClicked += SelectWedgeForEdit;
        _previewCanvas.CenterClicked += () =>
        {
            if (CurrentSubmenuDepth > 0) NavigateSubmenuBack();
        };

        // Right editor panel
        var editor = new StackPanel();
        Grid.SetColumn(editor, 2);

        // Profile selector + App profile creation/delete
        var profileRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _profileCombo.SelectionChanged += (_, _) => OnProfileSelectionChanged();
        Grid.SetColumn(_profileCombo, 0);
        profileRow.Children.Add(_profileCombo);

        _newProfileProcessBox.ToolTip = "App process (e.g. Code, chrome)";
        Grid.SetColumn(_newProfileProcessBox, 2);
        profileRow.Children.Add(_newProfileProcessBox);

        _btnAddProfile.Padding = new Thickness(8, 3, 8, 3);
        _btnAddProfile.Click += (_, _) =>
        {
            if (AddAppProfile(_newProfileProcessBox.Text))
                _newProfileProcessBox.Text = string.Empty;
        };
        Grid.SetColumn(_btnAddProfile, 4);
        profileRow.Children.Add(_btnAddProfile);

        _btnDeleteProfile.Padding = new Thickness(8, 3, 8, 3);
        _btnDeleteProfile.Click += (_, _) =>
        {
            if (_activeProfile is not null && _wheelService.DeleteProfile(_activeProfile.Id))
            {
                LoadFromServices();
                ConfigUpdated?.Invoke();
            }
        };
        Grid.SetColumn(_btnDeleteProfile, 6);
        profileRow.Children.Add(_btnDeleteProfile);
        editor.Children.Add(profileRow);

        // Wedge count + Activation trigger
        var rowCounts = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        rowCounts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowCounts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        rowCounts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });

        _wedgeCountCombo.ItemsSource = QuickWheelGeometry.SupportedWedgeCounts;
        _wedgeCountCombo.SelectionChanged += (_, _) => OnWedgeCountChanged();
        Grid.SetColumn(_wedgeCountCombo, 0);
        rowCounts.Children.Add(_wedgeCountCombo);

        _triggerCombo.ItemsSource = Enum.GetValues<GestureActivationTrigger>();
        _triggerCombo.SelectionChanged += (_, _) => OnAppearanceOrTriggerChanged();
        Grid.SetColumn(_triggerCombo, 2);
        rowCounts.Children.Add(_triggerCombo);
        editor.Children.Add(rowCounts);

        // Visual toggles: Icons / Labels / Blur + Accent Hex
        var visualFlags = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var cb in new[] { _chkShowIcons, _chkShowLabels, _chkEnableBlur })
        {
            cb.Margin = new Thickness(0, 0, 12, 4);
            cb.Checked += (_, _) => OnAppearanceOrTriggerChanged();
            cb.Unchecked += (_, _) => OnAppearanceOrTriggerChanged();
            visualFlags.Children.Add(cb);
        }
        _accentHexBox.Width = 86;
        _accentHexBox.ToolTip = "#RRGGBB";
        _accentHexBox.LostFocus += (_, _) => OnAppearanceOrTriggerChanged();
        visualFlags.Children.Add(_accentHexBox);
        editor.Children.Add(visualFlags);

        _radiusSlider.Margin = new Thickness(0, 0, 0, 4);
        _radiusSlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        editor.Children.Add(_radiusSlider);

        _opacitySlider.Margin = new Thickness(0, 0, 0, 4);
        _opacitySlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        editor.Children.Add(_opacitySlider);

        var timingRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _holdSlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        _animSlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        Grid.SetColumn(_holdSlider, 0);
        Grid.SetColumn(_animSlider, 2);
        timingRow.Children.Add(_holdSlider);
        timingRow.Children.Add(_animSlider);
        editor.Children.Add(timingRow);

        // Submenu breadcrumb & back navigation bar
        _submenuNavBar.CornerRadius = new CornerRadius(8);
        _submenuNavBar.Padding = new Thickness(8, 5, 8, 5);
        _submenuNavBar.Margin = new Thickness(0, 0, 0, 8);
        _submenuNavBar.BorderThickness = new Thickness(1);
        _submenuNavBar.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        _submenuNavBar.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");

        var navGrid = new Grid();
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _btnSubmenuBack.Padding = new Thickness(8, 3, 8, 3);
        _btnSubmenuBack.Click += (_, _) => NavigateSubmenuBack();
        Grid.SetColumn(_btnSubmenuBack, 0);
        navGrid.Children.Add(_btnSubmenuBack);

        _breadcrumbPanel.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_breadcrumbPanel, 2);
        navGrid.Children.Add(_breadcrumbPanel);

        _submenuDepthBadge.FontSize = 10.5;
        _submenuDepthBadge.VerticalAlignment = VerticalAlignment.Center;
        _submenuDepthBadge.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        Grid.SetColumn(_submenuDepthBadge, 4);
        navGrid.Children.Add(_submenuDepthBadge);

        _submenuNavBar.Child = navGrid;
        editor.Children.Add(_submenuNavBar);

        _selectedWedgeHeader.FontWeight = FontWeights.SemiBold;
        _selectedWedgeHeader.FontSize = 12;
        _selectedWedgeHeader.Margin = new Thickness(0, 0, 0, 6);
        _selectedWedgeHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        editor.Children.Add(_selectedWedgeHeader);

        var labelIconRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        labelIconRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        labelIconRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        labelIconRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Grid.SetColumn(_wedgeLabelBox, 0);
        labelIconRow.Children.Add(_wedgeLabelBox);

        _wedgeIconCombo.ItemsSource = QuickWheelService.SupportedIconKeys;
        Grid.SetColumn(_wedgeIconCombo, 2);
        labelIconRow.Children.Add(_wedgeIconCombo);
        editor.Children.Add(labelIconRow);

        _wedgeActionKindCombo.ItemsSource = Enum.GetValues<QuickWheelActionKind>();
        _wedgeActionKindCombo.Margin = new Thickness(0, 0, 0, 6);
        _wedgeActionKindCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading) UpdateWedgeActionTargetAvailability();
        };
        editor.Children.Add(_wedgeActionKindCombo);

        _wedgeTargetBox.Margin = new Thickness(0, 0, 0, 8);
        editor.Children.Add(_wedgeTargetBox);

        var wedgeButtonsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _btnSaveWedge.Padding = new Thickness(12, 5, 12, 5);
        _btnSaveWedge.Margin = new Thickness(0, 0, 6, 4);
        _btnSaveWedge.Click += (_, _) =>
        {
            var kind = _wedgeActionKindCombo.SelectedItem is QuickWheelActionKind k ? k : QuickWheelActionKind.None;
            string? iconKey = _wedgeIconCombo.SelectedItem as string;
            ApplyWedgeEdits(_wedgeLabelBox.Text, kind, _wedgeTargetBox.Text, iconKey);
        };
        wedgeButtonsRow.Children.Add(_btnSaveWedge);

        _btnEnterSubmenu.Padding = new Thickness(10, 5, 10, 5);
        _btnEnterSubmenu.Margin = new Thickness(0, 0, 6, 4);
        _btnEnterSubmenu.Click += (_, _) => EnterSelectedSubmenu();
        wedgeButtonsRow.Children.Add(_btnEnterSubmenu);

        _btnCreateSubmenu.Padding = new Thickness(10, 5, 10, 5);
        _btnCreateSubmenu.Margin = new Thickness(0, 0, 6, 4);
        _btnCreateSubmenu.Click += (_, _) =>
        {
            string? iconKey = _wedgeIconCombo.SelectedItem as string;
            CreateNestedSubmenuOnSelectedWedge(_wedgeLabelBox.Text, iconKey, childWedgeCount: 4, enterImmediately: true);
        };
        wedgeButtonsRow.Children.Add(_btnCreateSubmenu);

        _btnAddChildWedge.Padding = new Thickness(10, 5, 10, 5);
        _btnAddChildWedge.Margin = new Thickness(0, 0, 6, 4);
        _btnAddChildWedge.Click += (_, _) => SelectOrExpandEmptyChildSlot();
        wedgeButtonsRow.Children.Add(_btnAddChildWedge);

        _btnClearWedge.Padding = new Thickness(10, 5, 10, 5);
        _btnClearWedge.Margin = new Thickness(0, 0, 0, 4);
        _btnClearWedge.Click += (_, _) => ClearSelectedWedge();
        wedgeButtonsRow.Children.Add(_btnClearWedge);

        editor.Children.Add(wedgeButtonsRow);

        _statusText.FontSize = 11;
        _statusText.Margin = new Thickness(0, 6, 0, 4);
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        editor.Children.Add(_statusText);

        mainGrid.Children.Add(editor);
        root.Children.Add(mainGrid);

        // ==================== Shared Mouse Gestures (#8) Section ====================
        var gestureCard = CreateSectionCard();
        var gestureStack = new StackPanel();
        _gesturesHeader.FontWeight = FontWeights.SemiBold;
        _gesturesHeader.FontSize = 12;
        _gesturesHeader.Margin = new Thickness(0, 0, 0, 6);
        _gesturesHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        gestureStack.Children.Add(_gesturesHeader);

        var gestureRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        gestureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        gestureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        gestureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Interactive local gesture capture pad (purely inside Settings UI, zero OS hook!)
        _gestureCapturePad.Height = 64;
        _gestureCapturePad.CornerRadius = new CornerRadius(10);
        _gestureCapturePad.BorderThickness = new Thickness(1);
        _gestureCapturePad.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        _gestureCapturePad.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
        _gesturePadLabel.FontSize = 10;
        _gesturePadLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _gesturePadLabel.VerticalAlignment = VerticalAlignment.Center;
        _gesturePadLabel.TextAlignment = TextAlignment.Center;
        _gesturePadLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        _gestureCapturePad.Child = _gesturePadLabel;
        _gestureCapturePad.MouseLeftButtonDown += OnGesturePadDown;
        _gestureCapturePad.MouseMove += OnGesturePadMove;
        _gestureCapturePad.MouseLeftButtonUp += OnGesturePadUp;
        Grid.SetColumn(_gestureCapturePad, 0);
        gestureRow.Children.Add(_gestureCapturePad);

        var gestureFields = new StackPanel();
        var gfTop = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.7, GridUnitType.Star) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _gestureTriggerCombo.ItemsSource = Enum.GetValues<GestureActivationTrigger>();
        _gestureTriggerCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading && _gestureTriggerCombo.SelectedItem is GestureActivationTrigger gt)
            {
                _gestureService.Configure(_gestureService.IsEnabled, trigger: gt);
                ConfigUpdated?.Invoke();
            }
        };
        Grid.SetColumn(_gestureTriggerCombo, 0);
        gfTop.Children.Add(_gestureTriggerCombo);

        _gesturePatternBox.Text = "D-R";
        Grid.SetColumn(_gesturePatternBox, 2);
        gfTop.Children.Add(_gesturePatternBox);

        _gestureActionKindCombo.ItemsSource = new[] { "Ik4rusAction", "MediaControl", "SwitchDesktopSpace", "RestoreLayoutSlot", "OpenQuickWheel", "SafeHotkey" };
        _gestureActionKindCombo.SelectedIndex = 0;
        Grid.SetColumn(_gestureActionKindCombo, 4);
        gfTop.Children.Add(_gestureActionKindCombo);
        gestureFields.Children.Add(gfTop);

        var gfBottom = new Grid();
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _gestureTargetBox.Text = "control-center";
        Grid.SetColumn(_gestureTargetBox, 0);
        gfBottom.Children.Add(_gestureTargetBox);

        _gestureAppFilterBox.ToolTip = "Optional process filter";
        Grid.SetColumn(_gestureAppFilterBox, 2);
        gfBottom.Children.Add(_gestureAppFilterBox);

        _btnAddGesture.Padding = new Thickness(10, 4, 10, 4);
        _btnAddGesture.Click += (_, _) =>
        {
            string kind = _gestureActionKindCombo.SelectedItem as string ?? "Ik4rusAction";
            ApplyGestureBinding(_gesturePatternBox.Text, kind, _gestureTargetBox.Text, _gestureAppFilterBox.Text);
        };
        Grid.SetColumn(_btnAddGesture, 4);
        gfBottom.Children.Add(_btnAddGesture);
        gestureFields.Children.Add(gfBottom);

        Grid.SetColumn(gestureFields, 2);
        gestureRow.Children.Add(gestureFields);
        gestureStack.Children.Add(gestureRow);

        _gesturesSummaryText.FontSize = 10.5;
        _gesturesSummaryText.TextWrapping = TextWrapping.Wrap;
        _gesturesSummaryText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        gestureStack.Children.Add(_gesturesSummaryText);

        gestureCard.Child = gestureStack;
        root.Children.Add(gestureCard);

        // ==================== Smart Corners (#3) Section ====================
        if (_cornersService is not null)
        {
            var cornersCard = CreateSectionCard();
            var cStack = new StackPanel();
            _cornersHeader.FontWeight = FontWeights.SemiBold;
            _cornersHeader.FontSize = 12;
            _cornersHeader.Margin = new Thickness(0, 0, 0, 6);
            _cornersHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            cStack.Children.Add(_cornersHeader);

            var cRow1 = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _cornerMonitorCombo.SelectionChanged += (_, _) => PopulateCornerEditorFromSelection();
            Grid.SetColumn(_cornerMonitorCombo, 0);
            cRow1.Children.Add(_cornerMonitorCombo);

            _cornerSlotCombo.ItemsSource = Enum.GetValues<ScreenCorner>();
            _cornerSlotCombo.SelectedIndex = 0;
            _cornerSlotCombo.SelectionChanged += (_, _) => PopulateCornerEditorFromSelection();
            Grid.SetColumn(_cornerSlotCombo, 2);
            cRow1.Children.Add(_cornerSlotCombo);

            _cornerActionKindCombo.ItemsSource = new[]
            {
                QuickWheelActionKind.None,
                QuickWheelActionKind.Ik4rusAction,
                QuickWheelActionKind.MediaControl,
                QuickWheelActionKind.SwitchDesktopSpace,
                QuickWheelActionKind.RestoreLayoutSlot,
                QuickWheelActionKind.OpenUrl,
                QuickWheelActionKind.SafeHotkey
            };
            _cornerActionKindCombo.SelectedItem = QuickWheelActionKind.Ik4rusAction;
            Grid.SetColumn(_cornerActionKindCombo, 4);
            cRow1.Children.Add(_cornerActionKindCombo);

            Grid.SetColumn(_cornerTargetBox, 6);
            cRow1.Children.Add(_cornerTargetBox);

            _btnSaveCorner.Padding = new Thickness(10, 4, 10, 4);
            _btnSaveCorner.Click += (_, _) =>
            {
                string? monDev = (_cornerMonitorCombo.SelectedItem as string);
                if (monDev == "(Global)") monDev = string.Empty;
                var corner = _cornerSlotCombo.SelectedItem is ScreenCorner sc ? sc : ScreenCorner.TopLeft;
                var kind = _cornerActionKindCombo.SelectedItem is QuickWheelActionKind k ? k : QuickWheelActionKind.None;
                ApplyCornerBinding(monDev, corner, kind, _cornerTargetBox.Text);
            };
            Grid.SetColumn(_btnSaveCorner, 8);
            cRow1.Children.Add(_btnSaveCorner);
            cStack.Children.Add(cRow1);

            var cRow2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            _cornerDwellSlider.Width = 170;
            _cornerDwellSlider.Margin = new Thickness(0, 0, 14, 0);
            _cornerDwellSlider.ValueChanged += (_, _) => OnCornersConfigChanged();
            _chkCornerSeamGuard.Checked += (_, _) => OnCornersConfigChanged();
            _chkCornerSeamGuard.Unchecked += (_, _) => OnCornersConfigChanged();
            cRow2.Children.Add(_cornerDwellSlider);
            cRow2.Children.Add(_chkCornerSeamGuard);
            cStack.Children.Add(cRow2);

            _cornersStatusText.FontSize = 10.5;
            _cornersStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            cStack.Children.Add(_cornersStatusText);

            cornersCard.Child = cStack;
            root.Children.Add(cornersCard);
        }

        // ==================== Spotlight Cursor (#9) Section ====================
        if (_spotlightService is not null)
        {
            var spotCard = CreateSectionCard();
            var sStack = new StackPanel();
            _spotlightHeader.FontWeight = FontWeights.SemiBold;
            _spotlightHeader.FontSize = 12;
            _spotlightHeader.Margin = new Thickness(0, 0, 0, 6);
            _spotlightHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            sStack.Children.Add(_spotlightHeader);

            var sRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _spotlightSensitivityCombo.ItemsSource = Enum.GetValues<ShakeSensitivity>();
            _spotlightSensitivityCombo.SelectionChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightSensitivityCombo, 0);
            sRow.Children.Add(_spotlightSensitivityCombo);

            _spotlightStyleCombo.ItemsSource = Enum.GetValues<SpotlightCursorStyle>();
            _spotlightStyleCombo.SelectionChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightStyleCombo, 2);
            sRow.Children.Add(_spotlightStyleCombo);

            _spotlightRadiusSlider.ValueChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightRadiusSlider, 4);
            sRow.Children.Add(_spotlightRadiusSlider);

            _spotlightDurationSlider.ValueChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightDurationSlider, 6);
            sRow.Children.Add(_spotlightDurationSlider);
            sStack.Children.Add(sRow);

            _spotlightStatusText.FontSize = 10.5;
            _spotlightStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            sStack.Children.Add(_spotlightStatusText);

            spotCard.Child = sStack;
            root.Children.Add(spotCard);
        }

        Content = root;
    }

    private static Border CreateSectionCard()
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 10, 0, 0),
            BorderThickness = new Thickness(1)
        };
        b.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
        return b;
    }

    private void OnGesturePadDown(object sender, MouseButtonEventArgs e)
    {
        _padDrawing = true;
        _padStrokePoints.Clear();
        var pt = e.GetPosition(_gestureCapturePad);
        _padStrokePoints.Add(new GesturePoint(pt.X, pt.Y, Environment.TickCount64));
        _gestureCapturePad.CaptureMouse();
    }

    private void OnGesturePadMove(object sender, MouseEventArgs e)
    {
        if (!_padDrawing) return;
        var pt = e.GetPosition(_gestureCapturePad);
        _padStrokePoints.Add(new GesturePoint(pt.X, pt.Y, Environment.TickCount64));
    }

    private void OnGesturePadUp(object sender, MouseButtonEventArgs e)
    {
        if (!_padDrawing) return;
        _padDrawing = false;
        _gestureCapturePad.ReleaseMouseCapture();
        var rec = MouseGestureRecognizer.Recognize(_padStrokePoints, dpiScale: 1.0, minSegmentDistanceDip: 18.0);
        if (!rec.WasCancelledInDeadzone && !string.IsNullOrEmpty(rec.Pattern))
        {
            _gesturePatternBox.Text = rec.Pattern;
            _gesturePadLabel.Text = rec.Pattern;
        }
    }

    private void LoadFromServices()
    {
        _loading = true;
        try
        {
            ApplyLocalization();
            _chkEnableWheel.IsChecked = _wheelService.IsEnabled;
            _chkEnableGestures.IsChecked = _gestureService.IsEnabled;
            if (_cornersService is not null) _chkEnableCorners.IsChecked = _cornersService.IsEnabled;
            if (_spotlightService is not null) _chkEnableSpotlight.IsChecked = _spotlightService.IsEnabled;

            var cfg = _wheelService.GetConfig();
            _triggerCombo.SelectedItem = cfg.ActivationTrigger;
            _radiusSlider.Value = Math.Clamp(cfg.OuterRadiusDip, 96, 200);
            _opacitySlider.Value = Math.Clamp(cfg.Opacity, 0.65, 1.0);
            _holdSlider.Value = Math.Clamp(cfg.HoldThresholdMs, 80, 500);
            _animSlider.Value = Math.Clamp(cfg.AnimationDurationMs, 0, 280);
            _chkShowIcons.IsChecked = cfg.ShowIcons;
            _chkShowLabels.IsChecked = cfg.ShowLabels;
            _chkEnableBlur.IsChecked = cfg.EnableBlur;
            _accentHexBox.Text = cfg.AccentHex ?? string.Empty;

            var profiles = _wheelService.GetProfiles();
            _profileCombo.DisplayMemberPath = nameof(QuickWheelProfile.Name);
            _profileCombo.ItemsSource = profiles;
            string? prevProfileId = _activeProfile?.Id;
            _activeProfile = profiles.FirstOrDefault(p => p.Id.Equals(prevProfileId, StringComparison.OrdinalIgnoreCase))
                             ?? profiles.FirstOrDefault();
            _profileCombo.SelectedItem = _activeProfile;

            // Validate submenu path against reloaded profile
            if (_activeProfile is null || ResolveWedgesForPath(_activeProfile, _submenuPathIndices) is null)
                _submenuPathIndices.Clear();

            if (_activeProfile is not null)
            {
                int levelCount = GetCurrentLevelWedgeCount();
                _wedgeCountCombo.SelectedItem = levelCount;
                _selectedWedgeIndex = Math.Clamp(_selectedWedgeIndex, 0, Math.Max(0, levelCount - 1));
                RebuildBreadcrumbBar();
                PopulateSelectedWedgeEditor();
            }

            _gestureTriggerCombo.SelectedItem = _gestureService.ActivationTrigger;

            if (_cornersService is not null)
            {
                var monItems = new List<string> { "(Global)" };
                if (_monitorService is not null)
                {
                    foreach (var m in _monitorService.GetMonitors())
                        monItems.Add(m.DeviceName);
                }
                _cornerMonitorCombo.ItemsSource = monItems;
                _cornerMonitorCombo.SelectedIndex = 0;

                var cCfg = _cornersService.GetConfig();
                _cornerDwellSlider.Value = Math.Clamp(cCfg.DwellMs, 120, 900);
                _chkCornerSeamGuard.IsChecked = cCfg.GuardSharedMonitorSeams;
                PopulateCornerEditorFromSelection();
            }

            if (_spotlightService is not null)
            {
                var sCfg = _spotlightService.GetConfig();
                _spotlightSensitivityCombo.SelectedItem = sCfg.Sensitivity;
                _spotlightStyleCombo.SelectedItem = sCfg.Style;
                _spotlightRadiusSlider.Value = Math.Clamp(sCfg.RadiusDip, 40, 140);
                _spotlightDurationSlider.Value = Math.Clamp(sCfg.DisplayDurationMs, 800, 5000);
                UpdateSpotlightStatus();
            }

            RefreshPreview();
            UpdateGesturesSummary();
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnLanguageChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(() =>
            {
                ApplyLocalization();
                RebuildBreadcrumbBar();
                PopulateSelectedWedgeEditor();
                RefreshPreview();
                UpdateGesturesSummary();
                UpdateSpotlightStatus();
            });
    }

    private void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _chkEnableWheel.Content = tr ? "Quick Wheel Etkin" : "Enable Quick Wheel";
        _chkEnableGestures.Content = tr ? "Fare Hareketleri Etkin" : "Enable Mouse Gestures";
        _chkEnableCorners.Content = tr ? "Akıllı Köşeler Etkin" : "Enable Smart Corners";
        _chkEnableSpotlight.Content = tr ? "Spotlight İmleç Etkin" : "Enable Spotlight Cursor";
        _chkShowIcons.Content = tr ? "İkonlar" : "Icons";
        _chkShowLabels.Content = tr ? "Etiketler" : "Labels";
        _chkEnableBlur.Content = tr ? "Buzlu Cam" : "Frosted Glass";
        _btnAddProfile.Content = tr ? "+ Profil" : "+ Profile";
        _btnDeleteProfile.Content = tr ? "Sil" : "Del";
        _btnSubmenuBack.Content = tr ? "← Geri" : "← Back";
        _btnSaveWedge.Content = tr ? "Dilimi Kaydet" : "Save Wedge";
        _btnEnterSubmenu.Content = tr ? "Alt Menüye Gir ▸" : "Open Submenu ▸";
        _btnCreateSubmenu.Content = tr ? "Alt Menü Yap" : "Make Submenu";
        _btnAddChildWedge.Content = tr ? "+ Alt Dilim" : "+ Child Wedge";
        _btnClearWedge.Content = tr ? "Dilimi Sil" : "Clear Wedge";

        AutomationProperties.SetName(_btnSubmenuBack, (string)_btnSubmenuBack.Content);
        AutomationProperties.SetName(_btnSaveWedge, (string)_btnSaveWedge.Content);
        AutomationProperties.SetName(_btnEnterSubmenu, (string)_btnEnterSubmenu.Content);
        AutomationProperties.SetName(_btnCreateSubmenu, (string)_btnCreateSubmenu.Content);
        AutomationProperties.SetName(_btnAddChildWedge, (string)_btnAddChildWedge.Content);
        AutomationProperties.SetName(_btnClearWedge, (string)_btnClearWedge.Content);
        AutomationProperties.SetName(_wedgeCountCombo, tr ? "Düzey Dilim Sayısı (4/6/8/12)" : "Level Wedge Count (4/6/8/12)");
        AutomationProperties.SetName(_wedgeIconCombo, tr ? "Dilim İkonu" : "Wedge Icon");
        AutomationProperties.SetName(_wedgeLabelBox, tr ? "Dilim Etiketi" : "Wedge Label");
        AutomationProperties.SetName(_wedgeActionKindCombo, tr ? "Dilim Eylem Türü" : "Wedge Action Kind");
        AutomationProperties.SetName(_wedgeTargetBox, tr ? "Dilim Hedefi" : "Wedge Target");

        _gesturesHeader.Text = tr ? "Paylaşımlı Fare Hareketleri (#8) · Çizim Yakalama ve Atamalar" : "Shared Mouse Gestures (#8) · Capture Pad & Bindings";
        _gesturePadLabel.Text = tr ? "Burada\nçizerek\nyakala" : "Draw\ngesture\nhere";
        _btnAddGesture.Content = tr ? "Hareket Ekle" : "Add Gesture";

        _cornersHeader.Text = tr ? "Akıllı Köşeler (#3) · Monitör Bazlı Köşe Atamaları" : "Smart Corners (#3) · Per-Monitor Corner Actions";
        _btnSaveCorner.Content = tr ? "Kaydet" : "Save";
        _chkCornerSeamGuard.Content = tr ? "Çoklu monitör ek yeri koruması" : "Guard shared monitor seams";

        _spotlightHeader.Text = tr ? "Spotlight İmleç (#9) · Sallayarak Vurgula (Tıklama Geçirgen)" : "Spotlight Cursor (#9) · Shake to Highlight (Click-Through)";
    }

    private void PopulateSelectedWedgeEditor()
    {
        var wedges = GetCurrentLevelWedges();
        if (_activeProfile is null || wedges is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= wedges.Count)
            return;

        bool tr = LocalizationService.Instance.IsTurkish;
        int count = GetCurrentLevelWedgeCount();
        var w = wedges[_selectedWedgeIndex];
        var parent = GetCurrentParentWedge();
        string contextName = parent is not null
            ? $"{_activeProfile.Name} › {parent.GetDisplayLabel(tr)}"
            : _activeProfile.Name;

        _selectedWedgeHeader.Text = tr
            ? $"Dilim #{_selectedWedgeIndex + 1} / {count} ({contextName})"
            : $"Wedge #{_selectedWedgeIndex + 1} / {count} ({contextName})";

        bool prevLoading = _loading;
        _loading = true;
        try
        {
            _wedgeLabelBox.Text = w.GetDisplayLabel(tr);
            _wedgeIconCombo.SelectedItem = QuickWheelService.SupportedIconKeys.FirstOrDefault(k =>
                k.Equals(w.IconKey, StringComparison.OrdinalIgnoreCase)) ?? QuickWheelService.SupportedIconKeys[0];
            _wedgeActionKindCombo.SelectedItem = w.ActionKind;
            _wedgeTargetBox.Text = w.ActionTarget;
        }
        finally
        {
            _loading = prevLoading;
        }

        bool canNestMore = _submenuPathIndices.Count < QuickWheelService.MaxSubmenuDepth;
        _btnEnterSubmenu.IsEnabled = w.ActionKind == QuickWheelActionKind.Submenu && canNestMore;
        _btnCreateSubmenu.IsEnabled = canNestMore && w.ActionKind != QuickWheelActionKind.Submenu;
        _btnAddChildWedge.Visibility = _submenuPathIndices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _btnAddChildWedge.IsEnabled = _submenuPathIndices.Count > 0;
        _btnClearWedge.IsEnabled = true;
        UpdateWedgeActionTargetAvailability();
    }

    private void UpdateWedgeActionTargetAvailability()
    {
        var kind = _wedgeActionKindCombo.SelectedItem is QuickWheelActionKind k ? k : QuickWheelActionKind.None;
        _wedgeTargetBox.IsEnabled = kind != QuickWheelActionKind.None && kind != QuickWheelActionKind.Submenu;
    }

    private void PopulateCornerEditorFromSelection()
    {
        if (_cornersService is null) return;
        string? monDev = _cornerMonitorCombo.SelectedItem as string;
        if (monDev == "(Global)") monDev = string.Empty;
        var corner = _cornerSlotCombo.SelectedItem is ScreenCorner sc ? sc : ScreenCorner.TopLeft;
        var b = _cornersService.ResolveBinding(monDev, corner);
        _cornerActionKindCombo.SelectedItem = b?.ActionKind ?? QuickWheelActionKind.None;
        _cornerTargetBox.Text = b?.ActionTarget ?? string.Empty;
        bool tr = LocalizationService.Instance.IsTurkish;
        var cCfg = _cornersService.GetConfig();
        _cornersStatusText.Text = tr
            ? $"Bekleme: {cCfg.DwellMs} ms · Soğuma: {cCfg.CooldownMs} ms · Paylaşımlı işaretçi koordinatörü (ek kanca yok)."
            : $"Dwell: {cCfg.DwellMs} ms · Cooldown: {cCfg.CooldownMs} ms · Shares pointer coordinator (zero extra hook).";
    }

    private void UpdateSpotlightStatus()
    {
        if (_spotlightService is null) return;
        var sCfg = _spotlightService.GetConfig();
        bool tr = LocalizationService.Instance.IsTurkish;
        _spotlightStatusText.Text = tr
            ? $"Hassasiyet: {sCfg.Sensitivity} · Stil: {sCfg.Style} · Yarıçap: {sCfg.RadiusDip:F0} DIP · Süre: {sCfg.DisplayDurationMs} ms · Odak çalmaz, tıklama geçirgen."
            : $"Sensitivity: {sCfg.Sensitivity} · Style: {sCfg.Style} · Radius: {sCfg.RadiusDip:F0} DIP · Duration: {sCfg.DisplayDurationMs} ms · Non-activating click-through.";
    }

    private void RefreshPreview()
    {
        if (_activeProfile is null) return;
        var wedges = GetCurrentLevelWedges();
        if (wedges is null) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        var cfg = _wheelService.GetConfig();
        double previewRadius = Math.Min(134.0, cfg.OuterRadiusDip * 0.88);
        var parent = GetCurrentParentWedge();
        _previewCanvas.RenderWheel(
            wedges,
            GetCurrentLevelWedgeCount(),
            previewRadius,
            cfg.InnerCancelRadiusDip * 0.88,
            _selectedWedgeIndex,
            isSubmenu: _submenuPathIndices.Count > 0,
            opacity: cfg.Opacity,
            accentHexOverride: cfg.AccentHex,
            showIcons: cfg.ShowIcons,
            showLabels: cfg.ShowLabels,
            enableBlur: cfg.EnableBlur,
            submenuTitle: parent?.GetDisplayLabel(tr));
    }

    private void UpdateGesturesSummary()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var bindings = _gestureService.GetBindings();
        _gesturesSummaryText.Text = tr
            ? $"Paylaşımlı Motor: {bindings.Count} hareket · Tetik: {_gestureService.ActivationTrigger} · Tam ekran/Oyun Modunda duraklatılır · Tuş kaydı yok."
            : $"Shared Engine: {bindings.Count} bindings · Trigger: {_gestureService.ActivationTrigger} · Suppressed in Fullscreen/Gaming · Zero keylogging.";
    }

    private void OnToggleChanged()
    {
        if (_loading) return;
        _wheelService.SetEnabled(_chkEnableWheel.IsChecked == true);
        _gestureService.Configure(_chkEnableGestures.IsChecked == true);
        _cornersService?.SetEnabled(_chkEnableCorners.IsChecked == true);
        _spotlightService?.SetEnabled(_chkEnableSpotlight.IsChecked == true);
        ConfigUpdated?.Invoke();
    }

    private void OnProfileSelectionChanged()
    {
        if (_loading || _profileCombo.SelectedItem is not QuickWheelProfile p) return;
        _loading = true;
        try
        {
            _activeProfile = p.DeepClone();
            _submenuPathIndices.Clear();
            _wedgeCountCombo.SelectedItem = _activeProfile.WedgeCount;
            _selectedWedgeIndex = 0;
            RebuildBreadcrumbBar();
            PopulateSelectedWedgeEditor();
            RefreshPreview();
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnWedgeCountChanged()
    {
        if (_loading || _activeProfile is null || _wedgeCountCombo.SelectedItem is not int count) return;
        SetCurrentLevelWedgeCount(count);
    }

    private void OnAppearanceOrTriggerChanged()
    {
        if (_loading) return;
        _wheelService.UpdateConfig(c =>
        {
            if (_triggerCombo.SelectedItem is GestureActivationTrigger t)
                c.ActivationTrigger = t;
            c.OuterRadiusDip = _radiusSlider.Value;
            c.Opacity = _opacitySlider.Value;
            c.HoldThresholdMs = (int)Math.Round(_holdSlider.Value);
            c.AnimationDurationMs = (int)Math.Round(_animSlider.Value);
            c.ShowIcons = _chkShowIcons.IsChecked != false;
            c.ShowLabels = _chkShowLabels.IsChecked != false;
            c.EnableBlur = _chkEnableBlur.IsChecked != false;
            c.AccentHex = string.IsNullOrWhiteSpace(_accentHexBox.Text) ? null : _accentHexBox.Text.Trim();
        });
        RefreshPreview();
        ConfigUpdated?.Invoke();
    }

    private void OnCornersConfigChanged()
    {
        if (_loading || _cornersService is null) return;
        _cornersService.UpdateConfig(c =>
        {
            c.DwellMs = (int)Math.Round(_cornerDwellSlider.Value);
            c.GuardSharedMonitorSeams = _chkCornerSeamGuard.IsChecked != false;
        });
        PopulateCornerEditorFromSelection();
        ConfigUpdated?.Invoke();
    }

    private void OnSpotlightConfigChanged()
    {
        if (_loading || _spotlightService is null) return;
        _spotlightService.UpdateConfig(c =>
        {
            if (_spotlightSensitivityCombo.SelectedItem is ShakeSensitivity sens)
                c.Sensitivity = sens;
            if (_spotlightStyleCombo.SelectedItem is SpotlightCursorStyle st)
                c.Style = st;
            c.RadiusDip = _spotlightRadiusSlider.Value;
            c.DisplayDurationMs = (int)Math.Round(_spotlightDurationSlider.Value);
        });
        UpdateSpotlightStatus();
        ConfigUpdated?.Invoke();
    }

    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
