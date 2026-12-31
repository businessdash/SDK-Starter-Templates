using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BusinessDash;
using BusinessDash.Forms;
using BusinessDash.Wpf;

namespace BdStarter.Views;

/// <summary>A post's blocks (headings, paragraphs, lists, photos, tables) as Windows text, its
/// pictures at the width and side the writer picked, and its forms where the writer put them.
/// Links open through <see cref="PostScreen.OpenLink"/>.</summary>
public sealed class PostBody : StackPanel
{
    public static readonly DependencyProperty PiecesProperty = DependencyProperty.Register(
        nameof(Pieces), typeof(IReadOnlyList<PostPiece>), typeof(PostBody),
        new PropertyMetadata(null, (body, _) => ((PostBody)body).Draw()));

    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    // What's typed in a form is in its controller, which the screen keeps. Its control is kept
    // with it, so a post shown again doesn't start a second one.
    private static readonly ConditionalWeakTable<BdFormController, BdForm> Forms = [];

    public IReadOnlyList<PostPiece>? Pieces
    {
        get => (IReadOnlyList<PostPiece>?)GetValue(PiecesProperty);
        set => SetValue(PiecesProperty, value);
    }

    private void Draw()
    {
        Children.Clear();
        foreach (var piece in Pieces ?? [])
        {
            if (piece is PostPiece.Form form)
            {
                Children.Add(Form(form));
                continue;
            }

            foreach (var row in ((PostPiece.Text)piece).Rows)
            {
                FrameworkElement view = row switch
                {
                    PostRow.Picture picture => Wrapped(picture),
                    PostRow.Pair pair => SideBySide(pair),
                    _ => View(((PostRow.One)row).Block),
                };
                view.Margin = new Thickness(view.Margin.Left, row is PostRow.One { Block: PostBlock.Heading } ? 24 : 12, 0, 0);
                Children.Add(view);
            }
        }
    }

    /// <summary>A form in the post, on a card of its own. It sends the post as its source.</summary>
    private static Border Form(PostPiece.Form piece)
    {
        var form = Forms.GetValue(piece.Controller, controller => new BdForm { Scrolls = false, Controller = controller });
        // A control has one parent at a time.
        if (form.Parent is Border shown) shown.Child = null;
        var card = new Border { Child = form, Margin = new Thickness(0, 24, 0, 12) };
        card.SetResourceReference(StyleProperty, "Card");
        return card;
    }

