using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>A stretch of text drawn one way.</summary>
internal sealed record BdTextRun(
    string Text,
    bool Bold = false,
    bool Italic = false,
    bool Strike = false,
    bool Underline = false,
    bool Code = false,
    bool Quote = false,
    int? Heading = null,
    string? Link = null);

/// <summary>
/// The small HTML dialect BD forms use, read into styled text: <c>richtext</c>
/// content, which the server has sanitized. The same reading as the other
/// native renderers'.
/// </summary>
internal static partial class BdHtml
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>A tag (<see cref="Name"/>, lower case) or the text between two.</summary>
    internal readonly record struct Piece(string? Name, bool IsEnd, string Body)
    {
        internal bool IsText => Name is null;
    }

    internal static IEnumerable<Piece> Pieces(string html)
    {
        var i = 0;
        while (i < html.Length)
        {
            var close = html[i] == '<' ? html.IndexOf('>', i) : -1;
            if (close >= 0)
            {
                var tag = html[(i + 1)..close];
                i = close + 1;
                if (tag.StartsWith('!')) continue;
                var isEnd = tag.StartsWith('/');
                var body = isEnd ? tag[1..] : tag;
                yield return new Piece(string.Concat(body.TakeWhile(char.IsAsciiLetterOrDigit)).ToLowerInvariant(), isEnd, body);
                continue;
            }

            // Text up to the next tag. A stray "<" with no ">" after it is text.
            var next = html.IndexOf('<', html[i] == '<' ? i + 1 : i);
            if (next < 0) next = html.Length;
            yield return new Piece(null, false, Spaces().Replace(DecodeEntities(html[i..next]), " "));
            i = next;
        }
    }

    internal static IReadOnlyList<BdTextRun> Runs(string html)
    {
        var runs = new List<BdTextRun>();
        var plain = new StringBuilder();
        var (bold, italic, underline, strike, code, quote) = (0, 0, 0, 0, 0, 0);
        int? heading = null;
        var links = new Stack<string?>();
        var lists = new Stack<(bool Ordered, int Count)>();
        var (paragraphDue, atLineStart) = (false, true);

        void Add(BdTextRun run)
        {
            runs.Add(run);
            plain.Append(run.Text);
        }

        void NewLine(int count = 1)
        {
            if (plain.Length == 0) return;
            // Never more than one blank line in a row.
            var have = plain[^1] != '\n' ? 0 : plain.Length > 1 && plain[^2] == '\n' ? 2 : 1;
            if (count > have) Add(new BdTextRun(new string('\n', count - have)));
            atLineStart = true;
        }

        void ParagraphDue(bool when)
        {
            if (when) paragraphDue = true;
        }

        foreach (var piece in Pieces(html))
        {
            if (piece.IsText)
            {
                var text = atLineStart || paragraphDue ? piece.Body.TrimStart(' ') : piece.Body;
                if (text.Length == 0) continue;
                if (paragraphDue) NewLine(2);
                paragraphDue = false;
                Add(new BdTextRun(
                    text, bold > 0 || heading is not null, italic > 0 || quote > 0, strike > 0, underline > 0, code > 0, quote > 0,
                    heading, links.TryPeek(out var link) ? link : null));
                atLineStart = false;
                continue;
            }

            var isEnd = piece.IsEnd;
            int Nest(int depth) => isEnd ? Math.Max(0, depth - 1) : depth + 1;
            switch (piece.Name)
            {
                case "b" or "strong": bold = Nest(bold); break;
                case "i" or "em": italic = Nest(italic); break;
                case "u": underline = Nest(underline); break;
                case "s" or "strike" or "del": strike = Nest(strike); break;
                case "code": code = Nest(code); break;
                case "a":
                    if (!isEnd) links.Push(Attribute("href", piece.Body) is { } href ? SafeLink(href) : null);
                    else links.TryPop(out _);
                    break;
                case "br":
                    NewLine();
                    paragraphDue = false;
                    break;
                case "p" or "div" or "pre":
                    ParagraphDue(isEnd || plain.Length > 0);
                    break;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    ParagraphDue(isEnd || plain.Length > 0);
                    heading = isEnd ? null : piece.Name[1] - '0';
                    break;
                case "blockquote":
                    ParagraphDue(isEnd || plain.Length > 0);
                    quote = Nest(quote);
                    break;
                case "ul" or "ol":
                    if (isEnd) lists.TryPop(out _);
                    ParagraphDue(lists.Count == 0 && (isEnd || plain.Length > 0));
                    if (!isEnd) lists.Push((piece.Name == "ol", 0));
                    break;
                case "li" when !isEnd:
                    NewLine(paragraphDue ? 2 : 1);
                    paragraphDue = false;
                    var marker = "•";
                    if (lists.TryPop(out var list))
                    {
                        lists.Push((list.Ordered, list.Count + 1));
                        if (list.Ordered) marker = string.Create(CultureInfo.InvariantCulture, $"{list.Count + 1}.");
                    }

                    Add(new BdTextRun($"{new string(' ', 4 * Math.Max(lists.Count - 1, 0))}{marker} "));
                    atLineStart = true;
                    break;
            }
        }

        while (runs.Count > 0 && runs[^1].Text.EndsWith('\n'))
        {
            var text = runs[^1].Text.TrimEnd('\n');
            if (text.Length > 0) runs[^1] = runs[^1] with { Text = text };
            else runs.RemoveAt(runs.Count - 1);
        }

        return runs;
    }

    private static string? Attribute(string name, string tag)
    {
        var match = Regex.Match(tag, $"""{name}\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Groups.Values.Skip(1).FirstOrDefault(group => group.Success) is { } value ? DecodeEntities(value.Value) : null;
    }

    /// <summary>Only links a visitor can safely open: web, mail and phone.</summary>
    internal static string? SafeLink(string raw)
    {
        var text = raw.Trim();
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto" or "tel" ? text : null;
    }

    private static readonly Dictionary<string, string> Named = new()
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = "\u00A0",
        ["mdash"] = "—", ["ndash"] = "–", ["hellip"] = "…", ["rsquo"] = "’", ["lsquo"] = "‘",
        ["rdquo"] = "”", ["ldquo"] = "“", ["copy"] = "©", ["reg"] = "®", ["trade"] = "™", ["bull"] = "•",
    };

    [GeneratedRegex("&([^;]{1,11});")]
    private static partial Regex Entity();

    internal static string DecodeEntities(string text) => Entity().Replace(text, match =>
    {
        var name = match.Groups[1].Value;
        if (name[0] != '#') return Named.GetValueOrDefault(name, match.Value);
        var hex = name.Length > 1 && name[1] is 'x' or 'X';
        return int.TryParse(name.AsSpan(hex ? 2 : 1), hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var code)
            && Rune.IsValid(code) ? new Rune(code).ToString() : match.Value;
    });

    internal static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);
}
