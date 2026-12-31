import Foundation
import Testing

@testable import BusinessDashKit

private final class Recorder: BdTransport, @unchecked Sendable {
    private let lock = NSLock()
    private var _requests: [URLRequest] = []
    private var answers: [(String, Int)]

    init(_ answers: (String, Int)...) { self.answers = answers }
    var requests: [URLRequest] { lock.withLock { _requests } }

    func send(_ request: URLRequest) async throws -> (Data, Int) {
        lock.withLock {
            _requests.append(request)
            let (body, status) = answers.count > 1 ? answers.removeFirst() : answers[0]
            return (Data(body.utf8), status)
        }
    }
}

private func answer(_ standing: String, open: Bool = true) -> String {
    """
    {"program":{"key":"my-beta","kind":"beta","name":"My beta","description":null,"isOpen":\(open),
    "roles":[{"key":"tester","label":"Tester"}]},"standing":\(standing)}
    """
}

@Suite("Beta sign-up")
struct BdAccessTests {
    private func access(_ recorder: Recorder) -> BdAccess {
        BdAccess(client: BdClient(
            host: URL(string: "https://bd.test")!, publishableKey: "pk_test", siteID: "site-1", transport: recorder
        ))
    }

    @Test("reads a program signed out")
    func signedOut() async throws {
        let recorder = Recorder((answer("null"), 200))
        let result = try await access(recorder).program("my-beta")
        #expect(result.program.name == "My beta")
        #expect(result.program.roles.first?.key == "tester")
        #expect(!result.canApply)
        #expect(recorder.requests[0].url?.path() == "/api/package/v1/auth/access/my-beta")
        #expect(recorder.requests[0].value(forHTTPHeaderField: "x-bd-session") == nil)
    }

    @Test("an expired session reads as signed out")
    func expired() async throws {
        let recorder = Recorder((#"{"error":"session_token_invalid","message":"Expired."}"#, 401), (answer("null"), 200))
        let result = try await access(recorder).program("my-beta", token: "old")
        #expect(result.standing == nil)
        #expect(recorder.requests.count == 2)
    }

    @Test("applies with the customer's session")
    func applies() async throws {
        let standing = #"{"status":"approved","role":"tester","appliedAt":"2026-12-29T00:00:00Z","links":{"testflight":"https://testflight.apple.com/join/x","googleGroup":"https://groups.google.com/g/x"}}"#
        let recorder = Recorder((answer(standing), 200))
        let result = try await access(recorder).apply(to: "my-beta", as: "tester", note: "Hello", token: "tok")
        #expect(result.standing?.isApproved == true)
        #expect(result.standing?.links?.testflight?.host() == "testflight.apple.com")
        #expect(result.standing?.links?.googleGroup?.host() == "groups.google.com")
        let request = try #require(recorder.requests.first)
        #expect(request.httpMethod == "POST")
        #expect(request.value(forHTTPHeaderField: "x-bd-session") == "tok")
        let sent = try #require(try JSONSerialization.jsonObject(with: request.httpBody ?? Data()) as? [String: Any])
        #expect(sent["role"] as? String == "tester")
        #expect(sent["note"] as? String == "Hello")
        #expect(sent["device"] == nil)
    }

    @Test("a closed program or an earlier request can't be applied to")
    func canApply() async throws {
        let none = #"{"status":"none","role":null,"appliedAt":null}"#
        let pending = #"{"status":"pending","role":null,"appliedAt":null}"#
        #expect(try await access(Recorder((answer(none), 200))).program("b", token: "t").canApply)
        #expect(try await !access(Recorder((answer(none, open: false), 200))).program("b", token: "t").canApply)
        #expect(try await !access(Recorder((answer(pending), 200))).program("b", token: "t").canApply)
    }
}
