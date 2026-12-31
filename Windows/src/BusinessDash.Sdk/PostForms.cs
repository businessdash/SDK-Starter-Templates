using System.Text;
using System.Text.RegularExpressions;

namespace BusinessDash;

/// <summary>A post's HTML between its forms, or one of its forms, in the order they come.</summary>
public abstract record PostPart
{
    private PostPart()
    {
    }

    /// <summary>Safe HTML, as <see cref="PostHtml.Safe"/> wrote it. Never only spaces.</summary>
    public sealed record Html(string Content) : PostPart;

    /// <summary>A form where the post's author put it.</summary>
    /// <param name="Slug">What <c>BdForm</c> and <c>BdFormController</c> take.</param>
    /// <param name="Name">The form's name, from the marker's link.</param>
    /// <param name="Url">A page to fill it in on the web, or null when the marker has none.</param>
    public sealed record Form(string Slug, string Name, string? Url) : PostPart;
}

/// <summary>
/// A post cut at its forms: <c>splitPostForms</c> from the JavaScript SDK, in C#.
/// </summary>
/// <remarks>
/// <para>
/// A post never holds a form itself, only a marker where one goes:
/// <c>&lt;div class="bd-form-embed bd-form-id--ID bd-form--SLUG"&gt;&lt;a href="LINK"&gt;Name&lt;/a&gt;&lt;/div&gt;</c>.
/// BusinessDash takes out the marker of a form that's off or deleted as the post
/// is read, and keeps the slug and link current.
/// </para>
/// <para>
/// A form inside a quote, a list or a table stays the link it is there, because
/// cutting the post in the middle of one would break it. The app draws a form by
/// its slug, so a marker without one stays a link too. <c>post-forms-parity.json</c>
/// in the tests holds where the SDK cuts a set of posts, and this must cut them
/// the same.
/// </para>
/// </remarks>
public static partial class PostForms
{
    private static readonly HashSet<string> VoidTags = ["br", "hr", "img", "input", "source", "wbr"];

    // JavaScript's \s, which the SDK's patterns and trim() use. C#'s \s differs at the edges.
    private const string Space = "\\t\\n\\u000B\\f\\r \\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000\\ufeff";

    private static readonly char[] Spaces =
    [
        '\t', '\n', '\u000B', '\f', '\r', ' ', '\u00a0', '\u1680', '\u2000', '\u2001', '\u2002', '\u2003', '\u2004',
        '\u2005', '\u2006', '\u2007', '\u2008', '\u2009', '\u200a', '\u2028', '\u2029', '\u202f', '\u205f', '\u3000', '\ufeff',
    ];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The post as the HTML between its forms, and the forms, in order. Give it
    /// HTML that <see cref="PostHtml.Safe"/> made.
    /// </summary>
    public static IReadOnlyList<PostPart> Split(string html)
    {
        var parts = new List<PostPart>();
        var from = 0;
        var depth = 0;
        // Where the open <div> starts, where its inside starts, and its attributes.
        (int Start, int Inner, string Attributes)? open = null;
        foreach (Match tag in Tag().Matches(html))
        {
            var name = tag.Groups[2].Value.ToLowerInvariant();
            if (VoidTags.Contains(name)) continue;
            if (tag.Groups[1].Value != "/")
            {
                if (depth == 0 && name == "div") open = (tag.Index, tag.Index + tag.Length, tag.Groups[3].Value);
                depth++;
                continue;
            }

            depth = Math.Max(0, depth - 1);
            if (depth > 0 || open is not { } div) continue;
            open = null;
            if (Read(div.Attributes, html[div.Inner..tag.Index]) is not { } form) continue;
            Add(parts, html[from..div.Start]);
            parts.Add(form);
            from = tag.Index + tag.Length;
        }

        Add(parts, html[from..]);
        return parts;
    }

    private static void Add(List<PostPart> parts, string piece)
    {
        if (piece.Trim(Spaces).Length > 0) parts.Add(new PostPart.Html(piece));
    }

