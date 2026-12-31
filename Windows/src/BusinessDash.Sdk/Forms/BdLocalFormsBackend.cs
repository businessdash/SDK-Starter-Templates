namespace BusinessDash.Forms;

/// <summary>
/// A form that ships inside the app and answers itself, for a demo or a
/// preview with no BusinessDash account. A submit is checked like any other
/// and then goes nowhere.
/// </summary>
public sealed class BdLocalFormsBackend(BdFormSchema schema) : IBdFormsBackend
{
    public Task<BdFormSchema> SchemaAsync(string form, CancellationToken cancel = default) => Task.FromResult(schema);

    public Task<BdSubmitResult> SubmitAsync(string form, BdSubmission submission, CancellationToken cancel = default) =>
        Task.FromResult<BdSubmitResult>(new BdSubmitSuccess($"demo-{Guid.NewGuid()}", DryRun: true, BdJson.EmptyObject));

    public Task<BdUploadedFile> UploadAsync(string form, string fieldId, BdPickedFile file, CancellationToken cancel = default) =>
        Task.FromResult(new BdUploadedFile($"demo/{file.Name}", $"https://example.com/{Uri.EscapeDataString(file.Name)}", file.Name, file.MimeType, file.Size));

    public Task<IReadOnlyList<string>> ScheduleSlotsAsync(
        string form, string fieldId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<BdPaymentIntent> PaymentIntentAsync(string form, string fieldId, CancellationToken cancel = default) =>
        Task.FromException<BdPaymentIntent>(new BdFormsException(0, "The sample form doesn't take cards."));

    public Task<IReadOnlyList<BdCollectionOption>> CollectionOptionsAsync(
        string form, string fieldId, CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<BdCollectionOption>>([]);
}
