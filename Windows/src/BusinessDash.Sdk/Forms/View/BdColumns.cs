namespace BusinessDash.Forms;

/// <summary>
/// When side-by-side parts of a form or quiz stack. The width is the
/// control's own, in WPF's units (so display scaling is already in it), never
/// the window's: a form in a narrow panel of a wide window stacks too.
/// </summary>
internal static class BdColumns
{
    /// <summary>A form or quiz never gets wider than this: long lines are hard to read.</summary>
    internal const double MaxWidth = 640;

    /// <summary>The smallest thing to click, tap or tab to.</summary>
    internal const double Target = 32;

    /// <summary>
    /// How many equal columns fit, at least one. <paramref name="textScale"/>
    /// is how much larger than usual the text is (1 = usual): bigger text
    /// needs wider columns, so it stacks sooner.
    /// </summary>
    internal static int Fit(double width, int wanted, double minColumn, double gap, double textScale = 1)
    {
        var column = minColumn * Math.Max(textScale, 1);
        if (!double.IsFinite(width)) return Math.Max(wanted, 1);
        var fit = (int)Math.Floor((width + gap) / (column + gap));
        return Math.Clamp(fit, 1, Math.Max(wanted, 1));
    }

    /// <summary>
    /// How many of <paramref name="wanted"/> cells to put in a row so none is
    /// left alone where that can be helped: four that don't fit side by side
    /// go two and two, not three and one.
    /// </summary>
    internal static int Even(double width, int wanted, double minColumn, double gap, double textScale = 1)
    {
        var fit = Fit(width, wanted, minColumn, gap, textScale);
        for (var columns = fit; columns > 1; columns--)
        {
            if (wanted % columns == 0) return columns;
        }

        // Nothing divides it (five, seven): as many as fit, unless one would be left over.
        return fit > 2 && wanted % fit == 1 ? fit - 1 : fit;
    }

    /// <summary>The space around the form's content: less of it on a narrow one.</summary>
    internal static double Padding(double width) => width < 480 ? 12 : 24;
}
