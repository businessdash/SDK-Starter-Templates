import Foundation
import Testing

@testable import BdStarterApp
@testable import BusinessDashKit

/// A small BD that answers the portal's calls by path, and keeps what it was sent.
private final class FakePortal: BdTransport, @unchecked Sendable {
    private let lock = NSLock()
    private var answers: [String: (Int, String)]
    private var sent: [(path: String, body: JSONValue?)] = []

    init(_ answers: [String: (Int, String)]) { self.answers = answers }

    func send(_ request: URLRequest) async throws -> (Data, Int) {
        let path = String((request.url?.path ?? "").split(separator: "/").suffix(from: 3).joined(separator: "/"))
        let body = request.httpBody.flatMap { try? JSONDecoder().decode(JSONValue.self, from: $0) }
        let (status, json) = lock.withLock {
            sent.append((path, body))
            return answers[path] ?? (404, #"{"message":"No route"}"#)
        }
        return (Data(json.utf8), status)
    }

    func answer(_ path: String, _ status: Int, _ json: String) { lock.withLock { answers[path] = (status, json) } }
    func bodies(_ path: String) -> [JSONValue?] { lock.withLock { sent.filter { $0.path == path }.map(\.body) } }

    var portal: PortalResource {
        BdClient(host: URL(string: "https://bd.test")!, publishableKey: "pk_test", siteID: "s1", transport: self)
            .portal(sessionToken: "tok", organizationID: "org-1")
    }
}

private let work = "customer-portal/work"
private let subscription = "customer-portal/subscription"
private let cancel = "customer-portal/subscription/cancel"
private let gold = #"{"subscription":{"hasAccess":true,"cancelledButActive":false,"expiresAt":null,"plan":{"name":"Gold"}},"offerings":[]}"#

@MainActor
@Suite("Account screen")
struct AccountViewModelTests {
    @Test("Cancel, then keep, sends each and shows it before BD's stored status catches up")
    func cancelAndKeep() async {
        let bd = FakePortal([
            work: (200, #"{"unlinked":true,"jobs":[]}"#), subscription: (200, gold), cancel: (200, #"{"cancelAtPeriodEnd":true}"#)
        ])
        let model = AccountViewModel()
        await model.load(with: bd.portal, owner: "a")
        #expect(model.plan?.action == "Cancel plan")
        await model.changePlan(with: bd.portal)
        // A reload still answers with the old status.
        await model.load(with: bd.portal, owner: "a")
        #expect(model.plan?.action == "Keep my plan")
        await model.changePlan(with: bd.portal)
        #expect(model.plan?.badge == "Active")
        #expect(bd.bodies(cancel) == [.object(["resume": .bool(false)]), .object(["resume": .bool(true)])])
        guard case .loaded(let loaded) = model.state else { Issue.record("no work"); return }
        #expect(loaded.unlinked == true)
    }

    @Test("A change BD refuses says so and leaves the plan as it was")
    func refused() async {
        let bd = FakePortal([work: (200, "{}"), subscription: (200, gold), cancel: (500, "{}")])
        let model = AccountViewModel()
        await model.load(with: bd.portal, owner: "a")
        await model.changePlan(with: bd.portal)
        #expect(model.planError == AccountText.planFailed && model.showsPlan)
        #expect(model.plan?.badge == "Active")
    }

    @Test("Jobs that can't load say so, and the plan still shows; an unread plan leaves the jobs")
    func failedLoads() async {
        let bd = FakePortal([work: (500, "{}"), subscription: (200, gold)])
        let model = AccountViewModel()
        await model.load(with: bd.portal, owner: "a")
        guard case .failed(let message, _) = model.state else { Issue.record("expected a failure"); return }
        #expect(message == AccountText.jobsFailed)
        #expect(model.plan?.name == "Gold")

        bd.answer(work, 200, #"{"unlinked":false,"jobs":[]}"#)
        bd.answer(subscription, 500, "{}")
        await model.load(with: bd.portal, owner: "b")
        #expect(model.plan == nil && !model.showsPlan)
        guard case .loaded = model.state else { Issue.record("expected the work"); return }
    }

    @Test("Another customer never sees the last one's plan or change")
    func anotherCustomer() async {
        let bd = FakePortal([work: (200, "{}"), subscription: (200, gold), cancel: (200, "{}")])
        let model = AccountViewModel()
        await model.load(with: bd.portal, owner: "a")
        await model.changePlan(with: bd.portal)
        await model.load(with: nil, owner: nil)
        #expect(model.plan == nil && model.state == nil)
        await model.load(with: bd.portal, owner: "b")
        #expect(model.plan?.badge == "Active")
    }

    @Test("A job's review starts at 5 stars and carries the job; a refused one is an error")
    func jobReview() async {
        let bd = FakePortal(["customer-portal/reviews": (200, #"{"id":"r1","status":"pending"}"#)])
        let writer = ReviewWriterModel(jobId: "job-1")
        writer.text = " Lovely "
        await writer.send(with: bd.portal)
        #expect(writer.sent)
        #expect(bd.bodies("customer-portal/reviews") == [
            .object(["rating": .number(5), "body": .string("Lovely"), "jobId": .string("job-1")])
        ])

        let refused = ReviewWriterModel(jobId: "job-1")
        refused.text = "Hm"
        await refused.send(with: FakePortal([:]).portal)
        #expect(!refused.sent && refused.error != nil)
    }
}
