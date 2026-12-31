import Crypto
import Foundation
import Vapor

/// Whether a customer may see something kept for paying ones. Not allowed means
/// closed, whatever the reason.
struct PaywallAccess: Content, Equatable {
    enum Reason: String, Content {
        /// What let them in.
        case plan, unlock, staff
        /// Nobody is signed in.
        case signIn = "sign_in"
        /// Signed in, without it.
        case upgrade
        /// Business Dash couldn't say.
        case unavailable
    }

    /// The words the `paywall-notice` view shows in its place.
    struct Notice: Content, Equatable {
        let title: String
        let body: String
        let action: String?
    }

    let allowed: Bool
    let reason: Reason
    /// Where they can do something about it: sign-in, or the plans page.
    let href: String?
    let notice: Notice?

    static let signInPath = "/my-account"
    static let plansPath = "/subscriptions"

    init(_ reason: Reason, returnTo: String? = nil) {
        self.reason = reason
        switch reason {
        case .plan, .unlock, .staff:
            allowed = true
            href = nil
            notice = nil
        case .signIn:
            allowed = false
            href = Self.safePath(returnTo).map { "\(Self.signInPath)?next=\($0.queryEscaped)" } ?? Self.signInPath
            notice = Notice(
                title: "Sign in to see this",
                body: "This is for customers with a plan. Sign in to check yours.",
                action: "Sign in"
            )
        case .upgrade:
            allowed = false
            href = Self.plansPath
            notice = Notice(title: "This is part of a paid plan", body: "Choose a plan to open it.", action: "See plans")
        case .unavailable:
            allowed = false
            href = Self.plansPath
            notice = Notice(title: "We couldn't check your plan", body: "Please try again in a minute.", action: nil)
        }
    }

    /// `path` when it's on this site, else nil. A browser drops tabs and line
    /// breaks, which can turn "/\t/x" into "//x", so none are allowed.
    static func safePath(_ path: String?) -> String? {
        guard
            let path, path.utf8.count <= 512, path.hasPrefix("/"), !path.hasPrefix("//"),
            path.unicodeScalars.allSatisfy({ $0.value > 0x1F && $0.value != 0x7F && $0 != "\\" })
        else { return nil }
        return path
    }
}

/// Thrown by `req.paywall(…)`: Vapor answers it with the redirect.
struct PaywallClosed: AbortError {
    let access: PaywallAccess

    var status: HTTPResponseStatus { access.reason == .unavailable ? .serviceUnavailable : .seeOther }
    var reason: String { access.notice.map { "\($0.title). \($0.body)" } ?? "" }
    var headers: HTTPHeaders {
        var headers = HTTPHeaders([("Cache-Control", "no-store")])
        // Not to the plans page when nobody could say: they may have paid.
        if access.reason != .unavailable, let href = access.href { headers.replaceOrAdd(name: .location, value: href) }
        return headers
    }
}

extension Request {
    /// Stops here unless the signed-in customer may see what's kept for `name`:
    ///
    ///     try await req.paywall("pro")   // a plan's key or id, or an unlock's name
    ///     try await req.paywall()        // any plan
    ///
    /// Call it before loading what's behind it. Signed out, they go to sign in
    /// and come back; without the plan, they go to the plans page. For whole
    /// routes use `app.grouped(Paywall("pro"))`.
    @discardableResult
    func paywall(_ name: String? = nil) async throws -> PaywallAccess {
        let access = await paywallAccess(name)
        guard access.allowed else { throw PaywallClosed(access: access) }
        return access
    }

    /// The same answer without stopping, for part of a page: pass it to the
    /// view, then `#if(access.allowed): … #else: #extend("paywall-notice") #endif`.
    ///
    /// `fresh` asks again even if the answer was yes in the last five minutes.
    func paywallAccess(_ name: String? = nil, organizationId: String? = nil, fresh: Bool = false) async -> PaywallAccess {
        // A form's address can't be opened after signing in.
        let returnTo = method == .GET ? url.string : nil
        guard let token = cookies["bd_session"]?.string.nilIfEmpty else { return PaywallAccess(.signIn, returnTo: returnTo) }
        guard let bd else { return PaywallAccess(.unavailable) }

        let portal = PortalResource(client: bd, sessionToken: token, organizationId: organizationId)
        // Names the site and the customer, so nobody gets another's answer.
        // Every part is written with its length, so two can't run together.
        let key = [bd.baseURL, bd.siteID, organizationId ?? "-", token, name.map { "=\($0)" } ?? "-"]
            .map { "\($0.utf8.count):\($0)" }.joined()
        let reason = await application.paywallMemory.read(SHA256.hash(data: Data(key.utf8)).hex, fresh: fresh) {
            await portal.paywallReason(name)
        }
        return PaywallAccess(reason, returnTo: returnTo)
    }
}

extension PortalResource {
    /// Asks Business Dash, which decides. Anything unexpected stays closed.
    fileprivate func paywallReason(_ name: String?) async -> PaywallAccess.Reason {
        do {
            let answer = try await paywall(name)
            switch answer["allowed"]?.boolValue {
            case true?:
                let reason = answer.string("reason")
                return reason == "unlock" ? .unlock : reason == "staff" ? .staff : .plan
            case false?: return .upgrade
            case nil: return .unavailable
            }
        } catch BdError.http(status: 401, _, _) {
            // A session that has expired is a visitor who has to sign in again.
            return .signIn
        } catch {
            return .unavailable
        }
    }
}

/// What the paywall answered, so pages don't ask every time. A yes is kept for
/// five minutes. A no never is: someone who has just paid gets in on their next
/// page, without signing out. Asking twice at the same moment is one call.
actor PaywallMemory {
    static let keep: TimeInterval = 5 * 60
    private static let mostKept = 5_000

    private var kept: [String: (reason: PaywallAccess.Reason, until: Date)] = [:]
    private var asking: [String: Task<PaywallAccess.Reason, Never>] = [:]
    private let now: @Sendable () -> Date

    init(now: @escaping @Sendable () -> Date = { Date() }) { self.now = now }

    func read(
        _ key: String,
        fresh: Bool = false,
        ask: @escaping @Sendable () async -> PaywallAccess.Reason
    ) async -> PaywallAccess.Reason {
        if !fresh, let known = kept[key], known.until > now() { return known.reason }
        if let waiting = asking[key] { return await waiting.value }

        let mine = Task { await ask() }
        asking[key] = mine
        let reason = await mine.value
        asking[key] = nil
        kept[key] = nil
        if PaywallAccess(reason).allowed {
            if kept.count >= Self.mostKept {
                let time = now()
                kept = kept.filter { $0.value.until > time }
                if kept.count >= Self.mostKept { kept = [:] }
            }
            kept[key] = (reason, now().addingTimeInterval(Self.keep))
        }
        return reason
    }
}

extension Application {
    private struct PaywallMemoryKey: StorageKey {
        typealias Value = PaywallMemory
    }

    /// Set in `configure`, before the first request.
    var paywallMemory: PaywallMemory {
        get {
            if let existing = storage[PaywallMemoryKey.self] { return existing }
            let memory = PaywallMemory()
            storage[PaywallMemoryKey.self] = memory
            return memory
        }
        set { storage[PaywallMemoryKey.self] = newValue }
    }
}
