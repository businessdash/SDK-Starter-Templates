using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BusinessDash.SignIn;

/// <summary>
/// Where sign-in goes: BusinessDash's <c>auth/customer/</c> routes, which run every
/// password, code and provider sign-in against the same accounts as the hosted
/// sign-in, so they all reach one person.
/// </summary>
public interface IBdSignInBackend
{
    /// <summary>The business's name and which ways to sign in it offers.</summary>
    Task<BdSignInOptions> OptionsAsync(CancellationToken cancel = default);

    /// <summary>Signed in, or a code to confirm the email with first
    /// (finish with <see cref="VerifyAsync"/> and no new password).</summary>
    Task<BdPasswordSignIn> SignInAsync(string email, string password, CancellationToken cancel = default);

    /// <summary>Emails a code. The account is made when the code comes back.</summary>
    Task<BdCodeSent> StartSignUpAsync(
        string email, string password, string? firstName, string? lastName, CancellationToken cancel = default);

    /// <summary>Emails a code for a new password. An unknown email gets the same
    /// answer, so nobody can find out who has an account.</summary>
    Task<BdCodeSent> StartResetAsync(string email, CancellationToken cancel = default);

    /// <summary>The emailed code: makes the account, or sets the new password, and signs in.</summary>
    Task<BdSignInSession> VerifyAsync(
        string pendingId, string code, string? newPassword, CancellationToken cancel = default);

    /// <summary>The address to open for "Continue with …". It comes back to
    /// <paramref name="redirectUri"/> with <c>bd_oauth_code</c>.</summary>
    Task<string> StartOAuthAsync(
        BdOAuthProvider provider, string redirectUri, string codeChallenge, CancellationToken cancel = default);

    /// <summary>Trades a <c>bd_oauth_code</c> for a session, with the verifier behind its challenge.</summary>
    Task<BdSignInSession> FinishOAuthAsync(string code, string codeVerifier, CancellationToken cancel = default);
}

/// <summary>What a password sign-in comes to: exactly one of the two is set.</summary>
public sealed record BdPasswordSignIn(BdSignInSession? Session, BdCodeSent? ConfirmEmail);

/// <summary>A code is on its way, or would be for an email with no account.</summary>
public sealed record BdCodeSent(string PendingId, string ExpiresAt);

public sealed record BdSignInOptions
{
    /// <summary>The business's name, as BusinessDash knows it.</summary>
    public string? Name { get; init; }
    public bool Password { get; init; } = true;

    /// <summary>The "Continue with …" buttons, in BusinessDash's order.</summary>
    public IReadOnlyList<BdOAuthProvider> OAuth { get; init; } = [];

    /// <summary><c>#rrggbb</c> for the main button. Null: the app's own.</summary>
    public string? PrimaryColor { get; init; }

    /// <summary><c>#rrggbb</c> for links. Null: the primary.</summary>
    public string? SecondaryColor { get; init; }

    /// <summary>The business's logo, shown when the app gives none.</summary>
    public string? LogoUrl { get; init; }

    /// <summary>Only the providers in <paramref name="allowed"/>. Null changes nothing.</summary>
    public BdSignInOptions Allowing(IReadOnlyCollection<BdOAuthProvider>? allowed) =>
        allowed is null ? this : this with { OAuth = OAuth.Where(allowed.Contains).ToList() };
}

/// <summary>The "Continue with …" providers, in the order the screen shows them.</summary>
public enum BdOAuthProvider { Apple, Google, GitHub, Discord }

public static class BdOAuthProviders
{
    public static IReadOnlyList<BdOAuthProvider> All { get; } =
        [BdOAuthProvider.Apple, BdOAuthProvider.Google, BdOAuthProvider.GitHub, BdOAuthProvider.Discord];

    /// <summary>The name BusinessDash uses for it.</summary>
    public static string Wire(this BdOAuthProvider provider) => provider switch
    {
        BdOAuthProvider.Apple => "apple",
        BdOAuthProvider.Google => "google",
        BdOAuthProvider.GitHub => "github",
        _ => "discord",
    };

    public static BdOAuthProvider? FromWire(string? wire)
    {
        foreach (var provider in All)
        {
            if (provider.Wire() == wire) return provider;
        }

        return null;
    }

    /// <summary>
    /// The providers an app chose, from a setting: names separated by commas or
    /// spaces, in any case. Null, empty or <c>none</c> is none, which leaves email
    /// and password. Unknown names are dropped, and the order is the screen's own.
    /// </summary>
    public static IReadOnlyList<BdOAuthProvider> Parse(string? raw)
    {
        var named = (raw ?? "").ToLowerInvariant()
            .Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return All.Where(provider => named.Contains(provider.Wire())).ToList();
    }
}

