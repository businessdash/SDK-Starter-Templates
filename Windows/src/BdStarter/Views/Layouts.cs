using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace BdStarter.Views;

/// <summary>A readable column: as wide as there's room for, up to <see cref="Max"/>, at the left.</summary>
public sealed class Column : Decorator
{
    public double Max { get; set; } = 680;

    protected override Size MeasureOverride(Size available)
    {
        var width = Math.Min(available.Width, Max);
        Child?.Measure(new Size(width, available.Height));
        return new Size(width, Child?.DesiredSize.Height ?? 0);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Child?.Arrange(new Rect(0, 0, Math.Min(final.Width, Max), final.Height));
        return final;
    }
}

/// <summary>Two parts of a screen: one above the other, or beside each other when
/// <see cref="Beside"/>, the first taking <see cref="FirstShare"/> of the width.</summary>
public sealed class TwoPanes : Panel
{
    public static readonly DependencyProperty BesideProperty = DependencyProperty.Register(
        nameof(Beside), typeof(bool), typeof(TwoPanes),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public bool Beside
    {
        get => (bool)GetValue(BesideProperty);
        set => SetValue(BesideProperty, value);
    }

    public double FirstShare { get; set; } = 0.55;
    public double Gap { get; set; } = 32;

    protected override Size MeasureOverride(Size available)
    {
        double height = 0;
        foreach (var (at, child) in InternalChildren.Cast<UIElement>().Index())
        {
            child.Measure(new Size(WidthOf(at, available.Width), double.PositiveInfinity));
            height = Beside ? Math.Max(height, child.DesiredSize.Height) : height + child.DesiredSize.Height;
        }

        return new Size(double.IsInfinity(available.Width) ? 0 : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0, y = 0;
        foreach (var (at, child) in InternalChildren.Cast<UIElement>().Index())
        {
            var width = WidthOf(at, final.Width);
            child.Arrange(new Rect(x, y, width, child.DesiredSize.Height));
            if (Beside) x += width + Gap;
            else y += child.DesiredSize.Height;
        }

        return final;
    }

    private double WidthOf(int at, double all) =>
        !Beside ? all : Math.Max(0, (all - Gap) * (at == 0 ? FirstShare : 1 - FirstShare));
}

/// <summary>Products in <see cref="Columns"/> equal columns, each row as tall as its tallest.</summary>
public sealed class Columns : Panel
{
    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(
        nameof(Count), typeof(int), typeof(Columns),
        new FrameworkPropertyMetadata(2, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public int Count
    {
        get => (int)GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    public double Gap { get; set; } = Layout.CardGap;

    private double CellWidth(double all) => Math.Max(0, (all - Gap * (Count - 1)) / Count);

    private IEnumerable<UIElement[]> Rows => InternalChildren.Cast<UIElement>().Chunk(Math.Max(1, Count));

    protected override Size MeasureOverride(Size available)
    {
        var cell = new Size(CellWidth(available.Width), double.PositiveInfinity);
        double height = 0;
        foreach (var row in Rows)
        {
            foreach (var child in row) child.Measure(cell);
            height += row.Max(child => child.DesiredSize.Height) + Gap;
        }

        return new Size(available.Width, Math.Max(0, height - Gap));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var width = CellWidth(final.Width);
        double y = 0;
        foreach (var row in Rows)
        {
            var height = row.Max(child => child.DesiredSize.Height);
            foreach (var (at, child) in row.Index()) child.Arrange(new Rect(at * (width + Gap), y, width, height));
            y += height + Gap;
        }

        return final;
    }
}

/// <summary>The space round a screen, from the layout's gutter. The parameter is the top and
/// the bottom, such as <c>8,32</c>.</summary>
public sealed class GutterConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var side = value is double gutter ? gutter : 16;
        var ends = (parameter as string ?? "0,0").Split(',');
        return new Thickness(
            side,
            double.Parse(ends[0], CultureInfo.InvariantCulture),
            side,
            double.Parse(ends[1], CultureInfo.InvariantCulture));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
