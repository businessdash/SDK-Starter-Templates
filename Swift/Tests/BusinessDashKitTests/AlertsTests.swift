import Foundation
import Synchronization
import Testing

@testable import BusinessDashKit

/// A BusinessDash that answers by the end of the path, and keeps what it was sent.
private final class Server: BdTransport {
    struct State {
        var answers: [String: (Int, String)?] = [:]
        var sent: [URLRequest] = []
    }

    let state = Mutex(State())

    init(_ answers: [String: (Int, String)] = [:]) {
        state.withLock { $0.answers = answers }
    }

    func set(_ path: String, _ status: Int, _ body: String) { state.withLock { $0.answers[path] = (status, body) } }
    func goOffline(_ path: String) { state.withLock { $0.answers[path] = .some(nil) } }
    var sent: [URLRequest] { state.withLock { $0.sent } }
    var answers: [URLRequest] { sent.filter { $0.url?.path.contains("/forms/") == true } }

    func send(_ request: URLRequest) async throws -> (Data, Int) {
        let answer = state.withLock { state in
            state.sent.append(request)
            return state.answers.first { request.url?.path.hasSuffix($0.key) == true }?.value
        }
        guard let answer else { throw URLError(.notConnectedToInternet) }
        return (Data(answer.1.utf8), answer.0)
    }

    var client: BdClient {
        BdClient(host: URL(string: "https://bd.test")!, publishableKey: "pk_test", siteID: "s", transport: self)
    }
}

private final class Disk: Sendable {
    let data = Mutex<Data?>(nil)
    let isFull = Mutex(false)
    var storage: AnswerStorage {
        AnswerStorage(
            read: { self.data.withLock { $0 } },
            write: { data in
                if self.isFull.withLock({ $0 }) { throw CocoaError(.fileWriteOutOfSpace) }
                self.data.withLock { $0 = data }
            }
        )
    }
}

@MainActor
private final class Clock { var now = Date(timeIntervalSince1970: 1_800_000_000) }

@MainActor
private final class Session: AlertsSession {
    var token: String?
    var userID: String?
    init(_ token: String? = "t", _ userID: String? = "u1") { (self.token, self.userID) = (token, userID) }
    func save(token: String, userID: String) { (self.token, self.userID) = (token, userID) }
    func clear() { (token, userID) = (nil, nil) }
}

private let alertsJSON = """
{"alerts":[{"id":"a1","title":"14 Oak St","body":"Second pass","object":{"name":"visit"},"recordId":"r1",\
"updatedAt":"2026-12-30T12:00:00.123Z"},{"id":"a2","title":"3 new orders","object":{"name":"order"},"rows":3}],\
"unread":2,"next":null}
"""
private let comeBack = QuickAnswer("come_back", "Come back", time: .optional)
private let visits = QuickAnswers(form: "quick-answer-form", answers: [comeBack])
private let form = "forms/quick-answer-form"

