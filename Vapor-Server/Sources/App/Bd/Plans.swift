import Foundation
import Vapor

/// What the plans page shows: each plan's price for monthly or yearly, its other
/// ways to pay, what it includes, and made-up plans until the first real one is
/// published. The SDK's `planPage` in Swift, checked against it by `PlansTests`.
struct PlanPage: Content {
    struct Price: Content {
        let id: String
        let label: String
        let amount: String
        /// "/month", "/3 months", " once". Goes right after the amount.
        let per: String
        let promotion: String?
    }

    struct Plan: Content {
        let id: String
        let name: String
        let tagline: String?
        let description: String?
        let imageUrl: String?
        let isFeatured: Bool
        let trial: String?
        let perPerson: String?
        let price: Price?
        /// Ways to pay the monthly / yearly switch doesn't reach (lifetime).
        let otherPrices: [Price]
        let features: [SubscriptionPlan.Feature]
    }

    struct Period: Content {
        let id: String
        let label: String
        let selected: Bool
    }

    struct Row: Content {
        let text: String
        let included: [Bool]
    }

    let plans: [Plan]
    /// The made-up plans. The page says so, and can't open checkout.
    let isSample: Bool
    let period: String
    /// Empty when there's nothing to switch between.
    let periods: [Period]
    let comparison: [Row]

    /// Only pass what Business Dash answered: made-up prices must never stand
    /// in for real ones that couldn't be read. `period` can come straight from
    /// the address bar; anything but "year" is monthly.
    init(_ published: [SubscriptionPlan], period asked: String? = nil, locale: Locale = Locale(identifier: "en_US")) {
        let source = published.isEmpty ? SubscriptionPlan.samples : published
        let prices = source.flatMap { $0.prices ?? [] }
        let switches = prices.contains { $0.isEvery("month") } && prices.contains { $0.isEvery("year") }
        let period = switches && asked == "year" ? "year" : "month"

        let plans = source.map { plan -> Plan in
            let prices = plan.prices ?? []
            let shown = prices.first { $0.isEvery(period) } ?? prices.first { $0.isDefault == true } ?? prices.first
            let others = prices.filter { price in
                price.id != shown?.id && !(switches && (price.isEvery("month") || price.isEvery("year")))
            }
            let features = plan.features ?? []
            return Plan(
                id: plan.id,
                name: plan.name,
                tagline: plan.tagline,
                description: plan.description,
                imageUrl: plan.imageUrl,
                isFeatured: plan.isFeatured ?? false,
                trial: plan.trialDays.flatMap { $0 > 0 ? "\($0)-day free trial" : nil },
                perPerson: plan.perUnit.flatMap { unit in
                    shown.map { shown in
                        (unit.basis == "added" ? "plus " : "")
                            + Self.money(unit.amountCents, shown.currency, locale) + " per \(unit.name)"
                            + (unit.minimum > 1 ? ", at least \(unit.minimum)" : "")
                    }
                },
                price: shown.map { Self.price($0, locale) },
                otherPrices: others.map { Self.price($0, locale) },
                features: features.isEmpty
                    ? (plan.highlights ?? []).map { .init(text: $0, comingSoon: false) }
                    : features
            )
        }

        var texts: [String] = []
        for feature in plans.flatMap(\.features) where !texts.contains(feature.text) { texts.append(feature.text) }

        self.plans = plans
        self.isSample = published.isEmpty
        self.period = period
        self.periods = switches
            ? [
                Period(id: "month", label: "Monthly", selected: period == "month"),
                Period(id: "year", label: "Yearly", selected: period == "year"),
            ]
            : []
        self.comparison = texts.map { text in
            Row(text: text, included: plans.map { $0.features.contains { $0.text == text } })
        }
    }

    private static func price(_ price: SubscriptionPlan.Price, _ locale: Locale) -> Price {
        let count = price.intervalCount ?? 1
        let interval = price.interval ?? ""
        return Price(
            id: price.id,
            label: price.label,
            amount: money(price.amountCents, price.currency, locale),
            per: price.kind == "one_time" ? " once" : count > 1 ? "/\(count) \(interval)s" : "/\(interval)",
            promotion: price.promotion?.description
        )
    }

    private static func money(_ cents: Int, _ currency: String?, _ locale: Locale) -> String {
        (Decimal(cents) / 100).formatted(.currency(code: currency ?? "USD").locale(locale))
    }
}

extension SubscriptionPlan {
    /// Made-up plans, the same in every starter.
    static let samples: [SubscriptionPlan] = {
        let pro = ["10 users", "Core features", "Advanced reports", "Priority support"]
        return [
            sample("starter", "Starter", "For trying things out", "The essentials for one person getting set up.",
                   ["1 user", "Core features", "Email support"],
                   [("starter-month", "Monthly", "month", 1900), ("starter-year", "Annual", "year", 19_000)]),
            sample("pro", "Pro", "For growing teams", "More room, more people and faster help.", pro,
                   [("pro-month", "Monthly", "month", 4900), ("pro-year", "Annual", "year", 49_000)],
                   isFeatured: true, trialDays: 14),
            sample("lifetime", "Lifetime", "Pay once, keep it", "Everything in Pro with a single payment.", pro,
                   [("lifetime-once", "Lifetime", nil, 99_900)]),
        ]
    }()

    private static func sample(
        _ id: String, _ name: String, _ tagline: String, _ description: String, _ features: [String],
        _ prices: [(id: String, label: String, interval: String?, cents: Int)],
        isFeatured: Bool = false, trialDays: Int? = nil
    ) -> SubscriptionPlan {
        SubscriptionPlan(
            id: "sample-\(id)", name: name, tagline: tagline, description: description, imageUrl: nil,
            isFeatured: isFeatured, trialDays: trialDays,
            features: features.map { Feature(text: $0, comingSoon: false) }, highlights: nil, perUnit: nil,
            prices: prices.map {
                Price(id: "sample-\($0.id)", label: $0.label, kind: $0.interval == nil ? "one_time" : "recurring",
                      interval: $0.interval, intervalCount: 1, amountCents: $0.cents, currency: "USD",
                      isDefault: $0.interval != "year", promotion: nil)
            }
        )
    }
}
