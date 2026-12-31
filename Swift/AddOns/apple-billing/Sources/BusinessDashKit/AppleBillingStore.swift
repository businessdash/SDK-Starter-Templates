import Foundation
import StoreKit

/// Apple's side of selling a plan: its prices, its payment sheet, and the
/// signed receipts BusinessDash checks.
struct AppleBillingStore: PlanStore {
    func offers(for productIDs: [String]) async throws -> [String: PlanOffer] {
        let products = try await StoreKit.Product.products(for: productIDs)
        return Dictionary(
            products.map { ($0.id, PlanOffer(productID: $0.id, text: Self.price($0))) }, uniquingKeysWith: { first, _ in first }
        )
    }

    func buy(_ productID: String, accountToken: UUID, show: ShowPurchaseSheet) async throws -> PlanStoreResult {
        guard let product = try await StoreKit.Product.products(for: [productID]).first else {
            throw BdError.configuration("App Store Connect has no product \(productID) for this app.")
        }
        // The token ties the receipt to the customer who's signed in.
        switch try await show(product, [.appAccountToken(accountToken)]) {
        case .success(let result): return .bought(Self.purchase(result))
        case .pending: return .pending
        case .userCancelled: return .cancelled
        @unknown default: return .cancelled
        }
    }

    func unfinished() async -> [PlanPurchase] {
        var all: [PlanPurchase] = []
        for await result in Transaction.unfinished { all.append(Self.purchase(result)) }
        return all
    }

    func current() async -> [PlanPurchase] {
        var all: [PlanPurchase] = []
        for await result in Transaction.currentEntitlements { all.append(Self.purchase(result)) }
        return all
    }

    func sync() async throws { try await AppStore.sync() }

    func updates() -> AsyncStream<PlanPurchase> {
        AsyncStream { continuation in
            let task = Task {
                for await result in Transaction.updates { continuation.yield(Self.purchase(result)) }
                continuation.finish()
            }
            continuation.onTermination = { _ in task.cancel() }
        }
    }

    /// Unchecked here on purpose: BusinessDash checks Apple's signature, and a
    /// changed app could skip any check made on the device.
    private static func purchase(_ result: VerificationResult<Transaction>) -> PlanPurchase {
        let transaction = result.unsafePayloadValue
        return PlanPurchase(
            productID: transaction.productID, accountToken: transaction.appAccountToken,
            signed: result.jwsRepresentation, finish: { await transaction.finish() }
        )
    }

    private static func price(_ product: StoreKit.Product) -> String {
        guard let period = product.subscription?.subscriptionPeriod else { return "\(product.displayPrice) once" }
        // Apple calls a week "7 days" in some places.
        let (value, unit) = period.unit == .day && period.value == 7 ? (1, .week) : (period.value, period.unit)
        let name = switch unit {
        case .day: "day"
        case .week: "week"
        case .month: "month"
        case .year: "year"
        @unknown default: "period"
        }
        return "\(product.displayPrice)/\(value == 1 ? name : "\(value) \(name)s")"
    }
}
