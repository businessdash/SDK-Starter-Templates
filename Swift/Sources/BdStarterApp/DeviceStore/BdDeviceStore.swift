// [bd-file:devicestore]
import BusinessDashKit
import Foundation
import SwiftData

/// The device store: the sync manager this app was made with.
///
/// It keeps, in SwiftData on this device:
///
/// * a copy of the custom-table records each signed-in customer last read, so
///   a screen can show them when BusinessDash can't be reached, and
/// * the form submissions they made, until BusinessDash has them, so nothing
///   they add is lost to a dropped connection.
///
/// Nothing here leaves the device except through BusinessDash's API, under the
/// customer's own session, so row-level security still decides what each
/// customer gets. Everything is kept per customer (`owner`: their user id) and
/// forgotten when they sign out.
///
/// What it doesn't do: live updates (a change made elsewhere shows on the next
/// read), or edits and deletes while offline (the starter only adds). See the
/// Sync Managers page in the docs for when a full sync engine is worth it.
@MainActor
public final class BdDeviceStore {
    private let context: ModelContext
    private var sending = false

    /// `inMemory` keeps nothing between launches; for tests and previews.
    public init(inMemory: Bool = false) {
        let schema = Schema([BdStoredRecord.self, BdQueuedSubmission.self])
        do {
            let configuration = ModelConfiguration("BusinessDash", schema: schema, isStoredInMemoryOnly: inMemory)
            context = ModelContext(try ModelContainer(for: schema, configurations: configuration))
        } catch {
            // A store that can't be opened (a full disk, say) must not stop the
            // app: it runs online only, with nothing kept between launches.
            do {
                let memory = ModelConfiguration("BusinessDash", schema: schema, isStoredInMemoryOnly: true)
                context = ModelContext(try ModelContainer(for: schema, configurations: memory))
            } catch {
                fatalError("SwiftData can't open even an in-memory store: \(error)")
            }
        }
    }

    // MARK: Records

    /// The copy of `object`'s records saved for `owner`, in the order
    /// BusinessDash listed them.
    public func records(object: String, owner: String) -> [DataModelRecord] {
        let rows = (try? context.fetch(FetchDescriptor<BdStoredRecord>(
            predicate: #Predicate { $0.owner == owner && $0.object == object },
            sortBy: [SortDescriptor(\.position)]
        ))) ?? []
        let decoder = JSONDecoder()
        return rows.compactMap { try? decoder.decode(DataModelRecord.self, from: $0.json) }
    }

    /// Replaces `owner`'s copy of `object` with what BusinessDash just sent.
    public func replaceRecords(_ records: [DataModelRecord], object: String, owner: String) {
        try? context.delete(
            model: BdStoredRecord.self,
            where: #Predicate { $0.owner == owner && $0.object == object }
        )
        let encoder = JSONEncoder()
        for (position, record) in records.enumerated() {
            guard let json = try? encoder.encode(record) else { continue }
            context.insert(BdStoredRecord(owner: owner, object: object, recordID: record.id, position: position, json: json))
        }
        try? context.save()
    }

    // MARK: Queued submissions

    /// `owner`'s submissions BusinessDash doesn't have yet, oldest first.
    /// `form` narrows them to one form.
    public func queued(form: String? = nil, owner: String) -> [BdQueuedItem] {
        let rows = (try? context.fetch(FetchDescriptor<BdQueuedSubmission>(
            predicate: #Predicate { $0.owner == owner },
            sortBy: [SortDescriptor(\.queuedAt)]
        ))) ?? []
        return rows.filter { form == nil || $0.form == form }.map(BdQueuedItem.init)
    }

    /// Saves a submission on the device. Send it with `send(owner:submit:)`.
    @discardableResult
    public func enqueue(form: String, data: [String: String], owner: String) -> BdQueuedItem {
        let row = BdQueuedSubmission(
            owner: owner,
            form: form,
            data: (try? JSONEncoder().encode(data)) ?? Data()
        )
        context.insert(row)
        try? context.save()
        return BdQueuedItem(row)
    }

