using System.Text.Json;
using System.Text.RegularExpressions;

namespace BusinessDash;

/// <summary>One tag for a document's <c>head</c>.</summary>
/// <param name="Children">The title's text, or a JSON-LD payload.</param>
public sealed record HeadTag(
    string Tag, IReadOnlyList<KeyValuePair<string, string>> Attributes, string? Children = null);

/// <summary>
/// The page's SEO settings from the dashboard, as head tags: title, description,
/// canonical address, <c>noIndex</c>, Open Graph, Twitter card, keywords, JSON-LD
/// and hreflang. A desktop app has no head, but a web view showing the business's
/// pages does, and so does a server using this library.
/// </summary>
/// <remarks>
/// Open Graph falls back to the page's own title and description. A relative
/// canonical address with no base is dropped, because a wrong one moves ranking
/// to the wrong page. <c>robots</c> is always written, because its absence means
/// "index".
/// </remarks>
public static partial class Seo
{
    public static IReadOnlyList<HeadTag> HeadTags(JsonElement? seo, string? baseUrl = null)
    {
        if (seo is not { ValueKind: JsonValueKind.Object } page) return [];

        var title = Text(page.At("seoTitle"));
        var description = Text(page.At("seoDescription"));
        var canonical = Absolute(Text(page.At("canonicalUrl")), baseUrl);
        var ogTitle = Text(page.At("ogTitle")) ?? title;
        var ogDescription = Text(page.At("ogDescription")) ?? description;
        var ogImage = Absolute(Text(page.At("ogImageUrl")), baseUrl);

        var tags = new List<HeadTag>();
        void Meta(string key, string name, string? content)
        {
            if (content is not null) tags.Add(new HeadTag("meta", [new(key, name), new("content", content)]));
        }

        if (title is not null) tags.Add(new HeadTag("title", [], title));
        Meta("name", "description", description);
        var keywords = page.At("keywords").Items().Select(word => Text(word)).OfType<string>().ToList();
        if (keywords.Count > 0) Meta("name", "keywords", string.Join(", ", keywords));
        Meta("name", "robots", ((JsonElement?)page).Flag("noIndex") ? "noindex, nofollow" : "index, follow");

        Meta("property", "og:title", ogTitle);
        Meta("property", "og:description", ogDescription);
        Meta("property", "og:image", ogImage);
        Meta("property", "og:url", canonical);
        Meta("property", "og:type", "website");

        Meta("name", "twitter:card", Text(page.At("twitterCard")) ?? "summary_large_image");
        Meta("name", "twitter:title", ogTitle);
        Meta("name", "twitter:description", ogDescription);
        Meta("name", "twitter:image", ogImage);

        if (canonical is not null) tags.Add(new HeadTag("link", [new("rel", "canonical"), new("href", canonical)]));
        if (page.At("hreflang") is { ValueKind: JsonValueKind.Object } languages)
        {
            foreach (var language in languages.EnumerateObject())
            {
                if (Absolute(Text(language.Value), baseUrl) is not { } href) continue;
                tags.Add(new HeadTag(
                    "link", [new("rel", "alternate"), new("hreflang", language.Name), new("href", href)]));
            }
        }

        foreach (var node in page.At("jsonldNodes").Items())
        {
            tags.Add(new HeadTag("script", [new("type", "application/ld+json")], node.GetRawText()));
        }

        return tags;
    }

    /// <summary>The tags as HTML, for a web view or a server-rendered page.</summary>
    public static string Render(JsonElement? seo, string? baseUrl = null) =>
        string.Join('\n', HeadTags(seo, baseUrl).Select(tag =>
        {
            var attributes = string.Concat(tag.Attributes.Select(pair => $" {pair.Key}=\"{Escape(pair.Value)}\""));
            return tag.Tag switch
            {
                "title" => $"<title>{Escape(tag.Children ?? "")}</title>",
                // Only "<" can end the script early. Escaping the whole payload would break the JSON.
                "script" => $"<script{attributes}>{(tag.Children ?? "").Replace("<", "\\u003c")}</script>",
                _ => $"<{tag.Tag}{attributes}>",
            };
        }));

    private static string? Text(JsonElement? value) => value.Text()?.Trim() is { Length: > 0 } text ? text : null;

    private static string? Absolute(string? url, string? baseUrl)
    {
        if (url is null || HasScheme().IsMatch(url)) return url;
        if (string.IsNullOrWhiteSpace(baseUrl)) return null;
        return baseUrl.TrimEnd('/') + (url.StartsWith('/') ? url : "/" + url);
    }

    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");

    [GeneratedRegex("^([a-z][a-z0-9+.-]*:|//)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HasScheme();
}
