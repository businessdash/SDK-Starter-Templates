using System.Net;
using System.Text;
using System.Text.Json;

namespace BusinessDash.Tests.SignIn;

/// <summary>Stands in for BusinessDash's sign-in routes: a reply per path, and what was sent.</summary>
internal sealed class SignInServer : HttpMessageHandler
{
    public const string Session =
        """
        {"user":{"id":"u1","email":"ada@example.com","firstName":"Ada","lastName":"Lovelace"},
         "organizationId":"org1","role":null,"sessionToken":"tok-1","expiresAt":"2027-01-01T00:00:00Z"}
        """;

    private readonly Dictionary<string, (int Status, string Body)> _replies = [];

    public List<(string Path, JsonElement Body, HttpRequestMessage Request)> Sent { get; } = [];
    public bool Offline { get; set; }

    public SignInServer On(string path, string body, int status = 200)
    {
        _replies[path] = (status, body);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        if (Offline) throw new HttpRequestException("No network.");
        var path = request.RequestUri!.AbsolutePath.Split("/auth/customer/")[1];
        var text = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancel);
        Sent.Add((path, JsonDocument.Parse(text).RootElement, request));
        var (status, body) = _replies.GetValueOrDefault(path, (404, "{}"));
        return new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }
}
