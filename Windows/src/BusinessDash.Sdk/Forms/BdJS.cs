using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>
/// The handful of JavaScript coercions the BD form rules are written in terms
/// of. Conditions compare <c>String(value)</c>, numeric operators use
/// <c>Number(x)</c>, a calculation's display uses <c>toFixed</c>. Matching the
/// server means matching these exactly, odd corners included
/// (<c>String([1,2])</c> is <c>"1,2"</c>, <c>Number("")</c> is <c>0</c>).
/// </summary>
public static partial class BdJS
{
    /// <summary><c>String(value)</c> for a JSON value, the way the condition engine sees it.</summary>
    public static string String(BdJson? value) => value switch
    {
        BdJson.Bool b => b.Value ? "true" : "false",
        BdJson.Num n => String(n.Value),
        BdJson.Str s => s.Value,
        // Array.prototype.join: null becomes "", objects "[object Object]".
        BdJson.Arr a => string.Join(',', a.Items.Select(String)),
        BdJson.Obj => "[object Object]",
        _ => "",
    };

    /// <summary><c>Number(value)</c> for a JSON value.</summary>
    public static double Number(BdJson? value) => value switch
    {
        null => double.NaN,
        BdJson.Bool b => b.Value ? 1 : 0,
        BdJson.Num n => n.Value,
        BdJson.Str s => Number(s.Value),
        // ToPrimitive → join → Number: [] is 0, [x] is Number(x).
        BdJson.Arr => Number(String(value)),
        BdJson.Obj => double.NaN,
        _ => 0,
    };

    [GeneratedRegex(@"\A[+-]?(?:[0-9]+\.?[0-9]*(?:[eE][+-]?[0-9]+)?|\.[0-9]+(?:[eE][+-]?[0-9]+)?)\z")]
    private static partial Regex DecimalLiteral();

