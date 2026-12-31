using System.Globalization;

namespace BusinessDash.Forms;

/// <summary>What the date and time controls read and write: <c>YYYY-MM-DD</c> and <c>HH:mm</c>.</summary>
internal static class BdDateText
{
    internal static DateOnly? Date(string? ymd) =>
        string.IsNullOrEmpty(ymd) ? null : BdDates.LocalDate(ymd.Length > 10 ? ymd[..10] : ymd);

    internal static string Ymd(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static TimeOnly? Time(string? hhmm)
    {
        var parts = hhmm?.Split(':');
        return parts is { Length: >= 2 }
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            && int.TryParse(parts[1].Length > 2 ? parts[1][..2] : parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && h < 24 && m < 60 ? new TimeOnly(h, m) : null;
    }

    internal static string Hhmm(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A time as someone types it: "9", "9:30", "2pm", "14:30", or the way their Windows writes it.</summary>
    internal static TimeOnly? Typed(string text, CultureInfo culture)
    {
        text = text.Trim();
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var hour)) return hour < 24 ? new TimeOnly(hour, 0) : null;
        string[] formats = ["H:mm", "h:mm tt", "h:mmtt", "h tt", "htt", "H:mm:ss"];
        if (TimeOnly.TryParse(text, culture, out var time)
            || TimeOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
        {
            return new TimeOnly(time.Hour, time.Minute);
        }

        return null;
    }

    /// <summary>The times a <c>simple</c> time picker offers.</summary>
    internal static IReadOnlyList<BdOption> Times(BdTimeConfig? config)
    {
        var step = Math.Max(config?.StepMinutes ?? 30, 1);
        var format = config?.Format == "24h" ? "HH:mm" : "h:mm tt";
        return Enumerable.Range(0, (24 * 60 + step - 1) / step)
            .Select(i => new TimeOnly(i * step / 60, i * step % 60))
            .Select(time => new BdOption(Hhmm(time), time.ToString(format, CultureInfo.InvariantCulture)))
            .ToList();
    }

    /// <summary>A <c>YYYY-MM</c> value's parts.</summary>
    internal static (int? Year, int? Month) MonthYear(string? value) =>
        value is { Length: 7 } && value.Split('-') is [var y, var m]
        && int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
        && int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out var month)
        && month is >= 1 and <= 12 ? (year, month) : (null, null);

    /// <summary>Empty until both are chosen.</summary>
    internal static string MonthYear(int? year, int? month) =>
        year is { } y && month is { } m ? string.Create(CultureInfo.InvariantCulture, $"{y:0000}-{m:00}") : "";

    internal static (int Min, int Max) Years(BdMonthYearConfig? config, int thisYear)
    {
        var min = config?.MinYear ?? thisYear - 100;
        return (min, Math.Max(config?.MaxYear ?? thisYear + 10, min));
    }

    /// <summary>Open booking times by day, in this computer's time zone. A time that isn't one is left out.</summary>
    internal static IReadOnlyList<(DateOnly Day, IReadOnlyList<(string Raw, TimeOnly Time)> Times)> ByDay(
        IEnumerable<string> slots, TimeZoneInfo zone) => slots
        .Select(raw => (Raw: raw, Ms: BdDates.ParseInstant(raw)))
        .Where(slot => slot.Ms is not null)
        .OrderBy(slot => slot.Ms)
        .Select(slot => (slot.Raw, At: TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(slot.Ms!.Value), zone)))
        .GroupBy(slot => DateOnly.FromDateTime(slot.At.DateTime))
        .Select(day => (day.Key, (IReadOnlyList<(string, TimeOnly)>)day.Select(slot => (slot.Raw, TimeOnly.FromDateTime(slot.At.DateTime))).ToList()))
        .ToList();

    /// <summary>
    /// The zone's IANA name, which is what BD stores: Windows calls
    /// America/Chicago "Central Standard Time".
    /// </summary>
    internal static string ZoneName(TimeZoneInfo zone) =>
        zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";
}
