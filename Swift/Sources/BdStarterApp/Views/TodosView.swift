import BusinessDashKit
import SwiftUI

/// The signed-in customer's own todos, from your custom database. Reached from
/// the Account tab, since only a signed-in customer has any.
struct TodosView: View {
    @Environment(BdEnvironment.self) private var bd
    // [bd:devicestore]
    @Environment(\.scenePhase) private var scenePhase
    // [/bd:devicestore]
    @State private var model = TodosViewModel()
    @State private var draft = ""

    var body: some View {
        List {
            // [bd:devicestore]
            if model.showingSavedCopy {
                Section {
                    Label(
                        "You're offline. These are the todos saved on this device; new ones are sent when you're back online.",
                        systemImage: "wifi.slash"
                    )
                    .font(.footnote)
                }
            }
            // [/bd:devicestore]
            Section {
                HStack {
                    TextField("Add a todo", text: $draft)
                        .onSubmit { add() }
                    Button("Add") { add() }
                        .disabled(draft.trimmingCharacters(in: .whitespaces).isEmpty || model.adding)
                }
                if let error = model.addError {
                    Text(error).font(.footnote).foregroundStyle(.red)
                }
                // A row, not a footer: the Mac cuts those to one line.
                Text("Only you see your todos. Your team sees them all in the dashboard.")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }

            Section("Your todos") {
                LoadableView(state: model.state, retry: model.refresh) { todos in
                    if todos.isEmpty {
                        Text("Nothing yet. Add your first todo above.").foregroundStyle(.secondary)
                    }
                    ForEach(todos) { todo in
                        row(todo)
                    }
                }
            }
        }
        .readableList()
        .navigationTitle("My todos")
        .refreshable { await model.refresh() }
        .task {
            model.bind(bd)
            await model.refresh()
        }
        // [bd:devicestore]
        // Send what's waiting as soon as there's a network, or the app is back.
        .onChange(of: bd.connectivity.isOnline) { _, online in
            if online { Task { await model.refresh() } }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active { Task { await model.refresh() } }
        }
        // [/bd:devicestore]
    }

    @ViewBuilder
    private func row(_ todo: TodosViewModel.Todo) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(todo.title)
                .strikethrough(todo.done)
                .foregroundStyle(todo.done ? .secondary : .primary)
            // [bd:devicestore]
            if let refusal = todo.refusal {
                Label(refusal, systemImage: "exclamationmark.triangle")
                    .font(.caption)
                    .foregroundStyle(.red)
            } else if todo.queued {
                Label("Waiting to send", systemImage: "clock")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            // [/bd:devicestore]
        }
        // [bd:devicestore]
        .swipeActions {
            if todo.queued {
                Button("Remove", role: .destructive) { Task { await model.discard(todo) } }
                if todo.refusal != nil {
                    Button("Try again") { Task { await model.retry(todo) } }
                }
            }
        }
        // [/bd:devicestore]
    }

    private func add() {
        let title = draft
        Task {
            if await model.add(title: title) { draft = "" }
        }
    }
}
