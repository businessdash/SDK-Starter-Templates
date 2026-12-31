import BusinessDashKit
import StoreKit
import SwiftUI

/// The plans a customer can choose from, fed by Store > Plans in BusinessDash.
/// Until the first plan is published there it shows made-up ones, labelled as
/// samples, whose buttons do nothing.
///
/// It's laid out from the parts in PlanParts.swift. Payment happens on
/// Stripe's page in the browser; `PlanCheckoutPolicy` says when that's allowed.
/// After `bd add apple-billing` it goes through Apple, or stays in the browser
/// where BusinessDash says so for the customer's App Store country.
public struct PlansView: View {
    @Environment(BdEnvironment.self) private var bd
    @Environment(\.openURL) private var openURL
    @Environment(\.purchase) private var purchase
    @Environment(\.scenePhase) private var scenePhase
    @State private var model = PlansViewModel()
    @State private var period = BillingPeriod.month

    // Selling through Apple? App Review wants both links on this screen.
    private let terms: URL? = nil
    private let privacy: URL? = nil

    public init() {}

    public var body: some View {
        ScrollView {
            VStack(spacing: 24) {
                PlansHeader(isBilledByApple: model.checkout == .apple)
                if let held = model.held { HeldPlanBanner(plan: held) }
                LoadableView(state: model.state, retry: model.load) { list in
                    if list.isSample || (sellsHere && !list.plans.isEmpty) {
                        plans(list)
                    } else if model.checkout != nil {
                        PlansNotSoldHere()
                    }
                }
                if let message = model.message {
                    Text(message).font(.callout).multilineTextAlignment(.center)
                }
                if model.checkout == .apple {
                    ApplePlansFooter(terms: terms, privacy: privacy, isRestoring: model.isRestoring) {
                        Task { await model.restore() }
                    }
                }
                if model.isAwaitingPayment {
                    Button("I've completed checkout", systemImage: "arrow.clockwise") {
                        Task { await model.checkPayment() }
                    }
                    .buttonStyle(.bordered)
                }
            }
            .padding()
            .frame(maxWidth: 1180)
            .frame(maxWidth: .infinity)
        }
        .background { PlansBackground().ignoresSafeArea() }
        .navigationTitle("Plans")
        .task(id: bd.session?.user.id) {
            model.bind(bd)
            await showPlans()
        }
        // They moved their Apple account to another country's App Store.
        .task { for await _ in Storefront.updates { await showPlans() } }
        // A purchase approved or restored while this is open.
        .onChange(of: bd.purchases.recorded) { Task { await model.refreshHeld(portal: bd.portal) } }
        // Back from the browser: the payment may have gone through.
        .onChange(of: scenePhase) { _, phase in
            guard phase == .active, model.isAwaitingPayment else { return }
            Task { await model.refreshHeld(portal: bd.portal) }
        }
        .refreshable { await model.load() }
    }

    private var sellsHere: Bool { model.checkout == .browser || model.checkout == .apple }

    private func showPlans() async {
        model.policy = await Self.checkoutPolicy(canSellThroughApple: bd.purchases.isAdded)
        await model.load()
    }

    @ViewBuilder
    private func plans(_ list: PlanList) -> some View {
        if list.isSample { SamplePlansNotice() }
        if list.hasMonthlyAndYearly { BillingPeriodPicker(period: $period) }
        PlanCards(list: list, period: period, busyPlanID: model.busyPlanID, isSignedIn: bd.session != nil) { plan, price in
            guard bd.session != nil else {
                bd.tab = .account
                return
            }
            Task {
                if model.checkout == .apple {
                    await model.buy(plan: plan, price: price) { try await purchase($0, options: $1) }
                } else if let url = await model.startCheckout(plan: plan, price: price) { openURL(url) }
            }
        }
        if list.plans.count > 1, !list.allFeatures.isEmpty { PlanComparison(list: list) }
    }

    private static func checkoutPolicy(canSellThroughApple: Bool) async -> PlanCheckoutPolicy {
        let policy = PlanCheckoutPolicy.decide(
            setting: Bundle.main.object(forInfoDictionaryKey: "BDPlanCheckout") as? String,
            isFromAppStore: isFromAppStore,
            storeCountry: await Storefront.current?.countryCode
        )
        // Set to `apple` without the code for it: `bd add apple-billing` adds that.
        return policy == .apple && !canSellThroughApple ? .off : policy
    }

    /// The Mac App Store puts a receipt in the app; a copy handed out directly has none.
    private static var isFromAppStore: Bool {
        #if os(macOS)
        FileManager.default.fileExists(atPath: Bundle.main.bundleURL.appending(path: "Contents/_MASReceipt/receipt").path)
        #else
        true
        #endif
    }
}

#Preview("Sample plans") {
    ScrollView {
        PlanCards(list: .samples, period: .month, busyPlanID: nil, isSignedIn: false) { _, _ in }
        PlanComparison(list: .samples)
    }
    .padding()
}