/// <summary>
/// What went wrong, in words the person can act on. <see cref="Code"/> is
/// BusinessDash's (<c>invalid_credentials</c>, <c>invalid_code</c>,
/// <c>code_expired</c>, <c>weak_password</c>, <c>locked</c>, …), or
/// <c>offline</c> / <c>unavailable</c>.
/// </summary>
public sealed class BdSignInException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;

    public static BdSignInException Offline() =>
        new("offline", "You're offline. Check your connection and try again.");

    public static BdSignInException Unavailable() =>
        new("unavailable", "Sign-in isn't available just now. Try again in a minute.");
}

/// <summary>
/// Who signed in, at which business, and the token that <c>auth/me</c> and the
/// customer portal take.
/// </summary>
public sealed record BdSignInSession(
    string UserId,
    string? Email,
    string? FirstName,
    string? LastName,
    string OrganizationId,
    string? Role,
    string SessionToken,
    string ExpiresAt)
{
    /// <summary>"First Last", or the email when there is no name.</summary>
    public string DisplayName
    {
        get
        {
            var name = string.Join(" ", new[] { FirstName, LastName }.Where(part => !string.IsNullOrEmpty(part)));
            return name.Length > 0 ? name : Email ?? "";
        }
    }

    // A record prints every property. The token is a secret, so it stays out of logs.
    public override string ToString() => $"BdSignInSession {{ UserId = {UserId} }}";

    /// <summary>Reads BusinessDash's reply:
    /// <c>{ user: { id, email, firstName, lastName }, organizationId, role, sessionToken, expiresAt }</c>.</summary>
    public static BdSignInSession Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var user = root.GetProperty("user");
        static string Required(JsonElement from, string name) =>
            BdServerSignInBackend.Text(from, name) ?? throw new JsonException($"The reply has no {name}.");
        return new BdSignInSession(
            Required(user, "id"),
            BdServerSignInBackend.Text(user, "email"),
            BdServerSignInBackend.Text(user, "firstName"),
            BdServerSignInBackend.Text(user, "lastName"),
            Required(root, "organizationId"),
            BdServerSignInBackend.Text(root, "role"),
            Required(root, "sessionToken"),
            BdServerSignInBackend.Text(root, "expiresAt") ?? "");
    }
}

