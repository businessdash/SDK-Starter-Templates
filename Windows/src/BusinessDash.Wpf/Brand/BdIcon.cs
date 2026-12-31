using System.Windows;
using System.Windows.Controls;

namespace BusinessDash.Wpf;

/// <summary>
/// An icon drawn from SVG shapes, a Lucide icon for one, in the colour of the text around it.
/// It needs no icon font, so it looks the same on Windows 10, Windows 11 and anywhere else
/// WPF runs. The words beside it say what it means, so screen readers skip it.
/// </summary>
public class BdIcon : Decorator
{
    public static readonly DependencyProperty SvgProperty = DependencyProperty.Register(
        nameof(Svg), typeof(string), typeof(BdIcon), new PropertyMetadata(null, (icon, _) => ((BdIcon)icon).Draw()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(BdIcon), new PropertyMetadata(18.0, (icon, _) => ((BdIcon)icon).Draw()));

    public BdIcon()
    {
        Focusable = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>The shapes inside a <c>&lt;svg viewBox="0 0 24 24"&gt;</c>: paths, circles, rectangles and lines.</summary>
    public string? Svg
    {
        get => (string?)GetValue(SvgProperty);
        set => SetValue(SvgProperty, value);
    }

    /// <summary>Its width and height.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private void Draw() => Child = string.IsNullOrEmpty(Svg) ? null : Pictures.Glyph(Svg, Size);
}
