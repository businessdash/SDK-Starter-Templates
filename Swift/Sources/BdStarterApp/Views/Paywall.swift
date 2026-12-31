import BusinessDashKit
import SwiftUI

/// Part of the app kept for customers who've paid.
///
/// ```swift
/// Paywall("pro") { ReportsView() }   // a plan's key, or an unlock's name
/// Paywall { MembersView() }          // any plan
/// ```
///
/// What's inside isn't built without access. The app itself is in the
/// customer's hands, though: anything private has to come from a server that
/// checks too (`client.paywall` in the BusinessDash SDK).
public struct Paywall<Content: View>: View {
    @Environment(BdEnvironment.self) private var bd
    @Environment(\.scenePhase) private var scenePhase

    private let name: String?
    private let content: () -> Content

    public init(_ name: String? = nil, @ViewBuilder content: @escaping () -> Content) {
        self.name = name
        self.content = content
    }

    public var body: some View {
        Group {
            switch bd.paywall[name] {
            case .allowed: content()
            case nil: ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            case .signIn: PaywallNotice(access: .signIn)
            case .upgrade: PaywallNotice(access: .upgrade)
            case .unavailable: PaywallNotice(access: .unavailable) { await bd.checkPaywall(name) }
            }
        }
        // Again after signing in, after buying, and back from paying in the browser.
        .task(id: PaywallMoment(
            customer: bd.session?.user.id, isActive: scenePhase == .active, asksAgain: bd.paywall.asksAgain
        )) {
            await bd.checkPaywall(name)
        }
    }
}

private struct PaywallMoment: Hashable {
    let customer: String?
    let isActive: Bool
    let asksAgain: Int
}

/// What shows in place of what's kept back.
struct PaywallNotice: View {
    @Environment(BdEnvironment.self) private var bd
    let access: PaywallAccess
    var retry: (() async -> Void)?

    var body: some View {
        switch access {
        case .allowed:
            EmptyView()
        case .signIn:
            notice("Sign in to see this", "lock", "This is for customers with a plan. Sign in to check yours.") {
                Button("Sign in") { bd.tab = .account }
            }
        case .upgrade:
            notice("This is part of a paid plan", "star.circle", "Choose a plan to open it.") {
                NavigationLink("See plans") { PlansView() }
            }
        case .unavailable:
            notice("We couldn't check your plan", "wifi.exclamationmark", "Please try again in a minute.") {
                if let retry { Button("Try again") { Task { await retry() } } }
            }
        }
    }

    private func notice(
        _ title: LocalizedStringKey, _ image: String, _ text: LocalizedStringKey, @ViewBuilder action: () -> some View
    ) -> some View {
        ContentUnavailableView {
            Label(title, systemImage: image)
        } description: {
            Text(text)
        } actions: {
            action().buttonStyle(.borderedProminent).controlSize(.large)
        }
    }
}
