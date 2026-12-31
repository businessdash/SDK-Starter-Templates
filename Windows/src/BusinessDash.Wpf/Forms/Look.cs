using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BusinessDash.Forms;
using BusinessDash.SignIn;

namespace BusinessDash.Wpf;

/// <summary>
/// The keys of WPF's Fluent theme that forms and quizzes are drawn with. They
/// change with light, dark and high contrast by themselves. Put a brush under
/// one of these in a control's Resources to change that color in it alone.
/// </summary>
internal static class Theme
{
    internal const string Text = "TextFillColorPrimaryBrush";
    internal const string Quiet = "TextFillColorSecondaryBrush";
    internal const string Accent = "AccentFillColorDefaultBrush";
    internal const string AccentText = "AccentTextFillColorPrimaryBrush";
    internal const string OnAccent = "TextOnAccentFillColorPrimaryBrush";
    internal const string Card = "CardBackgroundFillColorDefaultBrush";
    internal const string Line = "ControlStrongStrokeColorDefaultBrush";
    internal const string Panel = "SolidBackgroundFillColorBaseBrush";
    internal const string Bad = "SystemFillColorCriticalBrush";
    internal const string Good = "SystemFillColorSuccessBrush";
    internal const string Partly = "SystemFillColorCautionBrush";
    internal const string Waiting = "SystemFillColorAttentionBrush";

    /// <summary>
    /// An app that doesn't use the Fluent theme has none of these: give
    /// <paramref name="root"/> the Windows colors under the same names.
    /// </summary>
    internal static void Adopt(FrameworkElement root)
    {
        root.Resources.Clear();
        if (root.TryFindResource(Text) is not null) return;
        var window = SystemColors.WindowColor;
        var behind = new BdColor(window.R, window.G, window.B);
        // A color the app set itself stays.
        void Add(string key, Brush brush)
        {
            if (root.TryFindResource(key) is null) root.Resources[key] = brush;
        }

        // High contrast has no red or green: the words and marks say it there.
        void Tone(string key, BdColor color)
        {
            var legible = color.Legible(behind, 4.5);
            var brush = new SolidColorBrush(Color.FromRgb(legible.R, legible.G, legible.B));
            brush.Freeze();
            Add(key, SystemParameters.HighContrast ? SystemColors.WindowTextBrush : brush);
        }

        Add(Text, SystemColors.WindowTextBrush);
        Add(Quiet, SystemParameters.HighContrast ? SystemColors.WindowTextBrush : SystemColors.GrayTextBrush);
        Add(Accent, SystemColors.HighlightBrush);
        Add(AccentText, SystemColors.HotTrackBrush);
        Add(OnAccent, SystemColors.HighlightTextBrush);
        Add(Card, SystemColors.WindowBrush);
        Add(Line, SystemParameters.HighContrast ? SystemColors.WindowTextBrush : SystemColors.ControlDarkBrush);
        Add(Panel, SystemColors.WindowBrush);
        Tone(Bad, new BdColor(196, 43, 28));
        Tone(Good, new BdColor(15, 123, 15));
        Tone(Partly, new BdColor(157, 93, 0));
        Tone(Waiting, new BdColor(0, 95, 184));
    }
}

/// <summary>Small pieces every form and quiz control is made of.</summary>
internal static class Look
{
    internal const double Gap = 8;
    internal static readonly CornerRadius Corner = new(6);

    /// <summary>Follow a theme brush.</summary>
    internal static T Paint<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    internal static T With<T>(this T panel, params UIElement?[] children) where T : Panel
    {
        foreach (var child in children)
        {
            if (child is not null) panel.Children.Add(child);
        }

        return panel;
    }

    internal static T Below<T>(this T element, double gap) where T : FrameworkElement
    {
        element.Margin = new Thickness(element.Margin.Left, gap, element.Margin.Right, element.Margin.Bottom);
        return element;
    }

    internal static T Named<T>(this T element, string name) where T : DependencyObject
    {
        AutomationProperties.SetName(element, name);
        return element;
    }

