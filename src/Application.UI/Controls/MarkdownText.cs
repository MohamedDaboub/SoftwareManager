using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Application.UI.Controls;

/// <summary>
/// Propriété attachée qui affiche du Markdown simple (gras, italique, `code`, listes, titres, blocs de code)
/// dans un RichTextBox en lecture seule — le texte reste sélectionnable et copiable.
/// Usage : &lt;RichTextBox controls:MarkdownText.Source="{Binding Text}" /&gt;
/// </summary>
public static class MarkdownText
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.RegisterAttached("Source", typeof(string), typeof(MarkdownText),
            new PropertyMetadata("", OnSourceChanged));

    public static string GetSource(DependencyObject d) => (string)d.GetValue(SourceProperty);
    public static void SetSource(DependencyObject d, string value) => d.SetValue(SourceProperty, value);

    private static readonly Regex InlinePattern = new(
        @"(\*\*(?<b>.+?)\*\*)|(__(?<b2>.+?)__)|(`(?<c>[^`]+)`)|(\*(?<i>[^*\s][^*]*?)\*)",
        RegexOptions.Compiled | RegexOptions.Singleline);

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RichTextBox rtb) return;

        rtb.IsReadOnly = true;
        rtb.IsUndoEnabled = false;
        rtb.IsDocumentEnabled = false;
        rtb.Cursor = Cursors.IBeam;
        rtb.PreviewMouseWheel -= ForwardWheel; // idempotent : l'abonnement n'est posé qu'une fois
        rtb.PreviewMouseWheel += ForwardWheel;

        rtb.Document = Build((string?)e.NewValue ?? "", rtb);
    }

    // Un RichTextBox avale la molette : on la renvoie au ScrollViewer parent pour que la conversation défile.
    private static void ForwardWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not DependencyObject start) return;

        DependencyObject? parent = System.Windows.Media.VisualTreeHelper.GetParent(start);
        while (parent is not null and not ScrollViewer)
            parent = System.Windows.Media.VisualTreeHelper.GetParent(parent);

        if (parent is ScrollViewer sv)
        {
            sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private static Brush Res(string key, Brush fallback) =>
        System.Windows.Application.Current?.TryFindResource(key) as Brush ?? fallback;

    private static FlowDocument Build(string markdown, RichTextBox host)
    {
        var codeBg = Res("InputBgBrush", Brushes.Black);
        var codeFg = Res("AccentTextBrush", Brushes.LightSkyBlue);
        var mono = System.Windows.Application.Current?.TryFindResource("MonoFont") as FontFamily ?? new FontFamily("Consolas");

        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = host.FontFamily,
            FontSize = host.FontSize,
            Foreground = host.Foreground,
            LineHeight = host.FontSize * 1.55,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Background = Brushes.Transparent
        };

        bool inCode = false;
        var codeLines = new List<string>();

        foreach (string rawLine in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.TrimEnd();

            if (line.TrimStart().StartsWith("```"))
            {
                if (inCode) { doc.Blocks.Add(CodeBlock(codeLines, codeBg, codeFg, mono, host.FontSize)); codeLines.Clear(); }
                inCode = !inCode;
                continue;
            }

            if (inCode) { codeLines.Add(rawLine); continue; }
            if (line.Length == 0) continue;

            string trimmed = line.TrimStart();
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 7) };

            if (Regex.IsMatch(trimmed, @"^#{1,4}\s+"))
            {
                string title = Regex.Replace(trimmed, @"^#{1,4}\s+", "");
                p.FontWeight = FontWeights.Bold;
                p.FontSize = host.FontSize + 1.5;
                p.Foreground = Res("AccentTextBrush", Brushes.DeepSkyBlue);
                p.Margin = new Thickness(0, 6, 0, 4);
                AddInlines(p.Inlines, title, codeBg, codeFg, mono);
            }
            else if (Regex.IsMatch(trimmed, @"^([-*•])\s+"))
            {
                string item = Regex.Replace(trimmed, @"^([-*•])\s+", "");
                p.Margin = new Thickness(16, 0, 0, 4);
                p.TextIndent = -14;
                p.Inlines.Add(new Run("•  ") { Foreground = Res("PrimaryAccentBrush", Brushes.DodgerBlue), FontWeight = FontWeights.Bold });
                AddInlines(p.Inlines, item, codeBg, codeFg, mono);
            }
            else if (Regex.IsMatch(trimmed, @"^\d+[.)]\s+"))
            {
                var m = Regex.Match(trimmed, @"^(\d+[.)])\s+(.*)$");
                p.Margin = new Thickness(18, 0, 0, 4);
                p.TextIndent = -18;
                p.Inlines.Add(new Run(m.Groups[1].Value + "  ") { Foreground = Res("AccentTextBrush", Brushes.SkyBlue), FontWeight = FontWeights.SemiBold });
                AddInlines(p.Inlines, m.Groups[2].Value, codeBg, codeFg, mono);
            }
            else
            {
                AddInlines(p.Inlines, trimmed, codeBg, codeFg, mono);
            }

            doc.Blocks.Add(p);
        }

        if (inCode && codeLines.Count > 0)
            doc.Blocks.Add(CodeBlock(codeLines, codeBg, codeFg, mono, host.FontSize));

        if (doc.Blocks.LastBlock is Paragraph last) last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, 0, 0);
        return doc;
    }

    private static Paragraph CodeBlock(List<string> lines, Brush bg, Brush fg, FontFamily mono, double size) => new(new Run(string.Join("\n", lines)))
    {
        FontFamily = mono,
        FontSize = size - 1,
        Foreground = fg,
        Background = bg,
        Padding = new Thickness(10, 8, 10, 8),
        Margin = new Thickness(0, 2, 0, 8),
        LineHeight = (size - 1) * 1.45
    };

    private static void AddInlines(InlineCollection target, string text, Brush codeBg, Brush codeFg, FontFamily mono)
    {
        int pos = 0;
        foreach (Match m in InlinePattern.Matches(text))
        {
            if (m.Index > pos) target.Add(new Run(text[pos..m.Index]));

            if (m.Groups["b"].Success || m.Groups["b2"].Success)
                target.Add(new Bold(new Run(m.Groups["b"].Success ? m.Groups["b"].Value : m.Groups["b2"].Value)) { Foreground = Res("TextPrimaryBrush", Brushes.Black) });
            else if (m.Groups["c"].Success)
                target.Add(new Run(m.Groups["c"].Value) { FontFamily = mono, Background = codeBg, Foreground = codeFg, FontWeight = FontWeights.Medium });
            else if (m.Groups["i"].Success)
                target.Add(new Italic(new Run(m.Groups["i"].Value)));

            pos = m.Index + m.Length;
        }

        if (pos < text.Length) target.Add(new Run(text[pos..]));
    }
}
