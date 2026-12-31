using System.Collections.ObjectModel;
using BusinessDash;

namespace BdStarter;

/// <summary>A message in the chat.</summary>
public sealed class ChatBubble(ChatMessage message)
{
    public string Text { get; } = message.Content;
    public bool Mine { get; } = message.Role == "visitor";
    public string From { get; } = message.Role switch
    {
        "visitor" => "You",
        "bot" or "assistant" => "Assistant",
        _ => "Team",
    };
    public string Spoken => $"{From}: {Text}";
}

/// <summary>
/// Front desk chat. The chat API has no live connection, so this asks for new messages
/// every few seconds while the chat is on screen, and stops when it isn't.
/// </summary>
public sealed class ChatScreen : Screen
{
    private CancellationTokenSource? _watch;
    private ChatFeed? _feed;
    private readonly HashSet<string> _seen = [];
    private string _draft = "";

    public ChatScreen(AppState app) : base(app)
    {
        SendCommand = new Command(SendAsync);
        RetryCommand = new Command(ShowAsync);
    }

    public override string Title => "Front desk";
    public Command SendCommand { get; }
    public Command RetryCommand { get; }
    public ObservableCollection<ChatBubble> Messages { get; } = [];
    public string Draft { get => _draft; set { if (Set(ref _draft, value)) Changed(); } }
    public bool Sending { get; private set; }
    public bool CanSend => !Sending && _feed is not null && Draft.Trim().Length > 0;
    public string? Problem { get; private set; }
    public string? Notice { get; private set; }
    public bool CanRetry => App.Client is not null && Notice is not null;
    public bool Ready => _feed is not null;

    public override async Task ShowAsync()
    {
        if (App.Client is not { } client)
        {
            Notice = Words.NotConnected;
            Changed();
            return;
        }

        if (_watch is not null) return;
        using var watch = CancellationTokenSource.CreateLinkedTokenSource(Closed);
        _watch = watch;
        try
        {
            if (_feed is null)
            {
                // Started once: a second start would be a second conversation.
                var error = await Try(async () => _feed = await client.StartChatAsync(App.VisitorToken, watch.Token));
                Notice = error is null ? null : Words.LoadProblem(error, "chat");
                Changed();
                if (_feed is null) return;
            }

            await foreach (var batch in _feed.MessagesAsync(watch.Token))
            {
                // Coming back to the chat reads it from the start again.
                foreach (var message in batch.Where(message => _seen.Add(message.Id))) Messages.Add(new ChatBubble(message));
            }
        }
        catch (OperationCanceledException)
        {
            // Off screen.
        }
        finally
        {
            if (_watch == watch) _watch = null;
        }
    }

    public override void Hide()
    {
        _watch?.Cancel();
        _watch = null;
    }

    /// <summary>The message shows when the next look brings it back.</summary>
    public async Task SendAsync()
    {
        if (_feed is not { } feed || !CanSend) return;
        var text = Draft.Trim();
        Sending = true;
        Problem = null;
        Changed();
        var error = await Try(() => feed.SendAsync(text, Closed));
        if (error is null) Draft = "";
        else Problem = Words.Problem(error, "Couldn't send your message. Try again.");
        Sending = false;
        Changed();
    }
}
