package app.bd

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class CustomerAccountTest {
    private fun plan(fields: String): JsonElement =
        Json.parseToJsonElement("""{"subscription":{"plan":{"name":"Gold"},$fields},"offerings":[]}""")

    @Test
    fun `jobs split on their completed date, and read the same as on the web`() {
        val work = CustomerWork.from(
            Json.parseToJsonElement(
                """{"unlinked":false,"jobs":[
                {"id":"j1","name":" ","status":"in_progress","startDate":"2026-09-03T00:00:00.000Z","dueDate":"2026-09-10","statusCompletedAt":null},
                {"id":"j2","name":"Roof","status":"done","startDate":"2026-08-01","dueDate":"2026-08-09","statusCompletedAt":"2026-08-07T10:00:00.000Z"}]}""",
            ),
        )
        val current = work.currentJobs.single()
        assertEquals("Service job", current.title)
        assertEquals("In Progress · Started Sep 3, 2026 · Due Sep 10, 2026", current.details)
        assertEquals("In progress", current.badge)
        val past = work.pastJobs.single()
        assertEquals("Done · Completed Aug 7, 2026", past.details)
        assertEquals("Completed", past.badge)
        assertTrue(CustomerWork.from(Json.parseToJsonElement("""{"unlinked":true,"jobs":[]}""")).unlinked)
    }

    @Test
    fun `the greeting uses a first name when there is one`() {
        assertEquals("Welcome back, Ada.", AccountText.greeting("Ada"))
        assertEquals(AccountText.INTRO, AccountText.greeting(" "))
        assertEquals(AccountText.INTRO, AccountText.greeting(null))
    }

    @Test
    fun `a plan reads from hasAccess, not status`() {
        val active = PlanSummary.from(plan(""""hasAccess":true,"status":"cancelled","cancelledButActive":false,"expiresAt":"2026-12-01T00:00:00Z""""))!!
        assertEquals(listOf("Gold", "Active", "Cancel plan", "Renews Dec 1, 2026."), listOf(active.name, active.badge, active.action, active.note))
        val pending = PlanSummary.from(plan(""""hasAccess":true,"cancelledButActive":true,"expiresAt":"2026-12-01T00:00:00Z""""))!!
        assertEquals(
            listOf("Cancelled", "Keep my plan", "It won't renew. You keep everything until Dec 1, 2026."),
            listOf(pending.badge, pending.action, pending.note),
        )
        val undated = plan(""""hasAccess":true,"cancelledButActive":false,"expiresAt":null""")
        assertEquals("Renews automatically.", PlanSummary.from(undated)?.note)
        assertEquals("It won't renew. You keep everything.", PlanSummary.from(undated, PlanChange.Cancelled)?.note)
        val lifetime = PlanSummary.from(plan(""""hasAccess":true,"type":"lifetime""""))!!
        assertFalse(lifetime.canChange)
        assertEquals("Yours for good. Nothing renews.", lifetime.note)
        assertNull(PlanSummary.from(plan(""""hasAccess":false,"status":"active"""")))
        assertNull(PlanSummary.from(Json.parseToJsonElement("""{"subscription":null,"offerings":[]}""")))
        assertNull(PlanSummary.from(null))
    }

    @Test
    fun `the plan section shows only when it has something to say`() {
        val onSale = Json.parseToJsonElement("""{"subscription":null,"offerings":[{"id":"p1","name":"Gold"}]}""")
        val nothing = Json.parseToJsonElement("""{"subscription":null,"offerings":[]}""")
        assertTrue(PlanSummary.isShown(onSale))
        assertFalse(PlanSummary.isShown(nothing))
        assertFalse(PlanSummary.isShown(null))
        assertTrue(PlanSummary.isShown(nothing, AccountText.PLAN_FAILED))
        assertTrue(PlanSummary.isShown(plan(""""hasAccess":true""")))
    }

    @Test
    fun `what the customer just did wins over the stored status`() {
        assertEquals("Active", PlanSummary.from(plan(""""hasAccess":true,"cancelledButActive":true"""), PlanChange.Resumed)?.badge)
    }
}
