using System.Net;
using System.Text;
using System.Text.Json;

namespace BusinessDash.Sdk.Tests;

public class CustomerAccountTests
{
    private static JsonElement Plan(string fields) =>
        Stub.Json("{\"subscription\":{\"plan\":{\"name\":\"Gold\"}," + fields + "},\"offerings\":[]}");

    [Fact]
    public void JobsSplitOnTheirCompletedDate()
    {
        var work = CustomerWork.From(Stub.Json(
            """
            {"unlinked":false,"jobs":[
             {"id":"j1","name":" ","status":"in_progress","startDate":"2026-09-03T00:00:00.000Z","dueDate":"2026-09-10","statusCompletedAt":null},
             {"id":"j2","name":"Roof","status":"done","startDate":"2026-08-01","dueDate":"2026-08-09","statusCompletedAt":"2026-08-07T10:00:00.000Z"},
             {"name":"No id"}]}
            """));
        var current = Assert.Single(work.CurrentJobs);
        Assert.Equal(("Service job", "In progress"), (current.Title, current.Badge));
        Assert.Equal("In Progress · Started Sep 3, 2026 · Due Sep 10, 2026", current.Details);
        var past = Assert.Single(work.PastJobs);
        Assert.Equal(("Completed", "Done · Completed Aug 7, 2026"), (past.Badge, past.Details));
        Assert.True(CustomerWork.From(Stub.Json("""{"unlinked":true}""")).Unlinked);
    }

    [Fact]
    public void TheGreetingUsesAFirstName()
    {
        Assert.Equal("Welcome back, Ada.", AccountText.Greeting("Ada"));
        Assert.Equal((AccountText.Intro, AccountText.Intro), (AccountText.Greeting(" "), AccountText.Greeting(null)));
    }

    [Fact]
    public void APlanReadsFromHasAccessNotStatus()
    {
        var active = PlanSummary.From(Plan(""" "hasAccess":true,"status":"cancelled","cancelledButActive":false,"expiresAt":"2026-12-01T00:00:00Z" """))!;
        Assert.Equal(("Gold", "Active", "Cancel plan", "Renews Dec 1, 2026."), (active.Name, active.Badge, active.Action, active.Note));
        var pending = PlanSummary.From(Plan(""" "hasAccess":true,"cancelledButActive":true,"expiresAt":"2026-12-01T00:00:00Z" """))!;
        Assert.Equal(
            ("Cancelled", "Keep my plan", "It won't renew. You keep everything until Dec 1, 2026."),
            (pending.Badge, pending.Action, pending.Note));
        var undated = Plan(""" "hasAccess":true,"cancelledButActive":false,"expiresAt":null """);
        Assert.Equal("Renews automatically.", PlanSummary.From(undated)?.Note);
        Assert.Equal("It won't renew. You keep everything.", PlanSummary.From(undated, PlanChange.Cancelled)?.Note);
        var lifetime = PlanSummary.From(Plan(""" "hasAccess":true,"type":"lifetime" """))!;
        Assert.Equal((false, "Yours for good. Nothing renews."), (lifetime.CanChange, lifetime.Note));
        Assert.Null(PlanSummary.From(Plan(""" "hasAccess":false,"status":"active" """)));
        Assert.Null(PlanSummary.From(null));
    }

    [Fact]
    public void WhatTheCustomerJustDidWinsOverTheStoredStatus() =>
        Assert.Equal("Active", PlanSummary.From(Plan(""" "hasAccess":true,"cancelledButActive":true """), PlanChange.Resumed)?.Badge);

    [Fact]
    public void ThePlanSectionShowsOnlyWithSomethingToSay()
    {
        var nothing = Stub.Json("""{"subscription":null,"offerings":[]}""");
        Assert.True(PlanSummary.IsShown(Stub.Json("""{"subscription":null,"offerings":[{"id":"p1"}]}""")));
        Assert.False(PlanSummary.IsShown(nothing));
        Assert.False(PlanSummary.IsShown(null));
        Assert.True(PlanSummary.IsShown(nothing, AccountText.PlanFailed));
        Assert.True(PlanSummary.IsShown(Plan("\"hasAccess\":true")));
    }
}

public class PortalRequestTests
{
    [Fact]
    public async Task AReviewGoesToThePortalWithItsJob()
    {
        var stub = new Stub();
        await stub.Client.Portal("tok").SubmitReviewAsync(new ReviewInput(4, null, "Good", "j1"));
        Assert.Equal("customer-portal/reviews", stub.Request.Path);
        Assert.Equal("tok", stub.Request.Header("X-BD-Session-Token"));
        stub.AssertSent("""{"rating":4,"body":"Good","jobId":"j1"}""");
    }