    /// <summary><c>Number(string)</c>: hex, binary and octal literals, <c>Infinity</c>, whitespace, <c>""</c> → 0.</summary>
    public static double Number(string raw)
    {
        var s = Trim(raw);
        switch (s)
        {
            case "": return 0;
            case "Infinity" or "+Infinity": return double.PositiveInfinity;
            case "-Infinity": return double.NegativeInfinity;
        }

        if (s.Length >= 2 && s[0] == '0')
        {
            var radix = s[1] switch { 'x' or 'X' => 16, 'b' or 'B' => 2, 'o' or 'O' => 8, _ => 0 };
            if (radix > 0)
            {
                if (s.Length == 2) return double.NaN;
                var value = 0.0;
                foreach (var c in s.AsSpan(2))
                {
                    if (!char.IsAsciiHexDigit(c)) return double.NaN;
                    var digit = Convert.ToInt32(c.ToString(), 16);
                    if (digit >= radix) return double.NaN;
                    value = value * radix + digit;
                }

                return value;
            }
        }

        return DecimalLiteral().IsMatch(s)
            ? double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)
            : double.NaN;
    }

    /// <summary>
    /// Number::toString(10): the shortest digits that round-trip, laid out with
    /// JS's thresholds for exponent form (1e21 and 1e-7).
    /// </summary>
    public static string String(double n)
    {
        if (double.IsNaN(n)) return "NaN";
        if (double.IsInfinity(n)) return n > 0 ? "Infinity" : "-Infinity";
        if (n == 0) return "0";
        if (n < 0) return "-" + String(-n);
        var (digits, point) = ShortestDigits(n);
        var k = digits.Length;
        if (k <= point && point <= 21) return digits + new string('0', point - k);
        if (point is >= 1 and <= 21) return digits[..point] + "." + digits[point..];
        if (point is >= -5 and <= 0) return "0." + new string('0', -point) + digits;
        var e = point - 1;
        var mantissa = k == 1 ? digits : digits[..1] + "." + digits[1..];
        return $"{mantissa}e{(e < 0 ? "-" : "+")}{Math.Abs(e).ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Digits and decimal point such that n = 0.d1d2…dk × 10^point.</summary>
    private static (string Digits, int Point) ShortestDigits(double n)
    {
        // "R" is the shortest text that reads back as the same number, in one
        // of two layouts: "1234.5" or "1.2345E+30".
        var text = n.ToString("R", CultureInfo.InvariantCulture);
        var exponent = 0;
        var e = text.IndexOf('E');
        if (e >= 0)
        {
            exponent = int.Parse(text.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            text = text[..e];
        }

        var dot = text.IndexOf('.');
        var point = (dot < 0 ? text.Length : dot) + exponent;
        var digits = text.Replace(".", "", StringComparison.Ordinal);
        var significant = digits.TrimStart('0');
        point -= digits.Length - significant.Length;
        return (significant.TrimEnd('0'), point);
    }

    /// <summary>
    /// Number.prototype.toFixed: the exact binary value, ties away from zero,
    /// and String(x) at or above 1e21.
    /// </summary>
    public static string ToFixed(double n, int decimals)
    {
        var places = Math.Clamp(decimals, 0, 100);
        if (double.IsNaN(n)) return "NaN";
        if (double.IsInfinity(n) || Math.Abs(n) >= 1e21) return String(n);
        // n = mantissa × 2^exponent, so scaling by 10^places stays exact.
        var bits = BitConverter.DoubleToInt64Bits(Math.Abs(n));
        var biased = (int)(bits >> 52);
        var mantissa = bits & 0xF_FFFF_FFFF_FFFF;
        if (biased == 0) biased = 1;
        else mantissa |= 1L << 52;
        var exponent = biased - 1075;
        var scaled = mantissa * BigInteger.Pow(10, places);
        var rounded = exponent >= 0
            ? scaled << exponent
            : (scaled + (BigInteger.One << (-exponent - 1))) >> -exponent;
        var digits = rounded.ToString(CultureInfo.InvariantCulture).PadLeft(places + 1, '0');
        // `-0.0001` keeps its sign ("-0.00"); negative zero does not.
        var sign = n < 0 ? "-" : "";
        return places == 0 ? sign + digits : $"{sign}{digits[..^places]}.{digits[^places..]}";
    }

    /// <summary><c>Math.round</c>: halves round toward +∞.</summary>
    public static double Round(double n)
    {
        if (!double.IsFinite(n)) return n;
        var floor = Math.Floor(n);
        return n - floor >= 0.5 ? floor + 1 : floor;
    }

    /// <summary>JS <c>String.prototype.trim</c> whitespace: WhiteSpace and LineTerminator.</summary>
    public static bool IsWhitespace(char c) =>
        c is '\t' or '\n' or '\u000B' or '\f' or '\r' or ' ' or '\u00A0' or '\uFEFF' or '\u2028' or '\u2029'
        || (c > '\u00FF' && CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator);

    public static string Trim(string s)
    {
        var start = 0;
        var end = s.Length;
        while (start < end && IsWhitespace(s[start])) start++;
        while (end > start && IsWhitespace(s[end - 1])) end--;
        return s[start..end];
    }

    /// <summary>The same set as a regex class body, for patterns written with JS's <c>\s</c>.</summary>
    internal const string WsClass = @"\t\n\u000B\f\r \u00A0\uFEFF\u2028\u2029\p{Zs}";

    /// <summary>
    /// <c>toUpperCase()</c>. .NET maps one character to one, so the letters
    /// JS makes longer (ß → SS) come from a table.
    /// </summary>
    public static string Upper(string s)
    {
        var upper = s.ToUpperInvariant();
        if (System.Text.Ascii.IsValid(s)) return upper;
        var text = new StringBuilder(s.Length + 4);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == 'ı') text.Append('I');
            else if (FormsData.UpperExpansions.TryGetValue(s[i], out var longer)) text.Append(longer);
            else text.Append(upper[i]);
        }

        return text.ToString();
    }

    /// <summary><c>toLowerCase()</c>, with JS's two extra rules: İ, and a sigma that ends a word.</summary>
    public static string Lower(string s)
    {
        var lower = s.ToLowerInvariant();
        if (!s.Contains('İ') && !s.Contains('Σ')) return lower;
        var text = new StringBuilder(s.Length + 2);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == 'İ') text.Append("i\u0307");
            else if (s[i] == 'Σ') text.Append(EndsWord(s, i) ? 'ς' : 'σ');
            else text.Append(lower[i]);
        }

        return text.ToString();
    }

    private static bool EndsWord(string s, int at)
    {
        bool Cased(int step)
        {
            var i = at + step;
            while (i >= 0 && i < s.Length && Ignorable(s[i])) i += step;
            return i >= 0 && i < s.Length && char.IsLetter(s, i)
                && char.GetUnicodeCategory(s[i]) != UnicodeCategory.OtherLetter;
        }

        return Cased(-1) && !Cased(1);
    }

    private static bool Ignorable(char c) =>
        c is '\'' or '.' or ':' or '\u00B7' or '\u2019'
        || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.Format or UnicodeCategory.ModifierLetter or UnicodeCategory.ModifierSymbol;
}
