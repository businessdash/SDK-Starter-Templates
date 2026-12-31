using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>The Windows control for each kind of element, and the ones people type in.</summary>
internal static partial class FieldControls
{
    internal static FrameworkElement For(BdFieldContext field) => field.Field.Type switch
    {
        "title" or "subtitle" or "separator" or "richtext" or "body_text" or "bullet_list" or "table" or "image" => StaticViews.For(field),
        "calculation" => StaticViews.Calculation(field),
        "textarea" => TextArea(field),
        "email" => PlainText(field, "you@example.com"),
        "phone" => Phone(field),
        "url" => Url(field),
        "number" => Number(field),
        "currency" => Currency(field),
        "measurement" => Measurement(field),
        "name" => Name(field),
        "address" => Address(field),
        "tags" => Tags(field),
        "rich_text_input" => new RichTextEditor(field),
        "select" => Select(field),
        "radio" => Radio(field),
        "checkbox" => CheckBoxes(field),
        "choice_cards" => ChoiceCards(field),
        "boolean" => YesNo(field),
        "icon_select" => IconSelect(field),
        "service_selector" => Services(field),
        "collection_select" => Collection(field),
        "color_picker" => ColorPicker(field),
        "slider" => Slider(field),
        "star_rating" => Stars(field),
        "happiness_rating" => Happiness(field),
        "stepper" => Stepper(field),
        "date" => Date(field),
        "date_range" => DateRange(field),
        "time_picker" => Time(field),
        "month_year" => MonthYear(field),
        "schedule" when field.Field.ScheduleConfig?.Mode == "auto" => Booking(field),
        "schedule" => Availability(field),
        "file_upload" => Files(field),
        "image_input" => ImageInput(field),
        "credit_card" => Card(field),
        // An element newer than this build: a box to type in keeps the form usable.
        _ => PlainText(field),
    };

    private static string? Filled(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static InputScopeNameValue Scope(BdInputKind kind) => kind switch
    {
        BdInputKind.Name => InputScopeNameValue.PersonalFullName,
        BdInputKind.Email => InputScopeNameValue.EmailSmtpAddress,
        BdInputKind.Phone => InputScopeNameValue.TelephoneNumber,
        BdInputKind.Url => InputScopeNameValue.Url,
        BdInputKind.Number => InputScopeNameValue.Number,
        _ => InputScopeNameValue.Default,
    };

    /// <summary>
    /// A box to type in, with a hint inside while it's empty.
    /// </summary>
    /// <param name="read">The value as this box shows it.</param>
    /// <param name="write">What was typed, after <paramref name="clean"/>.</param>
    /// <param name="same">Whether what's typed already is the value ("1." is 1).</param>
    internal static (Grid View, TextBox Box) Box(
        BdFieldContext field,
        Func<string> read,
        Action<string> write,
        string? hint = null,
        string? part = null,
        BdInputKind kind = BdInputKind.Text,
        Func<string, string>? clean = null,
        Func<string, bool>? same = null,
        int lines = 1,
        int maxLines = 1)
    {
        var (view, box) = Box(hint, kind, lines, maxLines);
        var typing = false;
        box.TextChanged += (_, _) =>
        {
            var typed = clean?.Invoke(box.Text) ?? box.Text;
            if (typed != box.Text)
            {
                // The cursor keeps its place, counted from the end: what's added goes before it.
                var after = box.Text.Length - box.CaretIndex;
                box.Text = typed;
                box.CaretIndex = Math.Max(typed.Length - after, 0);
                return;
            }

            if (typing) return;
            typing = true;
            if (!(same?.Invoke(typed) ?? typed == read())) write(typed);
            typing = false;
        };
        box.LostKeyboardFocus += (_, _) => field.Commit();
        field.OnChange(() =>
        {
            // Changed from outside: a prefill, a reset, an entry that moved up.
            if (typing || (same?.Invoke(box.Text) ?? box.Text == read())) return;
            typing = true;
            box.Text = read();
            box.CaretIndex = box.Text.Length;
            typing = false;
        });
        field.MarkErrors(field.Describe(box, part));
        return (view, box);
    }

    internal static (Grid View, TextBox Box) Box(string? hint, BdInputKind kind = BdInputKind.Text, int lines = 1, int maxLines = 1)
    {
        var box = new TextBox
        {
            MinHeight = 36, Padding = new Thickness(8, 6, 8, 6),
            VerticalContentAlignment = maxLines == 1 ? VerticalAlignment.Center : VerticalAlignment.Top,
            InputScope = new InputScope { Names = { new InputScopeName(Scope(kind)) } },
        };
        if (maxLines > 1)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.MinLines = lines;
            box.MaxLines = maxLines;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }

        if (kind is BdInputKind.Text && maxLines > 1) SpellCheck.SetIsEnabled(box, true);
        var view = new Grid().With(box);
        if (string.IsNullOrEmpty(hint)) return (view, box);
        var words = Look.Text(hint, Theme.Quiet);
        words.IsHitTestVisible = false;
        words.Margin = new Thickness(11, 7, 11, 7);
        words.VerticalAlignment = maxLines == 1 ? VerticalAlignment.Center : VerticalAlignment.Top;
        // Hidden, not gone: a hint that takes two lines keeps the box its height.
        box.TextChanged += (_, _) => words.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        return (view.With(words), box);
    }