/// <summary>
/// Sign-in through BusinessDash (<see cref="BusinessDash"/>), or through a server of
/// your own that takes the same requests at the same paths: <c>options</c> (GET),
/// <c>sign-in</c>, <c>sign-up</c>, <c>forgot-password</c>, <c>verify</c>,
/// <c>oauth/start</c> and <c>oauth/exchange</c> (POST). A problem is
/// <c>{ error, message }</c> with a 4xx or 5xx status.
/// </summary>
public sealed class BdServerSignInBackend : IBdSignInBackend, IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly IReadOnlyDictionary<string, string> _headers;
    private readonly Func<string, BdSignInSession> _readSession;

    /// <param name="readSession">Reads a sign-in's reply when your server's differs from BusinessDash's.</param>
    /// <param name="handler">Tests pass their own; the app leaves it out.</param>
    public BdServerSignInBackend(
        string baseUrl,
        IReadOnlyDictionary<string, string>? headers = null,
        Func<string, BdSignInSession>? readSession = null,
        HttpMessageHandler? handler = null)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _headers = headers ?? new Dictionary<string, string>();
        _readSession = readSession ?? BdSignInSession.Parse;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// Straight to BusinessDash with the publishable <c>pk_…</c> key the app already
    /// ships. No server needed.
    /// </summary>
    /// <param name="origin">One of the business's verified domains, for a key that is
    /// limited to one.</param>
    public static BdServerSignInBackend BusinessDash(
        string publishableKey,
        string host = "https://businessdash.us",
        string? origin = null,
        HttpMessageHandler? handler = null)
    {
        // Secret keys start with bd_, so only "is it a pk_ key" catches every one.
        var key = publishableKey.Trim();
        if (key.Length > 0 && !key.StartsWith("pk_", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Use the publishable pk_ key in an app, never a secret key.", nameof(publishableKey));
        }

        var headers = new Dictionary<string, string> { ["Authorization"] = $"Bearer {key}" };
        if (!string.IsNullOrEmpty(origin)) headers["Origin"] = origin;
        return new BdServerSignInBackend(
            host.TrimEnd('/') + "/api/package/v1/auth/customer", headers, handler: handler);
    }

    public async Task<BdSignInOptions> OptionsAsync(CancellationToken cancel = default)
    {
        var reply = await CallAsync("options", null, cancel).ConfigureAwait(false);
        var links = reply.TryGetProperty("oauth", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString())
            : [];
        return new BdSignInOptions
        {
            Name = Text(reply, "name"),
            Password = !reply.TryGetProperty("password", out var password) || password.ValueKind != JsonValueKind.False,
            OAuth = links.Select(BdOAuthProviders.FromWire).OfType<BdOAuthProvider>().Distinct().ToList(),
            PrimaryColor = Text(reply, "primaryColor"),
            SecondaryColor = Text(reply, "secondaryColor"),
            LogoUrl = Text(reply, "logoUrl"),
        };
    }

    public async Task<BdPasswordSignIn> SignInAsync(string email, string password, CancellationToken cancel = default)
    {
        var text = await SendAsync("sign-in", new { email, password }, cancel).ConfigureAwait(false);
        var reply = Read(text);
        if (Text(reply, "pendingId") is not null && Text(reply, "sessionToken") is null)
        {
            return new BdPasswordSignIn(null, Sent(reply));
        }

        return new BdPasswordSignIn(Session(text), null);
    }

    public async Task<BdCodeSent> StartSignUpAsync(
        string email, string password, string? firstName, string? lastName, CancellationToken cancel = default) =>
        Sent(await CallAsync("sign-up", new { email, password, firstName, lastName }, cancel).ConfigureAwait(false));

    public async Task<BdCodeSent> StartResetAsync(string email, CancellationToken cancel = default) =>
        Sent(await CallAsync("forgot-password", new { email }, cancel).ConfigureAwait(false));

    public async Task<BdSignInSession> VerifyAsync(
        string pendingId, string code, string? newPassword, CancellationToken cancel = default) =>
        Session(await SendAsync("verify", new { pendingId, code, newPassword }, cancel).ConfigureAwait(false));

    public async Task<string> StartOAuthAsync(
        BdOAuthProvider provider, string redirectUri, string codeChallenge, CancellationToken cancel = default)
    {
        var body = new { provider = provider.Wire(), redirectUri, codeChallenge };
        var reply = await CallAsync("oauth/start", body, cancel).ConfigureAwait(false);
        return Text(reply, "url") ?? throw BdSignInException.Unavailable();
    }

    public async Task<BdSignInSession> FinishOAuthAsync(
        string code, string codeVerifier, CancellationToken cancel = default) =>
        Session(await SendAsync("oauth/exchange", new { code, codeVerifier }, cancel).ConfigureAwait(false));

    private static BdCodeSent Sent(JsonElement reply) =>
        new(Text(reply, "pendingId") ?? throw BdSignInException.Unavailable(), Text(reply, "expiresAt") ?? "");

    private BdSignInSession Session(string text)
    {
        try
        {
            return _readSession(text);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw BdSignInException.Unavailable();
        }
    }

    private async Task<JsonElement> CallAsync(string path, object? body, CancellationToken cancel) =>
        Read(await SendAsync(path, body, cancel).ConfigureAwait(false));

    private static JsonElement Read(string text) => ReadObject(text) ?? throw BdSignInException.Unavailable();

    private static JsonElement? ReadObject(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string? Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object
        && from.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private async Task<string> SendAsync(string path, object? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, $"{_baseUrl}/{path}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        // Tells BusinessDash this is an app, not an old JavaScript SDK.
        request.Headers.Add("X-BD-Client", "dotnet-sign-in/2");
        foreach (var (name, value) in _headers) request.Headers.TryAddWithoutValidation(name, value);
        if (body is not null)
        {
            request.Content = new StringContent(
                JsonSerializer.Serialize(body, body.GetType(), BdClient.Json), Encoding.UTF8, "application/json");
        }

        int status;
        string text;
        try
        {
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            status = (int)response.StatusCode;
            text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException)
        {
            throw BdSignInException.Offline();
        }

        if (status is >= 200 and < 300) return text;
        var problem = ReadObject(text) ?? default;
        if (Text(problem, "message") is { } message)
        {
            throw new BdSignInException(Text(problem, "error") ?? "failed", message);
        }

        throw status == 429
            ? new BdSignInException("too_many_tries", "That's a lot of tries. Wait a few minutes, then try again.")
            : BdSignInException.Unavailable();
    }

    public void Dispose() => _http.Dispose();
}
