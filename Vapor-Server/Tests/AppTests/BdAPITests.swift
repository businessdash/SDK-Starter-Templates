import Foundation
import Testing
import Vapor
@testable import App

private func sent(_ request: ClientRequest) throws -> [String: JSONValue] {
    let text = try #require(request.body.map { String(buffer: $0) })
    guard case .object(let fields) = try JSONDecoder().decode(JSONValue.self, from: Data(text.utf8)) else {
        Issue.record("body is not a JSON object: \(text)")
        return [:]
    }
    return fields
}

/// `bd.api(...)`: every call the JS SDK makes, staff ones included.
struct BdAPITests {
    @Test func siteRoutesFillInTheSiteAndTakeAQuery() async throws {
        let stub = StubClient(json: #"{"ok":true}"#)
        _ = try await stub.bdClient.api().scheduling.getBooking(token: "t 1", query: ["type": "cancel"])

        let request = try #require(stub.requests.first)
        #expect(request.method == .GET)
        #expect(request.url.path == "/api/package/v1/sites/site-123/scheduling/bookings/by-token/t%201")
        #expect(request.url.query == "type=cancel")
    }

    @Test func staffCallsTakeTwoPathParameters() async throws {
        let stub = StubClient(json: #"{"ok":true}"#)
        _ = try await stub.bdClient.api().partner.revokeKey(clientId: "c1", keyId: "k1")

        let request = try #require(stub.requests.first)
        #expect(request.method == .DELETE)
        #expect(request.url.path.hasSuffix("/partner/clients/c1/keys/k1"))
    }

    @Test func putSendsItsBody() async throws {
        let stub = StubClient(json: #"{"ok":true}"#)
        _ = try await stub.bdClient.api().org.setAvatar(body: .object(["mediaId": .string("m1")]))

        let request = try #require(stub.requests.first)
        #expect(request.method == .PUT)
        #expect(try sent(request)["mediaId"] == .string("m1"))
    }

    @Test func customerHeadersComeFromTheTokensGiven() async throws {
        let stub = StubClient(json: #"{"ok":true}"#)
        let api = stub.bdClient.api(sessionToken: "tok", cartVisitor: "v1")
        _ = try await api.cart.addItem(body: .object(["variantId": .string("x")]))
        _ = try await api.customerPortal.context()

        let cart = try #require(stub.requests.first)
        #expect(cart.headers.first(name: "X-BD-Cart-Visitor") == "v1")
        #expect(cart.headers.first(name: "X-BD-Session-Token") == "tok")
        let portal = try #require(stub.requests.last)
        #expect(portal.headers.first(name: "X-BD-Session-Token") == "tok")
        // No organization given, so none is sent.
        #expect(portal.headers.first(name: "X-BD-Customer-Portal-Org") == nil)
    }

    @Test func aListComesBackAsAList() async throws {
        let stub = StubClient(json: #"[{"orgId":"o1"}]"#)
        let orgs = try await stub.bdClient.api(sessionToken: "tok").customerPortal.myOtherCustomerOrgs()
        guard case .array(let list) = orgs else {
            Issue.record("expected an array, got \(orgs)")
            return
        }
        #expect(list.count == 1)
    }
}

/// The starter version sent with every request, from businessdash.json.
struct ClientHeaderTests {
    private func token(for json: String?) throws -> String {
        let path = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString).path
        defer { try? FileManager.default.removeItem(atPath: path) }
        try json?.write(toFile: path, atomically: true, encoding: .utf8)
        return BdClient.starterToken(in: path)
    }

    @Test func namesTheStarterVersion() throws {
        #expect(try token(for: #"{"starter":"vapor","version":"1.2.0"}"#) == " starter-vapor/1.2.0")
    }

    @Test func saysNothingWithoutAGoodRecord() throws {
        #expect(try token(for: nil) == "")
        #expect(try token(for: "{ not json") == "")
        #expect(try token(for: #"{"version":"1.2.0\r\nX-Evil: 1"}"#) == "")
    }
}
