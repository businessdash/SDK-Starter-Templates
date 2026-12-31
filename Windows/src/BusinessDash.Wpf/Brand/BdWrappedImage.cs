using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace BusinessDash.Wpf;

/// <summary>
/// A picture with text wrapped around it: beside the picture first, then the full
/// width once it's past the bottom.
/// </summary>
/// <example><code>
/// &lt;bd:BdWrappedImage Size="Half" Side="Right" Text="We bake from four in the morning…"&gt;
///   &lt;bd:BdWrappedImage.Picture&gt;
///     &lt;Image Source="oven.jpg" Stretch="Uniform" AutomationProperties.Name="Our oven" /&gt;
///   &lt;/bd:BdWrappedImage.Picture&gt;
/// &lt;/bd:BdWrappedImage&gt;
/// </code></example>
/// <remarks>
/// <para>
/// In a column narrower than <see cref="CollapseBelow"/> the picture takes the
/// whole width and the text goes under it. A centered or full-width picture has
/// the text under it at any width.
/// </para>
/// <para>
/// WPF wraps the words itself, line by line, so the text can be one string in
/// <see cref="Text"/>, or paragraphs, headings and lists of your own in
/// <see cref="Blocks"/>, with links. The picture is its share of the column wide
/// and as tall as that makes it: an <c>Image</c> with <c>Stretch="Uniform"</c>
/// does that. The words take the control's font, size and color.
/// </para>
/// </remarks>
public class BdWrappedImage : ContentControl
{
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(
        nameof(Picture), typeof(UIElement), typeof(BdWrappedImage),
        new PropertyMetadata(null, (view, e) => ((BdWrappedImage)view).Show((UIElement?)e.NewValue)));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(BdWrappedImage),
        new PropertyMetadata(null, (view, _) => ((BdWrappedImage)view).Fill()));

    public static readonly DependencyProperty SizeProperty = Layout(nameof(Size), BdWrappedImageSize.Half);
    public static readonly DependencyProperty SideProperty = Layout(nameof(Side), BdWrappedImageSide.Right);
    public static readonly DependencyProperty CollapseBelowProperty = Layout(nameof(CollapseBelow), BdWrappedImageLayout.CollapseBelow);

    // The web's spacing: 0.4rem above a picture the text wraps around, 1.75rem beside it, 1.25rem below.
    private const double Above = 6;
    private const double Gap = 28;
    private const double Below = 20;

    private readonly Border _frame = new();
    private readonly Border _top = new();
    private readonly FlowDocument _document = new()
    {
        PagePadding = new Thickness(0),
        TextAlignment = TextAlignment.Left,
        // One column, however wide the window.
        ColumnWidth = 100_000,
    };

    private readonly FlowDocumentScrollViewer _viewer;
    private readonly BlockUIContainer _floating = new() { Margin = new Thickness(0), Padding = new Thickness(0) };
    private readonly Floater _floater;

    /// <summary>Made to hold the picture when the text doesn't start with a paragraph.</summary>
    private Paragraph? _anchor;
    private bool _wraps;
    private bool _placed;

    public BdWrappedImage()
    {
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        foreach (var (words, control) in new[]
        {
            (FlowDocument.FontFamilyProperty, FontFamilyProperty),
            (FlowDocument.FontSizeProperty, FontSizeProperty),
            (FlowDocument.ForegroundProperty, ForegroundProperty),
        })
        {
            _document.SetBinding(words, new Binding { Path = new PropertyPath(control), Source = this });
        }

        _viewer = new FlowDocumentScrollViewer
        {
            Document = _document,
            // As tall as its text: the page around it scrolls.
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsToolBarVisible = false,
            IsSelectionEnabled = false,
            MinZoom = 100,
            MaxZoom = 100,
            Focusable = false,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
        };
        _viewer.PreviewMouseWheel += PassWheelOn;
        _floater = new Floater(_floating) { Padding = new Thickness(0) };
        Content = new StackPanel { Children = { _top, _viewer } };
        Blocks.CollectionChanged += (_, _) => Fill();
        _frame.SizeChanged += (_, _) => Reserve();
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) Place();
        };
        Fill();
    }

    private static DependencyProperty Layout<T>(string name, T fallback) => DependencyProperty.Register(
        name, typeof(T), typeof(BdWrappedImage), new PropertyMetadata(fallback, (view, _) => ((BdWrappedImage)view).Place()));

    /// <summary>The picture, such as an <c>Image</c>. Give it a name for screen readers.</summary>
    public UIElement? Picture
    {
        get => (UIElement?)GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    /// <summary>The words, in one style. A blank line starts a new paragraph. <see cref="Blocks"/> wins over it.</summary>
    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Paragraphs, headings and lists of your own, in place of <see cref="Text"/>.</summary>
    public ObservableCollection<Block> Blocks { get; } = [];

    /// <summary>How much of the column it takes, from a quarter to the full width. Half unless told otherwise.</summary>
    public BdWrappedImageSize Size
    {
        get => (BdWrappedImageSize)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>Left or right with the text beside it, or centered with the text under it. Right unless told otherwise.</summary>
    public BdWrappedImageSide Side
    {
        get => (BdWrappedImageSide)GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    /// <summary>Below this width the picture takes the whole column. 544 unless told otherwise.</summary>
    public double CollapseBelow
    {
        get => (double)GetValue(CollapseBelowProperty);
        set => SetValue(CollapseBelowProperty, value);
    }

    private void Show(UIElement? picture)
    {
        _frame.Child = picture;
        Place();
    }

    /// <summary>The words in the document, then the picture where it goes.</summary>
    private void Fill()
    {
        Unplace();
        _document.Blocks.Clear();
        if (Blocks.Count > 0)
        {
            foreach (var block in Blocks) _document.Blocks.Add(block);
        }
        else
        {
            foreach (var (at, words) in (Text ?? "").Replace("\r\n", "\n").Split("\n\n").Where(words => words.Trim().Length > 0).Index())
            {
                var paragraph = new Paragraph { Margin = new Thickness(0, at == 0 ? 0 : 12, 0, 0) };
                foreach (var (line, part) in words.Trim('\n').Split('\n').Index())
                {
                    if (line > 0) paragraph.Inlines.Add(new LineBreak());
                    paragraph.Inlines.Add(new Run(part));
                }

                _document.Blocks.Add(paragraph);
            }
        }

        _viewer.Visibility = _document.Blocks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Place();
    }

    /// <summary>Puts the picture beside the text or above it, at its width for the column as it is now.</summary>
    private void Place()
    {
        var fit = new BdWrappedImageLayout(Size, Side).Fit(ActualWidth, CollapseBelow);
        var text = _document.Blocks.Count > 0;
        var wraps = fit.Wraps && text && Picture is not null;
        _frame.Width = fit.Width > 0 ? fit.Width : double.NaN;
        if (wraps)
        {
            _top.Margin = new Thickness(0);
            _frame.HorizontalAlignment = HorizontalAlignment.Stretch;
            _floater.Width = fit.Width;
            _floater.HorizontalAlignment = fit.Side == BdWrappedImageSide.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _floater.Margin = fit.Side == BdWrappedImageSide.Left
                ? new Thickness(0, Above, Gap, Below)
                : new Thickness(Gap, Above, 0, Below);
        }
        else
        {
            // With nothing to wrap, a picture on a side stays on its side.
            _frame.HorizontalAlignment = fit.Side switch
            {
                BdWrappedImageSide.Left => HorizontalAlignment.Left,
                BdWrappedImageSide.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center,
            };
            _top.Margin = new Thickness(0, 0, 0, text && Picture is not null ? Below : 0);
        }

        if (!_placed || wraps != _wraps)
        {
            Unplace();
            if (wraps)
            {
                _floating.Child = _frame;
                var paragraph = Lead(_document.Blocks.FirstBlock) ?? Anchor();
                if (paragraph.Inlines.FirstInline is { } first) paragraph.Inlines.InsertBefore(first, _floater);
                else paragraph.Inlines.Add(_floater);
            }
            else
            {
                _top.Child = _frame;
            }

            _wraps = wraps;
            _placed = true;
        }

        Reserve();
    }

    /// <summary>Takes the picture out of wherever it is, and the floater out of the text.</summary>
    private void Unplace()
    {
        if (_floater.Parent is Paragraph holder) holder.Inlines.Remove(_floater);
        if (_anchor is { } anchor && anchor.Parent == _document) _document.Blocks.Remove(anchor);
        _anchor = null;
        _floating.Child = null;
        _top.Child = null;
        _placed = false;
    }

    /// <summary>The paragraph the text starts with, inside a section or a list as well.</summary>
    private static Paragraph? Lead(Block? block) => block switch
    {
        Paragraph paragraph => paragraph,
        Section section => Lead(section.Blocks.FirstBlock),
        List list => Lead(list.ListItems.FirstListItem?.Blocks.FirstBlock),
        _ => null,
    };

    /// <summary>A paragraph with no height, for text that starts with a table or a control.</summary>
    private Paragraph Anchor()
    {
        _anchor = new Paragraph
        {
            Margin = new Thickness(0),
            Padding = new Thickness(0),
            LineHeight = 0.01,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        _document.Blocks.InsertBefore(_document.Blocks.FirstBlock, _anchor);
        return _anchor;
    }

    /// <summary>Room for the whole picture, even beside a line or two of text.</summary>
    private void Reserve() => _viewer.MinHeight = _wraps ? _frame.ActualHeight + Above + Below : 0;

    /// <summary>The text doesn't scroll by itself: the wheel goes to the page around it.</summary>
    private void PassWheelOn(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;
        RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }
}
