import BdForms
import BdSignIn
import BusinessDashKit
import Foundation
import Observation
import SwiftUI

/// App-wide BD state: the client, the session store, and who's signed in.
///
/// `@MainActor` because every consumer is a SwiftUI view. Network work still
/// happens off the main actor — `BdClient` is a `Sendable` value type and
/// `URLSession` suspends rather than blocking, so awaiting from here does not
/// stall the UI.
@MainActor
@Observable
public final class BdEnvironment {
    public let configuration: BdConfiguration?
    public let sessions: BdSessionStore

    public private(set) var session: TenantSession?
    /// What the last visit left here has been read. Until then the loading
    /// screen covers the tabs, so nobody sees themselves signed out for a moment.
    public private(set) var isReady = false
    public private(set) var visitorToken: String = ""

    /// The wishlist, the compare picks and recently viewed, on this device.
    public let saved = SavedLists()

    /// The tab on screen, so a screen can send the customer to another one
    /// ("View cart", "Sign in to comment").
    public var tab: BdTab = .shop

    // [bd:devicestore]
    /// The device store: the records each customer last read and the form
    /// submissions BusinessDash doesn't have yet, kept on this device and
    /// forgotten on sign-out. See DeviceStore/BdDeviceStore.swift.
    public let deviceStore = BdDeviceStore()

    /// Whether there's a network, so queued submissions go as soon as there is.
    let connectivity = BdConnectivity()
    // [/bd:devicestore]

    /// Units in the cart, for the Cart tab's badge. Set from every cart
    /// answer (`noteCart`), so it follows adds without a refetch.
    public private(set) var cartCount = 0

    /// Held in memory alongside `session` so `portal` is a plain computed
    /// property rather than something every call site has to await.
    /// The Keychain remains the source of truth across launches.
    private var sessionToken: String? {
        // One customer's answers must never show for the next.
        didSet {
            guard sessionToken != oldValue else { return }
            paywall.clear()
            purchases.follow(portal)
        }
    }

    /// Plans bought through Apple, once `bd add apple-billing` has added that.
    public let purchases = PlanPurchases()

    /// What the signed-in customer may see. Read by `Paywall`.
    public let paywall = PaywallStore()

    /// False when Info.plist has no BD keys. Screens show local fallbacks
    /// and a setup notice instead of empty lists.
    public var isConfigured: Bool { configuration != nil }

    public init(
        configuration: BdConfiguration? = BdConfiguration.fromInfoPlist(),
        sessions: BdSessionStore = BdSessionStore()
    ) {
        self.configuration = configuration
        self.sessions = sessions
        purchases.onRecorded = { [paywall] in paywall.recheck() }
    }

    public var client: BdClient? { configuration?.client }

    /// Checks a stored session and signs out. The callback URL only matters to
    /// BD's hosted sign-in page, which this starter doesn't use.
    public var auth: BdAuth? {
        guard let client else { return nil }
        return BdAuth(client: client, callbackURL: configuration?.authCallbackURL ?? "")
    }

    /// For the native sign-in screen (`BdSignInView`): BD's customer sign-in
    /// routes, called with the publishable key — WorkOS underneath. What the
    /// customer sees once signed in is this business's alone; the login is one
    /// WorkOS user per email, shared with any other business on BD.
    public var signInBackend: BdServerSignInBackend<BdSignInSession>? {
        guard let configuration else { return nil }
        return .businessDash(publishableKey: configuration.publishableKey, host: configuration.host)
    }

    /// Call once on launch. Restores the cart visitor id and revalidates any
    /// stored session token.
    public func bootstrap() async {
        defer { isReady = true }
        visitorToken = await sessions.visitorToken()
        if let cart, let snapshot = try? await cart.snapshot() { noteCart(snapshot) }

        guard let auth else { return }
        let token = await sessions.sessionToken()
        session = await auth.session(token: token)
        sessionToken = session == nil ? nil : token

        // A token the server rejected is dead weight; drop it so the next
        // launch doesn't pay for another round trip to learn the same thing.
        if session == nil, token != nil {
            await sessions.clearSessionToken()
        }
    }

