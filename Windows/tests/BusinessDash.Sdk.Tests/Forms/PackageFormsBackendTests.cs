using System.Net;
using BusinessDash.Forms;

namespace BusinessDash.Sdk.Tests.Forms;

/// <summary>What <see cref="BdPackageFormsBackend"/> puts on the wire, and how it reads the answers.</summary>
public class PackageFormsBackendTests
{
    private static readonly Dictionary<string, BdJson> NoAnswers = [];

    [Fact]
    public async Task FetchesTheSchema()
    {
        var stub = new Stub("""{"id":"f","slug":"contact form","name":"Contact","fields":[{"id":"a","type":"text","label":"A"}]}""");
        var schema = await new BdPackageFormsBackend(stub.Client).SchemaAsync("contact form");
        Assert.Equal("Contact", schema.Title);
        Assert.Single(schema.Fields);
        Assert.Equal("forms/contact%20form", stub.Request.Path);
        Assert.Equal("Bearer pk_test", stub.Request.Header("Authorization"));
        Assert.Null(stub.Request.Header("X-BD-Session-Token"));
    }

    [Fact]
    public async Task AMissingFormIsAnExceptionWithTheServersMessage()
    {
        var stub = new Stub("""{"message":"Form not found."}""", HttpStatusCode.NotFound);
        var error = await Assert.ThrowsAsync<BdFormsException>(() => new BdPackageFormsBackend(stub.Client).SchemaAsync("nope"));
        Assert.Equal(404, error.Status);
        Assert.Equal("Form not found.", error.Message);
    }

    [Fact]
    public async Task ALapsedPlanIsARefusalEvenWithAStatusOf200()
    {
        var stub = new Stub("""{"available":false,"reason":"payment_required","message":"Not available."}""");
        var backend = new BdPackageFormsBackend(stub.Client);
        Assert.Equal("Not available.", (await Assert.ThrowsAsync<BdFormsException>(() => backend.SchemaAsync("contact"))).Message);
        var failure = Assert.IsType<BdSubmitFailure>(await backend.SubmitAsync("contact", new BdSubmission(NoAnswers)));
        Assert.Equal(BdSubmitFailureReason.PaymentRequired, failure.Reason);
    }

    [Fact]
    public async Task SubmitsTheBodyAndReadsTheSubmissionId()
    {
        var stub = new Stub("""{"submissionId":"sub_9","dryRun":false}""", HttpStatusCode.Created);
        var result = await new BdPackageFormsBackend(stub.Client).SubmitAsync(
            "contact", new BdSubmission(new Dictionary<string, BdJson> { ["email"] = "a@b.co" }, Source: "windows-app"));
        Assert.Equal("sub_9", Assert.IsType<BdSubmitSuccess>(result).SubmissionId);
        Assert.Equal(HttpMethod.Post, stub.Request.Method);
        // Absent options are left out, not sent as null.
        Assert.Equal("""{"data":{"email":"a@b.co"},"source":"windows-app"}""", stub.Request.Body);
    }

    [Fact]
    public async Task ValidationFailuresCarryTheirIssues()
    {
        var stub = new Stub(
            """{"error":"validation_failed","message":"Fix it","issues":[{"id":"email","label":"Email","reason":"format"}]}""",
            HttpStatusCode.UnprocessableEntity);
        var failure = Assert.IsType<BdSubmitFailure>(
            await new BdPackageFormsBackend(stub.Client).SubmitAsync("contact", new BdSubmission(NoAnswers)));
        Assert.Equal(BdSubmitFailureReason.ValidationFailed, failure.Reason);
        Assert.Equal("Fix it", failure.Message);
        Assert.Equal("format", Assert.Single(failure.Issues).Reason);
    }

    /// <summary>Answers from a function, or fails like a lost connection.</summary>
    private sealed class Script(Func<HttpRequestMessage, string?, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            answer(request, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancel));
    }

    [Fact]
    public async Task AnUnreachableServerIsANetworkFailureNotAThrow()
    {
        var client = new BdClient("https://bd.test", "pk_test", "", new Script((_, _) => throw new HttpRequestException("offline")));
        var failure = Assert.IsType<BdSubmitFailure>(
            await new BdPackageFormsBackend(client).SubmitAsync("contact", new BdSubmission(NoAnswers)));
        Assert.Equal(BdSubmitFailureReason.NetworkError, failure.Reason);
        Assert.Equal(0, failure.Status);
    }

    [Fact]
    public async Task UploadsThroughThePresignedUrlWithoutTheKey()
    {
        var stub = new Stub("""{"uploadUrl":"https://storage.test/put/1","storageId":"s1","publicUrl":"https://cdn.test/1"}""");
        var put = new List<(HttpMethod Method, string Url, string? Authorization, string? Type, string? Body)>();
        var storage = new Script((request, body) =>
        {
            put.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
                request.Content?.Headers.ContentType?.ToString(), body));
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var file = await new BdPackageFormsBackend(stub.Client, uploads: storage)
            .UploadAsync("contact", "docs", new BdPickedFile("hello"u8.ToArray(), "a.txt", "text/plain"));
        Assert.Equal("https://cdn.test/1", file.Url);
        Assert.Equal(5, file.Size);
        Assert.Equal("forms/contact/upload-url", stub.Request.Path);
        Assert.Equal("""{"fieldId":"docs","filename":"a.txt","contentType":"text/plain","sizeBytes":5}""", stub.Request.Body);
        Assert.Equal((HttpMethod.Put, "https://storage.test/put/1", null, "text/plain", "hello"), Assert.Single(put));
    }

    [Fact]
    public async Task AStorageErrorNamesTheFile()
    {
        var stub = new Stub("""{"uploadUrl":"https://storage.test/put/1","storageId":"s1","publicUrl":"https://cdn.test/1"}""");
        var storage = new Script((_, _) => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var error = await Assert.ThrowsAsync<BdFormsException>(() => new BdPackageFormsBackend(stub.Client, uploads: storage)
            .UploadAsync("contact", "docs", new BdPickedFile([1], "a.txt", "text/plain")));
        Assert.Equal("Uploading a.txt failed (403).", error.Message);
    }

    [Fact]
    public async Task ReadsCollectionOptionsAsTheSignedInCustomer()
    {
        var stub = new Stub("""{"options":[{"value":"r1","label":"Gold","match":{"tier":"premium"}}]}""");
        var options = await new BdPackageFormsBackend(stub.Client, "session-1").CollectionOptionsAsync("contact", "plan");
        Assert.Equal("premium", Assert.Single(options).Match!["tier"]);
        Assert.Equal("plan", stub.Request.Query["fieldId"]);
        Assert.Equal("session-1", stub.Request.Header("X-BD-Session-Token"));
    }

    [Fact]
    public async Task ASlashInTheSlugStaysInOneSegment()
    {
        var stub = new Stub("""{"slots":[{"startAt":"2026-11-24T15:00:00Z"}]}""");
        var slots = await new BdPackageFormsBackend(stub.Client)
            .ScheduleSlotsAsync("team/intake", "when", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
        Assert.Equal(["2026-11-24T15:00:00Z"], slots);
        Assert.Equal("forms/team%2Fintake/schedule-slots", stub.Request.Path);
        Assert.Equal("1970-01-02T00:00:00.000Z", stub.Request.Query["to"]);
    }
}
