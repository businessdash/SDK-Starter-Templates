import BusinessDashKit
import SwiftUI

// The Plans screen's parts. `PlansView` lays them out; each takes plain
// values, so you can move, restyle, drop or replace any of them.

public struct PlansHeader: View {
    public let isBilledByApple: Bool

    public init(isBilledByApple: Bool = false) { self.isBilledByApple = isBilledByApple }

    public var body: some View {
        VStack(spacing: 6) {
            Text("Choose your plan").font(.largeTitle.bold())
            Text(isBilledByApple ? "You pay with your Apple account." : "Payment is handled securely by Stripe.")
                .foregroundStyle(.secondary)
        }
        .multilineTextAlignment(.center)
        .padding(.top, 12)
    }
}

/// A soft wash of the app's accent colour behind the cards.
public struct PlansBackground: View {
    public init() {}

    public var body: some View {
        LinearGradient(
            colors: [Color.accentColor.opacity(0.22), Color.purple.opacity(0.10), .clear],
            startPoint: .topLeading, endPoint: .bottomTrailing
        )
    }
}

public struct SamplePlansNotice: View {
    public init() {}

    public var body: some View {
        Label("Sample plans. Publish your own in BusinessDash under Store > Plans and they replace these.", systemImage: "info.circle")
            .font(.callout)
            .padding(12)
            .background(.yellow.opacity(0.2), in: .rect(cornerRadius: 12))
    }
}

/// An App Store copy where web checkout isn't allowed: no prices, no link.
public struct PlansNotSoldHere: View {
    public init() {}

    public var body: some View {
        ContentUnavailableView(
            "Plans aren't sold in this app",
            systemImage: "person.crop.circle.badge.checkmark",
            description: Text("Already have a plan? Sign in from the Account tab to use it here.")
        )
    }
}

/// What Apple asks for beside plans it bills: how renewal works, restoring,
/// managing, and links to your terms and privacy policy. App Review rejects an
/// app without those two links, so give both.
public struct ApplePlansFooter: View {
    public let terms: URL?
    public let privacy: URL?
    public let isRestoring: Bool
    public let onRestore: () -> Void

    public init(terms: URL?, privacy: URL?, isRestoring: Bool, onRestore: @escaping () -> Void) {
        self.terms = terms
        self.privacy = privacy
        self.isRestoring = isRestoring
        self.onRestore = onRestore
    }

    public var body: some View {
        VStack(spacing: 12) {
            Text("Plans that repeat renew by themselves, at the price shown, until you cancel. Cancel in your Apple account at least a day before the next renewal.")
                .font(.footnote)
                .foregroundStyle(.secondary)
            Button(isRestoring ? "Restoring…" : "Restore purchases", action: onRestore)
                .buttonStyle(.bordered)
                .disabled(isRestoring)
            if let manage = URL(string: "https://apps.apple.com/account/subscriptions") {
                Link("Manage subscriptions", destination: manage)
            }
            HStack(spacing: 20) {
                if let terms { Link("Terms", destination: terms) }
                if let privacy { Link("Privacy policy", destination: privacy) }
            }
        }
        .font(.callout)
        .multilineTextAlignment(.center)
        .frame(maxWidth: 520)
    }
}

public struct HeldPlanBanner: View {
    public let plan: PlanSummary

    public init(plan: PlanSummary) { self.plan = plan }

    public var body: some View {
        HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text("Your plan: \(plan.name)").font(.headline)
                Text(plan.note).font(.subheadline).foregroundStyle(.secondary)
            }
            Spacer(minLength: 12)
            AccountBadge(plan.badge, active: !plan.cancelPending)
        }
        .padding(16)
        .background(.background.secondary, in: .rect(cornerRadius: 16))
    }
}

public struct BillingPeriodPicker: View {
    @Binding public var period: BillingPeriod

    public init(period: Binding<BillingPeriod>) { _period = period }

