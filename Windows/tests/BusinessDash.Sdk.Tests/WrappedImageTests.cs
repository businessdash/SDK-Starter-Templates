using System.Text.Json;

namespace BusinessDash.Sdk.Tests;

/// <summary>A picture's width and side, as the post editor saves them, and where that puts it.</summary>
public class WrappedImageTests
{
    /// <summary>
    /// Replays <c>wrapped-image-parity.json</c>: a post picture's classes and the width and side
    /// the SDK reads from them, then where the SDK puts a picture in columns of different widths.
    /// The Swift, Kotlin, Flutter and React Native starters replay the same file.
    /// </summary>
    [Fact]
    public void ReadsAndPlacesAPictureAsTheSdkDoes()
    {
        var file = Stub.Json(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wrapped-image-parity.json")));
        Assert.Equal(BdWrappedImageLayout.CollapseBelow, file.GetProperty("collapseBelow").GetDouble());
        var misses = new List<string>();
        var classes = file.GetProperty("classes").EnumerateArray().ToList();
        Assert.True(classes.Count >= 16);
        foreach (var each in classes)
        {
            var input = each.GetProperty("classes").GetString();
            var want = each.GetProperty("layout");
            var wanted = want.ValueKind == JsonValueKind.Null ? null : new BdWrappedImageLayout(Size(want), Side(want));
            var got = BdWrappedImageLayout.FromClasses(input);
            if (got != wanted) misses.Add($"{input ?? "(none)"}: want {wanted}, got {got}");
        }

        foreach (var each in file.GetProperty("fits").EnumerateArray())
        {
            var layout = new BdWrappedImageLayout(Size(each), Side(each));
            var want = each.GetProperty("fit");
            var got = layout.Fit(each.GetProperty("column").GetDouble(), each.GetProperty("collapseBelow").GetDouble());
            if (Math.Abs(got.Width - want.GetProperty("width").GetDouble()) > 1e-9 || got.Side != Side(want) || got.Wraps != want.GetProperty("wraps").GetBoolean())
            {
                misses.Add($"{each.GetRawText()}: got {got}");
            }
        }

        foreach (var each in file.GetProperty("pairs").EnumerateArray())
        {
            var first = BdWrappedImageLayout.FromClasses(each.GetProperty("first").GetString())!;
            var second = BdWrappedImageLayout.FromClasses(each.GetProperty("second").GetString())!;
            if (first.SharesRow(second) != each.GetProperty("shareRow").GetBoolean()) misses.Add(each.GetRawText());
        }

        Assert.True(misses.Count == 0, string.Join("\n", misses));
    }

    private static BdWrappedImageSize Size(JsonElement layout) =>
        Enum.Parse<BdWrappedImageSize>(layout.GetProperty("size").GetString()!.Replace("-", ""), ignoreCase: true);

    private static BdWrappedImageSide Side(JsonElement layout) =>
        Enum.Parse<BdWrappedImageSide>(layout.GetProperty("side").GetString()!, ignoreCase: true);

    [Theory]
    [InlineData("bd-img-half bd-img-right", BdWrappedImageSize.Half, BdWrappedImageSide.Right)]
    [InlineData("bd-img-left bd-img-third", BdWrappedImageSize.Third, BdWrappedImageSide.Left)]
    [InlineData("rounded bd-img-third   bd-img-center", BdWrappedImageSize.Third, BdWrappedImageSide.Center)]
    // A width with no side sits on a line of its own, as the editor reads it.
    [InlineData("bd-img-half", BdWrappedImageSize.Half, BdWrappedImageSide.Center)]
    // Full width has nothing beside it, whatever side it names.
    [InlineData("bd-img-full bd-img-left", BdWrappedImageSize.Full, BdWrappedImageSide.Center)]
    public void ReadsTheEditorsClasses(string classes, BdWrappedImageSize size, BdWrappedImageSide side) =>
        Assert.Equal(new BdWrappedImageLayout(size, side), BdWrappedImageLayout.FromClasses(classes));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("rounded")]
    [InlineData("bd-img-left")]
    [InlineData("bd-img-halves bd-img-right")]
    public void APictureWithNoWidthClassIsLeftAsItIs(string? classes) => Assert.Null(BdWrappedImageLayout.FromClasses(classes));

    [Fact]
    public void HalfOnTheRightUnlessToldOtherwise() =>
        Assert.Equal(new BdWrappedImageLayout(BdWrappedImageSize.Half, BdWrappedImageSide.Right), new BdWrappedImageLayout());

    [Theory]
    [InlineData(BdWrappedImageSize.Third, BdWrappedImageSide.Left, 900, 300, BdWrappedImageSide.Left, true)]
    [InlineData(BdWrappedImageSize.Half, BdWrappedImageSide.Right, 680, 340, BdWrappedImageSide.Right, true)]
    // Exactly 34rem is wide enough, as on the web.
    [InlineData(BdWrappedImageSize.Half, BdWrappedImageSide.Left, 544, 272, BdWrappedImageSide.Left, true)]
    [InlineData(BdWrappedImageSize.Half, BdWrappedImageSide.Center, 680, 340, BdWrappedImageSide.Center, false)]
    [InlineData(BdWrappedImageSize.Full, BdWrappedImageSide.Right, 680, 680, BdWrappedImageSide.Center, false)]
    // A narrow column: the whole width, with the text under it.
    [InlineData(BdWrappedImageSize.Third, BdWrappedImageSide.Left, 543, 543, BdWrappedImageSide.Center, false)]
    [InlineData(BdWrappedImageSize.Half, BdWrappedImageSide.Right, 360, 360, BdWrappedImageSide.Center, false)]
    [InlineData(BdWrappedImageSize.Half, BdWrappedImageSide.Right, 0, 0, BdWrappedImageSide.Center, false)]
    public void FitsTheColumn(
        BdWrappedImageSize size, BdWrappedImageSide side, double column, double width, BdWrappedImageSide placed, bool wraps) =>
        Assert.Equal(new BdWrappedImageFit(width, placed, wraps), new BdWrappedImageLayout(size, side).Fit(column));

    [Fact]
    public void CollapsesWhereItsToldTo()
    {
        var layout = new BdWrappedImageLayout(BdWrappedImageSize.Half, BdWrappedImageSide.Left);
        Assert.False(layout.Fit(700, collapseBelow: 800).Wraps);
        Assert.True(layout.Fit(700, collapseBelow: 600).Wraps);
        Assert.Equal(0, layout.Fit(double.NaN).Width);
    }

    [Fact]
    public void APostsPicturesCarryTheirLayout()
    {
        var blocks = PostBlocks.From(
            """
            <img src="https://img.example/a.jpg" alt="Oven" class="bd-img-third bd-img-left">
            <img src="https://img.example/b.jpg" class="bd-img-full">
            <img src="https://img.example/c.jpg">
            """);
        Assert.Equal(
            [
                new PostBlock.Image("https://img.example/a.jpg", "Oven", new BdWrappedImageLayout(BdWrappedImageSize.Third, BdWrappedImageSide.Left)),
                new PostBlock.Image("https://img.example/b.jpg", "", BdWrappedImageLayout.Whole),
                new PostBlock.Image("https://img.example/c.jpg", ""),
            ],
            blocks);
    }
}
