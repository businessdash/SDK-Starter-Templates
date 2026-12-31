using System.Text.RegularExpressions;

namespace BusinessDash;

/// <summary>A stretch of text with its inline styles.</summary>
/// <param name="Link">http(s), mailto: or tel: only.</param>
public sealed record PostRun(
    string Text, bool Bold = false, bool Italic = false, bool Code = false, bool Strike = false, string? Link = null);

/// <param name="Marker">"1.", "•" or "◦"; empty for a line that continues the item above.</param>
/// <param name="Depth">0 for the outer list, 1 for a list inside it, …</param>
public sealed record PostListItem(string Marker, IReadOnlyList<PostRun> Text, int Depth);

/// <param name="IsHeader">Every cell is a <c>th</c>, or the row is in <c>thead</c>.</param>
public sealed record PostTableRow(IReadOnlyList<IReadOnlyList<PostRun>> Cells, bool IsHeader);

/// <summary>One piece of a post.</summary>
public abstract record PostBlock
{
    private PostBlock()
    {
    }

    public sealed record Heading(int Level, IReadOnlyList<PostRun> Text) : PostBlock;

    public sealed record Paragraph(IReadOnlyList<PostRun> Text) : PostBlock;

    public sealed record Quote(IReadOnlyList<PostRun> Text) : PostBlock;

    public sealed record ItemList(IReadOnlyList<PostListItem> Items) : PostBlock;

    public sealed record Code(string Text) : PostBlock;

    /// <param name="Layout">
    /// The width and side the writer picked, read from the picture's <c>bd-img-*</c>
    /// classes. Null for a picture without them, which is shown as it is.
    /// </param>
    public sealed record Image(string Url, string Alt, BdWrappedImageLayout? Layout = null) : PostBlock;

    /// <summary>A photo's caption (<c>figcaption</c>) or a table's (<c>caption</c>).</summary>
    public sealed record Caption(IReadOnlyList<PostRun> Text) : PostBlock;

    public sealed record Table(IReadOnlyList<PostTableRow> Rows) : PostBlock;

    public sealed record Rule : PostBlock;
}

/// <summary>
/// A post's body as native pieces (a heading, a paragraph, a list, a photo…) for
/// an app to draw with its own controls. The HTML goes through
/// <see cref="PostHtml.Safe"/> first, so what is read here is well nested and
/// holds only allowed tags, and nothing in a post ever runs.
/// </summary>
/// <remarks>
/// Links keep web, mail and phone addresses only (a path on the website means
/// nothing in an app), and photos need a full http(s) address.
/// </remarks>
public static partial class PostBlocks
{
    /// <summary>A post's HTML as blocks.</summary>
    public static IReadOnlyList<PostBlock> From(string? html)
    {
        var reader = new Reader();
        reader.Read(PostHtml.Safe(html ?? ""));
        return reader.Blocks;
    }

    /// <summary>The text of runs, styles dropped.</summary>
    public static string PlainText(this IEnumerable<PostRun> runs) => string.Concat(runs.Select(run => run.Text));