    /// <summary>A part's own small label over its box.</summary>
    private static StackPanel Labelled(string label, UIElement control)
    {
        var words = Look.Text(label, Theme.Quiet);
        words.Margin = new Thickness(0, 0, 0, 4);
        return new StackPanel().With(words, control);
    }

    // Text

    private static FrameworkElement PlainText(BdFieldContext field, string? hint = null) => Box(
        field, () => field.Text, text => field.Set(text), Filled(field.Field.Placeholder) ?? hint,
        kind: BdFormView.InputKind(BdFormRules.AutocompleteToken(field.Field))).View;

    private static FrameworkElement TextArea(BdFieldContext field)
    {
        var rows = Math.Max(field.Field.TextareaConfig?.Rows ?? 4, 1);
        // It grows with what's typed, then scrolls inside itself.
        return Box(
            field, () => field.Text, text => field.Set(text), field.Field.Placeholder,
            lines: rows, maxLines: rows + (field.Field.TextareaConfig?.Resizable == true ? 12 : 4)).View;
    }

    private static FrameworkElement Phone(BdFieldContext field)
    {
        var international = field.Field.PhoneConfig?.International == true;
        return Box(
            field, () => field.Text, text => field.Set(text),
            Filled(field.Field.Placeholder) ?? (international ? "+1 (555) 000-0000" : "(555) 000-0000"),
            kind: BdInputKind.Phone, clean: typed => BdFormRules.FormatPhone(typed, international)).View;
    }

    private static FrameworkElement Url(BdFieldContext field) => Box(
        field, () => field.Part("url"), text => field.SetPart("url", text),
        Filled(field.Field.Placeholder) ?? "https://example.com", kind: BdInputKind.Url).View;

    // Numbers

    private static Grid NumberBox(
        BdFieldContext field, Func<double?> read, Action<double?> write, bool allowDecimal, bool allowNegative, string? hint) => Box(
        field,
        () => BdNumeric.Format(read()),
        text => write(BdNumeric.Parse(text)),
        hint,
        kind: BdInputKind.Number,
        clean: text => BdNumeric.Sanitize(text, allowDecimal, allowNegative),
        same: text => BdNumeric.Parse(text) == read()).View;

    private static BdJson NumberValue(double? n) => n is { } value ? value : BdJson.Null;

    private static FrameworkElement Number(BdFieldContext field) => NumberBox(
        field, () => field.Value?.DoubleValue, n => field.Set(NumberValue(n)),
        field.Field.AllowDecimal != false, field.Field.AllowNegative != false, field.Field.Placeholder);

    private static FrameworkElement Currency(BdFieldContext field)
    {
        var config = field.Field.CurrencyConfig;
        var allowDecimal = config?.AllowDecimal != false;
        var box = NumberBox(
            field, () => field.Value?.DoubleValue, n => field.Set(NumberValue(n)), allowDecimal, config?.AllowNegative == true,
            Filled(field.Field.Placeholder) ?? (allowDecimal ? "0.00" : "0"));
        var symbol = Look.Text(Filled(config?.Symbol) ?? "$", Theme.Quiet);
        symbol.VerticalAlignment = VerticalAlignment.Center;
        symbol.Margin = new Thickness(0, 0, 8, 0);
        return new DockPanel().With(symbol, box);
    }

    private static FrameworkElement Measurement(BdFieldContext field)
    {
        var config = field.Field.UnitConfig;
        var category = BdUnits.Category(config?.Category) ?? BdUnits.Category("length")!;
        var units = config?.Units is { Count: > 0 } own ? own : category.Units.Select(unit => unit.Symbol).ToList();
        string Unit() => field.Value?["unit"]?.StringValue ?? config?.DefaultUnit ?? units.FirstOrDefault() ?? category.BaseUnit;
        double? Amount() => field.Value?["value"]?.DoubleValue;

        var box = NumberBox(
            field, Amount, n => field.Set(BdFormView.Measurement(n, Unit(), category)),
            config?.AllowDecimal != false, category.IsAffine, Filled(field.Field.Placeholder) ?? "0");
        FrameworkElement unitView;
        if (config?.Mode == "fixed")
        {
            unitView = Look.Text(Unit(), Theme.Quiet);
            unitView.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            unitView = Drop(field, units.Select(unit => new BdOption(unit, unit)).ToList(), null, Unit,
                unit => field.Set(BdFormView.Measurement(Amount(), unit, category)), "unit");
            unitView.MinWidth = 88;
        }

        unitView.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(unitView, Dock.Right);
        var converted = Look.Text(null, Theme.Quiet).Below(6);
        field.OnChange(() =>
        {
            converted.ShowIf(Amount() is not null);
            if (Amount() is { } n) converted.Text = "≈ " + BdUnits.Format(n, Unit(), category);
        });
        return new StackPanel().With(new DockPanel().With(unitView, box), converted);
    }