    [Fact]
    public async Task CancellingAndKeepingAPlanAreOneRoute()
    {
        var stub = new Stub();
        await stub.Client.Portal("tok").CancelSubscriptionAsync();
        await stub.Client.Portal("tok").ResumeSubscriptionAsync();
        Assert.All(stub.Requests, request => Assert.Equal("customer-portal/subscription/cancel", request.Path));
        Assert.Equal(["""{"resume":false}""", """{"resume":true}"""], stub.Requests.Select(request => request.Body));
    }

    [Fact]
    public async Task ShippingSettingsArePatchedAndClearSendsNull()
    {
        var stub = new Stub();
        await stub.Client.Portal("tok").UpdateShippingNotificationPreferencesAsync(
            smsEvents: new Dictionary<string, bool> { ["order.shipped"] = true },
            phoneNumber: SettingChange.Set("+15558675309"),
            webhookUrl: SettingChange.Clear);
        Assert.Equal(HttpMethod.Patch, stub.Request.Method);
        // What's left null keeps what's saved, so it isn't sent at all.
        stub.AssertSent("""{"smsEvents":{"order.shipped":true},"phoneNumber":"+15558675309","webhookUrl":null}""");
    }

    [Fact]
    public async Task SettingsAndVerificationUseTheirRoutes()
    {
        var stub = new Stub();
        var portal = stub.Client.Portal("tok", "org-9");
        await portal.UpdateNotificationPreferencesAsync(new Dictionary<string, IReadOnlyDictionary<string, bool>>
        {
            ["marketing"] = new Dictionary<string, bool> { ["sms"] = false },
        });
        await portal.StartPhoneVerificationAsync("+15558675309");
        await portal.ConfirmVerificationAsync("123456");
        Assert.Equal(
            ["customer-portal/notification-preferences", "notifications/preferences/verify", "notifications/preferences/verify/confirm"],
            stub.Requests.Select(request => request.Path));
        Assert.Equal("""{"preferences":{"marketing":{"sms":false}}}""", stub.Requests[0].Body);
        Assert.All(stub.Requests, request => Assert.Equal("org-9", request.Header("X-BD-Customer-Portal-Org")));
    }

    [Fact]
    public async Task ASessionIsReadAndAnExpiredOneIsNull()
    {
        var stub = new Stub("""{"user":{"id":"u1","email":"a@example.com"},"organizationId":"o1"}""");
        var session = await stub.Client.TenantSessionAsync("tok");
        Assert.Equal(("a@example.com", "o1"), (session?.User.DisplayName, session?.OrganizationId));
        Assert.Equal("tok", stub.Request.Header("x-bd-session"));
        Assert.Null(await new Stub("null").Client.TenantSessionAsync("old"));
    }

    [Fact]
    public async Task DeletingAnAccountPostsTheSession()
    {
        var stub = new Stub("""{"deleted":true,"signInKept":true}""");
        Assert.Equal(new AccountDeleted { Deleted = true, SignInKept = true }, await stub.Client.DeleteAccountAsync("tok"));
        Assert.Equal((HttpMethod.Post, "auth/customer/delete-account", "tok"), (stub.Request.Method, stub.Request.Path, stub.Request.Header("x-bd-session")));
    }

    [Fact]
    public async Task BookingUsesTheTokenRouteAndLeavesNoReasonOut()
    {
        var stub = new Stub();
        await stub.Client.Scheduling().CancelAsync("t/1");
        Assert.Equal("sites/site-123/scheduling/bookings/by-token/t%2F1", stub.Request.Path);
        stub.AssertSent("""{"action":"cancel"}""");
    }

    /// <summary>Answers in turn.</summary>
    private sealed class Pages(params string[] bodies) : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Queries.Add(request.RequestUri!.Query);
            var body = bodies[Math.Min(Queries.Count, bodies.Length) - 1];
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    [Fact]
    public async Task AllRecordsFollowTheCursor()
    {
        var pages = new Pages("""{"records":[{"id":"1"}],"nextCursor":"c2"}""", """{"records":[{"id":"2"}],"nextCursor":null}""");
        using var client = new BdClient("https://bd.test", "pk_test", "s1", pages);
        var records = await client.DataModel().AllRecordsAsync("todos", sessionToken: "tok");
        Assert.Equal(["1", "2"], records.Select(record => record.Text("id")));
        Assert.Equal(["?object=todos", "?object=todos&cursor=c2"], pages.Queries);
    }

