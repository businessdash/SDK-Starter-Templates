using System.Text.RegularExpressions;

namespace BusinessDash;

/// <summary>One of the business's social profiles, with its handle made into an address.</summary>
/// <param name="IconSlug">A simple-icons slug, or null for a platform with no icon there.</param>
public sealed record SocialProfile(string Key, string Label, string? IconSlug, string Url);

public static partial class Socials
{
    /// <summary>
    /// A stored value as an address. People type these by hand, so the same field
    /// holds <c>https://instagram.com/acme</c>, <c>acme</c> or <c>@acme</c>. A full
    /// address stays as it is, a known platform puts its prefix before the handle,
    /// and anything else is taken as a bare domain.
    /// </summary>
    public static string Href(string value, SocialPlatform platform)
    {
        var text = value.Trim();
        if (FullAddress().IsMatch(text)) return text;
        return platform.HrefPrefix is { } prefix
            ? prefix + (text.StartsWith('@') ? text[1..] : text)
            : "https://" + text.TrimStart('/');
    }

    /// <summary>The platform for a stored key, whatever its case (<c>twitterX</c>, <c>TWITTERX</c>).</summary>
    public static SocialPlatform? PlatformFor(string key) =>
        SocialPlatforms.All.FirstOrDefault(platform => platform.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The page bundle's <c>socials</c> map as a list to show, always in the same
    /// order. Empty values and unknown keys are dropped.
    /// </summary>
    public static IReadOnlyList<SocialProfile> Resolve(IEnumerable<KeyValuePair<string, string?>>? socials)
    {
        var present = new Dictionary<string, string>();
        foreach (var (key, value) in socials ?? [])
        {
            if (value?.Trim() is { Length: > 0 } text && PlatformFor(key) is { } platform)
            {
                present.TryAdd(platform.Key, text);
            }
        }

        return
        [
            .. SocialPlatforms.All
                .Where(platform => present.ContainsKey(platform.Key))
                .Select(platform => new SocialProfile(
                    platform.Key, platform.Label, platform.IconSlug, Href(present[platform.Key], platform))),
        ];
    }

    [GeneratedRegex("^(https?://|mailto:|tel:)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FullAddress();
}
