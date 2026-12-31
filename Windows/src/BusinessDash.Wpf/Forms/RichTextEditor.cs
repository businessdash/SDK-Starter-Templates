using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>
/// Rich text in Windows' own editor, stored as the HTML BD keeps
/// (<c>p strong em s ul ol li</c>). Ctrl+B and Ctrl+I work as everywhere.
/// </summary>
internal sealed class RichTextEditor : ContentControl
{
    private readonly RichTextBox _box;
    private readonly BdFieldContext _field;
    private readonly List<(ToggleButton Button, Func<bool> On)> _buttons = [];
    private string _html = "";
    private bool _loading;

    internal RichTextEditor(BdFieldContext field)
    {
        _field = field;
        Focusable = false;
        var strings = field.Strings;
        var minHeight = Math.Clamp(field.Field.RichTextConfig?.MinHeight ?? 140, 60, 600);
        _box = new RichTextBox
        {
            MinHeight = minHeight, MaxHeight = Math.Max(minHeight, 360), Padding = new Thickness(6), AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        SpellCheck.SetIsEnabled(_box, true);
        // Pasted text comes in plain: BD would drop a pasted table or color anyway.
        DataObject.AddPastingHandler(_box, (_, e) =>
        {
            if (e.DataObject.GetDataPresent(DataFormats.UnicodeText)) e.FormatToApply = DataFormats.UnicodeText;
            else e.CancelCommand();
        });

        var bar = new Flow().With(
            Format("B", strings.Bold, () => Has(TextElement.FontWeightProperty, FontWeights.Bold), () => Run(EditingCommands.ToggleBold), FontWeights.Bold),
            Format("I", strings.Italic, () => Has(TextElement.FontStyleProperty, FontStyles.Italic), () => Run(EditingCommands.ToggleItalic), style: FontStyles.Italic),
            Format("S", strings.Strikethrough, Struck, ToggleStrike, lines: TextDecorations.Strikethrough),
            Format("•", strings.BulletList, () => InList(TextMarkerStyle.Disc), () => Run(EditingCommands.ToggleBullets)),
            Format("1.", strings.NumberedList, () => InList(TextMarkerStyle.Decimal), () => Run(EditingCommands.ToggleNumbering)));
        Content = new StackPanel().With(bar, _box.Below(Look.Gap));

        _box.TextChanged += (_, _) =>
        {
            if (!_loading) Write();
        };
        _box.SelectionChanged += (_, _) => Light();
        _box.LostKeyboardFocus += (_, _) => field.Commit();
        field.MarkErrors(field.Describe(_box));
        Load("");
        field.OnChange(() =>
        {
            if (field.Text != _html) Load(field.Text);
        });
    }

    private ToggleButton Format(
        string mark, string name, Func<bool> on, Action act, FontWeight? weight = null, FontStyle? style = null, TextDecorationCollection? lines = null)
    {
        var words = new TextBlock { Text = mark, FontWeight = weight ?? FontWeights.Normal, FontStyle = style ?? FontStyles.Normal, TextDecorations = lines };
        var button = new ToggleButton { Content = words, ToolTip = name }.AsToggle().Named(name);
        button.Click += (_, _) =>
        {
            act();
            _box.Focus();
            Light();
        };
        _buttons.Add((button, on));
        return button;
    }

    private void Run(RoutedUICommand command)
    {
        command.Execute(null, _box);
        if (!_loading) Write();
    }

    /// <summary>The buttons show how the text at the cursor looks.</summary>
    private void Light()
    {
        foreach (var (button, on) in _buttons) button.IsChecked = on();
    }

    private bool Has(DependencyProperty property, object value) => Equals(_box.Selection.GetPropertyValue(property), value);

    private bool Struck() => _box.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection lines && IsStruck(lines);

    private static bool IsStruck(TextDecorationCollection? lines) => lines?.Any(line => line.Location == TextDecorationLocation.Strikethrough) == true;

    private void ToggleStrike()
    {
        _box.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, Struck() ? new TextDecorationCollection() : TextDecorations.Strikethrough);
        Write();
    }

    private bool InList(TextMarkerStyle marker) =>
        _box.Selection.Start.Paragraph?.Parent is ListItem { List: { } list } && (list.MarkerStyle == TextMarkerStyle.Decimal) == (marker == TextMarkerStyle.Decimal);

    private void Write()
    {
        _html = BdRichText.Html(Lines(_box.Document.Blocks, null));
        if (_html != _field.Text) _field.Set(_html);
    }

    // The editor's document and BD's lines

    private static IEnumerable<BdRichLine> Lines(IEnumerable<Block> blocks, BdLineKind? list)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    yield return new BdRichLine(list ?? BdLineKind.Paragraph, Runs(paragraph.Inlines, false).ToList());
                    break;
                case List inner:
                    var kind = inner.MarkerStyle == TextMarkerStyle.Decimal ? BdLineKind.Numbered : BdLineKind.Bullet;
                    foreach (var line in inner.ListItems.SelectMany(item => Lines(item.Blocks, kind))) yield return line;
                    break;
                case Section section:
                    foreach (var line in Lines(section.Blocks, list)) yield return line;
                    break;
            }
        }
    }

    private static IEnumerable<BdTextRun> Runs(IEnumerable<Inline> inlines, bool struck)
    {
        foreach (var inline in inlines)
        {
            // Weight and slant come down to a run by themselves; lines through it don't.
            var line = struck || IsStruck(inline.TextDecorations);
            switch (inline)
            {
                case Run run:
                    yield return new BdTextRun(run.Text, run.FontWeight >= FontWeights.SemiBold, run.FontStyle != FontStyles.Normal, line);
                    break;
                case LineBreak:
                    yield return new BdTextRun("\n");
                    break;
                case Span span:
                    foreach (var inner in Runs(span.Inlines, line)) yield return inner;
                    break;
            }
        }
    }

    private void Load(string html)
    {
        _loading = true;
        _html = html;
        var document = new FlowDocument { PagePadding = new Thickness(0) };
        List? list = null;
        foreach (var line in BdRichText.Lines(html))
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var run in line.Runs)
            {
                var words = new Run(run.Text);
                if (run.Bold) words.FontWeight = FontWeights.Bold;
                if (run.Italic) words.FontStyle = FontStyles.Italic;
                if (run.Strike) words.TextDecorations = TextDecorations.Strikethrough;
                paragraph.Inlines.Add(words);
            }

            if (line.Kind == BdLineKind.Paragraph)
            {
                list = null;
                document.Blocks.Add(paragraph);
                continue;
            }

            var marker = line.Kind == BdLineKind.Numbered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc;
            if (list?.MarkerStyle != marker)
            {
                list = new List { MarkerStyle = marker, Margin = new Thickness(0) };
                document.Blocks.Add(list);
            }

            list.ListItems.Add(new ListItem(paragraph));
        }

        if (document.Blocks.Count == 0) document.Blocks.Add(new Paragraph { Margin = new Thickness(0, 0, 0, 4) });
        _box.Document = document;
        _loading = false;
        Light();
    }
}
