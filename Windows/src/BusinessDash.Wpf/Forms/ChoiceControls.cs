using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

internal static partial class FieldControls
{
    /// <summary>A drop-down list of words. Its first line, when there's a hint, clears it.</summary>
    /// <param name="startAt">Where the list opens while nothing is picked.</param>
    internal static ComboBox Drop(
        BdFieldContext field, IReadOnlyList<BdOption> options, string? hint, Func<string> read, Action<string> write, string? part = null, string? startAt = null)
    {
        var box = Drop(options, hint, read, write, startAt);
        field.OnChange(() => Select(box, options, hint, read()));
        return field.MarkErrors(field.Describe(box, part));
    }

    private static void Select(ComboBox box, IReadOnlyList<BdOption> options, string? hint, string value)
    {
        var index = options.Index().Where(option => option.Item.Value == value).Select(option => option.Index).DefaultIfEmpty(-1).First();
        box.SelectedIndex = hint is null ? index : index + 1;
    }

    private static readonly DataTemplate Wrapping = MakeWrapping();

    /// <summary>A list's words go on to the next line instead of being cut off.</summary>
    private static DataTemplate MakeWrapping()
    {
        var words = new FrameworkElementFactory(typeof(TextBlock));
        words.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        words.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        var template = new DataTemplate { VisualTree = words };
        template.Seal();
        return template;
    }

    internal static ComboBox Drop(IReadOnlyList<BdOption> options, string? hint, Func<string> read, Action<string> write, string? startAt = null)
    {
        var box = new ComboBox { MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
        box.ItemTemplate = Wrapping;
        if (hint is not null) box.Items.Add(hint);
        foreach (var option in options) box.Items.Add(option.Label);
        Select(box, options, hint, read());
        box.SelectionChanged += (_, _) =>
        {
            var picked = options.ElementAtOrDefault(box.SelectedIndex - (hint is null ? 0 : 1))?.Value ?? "";
            if (picked != read()) write(picked);
        };
        box.ScrollsThePage();
        if (startAt is not null)
        {
            box.DropDownOpened += (_, _) => box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (read().Length > 0) return;
                var index = options.TakeWhile(option => string.CompareOrdinal(option.Value, startAt) < 0).Count() + (hint is null ? 0 : 1);
                (box.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement)?.BringIntoView();
            });
        }

