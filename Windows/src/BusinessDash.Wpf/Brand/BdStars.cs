using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace BusinessDash.Wpf;

/// <summary>
/// A rating as five stars, filled up to the rating rounded (the way <see cref="Reviews.Stars"/>
/// writes it), drawn in the colour of the text around them. Drawn, not typed, so they show
/// without a font that has star characters. Give it <c>AutomationProperties.Name</c>, such as
/// "4.5 out of 5": that is what a screen reader says.
/// </summary>
public class BdStars : Decorator
{
    public static readonly DependencyProperty RatingProperty = DependencyProperty.Register(
        nameof(Rating), typeof(double), typeof(BdStars), new PropertyMetadata(0.0, (stars, _) => ((BdStars)stars).Draw()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(BdStars), new PropertyMetadata(14.0, (stars, _) => ((BdStars)stars).Draw()));

    public BdStars()
    {
        VerticalAlignment = VerticalAlignment.Center;
        Draw();
    }

    /// <summary>From 0 to 5.</summary>
    public double Rating
    {
        get => (double)GetValue(RatingProperty);
        set => SetValue(RatingProperty, value);
    }

    /// <summary>Each star's width and height.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private void Draw()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var star in Reviews.Stars(Rating))
        {
            var drawn = Pictures.Glyph(star == '\u2605' ? Pictures.StarFilled : Pictures.Star, Size);
            drawn.Margin = new Thickness(0, 0, Size / 8, 0);
            row.Children.Add(drawn);
        }

        Child = row;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new StarsPeer(this);

    private sealed class StarsPeer(BdStars owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetClassNameCore() => nameof(BdStars);

        protected override List<AutomationPeer>? GetChildrenCore() => null;
    }
}
