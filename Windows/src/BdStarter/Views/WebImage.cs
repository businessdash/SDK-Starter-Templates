using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BusinessDash;

namespace BdStarter.Views;

/// <summary>
/// A picture from the web. It's fetched and decoded away from the thread that draws, at the
/// size it's shown rather than the size it was uploaded, and dropped when it goes off screen
/// first. Only a web address is ever fetched.
/// </summary>
public sealed class WebImage : Image
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.Register(
        nameof(Url), typeof(string), typeof(WebImage),
        new PropertyMetadata(null, (image, _) => ((WebImage)image).Load()));

    private static readonly HttpClient Http = new() { MaxResponseContentBufferSize = 20_000_000, Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Pictures on screen now, or until lately: scrolling back doesn't fetch again.</summary>
    private static readonly ConcurrentDictionary<(string Url, int Width), WeakReference<ImageSource>> Seen = new();

    private CancellationTokenSource? _loading;

    public WebImage()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => Load();
        Unloaded += (_, _) => _loading?.Cancel();
    }

    /// <summary>Gets a picture's bytes. The screen tests put their own here.</summary>
    public static Func<string, CancellationToken, Task<byte[]>> Fetch { get; set; } =
        (url, cancel) => Http.GetByteArrayAsync(url, cancel);

    public string? Url
    {
        get => (string?)GetValue(UrlProperty);
        set => SetValue(UrlProperty, value);
    }

    /// <summary>How wide it's shown, so a large photo isn't kept in memory at full size.</summary>
    public int ShownWidth { get; set; } = 400;

    private async void Load()
    {
        _loading?.Cancel();
        if (Reviews.SafeWebUrl(Url) is not { } url)
        {
            Source = null;
            return;
        }

        if (!IsLoaded) return;
        // Up to twice the width, for a screen at 200%.
        var key = (url, Width: (int)(ShownWidth * Math.Clamp(VisualTreeHelper.GetDpi(this).DpiScaleX, 1, 2)));
        if (Seen.TryGetValue(key, out var kept) && kept.TryGetTarget(out var picture))
        {
            Source = picture;
            return;
        }

        Source = null;
        using var loading = _loading = new CancellationTokenSource();
        try
        {
            picture = await Task.Run(async () => Decode(await Fetch(url, loading.Token), key.Width), loading.Token);
            Seen[key] = new WeakReference<ImageSource>(picture);
            if (_loading == loading) Source = picture;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException
            or NotSupportedException or FormatException or ArgumentException or OverflowException or COMException)
        {
            // No picture: what's behind it shows.
        }
        finally
        {
            if (_loading == loading) _loading = null;
        }
    }

    private static BitmapImage Decode(byte[] bytes, int width)
    {
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.DecodePixelWidth = width;
        picture.StreamSource = new MemoryStream(bytes);
        picture.EndInit();
        // Frozen, so the thread that draws may use it.
        picture.Freeze();
        return picture;
    }
}
