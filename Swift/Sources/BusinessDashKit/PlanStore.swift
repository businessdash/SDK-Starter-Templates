import Foundation
import Observation
import StoreKit

// Selling plans through a store's own billing: what the app and BusinessDash
// say to each other. The part that talks to Apple is AppleBilling.swift, which
// does nothing until you run `bd add apple-billing`.

/// Shows the store's payment sheet. Screens pass SwiftUI's `purchase` action.
public typealias ShowPurchaseSheet =
    @MainActor (StoreKit.Product, Set<StoreKit.Product.PurchaseOption>) async throws -> StoreKit.Product.PurchaseResult

/// A store that can sell the business's plans.
@MainActor
public protocol PlanStore {
    /// What the store charges for each product, by product ID. A product it
    /// doesn't know is left out.
    func offers(for productIDs: [String]) async throws -> [String: PlanOffer]
    func buy(_ productID: String, accountToken: UUID, show: ShowPurchaseSheet) async throws -> PlanStoreResult
    /// Bought or renewed, and not finished yet.
    func unfinished() async -> [PlanPurchase]
    /// Everything this store account has now.
    func current() async -> [PlanPurchase]
    /// Asks the store again what this account has bought. It may ask them to sign in.
    func sync() async throws
    /// Purchases and renewals made elsewhere, as they happen.
    func updates() -> AsyncStream<PlanPurchase>
}

public enum PlanStoreResult: Sendable {
    case bought(PlanPurchase)
    /// Somebody has to approve it first, such as a parent.
    case pending
    case cancelled
}

/// A product's price in the store, in the customer's own currency.
public struct PlanOffer: Sendable, Equatable {
    public let productID: String
    /// "$9.99/month", "$99.00 once".
    public let text: String

    public init(productID: String, text: String) {
        self.productID = productID
        self.text = text
    }
}

public struct PlanPurchase: Sendable {
    public let productID: String
    /// Whose it is: `StoreAnswer.accountToken` when it was bought.
    public let accountToken: UUID?
    /// The store's signed receipt. BusinessDash checks it; the app never decides.
    public let signed: String
    /// Tells the store we're done. Until then it hands the purchase back at every launch.
    public let finish: @Sendable () async -> Void

    public init(productID: String, accountToken: UUID?, signed: String, finish: @escaping @Sendable () async -> Void) {
        self.productID = productID
        self.accountToken = accountToken
        self.signed = signed
        self.finish = finish
    }
}

// MARK: - BusinessDash

/// The store products the business sells its plans as.
public struct StoreProducts: Decodable, Sendable {
    public struct Item: Decodable, Sendable {
        public let productId: String
        public let planId: String
        public let priceId: String
    }

    public let acceptsPurchases: Bool
    /// Why not. `useWebCheckout` is the one that changes what the app does.
    public let reason: String?
    public let products: [Item]
}

/// BusinessDash's word for a country where these plans are paid for on web
/// checkout, which Apple allows there.
private let useWebCheckout = "use_web_checkout"

/// What to know right before a purchase.
struct StoreAnswer: Decodable, Sendable {
    let acceptsPurchases: Bool
    let reason: String?
    let accountToken: UUID
    let heldElsewherePlanIds: [String]
}

struct RecordedPurchase: Decodable, Sendable {
    let hasAccess: Bool
}

extension BdClient {
    /// Empty when the app must not offer any: nothing is linked yet, or the
    /// business may not sell through a store in this country now.
    /// - Parameter country: The App Store country as StoreKit gives it: "DEU".
    public func storeProducts(country: String?) async throws -> StoreProducts {
        try await get("app-store/products", query: ["storefront": country])
    }
}

extension PortalResource {
    func storeAnswer(country: String?) async throws -> StoreAnswer {
        try await client.get("customer-portal/app-store", query: ["storefront": country], headers: headers)
    }

    func record(_ purchase: PlanPurchase) async throws -> RecordedPurchase {
        try await client.post(
            "customer-portal/app-store/purchases", body: ["signedTransaction": purchase.signed], headers: headers
        )
    }
}

// MARK: - Buying

/// How an attempt to buy ended.
public enum PurchaseOutcome: Sendable, Equatable {
    case bought
    case pending
    case cancelled
    /// The session has expired.
    case signIn
    /// The business doesn't sell through the store now. Nothing was charged.
    case closed
    /// In this country the plans are paid for in the browser. Nothing was charged.
    case useWebCheckout
    /// They pay for this plan on the website already. Nothing was charged.
    case heldElsewhere
    /// This store account's plan belongs to another customer. Nothing was charged.
    case otherAccount
    /// BusinessDash or the store couldn't be asked. Nothing was charged.
    case unavailable
    /// The store took the payment and BusinessDash hasn't confirmed it. It's
    /// sent again by itself.
    case unconfirmed
}

/// The plans to show, and where they're paid for.
public struct PlansOnSale: Sendable, Equatable {
    public let list: PlanList
    public let checkout: PlanCheckoutPolicy
}

/// The customer's purchases through the store: starts them, and keeps sending
/// each to BusinessDash until it's accepted. Only then is it finished, so a
/// payment is never lost to a dropped connection.
@MainActor
@Observable
public final class PlanPurchases {
    @ObservationIgnored private let store: (any PlanStore)?
    @ObservationIgnored private let storeCountry: @MainActor () async -> String?
    @ObservationIgnored private var portal: PortalResource?
    @ObservationIgnored private var listening: Task<Void, Never>?

