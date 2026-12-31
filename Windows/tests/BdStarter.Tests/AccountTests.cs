using BusinessDash;

namespace BdStarter.Tests;

public class AccountTests
{
    private const string Work =
        """
        {"unlinked":false,"jobs":[
         {"id":"j1","name":"Gutters","status":"in_progress","startDate":"2026-09-03"},
         {"id":"j2","name":"Roof","status":"done","statusCompletedAt":"2026-08-07T10:00:00.000Z"}]}
        """;
    private const string Plan =
        """{"subscription":{"plan":{"name":"Gold"},"hasAccess":true,"cancelledButActive":false,"expiresAt":"2026-12-01T00:00:00Z"},"offerings":[]}""";
    private const string Me =
        """{"user":{"id":"u1","email":"ada@example.com","firstName":"Ada","lastName":"Byron"},"organizationId":"org1"}""";

    private static Server Portal() => new Server()
        .On("GET auth/me", Me)
        .On("GET customer-portal/work", Work)
        .On("GET customer-portal/subscription", Plan)
        .On("POST customer-portal/subscription/cancel", """{"ok":true}""");

    private static async Task<(AppState App, AccountScreen Screen)> SignedIn(Server server, MemoryStore? store = null)
    {
        var app = Make.App(server, store);
        await app.Account.RestoreAsync();
        app.ShowTab(Tab.Account);
        var screen = Assert.IsType<AccountScreen>(app.Current);
        Assert.True(screen.ShowsSignIn);
        app.Account.Adopt(Make.Session());
        await Make.Until(() => !screen.LoadingJobs);
        return (app, screen);
    }

    [Fact]
    public async Task SigningInShowsThePlanAndTheJobs()
    {
        var server = Portal();
        var (_, screen) = await SignedIn(server);
        await Make.Until(() => screen.ShowsPlan);
        Assert.Equal((false, true, "Welcome back, Ada."), (screen.ShowsSignIn, screen.ShowsAccount, screen.Greeting));
        Assert.Equal("Signed in as Ada Lovelace", screen.SignedInAs);
        Assert.Equal(("Gold", "Active", "Cancel plan"), (screen.Plan!.Name, screen.Plan.Badge, screen.Plan.Action));
        Assert.Equal(["Gutters"], screen.CurrentJobs.Select(job => job.Job.Title));
        Assert.Equal(["Roof"], screen.PastJobs.Select(job => job.Job.Title));
        Assert.Equal("tok-1", server.To("GET customer-portal/work")[0].Header("X-BD-Session-Token"));
        // The portal answers for a verified domain only.
        Assert.Equal("https://example.com", server.To("GET customer-portal/work")[0].Header("Origin"));
    }

    [Fact]
    public async Task APlanIsCancelledAndTakenBack()
    {
        var server = Portal();
        var (_, screen) = await SignedIn(server);
        await Make.Until(() => screen.HasPlan);
        await screen.ChangePlanAsync();
        Assert.Equal(("Cancelled", "Keep my plan"), (screen.Plan!.Badge, screen.Plan.Action));
        await screen.ChangePlanAsync();
        Assert.Equal("Active", screen.Plan.Badge);
        Assert.Equal(
            ["""{"resume":false}""", """{"resume":true}"""],
            server.To("POST customer-portal/subscription/cancel").Select(sent => sent.Body));
        server.On("POST customer-portal/subscription/cancel", "{}", 500);
        await screen.ChangePlanAsync();
        Assert.Equal((AccountText.PlanFailed, "Active"), (screen.PlanProblem, screen.Plan.Badge));
    }

    [Theory]
    [InlineData("""{"unlinked":true,"jobs":[]}""", 200, AccountText.Unlinked)]
    [InlineData("""{"unlinked":false,"jobs":[]}""", 200, AccountText.NoJobs)]
    [InlineData("{}", 500, AccountText.JobsFailed)]
    public async Task WithoutJobsItSaysWhy(string body, int status, string words)
    {
        var server = Portal().On("GET customer-portal/work", body, status)
            .On("GET customer-portal/subscription", """{"subscription":null,"offerings":[]}""");
        var (_, screen) = await SignedIn(server);
        Assert.Equal((words, status == 500), (screen.JobsNote, screen.CanRetryJobs));
        await Make.Until(() => server.To("GET customer-portal/subscription").Count == 1);
        // No plan and none on sale: nothing to say, and never a link to buy one.
        Assert.False(screen.ShowsPlan);
    }

