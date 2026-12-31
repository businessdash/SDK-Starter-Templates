import Foundation
import Vapor

/// What /my-account says about a customer's plan and jobs, worked out from
/// BD's answers (`PortalResource.subscription`, `.work`). Plain functions,
/// tested in `CustomerAccountTests`; the page's templates only print them.
enum CustomerAccount {
    static let reviewSent = "Thanks! Your review was submitted and will appear once it's approved."
    static let reviewFailed = "We couldn't submit your review. Please try again."

    struct Plan: Content, Equatable {
        let name: String
        let badge: String
        let active: Bool
        let text: String
        /// What the button asks for ("cancel" | "resume"); nil when nothing renews.
        let intent: String?
        let button: String?
    }

    /// The "Your plan" section.
    struct PlanSection: Content, Equatable {
        let plan: Plan?
        /// BD said there's no plan (not that it couldn't be read).
        let none: Bool
        /// There's a plan on sale.
        let offers: Bool
        /// The last change failed.
        let failed: Bool
    }

    struct Job: Content, Equatable {
        let id: String
        let name: String
        let completed: Bool
        let badge: String
        let line: String
        let form: ReviewForm
    }

    struct Work: Equatable {
        let unlinked: Bool
        let current: [Job]
        let past: [Job]
    }

    /// A review form, with what was written when it was refused.
    struct ReviewForm: Content, Equatable {
        struct Choice: Content, Equatable {
            let value: Int
            let label: String
            let chosen: Bool
        }

        /// Empty for a review of the business.
        let jobId: String
        let field: String
        let choices: [Choice]
        let title: String
        let body: String
        let error: String?

        init(jobId: String = "", refused: Refused? = nil) {
            let mine = refused.flatMap { ($0.sent.jobId ?? "") == jobId ? $0 : nil }
            let rating = mine.map { Int($0.sent.rating ?? "") ?? 5 } ?? 5
            self.jobId = jobId
            field = "review-\(jobId.isEmpty ? "business" : jobId)"
            choices = (1...5).reversed().map {
                Choice(value: $0, label: "\(String(repeating: "★", count: $0)) (\($0))", chosen: $0 == rating)
            }
            title = mine?.sent.title ?? ""
            body = mine?.sent.body ?? ""
            error = mine?.error
        }
    }

    /// The review form as it's posted.
    struct SentReview: Content, Equatable {
        var rating: String?
        var title: String?
        var body: String?
        var jobId: String?
    }

    struct Refused: Equatable {
        let sent: SentReview
        let error: String
    }

    /// The "Your plan" section, or nil when it has nothing to say: no plan and
    /// nothing on sale, or an answer that couldn't be read. A change that just
    /// failed (`result` "error") always shows.
    static func planSection(_ response: JSONValue?, result: String? = nil) -> PlanSection? {
        let plan = plan(response, result: result)
        let offers = response?["offerings"]?.arrayValue?.isEmpty == false
        let failed = result == "error"
        guard plan != nil || offers || failed else { return nil }
        return PlanSection(plan: plan, none: response != nil && plan == nil, offers: offers, failed: failed)
    }

    /// The customer's plan, or nil when they have none (or it couldn't be read).
    ///
    /// `hasAccess` decides, never `status`: a lifetime plan has no period to
    /// end, and a cancelled one runs until the paid period does. `result` is
    /// what the last change did ("cancelled" | "resumed"); it wins over the
    /// stored answer, which lags until the payment provider confirms.
    static func plan(_ response: JSONValue?, result: String? = nil) -> Plan? {
        guard let plan = response?["subscription"], plan["hasAccess"]?.boolValue == true else { return nil }
        let name = text(plan.string("plan", "name")) ?? "Subscription"
        if plan.string("type") == "lifetime" {
            return Plan(name: name, badge: "Active", active: true, text: "Yours for good. Nothing renews.", intent: nil, button: nil)
        }
        let ending = switch result {
        case "cancelled": true
        case "resumed": false
        default: plan["cancelledButActive"]?.boolValue == true
        }
        let until = date(plan.string("expiresAt"))
        if ending {
            return Plan(
                name: name, badge: "Cancelled", active: false,
                text: "It won't renew. You keep everything\(until.map { " until \($0)" } ?? "").",
                intent: "resume", button: "Keep my plan"
            )
        }
        return Plan(
            name: name, badge: "Active", active: true,
            text: until.map { "Renews \($0)." } ?? "Renews automatically.",
            intent: "cancel", button: "Cancel plan"
        )
    }

    /// The customer's jobs, current ones apart from finished ones. Nil when
    /// they couldn't be loaded, which isn't the same as having none.
    static func work(_ response: JSONValue?, refused: Refused? = nil) -> Work? {
        guard let response else { return nil }
        let jobs = (response["jobs"]?.arrayValue ?? []).map { job($0, refused: refused) }
        return Work(
            unlinked: response["unlinked"]?.boolValue == true,
            current: jobs.filter { !$0.completed },
            past: jobs.filter(\.completed)
        )
    }

    private static func job(_ job: JSONValue, refused: Refused?) -> Job {
        let id = job.string("id") ?? ""
        let completed = text(job.string("statusCompletedAt")) != nil
        var line = [status(job.string("status"))]
        if let done = date(job.string("statusCompletedAt")) {
            line.append("Completed \(done)")
        } else if let started = date(job.string("startDate")) {
            line.append("Started \(started)")
        }
        if !completed, let due = date(job.string("dueDate")) { line.append("Due \(due)") }
        return Job(
            id: id,
            name: text(job.string("name")) ?? "Service job",
            completed: completed,
            badge: completed ? "Completed" : "In progress",
            line: line.filter { !$0.isEmpty }.joined(separator: " · "),
            form: ReviewForm(jobId: id, refused: refused)
        )
    }

    /// "in_progress" reads "In Progress".
    static func status(_ status: String?) -> String {
        (status ?? "").split(whereSeparator: { "_- ".contains($0) })
            .map { $0.prefix(1).uppercased() + $0.dropFirst() }
            .joined(separator: " ")
    }

    /// "Sep 3, 2026" for a date or a time, or nil for neither.
    static func date(_ iso: String?) -> String? {
        guard let iso, !iso.isEmpty else { return nil }
        // A date alone is midnight, UTC.
        let written = Reviews.date(iso.count == 10 ? "\(iso)T00:00:00Z" : iso)
        return written.isEmpty ? nil : written
    }

    /// A review from the account page, checked: `Reviews.check`, and the job
    /// it's about when it's about one.
    static func review(_ sent: SentReview) -> Reviews.Checked {
        let checked = Reviews.check(.object([
            "rating": Int(sent.rating ?? "").map { .number(Double($0)) } ?? .null,
            "title": .string(sent.title ?? ""),
            "body": .string(sent.body ?? ""),
        ]))
        guard case .ok(var review) = checked, let jobId = text(sent.jobId) else { return checked }
        guard UUID(uuidString: jobId) != nil else {
            return .refused("We couldn't find that job. Reload the page and try again.")
        }
        review.jobId = jobId
        return .ok(review)
    }

    private static func text(_ value: String?) -> String? {
        value?.trimmingCharacters(in: .whitespacesAndNewlines).nilIfEmpty
    }
}
