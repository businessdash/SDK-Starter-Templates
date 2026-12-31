using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BusinessDash.Sdk.Tests;

public class ClientTests
{
    /// <summary>Reads say a plan has lapsed with a <b>200</b>. A client that only
    /// checks the status shows an empty screen.</summary>
    [Fact]
    public async Task A200ThatSaysUnavailableThrows()
    {
        var stub = new Stub(
            """{"available":false,"reason":"payment_required","message":"Billing lapsed.","upgradeUrl":"https://businessdash.us/billing"}""");
        var error = await Assert.ThrowsAsync<BdAccessRejectedException>(() => stub.Client.ProductsAsync());
        Assert.Equal(AccessRejectionReason.PaymentRequired, error.Reason);
        Assert.Equal("https://businessdash.us/billing", error.UpgradeUrl);
        Assert.True(error.IsUnavailable);
        Assert.False(new BdAccessRejectedException(AccessRejectionReason.PlanRequired, null, "").IsUnavailable);
    }

    [Theory]
    [InlineData("bd_3ZxQf9")]
    [InlineData("sk_live_x")]
    [InlineData(" bd_padded ")]
    public void ASecretKeyIsRefused(string key) =>
        Assert.Throws<ArgumentException>(() => new BdClient("https://businessdash.us", key, "s"));

    [Theory]
    [InlineData("pk_ok")]
    [InlineData("")]
    public void APublishableKeyOrNoneIsTaken(string key) =>
        new BdClient("https://businessdash.us", key, "s").Dispose();

    [Fact]
    public async Task AFailureKeepsItsCodeAndMessage()
    {
        var stub = new Stub(
            """{"error":"session_token_invalid","message":"Session token is invalid or expired."}""",
            HttpStatusCode.Unauthorized);
        var error = await Assert.ThrowsAsync<BdHttpException>(() => stub.Client.Portal("old").WorkAsync());
        Assert.Equal((401, "session_token_invalid", "Session token is invalid or expired."), (error.Status, error.Code, error.Message));
    }

    [Fact]
    public async Task AnErrorThatIsNotTextStillGivesTheMessage()
    {
        var stub = new Stub("""{"error":{"x":1},"message":"Nope."}""", HttpStatusCode.BadRequest);
        var error = await Assert.ThrowsAsync<BdHttpException>(() => stub.Client.ProductsAsync());
        Assert.Null(error.Code);
        Assert.Equal("Nope.", error.Message);
    }

    [Fact]
    public async Task EveryRequestSaysWhoAndWhatItIs()
    {
        var stub = new Stub(origin: "https://example.com");
        await stub.Client.PageBundleAsync();
        Assert.Equal("sites/site-123/marketing/bundle", stub.Request.Path);
        Assert.Equal("Bearer pk_test", stub.Request.Header("Authorization"));
        Assert.Equal("dotnet/1", stub.Request.Header("X-BD-Client"));
        Assert.Equal("https://example.com", stub.Request.Header("Origin"));

        var plain = new Stub(origin: "");
        await plain.Client.PageBundleAsync();
        Assert.Null(plain.Request.Header("Origin"));
    }

    [Fact]
    public async Task NullQueryValuesAreLeftOut()
    {
        var stub = new Stub("""{"items":[]}""");
        await stub.Client.ProductGridAsync(search: null, sort: "newest");
        Assert.Equal("newest", stub.Request.Query["sort"]);
        Assert.False(stub.Request.Query.ContainsKey("search"));
    }

    [Fact]
    public async Task NewFieldsAndUnexpectedNullsDontBreakReading()
    {
        var stub = new Stub("""{"items":[{"id":"p1","name":null,"cheapestPriceCents":1999,"addedNextRelease":true}]}""");
        var product = Assert.Single(await stub.Client.ProductsAsync());
        Assert.Equal(("", 1999), (product.Name, product.CheapestPriceCents));
        Assert.Empty(await new Stub("""{"items":null}""").Client.ProductsAsync());
    }

    [Fact]
    public async Task AnAnswerWithoutARequiredFieldSaysSo()
    {
        var stub = new Stub("""{"items":[{"name":"No id"}]}""");
        await Assert.ThrowsAsync<BdDecodingException>(() => stub.Client.ProductsAsync());
    }

