import Foundation

// MARK: - Donations

/// The org's giving page. Every amount is **integer cents**.
public struct DonationPage: Decodable, Sendable, Equatable {
    public struct CoverFee: Decodable, Sendable, Equatable {
        /// Stripe's percentage plus the platform's, in basis points.
        public let rateBps: Int
        /// Stripe's fixed per-charge amount.
        public let fixedCents: Int
    }

    public let orgName: String
    public let avatarUrl: String?
    /// The org's brand accent (hex), for the donate button.
    public let accentColor: String?
    public let title: String
    public let appeal: String?
    public let presetAmountsCents: [Int]
    public let monthlyPresetAmountsCents: [Int]
    public let allowOneTime: Bool
    public let allowMonthly: Bool
    /// `one_time` or `monthly`.
    public let defaultFrequency: String
    public let minAmountCents: Int
    public let maxAmountCents: Int
    /// Lower-case ISO code, e.g. `usd`.
    public let currency: String
    public let offerCoverFees: Bool
    public let platformFeeBps: Int?
    public let coverFee: CoverFee
    public let thankYouMessage: String?
    /// True only for a registered 501(c)(3) that has entered its EIN.
    public let isTaxDeductible: Bool
    /// The sentence the donor's receipt carries about tax treatment. Show it
    /// near the donate button, verbatim, so the page and receipt agree.
    public let taxStatement: String
    /// `disabled`, `payments_not_ready`, or nil when gifts can be taken.
    public let unavailable: String?
    /// The BusinessDash-hosted give page, when the org has a site.
    public let hostedUrl: String?

    /// True when the page can take a gift right now.
    public var isAcceptingGifts: Bool { unavailable == nil }

    /// What "cover the fees" adds to `amountCents` — the same cents the
    /// checkout charges.
    public func coverFeeCents(for amountCents: Int) -> Int {
        Self.coverFeeCents(amountCents, rateBps: coverFee.rateBps, fixedCents: coverFee.fixedCents)
    }

    /// `ceil((amount + fixed) * 10000 / (10000 - rateBps)) - amount`, the
    /// platform's formula. Integer inputs, one division, so it lands on the
    /// same cent as the server.
    public static func coverFeeCents(_ amountCents: Int, rateBps: Int, fixedCents: Int) -> Int {
        guard amountCents > 0, rateBps < 10_000 else { return 0 }
        let numerator = Double((amountCents + fixedCents) * 10_000)
        let gross = Int((numerator / Double(10_000 - rateBps)).rounded(.up))
        return gross - amountCents
    }
}

public struct DonationDonor: Encodable, Sendable {
    public let name: String
    public let email: String
    public init(name: String, email: String) {
        self.name = name
        self.email = email
    }
}

public struct DonationCheckoutInput: Encodable, Sendable {
    /// The gift, in cents, before any covered fee.
    public let amountCents: Int
    /// `one_time` or `monthly`.
    public let frequency: String
    public let coverFees: Bool?
    public let donor: DonationDonor
    public let message: String?
    /// Must be on one of the org's verified domains. Omit both to return to
    /// the hosted give page.
    public let successUrl: String?
    public let cancelUrl: String?

    public init(
        amountCents: Int,
        monthly: Bool = false,
        coverFees: Bool = false,
        donor: DonationDonor,
        message: String? = nil,
        successURL: String? = nil,
        cancelURL: String? = nil
    ) {
        self.amountCents = amountCents
        self.frequency = monthly ? "monthly" : "one_time"
        self.coverFees = coverFees
        self.donor = donor
        self.message = message?.nilIfEmpty
        self.successUrl = successURL
        self.cancelUrl = cancelURL
    }
}

public struct DonationCheckout: Decodable, Sendable {
    /// Stripe-hosted checkout. Open it in the browser.
    public let url: String
    public let frequency: String
    public let amountCents: Int
    public let coveredFeeCents: Int
    /// What the donor is charged (per month, for monthly gifts).
    public let totalAmountCents: Int
    public let currency: String

    public var checkoutURL: URL? { URL(string: url) }
}

/// One-time and monthly gifts, paid on the org's own Stripe account. Works
/// with a publishable key holding `donations:give`.
///
/// The gift is recorded, the donor added as a contact and the receipt
/// emailed by BusinessDash once Stripe confirms payment — there is nothing
/// to call after the redirect.
public struct DonationsResource: Sendable {
    let client: BdClient

    /// The giving page. Check `isAcceptingGifts` before showing a form.
    public func page() async throws -> DonationPage {
        try await client.get("donations")
    }

    /// Start a gift and get the Stripe checkout URL to open.
    ///
    /// Throws a 409 (`donations_unavailable`) when giving is off or payments
    /// aren't ready, and a 400 when the amount or frequency isn't allowed or a
    /// return URL isn't on a verified domain.
    public func startCheckout(_ input: DonationCheckoutInput) async throws -> DonationCheckout {
        try await client.post("donations/checkout", body: input)
    }
}

extension BdClient {
    public var donations: DonationsResource { DonationsResource(client: self) }
}

