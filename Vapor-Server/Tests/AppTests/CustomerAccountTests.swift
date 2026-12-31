import Foundation
import Testing
@testable import App

/// What /my-account says, the same as the other BD starters.
struct CustomerAccountTests {
    private func json(_ text: String) throws -> JSONValue {
        try JSONDecoder().decode(JSONValue.self, from: Data(text.utf8))
    }

    private func plan(_ fields: String, result: String? = nil) throws -> CustomerAccount.Plan? {
        CustomerAccount.plan(try json(#"{"subscription":{\#(fields)}}"#), result: result)
    }

    private let gold = #""hasAccess":true,"type":"monthly_subscribed","plan":{"name":"Gold"},"expiresAt":"2026-09-03T10:00:00.000Z""#

    @Test func anActivePlanSaysWhenItRenews() throws {
        let active = try #require(try plan(gold))
        #expect(active == .init(name: "Gold", badge: "Active", active: true, text: "Renews Sep 3, 2026.", intent: "cancel", button: "Cancel plan"))
        let bare = try #require(try plan(#""hasAccess":true,"plan":null,"expiresAt":null"#))
        #expect(bare.name == "Subscription")
        #expect(bare.text == "Renews automatically.")
    }

    @Test func aCancelledPlanRunsToItsDateAndCanBeKept() throws {
        let ending = try #require(try plan(gold + #","status":"cancelled","cancelledButActive":true"#))
        #expect(ending.badge == "Cancelled")
        #expect(ending.text == "It won't renew. You keep everything until Sep 3, 2026.")
        #expect(ending.intent == "resume")
        #expect(ending.button == "Keep my plan")
        #expect(try plan(#""hasAccess":true,"cancelledButActive":true"#)?.text == "It won't renew. You keep everything.")
    }

    @Test func theLastChangeWinsOverTheStoredAnswer() throws {
        #expect(try plan(gold, result: "cancelled")?.intent == "resume")
        #expect(try plan(gold + #","cancelledButActive":true"#, result: "resumed")?.intent == "cancel")
        #expect(try plan(gold, result: "error")?.intent == "cancel")
    }

    @Test func aLifetimePlanHasNothingToCancelAndAccessDecides() throws {
        let lifetime = try #require(try plan(#""hasAccess":true,"type":"lifetime""#))
        #expect(lifetime.text == "Yours for good. Nothing renews.")
        #expect(lifetime.intent == nil)
        #expect(try plan(#""hasAccess":false,"status":"active""#) == nil)
        #expect(CustomerAccount.plan(try json(#"{"subscription":null}"#)) == nil)
        #expect(CustomerAccount.plan(nil) == nil)
    }

    @Test func thePlanSectionShowsOnlyWithSomethingToSay() throws {
        let offers = CustomerAccount.planSection(try json(#"{"subscription":null,"offerings":[{"id":"p"}]}"#))
        #expect(offers == .init(plan: nil, none: true, offers: true, failed: false))
        #expect(CustomerAccount.planSection(try json(#"{"subscription":null,"offerings":[]}"#)) == nil)
        #expect(CustomerAccount.planSection(nil) == nil)
        let held = CustomerAccount.planSection(try json(#"{"subscription":{"hasAccess":true},"offerings":[]}"#))
        #expect(held?.plan?.name == "Subscription")
        // The change failed and the plan couldn't be read either: no claim about it.
        #expect(CustomerAccount.planSection(nil, result: "error") == .init(plan: nil, none: false, offers: false, failed: true))
    }

    @Test func jobsAreCurrentUntilCompleted() throws {
        let work = try #require(CustomerAccount.work(try json("""
        {"unlinked":false,"jobs":[
          {"id":"a","name":" ","status":"in_progress","startDate":"2026-09-03","dueDate":"2026-09-10T00:00:00Z","statusCompletedAt":null},
          {"id":"b","name":"Boiler","status":"done","startDate":"2026-08-01","dueDate":"2026-08-02","statusCompletedAt":"2026-08-04T09:00:00Z"}
        ]}
        """)))
        #expect(work.current.map(\.name) == ["Service job"])
        #expect(work.current.map(\.line) == ["In Progress · Started Sep 3, 2026 · Due Sep 10, 2026"])
        #expect(work.current.map(\.badge) == ["In progress"])
        #expect(work.past.map(\.name) == ["Boiler"])
        #expect(work.past.map(\.line) == ["Done · Completed Aug 4, 2026"])
        #expect(CustomerAccount.work(nil) == nil)
        #expect(CustomerAccount.work(try json(#"{"unlinked":true}"#))?.unlinked == true)
    }

    @Test func aReviewCarriesItsJob() {
        let id = "11111111-2222-4333-8444-555555555555"
        #expect(CustomerAccount.review(.init(rating: "4", body: " Good ", jobId: id)) == .ok(.init(rating: 4, title: nil, body: "Good", jobId: id)))
        #expect(CustomerAccount.review(.init(rating: "5", body: "Good", jobId: "")) == .ok(.init(rating: 5, title: nil, body: "Good")))
        #expect(CustomerAccount.review(.init(rating: "9", body: "Good")) == .refused("Choose a rating from 1 to 5 stars."))
        guard case .refused = CustomerAccount.review(.init(rating: "5", body: "Good", jobId: "../x")) else {
            Issue.record("a job id that isn't one was taken")
            return
        }
    }
}
