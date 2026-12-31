using System.Globalization;

namespace BusinessDash.SignIn;

/// <summary>
/// The business's two brand colours (Settings, Branding) as the screen uses them.
/// The primary goes on the main button exactly as set, with black or white text,
/// whichever reads. The secondary, or the primary without one, goes on links,
/// moved only as far as it takes to read at 4.5:1.
/// </summary>
public sealed record BdSignInPalette(BdColor Accent, BdColor OnAccent, BdColor LinkLight, BdColor LinkDark)
{
    public BdColor Link(bool dark) => dark ? LinkDark : LinkLight;

    /// <summary>Null when <paramref name="primary"/> isn't <c>#rrggbb</c> or <c>#rgb</c>.</summary>
    public static BdSignInPalette? From(string? primary, string? secondary)
    {
        if (BdColor.Parse(primary) is not { } accent) return null;
        var link = BdColor.Parse(secondary) ?? accent;
        return new BdSignInPalette(
            accent,
            accent.Foreground,
            link.Legible(BdColor.White, 4.5),
            link.Legible(BdColor.Ink, 4.5));
    }
}

/// <summary>An sRGB colour, 0 to 255 per channel.</summary>
public readonly record struct BdColor(byte R, byte G, byte B)
{
    public static readonly BdColor White = new(255, 255, 255);
    public static readonly BdColor Black = new(0, 0, 0);

    /// <summary>Near-black text, and the dark screen that links must read on.</summary>
    public static readonly BdColor Ink = new(17, 24, 39);

    public static BdColor? Parse(string? hex)
    {
        var text = hex?.Trim();
        if (text is null || !text.StartsWith('#')) return null;
        text = text[1..];
        if (text.Length == 3) text = string.Concat(text.Select(c => new string(c, 2)));
        if (text.Length != 6
            || !int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return new BdColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    public double Luminance
    {
        get
        {
            static double Linear(byte channel)
            {
                var v = channel / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
        }
    }

    public double Contrast(BdColor other)
    {
        var (a, b) = (Luminance, other.Luminance);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>White or near-black text, whichever reads better on this colour.</summary>
    public BdColor Foreground => Contrast(White) >= Contrast(Ink) ? White : Ink;

    /// <summary>Darkened on a light surface, or lightened on a dark one, just enough to read.</summary>
    public BdColor Legible(BdColor surface, double minimum)
    {
        var toward = surface.Luminance > 0.5 ? Black : White;
        for (var step = 0; step <= 40; step++)
        {
            var candidate = Mixed(toward, step / 40.0);
            if (candidate.Contrast(surface) >= minimum) return candidate;
        }

        return toward;
    }

    private BdColor Mixed(BdColor toward, double t)
    {
        static byte Mix(byte from, byte to, double t) => (byte)Math.Floor(from + (to - from) * t + 0.5);
        return new BdColor(Mix(R, toward.R, t), Mix(G, toward.G, t), Mix(B, toward.B, t));
    }
}
