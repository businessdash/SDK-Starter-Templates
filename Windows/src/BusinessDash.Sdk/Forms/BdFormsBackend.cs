namespace BusinessDash.Forms;

/// <summary>
/// Where a form comes from and where it goes. The default is
/// <see cref="BdPackageFormsBackend"/> (BD's Package API with a publishable
/// key), but an app can supply its own (a proxy through its server, a test
/// double, a form bundled offline) without touching the renderer.
/// </summary>
/// <remarks>
/// Everything but <see cref="SubmitAsync"/> throws a <see cref="BdException"/>
/// when it can't answer. A submit's outcome, a refusal included, is its result.
/// </remarks>
public interface IBdFormsBackend
{
    Task<BdFormSchema> SchemaAsync(string form, CancellationToken cancel = default);

    Task<BdSubmitResult> SubmitAsync(string form, BdSubmission submission, CancellationToken cancel = default);

    Task<BdUploadedFile> UploadAsync(string form, string fieldId, BdPickedFile file, CancellationToken cancel = default);

    /// <summary>Open booking start times, as ISO instants, between two times.</summary>
    Task<IReadOnlyList<string>> ScheduleSlotsAsync(
        string form, string fieldId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancel = default);

    Task<BdPaymentIntent> PaymentIntentAsync(string form, string fieldId, CancellationToken cancel = default);

    Task<IReadOnlyList<BdCollectionOption>> CollectionOptionsAsync(string form, string fieldId, CancellationToken cancel = default);
}

/// <summary>What goes over the wire on submit.</summary>
/// <param name="DryRun">Validate on the server without saving, notifying, or running actions.</param>
public sealed record BdSubmission(
    IReadOnlyDictionary<string, BdJson> Data,
    string? SubmitterEmail = null,
    string? SubmitterName = null,
    bool? DryRun = null,
    string? Source = null,
    string? Referrer = null,
    IReadOnlyDictionary<string, BdJson>? Metadata = null)
{
    /// <summary>The request body. Absent options are left out, not sent as null.</summary>
    public BdJson ToJson()
    {
        var body = new List<(string, BdJson)> { ("data", new BdJson.Obj(Data)) };
        if (SubmitterEmail is not null) body.Add(("submitterEmail", SubmitterEmail));
        if (SubmitterName is not null) body.Add(("submitterName", SubmitterName));
        if (DryRun is { } dryRun) body.Add(("dryRun", dryRun));
        if (Source is not null) body.Add(("source", Source));
        if (Referrer is not null) body.Add(("referrer", Referrer));
        if (Metadata is not null) body.Add(("metadata", new BdJson.Obj(Metadata)));
        return BdJson.Object(body);
    }
}

/// <summary>A file the visitor picked, held in memory until submit uploads it.</summary>
public sealed class BdPickedFile(byte[] data, string name, string mimeType)
{
    public byte[] Data { get; } = data;
    public string Name { get; } = name;
    public string MimeType { get; } = mimeType;
    public long Size => Data.LongLength;
}

/// <summary>A file stored by BD: the value a <c>file_upload</c> field submits.</summary>
public sealed record BdUploadedFile(string StorageId, string Url, string Name, string MimeType, long Size)
{
    internal BdJson ToJson() => BdJson.Object(
        ("storageId", StorageId), ("url", Url), ("name", Name), ("mimeType", MimeType), ("size", Size));
}

/// <param name="Mode"><c>card_on_file</c> (a SetupIntent) or <c>deposit</c> (a PaymentIntent).</param>
/// <param name="PublishableKey">The platform's Stripe publishable key.</param>
/// <param name="ConnectedAccountId">The business's connected account: open Stripe with it.</param>
public sealed record BdPaymentIntent(
    string Mode, string ClientSecret, string IntentId, string PublishableKey, string ConnectedAccountId);

/// <summary>
/// One live option of a <c>collection_select</c>: a record from the
/// business's collection, with the columns its conditions compare.
/// </summary>
public sealed record BdCollectionOption(
    string Value, string Label, string? Image = null, IReadOnlyDictionary<string, string>? Match = null);

/// <param name="Reason"><c>required</c>, <c>type</c>, <c>format</c>, <c>min</c>, <c>max</c>, <c>options</c>, …</param>
public sealed record BdFormIssue(string FieldId, string Label, string Reason, string Message);

/// <summary>How a submit ended: <see cref="BdSubmitSuccess"/> or <see cref="BdSubmitFailure"/>.</summary>
public abstract record BdSubmitResult
{
    private protected BdSubmitResult()
    {
    }

    public bool IsSuccess => this is BdSubmitSuccess;
}

/// <param name="Body">The whole response body, for anything the server adds.</param>
public sealed record BdSubmitSuccess(string? SubmissionId, bool DryRun, BdJson Body) : BdSubmitResult;

/// <param name="Status">The HTTP status, or 0 when nothing was sent or nothing came back.</param>
public sealed record BdSubmitFailure(
    int Status, BdSubmitFailureReason Reason, string Message, IReadOnlyList<BdFormIssue> Issues) : BdSubmitResult;

public enum BdSubmitFailureReason
{
    ClientValidationFailed,
    ValidationFailed,
    Unauthorized,
    Forbidden,
    PlanRequired,
    PaymentRequired,
    ServiceSuspended,
    RateLimited,
    NotFound,
    InvalidRequest,
    ServerError,
    NetworkError,
}

/// <summary>
/// A form or quiz request BD refused. The message is fit to show.
/// <see cref="Status"/> is 0 when there was no answer.
/// </summary>
public sealed class BdFormsException(int status, string message, Exception? inner = null) : BdException(message, inner)
{
    public int Status { get; } = status;
}
