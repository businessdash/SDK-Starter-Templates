using System.Text.Json;

namespace BusinessDash;

/// <summary>
/// Booking and conference calls. The person who booked acts with a signed token
/// from their confirmation email; staff act with the API key. Both sides are
/// told either way, and the booking records who made the change.
/// </summary>
/// <remarks>
/// <para>A confirmed booking gives three tokens (manage, reschedule, cancel), so a
/// cancel link can't also move the booking.</para>
/// <para>Moving a booking makes a new conference link. Read <c>conferenceLink</c>
/// from the answer; the old one opens an empty room.</para>
/// </remarks>
public sealed class SchedulingResource
{
    private readonly BdClient _client;
    private readonly string _siteId;

    internal SchedulingResource(BdClient client, string siteId) => (_client, _siteId) = (client, siteId);

    private static string Segment(string value) => Uri.EscapeDataString(value);

    private string Path(string suffix) => $"sites/{Segment(_siteId)}/scheduling/{suffix}";

    /// <summary>What the business offers to book.</summary>
    public Task<JsonElement> EventTypesAsync(CancellationToken cancel = default) =>
        _client.GetAsync<JsonElement>(Path("event-types"), cancel: cancel);

    /// <summary>One event type, plus the questions asked when booking it.</summary>
    public Task<JsonElement> EventTypeAsync(string slug, CancellationToken cancel = default) =>
        _client.GetAsync<JsonElement>(Path($"event-types/{Segment(slug)}"), cancel: cancel);

    /// <summary>
    /// Free times between two dates. Ask for the days you're about to show, not
    /// the whole month: every host's calendar is read, so a wide range is slow.
    /// </summary>
    public Task<JsonElement> AvailableSlotsAsync(
        string slug, string from, string to, CancellationToken cancel = default) =>
        _client.GetAsync<JsonElement>(
            Path($"event-types/{Segment(slug)}/slots"),
            new Dictionary<string, string?> { ["from"] = from, ["to"] = to },
            cancel: cancel);

    /// <summary>
    /// Book a time. The answer is <c>pending</c>, not <c>confirmed</c>, when staff
    /// have to accept it first: say "requested" then.
    /// </summary>
    public Task<JsonElement> BookAsync(object input, CancellationToken cancel = default) =>
        _client.PostAsync<JsonElement>(Path("bookings"), input, cancel: cancel);

    /// <summary>Read a booking with one of its signed tokens.</summary>
    public Task<JsonElement> BookingAsync(string token, string type = "manage", CancellationToken cancel = default) =>
        _client.GetAsync<JsonElement>(
            Path($"bookings/by-token/{Segment(token)}"),
            new Dictionary<string, string?> { ["type"] = type },
            cancel: cancel);

    /// <summary>Move a booking as the person who booked it, with their reschedule token.</summary>
    public Task<JsonElement> RescheduleAsync(
        string token, string newStartAt, string? reason = null, CancellationToken cancel = default) =>
        _client.PostAsync<JsonElement>(
            Path($"bookings/by-token/{Segment(token)}"),
            new { action = "reschedule", newStartAt, reason },
            cancel: cancel);

    /// <summary>Cancel a booking as the person who booked it, with their cancel token. The hosts see the reason.</summary>
    public Task<JsonElement> CancelAsync(string token, string? reason = null, CancellationToken cancel = default) =>
        _client.PostAsync<JsonElement>(
            Path($"bookings/by-token/{Segment(token)}"), new { action = "cancel", reason }, cancel: cancel);

    /// <summary>Move a booking as staff. <paramref name="actorUserId"/> records who moved it.</summary>
    public Task<JsonElement> RescheduleAsStaffAsync(
        string bookingId,
        string newStartAt,
        string? reason = null,
        string? actorUserId = null,
        CancellationToken cancel = default) =>
        _client.PostAsync<JsonElement>(
            Path($"bookings/{Segment(bookingId)}/manage"),
            new { action = "reschedule", newStartAt, reason, actorUserId },
            cancel: cancel);

    /// <summary>Cancel a booking as staff. The person who booked and every host are told.</summary>
    public Task<JsonElement> CancelAsStaffAsync(
        string bookingId, string? reason = null, string? actorUserId = null, CancellationToken cancel = default) =>
        _client.PostAsync<JsonElement>(
            Path($"bookings/{Segment(bookingId)}/manage"),
            new { action = "cancel", reason, actorUserId },
            cancel: cancel);
}

public static class SchedulingExtensions
{
    /// <summary>Booking for <paramref name="siteId"/>, or for the client's own site.</summary>
    public static SchedulingResource Scheduling(this BdClient client, string? siteId = null) =>
        new(client, siteId ?? client.SiteId);
}