    private sealed class Hangs : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException();
        }
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            throw new HttpRequestException("No such host.");
    }

    /// <summary>A screen that closes cancels its request. Reported as a network
    /// failure, it would show "couldn't load" on the way out.</summary>
    [Fact]
    public async Task ACancelledRequestIsCancelledNotAFailure()
    {
        using var client = new BdClient("https://bd.test", "pk_test", "s", new Hangs());
        using var cancel = new CancellationTokenSource();
        var call = client.CartAsync("v", cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    public async Task NoAnswerIsATransportFailure()
    {
        using var client = new BdClient("https://bd.test", "pk_test", "s", new Offline());
        await Assert.ThrowsAsync<BdTransportException>(() => client.CartAsync("v"));
    }
}

/// <summary><c>client.Api(…)</c>: every call the JavaScript SDK makes that a publishable key may.</summary>
public class ApiTests
{
    [Fact]
    public async Task SiteRoutesFillInTheSiteAndTakeAQuery()
    {
        var stub = new Stub();
        await stub.Client.Api().Scheduling.GetAvailableSlotsAsync("intro", new Dictionary<string, string?> { ["from"] = "a" });
        Assert.Equal(HttpMethod.Get, stub.Request.Method);
        Assert.Equal("sites/site-123/scheduling/event-types/intro/slots", stub.Request.Path);
        Assert.Equal("a", stub.Request.Query["from"]);
    }

    [Fact]
    public async Task PortalCallsSendTheSessionAndTheBusiness()
    {
        var stub = new Stub();
        await stub.Client.Api(sessionToken: "tok", portalOrganizationId: "org-9").CustomerPortal.GetJobAsync("job-1");
        Assert.Equal("customer-portal/jobs/job-1", stub.Request.Path);
        Assert.Equal("tok", stub.Request.Header("X-BD-Session-Token"));
        Assert.Equal("org-9", stub.Request.Header("X-BD-Customer-Portal-Org"));
    }

    [Fact]
    public async Task CartCallsSendTheVisitorAndTheBody()
    {
        var stub = new Stub();
        await stub.Client.Api(cartVisitor: "v1").Cart.AddItemAsync(new JsonObject { ["variantId"] = "x" });
        Assert.Equal("v1", stub.Request.Header("X-BD-Cart-Visitor"));
        Assert.Null(stub.Request.Header("X-BD-Session-Token"));
        stub.AssertSent("""{"variantId":"x"}""");
    }

    [Fact]
    public async Task DeleteCanCarryABody()
    {
        var stub = new Stub();
        await stub.Client.Api(sessionToken: "tok").CustomerPortal.UnsubscribePushAsync(new JsonObject { ["deviceToken"] = "d" });
        Assert.Equal(HttpMethod.Delete, stub.Request.Method);
        stub.AssertSent("""{"deviceToken":"d"}""");
    }

    [Fact]
    public async Task ConsentAndSignInUseTheirOwnHeaders()
    {
        var consent = new Stub();
        await consent.Client.Api(visitorKey: "vk").Consent.GetAsync();
        Assert.Equal("vk", consent.Request.Header("x-bd-visitor"));
        var auth = new Stub();
        await auth.Client.Api(sessionToken: "tok").CustomerAuth.DeleteAccountAsync();
        Assert.Equal("tok", auth.Request.Header("x-bd-session"));
    }

    [Fact]
    public async Task AListComesBackAsAList()
    {
        var stub = new Stub("""[{"orgId":"o1"},{"orgId":"o2"}]""");
        var orgs = await stub.Client.Api(sessionToken: "tok").CustomerPortal.MyOtherCustomerOrgsAsync();
        Assert.Equal((JsonValueKind.Array, 2), (orgs.ValueKind, orgs.GetArrayLength()));
    }

    [Fact]
    public async Task TheAccessGateStillThrows()
    {
        var stub = new Stub("""{"available":false,"reason":"plan_required","message":"Upgrade"}""");
        await Assert.ThrowsAsync<BdAccessRejectedException>(() => stub.Client.Api().Storefront.ListProductsAsync());
    }
}

public class SmallRulesTests
{
    [Fact]
    public void CentsDivideBy100AndAmountsDont()
    {
        Assert.Equal("$19.99", Money.Cents(1999));
        Assert.Equal("$19.99", Money.Amount(19.99));
        Assert.Equal("JPY 19.99", Money.Cents(1999, "jpy"));
        Assert.Equal(("", ""), (Money.Cents(null), Money.Amount(null)));
    }

    [Fact]
    public void AKeyPathReadsThroughObjectsAndAnEmptyTextIsMissing()
    {
        var bundle = Stub.Json("""{"sections":{"hero":{"data":{"headline":"Real","subheadline":""}},"about":{}},"link":{"id":"r1"},"bare":"r2"}""");
        Assert.Equal("Real", bundle.Text("sections", "hero", "data", "headline"));
        Assert.Null(bundle.Text("sections", "hero", "data", "subheadline"));
        Assert.Null(bundle.Text("sections", "nope", "data", "headline"));
        Assert.Null(bundle.Text("sections", "about", "data", "heading"));
        Assert.Equal(("r1", "r2", null), (bundle.RelationId("link"), bundle.RelationId("bare"), bundle.RelationId("none")));
    }

    [Fact]
    public void SocialsResolveToAddressesInTheTablesOrder()
    {
        var profiles = Socials.Resolve(new Dictionary<string, string?>
        {
            ["INSTAGRAM"] = "@acme", ["meta"] = "https://facebook.com/acme", ["nope"] = "x", ["tiktok"] = " ",
        });
        Assert.Equal(["instagram", "meta"], profiles.Select(profile => profile.Key).Order());
        Assert.Equal("https://instagram.com/acme", profiles.Single(profile => profile.Key == "instagram").Url);
        Assert.Equal("https://facebook.com/acme", profiles.Single(profile => profile.Key == "meta").Url);
        Assert.Empty(Socials.Resolve(null));
    }

    [Fact]
    public void SeoAlwaysWritesRobotsAndDropsARelativeCanonical()
    {
        var seo = Stub.Json(
            """{"seoTitle":"A & B","noIndex":true,"canonicalUrl":"/x","keywords":["a","b"],"jsonldNodes":[{"name":"</script>"}]}""");
        var html = Seo.Render(seo);
        Assert.Contains("<title>A &amp; B</title>", html);
        Assert.Contains("content=\"noindex, nofollow\"", html);
        Assert.Contains("<meta property=\"og:title\" content=\"A &amp; B\">", html);
        Assert.Contains("content=\"a, b\"", html);
        Assert.DoesNotContain("canonical", html);
        Assert.Contains("\\u003c/script>\"}</script>", html);
        Assert.Contains("href=\"https://example.com/x\"", Seo.Render(seo, "https://example.com/"));
        Assert.Contains("index, follow", Seo.Render(Stub.Json("{}")));
        Assert.Empty(Seo.HeadTags(null));
    }
}