        return box;
    }

    /// <summary>
    /// One choice in a list: a check box where several can be picked, a radio
    /// button where one can. The model decides what's on.
    /// </summary>
    /// <param name="unpicks">Picking the one that's on takes it off again.</param>
    internal static T Choice<T>(T button, Func<bool> on, Action pick, bool unpicks = false) where T : ToggleButton
    {
        var changed = false;
        button.IsChecked = on();
        button.MinHeight = Math.Max(button.MinHeight, BdColumns.Target);
        button.VerticalContentAlignment = VerticalAlignment.Center;
        // Checked, not Click: a screen reader picks without one.
        button.Checked += (_, _) =>
        {
            // Turned on by drawing what the model already says.
            if (on()) return;
            changed = true;
            // A click's own event comes right after this one, and must not take the pick back.
            button.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => changed = false);
            pick();
        };
        if (button is RadioButton)
        {
            // Being unchecked is the group's doing when another is picked.
            button.Click += (_, _) =>
            {
                if (unpicks && !changed) pick();
            };
        }
        else
        {
            button.Unchecked += (_, _) =>
            {
                if (on()) pick();
            };
        }

        return button;
    }

    private static ToggleButton NewChoice(bool multi, string group, object content) => multi
        ? new CheckBox { Content = content }
        : new RadioButton { Content = content, GroupName = group };

    /// <summary>An option's words, with its picture or icon.</summary>
    internal static FrameworkElement OptionLabel(BdOption option, string iconHost)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }.With(
            Look.Text(option.Label), string.IsNullOrEmpty(option.Detail) ? null : Look.Text(option.Detail, Theme.Quiet));
        var picture = BdFormRules.SafeHttpUrl(option.Image) is { } url ? Pictures.Web(url, 32, 32)
            : string.IsNullOrEmpty(option.Icon) ? null
            : Pictures.Icon(iconHost, option.Icon);
        if (picture is null) return words;
        picture.Margin = new Thickness(0, 0, 10, 0);
        return new DockPanel().With(picture, words);
    }

    /// <summary>A list of choices, all on the page.</summary>
    private static FrameworkElement Choices(
        BdFieldContext field, IEnumerable<BdOption> options, bool multi, Func<IReadOnlyList<string>> picked, Action<IReadOnlyList<string>> write, bool unpicks = false)
    {
        var list = new StackPanel();
        var group = Guid.NewGuid().ToString();
        foreach (var option in options)
        {
            bool On() => picked().Contains(option.Value);
            var button = Choice(NewChoice(multi, group, OptionLabel(option, field.Host.IconHost)), On, () =>
            {
                write(multi ? BdOption.Toggle(picked(), option.Value) : On() ? [] : [option.Value]);
                field.Commit();
            }, unpicks).Named(option.Label);
            if (option.Detail is { } detail) AutomationProperties.SetHelpText(button, detail);
            field.OnChange(() => button.IsChecked = On());
            list.Children.Add(button);
        }

        return field.Group(list);
    }

    private static IReadOnlyList<string> One(string value) => value.Length > 0 ? [value] : [];

    // Select, radio, checkbox

    private static FrameworkElement Select(BdFieldContext field)
    {
        var f = field.Field;
        var options = BdOption.Of(f);
        var hint = Filled(f.Placeholder) ?? field.Strings.Select;
        var custom = f.AllowCustom == true;
        // Windows' own list finds what's typed by its first letters, so only
        // a search, a custom answer or pictures need more than it.
        return custom || BdFormRules.ShouldSearch(options.Count, f.Display) || options.Any(option => option.Icon is not null)
            ? new OptionPicker(field, options, () => One(field.Text), picked => field.Set(picked.FirstOrDefault() ?? ""), multi: false, custom, hint)
            : Drop(field, options, hint, () => field.Text, text => field.Answer(text));
    }

    private static FrameworkElement Radio(BdFieldContext field) =>
        Choices(field, BdOption.Of(field.Field), false, () => One(field.Text), picked => field.Set(picked[0]));

    private static FrameworkElement CheckBoxes(BdFieldContext field)
    {
        var f = field.Field;
        var options = BdOption.Of(f);
        IReadOnlyList<string> Picked() => field.Value?.StringArray ?? [];
        void Write(IReadOnlyList<string> picked) => field.Set(BdJson.List(picked));
        return f.Display == "dropdown" || BdFormRules.ShouldSearch(options.Count, f.Display)
            ? new OptionPicker(field, options, Picked, Write, multi: true, f.AllowCustom == true, Filled(f.Placeholder) ?? field.Strings.Select)
            : Choices(field, options, true, Picked, Write);
    }

    // Cards

    private static FrameworkElement ChoiceCards(BdFieldContext field)
    {
        var config = field.Field.ChoiceConfig;
        var multi = config?.Mode == "multi";
        IReadOnlyList<string> Picked() => multi ? field.Value?.StringArray ?? [] : One(field.Text);
        var group = Guid.NewGuid().ToString();
        var cards = new Columns(240, wanted: 2);
        foreach (var option in config?.Options ?? [])
        {
            bool On() => Picked().Contains(option.Label);
            var button = Choice(NewChoice(multi, group, CardContent(option, field.Host.IconHost)), On, () =>
            {
                if (multi) field.Answer(BdJson.List(BdOption.Toggle(Picked(), option.Label)));
                else field.Answer(On() ? "" : option.Label);
            }, unpicks: true).Named(string.Join(", ", new[] { option.Label, option.Price }.Where(text => !string.IsNullOrEmpty(text))));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (option.Description is { } description) AutomationProperties.SetHelpText(button, description);
            var parts = new StackPanel().With(button);
            if (BdFormRules.SafeHttpUrl(option.Href) is { } link)
            {
                var view = Look.Text(null).Below(8);
                view.Inlines.Add(Look.Link(new System.Windows.Documents.Run(field.Strings.View), link).Named($"{field.Strings.View} {option.Label}"));
                parts.Children.Add(view);
            }

            var card = Look.Card(parts, 12);
            field.OnChange(() =>
            {
                button.IsChecked = On();
                card.Paint(Border.BorderBrushProperty, On() ? Theme.Accent : Theme.Line);
                // The padding gives back what the thicker edge takes, so nothing moves.
                card.BorderThickness = new Thickness(On() ? 2 : 1);
                card.Padding = new Thickness(On() ? 11 : 12);
            });
            cards.Children.Add(card);
        }

        return field.Group(cards);
    }

    private static FrameworkElement CardContent(BdChoiceConfig.Option option, string iconHost)
    {
        var picture = BdFormRules.SafeHttpUrl(option.ImageUrl) is { } url ? Pictures.Web(url, 56, 56)
            : string.IsNullOrEmpty(option.Icon) ? null
            : Pictures.Icon(iconHost, option.Icon, 24, Theme.AccentText);
        if (picture is not null) picture.Margin = new Thickness(0, 0, 12, 0);
        return new DockPanel().With(picture, new StackPanel().With(
            Look.Text(option.Label, weight: FontWeights.SemiBold),
            string.IsNullOrEmpty(option.Price) ? null : Look.Text(option.Price),
            string.IsNullOrEmpty(option.Description) ? null : Look.Text(option.Description, Theme.Quiet)));
    }

    private static FrameworkElement YesNo(BdFieldContext field)
    {
        var words = Filled(field.Field.Placeholder) ?? field.Strings.YesNo;
        var box = field.Describe(new CheckBox { Content = Look.Text(words) }, Filled(field.Field.Placeholder));
        Choice(box, On, () => field.Answer(BdJson.Of(!On())));
        field.OnChange(() => box.IsChecked = On());
        return box;

        bool On() => field.Value == BdJson.True;
    }

    // Icons

    private static FrameworkElement IconSelect(BdFieldContext field)
    {
        const int most = 120;
        var config = field.Field.IconConfig;
        var strings = field.Strings;
        var host = field.Host.IconHost;
        var curated = config?.AllowedIcons ?? [];
        IReadOnlyList<string> all = curated;
        var group = Guid.NewGuid().ToString();
        var grid = new Columns(40, Math.Max(config?.Columns ?? 6, 2));
        var (searchView, search) = Box(strings.SearchIcons);
        search.Named(strings.SearchIcons);
        var shown = new Dictionary<string, RadioButton>();

        void Fill()
        {
            var wanted = BdJS.Trim(search.Text).ToLowerInvariant();
            grid.Children.Clear();
            shown.Clear();
            foreach (var name in all.Where(name => name.Contains(wanted, StringComparison.Ordinal)).Distinct().Take(most))
            {
                var button = new RadioButton { GroupName = group, Content = Pictures.Icon(host, name, 22) }.AsToggle();
                button.Padding = new Thickness(6);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                var words = name.Replace('-', ' ');
                button.ToolTip = words;
                grid.Children.Add(Choice(button, () => field.Text == name, () => field.Answer(field.Text == name ? "" : name), unpicks: true).Named(words));
                shown[name] = button;
            }
        }

        async Task LoadAsync()
        {
            all = await Pictures.IconNamesAsync(host);
            Fill();
        }

        if (curated.Count == 0) _ = LoadAsync();
        else Fill();
        search.TextChanged += (_, _) => Fill();
        var current = Look.Text(null, Theme.Quiet).Below(8);
        field.OnChange(() =>
        {
            foreach (var (name, button) in shown) button.IsChecked = field.Text == name;
            current.ShowIf(field.Text.Length > 0);
            current.Text = field.Text.Replace('-', ' ');
        });
        // Its own scroller: a hundred icons would push the rest of the form away.
        var scroller = new ScrollViewer
        {
            Content = grid, MaxHeight = 280, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        return field.Group(new StackPanel().With(
            curated.Count == 0 ? searchView : null, curated.Count == 0 ? scroller.Below(8) : scroller, current));
    }

    // Services and records

    private static FrameworkElement Services(BdFieldContext field)
    {
        var config = field.Field.ServiceConfig;
        var strings = field.Strings;
        return Choices(
            field,
            (config?.Options ?? []).Select(option => new BdOption(option.Id, option.Title, Detail: option.EstimatedHours is { } hours and > 0
                ? $"{BdJS.String(hours)} {(hours == 1 ? strings.Hour : strings.Hours)}"
                : null)),
            config?.Multi != false,
            () => field.Value?.StringArray ?? [],
            picked => field.Set(BdJson.List(picked)),
            unpicks: true);
    }

    private static FrameworkElement Collection(BdFieldContext field)
    {
        var f = field.Field;
        var multi = f.CollectionSelectConfig?.Multi == true;
        IReadOnlyList<string> Picked() => multi ? field.Value?.StringArray ?? [] : One(field.Text);
        void Write(IReadOnlyList<string> picked) => field.Set(multi ? BdJson.List(picked) : picked.FirstOrDefault() ?? "");
        return Loading(
            field,
            () => field.Form.State.CollectionOptions.GetValueOrDefault(f.Id),
            _ => field.Form.LoadCollectionOptionsAsync(f.Id),
            field.Strings.LoadingOptions,
            (records, inner) =>
            {
                var options = records.Select(record => new BdOption(record.Value, record.Label, record.Image)).ToList();
                return BdFormRules.ShouldSearch(options.Count, f.Display)
                    ? new OptionPicker(inner, options, Picked, Write, multi, custom: false, Filled(f.Placeholder) ?? field.Strings.Select)
                    : Choices(inner, options, multi, Picked, Write, unpicks: true);
            });
    }

    /// <summary>
    /// Something BD has to send first: a line while it's on its way, a retry
    /// when it doesn't come, and then the control.
    /// </summary>
    private static FrameworkElement Loading<T>(
        BdFieldContext field, Func<BdLoadState<T>?> read, Func<bool, Task> load, string words, Func<IReadOnlyList<T>, BdFieldContext, FrameworkElement> show)
    {
        var place = new Border();
        BdLoadState<T>? shown = null;
        BdFieldContext? inner = null;
        // Not while the form is being drawn: loading changes the form.
        RoutedEventHandler? first = null;
        first = (_, _) =>
        {
            place.Loaded -= first;
            _ = load(false);
        };
        place.Loaded += first;
        field.OnChange(() =>
        {
            var state = read();
            if (state is not null && ReferenceEquals(state, shown))
            {
                inner?.Draw();
                return;
            }

            shown = state;
            // Drawn with the rest while it's there, and forgotten when it's replaced.
            inner = null;
            switch (state?.Status)
            {
                case BdLoadStatus.Ready:
                    inner = new BdFieldContext(field.Field, field.Path, field.Host);
                    place.Child = show(state.Items, inner);
                    break;
                case BdLoadStatus.Failed:
                    var problem = Look.Live(Theme.Bad);
                    place.Child = new StackPanel().With(problem, Look.Button(field.Strings.Retry, () => _ = load(true)).Below(8));
                    problem.Say(state.Error);
                    break;
                default:
                    place.Child = new StackPanel().With(
                        Look.Text(words, Theme.Quiet), new ProgressBar { IsIndeterminate = true, Height = 4 }.Named(words).Below(8));
                    break;
            }
        });
        return place;
    }

    // Color

    private static FrameworkElement ColorPicker(BdFieldContext field)
    {
        var strings = field.Strings;
        var swatches = new Flow();
        var group = Guid.NewGuid().ToString();
        foreach (var hex in (field.Field.Options ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            bool On() => hex.Equals(field.Text, StringComparison.OrdinalIgnoreCase);
            var mark = Look.Text("✓", weight: FontWeights.Bold);
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            mark.VerticalAlignment = VerticalAlignment.Center;
            mark.Foreground = Brush(BdHex.Parse(hex)?.Foreground);
            var dot = new Ellipse { Width = 28, Height = 28, Fill = Brush(BdHex.Parse(hex)), StrokeThickness = 1 }.Paint(Shape.StrokeProperty, Theme.Line);
            var button = new RadioButton { GroupName = group, Content = new Grid().With(dot, mark) }.AsToggle();
            button.Padding = new Thickness(5);
            button.ToolTip = hex;
            Choice(button, On, () => field.Answer(hex)).Named(hex);
            field.OnChange(() =>
            {
                button.IsChecked = On();
                mark.ShowIf(On());
            });
            swatches.Children.Add(button);
        }

        // Windows has no color picker for WPF: the code, with what it looks like beside it.
        var preview = new Border { Width = 36, CornerRadius = Look.Corner, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) }
            .Paint(Border.BorderBrushProperty, Theme.Line);
        field.OnChange(() => preview.Background = Brush(BdHex.Parse(field.Text)));
        var custom = Box(
            field, () => field.Text,
            text => field.Set(BdHex.Parse(text) is { } color ? BdHex.Text(color) : text),
            "#3B82F6", strings.HexColor,
            clean: text => string.Concat(text.Where(c => c == '#' || char.IsAsciiHexDigit(c)).Take(7)),
            same: text => text == field.Text || (BdHex.Parse(text) is { } color && color == BdHex.Parse(field.Text))).View;
        return field.Group(new StackPanel().With(
            swatches.Children.Count > 0 ? swatches : null, Labelled(strings.CustomColor, new DockPanel().With(preview, custom)).Below(8)));
    }

    private static SolidColorBrush? Brush(SignIn.BdColor? color)
    {
        if (color is not { } c) return null;
        var brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    // Slider, ratings, stepper

    private static FrameworkElement Slider(BdFieldContext field)
    {
        var scale = BdSliderScale.Of(field.Field.SliderConfig);
        double Now() => field.Value?.DoubleValue ?? scale.Min;
        var drawing = false;
        var slider = field.Describe(new Slider
        {
            Minimum = scale.Min, Maximum = scale.Max, Value = Now(), MinHeight = BdColumns.Target,
            SmallChange = scale.Step, LargeChange = Math.Max(scale.Step, (scale.Max - scale.Min) / 10), IsMoveToPointEnabled = true,
            TickFrequency = scale.Step, TickPlacement = scale.HasTicks ? TickPlacement.BottomRight : TickPlacement.None,
        });
        slider.ValueChanged += (_, _) =>
        {
            // An answer between steps, filled in from elsewhere, isn't changed by showing it.
            if (drawing) return;
            var value = scale.Snap(slider.Value);
            if (value != Now()) field.Set(value);
            else if (slider.Value != value) slider.Value = value;
        };
        slider.LostKeyboardFocus += (_, _) => field.Commit();
        var shown = Look.Text(null, size: 1.2, weight: FontWeights.SemiBold);
        shown.TextAlignment = TextAlignment.Center;
        field.OnChange(() =>
        {
            drawing = true;
            slider.Value = Now();
            drawing = false;
            shown.Text = scale.Text(Now());
            AutomationProperties.SetItemStatus(slider, shown.Text);
        });
        var low = Look.Text(scale.Text(scale.Min), Theme.Quiet);
        var high = Look.Text(scale.Text(scale.Max), Theme.Quiet);
        DockPanel.SetDock(high, Dock.Right);
        return new StackPanel().With(new DockPanel().With(low, high, shown), slider);
    }

    private static FrameworkElement Stars(BdFieldContext field)
    {
        var max = Math.Max(field.Field.StarRatingConfig?.MaxStars ?? 5, 1);
        var group = Guid.NewGuid().ToString();
        var row = new Flow();
        for (var star = 1; star <= max; star++)
        {
            var value = star;
            int Now() => (int)(field.Value?.DoubleValue ?? 0);
            // Drawn, not typed: a star character needs a font that has it.
            var mark = new ContentControl { Content = Pictures.Glyph(Pictures.Star, 26), Focusable = false };
            var button = new RadioButton { GroupName = group, Content = mark }.AsToggle();
            button.Padding = new Thickness(6, 0, 6, 2);
            Choice(button, () => Now() == value, () => field.Answer(BdJson.Of(value)))
                .Named(string.Format(null, field.Strings.RatingOf, value, max));
            field.OnChange(() =>
            {
                button.IsChecked = Now() == value;
                // Filled or not, so it reads without its color.
                mark.Content = Pictures.Glyph(value <= Now() ? Pictures.StarFilled : Pictures.Star, 26);
            });
            row.Children.Add(button);
        }

        return field.Group(row);
    }

    private static FrameworkElement Happiness(BdFieldContext field)
    {
        string[] faces = ["😞", "😕", "😐", "🙂", "😄"];
        var group = Guid.NewGuid().ToString();
        var row = new Columns(88, even: false);
        foreach (var (index, face) in faces.Index())
        {
            // 0 is an answer (😞), so nothing picked is null.
            bool On() => field.Value?.DoubleValue is { } value && (int)value == index;
            var name = field.Strings.HappinessNames.ElementAtOrDefault(index) ?? face;
            var words = Look.Text(name);
            words.TextAlignment = TextAlignment.Center;
            var picture = Look.Text(face, size: 2);
            picture.TextAlignment = TextAlignment.Center;
            var button = new RadioButton { GroupName = group, Content = new StackPanel().With(picture, words) }.AsToggle();
            button.Padding = new Thickness(4);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            Choice(button, On, () => field.Answer(BdJson.Of(index))).Named(name);
            field.OnChange(() => button.IsChecked = On());
            row.Children.Add(button);
        }

        return field.Group(row);
    }

    private static FrameworkElement Stepper(BdFieldContext field)
    {
        var low = field.Field.Validation?.Min ?? -1_000_000;
        var high = Math.Max(field.Field.Validation?.Max ?? 1_000_000, low);
        double Now() => field.Value?.DoubleValue ?? 0;
        void Move(double by) => field.Answer(BdJson.Of(Math.Clamp(Now() + by, low, high)));
        var less = Look.Button("−", () => Move(-1)).Named(field.Strings.Decrease);
        var more = Look.Button("+", () => Move(1)).Named(field.Strings.Increase);
        var shown = Look.Live(Theme.Text, size: 1.3);
        shown.MinWidth = 56;
        shown.TextAlignment = TextAlignment.Center;
        shown.VerticalAlignment = VerticalAlignment.Center;
        field.OnChange(() =>
        {
            shown.Say(BdJS.String(Now()));
            less.IsEnabled = Now() - 1 >= low;
            more.IsEnabled = Now() + 1 <= high;
        });
        return field.Group(new StackPanel { Orientation = Orientation.Horizontal }.With(less, shown, more));
    }
}
