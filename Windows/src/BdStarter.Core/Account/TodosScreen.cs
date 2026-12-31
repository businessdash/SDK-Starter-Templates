using System.Text.Json;
using BusinessDash;
// [bd:devicestore]
using System.Net.NetworkInformation;
using BdStarter.DeviceStore;
// [/bd:devicestore]

namespace BdStarter;

/// <summary>One of the customer's todos.</summary>
public sealed record Todo(string Id, string Title, bool Done)
{
    // [bd:devicestore]
    /// <summary>Added on this computer; BusinessDash doesn't have it yet.</summary>
    public bool Queued { get; init; }

    /// <summary>Why BusinessDash refused it, when it did.</summary>
    public string? Refusal { get; init; }
    public bool Refused => Refusal is not null;
    public string? Waiting => Queued && Refusal is null ? "Waiting to send" : null;
    public string RetrySpoken => $"Send {Title} again";
    public string RemoveSpoken => $"Remove {Title}";

    // [/bd:devicestore]
    public string Spoken => Done ? $"{Title}, done" : Title;
}

/// <summary>
/// The signed-in customer's todos: the <c>todos</c> table in your custom database
/// (bd.data-model.config.ts). Row-level security gives each customer only the todos they
/// added, so every read and submission carries their session.
/// </summary>
public sealed class TodosScreen : Screen
{
    /// <summary>The table's universalIdentifier (<c>TODOS_OBJECT_ID</c> in bd.data-model.config.ts).
    /// It's made from the table's name, so it's the same in every workspace.</summary>
    public const string TodosObject = "9c850fdb-31c5-52a7-a796-b23ffc242b1f";

    /// <summary>The table's generated create form. Set it Live in the dashboard.</summary>
    public const string TodoForm = "todo-form";

    private string _draft = "";

    public TodosScreen(AppState app) : base(app)
    {
        AddCommand = new Command(AddAsync);
        RefreshCommand = new Command(RefreshAsync);
        Page = new PageItems(this);
        // [bd:devicestore]
        RetryCommand = new Command(todo => SendAgainAsync((Todo)todo!));
        DiscardCommand = new Command(todo => DiscardAsync((Todo)todo!));
        _ui = SynchronizationContext.Current;
        NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
        // [/bd:devicestore]
    }

    public override string Title => "My todos";
    public Command AddCommand { get; }
    public Command RefreshCommand { get; }
    public PageItems Page { get; }
    public IReadOnlyList<Todo>? Todos
    {
        get;
        private set
        {
            field = value;
            Page.Show(value ?? []);
        }
    }

    public bool Loading => Todos is null && Problem is null;
    public bool IsEmpty => Todos is { Count: 0 };
    public string? Problem { get; private set; }
    public bool Adding { get; private set; }
    public string Draft { get => _draft; set { if (Set(ref _draft, value)) Changed(); } }
    public bool CanAdd => !Adding && Draft.Trim().Length > 0;

    public override Task ShowAsync() => RefreshAsync();

    /// <summary>Sends anything waiting, then reads the list.</summary>
    public async Task RefreshAsync()
    {
        // [bd:devicestore]
        await SendQueuedAsync();
        // [/bd:devicestore]
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (App.Client is not { } client || App.Account.Token is not { } token) return;
        try
        {
            var records = await client.DataModel().AllRecordsAsync(TodosObject, sessionToken: token, cancel: Closed);
            if (App.Account.Token != token) return;
            // [bd:devicestore]
            if (App.DeviceStore is { } kept && App.Account.UserId is { } reader)
            {
                await Task.Run(() => kept.ReplaceRecords(records, TodosObject, reader));
            }

            ShowingSavedCopy = false;
            // [/bd:devicestore]
            Todos = await ReadAsync(records);
            Problem = null;
        }
        catch (BdException error)
        {
            Problem = Words.Problem(error, "Your todos couldn't be loaded. Try again.");
            // [bd:devicestore]
            if (App.DeviceStore is { } store && App.Account.UserId is { } owner && OfflineStore.IsUnreachable(error))
            {
                ShowingSavedCopy = true;
                Todos = await ReadAsync(await Task.Run(() => store.Records(TodosObject, owner)));
                Problem = null;
            }
            // [/bd:devicestore]
        }

        Changed();
    }

