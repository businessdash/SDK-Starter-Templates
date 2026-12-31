using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>Pictures and icons, fetched and decoded away from the UI thread and kept while the app runs.</summary>
internal static class Pictures
{
    private const int MaxPicture = 15 * 1024 * 1024;

    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };
    private static readonly ConcurrentDictionary<string, Task<IReadOnlyList<BdIconPath>?>> Icons = new();
    private static readonly ConcurrentDictionary<string, Task<IReadOnlyList<string>?>> IconNames = new();
    private static readonly ConcurrentDictionary<string, WeakReference<ImageSource>> Remote = new();

    // Lucide (ISC license).
    internal const string File = """<path d="M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z"/><path d="M14 2v4a2 2 0 0 0 2 2h4"/>""";
    internal const string Card = """<rect width="20" height="14" x="2" y="5" rx="2"/><line x1="2" x2="22" y1="10" y2="10"/>""";
    internal const string Tag = """<path d="M12.586 2.586A2 2 0 0 0 11.172 2H4a2 2 0 0 0-2 2v7.172a2 2 0 0 0 .586 1.414l8.704 8.704a2.426 2.426 0 0 0 3.42 0l6.58-6.58a2.426 2.426 0 0 0 0-3.42z"/><circle cx="7.5" cy="7.5" r=".5" fill="currentColor"/>""";
    internal const string Check = """<path d="M20 6 9 17l-5-5"/>""";
    internal const string Star = """<path d="M11.525 2.295a.53.53 0 0 1 .95 0l2.31 4.679a2.123 2.123 0 0 0 1.595 1.16l5.166.756a.53.53 0 0 1 .294.904l-3.736 3.638a2.123 2.123 0 0 0-.611 1.878l.882 5.14a.53.53 0 0 1-.771.56l-4.618-2.428a2.122 2.122 0 0 0-1.973 0L6.396 21.01a.53.53 0 0 1-.77-.56l.881-5.139a2.122 2.122 0 0 0-.611-1.879L2.16 9.795a.53.53 0 0 1 .294-.906l5.165-.755a2.122 2.122 0 0 0 1.597-1.16z"/>""";
    internal const string StarFilled = """<path fill="currentColor" d="M11.525 2.295a.53.53 0 0 1 .95 0l2.31 4.679a2.123 2.123 0 0 0 1.595 1.16l5.166.756a.53.53 0 0 1 .294.904l-3.736 3.638a2.123 2.123 0 0 0-.611 1.878l.882 5.14a.53.53 0 0 1-.771.56l-4.618-2.428a2.122 2.122 0 0 0-1.973 0L6.396 21.01a.53.53 0 0 1-.77-.56l.881-5.139a2.122 2.122 0 0 0-.611-1.879L2.16 9.795a.53.53 0 0 1 .294-.906l5.165-.755a2.122 2.122 0 0 0 1.597-1.16z"/>""";
    internal const string Cross = """<path d="M18 6 6 18"/><path d="m6 6 12 12"/>""";
    internal const string Warning = """<circle cx="12" cy="12" r="10"/><line x1="12" x2="12" y1="8" y2="12"/><line x1="12" x2="12.01" y1="16" y2="16"/>""";
    internal const string Lock = """<rect width="18" height="11" x="3" y="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>""";
    internal const string Clock = """<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>""";
    internal const string Hourglass = """<path d="M5 22h14"/><path d="M5 2h14"/><path d="M17 22v-4.172a2 2 0 0 0-.586-1.414L12 12l-4.414 4.414A2 2 0 0 0 7 17.828V22"/><path d="M7 2v4.172a2 2 0 0 0 .586 1.414L12 12l4.414-4.414A2 2 0 0 0 17 6.172V2"/>""";

    /// <summary>A picture drawn in the text's color. The words beside it say what it means, so screen readers skip it.</summary>
    internal static FrameworkElement Glyph(string svg, double size = 18, string? color = null) => Draw(BdSvg.Paths(svg), size, color);

    /// <summary>One of BD's icons by name, blank until it arrives.</summary>
    internal static FrameworkElement Icon(string host, string name, double size = 20, string? color = null)
    {
        var place = new Border { Width = size, Height = size };
        _ = FillAsync();
        return place;

        async Task FillAsync()
        {
            if (await IconAsync(host, name) is { } paths) place.Child = Draw(paths, size, color);
        }
    }

    private static FrameworkElement Draw(IReadOnlyList<BdIconPath> paths, double size, string? color)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        foreach (var path in paths)
        {
            var shape = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(path.Data), StrokeThickness = path.Filled ? 0 : 2,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            };
            shape.SetBinding(path.Filled ? Shape.FillProperty : Shape.StrokeProperty, new Binding
            {
                Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self,
            });
            canvas.Children.Add(shape);
        }

        var view = new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
        if (color is not null) view.Paint(TextElement.ForegroundProperty, color);
        return view;
    }

    /// <summary>One download however many places ask, and another try later when it fails.</summary>
    private static async Task<T?> OnceAsync<T>(ConcurrentDictionary<string, Task<T?>> kept, string key, Func<Task<T?>> fetch) where T : class
    {
        var task = kept.GetOrAdd(key, _ => Task.Run(fetch));
        var value = await task.ConfigureAwait(false);
        if (value is null) kept.TryRemove(KeyValuePair.Create(key, task));
        return value;
    }

    private static Task<IReadOnlyList<BdIconPath>?> IconAsync(string host, string name) =>
        name.Length is 0 or > 80 || name.AsSpan().ContainsAnyExcept("abcdefghijklmnopqrstuvwxyz0123456789-")
            ? Task.FromResult<IReadOnlyList<BdIconPath>?>(null)
            : OnceAsync(Icons, $"{host}/api/icons/{name}.svg", async () =>
                await GetAsync($"{host}/api/icons/{name}.svg", 256 * 1024).ConfigureAwait(false) is { } svg
                    ? BdSvg.Paths(Encoding.UTF8.GetString(svg))
                    : null);

    /// <summary>Every icon BD offers, for a picker the form doesn't limit. Empty when it can't be read.</summary>
    internal static async Task<IReadOnlyList<string>> IconNamesAsync(string host) => await OnceAsync<IReadOnlyList<string>>(
        IconNames, host, async () => await GetAsync($"{host}/api/icons", 2 * 1024 * 1024).ConfigureAwait(false) is { } body
            && BdJson.TryParse(Encoding.UTF8.GetString(body))?["icons"]?.StringArray is { Count: > 0 } names ? names : null) ?? [];

    /// <summary>A picture from the web, in a frame that stays empty until it arrives.</summary>
    internal static Image Web(string url, double width = double.NaN, double height = double.NaN, Stretch stretch = Stretch.UniformToFill) =>
        Frame(() => RemoteAsync(url), width, height, stretch);

    /// <summary>A picked picture that hasn't been sent yet.</summary>
    internal static Image Local(BdPickedFile file, double width = double.NaN, double height = double.NaN, Stretch stretch = Stretch.UniformToFill) =>
        Frame(() => Task.Run(() => Decode(file.Data, 1600)), width, height, stretch);

    private static Image Frame(Func<Task<ImageSource?>> load, double width, double height, Stretch stretch)
    {
        var image = new Image
        {
            Width = width, Height = height, Stretch = stretch,
            // Shown whole, it's never blown up past its own size.
            StretchDirection = stretch == Stretch.Uniform ? StretchDirection.DownOnly : StretchDirection.Both,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _ = FillAsync();
        return image;

        async Task FillAsync() => image.Source = await load();
    }

    private static async Task<ImageSource?> RemoteAsync(string url)
    {
        if (Remote.TryGetValue(url, out var kept) && kept.TryGetTarget(out var picture)) return picture;
        var loaded = await Task.Run(async () =>
            await GetAsync(url, MaxPicture).ConfigureAwait(false) is { } bytes ? Decode(bytes, 1600) : null);
        if (loaded is not null) Remote[url] = new WeakReference<ImageSource>(loaded);
        return loaded;
    }

    private static async Task<byte[]?> GetAsync(string url, int limit)
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > limit) return null;
            await response.Content.LoadIntoBufferAsync(limit).ConfigureAwait(false);
            return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or UriFormatException)
        {
            return null;
        }
    }

    /// <summary>Frozen, so any thread can draw it. Null when Windows can't read it.</summary>
    private static ImageSource? Decode(byte[] bytes, int width)
    {
        try
        {
            var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            // Never larger than it was: that would only blur it.
            if (frame.PixelWidth > width) picture.DecodePixelWidth = width;
            picture.StreamSource = new MemoryStream(bytes);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception error) when (error is NotSupportedException or IOException or ArgumentException
            or System.Runtime.InteropServices.COMException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }
}
