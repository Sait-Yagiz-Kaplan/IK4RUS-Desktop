using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Shell.QuickPreview;

/// <summary>
/// Interactive Settings Studio view for V3.0 Universal Preview (Feature #12).
/// Reuses V2 Explorer Space guard, configures bounded text read cap, safe ZIP &amp; CSV/TSV inspection,
/// displays explicit safety guarantees (zero script/executable/HTML execution, zero network fetch, autoplay OFF).
/// </summary>
public sealed class UniversalPreviewStudioView : UserControl, IDisposable
{
    private readonly SettingsStore _settingsStore;

    private readonly TextBlock _headerText = new();
    private readonly Slider _textCapSlider = new();
    private readonly TextBlock _textCapLabel = new();
    private readonly CheckBox _chkTableView = new();
    private readonly CheckBox _chkArchiveListing = new();
    private readonly TextBlock _formatsSummary = new();
    private readonly TextBlock _safetySummary = new();

    private bool _loading;
    private bool _disposed;

    public event Action? ConfigUpdated;

    public string SafetySummaryText => _safetySummary.Text;
    public string FormatsSummaryText => _formatsSummary.Text;

    public UniversalPreviewStudioView(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        BuildLayout();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };

        _headerText.FontSize = 11;
        _headerText.Margin = new Thickness(0, 0, 0, 8);
        _headerText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _headerText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        root.Children.Add(_headerText);

        var capRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _textCapSlider.Minimum = 64;
        _textCapSlider.Maximum = 1024;
        _textCapSlider.TickFrequency = 64;
        _textCapSlider.IsSnapToTickEnabled = true;
        _textCapSlider.Width = 150;
        _textCapSlider.VerticalAlignment = VerticalAlignment.Center;
        _textCapSlider.ValueChanged += (_, _) => ApplyUiToSettings();

        _textCapLabel.FontSize = 11;
        _textCapLabel.VerticalAlignment = VerticalAlignment.Center;
        _textCapLabel.Margin = new Thickness(8, 0, 0, 0);
        _textCapLabel.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");

        capRow.Children.Add(_textCapSlider);
        capRow.Children.Add(_textCapLabel);
        root.Children.Add(capRow);

        var flags = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _chkTableView.Margin = new Thickness(0, 0, 14, 4);
        _chkTableView.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkTableView.Checked += (_, _) => ApplyUiToSettings();
        _chkTableView.Unchecked += (_, _) => ApplyUiToSettings();

        _chkArchiveListing.Margin = new Thickness(0, 0, 14, 4);
        _chkArchiveListing.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkArchiveListing.Checked += (_, _) => ApplyUiToSettings();
        _chkArchiveListing.Unchecked += (_, _) => ApplyUiToSettings();

        flags.Children.Add(_chkTableView);
        flags.Children.Add(_chkArchiveListing);
        root.Children.Add(flags);

        _formatsSummary.FontSize = 11.5;
        _formatsSummary.TextWrapping = TextWrapping.Wrap;
        _formatsSummary.Margin = new Thickness(0, 0, 0, 8);
        _formatsSummary.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_formatsSummary);

        _safetySummary.FontSize = 11;
        _safetySummary.TextWrapping = TextWrapping.Wrap;
        _safetySummary.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        root.Children.Add(_safetySummary);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root);
        Content = root;
    }

    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            var s = _settingsStore.Current;
            bool tr = LocalizationService.Instance.IsTurkish;

            _headerText.Text = tr
                ? "V3.0 EVRENSEL ÖNİZLEME (UNIVERSAL PREVIEW) · SINIRLI SALT OKUNUR YEREL İNCELEME"
                : "V3.0 UNIVERSAL PREVIEW · BOUNDED READ-ONLY LOCAL INSPECTION";

            int kb = Math.Clamp(s.UniversalPreviewMaxTextKb <= 0 ? 256 : s.UniversalPreviewMaxTextKb, 64, 1024);
            _textCapSlider.Value = kb;
            _textCapLabel.Text = tr ? $"Metin okuma üst sınırı: {kb} KB" : $"Text preview cap: {kb} KB";

            _chkTableView.Content = tr ? "CSV / TSV salt okunur tablo önizleme" : "CSV / TSV read-only table preview";
            _chkTableView.IsChecked = s.UniversalPreviewEnableTableView;

            _chkArchiveListing.Content = tr ? "ZIP arşiv içeriğini çıkarmadan listele" : "Inspect ZIP contents without extraction";
            _chkArchiveListing.IsChecked = s.UniversalPreviewEnableArchiveListing;

            _formatsSummary.Text = tr
                ? "• Görseller: PNG, JPG, JPEG, BMP, GIF, WebP, TIFF, ICO (≤ 2048 px / 16 MB bellek bütçesi)\n" +
                  "• Belgeler & Tablolar: Yerel PDF (izole işlem), CSV/TSV (200 satır), ZIP salt okunur liste, Klasör özeti\n" +
                  "• Metin & Kod: TXT, Markdown, JSON/JSONC, XML/XAML/SVG (XXE korumalı), HTML (salt kaynak), C#/JS/TS/Python/YAML/TOML/LRC\n" +
                  "• Medya: MP3, WAV, FLAC, M4A, AAC, OGG, MP4, MKV, WebM, MOV (otomatik oynatma KAPALI)"
                : "• Images: PNG, JPG, JPEG, BMP, GIF, WebP, TIFF, ICO (≤ 2048 px / 16 MiB decode budget)\n" +
                  "• Docs & Data: Native local PDF (isolated worker), CSV/TSV (200 rows), ZIP read-only listing, Folder summary\n" +
                  "• Text & Code: TXT, Markdown, JSON/JSONC, XML/XAML/SVG (XXE-blocked), HTML (plain source), C#/JS/TS/Python/YAML/TOML/LRC\n" +
                  "• Media: MP3, WAV, FLAC, M4A, AAC, OGG, MP4, MKV, WebM, MOV (autoplay OFF)";

            _safetySummary.Text = tr
                ? "Güvenlik: Explorer yeniden adlandırma/arama/metin girişlerinde Space tüketilmez. Çalıştırılabilir dosyalar, makrolar, betikler ve etkin HTML/SVG içeriği kesinlikle çalıştırılmaz; ağ/UNC isteği yapılmaz."
                : "Safety: Space is never consumed during Explorer rename, search, or text input. Executables, macros, scripts, and active HTML/SVG are never executed; network/UNC paths are blocked.";

            AutomationProperties.SetName(_textCapSlider, tr ? "Metin önizleme üst sınırı" : "Text preview size cap");
            AutomationProperties.SetName(_chkTableView, (string)_chkTableView.Content);
            AutomationProperties.SetName(_chkArchiveListing, (string)_chkArchiveListing.Content);
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyUiToSettings()
    {
        if (_loading || _disposed) return;
        int kb = Math.Clamp((int)Math.Round(_textCapSlider.Value), 64, 1024);
        bool tbl = _chkTableView.IsChecked == true;
        bool zip = _chkArchiveListing.IsChecked == true;
        _settingsStore.Update(s =>
        {
            s.UniversalPreviewMaxTextKb = kb;
            s.UniversalPreviewEnableTableView = tbl;
            s.UniversalPreviewEnableArchiveListing = zip;
        });
        ConfigUpdated?.Invoke();
        Refresh();
    }

    private void OnLanguageChanged()
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
