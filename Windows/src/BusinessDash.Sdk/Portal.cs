using System.Text.Json;
using System.Text.Json.Nodes;

namespace BusinessDash;

/// <summary>
/// The customer portal, and the notification settings that go with it. Every call
/// is for one signed-in customer: without their session token the answers are
/// empty, not errors.
/// </summary>
/// <remarks>
/// A customer can buy from several businesses on BusinessDash. The organization id
/// says whose records to read; the server still checks the customer belongs to it.
/// Notification settings are kept per business, so muting one doesn't mute the
/// others. Open one portal per business from <see cref="OtherOrgsAsync"/>.
/// </remarks>
public sealed class PortalResource
{
    private readonly BdClient _client;
    private readonly Dictionary<string, string> _headers;

    internal PortalResource(BdClient client, string sessionToken, string? organizationId)
    {
        _client = client;
        _headers = new() { ["X-BD-Session-Token"] = sessionToken };
        if (organizationId is not null) _headers["X-BD-Customer-Portal-Org"] = organizationId;
    }

    private static string Segment(string value) => Uri.EscapeDataString(value);

    private Task<JsonElement> Get(string path, CancellationToken cancel, string? key = null, string? value = null) =>
        _client.GetAsync<JsonElement>(
            path, key is null ? null : new Dictionary<string, string?> { [key] = value }, _headers, cancel);

    private Task<JsonElement> Post(string path, object? body, CancellationToken cancel) =>
        _client.PostAsync<JsonElement>(path, body, _headers, cancel);

    /// <summary>The business's branding, and which portal features are on.</summary>
    public Task<JsonElement> ContextAsync(CancellationToken cancel = default) =>
        Get("customer-portal/context", cancel);

    /// <summary>Jobs, quotes, invoices and orders in one answer. See <see cref="CustomerWork.From"/>.</summary>
    public Task<JsonElement> WorkAsync(CancellationToken cancel = default) => Get("customer-portal/work", cancel);

    public Task<JsonElement> ProfileAsync(CancellationToken cancel = default) =>
        Get("customer-portal/profile", cancel);

    /// <summary>The other businesses this customer belongs to.</summary>
    public Task<JsonElement> OtherOrgsAsync(CancellationToken cancel = default) =>
        Get("customer-portal/other-orgs", cancel);

    public Task<JsonElement> OrdersAsync(int? limit = null, CancellationToken cancel = default) =>
        Get("customer-portal/orders", cancel, "limit", limit?.ToString());

    public Task<JsonElement> OrderAsync(string id, CancellationToken cancel = default) =>
        Get($"customer-portal/orders/{Segment(id)}", cancel);

    /// <summary><paramref name="unpaid"/> goes by the balance, not the status.</summary>
    public Task<JsonElement> InvoicesAsync(bool unpaid = false, CancellationToken cancel = default) =>
        Get("customer-portal/invoices", cancel, "unpaid", unpaid ? "1" : null);

    public Task<JsonElement> QuotesAsync(string? status = null, CancellationToken cancel = default) =>
        Get("customer-portal/quotes", cancel, "status", status);

    public Task<JsonElement> ContractsAsync(string? status = null, CancellationToken cancel = default) =>
        Get("customer-portal/contracts", cancel, "status", status);

    public Task<JsonElement> ShipmentsAsync(bool active = false, CancellationToken cancel = default) =>
        Get("customer-portal/shipments", cancel, "active", active ? "1" : null);

    // ── Notification settings ───────────────────────────────────────────────

    /// <summary>This business's settings, with the categories and channels needed to draw them.</summary>
    public Task<JsonElement> NotificationPreferencesAsync(CancellationToken cancel = default) =>
        Get("customer-portal/notification-preferences", cancel);

    /// <summary>
    /// Change some settings: <c>{ marketing: { email: false } }</c> changes only
    /// that one. Show the answer, which is the whole saved set, not what you sent.
    /// </summary>
    public Task<JsonElement> UpdateNotificationPreferencesAsync(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>> preferences,
        CancellationToken cancel = default) =>
        Post("customer-portal/notification-preferences", new { preferences }, cancel);

    /// <summary>
    /// Which order and shipping updates (<c>order.shipped</c>,
    /// <c>order.delivered</c>, …) reach the customer by app, email, text or
    /// webhook, and where they go. Texts go only to a verified number, so read
    /// <c>smsEvents</c> with <c>phoneVerified</c>. Always this site's business.
    /// </summary>
    public Task<JsonElement> ShippingNotificationPreferencesAsync(CancellationToken cancel = default) =>
        Get("notifications/preferences", cancel);

