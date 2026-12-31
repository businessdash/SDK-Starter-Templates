using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>One shape of an icon, as path data in a 24 × 24 box.</summary>
internal sealed record BdIconPath(string Data, bool Filled);

/// <summary>
/// Just enough SVG for the icons BD serves (Lucide): circle, ellipse, line,
/// path, polygon, polyline and rect. Every shape becomes path data with one
/// space between numbers, which WPF's geometry parser reads.
/// </summary>
internal static partial class BdSvg
{
    [GeneratedRegex(@"<(circle|ellipse|line|path|polygon|polyline|rect)\b([^>]*?)/?>")]
    private static partial Regex Element();

    [GeneratedRegex("([a-zA-Z][\\w:-]*)\\s*=\\s*\"([^\"]*)\"")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"\G[\s,]*([-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?)")]
    private static partial Regex Number();

    [GeneratedRegex(@"\G[\s,]*([01])")]
    private static partial Regex Flag();

    internal static IReadOnlyList<BdIconPath> Paths(string svg)
    {
        var paths = new List<BdIconPath>();
        foreach (Match match in Element().Matches(svg))
        {
            var attributes = Attribute().Matches(match.Groups[2].Value)
                .DistinctBy(a => a.Groups[1].Value).ToDictionary(a => a.Groups[1].Value, a => a.Groups[2].Value);
            double N(string key) => attributes.TryGetValue(key, out var raw)
                && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var data = match.Groups[1].Value switch
            {
                "path" => PathData(attributes.GetValueOrDefault("d", "")),
                "circle" => Ellipse(N("cx"), N("cy"), N("r"), N("r")),
                "ellipse" => Ellipse(N("cx"), N("cy"), N("rx"), N("ry")),
                "line" => Invariant($"M {N("x1")} {N("y1")} L {N("x2")} {N("y2")}"),
                "rect" => Rect(N("x"), N("y"), N("width"), N("height"),
                    N(attributes.ContainsKey("rx") ? "rx" : "ry"), N(attributes.ContainsKey("ry") ? "ry" : "rx")),
                "polygon" => PathData($"M {attributes.GetValueOrDefault("points")} Z"),
                _ => PathData($"M {attributes.GetValueOrDefault("points")}"),
            };
            if (data is not null) paths.Add(new BdIconPath(data, attributes.GetValueOrDefault("fill") == "currentColor"));
        }

        return paths;
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static string Ellipse(double cx, double cy, double rx, double ry) => Invariant(
        $"M {cx - rx} {cy} A {rx} {ry} 0 1 0 {cx + rx} {cy} A {rx} {ry} 0 1 0 {cx - rx} {cy} Z");

    private static string Rect(double x, double y, double w, double h, double rx, double ry)
    {
        (rx, ry) = (Math.Clamp(rx, 0, w / 2), Math.Clamp(ry, 0, h / 2));
        return rx <= 0 || ry <= 0
            ? Invariant($"M {x} {y} L {x + w} {y} L {x + w} {y + h} L {x} {y + h} Z")
            : Invariant($"M {x + rx} {y} L {x + w - rx} {y} A {rx} {ry} 0 0 1 {x + w} {y + ry} L {x + w} {y + h - ry} A {rx} {ry} 0 0 1 {x + w - rx} {y + h} L {x + rx} {y + h} A {rx} {ry} 0 0 1 {x} {y + h - ry} L {x} {y + ry} A {rx} {ry} 0 0 1 {x + rx} {y} Z");
    }

    /// <summary>
    /// Path data with its numbers spaced out: Lucide packs them
    /// (<c>a.5.5 0 01.7 0</c>). Null when it isn't path data.
    /// </summary>
    internal static string? PathData(string raw)
    {
        var data = new StringBuilder();
        var i = 0;
        while (true)
        {
            while (i < raw.Length && (char.IsWhiteSpace(raw[i]) || raw[i] == ',')) i++;
            if (i >= raw.Length) break;
            var command = raw[i++];
            var count = char.ToUpperInvariant(command) switch
            {
                'M' or 'L' or 'T' => 2,
                'H' or 'V' => 1,
                'C' => 6,
                'S' or 'Q' => 4,
                'A' => 7,
                'Z' => 0,
                _ => -1,
            };
            if (count < 0 || (data.Length == 0 && command is not ('M' or 'm'))) return null;
            data.Append(data.Length > 0 ? " " : "").Append(command);
            if (count == 0) continue;
            var read = 0;
            while (true)
            {
                // An arc's fourth and fifth numbers are flags, one digit each.
                var pattern = count == 7 && read % 7 is 3 or 4 ? Flag() : Number();
                var match = pattern.Match(raw, i);
                if (!match.Success) break;
                data.Append(' ').Append(match.Groups[1].Value);
                i = match.Index + match.Length;
                read++;
            }

            if (read == 0 || read % count != 0) return null;
        }

        return data.Length == 0 ? null : data.ToString();
    }
}
