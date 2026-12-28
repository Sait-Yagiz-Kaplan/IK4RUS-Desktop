using System.Windows;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Switcher;

public partial class AppSwitcherWindow
{
    private DesktopLayoutMemoryService? _layoutMemory;

    public DesktopLayoutMemoryService? LayoutMemoryService => _layoutMemory;

    public void AttachLayoutMemory(DesktopLayoutMemoryService? service)
    {
        if (_layoutMemory is not null)
            _layoutMemory.LayoutsChanged -= OnLayoutMemoryChanged;

        _layoutMemory = service;

        if (_layoutMemory is not null)
            _layoutMemory.LayoutsChanged += OnLayoutMemoryChanged;

        UpdateLayoutButtonVisibility();
    }

    private void OnLayoutMemoryChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(UpdateLayoutButtonVisibility);
    }

    public void UpdateLayoutButtonVisibility()
    {
        if (LayoutButton is null) return;
        LayoutButton.Visibility = _layoutMemory is { IsEnabled: true }
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public LayoutApplyResult ExecuteLayoutSlotRestore(int slot)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_layoutMemory is not { IsEnabled: true })
        {
            string disabledMsg = tr ? "Masaüstü Düzen Hafızası kapalı" : "Desktop Layout Memory is disabled";
            LayoutFeedback(disabledMsg);
            return new LayoutApplyResult($"slot-{slot}", false, 0, 0, 0, 0, 0, 0, 0, 0, ["Disabled"]);
        }

        var result = _layoutMemory.RestoreQuickSlot(slot);
        LayoutFeedback(FormatApplyFeedback(result, tr));
        if (result.AppliedCount > 0) RebuildWindowList();
        return result;
    }

    public int ExecuteLayoutSlotSave(int slot)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_layoutMemory is not { IsEnabled: true })
        {
            LayoutFeedback(tr ? "Masaüstü Düzen Hafızası kapalı" : "Desktop Layout Memory is disabled");
            return 0;
        }

        int saved = _layoutMemory.CaptureQuickSlot(slot);
        LayoutFeedback(saved == 0
            ? (tr ? "Uygun pencere yok" : "No eligible windows")
            : (tr ? $"Düzen {slot} kaydedildi ({saved})" : $"Saved layout {slot} ({saved})"));
        return saved;
    }

    public LayoutApplyResult ExecuteLayoutUndo()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_layoutMemory is not { IsEnabled: true })
        {
            LayoutFeedback(tr ? "Masaüstü Düzen Hafızası kapalı" : "Desktop Layout Memory is disabled");
            return new LayoutApplyResult("undo", false, 0, 0, 0, 0, 0, 0, 0, 0, ["Disabled"]);
        }

        var result = _layoutMemory.UndoLastRestore();
        LayoutFeedback(FormatApplyFeedback(result, tr));
        if (result.AppliedCount > 0) RebuildWindowList();
        return result;
    }

    private void LayoutMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_isCaptureMode || _layoutMemory is not { IsEnabled: true }) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        var menu = new ContextMenu
        {
            PlacementTarget = LayoutButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        menu.Items.Add(new MenuItem
        {
            IsEnabled = false,
            Header = tr
                ? "Masaüstü Düzen Hafızası · Normal & Büyütülmüş Pencereler"
                : "Desktop Layout Memory · Normal & Maximized Windows"
        });

        void Add(string label, bool enabled, Action action)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        for (int i = 1; i <= DesktopLayoutMemoryService.QuickSlotCount; i++)
        {
            int slot = i;
            int count = _layoutMemory.GetQuickSlotCount(slot);
            menu.Items.Add(new Separator());
            Add(tr ? $"Düzen {slot} · Geri Yükle ({count})" : $"Layout {slot} · Restore ({count})",
                count > 0, () => ExecuteLayoutSlotRestore(slot));
            string save = count == 0
                ? (tr ? "Kaydet" : "Save")
                : (tr ? "Üzerine Yaz" : "Overwrite");
            Add(tr ? $"Düzen {slot} · {save}" : $"Layout {slot} · {save}",
                true, () => ExecuteLayoutSlotSave(slot));
        }

        var named = _layoutMemory.GetNamedLayouts();
        if (named.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (var layout in named.Take(6))
            {
                string id = layout.Id;
                Add(tr ? $"Kayıtlı: {layout.Name} ({layout.Windows.Count})" : $"Saved: {layout.Name} ({layout.Windows.Count})",
                    layout.Windows.Count > 0, () =>
                    {
                        var res = _layoutMemory.RestoreNamedLayout(id);
                        LayoutFeedback(FormatApplyFeedback(res, tr));
                        if (res.AppliedCount > 0) RebuildWindowList();
                    });
            }
        }

        menu.Items.Add(new Separator());
        int undoDepth = _layoutMemory.UndoDepth;
        Add(tr ? $"Son Düzeni Geri Al ({undoDepth})" : $"Undo Last Restore ({undoDepth})",
            undoDepth > 0, () => ExecuteLayoutUndo());

        menu.IsOpen = true;
    }

    private static string FormatApplyFeedback(LayoutApplyResult res, bool tr)
    {
        if (!res.Enabled)
            return tr ? "Masaüstü Düzen Hafızası kapalı" : "Desktop Layout Memory disabled";
        if (res.PlannedCount == 0)
            return tr ? "Taşınacak pencere yok" : "No windows needed moving";

        string baseMsg = tr
            ? $"Düzen uygulandı · {res.AppliedCount}/{res.PlannedCount}"
            : $"Layout applied · {res.AppliedCount}/{res.PlannedCount}";

        if (res.FallbackMonitorCount > 0)
            baseMsg += tr ? $" · {res.FallbackMonitorCount} yedek monitör" : $" · {res.FallbackMonitorCount} fallback monitor";
        if (res.FailedCount > 0)
            baseMsg += tr ? $" · {res.FailedCount} başarısız" : $" · {res.FailedCount} failed";
        return baseMsg;
    }

    private void LayoutFeedback(string message)
    {
        LayoutButton.ToolTip = message;
        FooterStatusText.Text = message;
        StatusNotificationRequested?.Invoke(message);
    }
}