@MainActor
@Suite("Alerts and quick answers")
struct AlertsTests {
    private let server = Server([
        "customer/alerts": (200, alertsJSON),
        "forms/quick-answer-form": (200, #"{"success":true}"#),
        "alerts/read": (200, #"{"marked":1,"unread":0}"#)
    ])
    private let disk = Disk()
    private let clock = Clock()

    private func box() -> AnswerBox { AnswerBox(storage: disk.storage, now: { [clock] in clock.now }) }

    private func alert() async throws -> CustomerAlert {
        try #require(try await server.client.alerts(sessionToken: "t", unreadOnly: true).alerts.first)
    }

    private func send(_ box: AnswerBox, owner: String = "u1") async throws -> TimeInterval? {
        try await box.send(client: server.client, sessionToken: "token-\(owner)", owner: owner)
    }

    @Test("An answer waits five seconds, then goes out as it was tapped")
    func sendsOnce() async throws {
        let box = box()
        let given = try box.give(
            comeBack, from: visits, to: await alert(), at: Date(timeIntervalSince1970: 1_800_010_000), owner: "u1"
        )
        #expect(try await send(box) == 5)
        #expect(server.answers.isEmpty)
        clock.now += 5
        #expect(try await send(box) == nil)
        let request = try #require(server.answers.first)
        #expect(request.value(forHTTPHeaderField: "Idempotency-Key") == given.id)
        #expect(request.value(forHTTPHeaderField: "X-BD-Session-Token") == "token-u1")
        let body = String(decoding: request.httpBody ?? Data(), as: UTF8.self)
        for part in [#""answer":"come_back""#, #""record":"r1""#, #""table":"visit""#, #""at":"2027-01-15T10:46:40Z""#] {
            #expect(body.contains(part), "\(body)")
        }
        #expect(server.sent.last?.url?.path.hasSuffix("alerts/read") == true)
        #expect(box.waiting(owner: "u1").isEmpty)
    }

    @Test("Undo works only while it waits, and one alert takes one answer")
    func undo() async throws {
        let box = box()
        let alert = try await alert()
        let given = try box.give(comeBack, from: visits, to: alert, owner: "u1")
        #expect(try box.give(comeBack, from: visits, to: alert, owner: "u1") == given)
        #expect(box.undo(given.id))
        let late = try box.give(comeBack, from: visits, to: alert, owner: "u1")
        clock.now += 5
        #expect(!box.undo(late.id))
        #expect(box.waiting(owner: "u1") == [late])
    }

    @Test("An answer survives a restart and no network, with the same key")
    func offline() async throws {
        let given = try box().give(comeBack, from: visits, to: await alert(), owner: "u1")
        clock.now += 5
        server.goOffline(form)
        #expect(try await send(box()) == AnswerBox.retryTime)
        server.set(form, 200, "not json")
        server.set("alerts/read", 503, "{}")
        #expect(try await send(box()) == AnswerBox.retryTime)
        server.set("alerts/read", 200, "{}")
        let last = box()
        #expect(try await send(last) == nil)
        #expect(last.waiting(owner: "u1").isEmpty)
        #expect(server.answers.map { $0.value(forHTTPHeaderField: "Idempotency-Key") } == [given.id, given.id])
    }

    @Test("A refused answer says why and can be sent again")
    func refused() async throws {
        let box = box()
        let given = try box.give(comeBack, from: visits, to: await alert(), owner: "u1")
        clock.now += 5
        server.set(form, 404, "{}")
        #expect(try await send(box) == nil)
        #expect(box.waiting(owner: "u1").first?.refusal == "The form for this answer isn't live.")
        server.set(form, 200, #"{"success":true}"#)
        box.retry(given.id)
        #expect(try await send(box) == nil)
        #expect(box.waiting(owner: "u1").isEmpty)
    }

    @Test("Never sent under somebody else's session")
    func owners() async throws {
        let box = box()
        try box.give(comeBack, from: visits, to: await alert(), owner: "u1")
        clock.now += 5
        #expect(try await send(box, owner: "u2") == nil)
        #expect(server.answers.isEmpty)
        server.set(form, 401, #"{"error":"signed_out"}"#)
        await #expect(throws: BdError.self) { _ = try await send(box) }
        #expect(box.waiting(owner: "u1").count == 1)
    }

    @Test("A full disk saves nothing and says so")
    func fullDisk() async throws {
        let model = AlertsModel(client: server.client, session: Session(), box: box(), deviceName: "Watch")
        let first = try #require(await model.load()?.first)
        disk.isFull.withLock { $0 = true }
        #expect(!model.answer(first, with: comeBack, from: visits))
        #expect(model.problem != nil)
        #expect(model.alerts?.count == 2)
    }

    @Test("The screen: an answered alert leaves, and undo brings it back")
    func screen() async throws {
        let model = AlertsModel(client: server.client, session: Session(), box: box(), deviceName: "Watch")
        let first = try #require(await model.load()?.first)
        #expect(model.answer(first, with: comeBack, from: visits))
        #expect(model.alerts?.map(\.id) == ["a2"])
        #expect(model.canUndo)
        // Read again before it's sent: still answered.
        await model.load()
        #expect(model.alerts?.map(\.id) == ["a2"])
        model.undo()
        #expect(model.alerts?.map(\.id) == ["a1", "a2"])
        #expect(model.waiting.isEmpty)
    }

    @Test("Connects with a code a phone approved, and an ended sign-in asks again")
    func connects() async {
        let session = Session(nil, nil)
        server.set("device/start", 200, #"{"deviceCode":"secret","userCode":"ABCDEFGH","expiresAt":"x","interval":1}"#)
        server.set("device/poll", 200, #"{"status":"approved","session":{"sessionToken":"t2","user":{"id":"u2"}}}"#)
        let model = AlertsModel(client: server.client, session: session, box: box(), deviceName: "Watch")
        await model.connect()
        #expect(model.isSignedIn)
        #expect(session.token == "t2")
        server.set("customer/alerts", 401, #"{"error":"signed_out"}"#)
        await model.load()
        #expect(!model.isSignedIn)
        #expect(session.token == nil)
    }

    @Test("A token with nobody to go with it, after a reinstall, isn't signed in")
    func reinstalled() {
        let model = AlertsModel(client: server.client, session: Session("t", nil), box: box(), deviceName: "Watch")
        #expect(!model.isSignedIn)
    }

    @Test("Offers times still to come")
    func times() throws {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = try #require(TimeZone(identifier: "America/New_York"))
        for text in ["2027-01-04T14:15:00Z", "2027-01-09T03:40:00Z", "2027-01-10T04:59:00Z", "2027-03-14T06:30:00Z"] {
            let now = try Date(text, strategy: .iso8601)
            let choices = TimeChoice.from(now, calendar: calendar)
            #expect(choices.allSatisfy { $0.date > now })
            #expect(Set(choices.map(\.date)).count == choices.count)
        }
    }
}
