import BdBrand
import BusinessDashKit
import SwiftUI

/// Shows `content` once the device is signed in, and what to do until then.
struct AlertsGate<Content: View>: View {
    @ViewBuilder let content: (AlertsModel) -> Content

    @Environment(\.scenePhase) private var scenePhase
    @State private var model: AlertsModel?

    var body: some View {
        Group {
            if let model {
                if !model.hasKeys {
                    ContentUnavailableView(
                        "Not connected yet",
                        systemImage: "key",
                        description: Text("Add your BusinessDash keys to BdStarter.local.xcconfig.")
                    )
                } else if !model.isSignedIn {
                    ConnectView(model: model)
                } else if model.alerts == nil, model.problem == nil {
                    BdLoadingView(client: model.client)
                } else {
                    content(model)
                }
            } else {
                BdLoadingView(client: BdConfiguration.fromInfoPlist()?.client)
            }
        }
        .task { model = await AlertsCenter.model() }
        // Current while the app is on screen.
        .task(id: Watching(isActive: scenePhase == .active, isSignedIn: model?.isSignedIn == true)) {
            guard scenePhase == .active, let model, model.isSignedIn else { return }
            model.startSending()
            while !Task.isCancelled {
                await model.load()
                try? await Task.sleep(for: .seconds(60))
            }
        }
    }

    private struct Watching: Equatable { let isActive: Bool; let isSignedIn: Bool }
}

/// A code to type on the phone.
struct ConnectView: View {
    let model: AlertsModel

    @Environment(\.scenePhase) private var scenePhase
    @State private var tries = 0

    var body: some View {
        ScrollView {
            VStack(spacing: spacing) {
                if let code = model.code {
                    Text("Connect this \(Self.device)").font(.headline).accessibilityAddTraits(.isHeader)
                    Text(code)
                        .font(.system(codeSize, design: .monospaced, weight: .bold))
                        .minimumScaleFactor(0.6)
                        .lineLimit(1)
                        .accessibilityLabel(code.map(String.init).joined(separator: " "))
                    Text("On your phone, open Account, tap Connect a device and enter this code.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                } else if let problem = model.problem {
                    Text(problem).font(.headline)
                    Button("Try again") { tries += 1 }
                } else {
                    ProgressView("Getting a code…")
                }
            }
            .multilineTextAlignment(.center)
            .frame(maxWidth: .infinity)
            .padding(.vertical)
        }
        .task(id: [tries, scenePhase == .active ? 1 : 0]) {
            if scenePhase == .active { await model.connect() }
        }
    }

    #if os(tvOS)
    private static let device = "TV"
    private let codeSize = Font.TextStyle.largeTitle
    private let spacing: CGFloat = 40
    #else
    private static let device = "watch"
    private let codeSize = Font.TextStyle.title2
    private let spacing: CGFloat = 8
    #endif
}

/// The last answer: "Undo" for five seconds, then "Saved".
struct SavedRow: View {
    let model: AlertsModel
    let last: AlertsModel.Last

    var body: some View {
        HStack {
            VStack(alignment: .leading, spacing: 0) {
                Text(last.answer.label).font(.footnote.weight(.semibold))
                Text(last.answer.title).font(.caption2).foregroundStyle(.secondary)
            }
            .lineLimit(1)
            Spacer(minLength: 0)
            if model.canUndo {
                Button("Undo") { model.undo() }.buttonStyle(.bordered).fixedSize()
            } else {
                Text("Saved").font(.footnote).foregroundStyle(.secondary)
            }
        }
        .frame(minHeight: 40)
    }
}

/// What went wrong, and what's still to be sent.
struct AlertsStatus: View {
    let model: AlertsModel

    var body: some View {
        if let problem = model.problem {
            Button { Task { await model.load() } } label: {
                Label("\(problem) Tap to try again.", systemImage: "wifi.exclamationmark").font(.footnote)
            }
            let unsent = model.waiting.filter { $0.refusal == nil }.count
            if unsent > 0 {
                Text("^[\(unsent) answer](inflect: true) to send when you're back online.")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
        }
        ForEach(model.waiting.filter { $0.refusal != nil }) { answer in
            VStack(alignment: .leading) {
                Text("\(answer.label): \(answer.title)").font(.footnote.weight(.semibold))
                Text(answer.refusal ?? "").font(.footnote).foregroundStyle(.secondary)
                HStack {
                    Button("Resend") { model.retry(answer) }
                    Button("Remove", role: .destructive) { Task { await model.discard(answer) } }
                }
                // Each its own button, and not the whole row's.
                .buttonStyle(.bordered)
            }
        }
    }
}

/// When to come back, or when they agreed to meet.
struct TimeView: View {
    let answer: QuickAnswer
    let choose: (Date?) -> Void

    @Environment(\.dismiss) private var dismiss
    #if !os(tvOS)
    @State private var picked = Date.now.addingTimeInterval(3600)
    #endif

    var body: some View {
        NavigationStack {
            List {
                ForEach(TimeChoice.from()) { time in Button(time.title) { finish(time.date) } }
                #if !os(tvOS)
                NavigationLink("Pick a time") {
                    ScrollView {
                        DatePicker("Day", selection: $picked, in: Date.now..., displayedComponents: .date)
                        DatePicker("Time", selection: $picked, in: Date.now..., displayedComponents: .hourAndMinute)
                        Button("Save") { finish(picked) }.buttonStyle(.borderedProminent)
                    }
                    .navigationTitle("Pick a time")
                }
                #endif
                if answer.time == .optional { Button("No set time") { finish(nil) } }
            }
            .navigationTitle(answer.label)
        }
    }

    private func finish(_ date: Date?) {
        choose(date)
        dismiss()
    }
}
