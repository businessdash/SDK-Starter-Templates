import Foundation
import Testing
import Vapor
import VaporTesting
@testable import App

private let paywallPath = "customer-portal/paywall"
private let checkoutPath = "subscriptions/p2/checkout"
private let secret = "thank you for being one"
private let yes = #"{"allowed":true,"reason":"plan"}"#
private let no = #"{"allowed":false,"reason":"upgrade"}"#

/// Answers each BD path with its own JSON, which a test can change, and keeps the requests.
private final class FakeBd: Client, @unchecked Sendable {
    let eventLoop: any EventLoop = MultiThreadedEventLoopGroup.singleton.any()
    private let lock = NSLock()
    private var answers: [String: (HTTPStatus, String)]
    private var requests: [(path: String, request: ClientRequest)] = []

    init(_ answers: [String: (HTTPStatus, String)]) { self.answers = answers }

    func delegating(to eventLoop: any EventLoop) -> any Client { self }

    func answer(_ path: String, _ status: HTTPStatus, _ json: String) {
        lock.withLock { answers[path] = (status, json) }
    }

    func sent(_ path: String) -> [ClientRequest] {
        lock.withLock { requests.filter { $0.path == path }.map(\.request) }
    }

    func send(_ request: ClientRequest) -> EventLoopFuture<ClientResponse> {
        let path = request.url.path.replacingOccurrences(of: "/api/package/v1/", with: "")
        let (status, json) = lock.withLock {
            requests.append((path, request))
            return answers[path] ?? (.notFound, "{}")
        }
        var headers = HTTPHeaders()
        headers.contentType = .json
        return eventLoop.makeSucceededFuture(ClientResponse(status: status, headers: headers, body: ByteBuffer(string: json)))
    }
}

private struct Fixture: Decodable {
    struct Case: Decodable {
        let name: String
        let items: [SubscriptionPlan]
        let period: String?
        let page: JSONValue
    }
    let cases: [Case]

    static func load() throws -> Fixture {
        let url = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Fixtures/plans-parity.json")
        return try JSONDecoder().decode(Fixture.self, from: Data(contentsOf: url))
    }
}

/// Swift leaves a nil out where the SDK writes null.
private func withoutNulls(_ value: JSONValue) -> JSONValue {
    switch value {
    case .object(let object): .object(object.filter { $0.value != .null }.mapValues(withoutNulls))
    case .array(let items): .array(items.map(withoutNulls))
    default: value
    }
}

