using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.DesignSystem.Controls;

/// <summary>
/// Attached helper for WPF TextBlock that subtly highlights characters matching the active
/// Command Space search query using a gentle accent brush (Turkish diacritic-aware).
/// </summary>
public static class SearchHighlightBehavior
{
    public static readonly DependencyProperty FullTextProperty = DependencyProperty.RegisterAttached(
        "FullText", typeof(string), typeof(SearchHighlightBehavior),
        new PropertyMetadata(string.Empty, OnHighlightPropertyChanged));

    public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached(
        "Query", typeof(string), typeof(SearchHighlightBehavior),
        new PropertyMetadata(string.Empty, OnHighlightPropertyChanged));

    public static readonly DependencyProperty HighlightBrushProperty = DependencyProperty.RegisterAttached(
        "HighlightBrush", typeof(Brush), typeof(SearchHighlightBehavior),
        new PropertyMetadata(null, OnHighlightPropertyChanged));

    public static string GetFullText(DependencyObject obj) => (string)obj.GetValue(FullTextProperty);
    public static void SetFullText(DependencyObject obj, string value) => obj.SetValue(FullTextProperty, value);

    public static string GetQuery(DependencyObject obj) => (string)obj.GetValue(QueryProperty);
    public static void SetQuery(DependencyObject obj, string value) => obj.SetValue(QueryProperty, value);

    public static Brush? GetHighlightBrush(DependencyObject obj) => (Brush?)obj.GetValue(HighlightBrushProperty);
    public static void SetHighlightBrush(DependencyObject obj, Brush? value) => obj.SetValue(HighlightBrushProperty, value);

    private static void OnHighlightPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        string text = GetFullText(tb) ?? string.Empty;
        string query = (GetQuery(tb) ?? string.Empty).Trim();
        var accent = GetHighlightBrush(tb) ?? tb.TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen;

        tb.Inlines.Clear();
        if (string.IsNullOrEmpty(text)) return;

        if (string.IsNullOrEmpty(query))
        {
            tb.Inlines.Add(new Run(text));
            return;
        }

        var matchedMask = ComputeMatchMask(text, query);
        bool anyMatch = false;
        for (int i = 0; i < matchedMask.Length; i++)
        {
            if (matchedMask[i]) { anyMatch = true; break; }
        }

        if (!anyMatch)
        {
            tb.Inlines.Add(new Run(text));
            return;
        }

        int runStart = 0;
        bool inHighlight = matchedMask[0];
        for (int i = 1; i <= text.Length; i++)
        {
            bool cur = i < text.Length && matchedMask[i];
            if (i == text.Length || cur != inHighlight)
            {
                string segment = text[runStart..i];
                var run = new Run(segment);
                if (inHighlight)
                {
                    run.Foreground = accent;
                    run.FontWeight = FontWeights.SemiBold;
                }
                tb.Inlines.Add(run);
                runStart = i;
                inHighlight = cur;
            }
        }
    }

    /// <summary>
    /// Computes Turkish-folded substring or ordered fuzzy subsequence character highlights.
    /// </summary>
    public static bool[] ComputeMatchMask(string text, string query)
    {
        var mask = new bool[text.Length];
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(query))
            return mask;

        string foldedText = LocalizationService.FoldTurkish(text);
        string foldedQuery = LocalizationService.FoldTurkish(query.Trim());
        if (foldedText.Length != text.Length || foldedQuery.Length == 0)
            return mask;

        // 1. Prefer contiguous substring match first
        int idx = foldedText.IndexOf(foldedQuery, StringComparison.Ordinal);
        if (idx >= 0)
        {
            int end = Math.Min(text.Length, idx + foldedQuery.Length);
            for (int i = idx; i < end; i++) mask[i] = true;
            return mask;
        }

        // 2. Fall back to multi-token or ordered subsequence match
        var tokens = foldedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool tokenHit = false;
        if (tokens.Length > 1)
        {
            foreach (var tok in tokens)
            {
                int tIdx = foldedText.IndexOf(tok, StringComparison.Ordinal);
                if (tIdx >= 0)
                {
                    tokenHit = true;
                    int end = Math.Min(text.Length, tIdx + tok.Length);
                    for (int i = tIdx; i < end; i++) mask[i] = true;
                }
            }
            if (tokenHit) return mask;
        }

        int qi = 0;
        for (int ti = 0; ti < foldedText.Length && qi < foldedQuery.Length; ti++)
        {
            if (foldedText[ti] == foldedQuery[qi])
            {
                mask[ti] = true;
                qi++;
            }
        }

        if (qi < foldedQuery.Length)
            Array.Clear(mask);

        return mask;
    }
}
