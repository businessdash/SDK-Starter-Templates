using System.Net.Http.Headers;

namespace BusinessDash.Forms;

/// <summary>BD's Package API, through a <see cref="BdClient"/> and its publishable key.</summary>
public sealed class BdPackageFormsBackend : IBdFormsBackend
{
    private readonly FormsTransport _transport;
    private readonly HttpClient _storage;

    /// <param name="sessionToken">
    /// The signed-in customer's token. A form that offers records only customers
    /// may see needs it; the rest of a form works without one.
    /// </param>
    /// <param name="uploads">Carries files to storage. Tests pass their own; the app leaves it out.</param>
    public BdPackageFormsBackend(BdClient client, string? sessionToken = null, HttpMessageHandler? uploads = null)
    {
        _transport = new FormsTransport(client, sessionToken);
        _storage = uploads is null ? SharedStorage : new HttpClient(uploads, disposeHandler: false);
    }

    /// <summary>Set it when the customer signs in or out: what's typed in an open form stays.</summary>
    public string? SessionToken
    {
        get => _transport.SessionToken;
        set => _transport.SessionToken = value;
    }

    // Long enough for a big file on a slow line.
    private static readonly HttpClient SharedStorage = new() { Timeout = TimeSpan.FromMinutes(15) };

    // The slug is one segment, even with a "/" in it (encodeURIComponent).
    private static string Path(string form, string? suffix = null) =>
        $"forms/{Uri.EscapeDataString(form)}{(suffix is null ? "" : "/" + suffix)}";

    public async Task<BdFormSchema> SchemaAsync(string form, CancellationToken cancel = default)
    {
        var reply = await _transport.SendAsync(HttpMethod.Get, Path(form), cancel: cancel).ConfigureAwait(false);
        return BdFormSchema.FromJson(reply.Required());
    }

    public async Task<BdSubmitResult> SubmitAsync(string form, BdSubmission submission, CancellationToken cancel = default)
    {
        FormsReply reply;
        try
        {
            reply = await _transport
                .SendAsync(HttpMethod.Post, Path(form), submission.ToJson(), cancel: cancel)
                .ConfigureAwait(false);
        }
        catch (BdTransportException error)
        {
            return new BdSubmitFailure(0, BdSubmitFailureReason.NetworkError, error.Message, []);
        }

        var body = reply.Body as BdJson.Obj ?? BdJson.EmptyObject;
        return reply.Ok
            ? new BdSubmitSuccess(body["submissionId"]?.StringValue, body["dryRun"] == BdJson.True, body)
            : Failure(reply.Status, body);
    }

    private sealed record Presign(string UploadUrl, string StorageId, string PublicUrl);

    public async Task<BdUploadedFile> UploadAsync(
        string form, string fieldId, BdPickedFile file, CancellationToken cancel = default)
    {
        var asked = BdJson.Object(
            ("fieldId", fieldId), ("filename", file.Name), ("contentType", file.MimeType), ("sizeBytes", file.Size));
        var reply = await _transport
            .SendAsync(HttpMethod.Post, Path(form, "upload-url"), asked, cancel: cancel)
            .ConfigureAwait(false);
        var presign = reply.Read<Presign>();

        // The presigned URL carries its own authorization: no key.
        using var content = new ByteArrayContent(file.Data);
        content.Headers.ContentType = MediaTypeHeaderValue.TryParse(file.MimeType, out var type)
            ? type
            : new MediaTypeHeaderValue("application/octet-stream");
        try
        {
            using var put = await _storage.PutAsync(presign.UploadUrl, content, cancel).ConfigureAwait(false);
            if (!put.IsSuccessStatusCode)
            {
                throw new BdFormsException((int)put.StatusCode, $"Uploading {file.Name} failed ({(int)put.StatusCode}).");
            }
        }
        catch (Exception error) when (!cancel.IsCancellationRequested
            && error is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
        {
            throw new BdFormsException(0, $"Couldn't upload {file.Name}.", error);
        }

        return new BdUploadedFile(presign.StorageId, presign.PublicUrl, file.Name, file.MimeType, file.Size);
    }

    private sealed record Slot(string StartAt);

    private sealed record Slots(IReadOnlyList<Slot> Items)
    {
        [System.Text.Json.Serialization.JsonPropertyName("slots")]
        public IReadOnlyList<Slot> Items { get; init; } = Items;
    }

    public async Task<IReadOnlyList<string>> ScheduleSlotsAsync(
        string form, string fieldId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancel = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["fieldId"] = fieldId,
            ["from"] = BdDates.IsoString(from.ToUnixTimeMilliseconds()),
            ["to"] = BdDates.IsoString(to.ToUnixTimeMilliseconds()),
        };
        var reply = await _transport
            .SendAsync(HttpMethod.Get, Path(form, "schedule-slots"), query: query, cancel: cancel)
            .ConfigureAwait(false);
        return reply.Read<Slots>().Items.Select(slot => slot.StartAt).ToList();
    }

    public async Task<BdPaymentIntent> PaymentIntentAsync(string form, string fieldId, CancellationToken cancel = default)
    {
        var reply = await _transport
            .SendAsync(HttpMethod.Post, Path(form, "payment-intent"), BdJson.Object(("fieldId", fieldId)), cancel: cancel)
            .ConfigureAwait(false);
        return reply.Read<BdPaymentIntent>();
    }

    private sealed record Records(IReadOnlyList<BdCollectionOption> Options);

    public async Task<IReadOnlyList<BdCollectionOption>> CollectionOptionsAsync(
        string form, string fieldId, CancellationToken cancel = default)
    {
        var query = new Dictionary<string, string?> { ["fieldId"] = fieldId };
        var reply = await _transport
            .SendAsync(HttpMethod.Get, Path(form, "collection-options"), query: query, cancel: cancel)
            .ConfigureAwait(false);
        return reply.Read<Records>().Options;
    }

    /// <summary>
    /// Map a non-2xx response the way the JS SDK does, so the same server
    /// answer becomes the same reason in every language.
    /// </summary>
    public static BdSubmitFailure Failure(int status, BdJson body)
    {
        var issues = (body["issues"]?.ArrayValue ?? []).Select(raw =>
        {
            var id = raw["id"]?.StringValue ?? raw["fieldId"]?.StringValue ?? "";
            var label = raw["label"]?.StringValue ?? (id.Length > 0 ? id : "field");
            var why = raw["reason"]?.StringValue ?? "type";
            return new BdFormIssue(id, label, why, raw["message"]?.StringValue ?? BdFormMessages.Message(why, label, null));
        }).ToList();
        var reason = status switch
        {
            401 => BdSubmitFailureReason.Unauthorized,
            403 => BdSubmitFailureReason.Forbidden,
            402 => body["reason"]?.StringValue switch
            {
                "payment_required" => BdSubmitFailureReason.PaymentRequired,
                "service_suspended" => BdSubmitFailureReason.ServiceSuspended,
                _ => BdSubmitFailureReason.PlanRequired,
            },
            404 => BdSubmitFailureReason.NotFound,
            429 => BdSubmitFailureReason.RateLimited,
            400 or 422 when issues.Count > 0 || body["error"]?.StringValue == "validation_failed" =>
                BdSubmitFailureReason.ValidationFailed,
            400 or 422 => BdSubmitFailureReason.InvalidRequest,
            _ => BdSubmitFailureReason.ServerError,
        };
        var message = body["message"]?.StringValue is { Length: > 0 } text ? text : $"Submission failed ({status}).";
        return new BdSubmitFailure(status, reason, message, issues);
    }
}
