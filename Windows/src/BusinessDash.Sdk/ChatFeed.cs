using System.Runtime.CompilerServices;

namespace BusinessDash;

/// <summary>
/// Front Desk chat as a stream of message batches. The chat API is polled:
/// there is no push channel. Cancel the token when the screen closes and the
/// polling stops with it.
/// </summary>
/// <remarks>
/// Each poll asks only for what's new (<c>since</c>), and messages already given
/// out are skipped by id, because without a cursor or a time the server sends the
/// same ones again. A failed poll waits longer and tries again rather than ending
/// the chat.
/// </remarks>
public sealed class ChatFeed(
    BdClient client,
    string sessionId,
    string visitorToken,
    TimeSpan? pollInterval = null,
    TimeSpan? backoff = null)
{
    private readonly TimeSpan _pollInterval = pollInterval ?? TimeSpan.FromSeconds(4);
    private readonly TimeSpan _backoff = backoff ?? TimeSpan.FromSeconds(15);

    public string SessionId { get; } = sessionId;
    public string VisitorToken { get; } = visitorToken;

    public async IAsyncEnumerable<IReadOnlyList<ChatMessage>> MessagesAsync(
        [EnumeratorCancellation] CancellationToken cancel = default)
    {
        string? since = null;
        var seen = new HashSet<string>();
        while (true)
        {
            IReadOnlyList<ChatMessage>? batch = null;
            try
            {
                var answer = await client.GetAsync<ChatMessagesResponse>(
                    "chatbot/messages",
                    new Dictionary<string, string?>
                    {
                        ["sessionId"] = SessionId,
                        ["visitorToken"] = VisitorToken,
                        ["since"] = since,
                    },
                    cancel: cancel);
                since = answer.Cursor ?? answer.Messages.LastOrDefault()?.CreatedAt ?? since;
                batch = answer.Messages.Where(message => seen.Add(message.Id)).ToList();
            }
            catch (BdException)
            {
                // Tried again below.
            }

            if (batch is { Count: > 0 }) yield return batch;
            await Task.Delay(batch is null ? _backoff : _pollInterval, cancel);
        }
    }

    /// <summary>Post a message. The next poll brings it back, so nothing is added locally.</summary>
    public async Task SendAsync(string text, CancellationToken cancel = default) =>
        await client.PostAsync<ChatSendResult>(
            "chatbot/chat",
            new ChatSendInput { SessionId = SessionId, VisitorToken = VisitorToken, Content = text },
            cancel: cancel).ConfigureAwait(false);
}

public static class ChatExtensions
{
    public static ChatFeed Chat(this BdClient client, string sessionId, string visitorToken) =>
        new(client, sessionId, visitorToken);

    /// <summary>Start (or resume) a Front Desk conversation and hand back its feed.</summary>
    public static async Task<ChatFeed> StartChatAsync(
        this BdClient client, string visitorToken, CancellationToken cancel = default)
    {
        var session = await client.PostAsync<ChatSessionResponse>(
            "chatbot/persisted-session", new ChatSessionInput(visitorToken), cancel: cancel).ConfigureAwait(false);
        return new ChatFeed(client, session.SessionId, visitorToken);
    }
}
