import Foundation

/// One tap on a watch: "Not home", "Interested", "Come back".
public struct QuickAnswer: Sendable, Identifiable, Hashable {
    /// Whether a tap also asks when.
    public enum Time: Sendable { case none, optional, required }

    /// What your form receives in its `answer` field.
    public let id: String
    public let label: String
    /// An SF Symbol.
    public let symbol: String
    public let time: Time

    public init(_ id: String, _ label: String, symbol: String = "checkmark", time: Time = .none) {
        self.id = id
        self.label = label
        self.symbol = symbol
        self.time = time
    }
}

/// The answers to one kind of alert, and the form that receives them.
public struct QuickAnswers: Sendable {
    /// The form's slug. It must be Live, and it gets `answer`, `record`,
    /// `table`, `alert` and `at`.
    public let form: String
    public let answers: [QuickAnswer]

    public init(form: String, answers: [QuickAnswer]) {
        self.form = form
        self.answers = answers
    }
}

/// An answer on its way to BusinessDash. `id` is also its Idempotency-Key.
public struct GivenAnswer: Codable, Sendable, Identifiable, Equatable {
    public let id: String
    public let owner: String
    public let alertId: String
    /// The alert's title, for the "Saved" row.
    public let title: String
    public let label: String
    public let form: String
    public let data: [String: String]
    public let givenAt: Date
    /// BusinessDash has it; the alert is still to be marked read.
    public internal(set) var sent = false
    /// Why BusinessDash refused it. It isn't sent again until `retry`.
    public internal(set) var refusal: String?
}

/// Where answers wait. One file is enough: there are never many.
public struct AnswerStorage: Sendable {
    public let read: @Sendable () -> Data?
    /// On disk by the time this returns, or it throws.
    public let write: @Sendable (Data) throws -> Void

    public init(read: @escaping @Sendable () -> Data?, write: @escaping @Sendable (Data) throws -> Void) {
        self.read = read
        self.write = write
    }

    public static func file(_ url: URL = .applicationSupportDirectory.appending(path: "bd-answers.json")) -> AnswerStorage {
        AnswerStorage(
            read: { try? Data(contentsOf: url) },
            write: { data in
                try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
                try data.write(to: url, options: .atomic)
            }
        )
    }
}

/// The answers given on this device that BusinessDash doesn't have yet.
///
/// Each is saved before the tap is confirmed, can be undone for five seconds,
/// then goes out once: it carries its own id, so sending again after a lost
/// reply can't store it twice. Without a network it waits. Answers belong to
/// the person who gave them and are only ever sent with that person's session.
@MainActor
public final class AnswerBox {
    public static let undoTime: TimeInterval = 5
    public static let retryTime: TimeInterval = 30

    private let storage: AnswerStorage
    private let now: () -> Date
    private var items: [GivenAnswer]
    private var sending: String?

    public init(storage: AnswerStorage = .file(), now: @escaping () -> Date = { .now }) {
        self.storage = storage
        self.now = now
        items = storage.read().flatMap { try? JSONDecoder().decode([GivenAnswer].self, from: $0) } ?? []
    }

    /// `owner`'s answers, oldest first.
    public func waiting(owner: String) -> [GivenAnswer] { items.filter { $0.owner == owner } }

    /// Saves an answer. Throws when the device can't keep it; nothing is sent then.
    @discardableResult
    public func give(
        _ answer: QuickAnswer, from answers: QuickAnswers, to alert: CustomerAlert, at: Date? = nil, owner: String
    ) throws -> GivenAnswer {
        // Two taps, or the app and the notification: the first one counts.
        if let given = items.first(where: { $0.owner == owner && $0.alertId == alert.id }) { return given }
        var data = ["answer": answer.id, "alert": alert.id, "table": alert.object.name]
        data["record"] = alert.recordId
        data["at"] = at?.formatted(.iso8601)
        let given = GivenAnswer(
            id: UUID().uuidString.lowercased(), owner: owner, alertId: alert.id, title: alert.title,
            label: answer.label, form: answers.form, data: data, givenAt: now()
        )
        try save(items + [given])
        return given
    }

    /// Takes an answer back. False when its five seconds are up.
    public func undo(_ id: String) -> Bool {
        guard let item = items.first(where: { $0.id == id }), sending != id, !item.sent,
              now() < item.givenAt.addingTimeInterval(Self.undoTime)
        else { return false }
        return (try? save(items.filter { $0.id != id })) != nil
    }

    /// Puts a refused answer back in line, after the form was fixed.
    public func retry(_ id: String) { edit(id) { $0.refusal = nil } }

