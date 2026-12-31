using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BusinessDash;

/// <summary>What "cover the fees" is worked out from: a percentage in basis points, and fixed cents.</summary>
public sealed record DonationCoverFee
{
    public required int RateBps { get; init; }
    public required int FixedCents { get; init; }
}

/// <summary>The business's giving page. Every amount is <b>integer cents</b>.</summary>
public sealed record DonationPage
{
    public required string OrgName { get; init; }
    public string? AvatarUrl { get; init; }

    /// <summary>The brand colour (hex), for the donate button.</summary>
    public string? AccentColor { get; init; }
    public required string Title { get; init; }
    public string? Appeal { get; init; }
    public IReadOnlyList<int> PresetAmountsCents { get; init; } = [];
    public IReadOnlyList<int> MonthlyPresetAmountsCents { get; init; } = [];
    public required bool AllowOneTime { get; init; }
    public required bool AllowMonthly { get; init; }

    /// <summary><c>one_time</c> or <c>monthly</c>.</summary>
    public required string DefaultFrequency { get; init; }
    public required int MinAmountCents { get; init; }
    public required int MaxAmountCents { get; init; }

    /// <summary>Lower-case, such as <c>usd</c>.</summary>
    public required string Currency { get; init; }
    public required bool OfferCoverFees { get; init; }
    public int? PlatformFeeBps { get; init; }
    public required DonationCoverFee CoverFee { get; init; }
    public string? ThankYouMessage { get; init; }

    /// <summary>True only for a registered 501(c)(3) that has entered its EIN.</summary>
    public required bool IsTaxDeductible { get; init; }

    /// <summary>The receipt's sentence about tax. Show it word for word near the donate button.</summary>
    public required string TaxStatement { get; init; }

    /// <summary><c>disabled</c>, <c>payments_not_ready</c>, or null when gifts can be taken.</summary>
    public string? Unavailable { get; init; }

    /// <summary>The give page BusinessDash hosts, when the business has a site.</summary>
    public string? HostedUrl { get; init; }

    [JsonIgnore]
    public bool IsAcceptingGifts => Unavailable is null;

    /// <summary>What "cover the fees" adds to a gift: the cents checkout charges.</summary>
    public int CoverFeeCents(int amountCents) =>
        Donations.CoverFeeCents(amountCents, CoverFee.RateBps, CoverFee.FixedCents);
}

public sealed record DonationDonor(string Name, string Email);

public sealed record DonationCheckoutInput
{
    /// <summary>The gift, in cents, before any fee the donor covers.</summary>
    public required int AmountCents { get; init; }

    /// <summary><c>one_time</c> or <c>monthly</c>.</summary>
    public required string Frequency { get; init; }
    public required DonationDonor Donor { get; init; }
    public bool? CoverFees { get; init; }
    public string? Message { get; init; }

    /// <summary>On one of the business's verified domains. Leave both out for the hosted page.</summary>
    public string? SuccessUrl { get; init; }
    public string? CancelUrl { get; init; }
}

public sealed record DonationCheckout
{
    /// <summary>Stripe's checkout. Open it in the browser.</summary>
    public required string Url { get; init; }
    public required string Frequency { get; init; }
    public required int AmountCents { get; init; }
    public required int CoveredFeeCents { get; init; }

    /// <summary>What the donor is charged (each month, for monthly gifts).</summary>
    public required int TotalAmountCents { get; init; }
    public required string Currency { get; init; }
}

/// <summary>
/// Who is managing gifts: the <c>bd_donor_token</c> from the private link
/// BusinessDash emails the donor, or a signed-in customer's session, matched by
/// their account's email.
/// </summary>
public sealed record DonorAuth
{
    private DonorAuth(string header, string token) => Headers = new Dictionary<string, string> { [header] = token };

    internal IReadOnlyDictionary<string, string> Headers { get; }

    public static DonorAuth ManageToken(string token) => new("x-bd-donor-token", token);

    public static DonorAuth Session(string sessionToken) => new("x-bd-session", sessionToken);
}

/// <summary>Set while a gift is paused.</summary>
public sealed record RecurringGiftPause
{
    public required string Since { get; init; }

    /// <summary>The first gift after the pause, or null until the donor resumes.</summary>
    public string? ResumesOn { get; init; }
}

/// <summary>One of the donor's monthly gifts. Dates are ISO strings.</summary>
public sealed record RecurringGift
{
    public required string Id { get; init; }

    /// <summary><c>active</c>, <c>paused</c>, <c>past_due</c> (Stripe is retrying a failed payment) or <c>ended</c>.</summary>
    public required string Status { get; init; }
    public required int AmountCents { get; init; }
    public required int CoveredFeeCents { get; init; }

    /// <summary>Charged each month, with any fee the donor covers.</summary>
    public required int TotalAmountCents { get; init; }
    public required string Currency { get; init; }

    /// <summary>The next charge; null once ended, or while paused until resumed.</summary>
    public string? NextGiftAt { get; init; }
    public RecurringGiftPause? Pause { get; init; }
    public required string StartedAt { get; init; }
    public string? EndedAt { get; init; }

