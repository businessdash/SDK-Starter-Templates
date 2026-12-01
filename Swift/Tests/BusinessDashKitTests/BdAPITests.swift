import Foundation
import Testing

@testable import BusinessDashKit

/// One call through `client.api(...)`, returning what it decoded and what it sent.
private func call(
    json: String = #"{"ok":true}"#,
    _ make: (BdClient) async throws -> JSONValue
) async throws -> (JSONValue, URLRequest) {
    let recorder = StubTransport.Recorder()
    let client = BdClient(
        host: URL(string: "https://www.businessdash.us")!,
        publishableKey: "pk_test",
        siteID: "site-123",
        transport: StubTransport(json: json, recorder: recorder)
    )
    let value = try await make(client)
    let request = try #require(recorder.request)
    return (value, request)
}

private func body(_ request: URLRequest) throws -> [String: Any] {
    let data = try #require(request.httpBody)
    return try #require(try JSONSerialization.jsonObject(with: data) as? [String: Any])
}

@Suite("client.api: every JS SDK call")
struct BdAPITests {
    @Test("Site routes fill in the site id; the query rides along")
    func siteRouteAndQuery() async throws {
        let (_, request) = try await call {
            try await $0.api().scheduling.getAvailableSlots(slug: "intro", query: ["from": "2026-12-01", "to": "2026-12-07"])
        }
        let url = try #require(request.url)
        #expect(request.httpMethod == "GET")
        #expect(url.path == "/api/package/v1/sites/site-123/scheduling/event-types/intro/slots")
        #expect(url.query == "from=2026-12-01&to=2026-12-07")
        #expect(request.httpBody == nil)
    }

    @Test("Customer portal calls send the session and the company")
    func portalHeaders() async throws {
        let (_, request) = try await call {
            try await $0.api(sessionToken: "tok", portalOrganizationID: "org-9").customerPortal.getJob(jobId: "job-1")
        }
        #expect(request.url?.path.hasSuffix("/customer-portal/jobs/job-1") == true)
        #expect(request.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
        #expect(request.value(forHTTPHeaderField: "X-BD-Customer-Portal-Org") == "org-9")
    }

    @Test("A token that wasn't given is not sent")
    func missingTokenIsOmitted() async throws {
        let (_, request) = try await call { try await $0.api(sessionToken: "tok").customerPortal.context() }
        #expect(request.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
        #expect(request.value(forHTTPHeaderField: "X-BD-Customer-Portal-Org") == nil)
    }

    @Test("Cart calls send the visitor and the body")
    func cartBody() async throws {
        let (_, request) = try await call {
            try await $0.api(cartVisitor: "visitor-1").cart.addItem(body: .object(["variantId": .string("v1"), "quantity": .number(2)]))
        }
        #expect(request.httpMethod == "POST")
        #expect(request.url?.path.hasSuffix("/cart/items") == true)
        #expect(request.value(forHTTPHeaderField: "X-BD-Cart-Visitor") == "visitor-1")
        #expect(request.value(forHTTPHeaderField: "X-BD-Session-Token") == nil)
        let sent = try body(request)
        #expect(sent["variantId"] as? String == "v1")
        #expect(sent["quantity"] as? Double == 2)
    }

    @Test("DELETE can carry a body")
    func deleteWithBody() async throws {
        let (_, request) = try await call {
            try await $0.api(sessionToken: "tok").customerPortal.unsubscribePush(body: .object(["deviceToken": .string("d")]))
        }
        #expect(request.httpMethod == "DELETE")
        #expect(try body(request)["deviceToken"] as? String == "d")
    }

    @Test("Consent and sign-in routes use their own headers")
    func otherHeaders() async throws {
        let (_, consent) = try await call { try await $0.api(visitorKey: "vk").consent.get() }
        #expect(consent.value(forHTTPHeaderField: "x-bd-visitor") == "vk")

        let (_, deletion) = try await call { try await $0.api(sessionToken: "tok").customerAuth.deleteAccount() }
        #expect(deletion.httpMethod == "POST")
        #expect(deletion.value(forHTTPHeaderField: "x-bd-session") == "tok")
    }

    @Test("A route that answers with a list comes back as one")
    func arrayResponse() async throws {
        let (value, _) = try await call(json: #"[{"orgId":"o1"},{"orgId":"o2"}]"#) {
            try await $0.api(sessionToken: "tok").customerPortal.myOtherCustomerOrgs()
        }
        guard case .array(let orgs) = value else {
            Issue.record("expected an array, got \(value)")
            return
        }
        #expect(orgs.count == 2)
    }

    @Test("The access gate still throws")
    func gate() async throws {
        await #expect(throws: BdError.self) {
            _ = try await call(json: #"{"available":false,"reason":"plan_required","message":"Upgrade"}"#) {
                try await $0.api().storefront.listProducts()
            }
        }
    }
}
