using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BusinessDash.Wpf;

/// <summary>
/// The business's logo, kept on the computer and up to date with the dashboard.
/// What's inside it shows until there's a logo.
/// </summary>
/// <example><code>
/// &lt;bd:BdLogo Kind="Company" Client="{Binding Client}" Height="32"&gt;Acme Bakery&lt;/bd:BdLogo&gt;
/// </code></example>
/// <remarks>
/// It shows the last logo it saw, then checks for a newer one when it appears
/// and when the app comes to the front, five minutes apart at most. A new logo
/// replaces the old one everywhere it's on screen, with no app update. Windows
/// doesn't draw SVG here, so upload a PNG. The taskbar icon is part of the app and
/// takes a new version.
/// </remarks>
public class BdLogo : ContentControl
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(BdLogoKind), typeof(BdLogo),
        new PropertyMetadata(BdLogoKind.App, (logo, _) => ((BdLogo)logo).Update()));

    public static readonly DependencyProperty ClientProperty = DependencyProperty.Register(
        nameof(Client), typeof(BdClient), typeof(BdLogo),
        new PropertyMetadata(null, (logo, _) => ((BdLogo)logo).Update()));

    private object? _placeholder;
    private bool _showsLogo;

    public BdLogo()
    {
        Focusable = false;
        Loaded += (_, _) =>
        {
            BdLogos.Changed += Show;
            if (Application.Current is { } app) app.Activated += OnActivated;
            Update();
        };
        Unloaded += (_, _) =>
        {
            BdLogos.Changed -= Show;
            if (Application.Current is { } app) app.Activated -= OnActivated;
        };
    }

    public BdLogoKind Kind
    {
        get => (BdLogoKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>Null for an app with no keys yet, which shows what's inside.</summary>
    public BdClient? Client
    {
        get => (BdClient?)GetValue(ClientProperty);
        set => SetValue(ClientProperty, value);
    }

    private void OnActivated(object? sender, EventArgs e) => Check();

    private void Update()
    {
        if (!IsLoaded) return;
        Show();
        Check();
    }

    private void Check()
    {
        if (Client is { } client) _ = BdLogos.RefreshAsync(client);
    }

    private void Show()
    {
        var picture = Client is { } client ? BdLogos.Picture(Kind, client.SiteId) : null;
        if (picture is null)
        {
            if (_showsLogo) Content = _placeholder;
            _showsLogo = false;
            ClearValue(AutomationProperties.NameProperty);
            return;
        }

        if (!_showsLogo) _placeholder = Content;
        _showsLogo = true;
        var image = new Image { Source = picture, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var name = BdLogos.Cache.Branding(Client!.SiteId)?.Name ?? "Logo";
        AutomationProperties.SetName(image, name);
        AutomationProperties.SetName(this, name);
        Content = image;
    }
}

/// <summary>One cache for the app, so every logo on screen changes together.</summary>
public static class BdLogos
{
    /// <summary>The logos kept for this app, for a place that isn't a control.</summary>
    public static BdLogoCache Cache { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppDomain.CurrentDomain.FriendlyName, "businessdash", "logos"));

    internal static event Action? Changed;

    /// <summary>Call from the UI thread.</summary>
    internal static async Task RefreshAsync(BdClient client)
    {
        if (await Cache.RefreshAsync(client)) Changed?.Invoke();
    }

    /// <summary>The picture behind <see cref="BdLogo"/>, or null until there is one Windows can draw.</summary>
    public static ImageSource? Picture(BdLogoKind kind, string siteId)
    {
        if (Cache.Bytes(kind, siteId) is not { } bytes) return null;
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            // Wide enough for any screen it's drawn on, whatever was uploaded.
            picture.DecodePixelWidth = 1024;
            picture.StreamSource = new MemoryStream(bytes);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception error) when (error is NotSupportedException or IOException or ArgumentException
            or System.Runtime.InteropServices.COMException or OverflowException)
        {
            return null;
        }
    }
}
