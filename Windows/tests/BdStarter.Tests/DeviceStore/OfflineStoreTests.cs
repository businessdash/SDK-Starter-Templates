// [bd-file:devicestore]
using BdStarter.DeviceStore;
using BusinessDash;

namespace BdStarter.Tests.DeviceStore;

public class OfflineStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("bd-offline-").FullName;
    private readonly OfflineStore _store;

    public OfflineStoreTests() => _store = new OfflineStore(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Dictionary<string, string> Title(string title) => new() { ["title"] = title };

    private static BdHttpException Http(int status, string? message = null) => new(status, "forms/todo-form", message);

    [Fact]
    public void KeepsEachCustomersCopyApartAndInOrder()
    {
        _store.ReplaceRecords([Make.Json("""{"id":"2"}"""), Make.Json("""{"id":"1"}""")], "todos", "ada");
        _store.ReplaceRecords([Make.Json("""{"id":"9"}""")], "todos", "grace");
        // Another launch.
        var again = new OfflineStore(_folder);
        Assert.Equal(["2", "1"], again.Records("todos", "ada").Select(record => record.Text("id")));
        Assert.Equal(["9"], again.Records("todos", "grace").Select(record => record.Text("id")));
        Assert.Empty(again.Records("notes", "ada"));
        again.ReplaceRecords([], "todos", "ada");
        Assert.Empty(again.Records("todos", "ada"));
    }

    [Fact]
    public async Task SendsOldestFirstWithEachQueueIdAsItsKey()
    {
        var items = new[] { "one", "two" }.Select(title => _store.Enqueue("todo-form", Title(title), "ada")!).ToList();
        var sent = new List<(string Title, string Key)>();
        var result = await new OfflineStore(_folder).SendAsync("ada", (_, data, key) =>
        {
            sent.Add((data["title"], key));
            return Task.CompletedTask;
        });
        Assert.Equal(new SendResult(Sent: 2), result);
        Assert.Equal([("one", items[0].Id), ("two", items[1].Id)], sent);
        Assert.Empty(_store.Queued("ada"));
    }

    [Fact]
    public async Task StopsAtTheFirstThatCantReachBusinessDash()
    {
        _store.Enqueue("todo-form", Title("one"), "ada");
        _store.Enqueue("todo-form", Title("two"), "ada");
        var tries = 0;
        var result = await _store.SendAsync("ada", (_, _, _) =>
        {
            tries++;
            throw new BdTransportException(new HttpRequestException("offline"));
        });
        Assert.Equal((new SendResult(Waiting: true), 1, 2), (result, tries, _store.UnsentCount("ada")));
    }

    [Fact]
    public async Task KeepsARefusalAndSendsItAgainOnlyWhenAsked()
    {
        var item = _store.Enqueue("todo-form", Title("one"), "ada")!;
        var result = await _store.SendAsync("ada", (_, _, _) => throw Http(422, "Title is too long."));
        Assert.Equal(new SendResult(Refused: 1), result);
        Assert.Equal("Title is too long.", Assert.Single(_store.Queued("ada")).Refusal);
        Assert.Equal(0, _store.UnsentCount("ada"));
        Assert.Equal(new SendResult(), await _store.SendAsync("ada", (_, _, _) => Task.CompletedTask));
        _store.Retry(item.Id, "ada");
        Assert.Equal(new SendResult(Sent: 1), await _store.SendAsync("ada", (_, _, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task ForgetsOneCustomerEvenWhileSending()
    {
        _store.Enqueue("todo-form", Title("one"), "ada");
        _store.Enqueue("todo-form", Title("two"), "ada");
        _store.Enqueue("todo-form", Title("kept"), "grace");
        var result = await _store.SendAsync("ada", (_, _, _) =>
        {
            _store.Forget("ada");
            return Task.CompletedTask;
        });
        Assert.Equal(1, result.Sent);
        Assert.Empty(_store.Queued("ada"));
        Assert.Single(_store.Queued("grace"));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void KnowsOfflineFromARefusal()
    {
        var offline = new BdTransportException(new HttpRequestException("offline"));
        Assert.True(OfflineStore.IsUnreachable(offline));
        Assert.False(OfflineStore.IsUnreachable(Http(500)));
        Assert.All(new[] { 408, 429, 500, 503 }, status => Assert.True(OfflineStore.IsWorthRetrying(Http(status))));
        Assert.All(new[] { 400, 401, 404, 422 }, status => Assert.False(OfflineStore.IsWorthRetrying(Http(status))));
        Assert.True(OfflineStore.IsWorthRetrying(offline));
    }

    private (AppState App, Server Server, TodosScreen Screen) Todos()
    {
        var server = new Server().On(TodoTests.Records, TodoTests.List(("t1", "Call Priya", false)));
        var app = new AppState(Make.Settings, new MemoryStore(), new FlipBox(), server) { DeviceStore = _store };
        app.Account.Adopt(Make.Session());
        return (app, server, new TodosScreen(app));
    }

    [Fact]
    public async Task ATodoAddedOfflineShowsAndGoesOutLaterWithTheSameKey()
    {
        var (_, server, screen) = Todos();
        await screen.ShowAsync();
        server.Offline = true;
        screen.Draft = "Milk";
        await screen.AddAsync();
        Assert.Equal((true, "", null), (screen.ShowingSavedCopy, screen.Draft, screen.Problem));
        Assert.Equal([null, "Waiting to send"], screen.Todos!.Select(todo => todo.Waiting));
        var id = _store.Queued("u1")[0].Id;

        server.Offline = false;
        server.On(TodoTests.Form, """{"success":true}""")
            .On(TodoTests.Records, TodoTests.List(("t1", "Call Priya", false), ("t2", "Milk", false)));
        await screen.RefreshAsync();
        var sent = Assert.Single(server.To(TodoTests.Form));
        Assert.Equal((id, "tok-1"), (sent.Header("Idempotency-Key"), sent.Header("X-BD-Session-Token")));
        Assert.Equal((false, 2, 0), (screen.ShowingSavedCopy, screen.Todos!.Count, _store.Queued("u1").Count));
        screen.Close();
    }

    [Fact]
    public async Task ARefusedTodoCanBeSentAgainOrDropped()
    {
        var (_, server, screen) = Todos();
        server.On(TodoTests.Form, """{"message":"Too long."}""", 422);
        screen.Draft = "Milk";
        await screen.AddAsync();
        var refused = screen.Todos!.Single(todo => todo.Refused);
        Assert.Equal(("Milk", "Too long.", null), (refused.Title, refused.Refusal, refused.Waiting));
        await screen.SendAgainAsync(refused);
        Assert.Equal(2, server.To(TodoTests.Form).Count);
        await screen.DiscardAsync(refused);
        Assert.Equal(["Call Priya"], screen.Todos!.Select(todo => todo.Title));
        screen.Close();
    }

    [Fact]
    public async Task SigningOutAsksWhenSomethingIsntSentThenForgets()
    {
        var (app, server, screen) = Todos();
        server.Offline = true;
        screen.Draft = "Milk";
        await screen.AddAsync();
        var account = new AccountScreen(app);
        await account.SignOutAsync();
        Assert.Equal((true, true), (account.ConfirmingSignOut, app.Account.SignedIn));
        account.StayCommand.Execute(null);
        Assert.False(account.ConfirmingSignOut);
        await account.SignOutAsync();
        account.DiscardCommand.Execute(null);
        Assert.False(app.Account.SignedIn);
        Assert.Empty(Directory.GetFiles(_folder));
        screen.Close();
    }

    [Fact]
    public async Task DeletingTheAccountOrSigningInAsSomeoneElseForgets()
    {
        var (app, server, screen) = Todos();
        await screen.ShowAsync();
        Assert.Single(Directory.GetFiles(_folder));
        app.Account.Adopt(Make.Session("tok-2", "u2"));
        Assert.Empty(Directory.GetFiles(_folder));
        await screen.ShowAsync();
        server.On("POST auth/customer/delete-account", """{"deleted":true}""");
        await app.Account.DeleteAccountAsync();
        Assert.Empty(Directory.GetFiles(_folder));
        screen.Close();
    }
}
