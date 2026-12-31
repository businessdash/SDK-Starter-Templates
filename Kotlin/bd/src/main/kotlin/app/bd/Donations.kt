package app.bd

import kotlinx.serialization.Serializable
import kotlin.math.ceil

// ── Donations ─────────────────────────────────────────────────────────────

/** Inputs for the cover-fees top-up: combined percentage (bps) and fixed cents. */
@Serializable
public data class DonationCoverFee(
    val rateBps: Int,
    val fixedCents: Int,
)

/** The org's giving page. Every amount is **integer cents**. */
@Serializable
public data class DonationPage(
    val orgName: String,
    val avatarUrl: String? = null,
    /** The org's brand accent (hex), for the donate button. */
    val accentColor: String? = null,
    val title: String,
    val appeal: String? = null,
    val presetAmountsCents: List<Int> = emptyList(),
    val monthlyPresetAmountsCents: List<Int> = emptyList(),
    val allowOneTime: Boolean,
    val allowMonthly: Boolean,
    /** `one_time` or `monthly`. */
    val defaultFrequency: String,
    val minAmountCents: Int,
    val maxAmountCents: Int,
    /** Lower-case ISO code, e.g. `usd`. */
    val currency: String,
    val offerCoverFees: Boolean,
    val platformFeeBps: Int? = null,
    val coverFee: DonationCoverFee,
    val thankYouMessage: String? = null,
    /** True only for a registered 501(c)(3) that has entered its EIN. */
    val isTaxDeductible: Boolean,
    /** The receipt's tax sentence. Show it verbatim near the donate button. */
    val taxStatement: String,
    /** `disabled`, `payments_not_ready`, or null when gifts can be taken. */
    val unavailable: String? = null,
    /** The BusinessDash-hosted give page, when the org has a site. */
    val hostedUrl: String? = null,
) {
    val isAcceptingGifts: Boolean get() = unavailable == null

    /** What "cover the fees" adds to [amountCents] — the cents checkout charges. */
    public fun coverFeeCents(amountCents: Int): Int =
        donationCoverFeeCents(amountCents, coverFee.rateBps, coverFee.fixedCents)
}

/**
 * `ceil((amount + fixed) * 10000 / (10000 - rateBps)) - amount` — the
 * platform's formula. Integer inputs and one division, so it lands on the
 * same cent as the server.
 */
public fun donationCoverFeeCents(amountCents: Int, rateBps: Int, fixedCents: Int): Int {
    if (amountCents <= 0 || rateBps >= 10_000) return 0
    val numerator = ((amountCents + fixedCents).toLong() * 10_000L).toDouble()
    val gross = ceil(numerator / (10_000 - rateBps).toDouble()).toInt()
    return gross - amountCents
}

@Serializable
public data class DonationDonor(val name: String, val email: String)

@Serializable
public data class DonationCheckoutInput(
    /** The gift, in cents, before any covered fee. */
    val amountCents: Int,
    /** `one_time` or `monthly`. */
    val frequency: String,
    val donor: DonationDonor,
    val coverFees: Boolean? = null,
    val message: String? = null,
    /** Must be on one of the org's verified domains. Omit both for the hosted page. */
    val successUrl: String? = null,
    val cancelUrl: String? = null,
)

@Serializable
public data class DonationCheckout(
    /** Stripe-hosted checkout. Open it in a browser / Custom Tab. */
    val url: String,
    val frequency: String,
    val amountCents: Int,
    val coveredFeeCents: Int,
    /** What the donor is charged (per month, for monthly gifts). */
    val totalAmountCents: Int,
    val currency: String,
)

/**
 * The giving page for this org. Check [DonationPage.isAcceptingGifts] before
 * showing a form. Works with a publishable key holding `donations:give`.
 */
public suspend fun BdClient.donationPage(): DonationPage = get("donations")

/**
 * Start a one-time or monthly gift and get the Stripe checkout URL.
 *
 * The gift is recorded, the donor added as a contact and the receipt emailed
 * by BusinessDash once Stripe confirms — nothing to call after the redirect.
 * Throws [BdHttpException] 409 (`donations_unavailable`) when giving is off or
 * payments aren't ready, 400 when the amount, frequency or a return URL isn't
 * allowed.
 */
public suspend fun BdClient.startDonationCheckout(input: DonationCheckoutInput): DonationCheckout =
    post("donations/checkout", input)