    /// Runs when BusinessDash accepts one.
    @ObservationIgnored public var onRecorded: (() -> Void)?
    /// Goes up with each, for screens that show what the customer has.
    public private(set) var recorded = 0

    /// Whether the app has a store to sell through.
    public var isAdded: Bool { store != nil }

    /// - Parameter storeCountry: Read again each time it matters, since it can change.
    public init(
        store: (any PlanStore)? = AppleBilling.store(),
        storeCountry: @escaping @MainActor () async -> String? = { await Storefront.current?.countryCode }
    ) {
        self.store = store
        self.storeCountry = storeCountry
    }

    /// Follows whoever is signed in; nil when nobody is.
    public func follow(_ portal: PortalResource?) {
        self.portal = portal
        guard let store else { return }
        if listening == nil {
            listening = Task { [weak self] in
                for await purchase in store.updates() { _ = await self?.send(purchase) }
            }
        }
        if portal != nil { Task { await settle() } }
    }

    /// Sends what BusinessDash hasn't accepted yet.
    public func settle() async {
        guard let store, portal != nil else { return }
        for purchase in await store.unfinished() { _ = await send(purchase) }
    }

    /// The plans with only what the store sells of them, at the store's prices.
    /// Where BusinessDash says to use web checkout, every plan at its own price.
    public func plansOnSale(_ list: PlanList, client: BdClient) async throws -> PlansOnSale {
        guard let store, !list.isSample else { return PlansOnSale(list: list, checkout: .apple) }
        let country = await storeCountry()
        let answer = try await client.storeProducts(country: country)
        if answer.reason == useWebCheckout {
            // Without a country nobody knows that Apple allows it here.
            return PlansOnSale(list: list, checkout: country == nil ? .off : .browser)
        }
        let items = answer.acceptsPurchases ? answer.products : []
        let offers = items.isEmpty ? [:] : try await store.offers(for: items.map(\.productId))
        return PlansOnSale(list: list.sold(as: items, at: offers), checkout: .apple)
    }

    public func buy(_ productID: String, planID: String, show: ShowPurchaseSheet) async -> PurchaseOutcome {
        guard let store else { return .closed }
        guard let portal else { return .signIn }
        // Asked every time, right before: the store charges first, and a
        // purchase BusinessDash refuses afterwards is money taken for nothing.
        let answer: StoreAnswer
        do {
            answer = try await portal.storeAnswer(country: await storeCountry())
        } catch BdError.http(401, _, _, _) {
            return .signIn
        } catch {
            return .unavailable
        }
        guard answer.acceptsPurchases else { return answer.reason == useWebCheckout ? .useWebCheckout : .closed }
        guard !answer.heldElsewherePlanIds.contains(planID) else { return .heldElsewhere }
        let owned = await store.current()
        guard !owned.contains(where: { $0.accountToken != nil && $0.accountToken != answer.accountToken }) else {
            return .otherAccount
        }
        do {
            switch try await store.buy(productID, accountToken: answer.accountToken, show: show) {
            case .bought(let purchase): return await send(purchase)?.hasAccess == true ? .bought : .unconfirmed
            case .pending: return .pending
            case .cancelled: return .cancelled
            }
        } catch {
            return .unavailable
        }
    }

    /// Brings back what this store account bought before. True when it opened
    /// something for the customer who's signed in.
    public func restore() async throws -> Bool {
        guard let store, portal != nil else { return false }
        try await store.sync()
        var opened = false
        for purchase in await store.current() where await send(purchase)?.hasAccess == true { opened = true }
        return opened
    }

    /// Nil when BusinessDash didn't accept it. The store hands it back later.
    private func send(_ purchase: PlanPurchase) async -> RecordedPurchase? {
        guard let portal, let answer = try? await portal.record(purchase) else { return nil }
        await purchase.finish()
        recorded += 1
        onRecorded?()
        return answer
    }
}

extension PlanList {
    /// Only the prices the store has, with the store's text; plans without one are left out.
    func sold(as items: [StoreProducts.Item], at offers: [String: PlanOffer]) -> PlanList {
        let byPrice = Dictionary(items.map { ($0.priceId, offers[$0.productId]) }, uniquingKeysWith: { first, _ in first })
        return PlanList(
            plans: plans.compactMap { plan in
                let prices = plan.waysToPay.compactMap { price in
                    byPrice[price.id].flatMap(\.self).map { price.sold(as: $0) }
                }
                return prices.isEmpty ? nil : plan.sold(at: prices)
            },
            isSample: false
        )
    }
}

extension SubscriptionPlan {
    /// The website's trial and per-person price are Stripe's, not the store's.
    fileprivate func sold(at prices: [SubscriptionPlanPrice]) -> SubscriptionPlan {
        SubscriptionPlan(
            id: id, name: name, description: description, imageUrl: imageUrl, amountCents: amountCents,
            interval: interval, planGroup: planGroup, trialDays: nil, prices: prices, tagline: tagline,
            highlights: highlights, features: features, isFeatured: isFeatured, perUnit: nil
        )
    }
}

extension SubscriptionPlanPrice {
    fileprivate func sold(as offer: PlanOffer) -> SubscriptionPlanPrice {
        SubscriptionPlanPrice(
            id: id, label: label, kind: kind, interval: interval, intervalCount: intervalCount,
            amountCents: amountCents, currency: currency, isDefault: isDefault, bonuses: [], promotion: nil,
            offer: offer
        )
    }
}
