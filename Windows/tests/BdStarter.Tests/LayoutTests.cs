namespace BdStarter.Tests;

public class LayoutTests
{
    [Theory]
    [InlineData(360, LayoutSize.Compact, 2)]
    [InlineData(639, LayoutSize.Compact, 2)]
    [InlineData(640, LayoutSize.Medium, 2)]
    [InlineData(1007, LayoutSize.Medium, 4)]
    [InlineData(1008, LayoutSize.Wide, 2)]
    [InlineData(1920, LayoutSize.Wide, 6)]
    [InlineData(3840, LayoutSize.Wide, 6)]
    public void TheWidthDecidesTheLayout(double width, LayoutSize size, int columns)
    {
        var layout = Layout.For(width);
        Assert.Equal((size, columns, 1.0), (layout.Size, layout.ProductColumns, layout.Scale));
        Assert.Equal(size == LayoutSize.Compact, layout.ShowsBar);
        Assert.Equal(size == LayoutSize.Wide, layout is { ShowsLabels: true, TwoPanes: true, FiltersBeside: true });
        Assert.NotEqual(layout.ShowsBar, layout.ShowsSide);
    }

    [Fact]
    public void LargerTextTakesRoomAndGivesWayInANarrowWindow()
    {
        Assert.Equal((LayoutSize.Compact, 2.0), (Layout.For(1200, 2).Size, Layout.For(1200, 2).Scale));
        Assert.Equal(1.125, Layout.For(360, 2.25).Scale);
        Assert.Equal(1, Layout.For(200, 2.25).Scale);
        Assert.Equal(1, Layout.For(1200, 0).Scale);
    }

    /// <summary>A product card never gets narrower than its buttons need.</summary>
    [Fact]
    public void AProductAlwaysHasRoom()
    {
        for (var width = 320; width <= 3840; width += 7)
        {
            var layout = Layout.For(width);
            var side = layout.ShowsBar ? 0 : layout.ShowsLabels ? 200 : 64;
            var content = Math.Min(width - side - layout.Gutter * 2, Layout.WidestContent)
                - (layout.FiltersBeside ? Layout.FilterWidth + layout.Gutter : 0);
            Assert.True((content + Layout.CardGap) / layout.ProductColumns - Layout.CardGap >= 138, $"{width}");
        }
    }

    [Fact]
    public void ResizingWithoutCrossingALineChangesNothing()
    {
        var app = Make.App(new Server());
        app.Resize(700, 1);
        var changes = 0;
        app.PropertyChanged += (_, _) => changes++;
        app.Resize(705, 1);
        Assert.Equal(0, changes);
        app.Resize(500, 1);
        Assert.Equal((1, true), (changes, app.Layout.ShowsBar));
    }

    [Fact]
    public void TheFilterSheetIsOnlyForAWindowWithoutRoomBeside()
    {
        var app = Make.App(new Server());
        var store = Assert.IsType<StoreScreen>(app.Current);
        store.Filtering = true;
        Assert.False(store.ShowsFilterSheet);
        app.Resize(500, 1);
        Assert.True(store.ShowsFilterSheet);
    }

    private static readonly WindowPlace Main = new(0, 0, 1920, 1040);
    private static readonly WindowPlace Second = new(1920, 0, 3840, 1080);

    [Fact]
    public void AWindowComesBackWhereItWasOrOntoAScreenThatsThere()
    {
        var place = new WindowPlace(2000, 100, 3100, 860);
        Assert.Equal(place, place.Fit([Main, Second]));
        // That monitor was unplugged.
        Assert.Equal(new WindowPlace(410, 140, 1510, 900), place.Fit([Main]));
        // Bigger than the screen, and half off it.
        Assert.Equal(Main, new WindowPlace(-300, 0, 3000, 2000).Fit([Main]));
        Assert.Equal(new WindowPlace(1120, 0, 1920, 600), new WindowPlace(1800, 0, 2600, 600).Fit([Main]));
        Assert.Equal(place, place.Fit([]));
    }

    [Fact]
    public void ThePlaceIsKept()
    {
        var store = new MemoryStore();
        Assert.Null(WindowPlace.Load(store));
        var place = new WindowPlace(-1900, 10, -800, 700, Maximized: true);
        place.Save(store);
        Assert.Equal(place, WindowPlace.Load(store));
        foreach (var odd in new[] { "1,2,3", "a,b,c,d,", "0,0,10,10,", "0,0,99999999999,900," })
        {
            store.Set("window", odd);
            Assert.Null(WindowPlace.Load(store));
        }
    }

    [Fact]
    public void ALongListKeepsItsHeadAndTheRowsThatStayed()
    {
        var page = new PageItems(new WishlistScreen(Make.App(new Server())));
        var (head, foot) = (page[0], page[1]);
        var changes = new List<string>();
        page.CollectionChanged += (_, e) => changes.Add($"{e.Action} {Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");
        page.Show(["a", "b"]);
        page.Show(["a", "c", "d"]);
        Assert.Equal([head, "a", "c", "d", foot], page);
        Assert.Equal(["Add 1", "Add 2", "Replace 2", "Add 3"], changes);
        page.Show([]);
        Assert.Equal([head, foot], page);
        Assert.IsType<PageHead>(head);
    }
}
