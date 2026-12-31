namespace BusinessDash;

/// <summary>How much of the column a picture takes.</summary>
public enum BdWrappedImageSize
{
    Quarter,
    Third,
    Half,
    TwoThirds,
    ThreeQuarters,
    Full,
}

/// <summary>The side a picture sits on. <see cref="Center"/> has no text beside it.</summary>
public enum BdWrappedImageSide
{
    Left,
    Right,
    Center,
}

/// <summary>Where a picture goes in a column of a given width.</summary>
/// <param name="Width">The picture's width.</param>
/// <param name="Side">Its side. Centered when it's on a line of its own.</param>
/// <param name="Wraps">Text goes beside it, then on under it.</param>
public readonly record struct BdWrappedImageFit(double Width, BdWrappedImageSide Side, bool Wraps);

/// <summary>
/// A picture's width and side, and where that puts it in a column: the rules
/// behind <c>BdWrappedImage</c> and the blog's pictures, without a window.
/// </summary>
/// <remarks>
/// The same rules as the web's: its share of the column with the text
/// wrapped around it, and the full width of the column, with the text under the
/// picture, once the column is narrower than <see cref="CollapseBelow"/> (34rem).
/// </remarks>
public sealed record BdWrappedImageLayout(
    BdWrappedImageSize Size = BdWrappedImageSize.Half, BdWrappedImageSide Side = BdWrappedImageSide.Right)
{
    /// <summary>The column width, in device-independent units, below which a picture takes all of it.</summary>
    public const double CollapseBelow = 544;

    /// <summary>The room between two pictures that fill a row.</summary>
    public const double RowGap = 20;

    private const string Prefix = "bd-img-";

    /// <summary>The whole width of the column with nothing beside it, as <c>bd-img-full</c> asks.</summary>
    public static BdWrappedImageLayout Whole { get; } = new(BdWrappedImageSize.Full, BdWrappedImageSide.Center);

    /// <summary>
    /// The layout the post editor saved on a picture as classes, such as
    /// <c>bd-img-half bd-img-right</c>. Null when it has no width class, which is
    /// every picture from before the editor had the choice: show those as they are.
    /// </summary>
    public static BdWrappedImageLayout? FromClasses(string? classes)
    {
        var names = (classes ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        BdWrappedImageSize? size = null;
        foreach (var each in Enum.GetValues<BdWrappedImageSize>())
        {
            if (!names.Contains(Name(each))) continue;
            size = each;
            break;
        }

        if (size is not { } width) return null;
        if (width == BdWrappedImageSize.Full) return Whole;
        var side = Enum.GetValues<BdWrappedImageSide>().Where(each => names.Contains(Name(each))).DefaultIfEmpty(BdWrappedImageSide.Center).First();
        return new BdWrappedImageLayout(width, side);
    }

    private static string Name<T>(T value)
        where T : struct, Enum => Prefix + value switch
        {
            BdWrappedImageSize.TwoThirds => "two-thirds",
            BdWrappedImageSize.ThreeQuarters => "three-quarters",
            _ => value.ToString().ToLowerInvariant(),
        };

    /// <summary>The picture's part of the column's width.</summary>
    public double Share => Size switch
    {
        BdWrappedImageSize.Quarter => 1 / 4d,
        BdWrappedImageSize.Third => 1 / 3d,
        BdWrappedImageSize.Half => 1 / 2d,
        BdWrappedImageSize.TwoThirds => 2 / 3d,
        BdWrappedImageSize.ThreeQuarters => 3 / 4d,
        _ => 1,
    };

    /// <summary>
    /// Whether this picture and the one right after it share a row: this one on the left,
    /// that one on the right, in widths that fit together. Any room left over stays blank
    /// between them.
    /// </summary>
    public bool SharesRow(BdWrappedImageLayout next) =>
        Side == BdWrappedImageSide.Left && next.Side == BdWrappedImageSide.Right && Share + next.Share <= 1;

    /// <summary>Whether text can go beside the picture when there's room.</summary>
    public bool CanWrap => Size != BdWrappedImageSize.Full && Side != BdWrappedImageSide.Center;

    /// <summary>Where the picture goes in a column this wide.</summary>
    /// <param name="column">The column's width.</param>
    /// <param name="collapseBelow">Below this width the picture takes the whole column.</param>
    public BdWrappedImageFit Fit(double column, double collapseBelow = CollapseBelow)
    {
        var width = double.IsFinite(column) && column > 0 ? column : 0;
        if (width < collapseBelow || Size == BdWrappedImageSize.Full) return new(width, BdWrappedImageSide.Center, Wraps: false);
        return new(width * Share, Side, Wraps: Side != BdWrappedImageSide.Center);
    }
}
