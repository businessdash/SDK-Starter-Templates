import Foundation

/// The plans on sale, or the made-up ones shown until there are any.
public struct PlanList: Sendable, Equatable {
    public let plans: [SubscriptionPlan]
    /// True for the made-up plans: label them, and never open checkout.
    public let isSample: Bool

    public init(plans: [SubscriptionPlan], isSample: Bool) {
        self.plans = plans
        self.isSample = isSample
    }

    /// What BusinessDash answered. An empty answer means the business hasn't
    /// published a plan yet, so the samples stand in. A failed call is not an
    /// empty answer: show the error, or an outage would put made-up prices in
    /// front of customers.
    public init(published: [SubscriptionPlan]) {
        self = published.isEmpty ? .samples : PlanList(plans: published, isSample: false)
    }

    /// Made-up plans, the same in every starter. They go away by themselves
    /// when the first plan is published in BusinessDash (Store > Plans).
    public static let samples = PlanList(
        plans: [
            .sample(
                "starter", "Starter", tagline: "For trying things out",
                description: "The essentials for one person getting set up.",
                features: ["1 user", "Core features", "Email support"],
                prices: [.sample("starter-month", "Monthly", "month", 1900), .sample("starter-year", "Annual", "year", 19000)]
            ),
            .sample(
                "pro", "Pro", tagline: "For growing teams",
                description: "More room, more people and faster help.",
                features: ["10 users", "Core features", "Advanced reports", "Priority support"],
                prices: [.sample("pro-month", "Monthly", "month", 4900), .sample("pro-year", "Annual", "year", 49000)],
                isFeatured: true, trialDays: 14
            ),
            .sample(
                "lifetime", "Lifetime", tagline: "Pay once, keep it",
                description: "Everything in Pro with a single payment.",
                features: ["10 users", "Core features", "Advanced reports", "Priority support"],
                prices: [.sample("lifetime-once", "Lifetime", nil, 99900)]
            )
        ],
        isSample: true
    )

    /// Whether a Monthly / Yearly switch has anything to switch.
    public var hasMonthlyAndYearly: Bool {
        let all = plans.flatMap(\.waysToPay)
        return all.contains { BillingPeriod.month.matches($0) } && all.contains { BillingPeriod.year.matches($0) }
    }

    /// Every feature named by any plan, once, in the order they first appear.
    public var allFeatures: [String] {
        var seen = Set<String>()
        return plans.flatMap(\.included).map(\.text).filter { seen.insert($0).inserted }
    }
}

public enum BillingPeriod: String, Sendable, CaseIterable, Identifiable {
    case month, year

    public var id: String { rawValue }
    public var label: String { self == .month ? "Monthly" : "Yearly" }

    public func matches(_ price: SubscriptionPlanPrice) -> Bool {
        price.kind == "recurring" && price.interval == rawValue && price.intervalCount == 1
    }
}

extension SubscriptionPlan {
    public var waysToPay: [SubscriptionPlanPrice] { prices ?? [] }

    /// What the plan includes: its features, or its highlights without any.
    public var included: [SubscriptionPlanFeature] {
        if let features, !features.isEmpty { return features }
        return (highlights ?? []).map { SubscriptionPlanFeature(text: $0, comingSoon: false) }
    }

    /// The price to show for a period; the plan's default when it isn't sold
    /// that way (a lifetime plan, or one billed quarterly).
    public func price(for period: BillingPeriod) -> SubscriptionPlanPrice? {
        waysToPay.first(where: period.matches) ?? waysToPay.first(where: \.isDefault) ?? waysToPay.first
    }

    /// Prices the Monthly / Yearly switch can't reach, so the plan needs its
    /// own list of them.
    public var hasOtherPrices: Bool {
        waysToPay.count > 1 && waysToPay.contains { price in
            !BillingPeriod.allCases.contains { $0.matches(price) }
        }
    }

    /// "$5.00 per rep, at least 3", or nil when it isn't priced by the person.
    public func perPersonText(currency: String?) -> String? {
        guard let perUnit else { return nil }
        let amount = Money.cents(perUnit.amountCents, currency: currency)
        let least = perUnit.minimum > 1 ? ", at least \(perUnit.minimum)" : ""
        return "\(perUnit.basis == "added" ? "plus " : "")\(amount) per \(perUnit.name)\(least)"
    }

    static func sample(
        _ id: String, _ name: String, tagline: String, description: String, features: [String],
        prices: [SubscriptionPlanPrice], isFeatured: Bool = false, trialDays: Int? = nil
    ) -> SubscriptionPlan {
        SubscriptionPlan(
            id: "sample-\(id)", name: name, description: description, imageUrl: nil,
            amountCents: prices.first?.amountCents, interval: prices.first?.interval,
            planGroup: nil, trialDays: trialDays, prices: prices, tagline: tagline, highlights: nil,
            features: features.map { SubscriptionPlanFeature(text: $0, comingSoon: false) },
            isFeatured: isFeatured, perUnit: nil
        )
    }
}

extension SubscriptionPlanPrice {
    /// "$49.00/month", "$999.00 once".
    public var text: String {
        offer?.text ?? Money.cents(amountCents, currency: currency) + (kind == "one_time" ? " once" : perInterval)
    }

    /// The first price of a sample plan is its default.
    static func sample(_ id: String, _ label: String, _ interval: String?, _ cents: Int) -> SubscriptionPlanPrice {
        SubscriptionPlanPrice(
            id: "sample-\(id)", label: label, kind: interval == nil ? "one_time" : "recurring", interval: interval,
            intervalCount: 1, amountCents: cents, currency: "USD", isDefault: interval != "year", bonuses: [], promotion: nil
        )
    }
}