/// The plans page, checkout and the paywall, against a stand-in for BD.
struct PlansTests {
    private func site(_ body: (TestingApplicationTester, FakeBd) async throws -> Void) async throws {
        let bd = FakeBd([
            "subscriptions": (.ok, #"{"items":[]}"#),
            checkoutPath: (.ok, #"{"stripeUrl":"https://pay.test/1"}"#),
            paywallPath: (.ok, yes),
        ])
        try await withApp(configure: configure) { app in
            app.bd = BdClient(baseURL: "https://bd.test/api/package/v1", apiKey: "bd_test", siteID: "site", origin: "https://shop.test", http: bd)
            app.get("pro") { req in
                try await req.paywall("pro")
                return "Reports"
            }
            app.get("part") { req in
                try await req.view.render("paywall-notice", ["access": await req.paywallAccess("part")])
            }
            try await body(try app.testing(), bd)
        }
    }

    private func get(_ tester: TestingApplicationTester, _ path: String, as token: String? = nil) async throws -> TestingHTTPResponse {
        try await tester.sendRequest(.GET, path, headers: token.map { ["Cookie": "bd_session=\($0)"] } ?? [:])
    }

    private func buy(
        _ tester: TestingApplicationTester, _ form: [String: String], as token: String?, origin: String? = nil
    ) async throws -> TestingHTTPResponse {
        var headers: HTTPHeaders = token.map { ["Cookie": "bd_session=\($0)"] } ?? [:]
        if let origin { headers.add(name: .origin, value: origin) }
        return try await tester.sendRequest(.POST, "/" + checkoutPath, headers: headers) { try $0.content.encode(form, as: .urlEncodedForm) }
    }

    private func location(_ response: TestingHTTPResponse) -> String? { response.headers.first(name: .location) }

    private func publish(_ bd: FakeBd) throws {
        let items = try JSONEncoder().encode(Fixture.load().cases[2].items)
        bd.answer("subscriptions", .ok, #"{"items":\#(String(decoding: items, as: UTF8.self))}"#)
    }

    @Test func showsWhatTheSDKShows() throws {
        for testCase in try Fixture.load().cases {
            let page = PlanPage(testCase.items, period: testCase.period)
            let got = try JSONDecoder().decode(JSONValue.self, from: JSONEncoder().encode(page))
            #expect(got == withoutNulls(testCase.page), "\(testCase.name)")
        }
    }

    @Test func samplesUntilAPlanIsPublished() async throws {
        try await site { tester, bd in
            let monthly = try await get(tester, "/subscriptions").body.string
            for text in ["These are sample plans.", "$49.00", "14-day free trial", "Compare plans", "</html>"] {
                #expect(monthly.contains(text))
            }
            #expect(!monthly.contains("/checkout"))
            let yearly = try await get(tester, "/subscriptions?billing=year").body.string
            #expect(yearly.contains("$490.00") && !yearly.contains("$49.00"))

            // The first real plan shows on the next visit.
            try publish(bd)
            let real = try await get(tester, "/subscriptions").body.string
            #expect(real.contains("Crew") && !real.contains("sample"))
        }
    }

    @Test func aFailedCallShowsAnErrorAndNoSamples() async throws {
        try await site { tester, bd in
            for (status, body) in [(HTTPStatus.internalServerError, "{}"), (.forbidden, "{}"), (.ok, #"{"odd":true}"#)] {
                bd.answer("subscriptions", status, body)
                let html = try await get(tester, "/subscriptions").body.string
                #expect(html.contains("We couldn't load the plans"))
                #expect(!html.contains("sample plans") && !html.contains("$49.00"))
            }
        }
    }

    @Test func everyWayToPay() async throws {
        try await site { tester, bd in
            try publish(bd)
            let html = try await get(tester, "/subscriptions").body.string
            for text in [
                "One &lt;van&gt; &amp; a phone.", "Recommended", "50% off for 3 months", "plus $5.00 per rep, at least 3",
                "Coming soon", #"value="p2m""#, "$129.00", "/3 months", #"value="p2q""#, "$999.00", #"value="p2l""#,
                #"<td><span class="plan-tag">Coming soon</span></td>"#,
            ] { #expect(html.contains(text), "\(text)") }
            let yearly = try await get(tester, "/subscriptions?billing=year").body.string
            #expect(yearly.contains(#"value="p2y""#))
            #expect(yearly.contains(#"billing=year" aria-current="true""#))
        }
    }

    @Test func checkoutGoesOutAsTheCustomer() async throws {
        try await site { tester, bd in
            let answer = try await buy(tester, ["priceId": "p2y", "billing": "year", "amountCents": "1"], as: "tok")
            #expect(location(answer) == "https://pay.test/1")
            let sent = try #require(bd.sent(checkoutPath).first)
            #expect(sent.headers.first(name: "X-BD-Session-Token") == "tok")
            let body = try #require(sent.body)
            #expect(try JSONDecoder().decode(JSONValue.self, from: Data(buffer: body)) == .object([
                "priceId": .string("p2y"),
                "successUrl": .string("https://shop.test/subscriptions?billing=year&status=success"),
                "cancelUrl": .string("https://shop.test/subscriptions?billing=year&status=cancelled"),
            ]))
        }
    }

    @Test func checkoutSignedOutOrRefused() async throws {
        try await site { tester, bd in
            let signIn = "/my-account?next=%2Fsubscriptions%3Fbilling%3Dyear"
            #expect(try await location(buy(tester, ["billing": "year"], as: nil)) == signIn)
            #expect(try await buy(tester, [:], as: "tok", origin: "https://evil.example").status == .forbidden)
            #expect(bd.sent(checkoutPath).isEmpty)

            bd.answer(checkoutPath, .unauthorized, "{}")
            #expect(try await location(buy(tester, ["billing": "year"], as: "old")) == signIn)

            bd.answer(checkoutPath, .conflict, #"{"message":"You already have this plan."}"#)
            let refused = try await buy(tester, ["priceId": "p2m"], as: "tok")
            #expect(refused.status == .unprocessableEntity)
            #expect(refused.body.string.contains("You already have this plan."))
        }
    }

    @Test func membersSignedOutGoesToSignInAndBack() async throws {
        try await site { tester, bd in
            let answer = try await get(tester, "/members?a=1")
            #expect(answer.status == .seeOther)
            #expect(location(answer) == "/my-account?next=%2Fmembers%3Fa%3D1")
            #expect(!answer.body.string.contains(secret))
            #expect(bd.sent(paywallPath).isEmpty)

            bd.answer(paywallPath, .unauthorized, "{}")
            #expect(try await location(get(tester, "/members", as: "old")) == "/my-account?next=%2Fmembers")
        }
    }

    @Test func membersWithoutAPlanWhoThenPays() async throws {
        try await site { tester, bd in
            bd.answer(paywallPath, .ok, no)
            let answer = try await get(tester, "/members", as: "tok")
            #expect(location(answer) == "/subscriptions")
            #expect(!answer.body.string.contains(secret))
            #expect(try await location(get(tester, "/pro", as: "tok")) == "/subscriptions")

            // A no isn't kept, so the next page opens.
            bd.answer(paywallPath, .ok, yes)
            let page = try await get(tester, "/members", as: "tok")
            #expect(page.status == .ok && page.body.string.contains(secret))
            #expect(page.headers.first(name: .cacheControl) == "no-store")
            #expect(try await get(tester, "/pro", as: "tok").body.string == "Reports")
        }
    }

    @Test func staysClosedWhenNobodyCanSay() async throws {
        try await site { tester, bd in
            for (status, body) in [
                (HTTPStatus.internalServerError, "{}"), (.ok, #"{"allowed":"yes"}"#), (.ok, #"{"allowed":1}"#), (.ok, "{}"),
                (.ok, #"{"available":false,"reason":"payment_required","message":"x"}"#),
            ] {
                bd.answer(paywallPath, status, body)
                let page = try await get(tester, "/members", as: "tok")
                #expect(page.status == .serviceUnavailable)
                #expect(page.body.string.contains("check your plan") && !page.body.string.contains(secret))
                let pro = try await get(tester, "/pro", as: "tok")
                #expect(pro.status == .serviceUnavailable && !pro.body.string.contains("Reports"))
            }
        }
    }

    @Test func aYesIsKeptForThatCustomerAndName() async throws {
        try await site { tester, bd in
            let first = try await get(tester, "/members", as: "tok")
            #expect(first.status == .ok)
            bd.answer(paywallPath, .ok, no)
            let second = try await get(tester, "/members", as: "tok")
            #expect(second.status == .ok)
            #expect(bd.sent(paywallPath).count == 1)
            #expect(bd.sent(paywallPath)[0].headers.first(name: "X-BD-Session-Token") == "tok")
            #expect(bd.sent(paywallPath)[0].url.query == nil)

            let someoneElse = try await get(tester, "/members", as: "someone-else")
            #expect(someoneElse.status == .seeOther)
            let otherName = try await get(tester, "/pro", as: "tok")
            #expect(otherName.status == .seeOther)
            #expect(bd.sent(paywallPath).last?.url.query == "name=pro")
        }
    }

    @Test func partOfAPage() async throws {
        try await site { tester, bd in
            bd.answer(paywallPath, .ok, no)
            let html = try await get(tester, "/part", as: "tok").body.string
            #expect(html.contains("This is part of a paid plan") && html.contains(#"href="/subscriptions""#))
        }
    }

    @Test func theMemory() async throws {
        final class Clock: @unchecked Sendable {
            private let lock = NSLock()
            private var time = Date(timeIntervalSince1970: 0)
            private var asked = 0
            var now: Date { lock.withLock { time } }
            var asks: Int { lock.withLock { asked } }
            func pass(_ seconds: TimeInterval) { lock.withLock { time += seconds } }
            func ask() { lock.withLock { asked += 1 } }
        }
        let clock = Clock()
        let memory = PaywallMemory(now: { clock.now })
        let ask: @Sendable (PaywallAccess.Reason) -> @Sendable () async -> PaywallAccess.Reason = { reason in
            { clock.ask(); try? await Task.sleep(for: .milliseconds(50)); return reason }
        }

        // Asked at the same moment: one call, for a no too.
        await withTaskGroup(of: PaywallAccess.Reason.self) { group in
            for _ in 0..<5 { group.addTask { await memory.read("k", ask: ask(.upgrade)) } }
            for await reason in group { #expect(reason == .upgrade) }
        }
        #expect(clock.asks == 1)

        #expect(await memory.read("k", ask: ask(.staff)) == .staff)
        clock.pass(299)
        #expect(await memory.read("k", ask: ask(.upgrade)) == .staff)
        clock.pass(2)
        #expect(await memory.read("k", ask: ask(.plan)) == .plan)
        #expect(await memory.read("k", fresh: true, ask: ask(.upgrade)) == .upgrade)
        #expect(await memory.read("k", ask: ask(.unavailable)) == .unavailable)
    }

    @Test func signInOnlyComesBackToThisSite() {
        for path in ["//evil.test", "/\\evil.test", "/\t/evil.test", "https://evil.test", ""] {
            #expect(PaywallAccess(.signIn, returnTo: path).href == "/my-account")
            #expect(SignInController.safeNext(path) == nil)
        }
        #expect(PaywallAccess(.signIn, returnTo: "/reports?a=1&b").href == "/my-account?next=%2Freports%3Fa%3D1%26b")
    }
}
