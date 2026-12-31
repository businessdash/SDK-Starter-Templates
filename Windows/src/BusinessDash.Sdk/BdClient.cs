using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace BusinessDash;

/// <summary>
/// Sends requests to the BusinessDash Package API.
/// </summary>
/// <remarks>
/// <para>
/// <b>The key.</b> A desktop app ships its key inside the program, where anyone
/// can read it. So this takes a <b>publishable <c>pk_…</c> key</b> and refuses
/// anything else. That covers everything a customer does: the store, cart,
/// checkout, blog, forms, chat, sign-in and the customer portal. A call that
/// needs a secret key belongs on a server you run.
/// </para>
/// <para>
/// <b>The access gate.</b> A read against a lapsed plan answers HTTP 200 with
/// <c>available: false</c> in the body, so the body is checked before the status.
/// </para>
/// </remarks>
public sealed class BdClient : IDisposable
{
    /// <summary>
    /// How the platform's JSON is read and written. Unknown fields are skipped:
    /// the platform adds some between releases. Nulls aren't sent.
    /// </summary>
    public static JsonSerializerOptions Json { get; } = MakeJson();

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _key;
    private readonly string? _origin;

    /// <param name="host">Usually <c>https://businessdash.us</c>.</param>
    /// <param name="publishableKey">Starts with <c>pk_</c>. Empty until the app has one.</param>
    /// <param name="siteId">The site's id, from the dashboard.</param>
    /// <param name="handler">Tests pass their own; the app leaves it out.</param>
    /// <param name="origin">
    /// One of the business's verified domains, such as <c>https://example.com</c>.
    /// The customer portal answers only requests from one, and an app has no page
    /// to send one from.
    /// </param>
    public BdClient(
        string host,
        string publishableKey,
        string siteId,
        HttpMessageHandler? handler = null,
        string? origin = null)
    {
        // Secret keys start with bd_, so only "is it a pk_ key" catches every one.
        var key = publishableKey.Trim();
        if (key.Length > 0 && !key.StartsWith("pk_", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "BdClient takes a publishable pk_ key only. An app ships its key inside the program, "
                + "where anyone can read it. Put anything that needs a secret key behind a server you run.",
                nameof(publishableKey));
        }

        _baseUrl = host.TrimEnd('/') + "/api/package/v1";
        _key = key;
        _origin = string.IsNullOrEmpty(origin) ? null : origin;
        SiteId = siteId;
        _http = handler is null
            ? new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    public string SiteId { get; }

    /// <summary>The path of a route that belongs to the site.</summary>
    public string SitePath(string suffix) => $"sites/{Uri.EscapeDataString(SiteId)}/{suffix}";

    public Task<T> GetAsync<T>(
        string path,
        IReadOnlyDictionary<string, string?>? query = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancel = default) =>
        SendAsync<T>(HttpMethod.Get, path, query, null, headers, cancel);

    public Task<T> PostAsync<T>(
        string path,
        object? body = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancel = default) =>
        SendAsync<T>(HttpMethod.Post, path, null, body, headers, cancel);

    public Task<T> PatchAsync<T>(
        string path,
        object body,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancel = default) =>
        SendAsync<T>(HttpMethod.Patch, path, null, body, headers, cancel);

    public Task<T> DeleteAsync<T>(
        string path,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancel = default) =>
        SendAsync<T>(HttpMethod.Delete, path, null, null, headers, cancel);

    /// <summary>One request. Throws a <see cref="BdException"/>, or an
    /// <see cref="OperationCanceledException"/> when <paramref name="cancel"/> did it.</summary>
    public async Task<T> SendAsync<T>(
        HttpMethod method,
        string path,
        IReadOnlyDictionary<string, string?>? query = null,
        object? body = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancel = default)
    {
        var json = body is null ? null : JsonSerializer.Serialize(body, body.GetType(), Json);
        var (status, text) = await SendRawAsync(method, path, json, query, headers, cancel).ConfigureAwait(false);
        return Decode<T>(status, text, path);
    }

    /// <summary>
    /// A picture from any address. A file's address isn't BusinessDash's, so it
    /// never gets the key. No bytes means it matches <paramref name="etag"/>; null
    /// means there's no picture of an acceptable size there.
    /// </summary>
    internal async Task<(byte[]? Bytes, string? Etag)?> DownloadImageAsync(
        string url, string? etag, int maxBytes, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel)
                .ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified) return (null, etag);
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (response.StatusCode != System.Net.HttpStatusCode.OK
                || !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                || response.Content.Headers.ContentLength > maxBytes)
            {
                return null;
            }

