using System.Security.Cryptography;
using System.Text;
using BusinessDash.SignIn;
using Xunit;

namespace BusinessDash.Tests.SignIn;

/// <summary>"Continue with …" over a real loopback address, with a stand-in for the browser.</summary>
public class BdSignInOAuthTests
{
    private readonly SignInServer _server = new SignInServer()
        .On("oauth/start", """{"url":"https://workos.test/authorize"}""")
        .On("oauth/exchange", SignInServer.Session);

    private Task<BdSignInSession?> SignIn(Func<string, Task> browser, CancellationToken cancel = default)
    {
        var backend = BdServerSignInBackend.BusinessDash("pk_test", "https://bd.test", handler: _server);
        return BdSignInOAuth.SignInAsync(
            backend,
            BdOAuthProvider.Google,
            open: url =>
            {
                Assert.Equal("https://workos.test/authorize", url);
                _ = Task.Run(() => browser(_server.Sent[0].Body.GetProperty("redirectUri").GetString()!), cancel);
            },
            cancel: cancel);
    }

    [Fact]
    public async Task Comes_back_to_this_computer_and_redeems_the_code()
    {
        using var http = new HttpClient();
        var page = "";
        var session = await SignIn(async back => page = await http.GetStringAsync(back + "?bd_oauth_code=a%2Bb"));

        Assert.Equal("tok-1", session!.SessionToken);
        var start = _server.Sent[0].Body;
        Assert.Equal("google", start.GetProperty("provider").GetString());
        Assert.Matches(@"^http://127\.0\.0\.1:\d+/[0-9a-f]{32}$", start.GetProperty("redirectUri").GetString());

        // The code goes back with the verifier behind the challenge.
        var exchange = _server.Sent[1].Body;
        Assert.Equal("a+b", exchange.GetProperty("code").GetString());
        var verifier = exchange.GetProperty("codeVerifier").GetString()!;
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(challenge, start.GetProperty("codeChallenge").GetString());

        for (var i = 0; i < 50 && page.Length == 0; i++) await Task.Delay(20);
        Assert.Contains("You can close this tab and go back to the app.", page);
    }

    [Fact]
    public async Task Another_page_that_finds_the_port_gets_nothing()
    {
        using var http = new HttpClient();
        var stranger = 0;
        await SignIn(async back =>
        {
            var root = new Uri(back).GetLeftPart(UriPartial.Authority);
            stranger = (int)(await http.GetAsync(root + "/?bd_oauth_code=evil")).StatusCode;
            await http.GetAsync(back + "?bd_oauth_code=mine");
        });
        Assert.Equal(404, stranger);
        Assert.Equal("mine", _server.Sent[1].Body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Cancelling_at_the_provider_is_not_an_error()
    {
        using var http = new HttpClient();
        Assert.Null(await SignIn(back => http.GetAsync(back + "?bd_oauth_error=cancelled&bd_oauth_message=x")));
        Assert.Single(_server.Sent);
    }

    [Fact]
    public async Task A_failed_sign_in_shows_the_reason()
    {
        using var http = new HttpClient();
        var error = await Assert.ThrowsAsync<BdSignInException>(() =>
            SignIn(back => http.GetAsync(back + "?bd_oauth_error=failed&bd_oauth_message=It+didn%27t+finish.")));
        Assert.Equal("It didn't finish.", error.Message);
    }

    [Fact]
    public async Task Giving_up_stops_waiting()
    {
        using var cancel = new CancellationTokenSource();
        var waiting = SignIn(_ => cancel.CancelAsync(), cancel.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("calc.exe")]
    [InlineData("ms-settings:")]
    public void Opens_only_web_addresses(string url) =>
        Assert.Throws<BdSignInException>(() => BdSignInOAuth.OpenBrowser(url));
}
