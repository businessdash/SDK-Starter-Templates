namespace BdStarter.Tests;

public class AppStateTests
{
    [Fact]
    public async Task WithoutSettingsEveryScreenSaysSoAndNothingIsSent()
    {
        var server = new Server();
        var app = new AppState(new AppSettings(), new MemoryStore(), new FlipBox(), server) { Development = true };
        await app.StartAsync();
        Assert.Contains("bd.env.example", app.SetupNotice);
        Assert.Null(app.SignInBackend());
        Assert.False(app.Account.Checking);
        foreach (var tab in Enum.GetValues<Tab>())
        {
            app.ShowTab(tab);
            Assert.Equal(tab, app.Tab);
            Assert.Equal([tab], app.Sections.Where(section => section.Selected).Select(section => section.Tab));
        }

        Assert.Equal(Words.NotConnected, Assert.IsType<AccountScreen>(app.Current).Notice);
        app.ShowTab(Tab.Form);
        Assert.Contains("BD_FORM", Assert.IsType<FormScreen>(app.Current).SampleNote);
        app.ShowTab(Tab.Quiz);
        Assert.True(Assert.IsType<QuizScreen>(app.Current).IsSample);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public void ACustomersBuildNeverTalksAboutSetup()
    {
        var app = Make.App(new Server(), settings: new AppSettings());
        Assert.Equal((null, null, null), (app.SetupNotice, new FormScreen(app).SampleNote, new QuizScreen(app).SampleNote));
    }

    [Fact]
    public void ScreensStackAndASectionKeepsItsPlace()
    {
        var app = Make.App(new Server());
        var shop = app.Current;
        app.Open(new WishlistScreen(app));
        app.Open(new CompareScreen(app));
        Assert.Equal((2, true), (app.Stack.Count, app.CanGoBack));
        Assert.True(app.Back());
        Assert.IsType<WishlistScreen>(app.Current);
        app.ShowTab(Tab.Blog);
        Assert.Equal((0, false), (app.Stack.Count, app.Back()));
        app.ShowTab(Tab.Shop);
        Assert.Same(shop, app.Current);
        // The section you're in closes what's over it.
        app.Open(new WishlistScreen(app));
        app.ShowTab(Tab.Shop);
        Assert.Same(shop, app.Current);
    }

    [Fact]
    public void TheCartsVisitorIsKept()
    {
        var store = new MemoryStore();
        Assert.Equal(Make.App(new Server(), store).VisitorToken, Make.App(new Server(), store).VisitorToken);
    }
}

public class ChatTests
{
    [Fact]
    public async Task TheChatStartsOnceShowsMessagesAndStopsOffScreen()
    {
        var server = new Server()
            .On("POST chatbot/persisted-session", """{"sessionId":"s1"}""")
            .On("GET chatbot/messages", """{"messages":[{"id":"1","role":"bot","content":"Hi","createdAt":"t1"},{"id":"2","role":"visitor","content":"Hello","createdAt":"t2"}]}""")
            .On("POST chatbot/chat", """{"ok":true}""");
        var app = Make.App(server);
        app.ShowTab(Tab.Chat);
        var chat = Assert.IsType<ChatScreen>(app.Current);
        await Make.Until(() => chat.Messages.Count == 2);
        Assert.Equal(["Assistant: Hi", "You: Hello"], chat.Messages.Select(message => message.Spoken));
        chat.Draft = " Are you open? ";
        await chat.SendAsync();
        Assert.Equal(("", null), (chat.Draft, chat.Problem));
        Assert.Contains("Are you open?", server.To("POST chatbot/chat")[0].Body);
        // Away and back: the same conversation, nothing twice.
        app.ShowTab(Tab.Shop);
        app.ShowTab(Tab.Chat);
        await Make.Until(() => server.To("GET chatbot/messages").Count == 2);
        await Task.Delay(50);
        Assert.Equal(2, chat.Messages.Count);
        Assert.Single(server.To("POST chatbot/persisted-session"));
        Assert.Contains(app.VisitorToken, server.To("GET chatbot/messages")[0].Query);
        app.ShowTab(Tab.Shop);
    }

    [Fact]
    public async Task AMessageThatDoesntSendStaysInTheBox()
    {
        var server = new Server().On("GET chatbot/messages", """{"messages":[]}""");
        var app = Make.App(server);
        app.ShowTab(Tab.Chat);
        var chat = Assert.IsType<ChatScreen>(app.Current);
        await Make.Until(() => chat.Notice is not null);
        server.On("POST chatbot/persisted-session", """{"sessionId":"s1"}""").On("POST chatbot/chat", "{}", 500);
        chat.RetryCommand.Execute(null);
        await Make.Until(() => chat.Ready);
        Assert.Null(chat.Notice);
        chat.Draft = "Hi";
        await chat.SendAsync();
        Assert.Equal(("Hi", "Couldn't send your message. Try again."), (chat.Draft, chat.Problem));
        app.ShowTab(Tab.Shop);
    }
}
