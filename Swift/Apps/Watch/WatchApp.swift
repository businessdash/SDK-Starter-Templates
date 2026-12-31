import BusinessDashKit
import SwiftUI
import WatchKit

/// The customer's alerts on their wrist, and one-tap answers. It signs in with
/// a code approved on the phone, then works without the phone nearby.
@main
struct WatchApp: App {
    @WKApplicationDelegateAdaptor private var notices: Notices

    var body: some Scene {
        WindowGroup {
            AlertsGate { model in WatchAlerts(model: model, notices: notices) }
        }
        .backgroundTask(.appRefresh(Notices.refresh)) { await Notices.check() }
    }
}

struct WatchAlerts: View {
    let model: AlertsModel
    let notices: Notices

    @State private var path: [CustomerAlert] = []
    @State private var isLeaving = false

    var body: some View {
        NavigationStack(path: $path) {
            List {
                if let last = model.last { SavedRow(model: model, last: last).listRowBackground(Color.clear) }
                AlertsStatus(model: model)
                ForEach(model.alerts ?? []) { alert in
                    NavigationLink(value: alert) {
                        VStack(alignment: .leading) {
                            Text(alert.title).lineLimit(2)
                            if let body = alert.body {
                                Text(body).font(.footnote).foregroundStyle(.secondary).lineLimit(2)
                            }
                        }
                    }
                }
                if model.alerts?.isEmpty == true {
                    Text("You're all caught up.").foregroundStyle(.secondary).listRowBackground(Color.clear)
                }
                Button("Sign out") { isLeaving = true }.font(.footnote)
            }
            .navigationTitle("Alerts")
            .navigationDestination(for: CustomerAlert.self) { alert in
                WatchAlert(alert: alert, model: model) { path = [] }
            }
            .confirmationDialog("Sign out on this watch?", isPresented: $isLeaving) {
                Button("Sign out", role: .destructive) { model.signOut() }
            } message: {
                if !model.waiting.isEmpty { Text("Answers that haven't been sent are lost.") }
            }
        }
        .task { await Notices.start() }
        .onChange(of: notices.opened, initial: true) { open() }
        .onChange(of: model.alerts) { open() }
    }

    /// The alert a notification was tapped for.
    private func open() {
        guard let id = notices.opened, let alert = model.alerts?.first(where: { $0.id == id }) else { return }
        notices.opened = nil
        path = [alert]
    }
}

struct WatchAlert: View {
    let alert: CustomerAlert
    let model: AlertsModel
    let done: () -> Void

    @State private var timing: QuickAnswer?

    var body: some View {
        ScrollView {
            VStack(spacing: 8) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(alert.title).font(.title3.weight(.semibold)).accessibilityAddTraits(.isHeader)
                    if let body = alert.body { Text(body).font(.footnote).foregroundStyle(.secondary) }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                if let problem = model.problem { Text(problem).font(.footnote).foregroundStyle(.orange) }
                if let set = Answers.to(alert) {
                    LazyVGrid(columns: [GridItem(.flexible(), spacing: 6), GridItem(.flexible())], spacing: 6) {
                        ForEach(set.answers) { answer in
                            Button { tap(answer) } label: { AnswerFace(answer: answer) }.buttonStyle(.plain)
                        }
                    }
                } else {
                    Button("Got it") {
                        Task { await model.gotIt(alert) }
                        done()
                    }
                }
            }
        }
        .sheet(item: $timing) { answer in TimeView(answer: answer) { give(answer, at: $0) } }
    }

    private func tap(_ answer: QuickAnswer) {
        if answer.time == .none { give(answer, at: nil) } else { timing = answer }
    }

    private func give(_ answer: QuickAnswer, at date: Date?) {
        guard let set = Answers.to(alert) else { return }
        let isSaved = model.answer(alert, with: answer, from: set, at: date)
        // Felt without looking.
        WKInterfaceDevice.current().play(isSaved ? .success : .failure)
        if isSaved { done() }
    }
}

private struct AnswerFace: View {
    let answer: QuickAnswer

    var body: some View {
        VStack(spacing: 3) {
            Image(systemName: answer.symbol).font(.title3).foregroundStyle(.tint)
            Text(answer.label).font(.footnote.weight(.semibold)).lineLimit(2).minimumScaleFactor(0.75)
        }
        .multilineTextAlignment(.center)
        .frame(maxWidth: .infinity, minHeight: 58)
        .padding(.horizontal, 4)
        .background(.tint.opacity(0.18), in: .rect(cornerRadius: 14))
        .contentShape(.rect(cornerRadius: 14))
        .accessibilityElement(children: .combine)
    }
}