    /// Keeps the session the sign-in screen got.
    public func adopt(_ signedIn: BdSignInSession) async {
        await sessions.setSessionToken(signedIn.sessionToken)
        session = await auth?.session(token: signedIn.sessionToken)
        sessionToken = session == nil ? nil : signedIn.sessionToken
        if session == nil { await sessions.clearSessionToken() }
    }

    /// Deletes the customer's account with this business, then forgets the
    /// session here. Throws when BD couldn't do it; they stay signed in. An
    /// expired session is forgotten too, so they can sign in and try again.
    public func deleteAccount() async throws {
        guard let auth, let sessionToken else { return }
        do {
            try await auth.deleteAccount(token: sessionToken)
        } catch BdError.http(401, _, _, _) {
            await signOut()
            throw BdError.http(status: 401, path: "auth/customer/delete-account", message: "Sign in again, then delete your account.")
        }
        await sessions.clearSessionToken()
        // [bd:devicestore]
        if let owner = session?.user.id { deviceStore.forget(owner: owner) }
        // [/bd:devicestore]
        session = nil
        self.sessionToken = nil
    }

    // [bd:devicestore]
    /// Submissions the signed-in customer made that BusinessDash doesn't have
    /// yet. Signing out forgets them.
    var unsentCount: Int {
        guard let owner = session?.user.id else { return 0 }
        return deviceStore.queued(owner: owner).filter { $0.refusal == nil }.count
    }
    // [/bd:devicestore]

    public func signOut() async {
        // [bd:devicestore]
        if let owner = session?.user.id { deviceStore.forget(owner: owner) }
        // [/bd:devicestore]
        await auth?.signOut()
        await sessions.clearSessionToken()
        session = nil
        sessionToken = nil
    }

    /// Keep the badge in step with what the cart says now.
    public func noteCart(_ snapshot: CartSnapshot) {
        cartCount = snapshot.units
    }

    /// The signed-in customer's session token, for liking and commenting on
    /// posts; nil when nobody is signed in.
    var memberSessionToken: String? { session == nil ? nil : sessionToken }

    /// Whether the customer has this plan or unlock (`nil`: any). Asks
    /// BusinessDash only without a yes from the last five minutes.
    @discardableResult
    public func checkPaywall(_ name: String?) async -> PaywallAccess {
        let (client, token, organization) = (client, memberSessionToken, session?.organizationId)
        return await paywall.check(name) {
            guard let client else { return .signIn }
            return await client.paywall(name, sessionToken: token, organizationID: organization)
        }
    }

    public var cart: CartResource? {
        guard let client, !visitorToken.isEmpty else { return nil }
        return client.cart(visitorToken: visitorToken)
    }

    /// Quizzes: BD with the publishable key, plus the signed-in customer's
    /// session for invitations that need the invited account. A new value
    /// after sign-in or sign-out, so an open `BdQuiz` reloads.
    public var quizzes: BdQuizzes? {
        guard let configuration else { return nil }
        return BdQuizzes(
            host: configuration.host,
            publishableKey: configuration.publishableKey,
            sessionToken: sessionToken
        )
    }

    public var portal: PortalResource? {
        guard let client, let session, let sessionToken else { return nil }
        return client.portal(sessionToken: sessionToken, organizationID: session.organizationId)
    }
}

// Injected with `.environment(bd)` and read with
// `@Environment(BdEnvironment.self)`, which is the idiom for an
// `@Observable` type.
//
// A custom `EnvironmentKey` was the obvious first move and doesn't compile
// under Swift 6: `EnvironmentKey.defaultValue` is a nonisolated static
// requirement, so satisfying it with a `@MainActor` instance crosses an
// isolation boundary and the compiler rejects the conformance. The
// `@Observable` path has no such requirement — there is no default to
// construct off the main actor.

/// The starter's tabs.
public enum BdTab: Hashable, Sendable {
    case shop, cart, blog, chat, account
}
