using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BusinessDash.Wpf;

/// <summary>
/// The loading screen: the business's logo over the app until it's ready, with a
/// progress bar if that takes more than a moment. It lifts after
/// <see cref="Limit"/> whatever happens, so a slow connection never keeps someone
/// out of an app that works without one, and stays away once lifted. Put it last
/// in the window's root <see cref="Grid"/>, and your own picture inside it for
/// before there's a logo.
/// </summary>
public class BdLoading : ContentControl
{
    public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
        nameof(IsLoading), typeof(bool), typeof(BdLoading),
        new PropertyMetadata(true, (screen, _) => ((BdLoading)screen).Update()));

    public static readonly DependencyProperty ClientProperty = DependencyProperty.Register(
        nameof(Client), typeof(BdClient), typeof(BdLoading),
        new PropertyMetadata(null, (screen, e) => ((BdLoading)screen)._logo.Client = (BdClient?)e.NewValue));

    private readonly BdLogo _logo = new() { Width = 120, Height = 120 };
    private readonly ProgressBar _progress = new()
    {
        IsIndeterminate = true, Width = 120, Height = 4, Margin = new Thickness(0, 32, 0, 0), Opacity = 0,
    };
    private bool _lifted;

    public BdLoading()
    {
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetName(this, "Loading");
        Loaded += OnLoaded;
    }

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public BdClient? Client
    {
        get => (BdClient?)GetValue(ClientProperty);
        set => SetValue(ClientProperty, value);
    }

    public TimeSpan Limit { get; set; } = TimeSpan.FromSeconds(4);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _logo.Content = Content;
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // Moved from here to the logo, which shows it until there's a real one.
        Content = null;
        middle.Children.Add(_logo);
        middle.Children.Add(_progress);
        // A background, so nothing underneath takes a click meant for what can't be seen yet.
        var cover = new Border { Child = middle };
        if (Background is { } background) cover.Background = background;
        // The Fluent theme's own, which follows light and dark; Windows' without it.
        else cover.SetResourceReference(Border.BackgroundProperty,
            TryFindResource("ApplicationBackgroundBrush") is null ? SystemColors.WindowBrushKey : "ApplicationBackgroundBrush");
        Content = cover;

        // A bar that flashes by is worse than none.
        _progress.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200))
        {
            BeginTime = TimeSpan.FromMilliseconds(600),
        });
        var limit = new DispatcherTimer { Interval = Limit };
        limit.Tick += (_, _) =>
        {
            limit.Stop();
            Lift();
        };
        limit.Start();
        Update();
    }

    private void Update()
    {
        if (IsLoaded && !IsLoading) Lift();
    }

    private void Lift()
    {
        if (_lifted) return;
        _lifted = true;
        IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
        fade.Completed += (_, _) =>
        {
            Visibility = Visibility.Collapsed;
            _progress.IsIndeterminate = false;
        };
        BeginAnimation(OpacityProperty, fade);
    }
}
