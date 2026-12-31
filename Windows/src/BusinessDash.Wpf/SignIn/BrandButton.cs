using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BusinessDash.SignIn;

namespace BusinessDash.Wpf;

// The "Continue with Apple / Google / Discord" buttons, each drawn to its
// owner's rules for a sign-in button. A brand's button is the brand's, not the
// app's: its colours, logo and wording are not themed. The rules, the numbers
// and the artwork come from sdk/brand-buttons in the BusinessDash repo.
//
// Apple   : black with a white title on a light screen, white with a black one
//           on a dark screen. System font, medium, 43% of the height.
// Google  : white with a #747775 edge and #1F1F1F title, or #131314, #8E918F
//           and #E3E3E3. The standard colour "G", never recoloured, and Google
//           Sans Medium. At 48 high it is Google's 40 high button scaled 1.2x.
// Discord : the white symbol, unaltered, on Blurple (#5865F2).
//
// Every provider's button is the same height and width, so Apple's is never
// smaller than another and Google's never less prominent.

/// <summary>A button in one flat colour with rounded corners. Pressed is 70% opacity
/// and disabled 50%, so a brand's colours are never changed to show state.</summary>
internal sealed class BrandButton : Button
{
    private const string DiscordSymbol =
        "M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z";

    private static readonly ControlTemplate Flat = MakeTemplate();
    private static readonly FontFamily GoogleSans =
        new(new Uri("pack://application:,,,/BusinessDash.Wpf;component/SignIn/Assets/"), "./#Google Sans, Segoe UI");

    public BrandButton()
    {
        // Set here, so the app's own button style doesn't draw over a brand's.
        Style = new Style(typeof(BrandButton));
        Template = Flat;
        Height = 48;
        Padding = new Thickness(16, 0, 16, 0);
        BorderThickness = new Thickness(0);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        SetResourceReference(FocusVisualStyleProperty, "DefaultControlFocusVisualStyle");
    }

    /// <summary>Draws a provider's button as its owner asks, for a light or a dark screen.</summary>
    public void Draw(BdOAuthProvider provider, string title, bool dark, Brush ink)
    {
        System.Windows.Automation.AutomationProperties.SetName(this, title);
        switch (provider)
        {
            case BdOAuthProvider.Apple:
                Background = dark ? Brushes.White : Brushes.Black;
                Content = Row(AppleLogo(onDarkFill: !dark), 0, Label(title, dark ? Brushes.Black : Brushes.White, 21, FontWeights.Medium));
                break;
            case BdOAuthProvider.Google:
                Background = Solid(dark ? 0x131314 : 0xFFFFFF);
                BorderBrush = Solid(dark ? 0x8E918F : 0x747775);
                BorderThickness = new Thickness(1);
                Padding = new Thickness(14, 0, 14, 0);
                var google = Label(title, Solid(dark ? 0xE3E3E3 : 0x1F1F1F), 17, FontWeights.Medium);
                google.FontFamily = GoogleSans;
                google.LineHeight = 24;
                Content = Row(GoogleG(dark), 12, google);
                break;
            case BdOAuthProvider.Discord:
                Background = Solid(0x5865F2);
                Content = Row(
                    new Path
                    {
                        Data = Geometry.Parse(DiscordSymbol),
                        Fill = Brushes.White,
                        Stretch = Stretch.Uniform,
                        Height = 20,
                        Width = 20 * (126.644 / 96),
                    },
                    12,
                    Label(title, Brushes.White, 17, FontWeights.SemiBold));
                break;
            default:
                // GitHub, and any provider added later: no button rules of their own.
                Background = Brushes.Transparent;
                BorderBrush = ink;
                BorderThickness = new Thickness(1);
                Content = Row(null, 0, Label(title, ink, 16, FontWeights.Medium));
                break;
        }
    }

    /// <summary>
    /// THE ONE PLACE THE APPLE LOGO COMES FROM. It draws nothing yet, on purpose.
    /// Apple allows only its own artwork (Apple Design Resources, the "logo for a button
    /// with text" files), and that download needs Apple's licence accepted by the account
    /// owner. Never draw one by hand or take one from an icon set: until the artwork is
    /// here the button is the title alone.
    /// </summary>
    /// <remarks>
    /// When it arrives, return an <see cref="Image"/> of the white file on the black button
    /// (<paramref name="onDarkFill"/>) or the black file on the white one. It's as tall as
    /// the button, not cropped, with no padding added: its own side padding is the gap to
    /// the title.
    /// </remarks>
    private static FrameworkElement? AppleLogo(bool onDarkFill)
    {
        _ = onDarkFill;
        return null;
    }

    /// <summary>Google's own picture of the G on this fill, in the size nearest the screen's.</summary>
    private Image GoogleG(bool dark)
    {
        var scale = (int)Math.Clamp(Math.Ceiling(24 * VisualTreeHelper.GetDpi(this).DpiScaleX / 20), 1, 4);
        var image = new Image
        {
            Source = new BitmapImage(new Uri(
                $"pack://application:,,,/BusinessDash.Wpf;component/SignIn/Assets/g_{(dark ? "dark" : "light")}_{scale}x.png")),
            Width = 24,
            Height = 24,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private static TextBlock Label(string text, Brush ink, double size, FontWeight weight) => new()
    {
        Text = text,
        Foreground = ink,
        FontSize = size,
        FontWeight = weight,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static FrameworkElement Row(FrameworkElement? logo, double gap, TextBlock title)
    {
        if (logo is null) return title;
        logo.Margin = new Thickness(0, 0, gap, 0);
        logo.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(title, 1);
        row.Children.Add(logo);
        row.Children.Add(title);
        return row;
    }

    private static SolidColorBrush Solid(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private static ControlTemplate MakeTemplate()
    {
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetBinding(HorizontalAlignmentProperty, FromButton(HorizontalContentAlignmentProperty));
        content.SetBinding(VerticalAlignmentProperty, FromButton(VerticalContentAlignmentProperty));
        content.SetBinding(MarginProperty, FromButton(PaddingProperty));
        var box = new FrameworkElementFactory(typeof(Border), "Box");
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        box.SetBinding(Border.BackgroundProperty, FromButton(BackgroundProperty));
        box.SetBinding(Border.BorderBrushProperty, FromButton(BorderBrushProperty));
        box.SetBinding(Border.BorderThicknessProperty, FromButton(BorderThicknessProperty));
        box.AppendChild(content);
        return new ControlTemplate(typeof(BrandButton))
        {
            VisualTree = box,
            Triggers =
            {
                Fade(ButtonBase.IsPressedProperty, true, 0.7),
                Fade(IsEnabledProperty, false, 0.5),
            },
        };
    }

    private static Binding FromButton(DependencyProperty property) =>
        new() { Path = new PropertyPath(property), RelativeSource = RelativeSource.TemplatedParent };

    private static Trigger Fade(DependencyProperty property, bool value, double opacity) =>
        new() { Property = property, Value = value, Setters = { new Setter(OpacityProperty, opacity, "Box") } };
}
