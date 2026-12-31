using System.Globalization;
using System.Text;

namespace BusinessDash.Forms;

/// <summary>A number typed as text.</summary>
internal static class BdNumeric
{
    /// <summary>What was typed, without what the field doesn't allow. A comma is a decimal point.</summary>
    internal static string Sanitize(string typed, bool allowDecimal, bool allowNegative)
    {
        var text = new StringBuilder();
        var sawPoint = false;
        foreach (var (i, c) in typed.Index())
        {
            if (char.IsAsciiDigit(c) || (c == '-' && allowNegative && i == 0))
            {
                text.Append(c);
            }
            else if (c is '.' or ',' && allowDecimal && !sawPoint)
            {
                text.Append('.');
                sawPoint = true;
            }
        }

        // A zero in front of another digit means nothing: typing after the
        // seeded "0" gives "40", not "040". "0.5" and "0" stay.
        var start = text.Length > 0 && text[0] == '-' ? 1 : 0;
        while (text.Length > start + 1 && text[start] == '0' && char.IsAsciiDigit(text[start + 1])) text.Remove(start, 1);
        return text.ToString();
    }

    /// <summary>Null while there's no number yet ("", "-", ".").</summary>
    internal static double? Parse(string text) =>
        double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
        && double.IsFinite(n) ? n : null;

    internal static string Format(double? value) => value is { } n && double.IsFinite(n) ? BdJS.String(n) : "";

    /// <summary>A quiz's typed number: a number when it is one, else the text for BD to judge.</summary>
    internal static BdJson QuizAnswer(string typed) => BdJS.Trim(typed) is var text && text.Length == 0 ? ""
        : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n
        : typed;
}

/// <summary>A slider's range, steps and labels.</summary>
internal readonly record struct BdSliderScale(double Min, double Max, double Step, string? Unit)
{
    internal static BdSliderScale Of(BdSliderConfig? config)
    {
        var min = config?.Min ?? 0;
        return new BdSliderScale(min, Math.Max(config?.Max ?? 100, min + 1), config?.Step is { } step and > 0 ? step : 1, config?.Unit);
    }

    /// <summary>To the nearest step from the bottom of the range, without the drift 0.1 × 3 has.</summary>
    internal double Snap(double value) =>
        Math.Clamp(Math.Round(Min + BdJS.Round((value - Min) / Step) * Step, 10), Min, Max);

    internal string Text(double value) => Unit switch
    {
        "currency" => "$" + BdJS.String(value),
        "percent" => BdJS.String(value) + "%",
        _ => BdJS.String(value),
    };

    /// <summary>Marks only when there are few enough to read.</summary>
    internal bool HasTicks => (Max - Min) / Step is > 1 and <= 21;
}
