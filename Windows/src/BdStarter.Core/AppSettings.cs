using BusinessDash.SignIn;

namespace BdStarter;

/// <summary>
/// The app's settings, from <c>bd.env</c>, which is built into the program. An
/// environment variable with the same name wins over it. The app runs with none of
/// them: the shop says it isn't connected, and the form and the quiz use the samples
/// that ship with it.
/// </summary>
public sealed record AppSettings
{
    public string Host { get; init; } = "https://businessdash.us";

    /// <summary>Starts with <c>pk_</c>. Never a secret key: anyone with the app can read this.</summary>
    public string PublishableKey { get; init; } = "";
    public string SiteId { get; init; } = "";

    /// <summary>One of your verified domains, such as <c>https://example.com</c>. The
    /// customer's jobs and plan are only answered for one.</summary>
    public string Origin { get; init; } = "";

    /// <summary>A Live form's slug. Empty: the sample.</summary>
    public string Form { get; init; } = "";

    /// <summary>A practice quiz's slug. Empty: the sample.</summary>
    public string Quiz { get; init; } = "";

    /// <summary>Your web store, for a product's Copy link. Empty hides the button.</summary>
    public string SiteUrl { get; init; } = "";

    /// <summary>Which "Continue with …" buttons to show.</summary>
    public IReadOnlyList<BdOAuthProvider> OAuthProviders { get; init; } = [];

    /// <summary>What's wrong with the settings, or null.</summary>
    public string? Problem
    {
        get
        {
            if (SiteId.Length == 0 || PublishableKey.Length == 0)
            {
                return "Copy bd.env.example to bd.env, put in your site id and publishable key, then build the app again.";
            }

            if (!PublishableKey.StartsWith("pk_", StringComparison.Ordinal))
            {
                return "BD_PK in bd.env isn't a publishable key. An app needs the one that starts with pk_.";
            }

            return Uri.TryCreate(Host, UriKind.Absolute, out var host) && host.Scheme is "https" or "http"
                ? null
                : "BD_HOST in bd.env isn't a web address.";
        }
    }

    public bool IsConfigured => Problem is null;

    /// <param name="file">The text of <c>bd.env</c>, or null without one.</param>
    /// <param name="environment">Tests pass their own; the app leaves it out.</param>
    public static AppSettings Load(string? file, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        var values = Parse(file ?? "");
        string Read(string name) =>
            environment(name)?.Trim() is { Length: > 0 } value ? value : values.GetValueOrDefault(name, "");

        return new AppSettings
        {
            Host = Read("BD_HOST") is { Length: > 0 } host ? host : "https://businessdash.us",
            PublishableKey = Read("BD_PK"),
            SiteId = Read("BD_SITE_ID"),
            Origin = Read("BD_ORIGIN"),
            Form = Read("BD_FORM"),
            Quiz = Read("BD_QUIZ"),
            SiteUrl = Read("BD_SITE_URL"),
            OAuthProviders = BdOAuthProviders.Parse(Read("BD_OAUTH_PROVIDERS")),
        };
    }

    /// <summary>
    /// Reads <c>NAME=value</c> lines. Blank lines and lines starting with <c>#</c> are
    /// skipped, and so is a <c># comment</c> after a value. Quotes around a value are
    /// taken off, and keep a <c>#</c> inside them.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Parse(string text)
    {
        var values = new Dictionary<string, string>();
        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=');
            if (equals <= 0 || line.StartsWith('#')) continue;
            var value = line[(equals + 1)..].Trim();
            if (value.Length > 0 && value[0] is '"' or '\'' && value.IndexOf(value[0], 1) is var end and > 0)
            {
                value = value[1..end];
            }
            else
            {
                var comment = value.StartsWith('#') ? 0 : value.IndexOf(" #", StringComparison.Ordinal);
                if (comment >= 0) value = value[..comment].TrimEnd();
            }

            values[line[..equals].TrimEnd()] = value;
        }

        return values;
    }
}
