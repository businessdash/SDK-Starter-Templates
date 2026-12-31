package app.bd

import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.content.TextContent
import io.ktor.http.headersOf
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PlansTest {
    private val gold = SubscriptionPlan(
        id = "p1",
        name = "Gold",
        highlights = listOf("Everything"),
        perUnit = SubscriptionPlanPerUnit("rep", 500, minimum = 3, basis = "added"),
        prices = listOf(
            SubscriptionPlanPrice("m", "Monthly", interval = "month", amountCents = 2500, isDefault = true),
            SubscriptionPlanPrice("q", "Quarterly", interval = "month", intervalCount = 3, amountCents = 7000),
            SubscriptionPlanPrice("l", "Lifetime", kind = "one_time", amountCents = 90000),
        ),
    )

    @Test
    fun `samples stand in only while nothing is published`() {
        val samples = PlanPage.of(emptyList())
        assertTrue(samples.isSample)
        assertEquals(listOf("Starter", "Pro", "Lifetime"), samples.plans.map { it.name })
        assertFalse(PlanPage.of(listOf(gold)).isSample)
    }

    @Test
    fun `the switch picks a plan's price, and leaves a one-time plan alone`() {
        val year = PlanPage.of(emptyList(), PlanPeriod.Year)
        assertTrue(year.switches)
        assertEquals(listOf("$190.00/year", "$490.00/year", "$999.00 once"), year.plans.map { it.price!!.amount + it.price!!.per })
        assertEquals("14-day free trial", year.plans[1].trial)
        assertTrue(year.plans.all { it.otherPrices.isEmpty() })
        assertEquals(PlanComparisonRow("Email support", listOf(true, false, false)), year.comparison[2])
    }

    @Test
    fun `prices the switch can't reach are listed, with the price per person`() {
        // Asked for yearly with no yearly price: there's nothing to switch.
        val page = PlanPage.of(listOf(gold), PlanPeriod.Year)
        assertFalse(page.switches)
        val plan = page.plans.single()
        assertEquals("m", plan.price?.id)
        assertEquals(listOf("$70.00/3 months", "$900.00 once"), plan.otherPrices.map { it.amount + it.per })
        assertEquals("plus $5.00 per rep, at least 3", plan.perPerson)
        assertEquals(listOf("Everything"), plan.features.map { it.text })
        assertNull(plan.trial)
    }

    @Test
    fun `web checkout is off unless the setting says browser`() {
        assertEquals(PlanCheckout.Browser, PlanCheckout.parse(" Browser "))
        for (setting in listOf(null, "", "off", "true", "brwser")) assertEquals(PlanCheckout.Off, PlanCheckout.parse(setting))
    }

    @Test
    fun `an answer that isn't a list of plans is a failure, not samples`() = runTest {
        val client = BdClient("https://bd.test", "pk_test", "s1", MockEngine {
            respond("{}", HttpStatusCode.OK, headersOf(HttpHeaders.ContentType, "application/json"))
        })
        assertFailsWith<BdDecodingException> { client.subscriptionPlans() }
    }

    @Test
    fun `plans are read with their prices, and checkout carries the session and the price`() = runTest {
        val client = BdClient("https://bd.test", "pk_test", "s1", MockEngine { request ->
            val answer = when (val path = request.url.encodedPath.removePrefix("/api/package/v1/")) {
                "subscriptions" -> {
                    assertEquals("prices", request.url.parameters["include"])
                    """{"items":[{"id":"p1","name":"Gold","description":null,"trialDays":null,
                        "prices":[{"id":"m","label":"Monthly","kind":"recurring","interval":"month","intervalCount":1,"amountCents":2500,"currency":"USD","isDefault":true,"bonuses":[],"promotion":null}]}]}"""
                }
                "subscriptions/p1/checkout" -> {
                    assertEquals("tok", request.headers["X-BD-Session-Token"])
                    assertEquals("""{"priceId":"m","successUrl":"app://ok","cancelUrl":"app://no"}""", (request.body as TextContent).text)
                    """{"sessionId":"cs","stripeUrl":"https://checkout.stripe.com/x"}"""
                }
                else -> error(path)
            }
            respond(answer, HttpStatusCode.OK, headersOf(HttpHeaders.ContentType, "application/json"))
        })
        assertEquals("$25.00", PlanPage.of(client.subscriptionPlans()).plans.single().price?.amount)
        assertEquals("https://checkout.stripe.com/x", client.startPlanCheckout("p1", "m", "app://ok", "app://no", "tok").stripeUrl)
    }
}