    [JsonIgnore]
    public bool IsLive => Status != "ended";
}

public sealed record RecurringGiftList
{
    public required IReadOnlyList<RecurringGift> Gifts { get; init; }
}

public sealed record ManageLinkSent
{
    public required bool Sent { get; init; }
}

public static class Donations
{
    /// <summary>
    /// <c>ceil((amount + fixed) * 10000 / (10000 - rateBps)) - amount</c>, the
    /// platform's own formula, to the same cent.
    /// </summary>
    public static int CoverFeeCents(int amountCents, int rateBps, int fixedCents)
    {
        if (amountCents <= 0 || rateBps >= 10_000) return 0;
        var numerator = ((long)amountCents + fixedCents) * 10_000L;
        return (int)Math.Ceiling((double)numerator / (10_000 - rateBps)) - amountCents;
    }

    /// <summary>The giving page. Check <see cref="DonationPage.IsAcceptingGifts"/> before showing a form.</summary>
    public static Task<DonationPage> DonationPageAsync(this BdClient client, CancellationToken cancel = default) =>
        client.GetAsync<DonationPage>("donations", cancel: cancel);

    /// <summary>
    /// Start a one-time or monthly gift and get Stripe's checkout address.
    /// BusinessDash records the gift, adds the donor as a contact and emails the
    /// receipt once Stripe confirms.
    /// </summary>
    /// <exception cref="BdHttpException">409 (<c>donations_unavailable</c>) when
    /// giving is off or payments aren't ready; 400 when the amount, frequency or a
    /// return address isn't allowed.</exception>
    public static Task<DonationCheckout> StartDonationCheckoutAsync(
        this BdClient client, DonationCheckoutInput input, CancellationToken cancel = default) =>
        client.PostAsync<DonationCheckout>("donations/checkout", input, cancel: cancel);

    // ── Monthly gifts, managed by the donor ─────────────────────────────────

    /// <summary>The donor's monthly gifts, live ones first. 401 (<c>link_expired</c>, <c>signed_out</c>) without a valid donor.</summary>
    public static async Task<IReadOnlyList<RecurringGift>> RecurringGiftsAsync(
        this BdClient client, DonorAuth donor, CancellationToken cancel = default) =>
        (await client.GetAsync<RecurringGiftList>("donations/recurring", headers: donor.Headers, cancel: cancel)
            .ConfigureAwait(false)).Gifts;

    /// <summary>
    /// Email the donor a private link to manage their gifts, good for 24 hours. It
    /// always answers sent, whether or not the address gives.
    /// </summary>
    /// <param name="manageUrl">Your own page, on a verified domain. Null uses the hosted one.</param>
    public static Task<ManageLinkSent> RequestDonorManageLinkAsync(
        this BdClient client, string email, string? manageUrl = null, CancellationToken cancel = default) =>
        client.PostAsync<ManageLinkSent>("donations/recurring/manage-link", new { email, manageUrl }, cancel: cancel);

    /// <summary>
    /// Pause a gift. 1, 2 or 3 months skips that many gifts and starts again on its
    /// own; null pauses until <see cref="ResumeRecurringGiftAsync"/>. Nothing is
    /// charged while paused.
    /// </summary>
    public static Task<RecurringGift> PauseRecurringGiftAsync(
        this BdClient client, DonorAuth donor, string giftId, int? months, CancellationToken cancel = default)
    {
        if (months is < 1 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(months), months, "months must be 1, 2, 3 or null");
        }

        // A JsonObject, because a null here means "until resumed" and has to be sent.
        var body = new JsonObject { ["months"] = months };
        return client.PostAsync<RecurringGift>(Path(giftId, "pause"), body, donor.Headers, cancel);
    }

    /// <summary>Restart a paused gift now; the next one goes out on its usual day.</summary>
    public static Task<RecurringGift> ResumeRecurringGiftAsync(
        this BdClient client, DonorAuth donor, string giftId, CancellationToken cancel = default) =>
        client.PostAsync<RecurringGift>(Path(giftId, "resume"), null, donor.Headers, cancel);

    /// <summary>
    /// Change the monthly gift (before any covered fee), from the next gift on.
    /// Nothing is charged now. 400 outside the page's limits.
    /// </summary>
    public static Task<RecurringGift> ChangeRecurringGiftAmountAsync(
        this BdClient client,
        DonorAuth donor,
        string giftId,
        int amountCents,
        bool coverFees = false,
        CancellationToken cancel = default) =>
        client.PostAsync<RecurringGift>(Path(giftId, "amount"), new { amountCents, coverFees }, donor.Headers, cancel);

    /// <summary>End a gift now: nothing more is charged.</summary>
    public static Task<RecurringGift> EndRecurringGiftAsync(
        this BdClient client, DonorAuth donor, string giftId, CancellationToken cancel = default) =>
        client.PostAsync<RecurringGift>(Path(giftId, "end"), null, donor.Headers, cancel);

    private static string Path(string giftId, string action) =>
        $"donations/recurring/{Uri.EscapeDataString(giftId)}/{action}";
}