    private static readonly Dictionary<string, string> Named = new()
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = "\u00a0",
        ["lsquo"] = "‘", ["rsquo"] = "’", ["ldquo"] = "“", ["rdquo"] = "”",
        ["ndash"] = "–", ["mdash"] = "—", ["hellip"] = "…", ["middot"] = "·",
        ["bull"] = "•", ["copy"] = "©", ["reg"] = "®", ["trade"] = "™",
        ["times"] = "×", ["deg"] = "°", ["euro"] = "€", ["pound"] = "£",
    };

    private sealed class ListState(bool ordered, int next)
    {
        public bool Ordered { get; } = ordered;
        public int Next { get; set; } = next;
    }

    private sealed class Reader
    {
        public List<PostBlock> Blocks { get; } = [];

        // The text being gathered, and the inline styles open around it.
        // Underline and highlight (<u>, <mark>) read as plain text.
        private List<PostRun> _inline = [];
        private int _bold;
        private int _italic;
        private int _strike;
        private int _code;
        private readonly List<string?> _links = [];

        // Where the text goes when it's finished.
        private int? _heading;
        private int _quoteDepth;
        private int _preDepth;
        private bool _inCaption;
        private readonly List<ListState> _lists = [];
        private List<PostListItem> _listItems = [];

        /// <summary>One marker per open item; "" once its first line is out.</summary>
        private readonly List<string> _items = [];
        private List<PostTableRow>? _tableRows;
        private List<IReadOnlyList<PostRun>>? _row;
        private bool _rowIsHeader = true;
        private bool _inHead;

        public void Read(string html)
        {
            var at = 0;
            foreach (Match match in TagPattern().Matches(html))
            {
                if (match.Index > at) Text(html[at..match.Index]);
                at = match.Index + match.Length;
                var name = match.Groups[2].Value;
                if (match.Groups[1].Value == "/") Close(name);
                else Open(name, Attributes(match.Groups[3].Value));
            }

            if (at < html.Length) Text(html[at..]);
            FinishParagraph();
            FinishList();
        }

        /// <summary>
        /// A finished block. A list still being gathered goes out first, so a photo
        /// inside a list item lands between its lines, not before them.
        /// </summary>
        private void Emit(PostBlock block)
        {
            FlushList();
            Blocks.Add(block);
        }

        private void FlushList()
        {
            if (_listItems.Count > 0) Blocks.Add(new PostBlock.ItemList(_listItems));
            _listItems = [];
        }

        private void Open(string name, Dictionary<string, string> attributes)
        {
            switch (name)
            {
                case "p" or "div":
                    if (_items.Count > 0 || _row is not null) NewLine();
                    else FinishParagraph();
                    break;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    FinishParagraph();
                    _heading = name[1] - '0';
                    break;
                case "blockquote":
                    FinishParagraph();
                    _quoteDepth++;
                    break;
                case "pre":
                    FinishParagraph();
                    _preDepth++;
                    break;
                case "ul" or "ol":
                    // A list inside an item: the item's text so far is its first line.
                    FinishParagraph();
                    var start = int.TryParse(attributes.GetValueOrDefault("start"), out var number) && number != 0
                        ? number
                        : 1;
                    _lists.Add(new ListState(name == "ol", start));
                    break;
                case "li":
                    FinishParagraph();
                    if (_lists.Count == 0) return;
                    var list = _lists[^1];
                    _items.Add(list.Ordered ? $"{list.Next++}." : _lists.Count == 1 ? "•" : "◦");
                    break;
                case "table":
                    FinishParagraph();
                    _tableRows = [];
                    break;
                case "thead":
                    _inHead = true;
                    break;
                case "tr":
                    _row = [];
                    _rowIsHeader = true;
                    break;
                case "td" or "th":
                    _inline = [];
                    if (name == "td") _rowIsHeader = false;
                    break;
                case "caption" or "figcaption":
                    FinishParagraph();
                    _inCaption = true;
                    break;
                case "img":
                    FinishParagraph();
                    var source = attributes.GetValueOrDefault("src", "");
                    if (WebPhoto().IsMatch(source))
                    {
                        Emit(new PostBlock.Image(
                            source,
                            attributes.GetValueOrDefault("alt", ""),
                            BdWrappedImageLayout.FromClasses(attributes.GetValueOrDefault("class"))));
                    }

                    break;
                case "hr":
                    FinishParagraph();
                    Emit(new PostBlock.Rule());
                    break;
                case "br":
                    NewLine();
                    break;
                case "b" or "strong":
                    _bold++;
                    break;
                case "i" or "em":
                    _italic++;
                    break;
                case "s" or "del":
                    _strike++;
                    break;
                case "code" or "kbd":
                    _code++;
                    break;
                case "a":
                    // A path or a #fragment of the website would go nowhere from an app.
                    var href = attributes.GetValueOrDefault("href");
                    _links.Add(href is not null && OpenLink().IsMatch(href) ? href : null);
                    break;
            }
        }

        private void Close(string name)
        {
            switch (name)
            {
                case "p" or "div":
                    if (_items.Count == 0 && _row is null) FinishParagraph();
                    break;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    FinishParagraph();
                    _heading = null;
                    break;
                case "blockquote":
                    FinishParagraph();
                    if (_quoteDepth > 0) _quoteDepth--;
                    break;
                case "pre":
                    var code = _inline.PlainText();
                    _inline = [];
                    if (!string.IsNullOrWhiteSpace(code)) Emit(new PostBlock.Code(code.Trim('\n')));
                    if (_preDepth > 0) _preDepth--;
                    break;
                case "li":
                    FinishParagraph();
                    DropLast(_items);
                    break;
                case "ul" or "ol":
                    FinishParagraph();
                    DropLast(_lists);
                    if (_lists.Count == 0) FinishList();
                    break;
                case "td" or "th":
                    _row?.Add(Trimmed(_inline));
                    _inline = [];
                    break;
                case "tr":
                    if (_row is { Count: > 0 }) _tableRows?.Add(new PostTableRow(_row, _inHead || _rowIsHeader));
                    _row = null;
                    break;
                case "thead":
                    _inHead = false;
                    break;
                case "table":
                    if (_tableRows is { Count: > 0 }) Emit(new PostBlock.Table(_tableRows));
                    _tableRows = null;
                    break;
                case "caption" or "figcaption":
                    FinishParagraph();
                    _inCaption = false;
                    break;
                case "b" or "strong":
                    if (_bold > 0) _bold--;
                    break;
                case "i" or "em":
                    if (_italic > 0) _italic--;
                    break;
                case "s" or "del":
                    if (_strike > 0) _strike--;
                    break;
                case "code" or "kbd":
                    if (_code > 0) _code--;
                    break;
                case "a":
                    DropLast(_links);
                    break;
            }
        }

        private void Text(string raw)
        {
            var value = DecodeReferences(raw);
            if (_preDepth == 0)
            {
                value = SpacePattern().Replace(value, " ");
                // Spaces collapse, as in a browser: none at the start of a line.
                if (_inline.Count == 0 || _inline[^1].Text[^1] is ' ' or '\n') value = value.TrimStart(' ');
            }

            if (value.Length == 0) return;
            _inline.Add(new PostRun(
                value,
                _bold > 0,
                _italic > 0,
                _code > 0 && _preDepth == 0,
                _strike > 0,
                _links.LastOrDefault(link => link is not null)));
        }

        private void NewLine()
        {
            // Runs are never empty, so the last one's last character ends the line.
            if (_inline.Count > 0 && _inline[^1].Text[^1] != '\n') _inline.Add(new PostRun("\n"));
        }

        /// <summary>
        /// Send the text gathered so far where it belongs: a list line, a caption,
        /// a heading, a quote or a paragraph.
        /// </summary>
        private void FinishParagraph()
        {
            var text = Trimmed(_inline);
            _inline = [];
            if (text.Count == 0) return;
            if (_lists.Count > 0)
            {
                // In an item (or loose in the list): one line, marked the first time.
                _listItems.Add(new PostListItem(_items.Count > 0 ? _items[^1] : "", text, _lists.Count - 1));
                if (_items.Count > 0) _items[^1] = "";
            }
            else if (_inCaption) Emit(new PostBlock.Caption(text));
            else if (_heading is { } level) Emit(new PostBlock.Heading(level, text));
            else if (_quoteDepth > 0) Emit(new PostBlock.Quote(text));
            else Emit(new PostBlock.Paragraph(text));
        }

        private void FinishList()
        {
            _items.Clear();
            FlushList();
        }

        private static void DropLast<T>(List<T> list)
        {
            if (list.Count > 0) list.RemoveAt(list.Count - 1);
        }
    }

    /// <summary>Runs without spaces or line breaks at either end.</summary>
    private static List<PostRun> Trimmed(List<PostRun> runs)
    {
        var trimmed = new List<PostRun>(runs);
        while (trimmed.Count > 0)
        {
            var text = trimmed[0].Text.TrimStart(' ', '\n');
            trimmed[0] = trimmed[0] with { Text = text };
            if (text.Length > 0) break;
            trimmed.RemoveAt(0);
        }

        while (trimmed.Count > 0)
        {
            var text = trimmed[^1].Text.TrimEnd(' ', '\n');
            trimmed[^1] = trimmed[^1] with { Text = text };
            if (text.Length > 0) break;
            trimmed.RemoveAt(trimmed.Count - 1);
        }

        return trimmed;
    }

    private static Dictionary<string, string> Attributes(string raw)
    {
        var attributes = new Dictionary<string, string>();
        foreach (Match match in AttributePattern().Matches(raw))
        {
            attributes[match.Groups[1].Value] = DecodeReferences(match.Groups[2].Value);
        }

        return attributes;
    }

    /// <summary>Numeric character references, and the named ones posts use. An unknown name stays as written.</summary>
    private static string DecodeReferences(string value) =>
        !value.Contains('&') ? value : Reference().Replace(value, match =>
        {
            var body = match.Groups[1].Value;
            if (body[0] != '#') return Named.GetValueOrDefault(body, match.Value);
            var hex = body[1] is 'x' or 'X';
            return PostHtml.FromCode(body[(hex ? 2 : 1)..], hex);
        });

    [GeneratedRegex("<(/?)([a-z0-9]+)((?:\\s+[a-z-]+=\"[^\"]*\")*)\\s*/?>")]
    private static partial Regex TagPattern();

    [GeneratedRegex("([a-z-]+)=\"([^\"]*)\"")]
    private static partial Regex AttributePattern();

    [GeneratedRegex("[\\t\\n\\r\\f ]+")]
    private static partial Regex SpacePattern();

    [GeneratedRegex("&(#[0-9]{1,7}|#x[0-9a-fA-F]{1,6}|[a-zA-Z][a-zA-Z0-9]{1,31});")]
    private static partial Regex Reference();

    [GeneratedRegex("^https?://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebPhoto();

    [GeneratedRegex("^(https?://|mailto:|tel:)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpenLink();
}
