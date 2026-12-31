using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BusinessDash;

/// <summary>
/// A blog post's HTML made safe, and the small things every post shows.
/// </summary>
/// <remarks>
/// A post's <c>content</c> is HTML from the BusinessDash editor, returned as it
/// was saved. <see cref="Safe"/> writes out only the tags and attributes on the
/// lists below, with every value escaped again; everything else becomes text. It
/// is the web starters' <c>safePostHtml</c> line for line, and
/// <c>post-html-parity.json</c> in the tests holds the cases every starter's port
/// must answer the same way. The app never shows this HTML as a web page:
/// <see cref="PostBlocks"/> reads it into native pieces.
/// </remarks>
public static partial class PostHtml
{
    private static readonly HashSet<string> AllowedTags =
    [
        "a", "abbr", "b", "blockquote", "br", "caption", "code", "del", "div", "em",
        "figcaption", "figure", "h1", "h2", "h3", "h4", "h5", "h6", "hr", "i", "img",
        "ins", "kbd", "li", "mark", "ol", "p", "pre", "s", "small", "span", "strong",
        "sub", "sup", "table", "tbody", "td", "tfoot", "th", "thead", "tr", "u", "ul",
    ];

    private static readonly HashSet<string> VoidTags = ["br", "hr", "img"];

    /// <summary>Tags whose whole content goes, not only the tag.</summary>
    private static readonly HashSet<string> DroppedWithContent =
        ["script", "style", "iframe", "object", "embed", "template", "noscript", "textarea", "select"];

    private static readonly HashSet<string> AnyTagAttributes = ["title", "id", "class"];

    private static readonly Dictionary<string, HashSet<string>> TagAttributes = new()
    {
        ["a"] = ["href"],
        ["img"] = ["src", "alt", "width", "height", "loading"],
        ["td"] = ["colspan", "rowspan"],
        ["th"] = ["colspan", "rowspan", "scope"],
        ["ol"] = ["start"],
    };

    // JavaScript's \s, which the web starters' patterns use. C#'s \s differs at the edges.
    private const string Space = "\\t\\n\\u000B\\f\\r \\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000\\ufeff";

    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Make a post's HTML safe.</summary>
    public static string Safe(string html)
    {
        var output = new StringBuilder();
        var open = new List<string>();
        string? dropping = null;
        var i = 0;
        while (i < html.Length)
        {
            var lt = html.IndexOf('<', i);
            if (lt == -1)
            {
                if (dropping is null) output.Append(EscapeText(html[i..]));
                break;
            }

            if (dropping is null) output.Append(EscapeText(html[i..lt]));
            if (string.CompareOrdinal(html, lt, "<!--", 0, 4) == 0)
            {
                var end = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                i = end == -1 ? html.Length : end + 3;
                continue;
            }

            if (ReadTag(html, lt) is not { } tag)
            {
                if (dropping is null) output.Append("&lt;");
                i = lt + 1;
                continue;
            }

            i = tag.End;
            var name = tag.Name.ToLowerInvariant();
            if (dropping is not null)
            {
                if (tag.Closing && name == dropping) dropping = null;
                continue;
            }

            if (DroppedWithContent.Contains(name))
            {
                if (!tag.Closing && !tag.Attributes.EndsWith('/')) dropping = name;
                continue;
            }

            if (!AllowedTags.Contains(name)) continue;
            if (tag.Closing)
            {
                var at = open.LastIndexOf(name);
                if (at == -1) continue;
                // Close anything left open inside it, so the nesting stays whole.
                CloseDownTo(at);
                continue;
            }

            var attributes = SafeAttributes(name, tag.Attributes);
            output.Append('<').Append(name).Append(attributes).Append('>');
            if (!VoidTags.Contains(name)) open.Add(name);
        }

        CloseDownTo(0);
        return output.ToString();

        void CloseDownTo(int count)
        {
            for (var at = open.Count - 1; at >= count; at--) output.Append("</").Append(open[at]).Append('>');
            open.RemoveRange(count, open.Count - count);
        }
    }

    private static string SafeAttributes(string tag, string raw)
    {
        var allowed = TagAttributes.GetValueOrDefault(tag);
        var attributes = new StringBuilder();
        var external = false;
        foreach (Match match in Attribute().Matches(raw))
        {
            var key = match.Groups[1].Value.ToLowerInvariant();
            if (!AnyTagAttributes.Contains(key) && allowed?.Contains(key) != true) continue;
            var value = match.Groups[2].Success ? match.Groups[2].Value
                : match.Groups[3].Success ? match.Groups[3].Value
                : match.Groups[4].Value;
            if (key is "href" or "src")
            {
                if (SafeUrl(value) is not { } url) continue;
                value = url;
                if (key == "href" && WebHref().IsMatch(value)) external = true;
            }

            attributes.Append(' ').Append(key).Append("=\"").Append(EscapeText(value).Replace("\"", "&quot;")).Append('"');
        }

        if (tag == "a" && external) attributes.Append(" target=\"_blank\" rel=\"noopener noreferrer nofollow\"");
        if (tag == "img" && !LazyLoading().IsMatch(attributes.ToString())) attributes.Append(" loading=\"lazy\"");
        return attributes.ToString();
    }