    [Fact]
    public async Task ChatAsksOnlyForWhatsNewAndNeverRepeatsAMessage()
    {
        var pages = new Pages(
            """{"messages":[{"id":"1","content":"Hi","createdAt":"t1"}]}""",
            """{"messages":[{"id":"1","content":"Hi","createdAt":"t1"},{"id":"2","content":"There","createdAt":"t2"}]}""");
        using var client = new BdClient("https://bd.test", "pk_test", "s1", pages);
        var feed = new ChatFeed(client, "s", "v", TimeSpan.FromMilliseconds(1));
        var seen = new List<string>();
        await foreach (var batch in feed.MessagesAsync())
        {
            seen.AddRange(batch.Select(message => message.Content));
            if (seen.Count == 2) break;
        }

        Assert.Equal(["Hi", "There"], seen);
        Assert.DoesNotContain("since", pages.Queries[0]);
        Assert.Contains("since=t1", pages.Queries[1]);
    }
}

public class DonationTests
{
    /// <summary>The platform's own answers: a page must show the cents checkout charges.</summary>
    [Theory]
    [InlineData(2500, 0, 106)]
    [InlineData(5000, 0, 181)]
    [InlineData(10000, 100, 438)]
    [InlineData(1999, 0, 91)]
    [InlineData(123456, 250, 7079)]
    [InlineData(500, 0, 46)]
    [InlineData(0, 0, 0)]
    public void CoveringTheFeesMatchesThePlatform(int amount, int platformBps, int fee) =>
        Assert.Equal(fee, Donations.CoverFeeCents(amount, 290 + platformBps, 30));

    [Fact]
    public async Task TheGivingPageReads()
    {
        var stub = new Stub(
            """
            {"orgName":"Gerus","title":"Support our work","presetAmountsCents":[2500,5000],"allowOneTime":true,"allowMonthly":true,
             "defaultFrequency":"one_time","minAmountCents":500,"maxAmountCents":2500000,"currency":"usd","offerCoverFees":true,
             "platformFeeBps":null,"coverFee":{"rateBps":290,"fixedCents":30},"isTaxDeductible":false,
             "taxStatement":"This gift is not tax-deductible.","unavailable":null}
            """);
        var page = await stub.Client.DonationPageAsync();
        Assert.Equal((true, false, 106), (page.IsAcceptingGifts, page.IsTaxDeductible, page.CoverFeeCents(2500)));
        Assert.Equal("donations", stub.Request.Path);
    }

    private const string Gift =
        """
        {"id":"g1","status":"paused","amountCents":2500,"coveredFeeCents":106,"totalAmountCents":2606,"currency":"usd",
         "nextGiftAt":null,"pause":{"since":"2026-11-24T08:00:00.000Z","resumesOn":null},"startedAt":"2026-01-15T10:00:00.000Z"}
        """;

    [Fact]
    public async Task GiftsAreListedWithTheDonorsToken()
    {
        var stub = new Stub("{\"gifts\":[" + Gift + "]}");
        var gift = Assert.Single(await stub.Client.RecurringGiftsAsync(DonorAuth.ManageToken("tok.sig")));
        Assert.Equal(("paused", true, null), (gift.Status, gift.IsLive, gift.Pause?.ResumesOn));
        Assert.Equal("tok.sig", stub.Request.Header("x-bd-donor-token"));
        Assert.Null(stub.Request.Header("x-bd-session"));
    }

    [Fact]
    public async Task ManagingAGiftReachesItsRoutes()
    {
        var stub = new Stub(Gift);
        var donor = DonorAuth.Session("sess");
        await stub.Client.PauseRecurringGiftAsync(donor, "g1", null);
        await stub.Client.PauseRecurringGiftAsync(donor, "g1", 2);
        await stub.Client.ChangeRecurringGiftAmountAsync(donor, "g1", 5000, coverFees: true);
        await stub.Client.ResumeRecurringGiftAsync(donor, "g1");
        await stub.Client.EndRecurringGiftAsync(donor, "g1");
        Assert.Equal(["pause", "pause", "amount", "resume", "end"], stub.Requests.Select(request => request.Path.Split('/')[^1]));
        // "Until resumed" is a null that has to be sent.
        Assert.Equal("""{"months":null}""", stub.Requests[0].Body);
        Assert.Equal("""{"months":2}""", stub.Requests[1].Body);
        Assert.Equal("""{"amountCents":5000,"coverFees":true}""", stub.Requests[2].Body);
        Assert.Equal("sess", stub.Requests[0].Header("x-bd-session"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => stub.Client.PauseRecurringGiftAsync(donor, "g1", 4));
    }
}
