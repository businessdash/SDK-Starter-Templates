import Foundation
import Testing
import Vapor
import VaporTesting
@testable import App

/// Answers each BD path with its own JSON, and keeps what was posted.
private final class FakeBd: Client, @unchecked Sendable {
    let eventLoop: any EventLoop = MultiThreadedEventLoopGroup.singleton.any()
    private let lock = NSLock()
    private var answers: [String: (HTTPStatus, String)]
    private var bodies: [(path: String, body: JSONValue)] = []

    init(_ answers: [String: (HTTPStatus, String)]) { self.answers = answers }

    func delegating(to eventLoop: any EventLoop) -> any Client { self }

    func posted(_ path: String) -> [JSONValue] {
        lock.withLock { bodies.filter { $0.path == path }.map(\.body) }
    }

    func send(_ request: ClientRequest) -> EventLoopFuture<ClientResponse> {
        let path = request.url.path.replacingOccurrences(of: "/api/package/v1/", with: "")
        let (status, json) = lock.withLock {
            if request.method == .POST, let body = request.body {
                bodies.append((path, (try? JSONDecoder().decode(JSONValue.self, from: Data(buffer: body))) ?? .null))
            }
            return answers[path] ?? (.notFound, "{}")
        }
        var headers = HTTPHeaders()
        headers.contentType = .json
        return eventLoop.makeSucceededFuture(ClientResponse(status: status, headers: headers, body: ByteBuffer(string: json)))
    }
}

private let jobID = "11111111-2222-4333-8444-555555555555"
private let subscription = "customer-portal/subscription"
private let cancelPath = "customer-portal/subscription/cancel"
private let workPath = "customer-portal/work"
private let reviewsPath = "customer-portal/reviews"

