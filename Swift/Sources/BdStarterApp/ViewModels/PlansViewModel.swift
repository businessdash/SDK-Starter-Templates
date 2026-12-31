import BusinessDashKit
import Foundation
import Observation

/// The plans on sale, and paying for one: on Stripe's page, or through Apple.
@MainActor
@Observable
final class PlansViewModel: ScreenViewModel {
    var bd: BdEnvironment?
    /// What this app's setting and the store's rules allow. Set before `load()`.
    var policy: PlanCheckoutPolicy = .off
    /// Where plans are paid for here; nil until it's known. Selling through
    /// Apple, BusinessDash can answer web checkout for the customer's country.
    private(set) var checkout: PlanCheckoutPolicy?

    private(set) var state: LoadState<PlanList> = .loading
    /// The plan the signed-in customer has now.
    private(set) var held: PlanSummary?
    private(set) var busyPlanID: String?
    /// Checkout is open in the browser, so "I've paid" makes sense.
    private(set) var isAwaitingPayment = false
    private(set) var message: String?
    private(set) var isRestoring = false

    func load() async {
        await load(client: client, portal: bd?.portal, purchases: policy == .apple ? bd?.purchases : nil)
    }

    /// Without keys the app has no plans to ask for, so the samples show.
    func load(client: BdClient?, portal: PortalResource?, purchases: PlanPurchases? = nil) async {
        var place = policy
        if let client {
            state = await LoadState {
                let list = PlanList(published: try await client.subscriptions.plans().items)
                guard let purchases else { return list }
                let sale = try await purchases.plansOnSale(list, client: client)
                place = sale.checkout
                return sale.list
            }
        } else {
            state = .loaded(.samples)
        }
        checkout = place
        await refreshHeld(portal: portal)
    }

    func refreshHeld(portal: PortalResource?) async {
        guard let portal else {
            held = nil
            return
        }
        // Unreadable is not "no plan": keep what was known.
        guard let answer = try? await portal.subscription() else { return }
        held = PlanSummary(answer)
        if held != nil { isAwaitingPayment = false }
    }

    /// The customer says they've paid. BusinessDash decides, never the app.
    func checkPayment() async {
        await refreshHeld(portal: bd?.portal)
        message = held == nil ? "We don't see your payment yet. It can take a minute, so please check again shortly." : nil
    }

    /// Buys a plan through Apple. BusinessDash is asked first, and again with
    /// Apple's receipt; the plan opens when it accepts that.
    func buy(plan: SubscriptionPlan, price: SubscriptionPlanPrice, show: ShowPurchaseSheet) async {
        await buy(plan: plan, price: price, purchases: bd?.purchases, portal: bd?.portal, show: show)
    }

    func buy(
        plan: SubscriptionPlan, price: SubscriptionPlanPrice, purchases: PlanPurchases?, portal: PortalResource?,
        show: ShowPurchaseSheet
    ) async {
        guard let purchases, let offer = price.offer, busyPlanID == nil else { return }
        guard case .loaded(let list) = state, !list.isSample else { return }
        busyPlanID = plan.id
        message = nil
        let outcome = await purchases.buy(offer.productID, planID: plan.id, show: show)
        busyPlanID = nil
        message = Self.text(for: outcome)
        if outcome == .bought { await refreshHeld(portal: portal) }
        // What's sold here, or how, changed since the plans were read.
        if outcome == .closed || outcome == .useWebCheckout { await load() }
    }

    /// Brings back what this Apple account bought before.
    func restore() async {
        guard let purchases = bd?.purchases else { return }
        guard bd?.portal != nil else {
            message = "Sign in first, then restore your purchases."
            return
        }
        isRestoring = true
        defer { isRestoring = false }
        do {
            let opened = try await purchases.restore()
            message = opened ? "Your plan is back." : "This Apple account has no plan for the account you're signed in to."
            if opened { await refreshHeld(portal: bd?.portal) }
        } catch {
            message = "Your purchases couldn't be restored. Please try again."
        }
    }

    static func text(for outcome: PurchaseOutcome) -> String? {
        switch outcome {
        case .bought: "Thank you. Your plan is open."
        case .cancelled: nil
        case .pending: "Your purchase is waiting for approval. The plan opens once it's approved."
        case .signIn: "Your sign-in has expired. Sign in again to choose a plan."
        case .closed: "Plans aren't sold in this app right now. You haven't been charged."
        case .useWebCheckout: "In your country, plans are paid for in the browser. You haven't been charged. Choose your plan again to go there."
        case .heldElsewhere: "You already have this plan from our website, so you'd pay twice. You haven't been charged."
        case .otherAccount: "This Apple account already pays for a plan on another account here. Sign in to that one to use it."
        case .unavailable: "We couldn't start the purchase. You haven't been charged. Please try again."
        case .unconfirmed: "Apple took your payment and we're still confirming it. There's no need to buy again."
        }
    }

    func startCheckout(plan: SubscriptionPlan, price: SubscriptionPlanPrice) async -> URL? {
        await startCheckout(plan: plan, price: price, client: client, sessionToken: bd?.memberSessionToken)
    }

    /// The Stripe page to open, or nil with the reason in `message`.
    func startCheckout(
        plan: SubscriptionPlan, price: SubscriptionPlanPrice, client: BdClient?, sessionToken: String?
    ) async -> URL? {
        guard let client, let sessionToken, busyPlanID == nil else { return nil }
        guard case .loaded(let list) = state, !list.isSample else { return nil }
        busyPlanID = plan.id
        message = nil
        defer { busyPlanID = nil }
        let input = PlanCheckoutInput(
            successURL: "bdstarter://plans/success?session_id={CHECKOUT_SESSION_ID}",
            cancelURL: "bdstarter://plans/cancel",
            priceId: price.id
        )
        do {
            let url = try await client.subscriptions.startCheckout(id: plan.id, input: input, sessionToken: sessionToken).stripeURL
            isAwaitingPayment = url != nil
            if url == nil { message = "We couldn't start checkout. Please try again." }
            return url
        } catch BdError.http(401, _, _, _) {
            message = "Your sign-in has expired. Sign in again to choose a plan."
        } catch BdError.http(let status, _, let reason, _) where status < 500 {
            // A plan already held, a price just withdrawn: BusinessDash says why.
            message = reason
        } catch {
            message = "We couldn't start checkout. Please try again."
        }
        return nil
    }
}
