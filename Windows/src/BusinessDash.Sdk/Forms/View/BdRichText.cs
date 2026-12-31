using System.Text;

namespace BusinessDash.Forms;

/// <summary>What a line of rich text is.</summary>
internal enum BdLineKind
{
    Paragraph,
    Bullet,
    Numbered,
}

/// <summary>One line of the rich text editor.</summary>
internal sealed record BdRichLine(BdLineKind Kind, IReadOnlyList<BdTextRun> Runs)
{
    internal string Text => string.Concat(Runs.Select(run => run.Text));
}

/// <summary>
/// The rich text editor's lines and the HTML BD keeps for them
/// (<c>p strong em s ul ol li br</c>), so a visitor's bold here is bold in the
/// dashboard and in every other app. The WPF editor turns the lines into its
/// document and back.
/// </summary>
internal static class BdRichText
{
    internal static string Html(IEnumerable<BdRichLine> lines)
    {
        var kept = lines.ToList();
        while (kept.Count > 0 && kept[^1] is { Kind: BdLineKind.Paragraph } last && string.IsNullOrWhiteSpace(last.Text)) kept.RemoveAt(kept.Count - 1);
        if (kept.All(line => string.IsNullOrWhiteSpace(line.Text))) return "";

        var html = new StringBuilder();
        string? open = null;
        void Switch(string? list)
        {
            if (open == list) return;
            if (open is not null) html.Append($"</{open}>");
            if (list is not null) html.Append($"<{list}>");
            open = list;
        }

        foreach (var line in kept)
        {
            Switch(line.Kind switch { BdLineKind.Bullet => "ul", BdLineKind.Numbered => "ol", _ => null });
            var inner = Inline(line.Runs);
            html.Append(line.Kind != BdLineKind.Paragraph ? $"<li>{inner}</li>" : inner.Length == 0 ? "<p><br></p>" : $"<p>{inner}</p>");
        }

        Switch(null);
        return html.ToString();
    }

    private static string Inline(IReadOnlyList<BdTextRun> runs)
    {
        // Runs next to each other that look the same are one: an editor splits them as it likes.
        var merged = new List<BdTextRun>();
        foreach (var run in runs.Where(run => run.Text.Length > 0).Select(run => new BdTextRun(run.Text, run.Bold, run.Italic, run.Strike)))
        {
            if (merged.Count > 0 && merged[^1] with { Text = "" } == run with { Text = "" }) merged[^1] = run with { Text = merged[^1].Text + run.Text };
            else merged.Add(run);
        }

        return string.Concat(merged.Select(run =>
        {
            var text = BdHtml.Escape(run.Text).Replace("\n", "<br>", StringComparison.Ordinal);
            if (run.Strike) text = $"<s>{text}</s>";
            if (run.Italic) text = $"<em>{text}</em>";
            return run.Bold ? $"<strong>{text}</strong>" : text;
        }));
    }

    /// <summary>Stored HTML as lines to edit (a draft, or the form's default).</summary>
    internal static IReadOnlyList<BdRichLine> Lines(string html)
    {
        var lines = new List<BdRichLine>();
        var runs = new List<BdTextRun>();
        var lists = new Stack<bool>();
        var (bold, italic, strike) = (0, 0, 0);
        BdLineKind? kind = null;

        void Close(bool evenEmpty = false)
        {
            if (runs.Count > 0 || evenEmpty)
            {
                if (runs.Count > 0) runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd(' ') };
                lines.Add(new BdRichLine(kind ?? BdLineKind.Paragraph, runs.Where(run => run.Text.Length > 0).ToList()));
            }

            runs = [];
            kind = null;
        }

        foreach (var piece in BdHtml.Pieces(html))
        {
            if (piece.IsText)
            {
                var text = runs.Count == 0 ? piece.Body.TrimStart(' ') : piece.Body;
                if (text.Length > 0) runs.Add(new BdTextRun(text, bold > 0, italic > 0, strike > 0));
                continue;
            }

            int Nest(int depth) => piece.IsEnd ? Math.Max(0, depth - 1) : depth + 1;
            switch (piece.Name)
            {
                case "b" or "strong": bold = Nest(bold); break;
                case "i" or "em": italic = Nest(italic); break;
                case "s" or "strike" or "del": strike = Nest(strike); break;
                case "br":
                    var here = kind;
                    Close(evenEmpty: true);
                    // The rest of a list item stays in the list.
                    kind = here;
                    break;
                case "ul" or "ol":
                    Close();
                    if (piece.IsEnd) lists.TryPop(out _);
                    else lists.Push(piece.Name == "ol");
                    break;
                case "li":
                    Close(evenEmpty: piece.IsEnd && kind is not null && runs.Count == 0);
                    if (!piece.IsEnd) kind = lists.TryPeek(out var ordered) && ordered ? BdLineKind.Numbered : BdLineKind.Bullet;
                    break;
                case "p" or "div" or "pre" or "blockquote" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    // A paragraph inside a list item is the item.
                    if (kind is null || runs.Count > 0) Close();
                    break;
            }
        }

        Close();
        return lines;
    }
}
