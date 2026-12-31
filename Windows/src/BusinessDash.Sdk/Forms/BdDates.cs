using System.Globalization;
using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>
/// Date parsing with the server's rules: a bare <c>YYYY-MM-DD</c> is midnight
/// UTC, an ISO instant with an offset is that instant, anything else falls back
/// to the looser <c>Date.parse</c> shapes.
/// </summary>
/// <remarks>
/// Times are epoch milliseconds, the unit JS <c>Date</c> arithmetic works in,
/// so a formula's <c>DAYS(a, b)</c> divides the same numbers the server does.
/// </remarks>
public static partial class BdDates
{
    public readonly record struct Parts(int Year, int Month, int Day);

    private const long DayMs = 86_400_000;

    /// <summary>A form value as a time: a number is epoch ms, anything else is parsed as text.</summary>
    public static long? Parse(BdJson value) =>
        value is BdJson.Num n
            // `new Date(n)`: TimeClip truncates and refuses past ±8.64e15.
            ? double.IsFinite(n.Value) && Math.Abs(n.Value) <= 8.64e15 ? (long)n.Value : null
            : ParseInstant(BdJS.String(value));

    [GeneratedRegex(@"\A([0-9]{4})-([0-9]{2})-([0-9]{2})\z")]
    private static partial Regex Ymd();

    [GeneratedRegex(@"\A([0-9]{4})-([0-9]{2})-([0-9]{2})[Tt ]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:[.,]([0-9]{1,9}))?)?([Zz]|[+-][0-9]{2}:?[0-9]{2})\z")]
    private static partial Regex WithOffset();

    [GeneratedRegex(@"\A([0-9]{4})-([0-9]{2})-([0-9]{2})[Tt]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.([0-9]{1,3}))?)?\z")]
    private static partial Regex WithoutOffset();

    [GeneratedRegex(@"\A([0-9]{4})(?:-([0-9]{2}))?\z")]
    private static partial Regex YearMonth();

    private static readonly string[] WrittenDates =
        ["MMMM d, yyyy", "MMM d, yyyy", "yyyy/M/d", "M/d/yyyy"];

    private static readonly string[] MailDates =
    [
        "ddd, d MMM yyyy HH:mm:ss 'GMT'", "ddd, d MMM yyyy HH:mm 'GMT'", "d MMM yyyy HH:mm:ss 'GMT'",
        "ddd, d MMM yyyy HH:mm:ss zzz", "ddd, d MMM yyyy HH:mm zzz", "d MMM yyyy HH:mm:ss zzz",
    ];

    public static long? ParseInstant(string raw)
    {
        var s = BdJS.Trim(raw);
        var m = Ymd().Match(s);
        if (m.Success) return UtcMillis(Int(m, 1), Int(m, 2), Int(m, 3));

        // ISO 8601 with an explicit offset or Z (Temporal.Instant.from).
        m = WithOffset().Match(s);
        if (m.Success)
        {
            var zone = m.Groups[8].ValueSpan;
            var minutes = 0;
            if (zone[0] is '+' or '-')
            {
                minutes = Int(zone[1..3]) * 60 + Int(zone[^2..]);
                if (zone[0] == '-') minutes = -minutes;
            }

            return Clock(m) - minutes * 60_000L;
        }

        // Date.parse fallbacks: a date-time without offset is LOCAL time.
        m = WithoutOffset().Match(s);
        if (m.Success) return FromLocal(Clock(m));

        m = YearMonth().Match(s);
        if (m.Success) return UtcMillis(Int(m, 1), m.Groups[2].Success ? Int(m, 2) : 1, 1);

        if (DateOnly.TryParseExact(s, WrittenDates, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return FromLocal(UtcMillis(date.Year, date.Month, date.Day));
        }

        return DateTimeOffset.TryParseExact(
            s, MailDates, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var sent)
            ? sent.ToUnixTimeMilliseconds()
            : null;
    }

    private static int Int(ReadOnlySpan<char> digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
    private static int Int(Match m, int group) => Int(m.Groups[group].ValueSpan);

    /// <summary>The written date and time, as if it were UTC.</summary>
    private static long Clock(Match m)
    {
        var seconds = m.Groups[6].Success ? Int(m, 6) : 0;
        var ms = m.Groups[7].Success ? Int(m.Groups[7].Value.PadRight(3, '0').AsSpan(0, 3)) : 0;
        return UtcMillis(Int(m, 1), Int(m, 2), Int(m, 3))
            + Int(m, 4) * 3_600_000L + Int(m, 5) * 60_000L + seconds * 1000L + ms;
    }

    /// <summary>A clock reading in this computer's time zone, as an instant.</summary>
    private static long FromLocal(long clock)
    {
        // DateTime starts at year 1; nothing a form holds is older.
        if (clock < DateTime.MinValue.Subtract(DateTime.UnixEpoch).TotalMilliseconds) return clock;
        var local = DateTime.SpecifyKind(DateTime.UnixEpoch.AddMilliseconds(clock), DateTimeKind.Unspecified);
        var zone = TimeZoneInfo.Local;
        // An hour that happens twice means the first one, as in JS.
        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);
        return clock - (long)offset.TotalMilliseconds;
    }

    /// <summary>
    /// <c>Date.UTC(year, month - 1, day)</c>: out-of-range parts roll over, so
    /// month 13 is next January.
    /// </summary>
    public static long UtcMillis(int year, int month, int day)
    {
        var months = year * 12L + month - 1;
        var y = Math.DivRem(months, 12, out var m);
        if (m < 0)
        {
            m += 12;
            y--;
        }

        // Days since 1970-01-01, counting years from March.
        var shifted = m < 2 ? y - 1 : y;
        var era = (shifted >= 0 ? shifted : shifted - 399) / 400;
        var yearOfEra = shifted - era * 400;
        var dayOfYear = (153 * (m + (m < 2 ? 10 : -2)) + 2) / 5;
        var dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
        return (era * 146_097 + dayOfEra - 719_468 + day - 1) * DayMs;
    }

    public static Parts UtcParts(long ms)
    {
        var days = FloorDiv(ms, DayMs) + 719_468;
        var era = FloorDiv(days, 146_097);
        var dayOfEra = days - era * 146_097;
        var yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36_524 - dayOfEra / 146_096) / 365;
        var dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
        var mp = (5 * dayOfYear + 2) / 153;
        var month = mp < 10 ? mp + 3 : mp - 9;
        var year = yearOfEra + era * 400 + (month <= 2 ? 1 : 0);
        return new Parts((int)year, (int)month, (int)(dayOfYear - (153 * mp + 2) / 5 + 1));
    }

    private static long FloorDiv(long a, long b) => a >= 0 ? a / b : (a - b + 1) / b;

    /// <summary><c>Date.toISOString()</c>: <c>2024-03-15T10:00:00.000Z</c>.</summary>
    public static string IsoString(long ms)
    {
        var time = ms - FloorDiv(ms, DayMs) * DayMs;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{YmdText(ms)}T{time / 3_600_000:00}:{time / 60_000 % 60:00}:{time / 1000 % 60:00}.{time % 1000:000}Z");
    }

    /// <summary><c>YYYY-MM-DD</c> in UTC.</summary>
    public static string YmdText(long ms)
    {
        var p = UtcParts(ms);
        return string.Create(CultureInfo.InvariantCulture, $"{p.Year:0000}-{p.Month:00}-{p.Day:00}");
    }

    /// <summary>A <c>YYYY-MM-DD</c> as a calendar date, for date pickers.</summary>
    public static DateOnly? LocalDate(string ymd) =>
        DateOnly.TryParseExact(ymd, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
}
