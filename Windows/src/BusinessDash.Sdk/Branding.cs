using System.Text.Json;

namespace BusinessDash;

public enum BdLogoKind
{
    /// <summary>The square one, as an app icon is: the organization's picture.</summary>
    App,

    /// <summary>The company's full logo.</summary>
    Company,

    /// <summary>The website's logo, when a site has its own.</summary>
    Website,
}

/// <summary>A business's logos as the dashboard has them now.</summary>
public sealed record BdBranding
{
    public string? SiteName { get; init; }
    public string? OrgName { get; init; }

    /// <summary>The website's logo (Site Builder).</summary>
    public string? LogoUrl { get; init; }
    public string? FaviconUrl { get; init; }

    /// <summary>The organization's square picture (Settings → Organization).</summary>
    public string? OrgIcon { get; init; }

    /// <summary>The company profile's logo.</summary>
    public string? CompanyLogoUrl { get; init; }

    /// <summary>The business's name, for screen readers.</summary>
    public string? Name => OrgName ?? SiteName;

    /// <summary>
    /// Where a logo is, or the nearest thing to it when that one isn't set. Only
    /// https: a logo drawn in an app shouldn't be changeable on the way.
    /// </summary>
    public string? UrlFor(BdLogoKind logo)
    {
        string?[] choices = logo switch
        {
            BdLogoKind.App => [OrgIcon, FaviconUrl, CompanyLogoUrl, LogoUrl],
            BdLogoKind.Company => [CompanyLogoUrl, LogoUrl, OrgIcon],
            _ => [LogoUrl, CompanyLogoUrl, OrgIcon],
        };
        return choices.FirstOrDefault(url =>
            Uri.TryCreate(url, UriKind.Absolute, out var address)
            && address.Scheme == Uri.UriSchemeHttps
            && address.Host.Length > 0);
    }
}

public static class BrandingExtensions
{
    /// <summary>What <see cref="BdLogoCache"/> reads.</summary>
    public static Task<BdBranding> BrandingAsync(this BdClient client, CancellationToken cancel = default) =>
        client.GetAsync<BdBranding>(client.SitePath("branding"), cancel: cancel);
}

/// <summary>
/// Keeps a business's logos in a folder and up to date with the dashboard.
/// What was last seen is there at once, with no connection too. A check
/// downloads the logos that changed and removes the ones that were taken off; a
/// check that fails changes nothing. <c>BdLogo</c> is the control on top of this.
/// </summary>
public sealed class BdLogoCache(string directory)
{
    /// <summary>A logo is small. Anything bigger is a mistake, and isn't kept.</summary>
    private const int MaxBytes = 5 * 1024 * 1024;

    private sealed record Kept(string Name, string? Etag);

    /// <param name="Files">By address, so two logos that are the same picture are one file.</param>
    private sealed record Index(BdBranding Branding, DateTimeOffset CheckedAt, Dictionary<string, Kept> Files);

    private readonly SemaphoreSlim _checking = new(1, 1);

    // Checks finished, so a caller that waited can tell one ran meanwhile.
    private int _checks;

    /// <summary>The logos as last seen for a site. Reads the disk.</summary>
    public BdBranding? Branding(string siteId) => Read(siteId)?.Branding;

    /// <summary>A logo's picture (PNG, JPEG…) as last seen, or null. Reads the disk.</summary>
    public byte[]? Bytes(BdLogoKind logo, string siteId)
    {
        if (Read(siteId) is not { } index
            || index.Branding.UrlFor(logo) is not { } url
            || !index.Files.TryGetValue(url, out var file))
        {
            return null;
        }

        return ReadFile(Path.Combine(Folder(siteId), file.Name));
    }