            await response.Content.LoadIntoBufferAsync(maxBytes, cancel).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
            return bytes.Length == 0 ? null : (bytes, response.Headers.ETag?.ToString());
        }
        catch (HttpRequestException error)
        {
            throw new BdTransportException(error);
        }
        catch (OperationCanceledException error) when (!cancel.IsCancellationRequested)
        {
            throw new BdTransportException(error);
        }
    }

    /// <summary>One request, with whatever status and text came back. The caller
    /// checks both, the access gate included.</summary>
    internal async Task<(int Status, string Body)> SendRawAsync(
        HttpMethod method,
        string path,
        string? json,
        IReadOnlyDictionary<string, string?>? query,
        IReadOnlyDictionary<string, string>? headers,
        CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, $"{_baseUrl}/{path}{QueryString(query)}");
        if (_key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        // Says what this is, for BusinessDash's security-update checks.
        request.Headers.Add("X-BD-Client", "dotnet/1");
        if (_origin is not null) request.Headers.TryAddWithoutValidation("Origin", _origin);
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        try
        {
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            return ((int)response.StatusCode, text);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // A screen that moved on, not a network failure.
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException)
        {
            throw new BdTransportException(error);
        }
    }

    private static T Decode<T>(int status, string text, string path)
    {
        var problem = Problem(text);
        if (problem is { Available: false })
        {
            throw new BdAccessRejectedException(
                problem.Reason switch
                {
                    "payment_required" => AccessRejectionReason.PaymentRequired,
                    "service_suspended" => AccessRejectionReason.ServiceSuspended,
                    _ => AccessRejectionReason.PlanRequired,
                },
                problem.UpgradeUrl,
                problem.Message ?? "Unavailable.");
        }

        if (status is < 200 or >= 300) throw new BdHttpException(status, path, problem?.Message, problem?.Error);

        try
        {
            // A 204, or a 200 with nothing in it.
            if (string.IsNullOrWhiteSpace(text)) text = typeof(T) == typeof(JsonElement) ? "null" : "{}";
            return JsonSerializer.Deserialize<T>(text, Json)
                ?? throw new JsonException("The answer was null.");
        }
        catch (JsonException error)
        {
            throw new BdDecodingException(path, error);
        }
    }

    private sealed record ProblemBody(bool? Available, string? Reason, string? UpgradeUrl, string? Message, string? Error);

    /// <summary>The fields of a refusal, each read on its own: one of the wrong
    /// type doesn't hide the others.</summary>
    private static ProblemBody? Problem(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string? Text(string name) =>
                root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
            bool? available = root.TryGetProperty("available", out var flag)
                ? flag.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
                : null;
            return new ProblemBody(available, Text("reason"), Text("upgradeUrl"), Text("message"), Text("error"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Nulls are left out: a missing <c>search</c> isn't an empty one.</summary>
    private static string QueryString(IReadOnlyDictionary<string, string?>? query)
    {
        var pairs = (query ?? new Dictionary<string, string?>())
            .Where(pair => pair.Value is not null)
            .Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value!)}")
            .ToList();
        return pairs.Count == 0 ? "" : "?" + string.Join("&", pairs);
    }

    private static JsonSerializerOptions MakeJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { KeepDefaults } },
        };
        options.MakeReadOnly();
        return options;
    }

    /// <summary>A null where a model promises a value leaves the model's
    /// default, so a screen never meets a null its types rule out.</summary>
    private static void KeepDefaults(JsonTypeInfo type)
    {
        foreach (var property in type.Properties)
        {
            if (property.Set is not { } set || property.IsSetNullable) continue;
            property.Set = (target, value) =>
            {
                if (value is not null) set(target, value);
            };
        }
    }

    /// <summary>Read part of an answer as <typeparamref name="T"/>.</summary>
    internal static T Read<T>(JsonElement json, string path)
    {
        try
        {
            return json.Deserialize<T>(Json) ?? throw new JsonException("The answer was null.");
        }
        catch (JsonException error)
        {
            throw new BdDecodingException(path, error);
        }
    }

    public void Dispose() => _http.Dispose();
}
