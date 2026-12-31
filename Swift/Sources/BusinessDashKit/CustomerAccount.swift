import Foundation

// The rules behind the Account screen: which jobs are current, how a job
// reads, and what the customer's plan says. The same rules and words as every
// BD starter's account page.

/// The words the Account screen shows.
public enum AccountText {
    public static let intro = "Your jobs, quotes, and invoices live here."
    public static let unlinked =
        "We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here."
    public static let noJobs = "You don't have any jobs yet."
    public static let jobsFailed = "We couldn't load your jobs just now. Please try again in a minute."
    public static let noPlan = "You don't have a plan yet."
    public static let planFailed = "We couldn't change your plan. Please try again."
    public static let reviewSent = "Thanks! Your review was submitted and will appear once it's approved."

    /// "Welcome back, Ada.", or what the screen is for when BD has no name.
    public static func greeting(firstName: String?) -> String {
        let name = firstName?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return name.isEmpty ? intro : "Welcome back, \(name)."
    }

    /// "Sep 3, 2026" (in UTC), or nil without a date.
    public static func date(_ iso: String?) -> String? {
        let long = PostHtml.date(iso)
        guard let space = long.firstIndex(of: " ") else { return nil }
        return String(long[..<space].prefix(3) + long[space...])
    }

    /// "in_progress" reads "In Progress".
    public static func status(_ status: String?) -> String {
        (status ?? "")
            .split(whereSeparator: { $0 == "_" || $0 == "-" || $0 == " " })
            .map { $0.prefix(1).uppercased() + $0.dropFirst() }
            .joined(separator: " ")
    }
}

extension CustomerJob {
    /// Done jobs have the day they were completed.
    public var isPast: Bool { statusCompletedAt?.isEmpty == false }

    public var title: String {
        let name = name?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return name.isEmpty ? "Service job" : name
    }

    public var badge: String { isPast ? "Completed" : "In progress" }

    /// "Scheduled · Started Sep 3, 2026 · Due Sep 10, 2026".
    public var details: String {
        var parts = [AccountText.status(status)]
        if let done = AccountText.date(statusCompletedAt) {
            parts.append("Completed \(done)")
        } else if let started = AccountText.date(startDate) {
            parts.append("Started \(started)")
        }
        if !isPast, let due = AccountText.date(dueDate) { parts.append("Due \(due)") }
        return parts.filter { !$0.isEmpty }.joined(separator: " · ")
    }
}

extension CustomerWorkBundle {
    public var currentJobs: [CustomerJob] { (jobs ?? []).filter { !$0.isPast } }
    public var pastJobs: [CustomerJob] { (jobs ?? []).filter(\.isPast) }
}

/// What the customer last did to their plan on this screen. It wins over the
/// stored status, which lags until the payment provider confirms.
public enum PlanChange: Sendable, Equatable {
    case cancelled
    case resumed
}

/// The customer's plan, ready to show.
public struct PlanSummary: Sendable, Equatable {
    public let name: String
    public let cancelPending: Bool
    /// What happens next: "Renews Sep 3, 2026."
    public let note: String
    /// Nothing to cancel on a plan bought for good, or one Apple bills.
    public let canChange: Bool

    public var badge: String { cancelPending ? "Cancelled" : "Active" }
    public var action: String { cancelPending ? "Keep my plan" : "Cancel plan" }

    /// Whether "Your plan" has something to say: a plan they hold, plans on
    /// sale, or a change that failed. A reply that couldn't be read (nil) says
    /// nothing: "You don't have a plan yet." could be untrue.
    public static func isShown(_ reply: JSONValue?, error: String? = nil) -> Bool {
        PlanSummary(reply) != nil || reply?["offerings"]?.arrayValue?.isEmpty == false || error != nil
    }

    /// From `customer-portal/subscription`; nil without a plan they have
    /// access to. `hasAccess` decides, never `status`: a cancelled plan keeps
    /// its access until the paid period ends.
    public init?(_ reply: JSONValue?, change: PlanChange? = nil) {
        guard let plan = reply?["subscription"], plan["hasAccess"]?.boolValue == true else { return nil }
        name = plan.string("plan", "name") ?? "Subscription"
        if plan.string("type") == "lifetime" {
            cancelPending = false
            canChange = false
            note = "Yours for good. Nothing renews."
            return
        }
        // Apple lets nobody else stop its renewals.
        let isApples = plan.string("provider") == "app_store"
        canChange = !isApples
        cancelPending = change.map { $0 == .cancelled } ?? (plan["cancelledButActive"]?.boolValue ?? false)
        let until = AccountText.date(plan.string("expiresAt"))
        let next: String
        if cancelPending {
            next = "It won't renew. You keep everything\(until.map { " until \($0)" } ?? "")."
        } else {
            next = until.map { "Renews \($0)." } ?? "Renews automatically."
        }
        note = isApples ? "\(next) Apple bills this plan: change it under Subscriptions in your Apple account." : next
    }
}
