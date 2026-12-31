using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>Elements that only show something: headings, words, lists, tables, pictures, a calculation.</summary>
internal static class StaticViews
{
    internal static FrameworkElement For(BdFieldContext context)
    {
        var field = context.Field;
        return field.Type switch
        {
            "title" => Look.Heading(field.Label.Length > 0 ? field.Label : "Untitled", 1.5, AutomationHeadingLevel.Level2),
            "subtitle" => Look.Heading(field.Label, 1.2, AutomationHeadingLevel.Level3),
            "separator" => FormTree.Rule(),
            "richtext" => Html(field.Content ?? ""),
            "body_text" => Look.Text(field.Content),
            "bullet_list" => Bullets(field.ListConfig, context.Host.IconHost),
            "table" => Table(field.TableConfig),
            _ => Picture(field.ImageConfig),
        };
    }

    /// <summary>HTML the server has cleaned, as Windows text with links that work by keyboard.</summary>
    private static TextBlock Html(string html)
    {
        var text = Look.Text(null);
        foreach (var run in BdHtml.Runs(html))
        {
            var words = new Run(run.Text);
            if (run.Bold) words.FontWeight = FontWeights.Bold;
            if (run.Italic) words.FontStyle = FontStyles.Italic;
            if (run.Code) words.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            if (run.Quote) words.SetResourceReference(TextElement.ForegroundProperty, Theme.Quiet);
            var lines = new TextDecorationCollection();
            if (run.Underline) lines.Add(TextDecorations.Underline);
            if (run.Strike) lines.Add(TextDecorations.Strikethrough);
            if (lines.Count > 0) words.TextDecorations = lines;
            if (run.Heading is { } level)
            {
                words.SetBinding(TextElement.FontSizeProperty, new System.Windows.Data.Binding
                {
                    Path = new PropertyPath(TextBlock.FontSizeProperty),
                    Source = text, Converter = Look.Multiple, ConverterParameter = level switch { 1 => 1.4, 2 => 1.2, _ => 1.05 },
                });
            }

            text.Inlines.Add(run.Link is { } link ? Look.Link(words, link) : words);
        }

        return text;
    }

    private static FrameworkElement Picture(BdImageConfig? config)
    {
        if (BdFormRules.SafeHttpUrl(config?.Src) is not { } url) return new Border();
        // At most the size the form asks for, and never wider than there's room.
        var picture = Pictures.Web(url, stretch: Stretch.Uniform);
        if (config?.Width is not null || config?.Height is not null) picture.StretchDirection = StretchDirection.Both;
        picture.MaxWidth = config?.Width ?? double.PositiveInfinity;
        picture.MaxHeight = config?.Height ?? double.PositiveInfinity;
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        return picture.Named(config?.Alt ?? "");
    }

    private static FrameworkElement Bullets(BdListConfig? config, string iconHost)
    {
        var details = config?.Variant == "details";
        var list = new StackPanel();
        if (!details && !string.IsNullOrEmpty(config?.Title)) list.Children.Add(Look.Heading(config.Title, 1.1, AutomationHeadingLevel.Level4));
        foreach (var item in config?.Items ?? [])
        {
            FrameworkElement? mark = details
                ? string.IsNullOrEmpty(item.Icon) ? null : Pictures.Icon(iconHost, item.Icon, 20, Theme.AccentText)
                : Look.Text("•", Theme.Quiet);
            if (mark is not null)
            {
                mark.Margin = new Thickness(0, 0, 10, 0);
                mark.VerticalAlignment = VerticalAlignment.Top;
            }

            var words = new StackPanel().With(
                Look.Text(item.Text, weight: details ? FontWeights.SemiBold : null),
                details && !string.IsNullOrEmpty(item.Description) ? Look.Text(item.Description, Theme.Quiet) : null);
            list.Children.Add(new DockPanel().With(mark, words).Below(list.Children.Count > 0 ? 10 : 0));
        }

        return list;
    }

    /// <summary>
    /// Columns share the width there is and their words wrap. When there are
    /// too many for that, the table scrolls sideways inside itself.
    /// </summary>
    private static FrameworkElement Table(BdTableConfig? config)
    {
        const double narrowest = 88;
        if (config?.Columns is not { Count: > 0 } columns) return new Border();
        var grid = new Grid();
        foreach (var _ in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = narrowest });

        void Add(int row, int column, FrameworkElement content, bool header)
        {
            content.HorizontalAlignment = columns[column].Align switch
            {
                "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left,
            };
            var highlighted = column == config.HighlightColumn;
            var cell = new Border
            {
                Child = content, Padding = new Thickness(8, 7, 8, 7),
                // An edge down both sides, which every theme shows.
                BorderThickness = new Thickness(highlighted ? 2 : 0, header && highlighted ? 2 : 0, highlighted ? 2 : 0, header ? 1 : 0),
            }.Paint(Border.BorderBrushProperty, highlighted ? Theme.Accent : Theme.Line);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var (index, column) in columns.Index()) Add(0, index, Look.Text(column.Header, weight: FontWeights.SemiBold), header: true);
        foreach (var (index, row) in (config.Rows ?? []).Index())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            foreach (var (at, column) in columns.Index())
            {
                var text = row.Cells?.ElementAtOrDefault(at) ?? "";
                // Every cell says its column's name, since nothing else ties it to one for a screen reader.
                var cell = (column.Type == "check" ? BdFormRules.TableCheckState(text) : "") switch
                {
                    "yes" => Look.Text("✓", Theme.AccentText, weight: FontWeights.Bold).Named($"{column.Header}: Yes"),
                    "no" => Look.Text("–", Theme.Quiet).Named($"{column.Header}: No"),
                    _ => Look.Text(text).Named($"{column.Header}: {text}"),
                };
                Add(index + 1, at, cell, header: false);
            }
        }

        var scroller = new ScrollViewer
        {
            Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // The arrow keys scroll it only when it has focus.
            Focusable = true,
        }.Named("Table");
        scroller.SizeChanged += (_, e) =>
        {
            grid.Width = Math.Max(e.NewSize.Width, narrowest * columns.Count);
            scroller.Focusable = grid.Width > e.NewSize.Width;
        };
        // The wheel is the page's.
        scroller.ScrollsThePage();
        return scroller;
    }

    /// <summary>What the form works out from the other answers. It can be selected and copied.</summary>
    internal static FrameworkElement Calculation(BdFieldContext field)
    {
        var config = field.Field.CalculationConfig;
        var result = new TextBox
        {
            IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold, MinHeight = BdColumns.Target, VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
        field.Describe(result);
        field.OnChange(() =>
        {
            var has = !BdJson.IsBlank(field.Value);
            var words = has ? BdCalculation.Format(field.Value, config?.Display)
                : config?.Sensitive == true ? field.Strings.CalculatedOnSubmit : "—";
            if (result.Text == words) return;
            result.Text = words;
            result.ReadOut();
        });
        return Look.Card(result, 8);
    }
}
