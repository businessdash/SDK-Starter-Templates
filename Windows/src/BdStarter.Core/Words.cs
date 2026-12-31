using System.Globalization;
using BusinessDash;

namespace BdStarter;

/// <summary>The words more than one screen uses.</summary>
public static class Words
{
    public const string NotConnected = "This isn't connected to your business yet.";

    /// <summary>BusinessDash's own message when it sent one for the customer (a coupon it
    /// doesn't know, a size that sold out), else <paramref name="fallback"/>.</summary>
    public static string Problem(BdException error, string fallback) => error switch
    {
        // Without a message, the exception says which address failed: not for a customer.
        BdHttpException when !error.Message.StartsWith("BD request to ", StringComparison.Ordinal)
            && error.Message.Trim().Length > 0 => error.Message,
        BdAccessRejectedException => error.Message,
        _ => fallback,
    };

    public static string LoadProblem(BdException error, string what) =>
        error.IsUnavailable ? $"The {what} is temporarily unavailable." : $"Couldn't load the {what}.";

    /// <summary>4.1, wherever the person is.</summary>
    public static string OneDecimal(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    public static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    public static string Joined(params string?[] parts) =>
        string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));
}

/// <summary>Stars and how to say them.</summary>
public sealed record StarsView(double Rating)
{
    public string Spoken => $"{Words.OneDecimal(Rating)} out of 5";
}
