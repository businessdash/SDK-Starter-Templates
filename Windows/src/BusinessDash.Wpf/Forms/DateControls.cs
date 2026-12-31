using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

internal static partial class FieldControls
{
    /// <summary>Windows' date box: typed, or picked from its calendar. Empty is no date.</summary>
    private static DatePicker DateBox(BdFieldContext field, Func<string> read, Action<string> write, string? part = null, Func<DateOnly?>? from = null)
    {
        var box = new DatePicker { MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
        DateTime? Now() => BdDateText.Date(read())?.ToDateTime(TimeOnly.MinValue);
        box.SelectedDateChanged += (_, _) =>
        {
            if (box.SelectedDate == Now()) return;
            write(box.SelectedDate is { } day ? BdDateText.Ymd(DateOnly.FromDateTime(day)) : "");
            field.Commit();
        };
        field.OnChange(() =>
        {
            // An answer already before the first day keeps it: the rules say what's wrong with it.
            var first = from?.Invoke()?.ToDateTime(TimeOnly.MinValue);
            var now = Now();
            box.DisplayDateStart = first > now ? now : first;
            box.SelectedDate = now;
        });
        box.ScrollsThePage();
        return field.MarkErrors(field.Describe(box, part));
    }

    /// <summary>
    /// A time of day, typed however it's usually written or picked from the
    /// half hours. Windows has no time box for WPF.
    /// </summary>
    private static ComboBox TimeBox(BdFieldContext field, string key, string part)
    {
        var culture = CultureInfo.CurrentCulture;
        string Shown() => BdDateText.Time(field.Part(key))?.ToString("t", culture) ?? "";
        var box = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
        for (var minutes = 0; minutes < 24 * 60; minutes += 30) box.Items.Add(new TimeOnly(minutes / 60, minutes % 60).ToString("t", culture));

        void Read()
        {
            var time = BdDateText.Typed(box.Text, culture);
            var value = time is { } t ? BdDateText.Hhmm(t) : "";
            if (value != field.Part(key)) field.SetPart(key, value);
            // What was typed, the way this Windows writes it. Words that aren't a time go.
            box.Text = Shown();
            field.Commit();
        }

        box.LostKeyboardFocus += (_, _) =>
        {
            if (!box.IsKeyboardFocusWithin) Read();
        };
        // Before the form acts on it: what's typed so far counts.
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !box.IsDropDownOpen) Read();
        };
        box.SelectionChanged += (_, e) =>
        {
            if (e.AddedItems.Count > 0 && box.IsDropDownOpen) field.SetPart(key, BdDateText.Hhmm(BdDateText.Typed((string)e.AddedItems[0]!, culture) ?? default));
        };
        field.OnChange(() =>
        {
            if (!box.IsKeyboardFocusWithin && box.Text != Shown()) box.Text = Shown();
        });
        box.ScrollsThePage();
        return field.MarkErrors(field.Describe(box, part));
    }

    private static FrameworkElement Date(BdFieldContext field) => DateBox(field, () => field.Text, text => field.Set(text));

    private static FrameworkElement DateRange(BdFieldContext field)
    {
        var strings = field.Strings;
        var nextDay = field.Field.DateRangeConfig?.AllowSameDay != false ? 0 : 1;
        return field.Group(new Columns(180).With(
            Labelled(strings.Start, DateBox(field, () => field.Part("start"), day => field.SetPart("start", day), strings.Start)),
            Labelled(strings.End, DateBox(
                field, () => field.Part("end"), day => field.SetPart("end", day), strings.End,
                () => BdDateText.Date(field.Part("start"))?.AddDays(nextDay)))));
    }

    private static FrameworkElement Time(BdFieldContext field)
    {
        var strings = field.Strings;
        var config = field.Field.TimeConfig;
        return config?.Mode switch
        {
            "time_block" => field.Group(new Columns(140).With(
                Labelled(strings.Start, TimeBox(field, "start", strings.Start)), Labelled(strings.End, TimeBox(field, "end", strings.End)))),
            "appointment" => field.Group(new Columns(180).With(
                Labelled(strings.Date, DateBox(
                    field, () => field.Part("date"), day => field.SetPart("date", day), strings.Date, () => DateOnly.FromDateTime(DateTime.Today))),
                Labelled(strings.Time, TimeBox(field, "time", strings.Time)))),
            // Opens on the working day, not midnight.
            _ => Drop(field, BdDateText.Times(config), Filled(field.Field.Placeholder) ?? strings.SelectTime, () => field.Text, text => field.Answer(text), startAt: "09:00"),
        };
    }

    private static FrameworkElement MonthYear(BdFieldContext field)
    {
        var strings = field.Strings;
        // One without the other isn't an answer yet, so it's kept here.
        var (year, month) = BdDateText.MonthYear(field.Text);
        var picking = false;
        var (first, last) = BdDateText.Years(field.Field.MonthYearConfig, DateTime.Today.Year);
        field.OnChange(() =>
        {
            if (picking) return;
            var (y, m) = BdDateText.MonthYear(field.Text);
            if (y is not null) (year, month) = (y, m);
            // A reset, not a half-made pick.
            else if (year is not null && month is not null) (year, month) = (null, null);
        });

        static int? Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
        static string Digits(int? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "";
        void Pick(int? y, int? m)
        {
            (year, month) = (y, m);
            var value = BdDateText.MonthYear(y, m);
            // The answer empties when one of the two is cleared, and that isn't a reset.
            picking = true;
            if (value != field.Text) field.Set(value);
            picking = false;
            field.Commit();
        }

        var months = Enumerable.Range(1, 12)
            .Select(m => new BdOption(Digits(m), CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(m))).ToList();
        var years = Enumerable.Range(first, last - first + 1).Reverse().Select(y => new BdOption(Digits(y), Digits(y))).ToList();
        return field.Group(new Columns(140).With(
            Labelled(strings.Month, Drop(field, months, strings.Month, () => Digits(month), m => Pick(year, Number(m)), strings.Month)),
            Labelled(strings.Year, Drop(
                field, years, strings.Year, () => Digits(year), y => Pick(Number(y), month), strings.Year))));
    }

    // Schedule

    /// <summary>Buttons that stay in. A tick says which are, not only the color.</summary>
    private static ToggleButton Chip(BdFieldContext field, ToggleButton chip, string name, Func<bool> on, Action pick)
    {
        Choice(chip.AsToggle(), on, pick).Named(name);
        field.OnChange(() =>
        {
            chip.IsChecked = on();
            chip.Content = Look.Text(on() ? $"✓ {name}" : name);
        });
        return chip;
    }

    private static FrameworkElement Availability(BdFieldContext field)
    {
        var strings = field.Strings;
        var config = field.Field.ScheduleConfig;
        IReadOnlyList<string> days = config?.Days is { Count: > 0 } ownDays ? ownDays : ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];
        IReadOnlyList<string> times = config?.TimeWindows is { Count: > 0 } ownTimes ? ownTimes
            : config?.GranularTimes == true
                ? ["morning_8_10", "morning_10_12", "afternoon_12_2", "afternoon_2_4", "evening_4_6", "evening_6_8"]
                : ["morning", "afternoon", "evening"];
        var parts = new StackPanel();
        if (config?.AllowAsap != false)
        {
            bool Asap() => field.Value?["asap"] == BdJson.True;
            var box = new CheckBox { Content = Look.Text(strings.Asap) }.Named(strings.Asap);
            Choice(box, Asap, () =>
            {
                field.SetPart("asap", !Asap());
                field.Commit();
            });
            field.OnChange(() => box.IsChecked = Asap());
            parts.Children.Add(box);
        }

        FrameworkElement Chips(string title, string key, IReadOnlyList<string> items, IReadOnlyDictionary<string, string> names)
        {
            var row = new Flow();
            IReadOnlyList<string> Picked() => field.Value?[key]?.StringArray ?? [];
            foreach (var item in items)
            {
                row.Children.Add(Chip(field, new CheckBox(), names.GetValueOrDefault(item, item), () => Picked().Contains(item), () =>
                {
                    field.SetPart(key, BdJson.List(BdOption.Toggle(Picked(), item)));
                    field.Commit();
                }));
            }

            return new FieldGroup(Labelled(title, row)).Named(title).Below(12);
        }

        parts.With(Chips(strings.PreferredDays, "days", days, strings.DayNames), Chips(strings.PreferredTimes, "times", times, strings.TimeWindowNames));
        if (config?.AllowNotes != false)
        {
            parts.Children.Add(Box(
                field, () => field.Part("notes"), text => field.SetPart("notes", text), strings.SchedulingNotes, strings.SchedulingNotes,
                lines: 2, maxLines: 5).View.Below(12));
        }

        return field.Group(parts);
    }

    /// <summary>Live booking: the open times BD sends, a day at a time.</summary>
    private static FrameworkElement Booking(BdFieldContext field) => Loading(
        field,
        () => field.Form.State.ScheduleSlots.GetValueOrDefault(field.Field.Id),
        reload => field.Form.LoadScheduleSlotsAsync(field.Field.Id, reload),
        field.Strings.LoadingTimes,
        (slots, inner) => Slots(inner, slots));

    private static FrameworkElement Slots(BdFieldContext field, IReadOnlyList<string> slots)
    {
        var zone = TimeZoneInfo.Local;
        var days = BdDateText.ByDay(slots, zone);
        if (days.Count == 0) return Look.Text(field.Strings.NoOpenTimes, Theme.Quiet);
        var culture = CultureInfo.CurrentCulture;
        string Picked() => field.Part("slotStartAt");
        var picked = days.Index().FirstOrDefault(day => day.Item.Times.Any(time => time.Raw == Picked())).Index;
        var times = new Flow();
        var timeGroup = new FieldGroup(times).Below(12);

        void Show(int index)
        {
            var (day, open) = days[index];
            times.Children.Clear();
            var group = Guid.NewGuid().ToString();
            timeGroup.Named(day.ToString("D", culture));
            foreach (var (raw, time) in open)
            {
                var name = time.ToString("t", culture);
                var chip = new RadioButton { GroupName = group, Tag = raw }.AsToggle();
                Choice(chip, () => Picked() == raw, () => field.Answer(BdJson.Object(("slotStartAt", raw), ("timezone", BdDateText.ZoneName(zone))))).Named(name);
                times.Children.Add(chip);
            }

            Mark();
        }

        void Mark()
        {
            foreach (RadioButton chip in times.Children)
            {
                chip.IsChecked = (string)chip.Tag == Picked();
                var name = AutomationProperties.GetName(chip);
                chip.Content = Look.Text(chip.IsChecked == true ? $"✓ {name}" : name);
            }
        }

        // A list of days that opens, not a strip that scrolls sideways.
        var pick = Drop(
            days.Index().Select(day => new BdOption(day.Index.ToString(CultureInfo.InvariantCulture), day.Item.Day.ToString("D", culture))).ToList(),
            null, () => picked.ToString(CultureInfo.InvariantCulture), index =>
            {
                picked = int.Parse(index, CultureInfo.InvariantCulture);
                Show(picked);
            }).Named(field.Strings.Date);
        Show(picked);
        field.OnChange(Mark);
        return field.Group(new StackPanel().With(Labelled(field.Strings.Date, pick), timeGroup));
    }
}
