import BusinessDashKit
import SwiftUI

// The Account screen's parts. `AccountView` lays them out; each takes plain
// values, so you can move, restyle, drop or replace any of them. The rules and
// the words are `CustomerAccount.swift` in BusinessDashKit.

/// The customer's plan, with Cancel, or Keep my plan while a cancel is pending.
public struct PlanSection: View {
    public let plan: PlanSummary?
    public let changing: Bool
    public let error: String?
    public let onChange: () -> Void

    public init(plan: PlanSummary?, changing: Bool, error: String?, onChange: @escaping () -> Void) {
        self.plan = plan
        self.changing = changing
        self.error = error
        self.onChange = onChange
    }

    public var body: some View {
        Section("Your plan") {
            if let plan {
                VStack(alignment: .leading, spacing: 4) {
                    TitleAndBadge(title: plan.name, badge: plan.badge, active: !plan.cancelPending)
                    Text(plan.note).font(.subheadline).foregroundStyle(.secondary)
                }
                if plan.canChange {
                    Button(plan.action, role: plan.cancelPending ? nil : .destructive, action: onChange)
                        .disabled(changing)
                }
            } else {
                Text(AccountText.noPlan).foregroundStyle(.secondary)
            }
            if let error { Text(error).foregroundStyle(.red) }
        }
    }
}

/// One job: its name and badge, where it stands, and a way to review it.
public struct JobRow: View {
    public let job: CustomerJob
    public let onReview: () -> Void

    public init(job: CustomerJob, onReview: @escaping () -> Void) {
        self.job = job
        self.onReview = onReview
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            TitleAndBadge(title: job.title, badge: job.badge, active: !job.isPast)
            Text(job.details).font(.subheadline).foregroundStyle(.secondary)
            Button(action: onReview) { Label("Leave a review", systemImage: "star").touchTall() }
                .font(.subheadline)
                // Its own tap target: a list row otherwise takes the whole row.
                .buttonStyle(.borderless)
        }
        .padding(.vertical, 2)
    }
}

/// The badge goes under a long title instead of squeezing it.
private struct TitleAndBadge: View {
    let title: String
    let badge: String
    let active: Bool

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(alignment: .firstTextBaseline) {
                Text(title).font(.headline).fixedSize()
                Spacer()
                AccountBadge(badge, active: active)
            }
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.headline)
                AccountBadge(badge, active: active)
            }
        }
    }
}

/// "In progress", "Completed", "Active", "Cancelled".
public struct AccountBadge: View {
    public let text: String
    public let active: Bool

    public init(_ text: String, active: Bool) {
        self.text = text
        self.active = active
    }

    public var body: some View {
        Text(text)
            .font(.caption.weight(.semibold))
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .foregroundStyle(active ? Color.accentColor : .secondary)
            .background((active ? Color.accentColor : .secondary).opacity(0.12), in: .capsule)
    }
}
