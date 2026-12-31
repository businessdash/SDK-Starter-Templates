using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BusinessDash.Sdk.Tests;

/// <summary>A request as it went out.</summary>
public sealed record SentRequest(
    HttpMethod Method, string Path, IReadOnlyDictionary<string, string> Query, HttpRequestMessage Message, string Body)
{
    public string? Header(string name) =>
        Message.Headers.TryGetValues(name, out var values) ? values.Single() : null;
}

/// <summary>Answers every request with the same body and keeps the requests. The
/// real encoding, decoding and error handling run; only the network is missing.</summary>
public sealed class Stub : HttpMessageHandler
{
    private readonly string _body;
    private readonly HttpStatusCode _status;

    public Stub(string body = """{"ok":true}""", HttpStatusCode status = HttpStatusCode.OK, string? origin = null)
    {
        (_body, _status) = (body, status);
        Client = new BdClient("https://businessdash.us/", "pk_test", "site-123", this, origin);
    }

    public BdClient Client { get; }

    public List<SentRequest> Requests { get; } = [];

    public SentRequest Request => Requests.Single();

    public static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    /// <summary>The body sent is this JSON, whatever the order of its keys.</summary>
    public void AssertSent(string json) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(Request.Body)), Request.Body);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        const string prefix = "/api/package/v1/";
        var path = request.RequestUri!.AbsolutePath;
        Assert.StartsWith(prefix, path);
        var query = request.RequestUri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
        Requests.Add(new SentRequest(request.Method, path[prefix.Length..], query, request, body));
        return new HttpResponseMessage(_status) { Content = new StringContent(_body, Encoding.UTF8, "application/json") };
    }
}
