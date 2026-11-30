import Foundation
import Testing
import Vapor
@testable import App

/// Records each request and answers with fixed JSON, so a test can check the
/// method, path, headers and body a resource sends without a network.
private final class StubClient: Client, @unchecked Sendable {
    let eventLoop: any EventLoop
    private let json: String
    // Guarded by `lock`: Vapor may call `send` from any thread.
    private let lock = NSLock()
    private var recorded: [ClientRequest] = []

    init(json: String) {
        self.json = json
        self.eventLoop = MultiThreadedEventLoopGroup.singleton.any()
    }

    var requests: [ClientRequest] {
        lock.lock()
        defer { lock.unlock() }
        return recorded
    }

    func delegating(to eventLoop: any EventLoop) -> any Client { self }

    func send(_ request: ClientRequest) -> EventLoopFuture<ClientResponse> {
        lock.lock()
        recorded.append(request)
        lock.unlock()
        var headers = HTTPHeaders()
        headers.contentType = .json
        return eventLoop.makeSucceededFuture(
            ClientResponse(status: .ok, headers: headers, body: ByteBuffer(string: json))
        )
    }
}

private func portal(_ stub: StubClient, org: String? = nil) -> PortalResource {
    let client = BdClient(
        baseURL: "https://businessdash.us/api/package/v1",
        apiKey: "sk_test",
        siteID: "site-123",
        origin: "http://localhost:8080",
        http: stub
    )
    return PortalResource(client: client, sessionToken: "tok", organizationId: org)
}

struct NotificationPreferencesTests {
    @Test func shippingSettingsAreReadWithTheSession() async throws {
        let stub = StubClient(json: #"{"exists":false,"smsEvents":{},"phoneVerified":false}"#)
        let prefs = try await portal(stub).shippingNotificationPreferences()

        #expect(prefs["exists"] == .bool(false))
        let request = try #require(stub.requests.first)
        #expect(request.method == .GET)
        #expect(request.url.string == "https://businessdash.us/api/package/v1/notifications/preferences")
        #expect(request.headers.first(name: "X-BD-Session-Token") == "tok")
    }

    @Test func shippingUpdatesArePatchedAndNullClears() async throws {
        let stub = StubClient(json: #"{"ok":true}"#)
        _ = try await portal(stub).updateShippingNotificationPreferences([
            "smsEvents": .object(["order.shipped": .bool(true)]),
            "webhookUrl": .null,
        ])

        let request = try #require(stub.requests.first)
        #expect(request.method == .PATCH)
        #expect(request.url.path.hasSuffix("/notifications/preferences"))
        let body = try #require(request.body.map { String(buffer: $0) })
        let sent = try JSONDecoder().decode(JSONValue.self, from: Data(body.utf8))
        // Read the object directly: JSONValue's key-path lookup treats null as
        // missing on purpose, and here the null IS the point.
        guard case .object(let fields) = sent else {
            Issue.record("body is not a JSON object: \(body)")
            return
        }
        #expect(fields["smsEvents"] == .object(["order.shipped": .bool(true)]))
        #expect(fields["webhookUrl"] == .null)
    }

    @Test func portalMatrixAndVerificationUseTheirRoutes() async throws {
        let stub = StubClient(json: #"{"ok":true}"#)
        let resource = portal(stub, org: "org-9")
        _ = try await resource.updateNotificationPreferences(["marketing": ["sms": false]])
        _ = try await resource.startPhoneVerification("+15558675309")
        _ = try await resource.confirmVerification(token: "123456")

        #expect(stub.requests.map(\.url.path).map { $0.replacingOccurrences(of: "/api/package/v1/", with: "") } == [
            "customer-portal/notification-preferences",
            "notifications/preferences/verify",
            "notifications/preferences/verify/confirm",
        ])
        #expect(stub.requests.allSatisfy { $0.headers.first(name: "X-BD-Session-Token") == "tok" })
        #expect(stub.requests.first?.headers.first(name: "X-BD-Customer-Portal-Org") == "org-9")
    }
}
