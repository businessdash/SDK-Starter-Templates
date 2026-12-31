import Foundation
import Testing

@testable import BusinessDashKit

private func plan(_ fields: String) throws -> JSONValue {
    try JSONDecoder().decode(JSONValue.self, from: Data(#"{"subscription":{"plan":{"name":"Gold"},\#(fields)},"offerings":[]}"#.utf8))
}

@Suite("The customer's account")
struct CustomerAccountTests {
    @Test("Jobs split on their completed date, and read the same as on the web")
    func jobs() throws {
        let work = try JSONDecoder().decode(CustomerWorkBundle.self, from: Data(#"""
        {"unlinked":false,"jobs":[
          {"id":"j1","name":" ","status":"in_progress","startDate":"2026-09-03T00:00:00.000Z","dueDate":"2026-09-10","statusCompletedAt":null},
          {"id":"j2","name":"Roof","status":"done","startDate":"2026-08-01","dueDate":"2026-08-09","statusCompletedAt":"2026-08-07T10:00:00.000Z"}]}
        """#.utf8))
        #expect(work.currentJobs.map(\.id) == ["j1"])
        #expect(work.pastJobs.map(\.id) == ["j2"])
        #expect(work.currentJobs[0].title == "Service job")
        #expect(work.currentJobs[0].details == "In Progress · Started Sep 3, 2026 · Due Sep 10, 2026")
        #expect(work.currentJobs[0].badge == "In progress")
        #expect(work.pastJobs[0].details == "Done · Completed Aug 7, 2026")
        #expect(work.pastJobs[0].badge == "Completed")
    }

    @Test("The greeting uses a first name when there is one")
    func greeting() {
        #expect(AccountText.greeting(firstName: "Ada") == "Welcome back, Ada.")
        #expect(AccountText.greeting(firstName: " ") == AccountText.intro)
        #expect(AccountText.greeting(firstName: nil) == AccountText.intro)
    }

    @Test("A plan reads from hasAccess, not status")
    func planStates() throws {
        let active = try #require(PlanSummary(plan(#""hasAccess":true,"status":"cancelled","cancelledButActive":false,"expiresAt":"2026-12-01T00:00:00Z""#)))
        #expect(active.name == "Gold" && active.badge == "Active" && active.action == "Cancel plan")
        #expect(active.note == "Renews Dec 1, 2026.")

        let pending = try #require(PlanSummary(plan(#""hasAccess":true,"cancelledButActive":true,"expiresAt":"2026-12-01T00:00:00Z""#)))
        #expect(pending.badge == "Cancelled" && pending.action == "Keep my plan")
        #expect(pending.note == "It won't renew. You keep everything until Dec 1, 2026.")

        let undated = #""hasAccess":true,"cancelledButActive":false,"expiresAt":null"#
        #expect(try PlanSummary(plan(undated))?.note == "Renews automatically.")
        #expect(try PlanSummary(plan(undated), change: .cancelled)?.note == "It won't renew. You keep everything.")

        let lifetime = try #require(PlanSummary(plan(#""hasAccess":true,"type":"lifetime""#)))
        #expect(!lifetime.canChange && lifetime.note == "Yours for good. Nothing renews.")

        #expect(try PlanSummary(plan(#""hasAccess":false,"status":"active""#)) == nil)
        #expect(PlanSummary(.object(["subscription": .null])) == nil)
        #expect(PlanSummary(nil) == nil)
    }

    @Test("The plan section shows only when it has something to say")
    func shown() throws {
        func reply(_ json: String) throws -> JSONValue { try JSONDecoder().decode(JSONValue.self, from: Data(json.utf8)) }
        let onSale = try reply(#"{"subscription":null,"offerings":[{"id":"p1","name":"Gold"}]}"#)
        let nothing = try reply(#"{"subscription":null,"offerings":[]}"#)
        #expect(PlanSummary.isShown(onSale))
        #expect(!PlanSummary.isShown(nothing))
        #expect(!PlanSummary.isShown(nil))
        #expect(PlanSummary.isShown(nothing, error: AccountText.planFailed))
        #expect(try PlanSummary.isShown(plan(#""hasAccess":true"#)))
    }

    @Test("What the customer just did wins over the stored status")
    func changeWins() throws {
        let stale = try plan(#""hasAccess":true,"cancelledButActive":true"#)
        #expect(PlanSummary(stale, change: .resumed)?.badge == "Active")
    }
}
