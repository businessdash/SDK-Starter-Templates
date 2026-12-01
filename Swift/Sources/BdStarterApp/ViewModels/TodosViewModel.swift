import BusinessDashKit
import Foundation
import Observation

/// The signed-in customer's todos: the `todos` table in your custom database
/// (bd.data-model.config.ts). Row-level security gives each customer only the
/// todos they added, so every read and submission carries their session.
@MainActor
@Observable
final class TodosViewModel: ScreenViewModel {
    /// The `todos` table's universalIdentifier (`TODOS_OBJECT_ID` in
    /// bd.data-model.config.ts). It's made from the table's name, so it stays
    /// the same in every workspace.
    static let object = "9c850fdb-31c5-52a7-a796-b23ffc242b1f"
    /// The table's generated create form. Set it Live in the dashboard.
    static let form = "todo-form"

    struct Todo: Identifiable, Equatable {
        let id: String
        let title: String
        let done: Bool
        /// Added on this device; BusinessDash doesn't have it yet.
        var queued = false
        /// Why BusinessDash refused it, when it did.
        var refusal: String?
    }

    var bd: BdEnvironment?
    private(set) var state: LoadState<[Todo]> = .loading
    private(set) var adding = false
    var addError: String?
    // [bd:devicestore]
    /// The list on screen is the copy saved on this device: BusinessDash
    /// couldn't be reached.
    private(set) var showingSavedCopy = false
    // [/bd:devicestore]

    /// Sends anything waiting, then reads the list.
    func refresh() async {
        // [bd:devicestore]
        await sendQueued()
        // [/bd:devicestore]
        await load()
    }

    func load() async {
        guard let bd, let client, let token = bd.memberSessionToken else { return }
        do {
            let records = try await client.dataModel.allRecords(object: Self.object, sessionToken: token)
            // [bd:devicestore]
            if let owner = bd.session?.user.id {
                bd.deviceStore.replaceRecords(records, object: Self.object, owner: owner)
            }
            showingSavedCopy = false
            // [/bd:devicestore]
            state = .loaded(todos(from: records))
        } catch {
            // [bd:devicestore]
            if BdDeviceStore.isUnreachable(error), let owner = bd.session?.user.id {
                showingSavedCopy = true
                state = .loaded(todos(from: bd.deviceStore.records(object: Self.object, owner: owner)))
                return
            }
            // [/bd:devicestore]
            state = failureState(error)
        }
    }

    /// Adds a todo. True when the field can be cleared.
    func add(title: String) async -> Bool {
        let title = title.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !title.isEmpty, let bd, let client, let token = bd.memberSessionToken else { return false }
        let data = ["title": title]
        addError = nil
        // [bd:devicestore]
        // Saved on the device first, so a dropped connection can't lose it,
        // then sent with its queue id as the Idempotency-Key.
        if let owner = bd.session?.user.id {
            bd.deviceStore.enqueue(form: Self.form, data: data, owner: owner)
            await refresh()
            return true
        }
        // [/bd:devicestore]
        adding = true
        defer { adding = false }
        do {
            try await client.forms.submit(slug: Self.form, input: FormSubmitInput(data: data), sessionToken: token)
            await load()
            return true
        } catch {
            addError = (error as? BdError)?.errorDescription ?? error.localizedDescription
            return false
        }
    }

    private func todos(from records: [DataModelRecord]) -> [Todo] {
        let stored = records.map {
            Todo(id: $0.id, title: $0.string("title") ?? "Untitled", done: $0.bool("done") ?? false)
        }
        // [bd:devicestore]
        // Then what was added on this device and isn't there yet.
        if let bd, let owner = bd.session?.user.id {
            return stored + bd.deviceStore.queued(form: Self.form, owner: owner).map {
                Todo(id: $0.id, title: $0.data["title"] ?? "Untitled", done: false, queued: true, refusal: $0.refusal)
            }
        }
        // [/bd:devicestore]
        return stored
    }
    // [bd:devicestore]

    /// Sends the todos added on this device that BusinessDash doesn't have yet.
    func sendQueued() async {
        guard let bd, let client, let token = bd.memberSessionToken, let owner = bd.session?.user.id else { return }
        await bd.deviceStore.send(owner: owner, sessionToken: token, forms: client.forms)
    }

    /// Drops a todo that was never sent.
    func discard(_ todo: Todo) async {
        bd?.deviceStore.remove(id: todo.id)
        await load()
    }

    /// Sends a refused todo again (after the form was fixed, say).
    func retry(_ todo: Todo) async {
        bd?.deviceStore.retry(id: todo.id)
        await refresh()
    }
    // [/bd:devicestore]
}