// ── Monthly gifts, managed by the donor ──────────────────────────────────

/**
 * Who is managing gifts: the `bd_donor_token` query parameter on the private
 * link BusinessDash emails the donor (every monthly receipt carries one, and
 * [requestDonorManageLink] sends a fresh one), or a signed-in customer's
 * session, matched by their account's email.
 */
public sealed interface DonorAuth {
    public val headers: Map<String, String>

    public data class ManageToken(val token: String) : DonorAuth {
        override val headers: Map<String, String> get() = mapOf("x-bd-donor-token" to token)
    }

    public data class Session(val sessionToken: String) : DonorAuth {
        override val headers: Map<String, String> get() = mapOf("x-bd-session" to sessionToken)
    }
}

/** Set while a gift is paused. [resumesOn] is the first gift after it, or null until the donor resumes. */
@Serializable
public data class RecurringGiftPause(
    val since: String,
    val resumesOn: String? = null,
)

/**
 * One of the donor's monthly gifts. [amountCents] is the gift; [totalAmountCents]
 * is charged each month, including any fee the donor covers. Dates are ISO
 * strings.
 */
@Serializable
public data class RecurringGift(
    val id: String,
    /** `active`, `paused`, `past_due` (Stripe is retrying a failed payment) or `ended`. */
    val status: String,
    val amountCents: Int,
    val coveredFeeCents: Int,
    val totalAmountCents: Int,
    val currency: String,
    /** The next charge; null once ended, or while paused until resumed. */
    val nextGiftAt: String? = null,
    val pause: RecurringGiftPause? = null,
    val startedAt: String,
    val endedAt: String? = null,
) {
    val isLive: Boolean get() = status != "ended"
}

@Serializable
public data class RecurringGiftList(val gifts: List<RecurringGift>)

@Serializable
public data class ManageLinkSent(val sent: Boolean)

@Serializable
internal data class ManageLinkInput(val email: String, val manageUrl: String? = null)

@Serializable
internal data class GiftAmountInput(val amountCents: Int, val coverFees: Boolean)

/** The donor's monthly gifts with this org, live ones first. 401 `link_expired` / `signed_out` without a valid donor. */
public suspend fun BdClient.recurringGifts(donor: DonorAuth): List<RecurringGift> =
    get<RecurringGiftList>("donations/recurring", headers = donor.headers).gifts

/**
 * Email the donor a private link to manage their gifts, valid 24 hours. Always
 * answers sent, whether or not the address gives. [manageUrl] (on a verified
 * domain) sends them to your page with `?bd_donor_token=…`; null uses the
 * hosted page.
 */
public suspend fun BdClient.requestDonorManageLink(email: String, manageUrl: String? = null): ManageLinkSent =
    post("donations/recurring/manage-link", ManageLinkInput(email, manageUrl))

/**
 * Pause a gift: [months] 1, 2 or 3 skips that many gifts and restarts on its
 * own (the donor is emailed a few days before); null pauses until
 * [resumeRecurringGift]. Nothing is charged while paused.
 */
public suspend fun BdClient.pauseRecurringGift(donor: DonorAuth, giftId: String, months: Int?): RecurringGift {
    require(months == null || months in 1..3) { "months must be 1, 2, 3 or null" }
    // Written out: this client drops nulls, and `months: null` means "until resumed".
    val body = "{\"months\":${months ?: "null"}}"
    return post("donations/recurring/$giftId/pause", body, headers = donor.headers)
}

/** Restart a paused gift now; the next one goes out on its usual day. */
public suspend fun BdClient.resumeRecurringGift(donor: DonorAuth, giftId: String): RecurringGift =
    post("donations/recurring/$giftId/resume", headers = donor.headers)

/**
 * Change the monthly gift (before any covered fee). It applies from the next
 * gift; nothing is charged or prorated now. 400 outside the page's limits.
 */
public suspend fun BdClient.changeRecurringGiftAmount(
    donor: DonorAuth,
    giftId: String,
    amountCents: Int,
    coverFees: Boolean = false,
): RecurringGift =
    post("donations/recurring/$giftId/amount", GiftAmountInput(amountCents, coverFees), headers = donor.headers)

/** End a gift now: nothing more is charged. */
public suspend fun BdClient.endRecurringGift(donor: DonorAuth, giftId: String): RecurringGift =
    post("donations/recurring/$giftId/end", headers = donor.headers)