    /// <summary>Words that wrap. <paramref name="size"/> is a multiple of the form's own text size.</summary>
    internal static TextBlock Text(string? text, string? color = null, double size = 1, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text ?? "", TextWrapping = TextWrapping.Wrap };
        if (color is not null) block.Paint(TextBlock.ForegroundProperty, color);
        if (weight is { } heavy) block.FontWeight = heavy;
        if (size != 1)
        {
            // A multiple of the text size around it, so larger text makes larger headings.
            block.SetBinding(TextBlock.FontSizeProperty, new Binding
            {
                Path = new PropertyPath(TextElement.FontSizeProperty),
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(FormRoot), 1),
                Converter = Times.Instance,
                ConverterParameter = size,
            });
        }

        return block;
    }

    internal static IValueConverter Multiple => Times.Instance;

    private sealed class Times : IValueConverter
    {
        internal static readonly Times Instance = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (double)value * (double)parameter;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    internal static TextBlock Heading(string? text, double size, AutomationHeadingLevel level)
    {
        var block = Text(text, size: size, weight: FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(block, level);
        return block;
    }

    /// <summary>A line that shows only when it has something to say, and is read out when that changes.</summary>
    internal static TextBlock Live(string color, bool urgent = false, double size = 1)
    {
        var block = Text(null, color, size);
        block.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(block, urgent ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        return block;
    }

    internal static void Say(this TextBlock line, string? words)
    {
        line.ShowIf(!string.IsNullOrEmpty(words));
        if (line.Text == (words ?? "")) return;
        line.Text = words ?? "";
        if (line.Text.Length > 0) line.ReadOut();
    }

    /// <summary>Tell a screen reader the line changed.</summary>
    internal static void ReadOut(this UIElement line)
    {
        if (AutomationProperties.GetLiveSetting(line) == AutomationLiveSetting.Off) return;
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        UIElementAutomationPeer.CreatePeerForElement(line)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal static void ShowIf(this UIElement element, bool shows) =>
        element.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;

    internal static Border Card(UIElement child, double padding = 16) => new Border
    {
        Child = child, Padding = new Thickness(padding), CornerRadius = Corner, BorderThickness = new Thickness(1),
    }.Paint(Border.BackgroundProperty, Theme.Card).Paint(Border.BorderBrushProperty, Theme.Line);

    /// <summary>A button that isn't the main one. Its words wrap.</summary>
    internal static Button Button(object content, Action click)
    {
        var button = new Button
        {
            Content = content is string text ? Text(text) : content,
            MinHeight = 36, MinWidth = BdColumns.Target, Padding = new Thickness(14, 6, 14, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        if (content is string name) button.Named(name);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>The main button, in the theme's accent when it has one.</summary>
    internal static Button MainButton(object content, Action click)
    {
        var button = Button(content, click);
        button.FontWeight = FontWeights.SemiBold;
        button.Loaded += (_, _) =>
        {
            if (button.TryFindResource("AccentButtonStyle") is Style) button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        };
        return button;
    }

    /// <summary>Draws a radio button or check box as a button that stays in. It's still announced as what it is.</summary>
    internal static T AsToggle<T>(this T button) where T : ToggleButton
    {
        button.SetResourceReference(FrameworkElement.StyleProperty, typeof(ToggleButton));
        button.MinHeight = 36;
        button.MinWidth = BdColumns.Target;
        button.Padding = new Thickness(12, 5, 12, 5);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        return button;
    }

    /// <summary>Focus the first thing in it that takes focus, once it's on screen.</summary>
    internal static void FocusFirst(this FrameworkElement element) => element.Dispatcher.BeginInvoke(
        DispatcherPriority.Input, () => element.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));

    /// <summary>
    /// The wheel over a closed list, a date or a slider scrolls the page: it
    /// must not change an answer the visitor is only passing over.
    /// </summary>
    internal static void ScrollsThePage(this Control control) => control.PreviewMouseWheel += (_, e) =>
    {
        if (control is ComboBox { IsDropDownOpen: true } or DatePicker { IsDropDownOpen: true }) return;
        e.Handled = true;
        (VisualTreeHelper.GetParent(control) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent, Source = control,
        });
    };

    /// <summary>Open a web page, a mail or a phone number in the app Windows uses for it. Anything else is ignored.</summary>
    internal static void Open(string link)
    {
        if (BdHtml.SafeLink(link) is not { } safe) return;
        // Off the UI thread: starting a browser can take seconds.
        _ = Task.Run(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Nothing on this computer opens it.
            }
        });
    }

    internal static Hyperlink Link(Inline words, string link)
    {
        var hyperlink = new Hyperlink(words) { ToolTip = link };
        hyperlink.Click += (_, _) => Open(link);
        return hyperlink;
    }
}

/// <summary>What everything in a form or quiz sits in: its text size and colors come from here.</summary>
internal sealed class FormRoot : ContentControl
{
    private readonly StackPanel _page = new() { MaxWidth = BdColumns.MaxWidth };
    private readonly ScrollViewer? _scroller;

    internal FormRoot(bool scrolls)
    {
        Focusable = false;
        this.Paint(ForegroundProperty, Theme.Text);
        var room = new Border { Child = _page };
        SizeChanged += (_, e) => room.Padding = new Thickness(scrolls ? BdColumns.Padding(e.NewSize.Width) : 0);
        if (scrolls)
        {
            _scroller = new ScrollViewer
            {
                Content = room, Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
        }

        Content = (UIElement?)_scroller ?? room;
        // Not a default button: that would act on Enter pressed anywhere in the
        // window. A button, link or box of several lines has used it by now.
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Enter is null) return;
            e.Handled = true;
            Enter();
        };
        Loaded += (_, _) =>
        {
            Theme.Adopt(this);
            SystemParameters.StaticPropertyChanged += OnSystemChanged;
        };
        Unloaded += (_, _) => SystemParameters.StaticPropertyChanged -= OnSystemChanged;
    }

    /// <summary>What Enter does: the main button's job.</summary>
    internal Action? Enter { get; set; }

    /// <summary>What's on the page. One thing below another, never wider than reads well.</summary>
    internal void Show(params UIElement[] parts)
    {
        Enter = null;
        _page.Children.Clear();
        _page.With(parts);
    }

    internal void ToTop()
    {
        if (_scroller is not null) _scroller.ScrollToTop();
        // Its first line, in whatever it's inside that scrolls.
        else _page.BringIntoView(new Rect(0, 0, 1, 1));
    }

    private void OnSystemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) Theme.Adopt(this);
    }
}

