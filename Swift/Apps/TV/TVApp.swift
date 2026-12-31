import BusinessDashKit
import SwiftUI

/// The customer's alerts on the big screen: what's new at a glance, from
/// across the room, and the same answers from the remote.
@main
struct TVApp: App {
    var body: some Scene {
        WindowGroup {
            AlertsGate { model in TVBoard(model: model) }
        }
    }
}

struct TVBoard: View {
    let model: AlertsModel

    @State private var picked: CustomerAlert?
    @State private var isLeaving = false

    var body: some View {
        let alerts = model.alerts ?? []
        VStack(alignment: .leading, spacing: 40) {
            HStack(alignment: .firstTextBaseline) {
                Text(alerts.isEmpty ? "All caught up" : "^[\(alerts.count) alert](inflect: true)")
                    .font(.largeTitle.bold())
                    .accessibilityAddTraits(.isHeader)
                Spacer()
                TimelineView(.everyMinute) { Text($0.date, format: .dateTime.hour().minute()).font(.title2) }
                Button("Sign out") { isLeaving = true }
            }
            if let last = model.last { SavedRow(model: model, last: last).frame(maxWidth: 700) }
            AlertsStatus(model: model)
            ScrollView {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 500), spacing: 40)], spacing: 40) {
                    ForEach(alerts) { alert in
                        Button { picked = alert } label: {
                            VStack(alignment: .leading, spacing: 8) {
                                Text(alert.title).font(.title3.weight(.semibold)).lineLimit(2)
                                Text(alert.body ?? alert.object.label ?? "").foregroundStyle(.secondary).lineLimit(2)
                            }
                            .frame(maxWidth: .infinity, minHeight: 160, alignment: .leading)
                            .padding(24)
                        }
                        .buttonStyle(.card)
                    }
                }
                // Room for the focused card to grow.
                .padding(30)
            }
        }
        .sheet(item: $picked) { alert in TVAlert(alert: alert, model: model) }
        .confirmationDialog("Sign out on this TV?", isPresented: $isLeaving) {
            Button("Sign out", role: .destructive) { model.signOut() }
        } message: {
            if !model.waiting.isEmpty { Text("Answers that haven't been sent are lost.") }
        }
    }
}

struct TVAlert: View {
    let alert: CustomerAlert
    let model: AlertsModel

    @Environment(\.dismiss) private var dismiss
    @State private var timing: QuickAnswer?

    var body: some View {
        VStack(spacing: 40) {
            Text(alert.title).font(.title.bold())
            if let body = alert.body { Text(body).foregroundStyle(.secondary) }
            if let problem = model.problem { Text(problem).foregroundStyle(.orange) }
            if let set = Answers.to(alert) {
                ForEach(set.answers) { answer in
                    Button {
                        if answer.time == .none { give(answer, at: nil) } else { timing = answer }
                    } label: {
                        Label(answer.label, systemImage: answer.symbol).frame(minWidth: 480)
                    }
                }
            } else {
                Button("Got it") {
                    Task { await model.gotIt(alert) }
                    dismiss()
                }
            }
        }
        .multilineTextAlignment(.center)
        .padding(60)
        .sheet(item: $timing) { answer in TimeView(answer: answer) { give(answer, at: $0) } }
    }

    private func give(_ answer: QuickAnswer, at date: Date?) {
        guard let set = Answers.to(alert) else { return }
        if model.answer(alert, with: answer, from: set, at: date) { dismiss() }
    }
}
