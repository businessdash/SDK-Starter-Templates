import Vapor

// MARK: - Donations

/// The org's giving page. Every amount is **integer cents**.
struct DonationPage: Content {
    struct CoverFee: Content {
        /// Stripe's percentage plus the platform's, in basis points.
        let rateBps: Int
        /// Stripe's fixed per-charge amount.
        let fixedCents: Int
    }

    let orgName: String
    let avatarUrl: String?
    let accentColor: String?
    let title: String
    let appeal: String?
    let presetAmountsCents: [Int]
    let monthlyPresetAmountsCents: [Int]
    let allowOneTime: Bool
    let allowMonthly: Bool
    /// `one_time` or `monthly`.
    let defaultFrequency: String
    let minAmountCents: Int
    let maxAmountCents: Int
    let currency: String
    let offerCoverFees: Bool
    let platformFeeBps: Int?
    let coverFee: CoverFee
    let thankYouMessage: String?
    /// True only for a registered 501(c)(3) that has entered its EIN.
    let isTaxDeductible: Bool
    /// The receipt's tax sentence. Render it verbatim near the donate button.
    let taxStatement: String
    /// `disabled`, `payments_not_ready`, or nil when gifts can be taken.
    let unavailable: String?
    /// The BusinessDash-hosted give page, when the org has a site.
    let hostedUrl: String?

    var isAcceptingGifts: Bool { unavailable == nil }

    /// What "cover the fees" adds — the same cents the checkout charges:
    /// `ceil((amount + fixed) * 10000 / (10000 - rateBps)) - amount`.
    func coverFeeCents(for amountCents: Int) -> Int {
        guard amountCents > 0, coverFee.rateBps < 10_000 else { return 0 }
        let numerator = Double((amountCents + coverFee.fixedCents) * 10_000)
        let gross = Int((numerator / Double(10_000 - coverFee.rateBps)).rounded(.up))
        return gross - amountCents
    }
}

struct DonationDonor: Content {
    let name: String
    let email: String
}

struct DonationCheckoutInput: Content {
    /// The gift, in cents, before any covered fee.
    let amountCents: Int
    /// `one_time` or `monthly`.
    let frequency: String
    let coverFees: Bool?
    let donor: DonationDonor
    let message: String?
    /// Must be on one of the org's verified domains (this server's public
    /// origin). Omit both to return to the hosted give page.
    let successUrl: String?
    let cancelUrl: String?
}

struct DonationCheckout: Content {
    /// Stripe-hosted checkout. Redirect the donor here.
    let url: String
    let frequency: String
    let amountCents: Int
    let coveredFeeCents: Int
    let totalAmountCents: Int
    let currency: String
}

extension BdClient {
    /// The giving page for this org. Check `isAcceptingGifts` first.
    func donationPage() async throws -> DonationPage {
        try await get("donations")
    }

    /// Start a one-time or monthly gift; redirect to the returned `url`.
    ///
    /// The gift is recorded, the donor added as a contact and the receipt
    /// emailed by BusinessDash once Stripe confirms — nothing to call after.
    func startDonationCheckout(_ input: DonationCheckoutInput) async throws -> DonationCheckout {
        try await post("donations/checkout", body: input)
    }
}

// MARK: - Monthly gifts, managed by the donor

/// Who is managing gifts: the `bd_donor_token` query parameter on the
/// private link BusinessDash emails the donor (every monthly receipt carries
/// one, and `requestDonorManageLink` sends a fresh one), or a signed-in
/// customer's session, matched by their account's email.
enum DonorAuth: Sendable {
    case manageToken(String)
    case session(String)

    var headers: [(String, String)] {
        switch self {
        case .manageToken(let token): [("x-bd-donor-token", token)]
        case .session(let token): [("x-bd-session", token)]
        }
    }
}

/// One of the donor's monthly gifts. `amountCents` is the gift;
/// `totalAmountCents` is charged each month, including any fee they cover.
struct RecurringGift: Content {
    struct Pause: Content {
        let since: String
        /// The first gift after the pause; nil until the donor resumes.
        let resumesOn: String?
    }

    let id: String
    /// `active`, `paused`, `past_due` (Stripe is retrying) or `ended`.
    let status: String
    let amountCents: Int
    let coveredFeeCents: Int
    let totalAmountCents: Int
    let currency: String
    /// The next charge; nil once ended, or while paused until resumed.
    let nextGiftAt: String?
    let pause: Pause?
    let startedAt: String
    let endedAt: String?
}

private struct RecurringGiftList: Content { let gifts: [RecurringGift] }
private struct ManageLinkSent: Content { let sent: Bool }
private struct ManageLinkInput: Content { let email: String; let manageUrl: String? }
private struct GiftAmountInput: Content { let amountCents: Int; let coverFees: Bool }

/// Encodes `months` even when nil: `null` means "until the donor resumes",
/// and a missing field is refused.
private struct GiftPauseInput: Content {
    let months: Int?
    func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(months, forKey: .months)
    }
}

extension BdClient {
    /// The donor's monthly gifts with this org, live ones first. A 401
    /// (`link_expired` / `signed_out`) without a valid donor.
    func recurringGifts(_ donor: DonorAuth) async throws -> [RecurringGift] {
        let res: RecurringGiftList = try await get("donations/recurring", headers: donor.headers)
        return res.gifts
    }

    /// Email the donor a private link (24 hours) to manage their gifts.
    /// Succeeds whether or not the address gives. `manageURL` must be on a
    /// verified domain; nil uses the hosted page.
    func requestDonorManageLink(email: String, manageURL: String? = nil) async throws {
        let _: ManageLinkSent = try await post(
            "donations/recurring/manage-link",
            body: ManageLinkInput(email: email, manageUrl: manageURL)
        )
    }

    /// Pause: `months` 1, 2 or 3 skips that many gifts and restarts on its
    /// own; nil pauses until resumed. Nothing is charged while paused.
    func pauseRecurringGift(_ donor: DonorAuth, giftID: String, months: Int?) async throws -> RecurringGift {
        try await post("donations/recurring/\(giftID)/pause", body: GiftPauseInput(months: months), headers: donor.headers)
    }

    /// Restart a paused gift now.
    func resumeRecurringGift(_ donor: DonorAuth, giftID: String) async throws -> RecurringGift {
        try await post("donations/recurring/\(giftID)/resume", body: EmptyBody(), headers: donor.headers)
    }

    /// A new monthly gift (before any covered fee), from the next gift on.
    /// Nothing is charged or prorated now.
    func changeRecurringGiftAmount(
        _ donor: DonorAuth,
        giftID: String,
        amountCents: Int,
        coverFees: Bool = false
    ) async throws -> RecurringGift {
        try await post(
            "donations/recurring/\(giftID)/amount",
            body: GiftAmountInput(amountCents: amountCents, coverFees: coverFees),
            headers: donor.headers
        )
    }

    /// End a gift now: nothing more is charged.
    func endRecurringGift(_ donor: DonorAuth, giftID: String) async throws -> RecurringGift {
        try await post("donations/recurring/\(giftID)/end", body: EmptyBody(), headers: donor.headers)
    }
}