    // Name and address

    private static FrameworkElement Part(
        BdFieldContext field, string key, string label, string? hint = null, BdInputKind kind = BdInputKind.Text, Func<string, string>? clean = null) =>
        Labelled(label, Box(
            field,
            () => field.Value?[key]?.ArrayValue is not null ? string.Join(", ", field.Value[key]!.StringArray) : field.Part(key),
            text => field.SetPart(key, text), hint, label, kind, clean).View);

    private static FrameworkElement Name(BdFieldContext field)
    {
        var strings = field.Strings;
        var config = field.Field.NameConfig;
        return field.Group(new Columns(200, wanted: 2).With(
            config?.Prefix == true ? Part(field, "prefix", strings.NamePrefix, "Dr.") : null,
            Part(field, "first", strings.FirstName, "Jane", BdInputKind.Name),
            config?.Middle == true ? Part(field, "middle", strings.MiddleName, "Quinn", BdInputKind.Name) : null,
            Part(field, "last", strings.LastName, "Doe", BdInputKind.Name),
            config?.Suffix == true ? Part(field, "suffix", strings.NameSuffix, "Jr.") : null,
            config?.Nicknames == true ? Part(field, "nicknames", strings.Nicknames, strings.NicknamesPlaceholder) : null));
    }

    private static FrameworkElement Address(BdFieldContext field)
    {
        var strings = field.Strings;
        var states = BdFormRules.UsStates.Select(state => new BdOption(state.Abbreviation, state.Name)).ToList();
        var state = Drop(field, states, strings.SelectState, () => field.Part("state"), picked =>
        {
            field.SetPart("state", picked);
            field.Commit();
        }, strings.State);
        return field.Group(new StackPanel().With(
            Part(field, "line1", strings.AddressLine1),
            Part(field, "line2", strings.AddressLine2).Below(Look.Gap),
            new Columns(150, wanted: 3).With(
                Part(field, "city", strings.City),
                Labelled(strings.State, state),
                Part(field, "zip", strings.Zip, "90210", BdInputKind.Number,
                    text => string.Concat(text.Where(c => char.IsAsciiDigit(c) || c == '-')))).Below(Look.Gap)));
    }

    // Tags

    private static FrameworkElement Tags(BdFieldContext field)
    {
        var strings = field.Strings;
        var (view, box) = Box(Filled(field.Field.Placeholder) ?? strings.AddTag);
        field.MarkErrors(field.Describe(box));
        var list = new Flow { Margin = new Thickness(0, 8, -Look.Gap, -Look.Gap) };
        IReadOnlyList<string> shown = [];

        void Add(string typed)
        {
            box.Text = "";
            var tags = (field.Value?.StringArray ?? []).Concat(typed.Split(',').Select(BdJS.Trim).Where(tag => tag.Length > 0)).Distinct().ToList();
            if (tags.Count != (field.Value?.StringArray.Count ?? 0)) field.Set(BdJson.List(tags));
        }

        box.TextChanged += (_, _) =>
        {
            if (box.Text.Contains(',')) Add(box.Text);
        };
        box.PreviewKeyDown += (_, e) =>
        {
            // Enter adds what's typed. On an empty box it's the form's.
            if (e.Key != Key.Enter || BdJS.Trim(box.Text).Length == 0) return;
            e.Handled = true;
            Add(box.Text);
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            if (BdJS.Trim(box.Text).Length > 0) Add(box.Text);
            field.Commit();
        };
        field.OnChange(() =>
        {
            var tags = field.Value?.StringArray ?? [];
            if (tags.SequenceEqual(shown)) return;
            shown = tags;
            list.Children.Clear();
            foreach (var tag in tags)
            {
                var chip = Look.Button($"{tag}  ✕", () =>
                {
                    field.Answer(BdJson.List(tags.Where(other => other != tag)));
                    box.Focus();
                }).Named(string.Format(null, strings.RemoveTag, tag));
                list.Children.Add(chip);
            }

            list.ShowIf(tags.Count > 0);
        });
        list.ShowIf(shown.Count > 0);
        return new StackPanel().With(view, list);
    }
}