    public var body: some View {
        Picker("Billing", selection: $period) {
            ForEach(BillingPeriod.allCases) { Text($0.label).tag($0) }
        }
        .pickerStyle(.segmented)
        .labelsHidden()
        .frame(maxWidth: 320)
    }
}

/// The cards: side by side at one height when they all fit, else as many to a
/// row as there's room for. One column on an iPhone or in a narrow Mac window.
public struct PlanCards: View {
    public let list: PlanList
    public let period: BillingPeriod
    public let busyPlanID: String?
    public let isSignedIn: Bool
    public let onChoose: (SubscriptionPlan, SubscriptionPlanPrice) -> Void

    /// Larger text needs wider cards, so fewer of them share a row.
    @ScaledMetric(relativeTo: .body) private var cardWidth: CGFloat = 250
    @State private var room = CGFloat.infinity

    public init(
        list: PlanList, period: BillingPeriod, busyPlanID: String?, isSignedIn: Bool,
        onChoose: @escaping (SubscriptionPlan, SubscriptionPlanPrice) -> Void
    ) {
        self.list = list
        self.period = period
        self.busyPlanID = busyPlanID
        self.isSignedIn = isSignedIn
        self.onChoose = onChoose
    }

    public var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(alignment: .top, spacing: 18) {
                ForEach(list.plans) { card($0).frame(minWidth: cardWidth, idealWidth: cardWidth, maxWidth: max(380, cardWidth), maxHeight: .infinity) }
            }
            .fixedSize(horizontal: false, vertical: true)
            LazyVGrid(columns: [GridItem(.adaptive(minimum: min(cardWidth, room), maximum: max(460, cardWidth)), spacing: 18, alignment: .top)], spacing: 18) {
                ForEach(list.plans) { card($0) }
            }
        }
        .frame(maxWidth: .infinity)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { room = max($0, 1) }
    }

    private func card(_ plan: SubscriptionPlan) -> some View {
        PlanCard(
            plan: plan, period: period, isSample: list.isSample, isSignedIn: isSignedIn,
            isBusy: busyPlanID == plan.id, isDisabled: busyPlanID != nil
        ) { onChoose(plan, $0) }
    }
}

public struct PlanCard: View {
    public let plan: SubscriptionPlan
    public let period: BillingPeriod
    public let isSample: Bool
    public let isSignedIn: Bool
    public let isBusy: Bool
    public let isDisabled: Bool
    public let onChoose: (SubscriptionPlanPrice) -> Void

    @State private var pickedPriceID: String?

    public init(
        plan: SubscriptionPlan, period: BillingPeriod, isSample: Bool, isSignedIn: Bool, isBusy: Bool, isDisabled: Bool,
        onChoose: @escaping (SubscriptionPlanPrice) -> Void
    ) {
        self.plan = plan
        self.period = period
        self.isSample = isSample
        self.isSignedIn = isSignedIn
        self.isBusy = isBusy
        self.isDisabled = isDisabled
        self.onChoose = onChoose
    }

    private var isFeatured: Bool { plan.isFeatured == true }

    private var price: SubscriptionPlanPrice? {
        plan.waysToPay.first { $0.id == pickedPriceID } ?? plan.price(for: period)
    }