    /// <summary>The form a <c>&lt;div&gt;</c> stands for, from its attributes and what's inside it.</summary>
    private static PostPart.Form? Read(string attributes, string inner)
    {
        var classes = Attribute(ClassAttribute(), attributes).Split(Spaces, StringSplitOptions.RemoveEmptyEntries);
        if (!classes.Contains("bd-form-embed")) return null;
        var marked = classes.FirstOrDefault(name => name.StartsWith("bd-form--", StringComparison.Ordinal));
        if (marked is null || PercentDecoded(marked["bd-form--".Length..]) is not { Length: > 0 } slug) return null;
        var link = Link().Match(inner);
        var url = link.Success ? Attribute(HrefAttribute(), link.Groups[1].Value) : "";
        var name = string.Join(' ', Decode(AnyTag().Replace(inner, "")).Split(Spaces, StringSplitOptions.RemoveEmptyEntries));
        return new PostPart.Form(slug, name, Web().IsMatch(url) ? url : null);
    }

    /// <summary>One attribute's value, decoded, or "".</summary>
    private static string Attribute(Regex pattern, string attributes)
    {
        var found = pattern.Match(attributes);
        if (!found.Success) return "";
        return Decode(found.Groups[1].Success ? found.Groups[1].Value : found.Groups[2].Value);
    }

    /// <summary>The entities <see cref="PostHtml.Safe"/> writes, and the common ones it keeps.</summary>
    private static string Decode(string value)
    {
        value = value.Replace("&nbsp;", " ", StringComparison.Ordinal)
            .Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&gt;", ">", StringComparison.Ordinal)
            .Replace("&quot;", "\"", StringComparison.Ordinal);
        return Apostrophe().Replace(value, "'").Replace("&amp;", "&", StringComparison.Ordinal);
    }

    /// <summary><c>%XX</c> decoded as <c>decodeURIComponent</c> does it. Null when it isn't valid.</summary>
    internal static string? PercentDecoded(string text)
    {
        var decoded = new StringBuilder(text.Length);
        // The bytes of the %XX in a row, which together make one or more characters.
        var bytes = new List<byte>();
        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] == '%')
            {
                if (at + 2 >= text.Length || !char.IsAsciiHexDigit(text[at + 1]) || !char.IsAsciiHexDigit(text[at + 2])) return null;
                bytes.Add(Convert.ToByte(text.Substring(at + 1, 2), 16));
                at += 2;
                continue;
            }

            if (!Flush()) return null;
            decoded.Append(text[at]);
        }

        return Flush() ? decoded.ToString() : null;

        bool Flush()
        {
            if (bytes.Count == 0) return true;
            try
            {
                decoded.Append(StrictUtf8.GetString([.. bytes]));
            }
            catch (DecoderFallbackException)
            {
                return false;
            }

            bytes.Clear();
            return true;
        }
    }

    // The SDK's patterns, with JavaScript's ASCII-only \b and letters spelled out in both cases.
    [GeneratedRegex("<(/?)([a-zA-Z][a-zA-Z0-9]*)(?![a-zA-Z0-9_])((?:[^>\"']|\"[^\"]*\"|'[^']*')*)>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex("<[aA](?![a-zA-Z0-9_])((?:[^>\"']|\"[^\"]*\"|'[^']*')*)>", RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    // Each letter in either case, spelled out: case-blind matching in .NET also takes letters
    // such as the long s (ſ) that JavaScript's doesn't.
    [GeneratedRegex("(?:^|[" + Space + "])[cC][lL][aA][sS][sS][" + Space + "]*=[" + Space + "]*(?:\"([^\"]*)\"|'([^']*)')", RegexOptions.CultureInvariant)]
    private static partial Regex ClassAttribute();

    [GeneratedRegex("(?:^|[" + Space + "])[hH][rR][eE][fF][" + Space + "]*=[" + Space + "]*(?:\"([^\"]*)\"|'([^']*)')", RegexOptions.CultureInvariant)]
    private static partial Regex HrefAttribute();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex AnyTag();

    [GeneratedRegex("&#0*39;|&apos;")]
    private static partial Regex Apostrophe();

    [GeneratedRegex("^[hH][tT][tT][pP][sS]?://", RegexOptions.CultureInvariant)]
    private static partial Regex Web();
}