    /// <summary>
    /// Bring the kept logos up to date. True when something may have changed. It
    /// checks at most once per <paramref name="ifOlderThan"/> (five minutes); a
    /// call made while one is running waits for it, so ten logos on a screen are
    /// one request.
    /// </summary>
    public async Task<bool> RefreshAsync(
        BdClient client, TimeSpan? ifOlderThan = null, CancellationToken cancel = default)
    {
        if (client.SiteId.Length == 0) return false;
        var seen = Volatile.Read(ref _checks);
        await _checking.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            // Whoever waited for a check draws again too: what's kept may have changed.
            if (_checks != seen) return true;
            if (Read(client.SiteId) is { } last
                && (DateTimeOffset.UtcNow - last.CheckedAt).Duration() < (ifOlderThan ?? TimeSpan.FromMinutes(5)))
            {
                return false;
            }

            var changed = await CheckAsync(client, cancel).ConfigureAwait(false);
            Interlocked.Increment(ref _checks);
            return changed;
        }
        finally
        {
            _checking.Release();
        }
    }

    private async Task<bool> CheckAsync(BdClient client, CancellationToken cancel)
    {
        var before = Read(client.SiteId);
        var folder = Folder(client.SiteId);
        BdBranding branding;
        try
        {
            branding = await client.BrandingAsync(cancel).ConfigureAwait(false);
            Directory.CreateDirectory(folder);
        }
        catch (Exception error) when (error is BdException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var urls = Enum.GetValues<BdLogoKind>().Select(branding.UrlFor).OfType<string>().Distinct().ToList();
        var files = new Dictionary<string, Kept>();
        var changed = before?.Branding != branding;
        var complete = true;
        foreach (var url in urls)
        {
            var kept = before?.Files.GetValueOrDefault(url);
            var now = await FetchAsync(client, url, kept, folder, cancel).ConfigureAwait(false);
            if (now is null) complete = false;
            else if (now != kept) changed = true;
            if ((now ?? kept) is { } file) files[url] = file;
        }

        var known = before?.Files.Values.Select(file => file.Name).ToHashSet() ?? [];
        // A new logo that didn't arrive: keep showing the old one, and ask again.
        if (before is not null && files.Count < urls.Count)
        {
            Remove(folder, files.Values.Select(file => file.Name).Except(known));
            return false;
        }

        // Due again at once when a picture is missing.
        var index = new Index(branding, complete ? DateTimeOffset.UtcNow : DateTimeOffset.UnixEpoch, files);
        try
        {
            var next = Path.Combine(folder, "index.next");
            await File.WriteAllTextAsync(next, JsonSerializer.Serialize(index, BdClient.Json), cancel)
                .ConfigureAwait(false);
            File.Move(next, Path.Combine(folder, "index.json"), overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        Remove(folder, known.Except(files.Values.Select(file => file.Name)));
        return changed;
    }

    /// <summary><paramref name="kept"/> itself when the picture is the same, a new
    /// file when it isn't, null when it couldn't be had.</summary>
    private static async Task<Kept?> FetchAsync(
        BdClient client, string url, Kept? kept, string folder, CancellationToken cancel)
    {
        var old = kept is null ? null : ReadFile(Path.Combine(folder, kept.Name));
        try
        {
            var picture = await client.DownloadImageAsync(url, old is null ? null : kept!.Etag, MaxBytes, cancel)
                .ConfigureAwait(false);
            if (picture is not { } got) return null;
            if (got.Bytes is null) return old is null ? null : kept;
            if (old is not null && old.AsSpan().SequenceEqual(got.Bytes)) return kept;
            var file = new Kept($"{Guid.NewGuid()}.logo", got.Etag);
            await File.WriteAllBytesAsync(Path.Combine(folder, file.Name), got.Bytes, cancel).ConfigureAwait(false);
            return file;
        }
        catch (Exception error) when (error is BdException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A site id is a UUID; anything else can't name a path outside this folder.
    private string Folder(string siteId) =>
        Path.Combine(directory, string.Concat(siteId.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-')));

    private Index? Read(string siteId)
    {
        try
        {
            return ReadFile(Path.Combine(Folder(siteId), "index.json")) is { } json
                ? JsonSerializer.Deserialize<Index>(json, BdClient.Json)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static byte[]? ReadFile(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Remove(string folder, IEnumerable<string> names)
    {
        foreach (var name in names.ToList())
        {
            try
            {
                File.Delete(Path.Combine(folder, name));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Something has it open. It's only a spare file.
            }
        }
    }
}
