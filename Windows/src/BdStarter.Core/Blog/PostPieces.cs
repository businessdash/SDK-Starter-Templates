using BusinessDash;
using BusinessDash.Forms;

namespace BdStarter;

/// <summary>A post as the reader draws it: its text, cut where its forms are.</summary>
public abstract record PostPiece
{
    private PostPiece()
    {
    }

    /// <summary>Text between forms, as rows.</summary>
    public sealed record Text(IReadOnlyList<PostRow> Rows) : PostPiece;

    /// <summary>A form where the author put it, ready to fill in. It says the post sent it.</summary>
    public sealed record Form(PostPart.Form Marker, BdFormController Controller) : PostPiece;
}

/// <summary>One row of a post's text: a block on its own, or a picture with what sits beside it.</summary>
public abstract record PostRow
{
    private PostRow()
    {
    }

    public sealed record One(PostBlock Block) : PostRow;

    /// <summary>
    /// A picture the writer gave a width and side. <see cref="Beside"/> wraps around it when
    /// the column has room, and goes under it when it hasn't.
    /// </summary>
    /// <param name="Caption">Its own caption, drawn under it.</param>
    public sealed record Picture(PostBlock.Image Image, BdWrappedImageLayout Layout, PostBlock.Caption? Caption, IReadOnlyList<PostBlock> Beside)
        : PostRow;
}

/// <summary>
/// Which of a post's blocks sit beside a picture. Text, smaller headings and lists do, and
/// a section heading, a table, code, a line or another picture starts below it, as on the
/// web. A quote starts below it too, where the web keeps it beside: its bar would be under
/// a picture on the left. A picture with no layout of its own is a row like any other block.
/// </summary>
public static class PostLayout
{
    public static IReadOnlyList<PostRow> Rows(IReadOnlyList<PostBlock> blocks)
    {
        var rows = new List<PostRow>();
        for (var at = 0; at < blocks.Count; at++)
        {
            if (blocks[at] is not PostBlock.Image { Layout: { } layout } image)
            {
                rows.Add(new PostRow.One(blocks[at]));
                continue;
            }

            var caption = at + 1 < blocks.Count ? blocks[at + 1] as PostBlock.Caption : null;
            if (caption is not null) at++;
            var beside = new List<PostBlock>();
            while (layout.CanWrap && at + 1 < blocks.Count && SitsBeside(blocks[at + 1])) beside.Add(blocks[++at]);
            rows.Add(new PostRow.Picture(image, layout, caption, beside));
        }

        return rows;
    }

    /// <summary>Whether a block may sit beside the picture above it.</summary>
    public static bool SitsBeside(PostBlock block) => block switch
    {
        PostBlock.Paragraph or PostBlock.ItemList or PostBlock.Caption => true,
        PostBlock.Heading heading => heading.Level > 2,
        _ => false,
    };
}
