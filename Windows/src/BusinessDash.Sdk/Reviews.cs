using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BusinessDash;

/// <summary>
/// The rules for showing and writing reviews of the business, the same in every
/// BusinessDash starter:
/// <list type="bullet">
/// <item>the average and total come from the page bundle's <c>reviews</c> block,
/// and each star's bar from its counts;</item>
/// <item>a platform review links out only over http(s), and a review written in
/// the app (<c>other</c>) has no platform to link to;</item>
/// <item>a written review needs 1 to 5 stars and some words, up to 5,000
/// characters; a title over 200 characters is cut, not refused.</item>
/// </list>
/// </summary>
public static partial class Reviews
{
    public const int PageSize = 10;
    public const int MaxLength = 5000;
    public const int MaxTitleLength = 200;

    /// <summary>What a customer reads once their review is sent.</summary>
    public const string Sent = "Thanks! Your review shows once it's approved.";

    /// <summary>The platforms a review can come from, in the order filters show them.</summary>
    public static IReadOnlyList<string> Sources { get; } = ["google", "yelp", "housecall_pro", "other"];

    /// <summary>The average, the total and a bar per star, 5 down to 1.</summary>
    public static ReviewSummary Summarize(ReviewTotals? totals, int fallbackTotal = 0)
    {
        var byStars = new int[6];
        foreach (var row in totals?.Counts ?? [])
        {
            if (row is { Rating: >= 1 and <= 5, Count: > 0 }) byStars[row.Rating] += row.Count;
        }

        var counted = byStars.Sum();
        return new ReviewSummary(
            totals?.Rating is { } rating && double.IsFinite(rating) ? rating : null,
            totals?.TotalCount ?? (counted > 0 ? counted : fallbackTotal),
            [.. new[] { 5, 4, 3, 2, 1 }.Select(stars =>
                new StarBar(stars, byStars[stars], counted > 0 ? (double)byStars[stars] / counted : 0))]);
    }

    /// <summary>"Google", "Yelp", "Housecall Pro", or null for a review written here.</summary>
    public static string? PlatformName(string? source) => source switch
    {
        "google" => "Google",
        "yelp" => "Yelp",
        "housecall_pro" => "Housecall Pro",
        _ => null,
    };

    /// <summary>A filter's label: the platform, or "Other".</summary>
    public static string SourceLabel(string? source) => PlatformName(source) ?? "Other";

    /// <summary>The known platforms among the reviews, in the order first seen.</summary>
    public static IReadOnlyList<string> SourcesIn(IEnumerable<Review> reviews) =>
        [.. reviews.Select(review => review.Source).OfType<string>().Where(Sources.Contains).Distinct()];

    /// <summary>The review on its platform, when it has one and the address is http(s).</summary>
    public static string? Link(Review review) =>
        PlatformName(review.Source) is null ? null : SafeWebUrl(review.ReviewUrl);

    /// <summary>The address when it is http(s) with a host, else null.</summary>
    public static string? SafeWebUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || WebUrl().Match(url) is not { Success: true } match) return null;
        var authority = match.Groups[1].Value;
        var host = authority[(authority.LastIndexOf('@') + 1)..].Split(':')[0];
        return host.Length > 0 ? url : null;
    }

    public static string ReviewerName(Review review) =>
        review.ReviewerName?.Trim() is { Length: > 0 } name ? name : "Anonymous";

    /// <summary>The first letter of the name, for an avatar without a photo.</summary>
    public static string ReviewerInitial(Review review) =>
        Rune.TryGetRuneAt(ReviewerName(review), 0, out var first) ? first.ToString().ToUpperInvariant() : "A";

    /// <summary>"★★★★☆".</summary>
    public static string Stars(double rating)
    {
        var full = double.IsFinite(rating)
            ? (int)Math.Clamp(Math.Round(rating, MidpointRounding.AwayFromZero), 0, 5)
            : 0;
        return new string('★', full) + new string('☆', 5 - full);
    }

    /// <summary>"Nov 20, 2026" (in UTC), or "" without a date.</summary>
    public static string Date(string? iso) => PostHtml.FormatDate(iso, brief: true);

    /// <summary>A review ready to send, or what to fix first.</summary>
    public static ReviewCheck Check(int rating, string? title, string body, string? jobId = null)
    {
        if (rating is < 1 or > 5) return new ReviewCheck(Error: "Choose a rating from 1 to 5 stars.");
        var text = body.Trim();
        if (text.Length == 0) return new ReviewCheck(Error: "Write a few words about your experience.");
        if (text.Length > MaxLength) return new ReviewCheck(Error: "Reviews are up to 5,000 characters.");
        var heading = title?.Trim() ?? "";
        if (heading.Length > MaxTitleLength) heading = heading[..MaxTitleLength];
        return new ReviewCheck(new ReviewInput(rating, heading.Length > 0 ? heading : null, text, jobId));
    }

    [GeneratedRegex("^https?://([^/?#]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebUrl();
}

/// <param name="Average">Null when there is no rating yet.</param>
/// <param name="Histogram">5 stars first.</param>
public sealed record ReviewSummary(double? Average, int Total, IReadOnlyList<StarBar> Histogram);

/// <summary>One bar: how many reviews gave these stars, and their share of all counted (0 to 1).</summary>
public sealed record StarBar(int Stars, int Count, double Share);

/// <summary>A review to post to <c>customer-portal/reviews</c>. What's null is left out.</summary>
/// <param name="JobId">Ties the review to one of the customer's jobs.</param>
public sealed record ReviewInput(int Rating, string? Title, string Body, string? JobId = null);

public sealed record ReviewCheck(ReviewInput? Review = null, string? Error = null)
{
    [JsonIgnore]
    public bool IsOk => Review is not null;
}
