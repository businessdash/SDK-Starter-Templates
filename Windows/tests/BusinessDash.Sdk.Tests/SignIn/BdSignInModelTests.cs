using BusinessDash.SignIn;
using Xunit;

namespace BusinessDash.Tests.SignIn;

public class BdSignInModelTests
{
    private readonly SignInServer _server = new();
    private readonly List<BdSignInSession> _sessions = [];

    private BdSignInModel Model(
        IReadOnlyCollection<BdOAuthProvider>? providers = null, Action<string>? browser = null, string brand = "")
    {
        var backend = BdServerSignInBackend.BusinessDash("pk_test", "https://bd.test", handler: _server);
        var model = new BdSignInModel(backend, brand, "Sign in to see your jobs.", providers, openBrowser: browser);
        model.SignedIn += (_, session) => _sessions.Add(session);
        return model;
    }

    private static BdSignInModel Fill(BdSignInModel model, string password = "correct horse")
    {
        model.Type(BdSignInBox.Email, " ada@example.com ");
        model.Type(BdSignInBox.Password, password);
        return model;
    }

    [Fact]
    public async Task Signs_in()
    {
        _server.On("sign-in", SignInServer.Session);
        var model = Fill(Model());
        await model.SubmitAsync();
        Assert.Equal("u1", Assert.Single(_sessions).UserId);
        Assert.Equal("ada@example.com", _server.Sent[0].Body.GetProperty("email").GetString());
        // The password doesn't stay behind.
        Assert.Equal("", model.Value(BdSignInBox.Password));
        Assert.False(model.Busy);
    }

    [Fact]
    public async Task Empty_boxes_are_pointed_at_and_nothing_is_sent()
    {
        var model = Model();
        BdSignInBox? focused = null;
        model.FocusRequested += (_, box) => focused = box;
        await model.SubmitAsync();
        Assert.Equal("Enter your email.", model.Error(BdSignInBox.Email));
        Assert.Equal("Enter your password.", model.Error(BdSignInBox.Password));
        Assert.Equal(BdSignInBox.Email, focused);
        Assert.Empty(_server.Sent);
    }

    [Fact]
    public void A_box_is_checked_when_left_only_once_typed_in()
    {
        var model = Model();
        model.Leave(BdSignInBox.Email);
        Assert.Null(model.Error(BdSignInBox.Email));
        model.Type(BdSignInBox.Email, "ada");
        Assert.Null(model.Error(BdSignInBox.Email));
        model.Leave(BdSignInBox.Email);
        Assert.NotNull(model.Error(BdSignInBox.Email));
        // Then it clears as soon as it's right.
        model.Type(BdSignInBox.Email, "ada@example.com");
        Assert.Null(model.Error(BdSignInBox.Email));
    }

    [Fact]
    public async Task A_wrong_password_shows_above_the_button()
    {
        _server.On("sign-in", """{"error":"invalid_credentials","message":"Wrong email or password."}""", 401);
        var model = Fill(Model());
        await model.SubmitAsync();
        Assert.Equal("Wrong email or password.", model.Problem);
        Assert.Empty(_sessions);
    }

    [Fact]
    public async Task Creates_an_account_with_an_emailed_code()
    {
        _server.On("sign-up", """{"pendingId":"p1"}""").On("verify", SignInServer.Session);
        var model = Model(brand: "Acme");
        model.ShowCreateAccount();
        Assert.Equal("Create your Acme account", model.Title);
        Assert.Equal("At least 10 characters.", model.Hint(BdSignInBox.Password));
        Fill(model).Type(BdSignInBox.FirstName, " Ada ");
        await model.SubmitAsync();

        Assert.Equal(BdSignInStep.Code, model.Step);
        Assert.Equal("We sent a 6-digit code to ada@example.com.", model.Subtitle);
        Assert.Equal("Ada", _server.Sent[0].Body.GetProperty("firstName").GetString());

        // The sixth digit sends it, and anything that isn't a digit is dropped.
        model.Type(BdSignInBox.Code, "12-34 567");
        for (var i = 0; i < 100 && _sessions.Count == 0; i++) await Task.Delay(10);
        Assert.Equal("p1", _server.Sent[1].Body.GetProperty("pendingId").GetString());
        Assert.Equal("123456", _server.Sent[1].Body.GetProperty("code").GetString());
        Assert.Single(_sessions);
    }

    [Fact]
    public async Task An_unconfirmed_email_goes_to_the_code_step()
    {
        _server.On("sign-in", """{"pendingId":"p9"}""");
        var model = Fill(Model());
        await model.SubmitAsync();
        Assert.Equal(BdSignInStep.Code, model.Step);
        await model.ResendAsync();
        Assert.Equal("A new code is on its way.", model.Notice);
        Assert.Equal(2, _server.Sent.Count);
    }

    [Fact]
    public async Task Resets_a_forgotten_password()
    {
        _server.On("forgot-password", """{"pendingId":"p2"}""")
            .On("verify", """{"error":"weak_password","message":"Pick a stronger password."}""", 400);
        var model = Fill(Model());
        model.ShowForgot();
        await model.SubmitAsync();
        Assert.Equal([BdSignInBox.Code, BdSignInBox.NewPassword], model.Boxes);

        // With a password still to choose, the sixth digit doesn't send it.
        model.Type(BdSignInBox.Code, "123456");
        Assert.Single(_server.Sent);
        model.Type(BdSignInBox.NewPassword, "password123");
        await model.SubmitAsync();
        Assert.Equal("Pick a stronger password.", model.Error(BdSignInBox.NewPassword));
        Assert.Null(model.Problem);
    }

    [Fact]
    public async Task Shows_only_the_providers_the_app_chose()
    {
        _server.On("options", """{"name":"Acme","oauth":["apple","google","github"]}""");
        var model = Model(BdOAuthProviders.Parse("google discord"));
        Assert.Equal("Sign in", model.Title);
        await model.LoadAsync();
        Assert.Equal("Sign in to Acme", model.Title);
        Assert.Equal([BdOAuthProvider.Google], model.Providers);
        model.ShowForgot();
        Assert.Empty(model.Providers);

        var none = Model([]);
        await none.LoadAsync();
        Assert.Empty(none.Providers);
    }

    [Fact]
    public async Task A_provider_sign_in_can_be_given_up_on()
    {
        _server.On("oauth/start", """{"url":"https://workos.test/a"}""");
        var opened = new TaskCompletionSource();
        var model = Model(browser: _ => opened.SetResult());
        var attempt = model.ContinueWithAsync(BdOAuthProvider.GitHub);
        await opened.Task;
        Assert.True(model.WaitingForBrowser);
        model.CancelBrowser();
        await attempt;
        Assert.False(model.Busy || model.WaitingForBrowser);
        Assert.Null(model.Problem);
    }
}
