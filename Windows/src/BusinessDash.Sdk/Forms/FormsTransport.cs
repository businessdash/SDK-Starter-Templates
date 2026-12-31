using System.Text.Json;

namespace BusinessDash.Forms;

/// <summary>An answer from BD: its status, and its body when that was JSON.</summary>
internal readonly record struct FormsReply(int Status, BdJson? Body)
{
    internal bool Ok => Status is >= 200 and < 300;

    /// <summary>The body as a type, or the server's own words as an exception.</summary>
    internal T Read<T>()
    {
        var body = Required();
        try
        {
            return FormsJson.Read<T>(body);
        }
        catch (JsonException error)
        {
            throw Unreadable(error);
        }
    }

    internal BdJson Required()
    {
        if (!Ok) throw new BdFormsException(Status, Body?["message"]?.StringValue is { Length: > 0 } text ? text : $"BD returned {Status}.");
        return Body ?? throw Unreadable();
    }

    private BdFormsException Unreadable(Exception? inner = null) => new(Status, "BD sent an answer this app couldn't read.", inner);
}

/// <summary>The forms and quiz requests, over the app's own <see cref="BdClient"/>.</summary>
internal sealed class FormsTransport(BdClient client, string? sessionToken)
{
    /// <summary>The signed-in customer's, or null. It can change while a form is open.</summary>
    internal string? SessionToken { get; set; } = sessionToken;

    /// <summary>Whatever BD answered. Throws only when there was no answer at all.</summary>
    internal async Task<FormsReply> SendAsync(
        HttpMethod method,
        string path,
        BdJson? body = null,
        IReadOnlyDictionary<string, string?>? query = null,
        CancellationToken cancel = default)
    {
        var headers = string.IsNullOrEmpty(SessionToken)
            ? null
            : new Dictionary<string, string> { ["X-BD-Session-Token"] = SessionToken };
        var (status, text) = await client
            .SendRawAsync(method, path, body?.ToJsonString(), query, headers, cancel)
            .ConfigureAwait(false);
        var json = BdJson.TryParse(text);
        // A lapsed plan can answer 200 with `available: false`. It's still a refusal.
        return new FormsReply(status is >= 200 and < 300 && json?["available"] == BdJson.False ? 402 : status, json);
    }
}
