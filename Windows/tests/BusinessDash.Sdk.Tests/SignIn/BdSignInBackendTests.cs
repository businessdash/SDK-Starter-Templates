using BusinessDash.SignIn;
using Xunit;

namespace BusinessDash.Tests.SignIn;

public class BdSignInBackendTests
{
    private readonly SignInServer _server = new();

    private BdServerSignInBackend Backend(string? origin = null) =>
        BdServerSignInBackend.BusinessDash("pk_test", "https://bd.test/", origin, _server);

    [Fact]
    public void Refuses_a_secret_key()
    {
        Assert.Throws<ArgumentException>(() => BdServerSignInBackend.BusinessDash("bd_live_secret"));
    }

    [Fact]
    public async Task Signs_in_with_the_publishable_key_and_reads_the_session()
    {
        _server.On("sign-in", SignInServer.Session);
        var answer = await Backend("https://shop.test").SignInAsync("ada@example.com", "secret");

        Assert.Equal("tok-1", answer.Session!.SessionToken);
        Assert.Equal("org1", answer.Session.OrganizationId);
        Assert.Equal("Ada Lovelace", answer.Session.DisplayName);
        Assert.Null(answer.ConfirmEmail);
        // Printing it doesn't put the token in a log.
        Assert.DoesNotContain("tok-1", answer.ToString());

        var (_, body, request) = Assert.Single(_server.Sent);
        Assert.Equal("https://bd.test/api/package/v1/auth/customer/sign-in", request.RequestUri!.ToString());
        Assert.Equal("Bearer pk_test", request.Headers.Authorization!.ToString());
        Assert.Equal("https://shop.test", Assert.Single(request.Headers.GetValues("Origin")));
        Assert.Equal("ada@example.com", body.GetProperty("email").GetString());
    }

    [Fact]
    public async Task An_unconfirmed_email_comes_back_as_a_code()
    {
        _server.On("sign-in", """{"pendingId":"p1","expiresAt":"soon"}""");
        var answer = await Backend().SignInAsync("ada@example.com", "secret");
        Assert.Null(answer.Session);
        Assert.Equal("p1", answer.ConfirmEmail!.PendingId);
    }

    [Fact]
    public async Task Reads_the_businesss_name_colours_and_providers()
    {
        _server.On("options", """
            {"name":"Acme","password":true,"oauth":["google","myspace","apple","google"],"primaryColor":"#facc15","logoUrl":null}
            """);
        var options = await Backend().OptionsAsync();
        Assert.Equal("Acme", options.Name);
        Assert.Equal([BdOAuthProvider.Google, BdOAuthProvider.Apple], options.OAuth);
        Assert.Equal("#facc15", options.PrimaryColor);
        Assert.Null(options.LogoUrl);
    }

    [Theory]
    [InlineData(401, """{"error":"invalid_credentials","message":"Wrong email or password."}""", "invalid_credentials", "Wrong email or password.")]
    [InlineData(429, "", "too_many_tries", "That's a lot of tries. Wait a few minutes, then try again.")]
    [InlineData(500, "<html>", "unavailable", "Sign-in isn't available just now. Try again in a minute.")]
    [InlineData(200, "not json", "unavailable", "Sign-in isn't available just now. Try again in a minute.")]
    public async Task Refusals_say_what_to_do(int status, string body, string code, string message)
    {
        _server.On("sign-in", body, status);
        var error = await Assert.ThrowsAsync<BdSignInException>(() => Backend().SignInAsync("a@b.co", "x"));
        Assert.Equal((code, message), (error.Code, error.Message));
    }

    [Fact]
    public async Task No_network_says_so()
    {
        _server.Offline = true;
        var error = await Assert.ThrowsAsync<BdSignInException>(() => Backend().SignInAsync("a@b.co", "x"));
        Assert.Equal("offline", error.Code);
    }

    [Fact]
    public async Task Leaves_out_what_the_person_left_out()
    {
        _server.On("sign-up", """{"pendingId":"p1"}""");
        await Backend().StartSignUpAsync("a@b.co", "longenough1", null, null);
        Assert.False(_server.Sent[0].Body.TryGetProperty("firstName", out _));
    }
}
