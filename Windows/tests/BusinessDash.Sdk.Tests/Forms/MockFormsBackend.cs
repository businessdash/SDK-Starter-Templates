using BusinessDash.Forms;

namespace BusinessDash.Sdk.Tests.Forms;

/// <summary>A backend that records what it was sent and answers from a script.</summary>
internal sealed class MockFormsBackend(string fields, string settings = "{}") : IBdFormsBackend
{
    public (int Status, string Body) Answer { get; init; } = (201, """{"submissionId":"sub_1"}""");
    public bool FailUploads { get; init; }
    public bool Missing { get; init; }
    public List<BdSubmission> Submissions { get; } = [];
    public List<string> Uploads { get; } = [];
    public IReadOnlyDictionary<string, BdJson> LastData => Submissions[^1].Data;

    public Task<BdFormSchema> SchemaAsync(string form, CancellationToken cancel = default) => Missing
        ? Task.FromException<BdFormSchema>(new BdFormsException(404, "Form not found."))
        : Task.FromResult(BdFormSchema.FromJson(
            $$"""{"id":"form_1","slug":"contact","name":"Contact","fields":{{fields}},"settings":{{settings}},"actions":[]}"""));

    public Task<BdSubmitResult> SubmitAsync(string form, BdSubmission submission, CancellationToken cancel = default)
    {
        Submissions.Add(submission);
        var body = BdJson.Parse(Answer.Body);
        return Task.FromResult<BdSubmitResult>(Answer.Status < 300
            ? new BdSubmitSuccess(body["submissionId"]?.StringValue, false, body)
            : BdPackageFormsBackend.Failure(Answer.Status, body));
    }

    public Task<BdUploadedFile> UploadAsync(string form, string fieldId, BdPickedFile file, CancellationToken cancel = default)
    {
        if (FailUploads) return Task.FromException<BdUploadedFile>(new BdFormsException(500, "Upload failed."));
        Uploads.Add(file.Name);
        return Task.FromResult(new BdUploadedFile(
            $"s/{file.Name}", $"https://cdn.example.com/{file.Name}", file.Name, file.MimeType, file.Size));
    }

    public Task<IReadOnlyList<string>> ScheduleSlotsAsync(
        string form, string fieldId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<string>>(["2026-11-24T15:00:00Z", "2026-11-24T16:00:00Z", "2026-11-25T15:00:00Z"]);

    public Task<BdPaymentIntent> PaymentIntentAsync(string form, string fieldId, CancellationToken cancel = default) =>
        Task.FromResult(new BdPaymentIntent("card_on_file", "cs", "seti_1", "pk", "acct"));

    public Task<IReadOnlyList<BdCollectionOption>> CollectionOptionsAsync(
        string form, string fieldId, CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<BdCollectionOption>>(
        [
            new("r1", "Gold", Match: new Dictionary<string, string> { ["tier"] = "premium" }),
            new("r2", "Basic", Match: new Dictionary<string, string> { ["tier"] = "standard" }),
        ]);
}