    /// <summary>A picture at the writer's width and side, with the text that sits beside it.</summary>
    private BdWrappedImage Wrapped(PostRow.Picture row)
    {
        var picture = new WebImage { Url = row.Image.Url, ShownWidth = 680, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(picture, row.Image.Alt);
        var wrapped = new BdWrappedImage { Size = row.Layout.Size, Side = row.Layout.Side };
        if (row.Caption is { } caption)
        {
            var words = Words(caption.Text);
            words.FontSize = 12;
            words.Margin = new Thickness(0, 8, 0, 0);
            words.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            wrapped.Picture = new StackPanel { Children = { picture, words } };
        }
        else
        {
            wrapped.Picture = picture;
        }

        foreach (var (at, block) in row.Beside.Index())
        {
            var flow = Flow(block);
            flow.Margin = new Thickness(flow.Margin.Left, at == 0 ? 0 : block is PostBlock.Heading ? 24 : 12, 0, 0);
            wrapped.Blocks.Add(flow);
        }

        return wrapped;
    }

    /// <summary>Two pictures at their shares of the column in one row, or one under the other
    /// when the column is narrow.</summary>
    private Grid SideBySide(PostRow.Pair pair)
    {
        // Each fills what it's given here; its share of the column is set below.
        var left = Wrapped(pair.Left with { Layout = BdWrappedImageLayout.Whole });
        var right = Wrapped(pair.Right with { Layout = BdWrappedImageLayout.Whole });
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Top;
        var grid = new Grid { Children = { left, right } };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Place(double column)
        {
            var beside = column >= BdWrappedImageLayout.CollapseBelow;
            left.HorizontalAlignment = beside ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            right.HorizontalAlignment = beside ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
            left.Width = beside ? column * pair.Left.Layout.Share - BdWrappedImageLayout.RowGap / 2 : double.NaN;
            right.Width = beside ? column * pair.Right.Layout.Share - BdWrappedImageLayout.RowGap / 2 : double.NaN;
            Grid.SetRow(right, beside ? 0 : 1);
            right.Margin = new Thickness(0, beside ? 0 : 12, 0, 0);
        }

        grid.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) Place(e.NewSize.Width);
        };
        return grid;
    }

    /// <summary>A block that sits beside a picture, as text the picture's control can wrap.</summary>
    private Block Flow(PostBlock block)
    {
        switch (block)
        {
            case PostBlock.Heading heading:
                var title = Lines(heading.Text);
                title.FontSize = heading.Level <= 2 ? 20 : 16;
                title.FontWeight = FontWeights.SemiBold;
                title.LineHeight = double.NaN;
                AutomationProperties.SetHeadingLevel(
                    title, heading.Level <= 2 ? AutomationHeadingLevel.Level2 : AutomationHeadingLevel.Level3);
                return title;
            case PostBlock.Paragraph paragraph:
                return Lines(paragraph.Text);
            case PostBlock.Caption caption:
                var words = Lines(caption.Text);
                words.FontSize = 12;
                words.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
                return words;
            case PostBlock.ItemList list:
                return Items(list);
            default:
                return new BlockUIContainer(View(block));
        }
    }

    private Paragraph Lines(IReadOnlyList<PostRun> runs)
    {
        var paragraph = new Paragraph { LineHeight = 22, Margin = new Thickness(0) };
        foreach (var run in runs) paragraph.Inlines.Add(Styled(run, lineBreaks: true));
        return paragraph;
    }

    /// <summary>A list beside a picture. Each marker is written at the start of its line, as in a
    /// list without a picture: Windows draws a List's own markers at the column's edge, which is
    /// under a picture on the left.</summary>
    private System.Windows.Documents.Section Items(PostBlock.ItemList list)
    {
        var lines = new System.Windows.Documents.Section { Margin = new Thickness(0) };
        foreach (var item in list.Items)
        {
            var line = Lines(item.Text);
            // An empty marker carries on the item above, so it lines up with that item's words.
            line.Margin = new Thickness(item.Depth * 24 + (item.Marker.Length == 0 ? 24 : 0), 4, 0, 0);
            if (item.Marker.Length > 0)
            {
                var marker = new Run(item.Marker + "\u2002");
                if (line.Inlines.FirstInline is { } first) line.Inlines.InsertBefore(first, marker);
                else line.Inlines.Add(marker);
            }

            lines.Blocks.Add(line);
        }

        return lines;
    }

    private FrameworkElement View(PostBlock block)
    {
        switch (block)
        {
            case PostBlock.Heading heading:
                var title = Words(heading.Text);
                title.FontSize = heading.Level <= 2 ? 20 : 16;
                title.FontWeight = FontWeights.SemiBold;
                title.LineHeight = double.NaN;
                AutomationProperties.SetHeadingLevel(
                    title, heading.Level <= 2 ? AutomationHeadingLevel.Level2 : AutomationHeadingLevel.Level3);
                return title;
            case PostBlock.Paragraph paragraph:
                return Words(paragraph.Text);
            case PostBlock.Quote quote:
                var line = new Border { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(16, 4, 0, 4), Child = Words(quote.Text) };
                line.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
                return line;
            case PostBlock.ItemList list:
                var items = new StackPanel();
                foreach (var item in list.Items) items.Children.Add(Item(item));
                return items;
            case PostBlock.Code code:
                var box = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12),
                    Child = new TextBlock { Text = code.Text, FontFamily = Mono, TextWrapping = TextWrapping.Wrap },
                };
                box.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
                return box;
            case PostBlock.Image image:
                var picture = new WebImage
                {
                    Url = image.Url,
                    ShownWidth = 680,
                    MaxHeight = 480,
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                AutomationProperties.SetName(picture, image.Alt);
                return picture;
            case PostBlock.Caption caption:
                var words = Words(caption.Text);
                words.FontSize = 12;
                words.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                return words;
            case PostBlock.Table table:
                return Table(table);
            default:
                var rule = new Border { Height = 1 };
                rule.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
                return rule;
        }
    }

    private DockPanel Item(PostListItem item)
    {
        var row = new DockPanel { Margin = new Thickness(item.Depth * 24, 2, 0, 2) };
        var marker = new TextBlock { Text = item.Marker, MinWidth = 24, LineHeight = 22 };
        DockPanel.SetDock(marker, Dock.Left);
        row.Children.Add(marker);
        row.Children.Add(Words(item.Text));
        return row;
    }

    /// <summary>Scrolls sideways by itself when it's wider than the post.</summary>
    private Sideways Table(PostBlock.Table table)
    {
        var grid = new Grid();
        for (var column = 0; column < table.Rows.Select(row => row.Cells.Count).DefaultIfEmpty(0).Max(); column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        foreach (var (at, row) in table.Rows.Index())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            foreach (var (column, cell) in row.Cells.Index())
            {
                var words = Words(cell);
                words.MaxWidth = 280;
                if (row.IsHeader) words.FontWeight = FontWeights.SemiBold;
                var box = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 8, 20, 8), Child = words };
                box.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
                Grid.SetRow(box, at);
                Grid.SetColumn(box, column);
                grid.Children.Add(box);
            }
        }

        return new Sideways
        {
            Content = grid,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = true,
        };
    }

    /// <summary>Leaves the mouse wheel to the post: a plain ScrollViewer keeps it, and the page
    /// would stop wherever a table passed under the pointer.</summary>
    private sealed class Sideways : ScrollViewer
    {
        public Sideways() => SetResourceReference(StyleProperty, typeof(ScrollViewer));

        protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
        {
        }
    }

    private TextBlock Words(IReadOnlyList<PostRun> runs)
    {
        var words = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
        foreach (var run in runs) words.Inlines.Add(Styled(run, lineBreaks: false));
        return words;
    }

    /// <param name="lineBreaks">Turn line breaks into Windows' own, as text in a document needs.</param>
    private Inline Styled(PostRun run, bool lineBreaks)
    {
        Inline inline;
        if (lineBreaks && run.Text.Contains('\n'))
        {
            var lines = new Span();
            foreach (var (at, line) in run.Text.Split('\n').Index())
            {
                if (at > 0) lines.Inlines.Add(new LineBreak());
                if (line.Length > 0) lines.Inlines.Add(Look(new Run(line), run));
            }

            inline = lines;
        }
        else
        {
            inline = Look(new Run(run.Text), run);
        }

        if (run.Link is not { } link) return inline;
        var opens = new Hyperlink(inline) { ToolTip = link };
        opens.Click += (_, _) => (DataContext as PostScreen)?.OpenLink(link);
        return opens;
    }

    private static Run Look(Run words, PostRun run)
    {
        if (run.Bold) words.FontWeight = FontWeights.SemiBold;
        if (run.Italic) words.FontStyle = FontStyles.Italic;
        if (run.Code) words.FontFamily = Mono;
        if (run.Strike) words.TextDecorations = TextDecorations.Strikethrough;
        return words;
    }
}
