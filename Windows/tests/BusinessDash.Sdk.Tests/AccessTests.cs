using System.Net;
using System.Text.Json;

namespace BusinessDash.Sdk.Tests;

public class AccessTests
{
    private static string Answer(string standing, bool open = true) =>
        $$"""
        {"program":{"key":"my-beta","kind":"beta","name":"My beta","description":null,"isOpen":{{(open ? "true" : "false")}},
        "roles":[{"key":"tester","label":"Tester"}]},"standing":{{standing}}}
        """;

    [Fact]
    public async Task ReadsAProgramSignedOut()
    {
        var bd = new Stub(Answer("null"));
        var answer = await bd.Client.AccessProgramAsync("my-beta");
        Assert.Equal("My beta", answer.Program.Name);
        Assert.Equal("tester", answer.Program.Roles.Single().Key);
        Assert.False(answer.CanApply);
        Assert.Equal("auth/access/my-beta", bd.Request.Path);
        Assert.Null(bd.Request.Header("x-bd-session"));
    }

    [Fact]
    public async Task AnExpiredSessionIsAskedAgainSignedOut()
    {
        var bd = new Stub("""{"error":"session_token_invalid","message":"Expired."}""", HttpStatusCode.Unauthorized);
        await Assert.ThrowsAsync<BdHttpException>(() => bd.Client.AccessProgramAsync("my-beta", "old"));
        Assert.Equal(["old", null], bd.Requests.Select(request => request.Header("x-bd-session")));
    }

    [Fact]
    public async Task AppliesWithTheCustomersSession()
    {
        var bd = new Stub(Answer(
            """{"status":"approved","role":"tester","appliedAt":null,"links":{"web":"https://x.test"}}"""));
        var answer = await bd.Client.ApplyForAccessAsync("my-beta", "tok", role: "tester", note: "Hello", locale: "en-US");
        Assert.True(answer.Standing!.IsApproved);
        Assert.Equal("https://x.test", answer.Standing.Links?.Web);
        Assert.Equal(HttpMethod.Post, bd.Request.Method);
        Assert.Equal("tok", bd.Request.Header("x-bd-session"));
        // BD takes a missing field, not a null one.
        bd.AssertSent("""{"role":"tester","note":"Hello","source":"windows","locale":"en-US"}""");
    }

    [Theory]
    [InlineData("none", true, true)]
    [InlineData("none", false, false)]
    [InlineData("pending", true, false)]
    public async Task OnlyAnOpenProgramNobodyAskedForYetCanBeAppliedTo(string status, bool open, bool can)
    {
        var bd = new Stub(Answer(JsonSerializer.Serialize(new { status }), open));
        Assert.Equal(can, (await bd.Client.AccessProgramAsync("b", "t")).CanApply);
    }
}