    /// Drops a refused answer, so its alert can be answered again.
    public func discard(_ id: String) { try? save(items.filter { !($0.id == id && $0.refusal != nil) }) }

    /// Signing out: forgets what `owner` hadn't sent.
    public func forget(owner: String) { try? save(items.filter { $0.owner != owner }) }

    /// Sends `owner`'s answers whose five seconds are up, oldest first.
    /// Returns how long until there's more to do: nil when nothing is waiting,
    /// `retryTime` when BusinessDash couldn't be reached.
    ///
    /// Throws a `BdError` with status 401 when the session has ended. The
    /// answers stay, for when the same person signs in again.
    public func send(client: BdClient, sessionToken: String, owner: String) async throws -> TimeInterval? {
        // Another call is at it.
        if sending != nil { return 1 }
        while let item = items.first(where: { $0.owner == owner && $0.refusal == nil }) {
            let wait = item.givenAt.addingTimeInterval(Self.undoTime).timeIntervalSince(now())
            // A clock set back mustn't hold an answer longer than its five seconds.
            if !item.sent, wait > 0 { return min(wait, Self.undoTime) }
            sending = item.id
            defer { sending = nil }
            do {
                if !item.sent {
                    try await submit(item, client: client, sessionToken: sessionToken)
                    edit(item.id) { $0.sent = true }
                }
                try await client.markAlertsRead([item.alertId], sessionToken: sessionToken)
                try? save(items.filter { $0.id != item.id })
            } catch {
                let failure = error as? BdError
                if failure?.status == 401 { throw error }
                if Self.isWorthRetrying(error) { return Self.retryTime }
                if items.first(where: { $0.id == item.id })?.sent == true {
                    // The answer arrived and only its alert is left: gone, or somebody else's.
                    try? save(items.filter { $0.id != item.id })
                } else {
                    edit(item.id) { $0.refusal = Self.refusal(failure) }
                }
            }
        }
        return nil
    }

    private func submit(_ item: GivenAnswer, client: BdClient, sessionToken: String) async throws {
        do {
            let result = try await client.forms.submit(
                slug: item.form, input: FormSubmitInput(data: item.data), sessionToken: sessionToken, idempotencyKey: item.id
            )
            if !result.succeeded { throw BdError.http(status: 422, path: "forms/\(item.form)", message: result.reason) }
        } catch BdError.decoding {
            // A 2xx with a body this version doesn't read: BusinessDash has it.
        }
    }

    private func edit(_ id: String, _ change: (inout GivenAnswer) -> Void) {
        var next = items
        guard let index = next.firstIndex(where: { $0.id == id }) else { return }
        change(&next[index])
        // Kept in memory even if the disk is full: a resend is harmless.
        if (try? save(next)) == nil { items = next }
    }

    /// On disk first: what the screen shows as saved is saved.
    private func save(_ next: [GivenAnswer]) throws {
        try storage.write(JSONEncoder().encode(next))
        items = next
    }

    private static func isWorthRetrying(_ error: any Error) -> Bool {
        switch error as? BdError {
        case .http(let status, _, _, _): status == 408 || status == 429 || status >= 500
        case .transport, .accessRejected, .configuration, .decoding, nil: true
        }
    }

    private static func refusal(_ error: BdError?) -> String {
        if error?.status == 404 { return "The form for this answer isn't live." }
        if case .http(_, _, let message?, _) = error { return message }
        return "It wasn't accepted."
    }
}

/// A time worth one tap.
public struct TimeChoice: Identifiable, Sendable, Equatable {
    public let title: String
    public let date: Date
    public var id: String { title }

    public static func from(_ now: Date = .now, calendar: Calendar = .current) -> [TimeChoice] {
        let today = calendar.startOfDay(for: now)
        func day(_ days: Int, at hour: Int) -> Date? {
            calendar.date(byAdding: .day, value: days, to: today).flatMap { calendar.date(bySettingHour: hour, minute: 0, second: 0, of: $0) }
        }
        var choices: [(String, Date?)] = [("In an hour", now.addingTimeInterval(3600))]
        if calendar.component(.hour, from: now) < 16 { choices.append(("Today at 6", day(0, at: 18))) }
        choices += [("Tomorrow at 10", day(1, at: 10)), ("Tomorrow at 6", day(1, at: 18))]
        // 7 is Saturday. Today or tomorrow has its own row.
        let days = (7 - calendar.component(.weekday, from: now) + 7) % 7
        if days > 1 { choices.append(("Saturday at 10", day(days, at: 10))) }
        return choices.compactMap { title, date in date.map { TimeChoice(title: title, date: $0) } }
    }
}
