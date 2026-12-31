using System.Globalization;

namespace BusinessDash;

/// <summary>
/// Currency formatting. Two functions, because the API sends money two ways
/// and the wrong one is off by 100:
/// <list type="bullet">
/// <item><see cref="Cents"/>: product prices, plan prices, checkout and invoice
/// totals. These are <b>integer cents</b>.</item>
/// <item><see cref="Amount"/>: a cart line's <c>UnitPrice</c> and
/// <c>Subtotal</c>, which arrive already decimal.</item>
/// </list>
/// The model properties say which they are.
/// </summary>
public static class Money
{
    private static readonly Dictionary<string, string> Symbols = new()
    {
        ["USD"] = "$",
        ["EUR"] = "€",
        ["GBP"] = "£",
        ["CAD"] = "CA$",
    };

    public static string Cents(int? value, string? currency = "USD") =>
        value is { } cents ? Format(cents / 100m, currency) : "";

    public static string Amount(double? value, string? currency = "USD") =>
        value is { } amount && double.IsFinite(amount) ? Format((decimal)amount, currency) : "";

    private static string Format(decimal value, string? currency)
    {
        var code = (currency ?? "USD").ToUpperInvariant();
        var text = Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);
        return Symbols.TryGetValue(code, out var symbol) ? symbol + text : $"{code} {text}";
    }
}