/// /my-account against a stand-in for BD.
struct MyAccountTests {
    private func site(
        _ changes: [String: (HTTPStatus, String)] = [:],
        _ body: (TestingApplicationTester, FakeBd) async throws -> Void
    ) async throws {
        let bd = FakeBd([
            "auth/me": (.ok, #"{"user":{"email":"ada@example.com","firstName":"Ada <b>"},"organizationId":"org"}"#),
            subscription: (.ok, #"{"subscription":{"hasAccess":true,"type":"monthly_subscribed","cancelledButActive":false,"expiresAt":"2026-09-03T10:00:00Z","plan":{"name":"Gold"}}}"#),
            cancelPath: (.ok, #"{"cancelAtPeriodEnd":true}"#),
            workPath: (.ok, """
            {"unlinked":false,"jobs":[
              {"id":"\(jobID)","name":"Roof","status":"in_progress"},
              {"id":"b","name":"Boiler","status":"done","statusCompletedAt":"2026-08-04T09:00:00Z"}
            ]}
            """),
            reviewsPath: (.ok, #"{"status":"pending"}"#),
        ].merging(changes) { $1 })
        try await withApp(configure: configure) { app in
            app.bd = BdClient(baseURL: "https://bd.test/api/package/v1", apiKey: "bd_test", siteID: "site", origin: "http://localhost", http: bd)
            try await body(try app.testing(), bd)
        }
    }

    private let cookie: HTTPHeaders = ["Cookie": "bd_session=tok-secret"]

    private func get(_ tester: TestingApplicationTester, _ path: String = "/my-account") async throws -> TestingHTTPResponse {
        try await tester.sendRequest(.GET, path, headers: cookie)
    }

    private func post(
        _ tester: TestingApplicationTester, _ path: String, _ form: [String: String], origin: String? = nil
    ) async throws -> TestingHTTPResponse {
        var headers = cookie
        if let origin { headers.add(name: .origin, value: origin) }
        return try await tester.sendRequest(.POST, path, headers: headers) { try $0.content.encode(form, as: .urlEncodedForm) }
    }

    private func expectInOrder(_ html: String, _ parts: [String], sourceLocation: SourceLocation = #_sourceLocation) {
        var rest = html[...]
        for part in parts {
            guard let found = rest.range(of: part) else {
                Issue.record("\(part) is missing or out of order", sourceLocation: sourceLocation)
                return
            }
            rest = rest[found.upperBound...]
        }
    }

    @Test func theDashboard() async throws {
        try await site { tester, _ in
            let page = try await get(tester)
            #expect(page.status == .ok)
            #expect(page.headers.first(name: .cacheControl) == "no-store")
            expectInOrder(page.body.string, [
                "Welcome back, Ada", "Sign out", "Your plan", "Gold", "Renews Sep 3, 2026.", "Cancel plan",
                "Current jobs", "Roof", "Leave a review", jobID, "★★★★★ (5)", "Past jobs", "Boiler",
                "Completed Aug 4, 2026", "Delete my account", "</html>",
            ])
            #expect(!page.body.string.contains("Ada <b>"))
            #expect(!page.body.string.contains("tok-secret"))
        }
    }

    @Test func cancellingAndKeepingThePlan() async throws {
        try await site { tester, bd in
            let answer1 = try await post(tester, "/my-account/plan", ["intent": "cancel"])
            #expect(answer1.headers.first(name: .location) == "/my-account?plan=cancelled")
            let page = try await get(tester, "/my-account?plan=cancelled").body.string
            #expect(page.contains("Keep my plan"))
            #expect(!page.contains("Cancel plan"))
            let answer2 = try await post(tester, "/my-account/plan", ["intent": "resume"])
            #expect(answer2.headers.first(name: .location) == "/my-account?plan=resumed")
            #expect(bd.posted(cancelPath) == [.object(["resume": .bool(false)]), .object(["resume": .bool(true)])])
        }
    }

    @Test func aChangeThatFailsSaysSo() async throws {
        try await site([cancelPath: (.conflict, "{}")]) { tester, _ in
            for intent in ["cancel", "other"] {
                let answer3 = try await post(tester, "/my-account/plan", ["intent": intent])
                #expect(answer3.headers.first(name: .location) == "/my-account?plan=error")
            }
            expectInOrder(try await get(tester, "/my-account?plan=error").body.string, ["Cancel plan", "We couldn't change your plan. Please try again."])
        }
    }

    @Test func anUnreadablePartLeavesTheRest() async throws {
        try await site([subscription: (.forbidden, "{}"), workPath: (.forbidden, "{}")]) { tester, _ in
            let page = try await get(tester)
            #expect(page.status == .ok)
            #expect(page.body.string.contains("We couldn't load your jobs just now."))
            #expect(!page.body.string.contains("Your plan"))
            #expect(!page.body.string.contains("You don't have a plan yet."))
            #expect(!page.body.string.contains("You don't have any jobs yet."))
        }
    }

    @Test func withoutAPlanTheSectionNeedsOneOnSale() async throws {
        try await site([subscription: (.ok, #"{"subscription":null,"offerings":[{"id":"p"}]}"#)]) { tester, _ in
            expectInOrder(try await get(tester).body.string, ["Your plan", "You don't have a plan yet.", #"href="/subscriptions""#])
        }
        try await site([subscription: (.ok, #"{"subscription":null,"offerings":[]}"#)]) { tester, _ in
            let html = try await get(tester).body.string
            #expect(!html.contains("Your plan"))
            #expect(!html.contains("See plans"))
            #expect(html.contains("Current jobs"))
        }
        try await site([subscription: (.forbidden, "{}")]) { tester, _ in
            let html = try await get(tester, "/my-account?plan=error").body.string
            #expect(html.contains("We couldn't change your plan. Please try again."))
            #expect(!html.contains("You don't have a plan yet."))
        }
    }

    @Test func noJobsAndNoLinkedAccount() async throws {
        try await site([workPath: (.ok, #"{"unlinked":false,"jobs":[]}"#)]) { tester, _ in
            let answer4 = try await get(tester)
            #expect(answer4.body.string.contains("You don't have any jobs yet."))
        }
        try await site([workPath: (.ok, #"{"unlinked":true,"jobs":[]}"#)]) { tester, _ in
            let answer5 = try await get(tester)
            #expect(answer5.body.string.contains("We couldn't find any jobs linked to your account yet."))
        }
    }

    @Test func aJobReviewNamesTheJob() async throws {
        try await site { tester, bd in
            let sent = try await post(tester, "/my-account/review", ["rating": "4", "title": "Tidy", "body": "Good work", "jobId": jobID])
            #expect(sent.status == .seeOther)
            let next = try #require(sent.headers.first(name: .location))
            let answer6 = try await get(tester, next)
            #expect(answer6.body.string.contains("Your review was submitted and will appear once it"))
            #expect(bd.posted(reviewsPath) == [.object([
                "rating": .number(4), "title": .string("Tidy"), "body": .string("Good work"), "jobId": .string(jobID),
            ])])
        }
    }

    @Test func aReviewThatFailsKeepsWhatWasWritten() async throws {
        try await site([reviewsPath: (.badRequest, "{}")]) { tester, _ in
            let page = try await post(tester, "/my-account/review", ["rating": "2", "body": "Kept words", "jobId": jobID])
            #expect(page.status == .unprocessableEntity)
            expectInOrder(page.body.string, ["<details open", "submit your review. Please try again.", #"value="2" selected"#, "Kept words"])
            #expect(!page.body.string.contains("Thanks!"))
        }
    }

    @Test func otherSitesAndSignedOutVisitorsChangeNothing() async throws {
        try await site { tester, bd in
            for path in ["/my-account/plan", "/my-account/review"] {
                let form = ["intent": "cancel", "rating": "5", "body": "x"]
                let answer7 = try await post(tester, path, form, origin: "https://evil.example")
                #expect(answer7.status == .forbidden)
            }
            #expect(bd.posted(cancelPath).isEmpty && bd.posted(reviewsPath).isEmpty)
        }
        try await site(["auth/me": (.unauthorized, "{}")]) { tester, bd in
            let answer8 = try await post(tester, "/my-account/plan", ["intent": "cancel"])
            #expect(answer8.headers.first(name: .location) == "/my-account")
            let answer9 = try await post(tester, "/my-account/review", ["rating": "5", "body": "x"])
            #expect(answer9.headers.first(name: .location) == "/my-account")
            #expect(bd.posted(cancelPath).isEmpty && bd.posted(reviewsPath).isEmpty)
        }
    }
}
