namespace BdStarter;

public enum LayoutSize { Compact, Medium, Wide }

/// <summary>
/// How the app is laid out at a width: the one place its width rules live. The window
/// says how wide it is, and the views bind to what's here.
/// </summary>
/// <param name="Scale">How much larger everything is drawn, for Windows' text size setting.</param>
/// <param name="Gutter">The space down each side of a screen.</param>
/// <param name="ProductColumns">How many products go side by side.</param>
public sealed record Layout(LayoutSize Size, double Scale, double Gutter, int ProductColumns)
{
    /// <summary>The narrowest the app is ever laid out for.</summary>
    public const double Narrowest = 320;

    /// <summary>How wide a screen's content gets, however wide the window is.</summary>
    public const double WidestContent = 1600;
    public const double FilterWidth = 280;
    public const double CardGap = 12;
    private const double CardWidth = 200;

    /// <summary>The sections along the bottom, as icons.</summary>
    public bool ShowsBar => Size == LayoutSize.Compact;

    /// <summary>The sections down the side: icons, or icons with their names.</summary>
    public bool ShowsSide => !ShowsBar;
    public bool ShowsLabels => Size == LayoutSize.Wide;

    /// <summary>A product's photos beside its price, the cart beside its total, the jobs beside the plan.</summary>
    public bool TwoPanes => Size == LayoutSize.Wide;

    /// <summary>The store's filters down the side. Otherwise they open as a sheet over the store.</summary>
    public bool FiltersBeside => Size == LayoutSize.Wide;

    /// <summary>The size of a screen's title.</summary>
    public double TitleSize => Size == LayoutSize.Compact ? 22 : 28;

    /// <param name="width">The inside of the window, in device-independent pixels.</param>
    /// <param name="textScale">Windows' text size setting: 1 to 2.25. It gives way in a window
    /// too narrow for it, so nothing is cut off.</param>
    public static Layout For(double width, double textScale = 1)
    {
        var scale = Math.Clamp(textScale, 1, Math.Max(1, width / Narrowest));
        var room = width / scale;
        var size = room < 640 ? LayoutSize.Compact : room < 1008 ? LayoutSize.Medium : LayoutSize.Wide;
        var (gutter, side) = size switch
        {
            LayoutSize.Compact => (16d, 0d),
            LayoutSize.Medium => (24d, 64d),
            _ => (32d, 200d),
        };
        var content = Math.Min(room - side - gutter * 2, WidestContent);
        if (size == LayoutSize.Wide) content -= FilterWidth + gutter;
        return new Layout(size, scale, gutter, Math.Max(2, (int)((content + CardGap) / (CardWidth + CardGap))));
    }
}

/// <summary>Where a window was, in screen pixels.</summary>
public sealed record WindowPlace(int Left, int Top, int Right, int Bottom, bool Maximized = false)
{
    // Enough of the title bar to see it and drag it.
    private const int Visible = 80;

    private int Width => Right - Left;
    private int Height => Bottom - Top;

    /// <summary>The same place if it's still on a screen. If that screen is gone, or is smaller
    /// now, the nearest place that fits.</summary>
    /// <param name="screens">Each screen without its taskbar, the main one first.</param>
    public WindowPlace Fit(IReadOnlyList<WindowPlace> screens)
    {
        if (screens.Count == 0) return this;
        var screen = screens.FirstOrDefault(each =>
            Math.Min(Right, each.Right) - Math.Max(Left, each.Left) >= Visible
            && Top >= each.Top - 8 && Top <= each.Bottom - Visible);
        var on = screen ?? screens[0];
        var (width, height) = (Math.Min(Width, on.Width), Math.Min(Height, on.Height));
        var left = screen is null ? on.Left + (on.Width - width) / 2 : Math.Clamp(Left, on.Left, on.Right - width);
        var top = screen is null ? on.Top + (on.Height - height) / 2 : Math.Clamp(Top, on.Top, on.Bottom - height);
        return new WindowPlace(left, top, left + width, top + height, Maximized);
    }

    /// <summary>Null the first time, or when what was saved makes no sense.</summary>
    public static WindowPlace? Load(ILocalStore store)
    {
        var parts = (store.Get("window") ?? "").Split(',');
        var numbers = parts.Take(4).Select(part => int.TryParse(part, out var number) ? number : (int?)null).ToList();
        if (parts.Length != 5 || numbers.Any(number => number is null)) return null;
        var place = new WindowPlace(
            numbers[0]!.Value, numbers[1]!.Value, numbers[2]!.Value, numbers[3]!.Value, parts[4] == "max");
        return place.Width >= 200 && place.Height >= 200 ? place : null;
    }

    public void Save(ILocalStore store) =>
        store.Set("window", FormattableString.Invariant($"{Left},{Top},{Right},{Bottom},{(Maximized ? "max" : "")}"));
}
