import Foundation
import Testing

@testable import BusinessDashKit

@Suite("Origin, and the platform's error code")
struct OriginAndErrorCodeTests {
    private func client(status: Int = 200, json: String, origin: String?, recorder: StubTransport.Recorder) -> BdClient {
        BdClient(
            host: URL(string: "https://www.businessdash.us")!,
            publishableKey: "pk_test",
            siteID: "",
            origin: origin,
            transport: StubTransport(status: status, json: json, recorder: recorder)
        )
    }

    @Test("An origin is sent on every call, with the session")
    func originIsSent() async throws {
        let recorder = StubTransport.Recorder()
        let api = client(json: #"{"unlocks":[]}"#, origin: "https://zude.app", recorder: recorder).api(sessionToken: "tok")
        _ = try await api.customerPortal.getUnlocks()
        let request = try #require(recorder.request)
        #expect(request.url?.path == "/api/package/v1/customer-portal/unlocks")
        #expect(request.value(forHTTPHeaderField: "Origin") == "https://zude.app")
        #expect(request.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
        #expect(request.value(forHTTPHeaderField: "X-BD-Client") == "swift/1")
    }

    @Test("No origin, none sent; an empty one counts as none")
    func noOrigin() async throws {
        for origin in [nil, ""] as [String?] {
            let recorder = StubTransport.Recorder()
            _ = try await client(json: "{}", origin: origin, recorder: recorder).api().customerPortal.getUnlocks()
            #expect(try #require(recorder.request).value(forHTTPHeaderField: "Origin") == nil)
        }
    }

    @Test("A failure keeps the platform's code and message")
    func errorCode() async throws {
        let recorder = StubTransport.Recorder()
        let api = client(
            status: 401,
            json: #"{"error":"session_token_invalid","message":"Session token is invalid or expired."}"#,
            origin: nil,
            recorder: recorder
        ).api(sessionToken: "old")
        do {
            _ = try await api.customerPortal.getLocker()
            Issue.record("expected a failure")
        } catch let error as BdError {
            #expect(error.status == 401)
            #expect(error.code == "session_token_invalid")
            #expect(error.localizedDescription == "Session token is invalid or expired.")
        }
    }

    @Test("A body whose error isn't a string still gives its message")
    func oddErrorBody() async throws {
        let recorder = StubTransport.Recorder()
        let api = client(status: 400, json: #"{"error":{"x":1},"message":"Nope."}"#, origin: nil, recorder: recorder).api()
        do {
            _ = try await api.customerPortal.getLocker()
            Issue.record("expected a failure")
        } catch let error as BdError {
            #expect(error.code == nil)
            #expect(error.localizedDescription == "Nope.")
        }
    }

    @Test("The configuration's site URL becomes the origin")
    func configurationOrigin() {
        let configuration = BdConfiguration(
            host: URL(string: "https://www.businessdash.us")!,
            publishableKey: "pk_test",
            siteID: "s",
            siteURL: URL(string: "https://example.com/shop")!
        )
        #expect(configuration.client.origin == "https://example.com")
    }
}