/// <summary>Parts read out as one named thing: the choices of a question, the boxes of an address.</summary>
internal sealed class FieldGroup : ContentControl
{
    internal FieldGroup(UIElement child)
    {
        Focusable = false;
        Content = child;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(FieldGroup owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(FieldGroup);
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}

/// <summary>
/// Equal columns that stack when they don't fit in the space this panel gets.
/// <see cref="BdColumns"/> decides how many.
/// </summary>
internal sealed class Columns(double minColumn, int wanted = int.MaxValue, bool even = false) : Panel
{
    private const double UsualText = 14;

    private int _columns = 1;

    private List<UIElement> Shown => InternalChildren.Cast<UIElement>().Where(child => child.Visibility != Visibility.Collapsed).ToList();

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown;
        var cells = Math.Min(shown.Count, wanted);
        var scale = TextElement.GetFontSize(this) / UsualText;
        _columns = even
            ? BdColumns.Even(availableSize.Width, cells, minColumn, Look.Gap, scale)
            : BdColumns.Fit(availableSize.Width, cells, minColumn, Look.Gap, scale);
        var bounded = double.IsFinite(availableSize.Width);
        var each = bounded ? Column(availableSize.Width) : double.PositiveInfinity;
        foreach (var child in shown) child.Measure(new Size(each, double.PositiveInfinity));
        var widest = shown.Count == 0 ? 0 : shown.Max(child => child.DesiredSize.Width);
        return new Size(
            bounded ? availableSize.Width : widest * _columns + Look.Gap * (_columns - 1),
            Rows(shown).Sum() + Look.Gap * Math.Max(Rows(shown).Count - 1, 0));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown;
        var rows = Rows(shown);
        var each = Column(finalSize.Width);
        var top = 0.0;
        foreach (var (row, height) in rows.Index())
        {
            foreach (var (column, child) in shown.Skip(row * _columns).Take(_columns).Index())
            {
                child.Arrange(new Rect(column * (each + Look.Gap), top, each, height));
            }

            top += height + Look.Gap;
        }

        return finalSize;
    }

    private double Column(double width) => Math.Max((width - Look.Gap * (_columns - 1)) / _columns, 0);

    private List<double> Rows(List<UIElement> shown) => shown.Chunk(_columns).Select(row => row.Max(child => child.DesiredSize.Height)).ToList();
}

/// <summary>Things in a row that go on to the next line when there's no more room, with the same space between them.</summary>
internal sealed class Flow : WrapPanel
{
    internal Flow() => Margin = new Thickness(0, 0, -Look.Gap, -Look.Gap);

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        if (visualAdded is FrameworkElement added) added.Margin = new Thickness(0, 0, Look.Gap, Look.Gap);
    }
}