    public async Task AddAsync()
    {
        if (App.Client is not { } client || App.Account.Token is not { } token || !CanAdd) return;
        var data = new Dictionary<string, string> { ["title"] = Draft.Trim() };
        Problem = null;
        // [bd:devicestore]
        // Saved on this computer first, so a dropped connection can't lose it, then sent
        // with its queue id as the Idempotency-Key.
        if (App.Account.UserId is { } owner && App.DeviceStore is { } store
            && await Task.Run(() => store.Enqueue(TodoForm, data, owner)) is not null)
        {
            Draft = "";
            await RefreshAsync();
            return;
        }

        // [/bd:devicestore]
        Adding = true;
        Changed();
        var error = await Try(() => client.SubmitFormAsync(TodoForm, data, sessionToken: token, cancel: Closed));
        Adding = false;
        if (error is null)
        {
            Draft = "";
            await LoadAsync();
        }
        else
        {
            Problem = Words.Problem(error, "That todo couldn't be added. Try again.");
            Changed();
        }
    }

    private async Task<List<Todo>> ReadAsync(IReadOnlyList<JsonElement> records)
    {
        var todos = records
            .Where(record => record.Text("id") is not null)
            .Select(record => new Todo(
                record.Text("id")!,
                record.Text("fields", "title") ?? "Untitled",
                record.At("fields", "done") is { ValueKind: JsonValueKind.True }))
            .ToList();
        // [bd:devicestore]
        // Then what was added on this computer and isn't there yet.
        if (App.DeviceStore is { } store && App.Account.UserId is { } owner)
        {
            var queued = await Task.Run(() => store.Queued(owner, TodoForm));
            todos.AddRange(queued.Select(item =>
                new Todo(item.Id, item.Data.GetValueOrDefault("title", "Untitled"), Done: false)
                {
                    Queued = true,
                    Refusal = item.Refusal,
                }));
        }

        // [/bd:devicestore]
        await Task.CompletedTask;
        return todos;
    }
    // [bd:devicestore]

    private readonly SynchronizationContext? _ui;

    /// <summary>The list on screen is the copy saved here: BusinessDash couldn't be reached.</summary>
    public bool ShowingSavedCopy { get; private set; }
    public Command RetryCommand { get; }
    public Command DiscardCommand { get; }

    private async Task SendQueuedAsync()
    {
        if (App.Client is not { } client || App.Account is not { Token: { } token, UserId: { } owner }) return;
        if (App.DeviceStore is not { } store) return;
        // Not tied to the screen: one that's on its way finishes when the screen closes.
        await Task.Run(() => store.SendAsync(owner, (form, data, key) =>
            client.SubmitFormAsync(form, data, sessionToken: token, idempotencyKey: key)));
    }

    /// <summary>Drops a todo that was never sent.</summary>
    public async Task DiscardAsync(Todo todo)
    {
        if (App.Account.UserId is { } owner && App.DeviceStore is { } store) await Task.Run(() => store.Remove(todo.Id, owner));
        await LoadAsync();
    }

    /// <summary>Sends a refused todo again, after the form was fixed, say.</summary>
    public async Task SendAgainAsync(Todo todo)
    {
        if (App.Account.UserId is { } owner && App.DeviceStore is { } store) await Task.Run(() => store.Retry(todo.Id, owner));
        await RefreshAsync();
    }

    /// <summary>Back online: send what's waiting. Windows says so on a thread of its own.</summary>
    private void NetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) _ui?.Post(_ => RefreshCommand.Execute(null), null);
    }

    public override void Close()
    {
        base.Close();
        NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
    }
    // [/bd:devicestore]
}
