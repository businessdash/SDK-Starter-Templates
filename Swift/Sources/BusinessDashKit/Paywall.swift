import Foundation
import Observation

/// Whether a customer may see something kept for paying customers.
public enum PaywallAccess: Sendable, Equatable {
    case allowed
    /// Nobody is signed in, or their session has expired.
    case signIn
    /// Signed in, without a plan or unlock that opens it.
    case upgrade
    /// BusinessDash couldn't say, so it stays closed.
    case unavailable
}

extension BdClient {
    /// Asks BusinessDash whether the customer has a plan (its key or id) or an
    /// unlock by this name. `nil` means any of them.
    ///
    /// ```swift
    /// let access = await client.paywall("pro", sessionToken: token)
    /// ```
    ///
    /// Screens use `Paywall("pro") { … }`, which remembers the answer.
    public func paywall(_ name: String?, sessionToken: String?, organizationID: String? = nil) async -> PaywallAccess {
        guard let sessionToken else { return .signIn }
        do {
            let answer: PaywallAnswer = try await get(
                "customer-portal/paywall", query: ["name": name],
                headers: portal(sessionToken: sessionToken, organizationID: organizationID).headers
            )
            return answer.allowed ? .allowed : .upgrade
        } catch BdError.http(401, _, _, _) {
            return .signIn
        } catch {
            return .unavailable
        }
    }
}

private struct PaywallAnswer: Decodable, Sendable {
    let allowed: Bool
}

/// The app's paywall answers, shared by every screen, so opening a screen
/// doesn't ask BusinessDash again.
///
/// A yes is kept for five minutes and a no never is: a customer who has just
/// paid gets in without signing out, and a plan that has ended closes soon.
@MainActor
@Observable
public final class PaywallStore {
    public static let keep: Duration = .seconds(5 * 60)

    private struct Known {
        let access: PaywallAccess
        let at: ContinuousClock.Instant
    }

    private var known: [String?: Known] = [:]
    @ObservationIgnored private var asking: [String?: Task<PaywallAccess, Never>] = [:]
    /// Goes up when the customer changes or buys, so a late answer from before is dropped.
    @ObservationIgnored private var customer = 0
    /// Goes up when screens should ask again.
    public private(set) var asksAgain = 0
    private let now: () -> ContinuousClock.Instant

    public init(now: @escaping () -> ContinuousClock.Instant = { .now }) { self.now = now }

    /// The last answer about `name`; nil before the first.
    public subscript(name: String?) -> PaywallAccess? { known[name]?.access }

    /// Asks, unless there's a yes from the last five minutes.
    @discardableResult
    public func check(_ name: String?, ask: @escaping @Sendable () async -> PaywallAccess) async -> PaywallAccess {
        if let last = known[name], last.access == .allowed, last.at.duration(to: now()) < Self.keep { return .allowed }
        if let waiting = asking[name] { return await waiting.value }
        let mine = customer
        let task = Task { await ask() }
        asking[name] = task
        let access = await task.value
        guard mine == customer else { return access }
        asking[name] = nil
        // A dropped connection doesn't take away what's already on screen.
        if access == .unavailable, known[name]?.access == .allowed { return .allowed }
        known[name] = Known(access: access, at: now())
        return access
    }

    /// Has the screens showing now ask again: the customer has just bought something.
    public func recheck() {
        customer += 1
        asking = [:]
        asksAgain += 1
    }

    /// Forgets everything. For when someone signs in or out.
    public func clear() {
        customer += 1
        known = [:]
        asking = [:]
    }
}
