using System.Net;
using System.Text;
using System.Text.Json;
using BusinessDash.SignIn;

namespace BdStarter.Tests;

internal sealed record Sent(string Method, string Path, string Query, string Body, HttpRequestMessage Message)
{
    public string? Header(string name) =>
        Message.Headers.TryGetValues(name, out var values) ? values.Single() : null;
}

/// <summary>Stands in for BusinessDash: a reply per route, and what was sent. The real
/// client runs; only the network is missing.</summary>
internal sealed class Server : HttpMessageHandler
{
    private readonly Dictionary<string, Func<Sent, (int Status, string Body)>> _replies = [];

    public List<Sent> Requests { get; } = [];
    public bool Offline { get; set; }

    /// <param name="route">Such as <c>"POST cart/items"</c>. Without a reply a route is a 404.</param>
    public Server On(string route, string body, int status = 200) => On(route, _ => (status, body));

    public Server On(string route, Func<Sent, (int Status, string Body)> reply)
    {
        _replies[route] = reply;
        return this;
    }

    public IReadOnlyList<Sent> To(string route)
    {
        lock (Requests) return Requests.Where(sent => $"{sent.Method} {sent.Path}" == route).ToList();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        // Answers as a network does: later, not at once.
        await Task.Yield();
        cancel.ThrowIfCancellationRequested();
        if (Offline) throw new HttpRequestException("No network.");
        var path = request.RequestUri!.AbsolutePath["/api/package/v1/".Length..].Replace("sites/site-1/", "");
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
        var sent = new Sent(request.Method.Method, path, Uri.UnescapeDataString(request.RequestUri.Query), body, request);
        lock (Requests) Requests.Add(sent);
        var (status, reply) = _replies.TryGetValue($"{sent.Method} {path}", out var answer)
            ? answer(sent)
            : (404, """{"error":"No reply set for this route."}""");
        return new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(reply, Encoding.UTF8, "application/json"),
        };
    }
}

internal sealed class MemoryStore : ILocalStore
{
    public Dictionary<string, string> Values { get; } = [];

    public string? Get(string key) => Values.GetValueOrDefault(key);

    public void Set(string key, string? value)
    {
        if (value is null) Values.Remove(key);
        else Values[key] = value;
    }
}

/// <summary>Not encryption: it only shows whether the app used the box.</summary>
internal sealed class FlipBox : ISecretBox
{
    public byte[] Protect(byte[] plain) => [1, .. plain.Select(each => (byte)~each)];
    public byte[]? Unprotect(byte[] sealedBytes) =>
        sealedBytes is [1, ..] ? sealedBytes.Skip(1).Select(each => (byte)~each).ToArray() : null;
}

internal static class Make
{
    public static readonly AppSettings Settings = new()
    {
        PublishableKey = "pk_test", SiteId = "site-1", Origin = "https://example.com",
    };

    public static AppState App(
        Server server, MemoryStore? store = null, AppSettings? settings = null, List<string>? opened = null) =>
        new(settings ?? Settings, store ?? new MemoryStore(), new FlipBox(), server, link =>
        {
            opened?.Add(link);
            return true;
        });

    public static BdSignInSession Session(string token = "tok-1", string user = "u1") => new(
        user, $"{user}@example.com", "Ada", "Lovelace", "org1", null, token, "2027-01-01T00:00:00Z");

    public static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    /// <summary>Waits for something that happens in the background.</summary>
    public static async Task Until(Func<bool> done)
    {
        for (var tries = 0; !done(); tries++)
        {
            Assert.True(tries < 400, "It never happened.");
            await Task.Delay(10);
        }
    }
}
