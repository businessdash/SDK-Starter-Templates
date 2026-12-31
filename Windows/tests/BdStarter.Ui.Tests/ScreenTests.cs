using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BdStarter.Tests;
using BdStarter.Views;
using BusinessDash.Wpf;

namespace BdStarter.Ui.Tests;

/// <summary>
/// Every screen, at four widths, light and dark: nothing cut off, nothing wider than the
/// window, nothing too small to press. A picture of each goes in artifacts/screens.
/// </summary>
public sealed class ScreenTests(AppThread thread) : IClassFixture<AppThread>
{
    private static readonly double[] Widths = [360, 700, 1100, 1920];

    public static TheoryData<string, double, bool> Cases()
    {
        var cases = new TheoryData<string, double, bool>();
        foreach (var name in Screens.Names)
        {
            foreach (var width in Widths)
            {
                cases.Add(name, width, false);
                cases.Add(name, width, true);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public Task FitsItsWindow(string name, double width, bool dark) => thread.Run(async () =>
    {
        var window = await OpenAsync(name, width, dark);
        try
        {
            Save(window, $"{name.Replace('/', '-')}-{width}-{(dark ? "dark" : "light")}.png");
            Assert.Empty(Problems(window));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Windows' largest text, in the narrowest window and in a common one.</summary>
    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task FitsWithTheLargestText(double width) => thread.Run(async () =>
    {
        foreach (var name in Screens.Names)
        {
            var window = await OpenAsync(name, width, dark: false, textScale: 2.25);
            try
            {
                Save(window, $"{name.Replace('/', '-')}-{width}-large-text.png");
                Assert.True(Problems(window) is { Count: 0 }, $"{name}: {string.Join("; ", Problems(window))}");
            }
            finally
            {
                window.Close();
            }
        }
    });

    /// <summary>Tab reaches something on every screen, and shows where it is.</summary>
    [Fact]
    public Task TabMovesThroughEveryScreen() => thread.Run(async () =>
    {
        foreach (var name in Screens.Names)
        {
            var window = await OpenAsync(name, 700, dark: false);
            try
            {
                var stops = All(window).OfType<Control>()
                    .Where(each => each is ButtonBase or TextBoxBase or PasswordBox && each is { IsVisible: true, IsEnabled: true })
                    .Where(each => each.TemplatedParent is not (ScrollBar or ComboBox or ScrollViewer or PasswordBox or TextBox or DatePicker or Slider));
                Assert.All(stops, each => Assert.True(each is { Focusable: true, IsTabStop: true }, $"{name}: {Describe(each)}"));
            }
            finally
            {
                window.Close();
            }
        }
    });

    private static async Task<MainWindow> OpenAsync(string name, double width, bool dark, double textScale = 1)
    {
        Application.Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
        var picture = File.ReadAllBytes(Path.Combine(Root(), "src", "BdStarter", "Assets", "splash.png"));
        WebImage.Fetch = (_, _) => Task.FromResult(picture);
        var app = await Screens.All[name.Split('/')[0]]();
        var window = new MainWindow(app)
        {
            Width = width, Height = 900, Left = 0, Top = 0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        // The inside is given its size, less the window's frame: a build machine's screen can be
        // narrower than the window being tested, and Windows would shrink it.
        var inside = (FrameworkElement)window.Content;
        inside.Width = width - 16;
        inside.Height = 860;
        inside.HorizontalAlignment = HorizontalAlignment.Left;
        inside.VerticalAlignment = VerticalAlignment.Top;
        window.UseTextScale(textScale);
        window.Show();
        await SettleAsync(window);
        if (name.Split('/') is [var screen, var state])
        {
            if (screen == "form") await Samples.Form[state](All(window).OfType<BdForm>().Single().Form!);
            else await Samples.Quiz[state](All(window).OfType<BdQuiz>().Single().Quiz!);
            await SettleAsync(window);
        }

        return window;
    }

    /// <summary>The answers come back, the list makes its rows, the loading screen fades.</summary>
    private static async Task SettleAsync(MainWindow window)
    {
        for (var round = 0; round < 12; round++)
        {
            await Task.Delay(50);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
    }

    private static List<string> Problems(MainWindow window)
    {
        var problems = new List<string>();
        var inside = (FrameworkElement)window.Content;
        foreach (var element in All(inside).OfType<FrameworkElement>().Where(each => each.IsVisible && each.ActualWidth > 0))
        {
            if (element is ScrollViewer { ScrollableWidth: > 0.5 } viewer && !ScrollsSideways(viewer))
            {
                problems.Add($"scrolls sideways: {Describe(element)}");
            }

            if (element is not (TextBlock or Control or Image) || InSidewaysScroller(element)) continue;
            // A box scrolls its own text.
            if (Above(element).Any(each => each is TextBoxBase or PasswordBox or ScrollBar)) continue;
            var bounds = element.TransformToAncestor(inside).TransformBounds(new Rect(element.RenderSize));
            if (bounds.Left < -1 || bounds.Right > inside.ActualWidth + 1)
            {
                problems.Add($"outside the window ({bounds.Left:0} to {bounds.Right:0} of {inside.ActualWidth:0}): {Describe(element)}");
            }

            // Windows clips an element that was given less room than it asked for.
            if (element is TextBlock or ButtonBase && LayoutInformation.GetLayoutClip(element) is { } clip
                && (clip.Bounds.Width < element.ActualWidth - 1 || clip.Bounds.Height < element.ActualHeight - 1))
            {
                problems.Add($"cut off: {Describe(element)}");
            }

            if (element is ButtonBase or TextBox or PasswordBox or ComboBox or DatePicker or Slider
                && element.TemplatedParent is not (ScrollBar or TextBox or PasswordBox or ComboBox or DatePicker or Slider)
                && element.ActualHeight < 32 - 0.5)
            {
                problems.Add($"only {element.ActualHeight:0} high: {Describe(element)}");
            }
        }

        return problems.Distinct().ToList();
    }

    /// <summary>A post's own table is the one thing that may.</summary>
    private static bool ScrollsSideways(ScrollViewer viewer) =>
        viewer.TemplatedParent is TextBoxBase or PasswordBox || Above(viewer).Any(each => each is PostBody);

    private static bool InSidewaysScroller(DependencyObject element) =>
        Above(element).OfType<ScrollViewer>().Any(viewer => viewer.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && ScrollsSideways(viewer));

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var below in All(child)) yield return below;
        }
    }

    private static IEnumerable<DependencyObject> Above(DependencyObject element)
    {
        for (var at = VisualTreeHelper.GetParent(element); at is not null; at = VisualTreeHelper.GetParent(at)) yield return at;
    }

    private static string Describe(FrameworkElement element) => element switch
    {
        TextBlock text => $"TextBlock \"{text.Text}\"",
        ContentControl { Content: string words } => $"{element.GetType().Name} \"{words}\"",
        _ => $"{element.GetType().Name} {System.Windows.Automation.AutomationProperties.GetName(element)}".TrimEnd(),
    };

    private static void Save(Window window, string file)
    {
        var inside = (FrameworkElement)window.Content;
        var picture = new RenderTargetBitmap(
            (int)Math.Ceiling(inside.ActualWidth), (int)Math.Ceiling(inside.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        // The window's own background is outside its content.
        var background = new DrawingVisual();
        using (var draw = background.RenderOpen())
        {
            draw.DrawRectangle(
                (Brush)window.FindResource("ApplicationBackgroundBrush"), null, new Rect(inside.RenderSize));
        }

        picture.Render(background);
        picture.Render(inside);
        var folder = Directory.CreateDirectory(Path.Combine(Root(), "artifacts", "screens"));
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var stream = File.Create(Path.Combine(folder.FullName, file));
        png.Save(stream);
    }

    /// <summary>The starter's folder.</summary>
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