    /// Takes a submission off the queue without sending it.
    public func remove(id: String) {
        try? context.delete(model: BdQueuedSubmission.self, where: #Predicate { $0.id == id })
        try? context.save()
    }

    /// Puts a refused submission back in line to be sent again.
    public func retry(id: String) {
        for row in (try? context.fetch(FetchDescriptor<BdQueuedSubmission>(predicate: #Predicate { $0.id == id }))) ?? [] {
            row.refusal = nil
        }
        try? context.save()
    }

    /// Sends `owner`'s queued submissions, oldest first, each with its queue id
    /// as the Idempotency-Key so a resend after a lost reply can't store it
    /// twice. Stops at the first one that couldn't reach BusinessDash; the rest
    /// wait for the next try. One BusinessDash refused (it broke the form's
    /// rules) is kept with the reason and not sent again until `retry`.
    @discardableResult
    public func send(
        owner: String,
        submit: (_ form: String, _ data: [String: String], _ idempotencyKey: String) async throws -> Void
    ) async -> BdSendResult {
        guard !sending else { return BdSendResult() }
        sending = true
        defer { sending = false }

        var result = BdSendResult()
        let rows = (try? context.fetch(FetchDescriptor<BdQueuedSubmission>(
            predicate: #Predicate { $0.owner == owner && $0.refusal == nil },
            sortBy: [SortDescriptor(\.queuedAt)]
        ))) ?? []
        for row in rows {
            let data = (try? JSONDecoder().decode([String: String].self, from: row.data)) ?? [:]
            row.attempts += 1
            do {
                try await submit(row.form, data, row.id)
                context.delete(row)
                result.sent += 1
            } catch BdError.decoding {
                // A 2xx with a body this version doesn't read: BusinessDash has it.
                context.delete(row)
                result.sent += 1
            } catch {
                if Self.isWorthRetrying(error) {
                    result.waiting = true
                    break
                }
                row.refusal = (error as? BdError)?.errorDescription ?? error.localizedDescription
                result.refused += 1
            }
        }
        try? context.save()
        return result
    }

    /// Sends with the forms API, as the signed-in customer.
    @discardableResult
    public func send(owner: String, sessionToken: String, forms: FormsResource) async -> BdSendResult {
        await send(owner: owner) { form, data, key in
            try await forms.submit(slug: form, input: FormSubmitInput(data: data), sessionToken: sessionToken, idempotencyKey: key)
        }
    }

    // MARK: Signing out

    /// Forgets everything kept for `owner`: their saved records and anything
    /// they queued that BusinessDash doesn't have yet.
    public func forget(owner: String) {
        try? context.delete(model: BdStoredRecord.self, where: #Predicate { $0.owner == owner })
        try? context.delete(model: BdQueuedSubmission.self, where: #Predicate { $0.owner == owner })
        try? context.save()
    }

    // MARK: Errors

    /// The request never reached BusinessDash (no network, airplane mode, a
    /// timeout): read the saved copy instead.
    public static func isUnreachable(_ error: Error) -> Bool {
        if case .transport? = error as? BdError { return true }
        return error is URLError
    }

    /// Worth sending again later: BusinessDash couldn't be reached, was busy,
    /// or the plan needs attention. Anything else is a refusal.
    static func isWorthRetrying(_ error: Error) -> Bool {
        if isUnreachable(error) || error is CancellationError { return true }
        switch error as? BdError {
        case .http(let status, _, _, _)?: return status == 408 || status == 429 || status >= 500
        case .accessRejected?, .configuration?: return true
        case .decoding?, .transport?, nil: return false
        }
    }
}

/// What one `send` did.
public struct BdSendResult: Sendable, Equatable {
    public var sent = 0
    public var refused = 0
    /// Some are still waiting: BusinessDash couldn't be reached.
    public var waiting = false

    public init(sent: Int = 0, refused: Int = 0, waiting: Bool = false) {
        self.sent = sent
        self.refused = refused
        self.waiting = waiting
    }
}

/// A submission waiting on this device.
public struct BdQueuedItem: Identifiable, Sendable, Equatable {
    /// Also the submission's Idempotency-Key.
    public let id: String
    public let form: String
    public let data: [String: String]
    public let queuedAt: Date
    /// Why BusinessDash refused it; nil while it's waiting to be sent.
    public let refusal: String?

    init(_ row: BdQueuedSubmission) {
        id = row.id
        form = row.form
        data = (try? JSONDecoder().decode([String: String].self, from: row.data)) ?? [:]
        queuedAt = row.queuedAt
        refusal = row.refusal
    }
}

/// One custom-table record as BusinessDash sent it (`{ "id", "fields" }`).
@Model
final class BdStoredRecord {
    #Unique<BdStoredRecord>([\.owner, \.object, \.recordID])

    var owner: String = ""
    var object: String = ""
    var recordID: String = ""
    var position: Int = 0
    var json = Data()
    var savedAt = Date.now

    init(owner: String, object: String, recordID: String, position: Int, json: Data) {
        self.owner = owner
        self.object = object
        self.recordID = recordID
        self.position = position
        self.json = json
    }
}

/// A form submission BusinessDash doesn't have yet.
@Model
final class BdQueuedSubmission {
    #Unique<BdQueuedSubmission>([\.id])

    /// Sent as the Idempotency-Key.
    var id = UUID().uuidString
    var owner: String = ""
    var form: String = ""
    /// The fields, as JSON.
    var data = Data()
    var queuedAt = Date.now
    var attempts = 0
    var refusal: String?

    init(owner: String, form: String, data: Data) {
        self.owner = owner
        self.form = form
        self.data = data
    }
}