    private var action: String {
        if isSample { return "Sample plan" }
        if isBusy { return "Opening checkout…" }
        if !isSignedIn { return "Sign in to choose" }
        return "Choose \(plan.name)"
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            // A name too long to share the line gets it to itself.
            ViewThatFits(in: .horizontal) {
                HStack(alignment: .firstTextBaseline) {
                    name
                    Spacer(minLength: 8)
                    badge
                }
                VStack(alignment: .leading, spacing: 8) {
                    badge
                    name
                }
            }
            if let tagline = plan.tagline { Text(tagline).foregroundStyle(.secondary) }
            if let price { priceText(price) }
            if plan.hasOtherPrices {
                Picker("How to pay", selection: Binding(get: { price?.id }, set: { pickedPriceID = $0 })) {
                    ForEach(plan.waysToPay) { Text("\($0.label): \($0.text)").tag(Optional($0.id)) }
                }
            }
            if let description = plan.description, !description.isEmpty { Text(description).font(.callout) }
            ForEach(Array(plan.included.enumerated()), id: \.offset) { _, feature in
                Label {
                    Text(feature.text + (feature.comingSoon ? " (coming soon)" : ""))
                } icon: {
                    Image(systemName: feature.comingSoon ? "clock" : "checkmark.circle.fill").foregroundStyle(Color.accentColor)
                }
                .font(.callout)
            }
            Spacer(minLength: 0)
            if let price {
                Button { onChoose(price) } label: { Text(action).frame(maxWidth: .infinity, minHeight: 30) }
                    .buttonStyle(.borderedProminent)
                    .disabled(isSample || isDisabled)
            }
        }
        .padding(20)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(.background, in: .rect(cornerRadius: 22))
        .overlay {
            RoundedRectangle(cornerRadius: 22)
                .strokeBorder(isFeatured ? Color.accentColor : .secondary.opacity(0.25), lineWidth: isFeatured ? 2 : 1)
        }
    }

    private var name: some View { Text(plan.name).font(.title2.bold()) }

    @ViewBuilder private var badge: some View {
        if isSample {
            AccountBadge("Sample", active: false)
        } else if isFeatured {
            AccountBadge("Most popular", active: true)
        }
    }

    private func priceText(_ price: SubscriptionPlanPrice) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(price.text).font(.title3.weight(.semibold))
            Group {
                if let perPerson = plan.perPersonText(currency: price.currency) { Text(perPerson) }
                if let promotion = price.promotion { Text(promotion.description) }
                if let days = plan.trialDays, days > 0, price.kind == "recurring" {
                    Text("\(days)-day free trial for new subscribers")
                }
            }
            .font(.footnote)
            .foregroundStyle(.secondary)
        }
    }
}

/// What each plan includes, side by side. It scrolls sideways when the plans
/// don't fit, so nothing is cut off on a phone.
public struct PlanComparison: View {
    public let list: PlanList

    public init(list: PlanList) { self.list = list }

    public var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Compare plans").font(.title2.bold())
            ViewThatFits(in: .horizontal) {
                table
                ScrollView(.horizontal) { table }
            }
        }
        .padding(20)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.background, in: .rect(cornerRadius: 22))
    }

    private var table: some View {
        Grid(alignment: .leading, horizontalSpacing: 20, verticalSpacing: 12) {
            GridRow {
                Text("Feature")
                ForEach(list.plans) {
                    Text($0.name)
                        .multilineTextAlignment(.center)
                        .fixedSize(horizontal: false, vertical: true)
                        .frame(idealWidth: 120, maxWidth: 160)
                        .gridColumnAlignment(.center)
                }
            }
            .font(.headline)
            Divider()
            ForEach(list.allFeatures, id: \.self) { feature in
                GridRow {
                    // Wraps at any text size, so a phone always shows there are plans beside it.
                    Text(feature)
                        .fixedSize(horizontal: false, vertical: true)
                        .frame(minWidth: 130, idealWidth: 160, maxWidth: 160, alignment: .leading)
                    ForEach(list.plans) { plan in
                        mark(plan.included.first { $0.text == feature }, in: plan)
                    }
                }
            }
        }
    }

    @ViewBuilder private func mark(_ feature: SubscriptionPlanFeature?, in plan: SubscriptionPlan) -> some View {
        if feature?.comingSoon == true {
            Text("Coming soon").font(.footnote).foregroundStyle(.secondary)
                .accessibilityLabel("Coming soon in \(plan.name)")
        } else {
            Image(systemName: feature == nil ? "minus" : "checkmark.circle.fill")
                .foregroundStyle(feature == nil ? .secondary : Color.accentColor)
                .accessibilityLabel(feature == nil ? "Not in \(plan.name)" : "Included in \(plan.name)")
        }
    }
}
