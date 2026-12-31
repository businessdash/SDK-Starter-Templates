import Foundation
import Synchronization
import Testing

@testable import BdStarterApp
@testable import BusinessDashKit

private final class FakeBd: BdTransport {
    let status: Int
    let json: String
    let seen = Mutex<[URLRequest]>([])
    init(_ status: Int, _ json: String) { (self.status, self.json) = (status, json) }
    func send(_ request: URLRequest) async throws -> (Data, Int) {
        seen.withLock { $0.append(request) }
        return (Data(json.utf8), status)
    }
    var client: BdClient {
        BdClient(host: URL(string: "https://bd.test")!, publishableKey: "pk_test", siteID: "s1", transport: self)
    }
}

@MainActor
private final class Clock {
    var time = ContinuousClock.now
}

@MainActor
@Suite("Paywall")
struct PaywallTests {
    @Test("Asks about the plan, as the customer")
    func asks() async throws {
        let bd = FakeBd(200, #"{"allowed":true,"reason":"plan"}"#)
        #expect(await bd.client.paywall("pro", sessionToken: "tok", organizationID: "org") == .allowed)
        let request = try #require(bd.seen.withLock { $0.first })
        #expect(request.url?.path().hasSuffix("customer-portal/paywall") == true)
        #expect(request.url?.query() == "name=pro")
        #expect(request.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
        #expect(request.value(forHTTPHeaderField: "X-BD-Customer-Portal-Org") == "org")
    }

    @Test("Stays closed when in doubt", arguments: [
        (200, #"{"allowed":false,"reason":"upgrade"}"#, PaywallAccess.upgrade),
        (401, "{}", .signIn), (500, "{}", .unavailable), (404, "{}", .unavailable),
        (200, "{}", .unavailable), (200, #"{"allowed":"true"}"#, .unavailable)
    ])
    func closed(status: Int, json: String, expected: PaywallAccess) async {
        #expect(await FakeBd(status, json).client.paywall("pro", sessionToken: "tok") == expected)
    }

    @Test("A visitor isn't asked about")
    func visitor() async {
        let bd = FakeBd(200, #"{"allowed":true}"#)
        #expect(await bd.client.paywall(nil, sessionToken: nil) == .signIn)
        #expect(bd.seen.withLock { $0.isEmpty })
    }

    @Test("Keeps a yes for five minutes, and never a no")
    func keeps() async {
        let clock = Clock()
        let store = PaywallStore { MainActor.assumeIsolated { clock.time } }
        #expect(store["pro"] == nil)
        #expect(await store.check("pro") { .upgrade } == .upgrade)
        // Just paid.
        #expect(await store.check("pro") { .allowed } == .allowed)
        #expect(await store.check("pro") { .upgrade } == .allowed)
        clock.time += PaywallStore.keep
        #expect(await store.check("pro") { .unavailable } == .allowed)
        #expect(await store.check("pro") { .upgrade } == .upgrade)
        #expect(store["pro"] == .upgrade)
    }

    @Test("A late answer about the last customer is dropped")
    func signOut() async {
        let store = PaywallStore()
        let (gate, open) = AsyncStream.makeStream(of: Void.self)
        let late = Task {
            await store.check("pro") {
                for await _ in gate { break }
                return .allowed
            }
        }
        await Task.yield()
        store.clear()
        open.yield()
        _ = await late.value
        #expect(store["pro"] == nil)
    }
}