    [Fact]
    public async Task ARestoredSessionIsCheckedAndKeptWhileOffline()
    {
        var store = new MemoryStore();
        new SessionStore(store, new FlipBox()).Save("tok-1", "Ada Lovelace", "Ada", "u1");
        var server = Portal();
        var app = Make.App(server, store);
        await app.StartAsync();
        Assert.Equal((true, "Ada Byron"), (app.Account.SignedIn, app.Account.Name));
        Assert.Equal("tok-1", server.To("GET auth/me")[0].Header("x-bd-session"));

        var offline = Make.App(new Server { Offline = true }, store);
        await offline.StartAsync();
        Assert.Equal(("tok-1", "Ada Byron", "u1"), (offline.Account.Token, offline.Account.Name, offline.Account.UserId));

        var expired = Make.App(new Server().On("GET auth/me", "null"), store);
        await expired.StartAsync();
        Assert.False(expired.Account.SignedIn);
        Assert.DoesNotContain(store.Values.Keys, key => key.StartsWith("session."));
    }

    [Fact]
    public async Task SigningOutLeavesNothingOfTheCustomerOnScreen()
    {
        var store = new MemoryStore();
        var (app, screen) = await SignedIn(Portal(), store);
        await Make.Until(() => screen.HasPlan);
        await screen.SignOutAsync();
        Assert.Equal((true, 0, 0, null), (screen.ShowsSignIn, screen.CurrentJobs.Count, screen.PastJobs.Count, screen.Plan));
        Assert.Null(app.Account.Token);
        Assert.Equal(["visitor"], store.Values.Keys);
    }

    [Fact]
    public async Task DeletingAsksFirstThenSignsOut()
    {
        var server = Portal().On("POST auth/customer/delete-account", """{"deleted":true}""");
        var (app, screen) = await SignedIn(server);
        screen.AskToDeleteCommand.Execute(null);
        Assert.True(screen.ConfirmingDelete);
        screen.KeepCommand.Execute(null);
        Assert.Equal((false, true), (screen.ConfirmingDelete, app.Account.SignedIn));
        screen.AskToDeleteCommand.Execute(null);
        screen.DeleteCommand.Execute(null);
        await Make.Until(() => !app.Account.SignedIn);
        Assert.Equal("tok-1", Assert.Single(server.To("POST auth/customer/delete-account")).Header("x-bd-session"));
    }

    [Theory]
    [InlineData(500, true, "Your account couldn't be deleted just now. Please try again in a minute.")]
    [InlineData(401, false, "Your sign-in has expired. Sign in again, then delete your account.")]
    public async Task AFailedDeleteSaysWhatToDo(int status, bool stays, string words)
    {
        var (app, screen) = await SignedIn(Portal().On("POST auth/customer/delete-account", "{}", status));
        await app.Account.DeleteAccountAsync();
        Assert.Equal((stays, words), (app.Account.SignedIn, screen.DeleteProblem));
    }
}

public class TodoTests
{
    internal const string Records = "GET data-model/records";
    internal const string Form = "POST forms/todo-form";

    internal static string List(params (string Id, string Title, bool Done)[] todos) =>
        "{\"records\":[" + string.Join(',', todos.Select(todo =>
            $$$"""{"id":"{{{todo.Id}}}","fields":{"title":"{{{todo.Title}}}","done":{{{(todo.Done ? "true" : "false")}}}}}""")) + "],\"nextCursor\":null}";

    [Fact]
    public async Task ReadsAndAddsWithTheCustomersSession()
    {
        var todos = new List<(string, string, bool)> { ("t1", "Call Priya", true) };
        var server = new Server().On(Records, _ => (200, List([.. todos])))
            .On(Form, _ =>
            {
                todos.Add(("t2", "Milk", false));
                return (200, """{"success":true}""");
            });
        var app = Make.App(server);
        app.Account.Adopt(Make.Session());
        var screen = new TodosScreen(app);
        await screen.ShowAsync();
        Assert.Equal("Call Priya, done", Assert.Single(screen.Todos!).Spoken);
        screen.Draft = " Milk ";
        await screen.AddAsync();
        Assert.Equal(["Call Priya", "Milk"], screen.Todos!.Select(todo => todo.Title));
        Assert.Equal("", screen.Draft);
        Assert.Contains("\"data\":{\"title\":\"Milk\"}", server.To(Form)[0].Body);
        Assert.Equal("tok-1", server.To(Form)[0].Header("X-BD-Session-Token"));
        Assert.All(server.To(Records), sent => Assert.Equal("tok-1", sent.Header("X-BD-Session-Token")));
        Assert.Contains(TodosScreen.TodosObject, server.To(Records)[0].Query);
        screen.Close();
    }

    [Fact]
    public async Task ARefusedTodoKeepsWhatWasTyped()
    {
        var server = new Server().On(Records, List()).On(Form, """{"message":"The form isn't live."}""", 404);
        var app = Make.App(server);
        app.Account.Adopt(Make.Session());
        var screen = new TodosScreen(app);
        await screen.ShowAsync();
        Assert.True(screen.IsEmpty);
        screen.Draft = "Milk";
        await screen.AddAsync();
        Assert.Equal(("The form isn't live.", "Milk", true), (screen.Problem, screen.Draft, screen.CanAdd));
        screen.Close();
    }
}
