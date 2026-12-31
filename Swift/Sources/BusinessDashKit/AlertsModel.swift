import Foundation
import Observation

/// Who the device is signed in as. In the app it's the Keychain.
@MainActor
public protocol AlertsSession: AnyObject {
    var token: String? { get }
    var userID: String? { get }
    func save(token: String, userID: String)
    func clear()
}

/// The signed-in customer's alerts and the answers given to them on this
/// device: everything the Watch and TV apps know and do.
@MainActor
@Observable
public final class AlertsModel {
    /// The last answer, and the alert to put back if it's undone.
    public struct Last: Equatable, Sendable {
        public let answer: GivenAnswer
        public let alert: CustomerAlert
    }

    /// False until Info.plist has your keys.
    public let hasKeys: Bool
    public private(set) var isSignedIn: Bool
    /// The code to approve on a phone, while signed out.
    public private(set) var code: String?
    /// Unread and not answered yet, newest first. Nil until they've been read once.
    public private(set) var alerts: [CustomerAlert]?
    /// Answers BusinessDash doesn't have yet.
    public private(set) var waiting: [GivenAnswer] = []
    /// Stays after its time to undo is up, so the rows don't move under a finger.
    public private(set) var last: Last?
    public private(set) var canUndo = false
    public private(set) var problem: String?

    /// Called with what's open whenever it changes, for the notifications.
    @ObservationIgnored public var onChange: ([CustomerAlert]) -> Void = { _ in }

    public let client: BdClient?
    @ObservationIgnored private let session: any AlertsSession
    @ObservationIgnored private let box: AnswerBox
    @ObservationIgnored private let deviceName: String
    @ObservationIgnored private var sendingTask: Task<Void, Never>?

    public init(client: BdClient?, session: any AlertsSession, box: AnswerBox, deviceName: String) {
        self.client = client
        self.session = session
        self.box = box
        self.deviceName = deviceName
        hasKeys = client != nil
        isSignedIn = session.token != nil && session.userID != nil
        waiting = session.userID.map { box.waiting(owner: $0) } ?? []
    }

    // MARK: Signing in

    /// Shows a code and waits for a phone to approve it. Runs until it is, or
    /// its task is cancelled.
    public func connect() async {
        guard let client else { return }
        while !isSignedIn, !Task.isCancelled {
            do {
                let asked = try await client.startDeviceSignIn(deviceName: deviceName)
                code = asked.shownCode
                problem = nil
                guard let signedIn = try await poll(client, asked) else { continue }
                session.save(token: signedIn.sessionToken, userID: signedIn.user.id)
                code = nil
                isSignedIn = true
                refreshWaiting()
            } catch {
                if Task.isCancelled { return }
                code = nil
                problem = Self.words(for: error)
                // Turned down on the phone: a new code only when they ask.
                if (error as? BdError)?.code == "denied" { return }
                try? await Task.sleep(for: .seconds(10))
            }
        }
    }

    /// Nil when the code ran out.
    private func poll(_ client: BdClient, _ asked: DeviceSignIn) async throws -> DeviceSession? {
        while true {
            try await Task.sleep(for: .seconds(max(asked.interval, 1)))
            do {
                if let session = try await client.pollDeviceSignIn(deviceCode: asked.deviceCode) { return session }
            } catch let error as BdError {
                if error.code == "code_expired" { return nil }
                try Task.checkCancellation()
                // A blip mustn't change the code somebody is typing.
                guard case .transport = error else {
                    guard let status = error.status, status >= 500 || status == 429 else { throw error }
                    continue
                }
            }
        }
    }

    public func signOut() {
        if let owner = session.userID { box.forget(owner: owner) }
        signedOut(problem: nil)
    }

    private func signedOut(problem: String?) {
        session.clear()
        isSignedIn = false
        alerts = nil
        waiting = []
        last = nil
        canUndo = false
        self.problem = problem
        onChange([])
    }

    // MARK: Alerts

    /// Reads the alerts. Nil when they couldn't be read.
    @discardableResult
    public func load() async -> [CustomerAlert]? {
        guard let client, let token = session.token else { return nil }
        do {
            let unread = try await client.alerts(sessionToken: token, unreadOnly: true).alerts
            // Signed out, or in as someone else, while it was loading.
            guard session.token == token else { return nil }
            problem = nil
            return show(unread)
        } catch {
            if !Task.isCancelled, session.token == token { failed(error) }
            return nil
        }
    }

    @discardableResult
    private func show(_ unread: [CustomerAlert]) -> [CustomerAlert] {
        refreshWaiting()
        let answered = Set(waiting.map(\.alertId))
        let open = unread.filter { !answered.contains($0.id) }
        alerts = open
        onChange(open)
        return open
    }

    private func refreshWaiting() {
        waiting = session.userID.map { box.waiting(owner: $0) } ?? []
    }

    /// Marks an alert read, for the ones that need no answer.
    public func gotIt(_ alert: CustomerAlert) async {
        guard let client, let token = session.token else { return }
        do {
            try await client.markAlertsRead([alert.id], sessionToken: token)
            show((alerts ?? []).filter { $0.id != alert.id })
        } catch {
            failed(error)
        }
    }

    // MARK: Answers

    /// Saves an answer on the device. False when it couldn't be, and the alert stays.
    @discardableResult
    public func answer(_ alert: CustomerAlert, with answer: QuickAnswer, from answers: QuickAnswers, at: Date? = nil) -> Bool {
        guard let owner = session.userID else { return false }
        do {
            let given = try box.give(answer, from: answers, to: alert, at: at, owner: owner)
            last = Last(answer: given, alert: alert)
            canUndo = true
            Task { [weak self] in
                try? await Task.sleep(for: .seconds(AnswerBox.undoTime))
                if self?.last?.answer.id == given.id { self?.canUndo = false }
            }
        } catch {
            problem = "That couldn't be saved. Try again."
            return false
        }
        show(alerts ?? [])
        startSending()
        return true
    }

    public func undo() {
        guard let last, box.undo(last.answer.id) else { return }
        self.last = nil
        canUndo = false
        show([last.alert] + (alerts ?? []).filter { $0.id != last.alert.id })
    }

    public func retry(_ answer: GivenAnswer) {
        box.retry(answer.id)
        refreshWaiting()
        startSending()
    }

    public func discard(_ answer: GivenAnswer) async {
        box.discard(answer.id)
        refreshWaiting()
        await load()
    }

    /// Sends what's waiting, trying again until it's gone.
    public func startSending() {
        guard sendingTask == nil else { return }
        sendingTask = Task { [weak self] in
            while let wait = await self?.sendDue(), !Task.isCancelled {
                try? await Task.sleep(for: .seconds(wait))
            }
            self?.sendingTask = nil
        }
    }

    /// Sends what's due now. Returns how long until there's more, or nil when
    /// nothing is left.
    public func sendDue() async -> TimeInterval? {
        guard let client, let token = session.token, let owner = session.userID else { return nil }
        defer { refreshWaiting() }
        do {
            return try await box.send(client: client, sessionToken: token, owner: owner)
        } catch {
            if session.token == token { failed(error) }
            return nil
        }
    }

    private func failed(_ error: any Error) {
        // Their unsent answers stay on the device, for when they sign in again.
        if (error as? BdError)?.status == 401 {
            signedOut(problem: "Your sign-in ended. Connect again.")
        } else {
            problem = Self.words(for: error)
        }
    }

    private static func words(for error: any Error) -> String {
        switch error as? BdError {
        case .transport: "No connection."
        case .http(_, _, _, "denied"): "It was turned down on the phone."
        default: "Couldn't load. Try again."
        }
    }
}