    /// <summary>
    /// Pass only what changes. For the address, number, URL and secret,
    /// <see cref="SettingChange.Set"/> replaces, <see cref="SettingChange.Clear"/>
    /// removes, and null leaves what's saved. A new phone number needs
    /// <see cref="StartPhoneVerificationAsync"/> before texts go to it.
    /// </summary>
    public Task<JsonElement> UpdateShippingNotificationPreferencesAsync(
        IReadOnlyDictionary<string, bool>? inAppEvents = null,
        IReadOnlyDictionary<string, bool>? emailEvents = null,
        IReadOnlyDictionary<string, bool>? smsEvents = null,
        IReadOnlyDictionary<string, bool>? webhookEvents = null,
        SettingChange? emailAddress = null,
        SettingChange? phoneNumber = null,
        SettingChange? webhookUrl = null,
        SettingChange? webhookSigningSecret = null,
        CancellationToken cancel = default)
    {
        // A JsonObject, because it keeps the null that clears a field.
        var body = new JsonObject();
        void Events(string key, IReadOnlyDictionary<string, bool>? events)
        {
            if (events is null) return;
            body[key] = new JsonObject(events.Select(pair =>
                KeyValuePair.Create(pair.Key, (JsonNode?)JsonValue.Create(pair.Value))));
        }

        void Change(string key, SettingChange? change)
        {
            if (change is not null) body[key] = change.Value;
        }

        Events("inAppEvents", inAppEvents);
        Events("emailEvents", emailEvents);
        Events("smsEvents", smsEvents);
        Events("webhookEvents", webhookEvents);
        Change("emailAddress", emailAddress);
        Change("phoneNumber", phoneNumber);
        Change("webhookUrl", webhookUrl);
        Change("webhookSigningSecret", webhookSigningSecret);
        return _client.PatchAsync<JsonElement>("notifications/preferences", body, _headers, cancel);
    }

    /// <summary>
    /// Send a link (<c>email</c>, good for 15 minutes) or a 6-digit code
    /// (<c>phone</c>, 5 minutes). Nothing goes to an address or number until its
    /// owner confirms it.
    /// </summary>
    public Task<JsonElement> StartVerificationAsync(
        string kind, string destination, CancellationToken cancel = default) =>
        Post("notifications/preferences/verify", new { kind, destination }, cancel);

    public Task<JsonElement> StartEmailVerificationAsync(string destination, CancellationToken cancel = default) =>
        StartVerificationAsync("email", destination, cancel);

    public Task<JsonElement> StartPhoneVerificationAsync(string destination, CancellationToken cancel = default) =>
        StartVerificationAsync("phone", destination, cancel);

    /// <summary>Use the token from the email link, or the code from the text.</summary>
    public Task<JsonElement> ConfirmVerificationAsync(string token, CancellationToken cancel = default) =>
        Post("notifications/preferences/verify/confirm", new { token }, cancel);

    // ── Invitations, dispatch ───────────────────────────────────────────────

    /// <summary>
    /// Send a customer-portal invitation again. The old link stops working, which
    /// is the fix when it went to the wrong address. One a minute per invitation
    /// (429 with a wait); refused for one that was revoked or fully used.
    /// </summary>
    public Task<JsonElement> ResendCustomerInviteAsync(
        string inviteId, int? expiresInDays = null, CancellationToken cancel = default) =>
        Post($"customer-invites/{Segment(inviteId)}/resend", new { expiresInDays }, cancel);

    /// <summary>
    /// Is anyone on the way? <c>dispatchStatus</c> is for the whole job, and each
    /// assignment has its own. The job is <c>completed</c> only when the last
    /// person finishes, so don't work it out from the assignments.
    /// </summary>
    public Task<JsonElement> DispatchStatusAsync(string jobId, CancellationToken cancel = default) =>
        Get($"customer-portal/jobs/{Segment(jobId)}/eta", cancel);

    // ── Plan ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The customer's plan and what's on sale. Go by <c>hasAccess</c>, never
    /// <c>status</c>: a cancelled plan keeps its access until the paid period
    /// ends. See <see cref="PlanSummary.From"/>.
    /// </summary>
    public Task<JsonElement> SubscriptionAsync(CancellationToken cancel = default) =>
        Get("customer-portal/subscription", cancel);

    /// <summary>Stop the plan renewing. The customer keeps it until <c>accessUntil</c>.</summary>
    public Task<JsonElement> CancelSubscriptionAsync(CancellationToken cancel = default) =>
        Post("customer-portal/subscription/cancel", new { resume = false }, cancel);

    /// <summary>Undo a cancellation that hasn't taken effect yet.</summary>
    public Task<JsonElement> ResumeSubscriptionAsync(CancellationToken cancel = default) =>
        Post("customer-portal/subscription/cancel", new { resume = true }, cancel);

    /// <summary>What the plan includes. When <c>entitled</c> is false these are locked previews.</summary>
    public Task<JsonElement> SubscriberContentAsync(int? limit = null, CancellationToken cancel = default) =>
        Get("customer-portal/subscription/content", cancel, "limit", limit?.ToString());

    /// <summary>
    /// Write a review of the business as this customer. It waits for approval;
    /// show <see cref="Reviews.Sent"/>. Check it with <see cref="Reviews.Check"/> first.
    /// </summary>
    public Task<JsonElement> SubmitReviewAsync(ReviewInput review, CancellationToken cancel = default) =>
        Post("customer-portal/reviews", review, cancel);
}

/// <summary>For a saved address, number, URL or secret: a new value, or nothing.</summary>
public sealed record SettingChange
{
    private SettingChange(string? value) => Value = value;

    internal string? Value { get; }

    public static SettingChange Clear { get; } = new((string?)null);

    public static SettingChange Set(string value) => new(value);
}

public static class PortalExtensions
{
    /// <summary>
    /// The portal of the signed-in customer. Pass an <paramref name="organizationId"/>
    /// from <see cref="PortalResource.OtherOrgsAsync"/> for another business's data.
    /// </summary>
    public static PortalResource Portal(this BdClient client, string sessionToken, string? organizationId = null) =>
        new(client, sessionToken, organizationId);
}
