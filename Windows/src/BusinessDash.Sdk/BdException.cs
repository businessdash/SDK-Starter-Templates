using System.Text.Json;

namespace BusinessDash;

/// <summary>Why a BusinessDash call failed.</summary>
public abstract class BdException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>
    /// True when the business's plan has lapsed or been suspended, not when the
    /// network blinked. Screens that want their own notice for that check this;
    /// the rest fall back to local content.
    /// </summary>
    public virtual bool IsUnavailable => false;
}

/// <summary>
/// A non-2xx answer. <see cref="Code"/> is the platform's <c>error</c>
/// (<c>session_token_invalid</c>, <c>storage_limit_reached</c>, …), for telling
/// apart failures that share a status.
/// </summary>
public sealed class BdHttpException(int status, string path, string? message = null, string? code = null)
    : BdException(message ?? $"BD request to {path} failed with status {status}.")
{
    public int Status { get; } = status;
    public string Path { get; } = path;
    public string? Code { get; } = code;
}

/// <summary>
/// The business's billing gate refused to answer. Writes say so with a 402.
/// Reads say so with a <b>200</b> whose body is
/// <c>{ available: false, reason, upgradeUrl, message }</c>, so a cached answer
/// can't break a page. A client that only checks the status shows an empty
/// screen and never notices; <see cref="BdClient"/> turns both into this.
/// </summary>
public sealed class BdAccessRejectedException(AccessRejectionReason reason, string? upgradeUrl, string message)
    : BdException(message)
{
    public AccessRejectionReason Reason { get; } = reason;
    public string? UpgradeUrl { get; } = upgradeUrl;

    public override bool IsUnavailable =>
        Reason is AccessRejectionReason.PaymentRequired or AccessRejectionReason.ServiceSuspended;
}

/// <summary>The answer wasn't the shape this call expects.</summary>
public sealed class BdDecodingException(string path, JsonException inner)
    : BdException($"Could not decode the BD response for {path}: {inner.Message}", inner)
{
    public string Path { get; } = path;
}

/// <summary>No answer at all: offline, a timeout, a wrong host.</summary>
public sealed class BdTransportException(Exception inner)
    : BdException($"Could not reach BD: {inner.Message}", inner);

public enum AccessRejectionReason
{
    PlanRequired,
    PaymentRequired,
    ServiceSuspended,
}
