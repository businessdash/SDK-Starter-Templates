import BusinessDashKit
import Observation

/// The signed-in customer's account: their jobs and invoices, and their plan.
@MainActor
@Observable
final class AccountViewModel: ScreenViewModel {
    var bd: BdEnvironment?

    /// Null before the first load — distinct from `.loading`, because a
    /// signed-out customer has nothing to load rather than something pending.
    private(set) var state: LoadState<CustomerWorkBundle>?
    private(set) var changingPlan = false
    private(set) var planError: String?

    private var subscription: JSONValue?
    private var planChange: PlanChange?
    /// Whose account is on screen: person and business.
    private var owner: String?

    /// Nil without a plan, and when the plan can't be read.
    var plan: PlanSummary? { PlanSummary(subscription, change: planChange) }

    /// False while it loads, and with no plan and none on sale.
    var showsPlan: Bool { PlanSummary.isShown(subscription, error: planError) }

    func load() async {
        let owner = bd?.session.map { "\($0.user.id)|\($0.organizationId)" }
        await load(with: bd?.portal, owner: owner)
    }

    /// Someone else's account starts empty, so nobody sees the previous
    /// customer's work while theirs loads.
    func load(with portal: PortalResource?, owner: String?) async {
        if owner != self.owner {
            self.owner = owner
            state = nil
            subscription = nil
            planChange = nil
            planError = nil
        }
        guard let portal else { return }
        if state == nil { state = .loading }

        async let work = try? portal.work()
        async let held = try? portal.subscription()
        let (loadedWork, loadedPlan) = await (work, held)
        // The customer changed, or left, while this was on its way.
        guard owner == self.owner, !Task.isCancelled else { return }
        state = loadedWork.map(LoadState.loaded) ?? .failed(AccountText.jobsFailed, isUnavailable: false)
        subscription = loadedPlan
    }

    func changePlan() async {
        await changePlan(with: bd?.portal)
    }

    /// Cancels at the end of the paid period, or takes a pending cancel back.
    func changePlan(with portal: PortalResource?) async {
        guard let portal, let plan, plan.canChange, !changingPlan else { return }
        let owner = owner
        changingPlan = true
        planError = nil
        defer { changingPlan = false }
        do {
            _ = try await plan.cancelPending ? portal.resumeSubscription() : portal.cancelSubscription()
            if owner == self.owner { planChange = plan.cancelPending ? .resumed : .cancelled }
        } catch {
            if owner == self.owner { planError = AccountText.planFailed }
        }
    }
}