// MARK: - Monthly gifts, managed by the donor

/// Who is managing gifts: the `bd_donor_token` query parameter on the
/// private link BusinessDash emails the donor (every monthly receipt carries
/// one, and `requestManageLink` sends a fresh one), or a signed-in
/// customer's session, matched by their account's email.
public enum DonorAuth: Sendable, Equatable {
    case manageToken(String)
    case session(String)

    var headers: [String: String] {
        switch self {
        case .manageToken(let token): ["x-bd-donor-token": token]
        case .session(let token): ["x-bd-session": token]
        }
    }
}

/// One of the donor's monthly gifts. `amountCents` is the gift;
/// `totalAmountCents` is charged each month, including any fee they cover.
/// Dates are ISO 8601 strings.
public struct RecurringGift: Decodable, Sendable, Equatable, Identifiable {
    public struct Pause: Decodable, Sendable, Equatable {
        public let since: String
        /// The first gift after the pause; nil until the donor resumes.
        public let resumesOn: String?
    }

    public let id: String
    /// `active`, `paused`, `past_due` (Stripe is retrying a failed payment) or `ended`.
    public let status: String
    public let amountCents: Int
    public let coveredFeeCents: Int
    public let totalAmountCents: Int
    public let currency: String
    /// The next charge; nil once ended, or while paused until resumed.
    public let nextGiftAt: String?
    public let pause: Pause?
    public let startedAt: String
    public let endedAt: String?

    public var isLive: Bool { status != "ended" }
}

struct RecurringGiftList: Decodable, Sendable {
    let gifts: [RecurringGift]
}

struct ManageLinkSent: Decodable, Sendable {
    let sent: Bool
}

private struct ManageLinkInput: Encodable, Sendable {
    let email: String
    let manageUrl: String?
}

/// Encodes `months` even when nil: `null` means "until the donor resumes",
/// and a missing field is refused.
private struct GiftPauseInput: Encodable, Sendable {
    let months: Int?
    enum CodingKeys: String, CodingKey { case months }
    func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(months, forKey: .months)
    }
}

private struct GiftAmountInput: Encodable, Sendable {
    let amountCents: Int
    let coverFees: Bool
}

/// A donor managing their own monthly gifts: pause for 1–3 months or until
/// resumed, change the amount from the next gift on, or end them.
/// BusinessDash emails the donor after each change and alerts the org.
public struct RecurringGiftsResource: Sendable {
    let client: BdClient

    /// The donor's monthly gifts with this org, live ones first. Throws a
    /// 401 (`link_expired` / `signed_out`) without a valid donor.
    public func list(_ donor: DonorAuth) async throws -> [RecurringGift] {
        let res: RecurringGiftList = try await client.get("donations/recurring", headers: donor.headers)
        return res.gifts
    }

    /// Email the donor a private link to manage their gifts, valid 24 hours.
    /// Succeeds whether or not the address gives, so it can't reveal who
    /// does. `manageURL` (on a verified domain) sends them to your page with
    /// `?bd_donor_token=…`; nil uses the hosted page.
    public func requestManageLink(email: String, manageURL: String? = nil) async throws {
        let _: ManageLinkSent = try await client.post(
            "donations/recurring/manage-link",
            body: ManageLinkInput(email: email, manageUrl: manageURL)
        )
    }

    /// Pause a gift: `months` 1, 2 or 3 skips that many gifts and restarts on
    /// its own (the donor is emailed a few days before); nil pauses until
    /// `resume`. Nothing is charged while paused.
    public func pause(_ donor: DonorAuth, giftID: String, months: Int?) async throws -> RecurringGift {
        precondition(months == nil || (1...3).contains(months!), "months must be 1, 2, 3 or nil")
        return try await client.post(
            "donations/recurring/\(giftID)/pause",
            body: GiftPauseInput(months: months),
            headers: donor.headers
        )
    }

    /// Restart a paused gift now; the next one goes out on its usual day.
    public func resume(_ donor: DonorAuth, giftID: String) async throws -> RecurringGift {
        try await client.post("donations/recurring/\(giftID)/resume", headers: donor.headers)
    }

    /// Change the monthly gift (before any covered fee). It applies from the
    /// next gift; nothing is charged or prorated now. Throws a 400 outside
    /// the page's limits.
    public func changeAmount(
        _ donor: DonorAuth,
        giftID: String,
        amountCents: Int,
        coverFees: Bool = false
    ) async throws -> RecurringGift {
        try await client.post(
            "donations/recurring/\(giftID)/amount",
            body: GiftAmountInput(amountCents: amountCents, coverFees: coverFees),
            headers: donor.headers
        )
    }

    /// End a gift now: nothing more is charged.
    public func end(_ donor: DonorAuth, giftID: String) async throws -> RecurringGift {
        try await client.post("donations/recurring/\(giftID)/end", headers: donor.headers)
    }
}

extension DonationsResource {
    /// Donors managing their own monthly gifts.
    public var recurring: RecurringGiftsResource { RecurringGiftsResource(client: client) }
}