    /// <summary>Minutes to read a post: its words at 230 a minute, at least one.</summary>
    public static int ReadingMinutes(string? html)
    {
        var words = Spaces().Split(AnyTag().Replace(html ?? "", " ")).Count(word => word.Length > 0);
        return Math.Max(1, (int)Math.Round(words / 230.0, MidpointRounding.AwayFromZero));
    }

    /// <summary>"November 18, 2026" (in UTC), or "" without a date.</summary>
    public static string Date(string? iso) => FormatDate(iso, brief: false);

    /// <summary>A time without an offset is taken as UTC.</summary>
    internal static string FormatDate(string? iso, bool brief)
    {
        // Must start like an ISO date: the parser alone would take "12:30" as today.
        if (iso is null || !IsoDate().IsMatch(iso.Trim())) return "";
        if (!DateTimeOffset.TryParse(
                iso.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var day))
        {
            return "";
        }

        return day.ToString(brief ? "MMM d, yyyy" : "MMMM d, yyyy", CultureInfo.InvariantCulture);
    }

    private sealed record Tag(string Name, bool Closing, string Attributes, int End);

    /// <summary>
    /// The tag starting at a '&lt;', as the web starters' pattern reads it: a name,
    /// then anything up to '&gt;', where a quoted value may hold a '&gt;'. Null when
    /// it isn't one, such as <c>a &lt; b</c> or an unclosed quote. Scanned by hand,
    /// so a long hostile tag can't make a pattern backtrack.
    /// </summary>
    private static Tag? ReadTag(string html, int start)
    {
        var i = start + 1;
        var closing = i < html.Length && html[i] == '/';
        if (closing) i++;
        var nameStart = i;
        if (i >= html.Length || !char.IsAsciiLetter(html[i])) return null;
        while (i < html.Length && char.IsAsciiLetterOrDigit(html[i])) i++;
        var name = html[nameStart..i];
        // The name must not run on into a word character.
        if (i < html.Length && html[i] == '_') return null;
        var attributesStart = i;
        while (i < html.Length)
        {
            switch (html[i])
            {
                case '>':
                    return new Tag(name, closing, html[attributesStart..i], i + 1);
                case '"' or '\'':
                    var close = html.IndexOf(html[i], i + 1);
                    if (close == -1) return null;
                    i = close + 1;
                    break;
                default:
                    i++;
                    break;
            }
        }

        return null;
    }

    /// <summary>An entity already in the text (&amp;amp; &amp;#8217;) stays one.</summary>
    private static string EscapeText(string value) =>
        BareAmpersand().Replace(value, "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>The character for a numeric reference; the replacement character for one that can't be.</summary>
    internal static string FromCode(string digits, bool hex)
    {
        var read = hex
            ? int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
            : int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out code);
        return read && code > 0 && Rune.TryCreate(code, out var rune) ? rune.ToString() : "\uFFFD";
    }

    private static string DecodeEntities(string value)
    {
        value = HexReference().Replace(value, match => FromCode(match.Groups[1].Value, hex: true));
        value = DecimalReference().Replace(value, match => FromCode(match.Groups[1].Value, hex: false));
        return value
            .Replace("&colon;", ":", StringComparison.OrdinalIgnoreCase)
            .Replace("&tab;", "\t", StringComparison.OrdinalIgnoreCase)
            .Replace("&newline;", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>http(s), mailto, tel, a path on the website, or a #fragment.</summary>
    private static string? SafeUrl(string raw)
    {
        // Browsers ignore control characters and spaces inside a scheme
        // ("java\nscript:"), so they go before the check.
        var value = ControlAndSpace().Replace(DecodeEntities(raw), "");
        if (SafeScheme().IsMatch(value)) return raw.Trim();
        if (AnyScheme().IsMatch(value) || value.StartsWith("//", StringComparison.Ordinal)) return null;
        return raw.Trim();
    }

    [GeneratedRegex("([^" + Space + "\"'>/=]+)(?:[" + Space + "]*=[" + Space + "]*(?:\"([^\"]*)\"|'([^']*)'|([^" + Space + "\"'>]+)))?")]
    private static partial Regex Attribute();

    [GeneratedRegex("&(?![a-zA-Z][a-zA-Z0-9]{1,31};|#[0-9]{1,7};|#x[0-9a-fA-F]{1,6};)")]
    private static partial Regex BareAmpersand();

    [GeneratedRegex("[" + Space + "]loading=")]
    private static partial Regex LazyLoading();

    [GeneratedRegex("[" + Space + "]+")]
    private static partial Regex Spaces();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex AnyTag();

    [GeneratedRegex("^https?:", AnyCase)]
    private static partial Regex WebHref();

    [GeneratedRegex("^[0-9]{4}-[0-9]{2}-[0-9]{2}($|[Tt ])")]
    private static partial Regex IsoDate();

    [GeneratedRegex("&#x([0-9a-f]+);?", AnyCase)]
    private static partial Regex HexReference();

    [GeneratedRegex("&#([0-9]+);?")]
    private static partial Regex DecimalReference();

    [GeneratedRegex("[\\u0000- \\u007f-\\u009f]")]
    private static partial Regex ControlAndSpace();

    [GeneratedRegex("^(https?:|mailto:|tel:)", AnyCase)]
    private static partial Regex SafeScheme();

    [GeneratedRegex("^[a-z][a-z0-9+.-]*:", AnyCase)]
    private static partial Regex AnyScheme();
}
