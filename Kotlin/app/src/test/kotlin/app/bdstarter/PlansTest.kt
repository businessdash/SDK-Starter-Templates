package app.bdstarter

import android.content.Intent
import androidx.compose.material3.MaterialTheme
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.activity.ComponentActivity
import androidx.lifecycle.Lifecycle
import app.bd.BdClient
import app.bd.PlanCheckout
import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.content.TextContent
import io.ktor.http.headersOf
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList

/** The Plans and Members screens, and what opens them, against a BD that answers by path. */
@RunWith(RobolectricTestRunner::class)
@Config(qualifiers = "w411dp-h3000dp")
class PlansTest {
    @get:Rule val compose = createAndroidComposeRule<ComponentActivity>()

    private val answers = ConcurrentHashMap(
        mapOf(
            PLANS to (200 to """{"items":[{"id":"p1","name":"Gold","isFeatured":true,"trialDays":7,
                "features":[{"text":"Everything","comingSoon":false},{"text":"Phone help","comingSoon":true}],
                "prices":[{"id":"m","label":"Monthly","kind":"recurring","interval":"month","intervalCount":1,"amountCents":2500,"currency":"USD","isDefault":true,"promotion":{"description":"Half off for 3 months"}},
                          {"id":"y","label":"Annual","kind":"recurring","interval":"year","intervalCount":1,"amountCents":25000,"currency":"USD","isDefault":false},
                          {"id":"l","label":"Lifetime","kind":"one_time","interval":null,"intervalCount":1,"amountCents":90000,"currency":"USD","isDefault":false}]}]}"""),
            HELD to (200 to NO_PLAN),
            CHECKOUT to (200 to """{"sessionId":"cs","stripeUrl":"https://checkout.stripe.com/x"}"""),
            PAYWALL to (200 to """{"allowed":false,"reason":"upgrade"}"""),
        ),
    )
    private val checkouts = CopyOnWriteArrayList<Pair<String?, String>>()
    private val client = BdClient(
        host = "https://bd.test",
        publishableKey = "pk_test",
        siteId = "site-1",
        engine = MockEngine { request ->
            val path = request.url.encodedPath.removePrefix("/api/package/v1/")
            if (path == CHECKOUT) checkouts += request.headers["X-BD-Session-Token"] to (request.body as TextContent).text
            val (status, answer) = answers[path] ?: (404 to "{}")
            respond(answer, HttpStatusCode.fromValue(status), headersOf(HttpHeaders.ContentType, "application/json"))
        },
    )

    private fun start(
        route: Route,
        client: BdClient? = this.client,
        token: String? = "tok-1",
        checkout: PlanCheckout = PlanCheckout.Browser,
    ): AppState {
        val state = AppState(
            client,
            "visitor-1",
            RuntimeEnvironment.getApplication().getSharedPreferences("bd-plans-test", 0),
            returnScheme = "app.bdstarter",
            planCheckout = checkout,
        )
        state.sessionToken = token
        state.open(route)
        compose.setContent { MaterialTheme { StarterApp(state) { } } }
        return state
    }

    private fun waitFor(text: String) =
        compose.waitUntil(5_000) { compose.onAllNodesWithText(text).fetchSemanticsNodes().isNotEmpty() }

    private fun tap(text: String) {
        waitFor(text)
        compose.onNodeWithText(text).performClick()
    }

    private fun backInTheApp() {
        compose.activityRule.scenario.moveToState(Lifecycle.State.STARTED)
        compose.activityRule.scenario.moveToState(Lifecycle.State.RESUMED)
    }

    @Test
    fun `sample plans stand in without keys, and can't be bought`() {
        start(Route.Plans, client = null, checkout = PlanCheckout.Off)
        waitFor("These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.")
        assertEquals(3, compose.onAllNodesWithText("Sample").fetchSemanticsNodes().size)
        compose.onAllNodesWithText("Sample")[0].assertIsNotEnabled()
        compose.onNodeWithText("$49.00/month").assertExists()
        tap("Yearly")
        waitFor("$490.00/year")
        compose.onNodeWithText("$999.00 once").assertExists()
        compose.onNodeWithText("Compare plans").assertExists()
    }

    @Test
    fun `the comparison says Coming soon, not included`() {
        answers[PLANS] = 200 to """{"items":[
            {"id":"a","name":"Silver","features":[{"text":"Phone help","comingSoon":true}],"prices":[]},
            {"id":"b","name":"Gold","features":[{"text":"Phone help","comingSoon":false}],"prices":[]},
            {"id":"c","name":"Basic","features":[],"prices":[]}]}"""
        start(Route.Plans)
        waitFor("Compare plans")
        compose.onNodeWithContentDescription("Coming soon to Silver").assertExists()
        compose.onNodeWithContentDescription("Included in Silver").assertDoesNotExist()
        compose.onNodeWithContentDescription("Included in Gold").assertExists()
        compose.onNodeWithContentDescription("Not in Basic").assertExists()
    }

    @Test
    fun `an outage shows an error, never made-up prices`() {
        val good = answers.getValue(PLANS)
        answers[PLANS] = 500 to "{}"
        start(Route.Plans)
        waitFor("Couldn't load the plans.")
        compose.onNodeWithText("Pro").assertDoesNotExist()
        answers[PLANS] = good
        tap("Try again")
        waitFor("Gold")
    }

    @Test
    fun `the yearly price is bought as the customer, and the plan shows on coming back`() {
        val app = start(Route.Plans)
        waitFor("Choose Gold")
        for (text in listOf("$25.00/month", "Half off for 3 months", "7-day free trial", "Coming soon", "Lifetime: $900.00 once")) {
            compose.onNodeWithText(text).assertExists()
        }
        tap("Yearly")
        tap("Choose Gold")
        waitFor("I've completed checkout")
        val (token, body) = checkouts.single()
        assertEquals("tok-1", token)
        assertEquals("""{"priceId":"y","successUrl":"app.bdstarter://checkout/plan-success","cancelUrl":"app.bdstarter://checkout/plan-cancel"}""", body)
        val opened = shadowOf(RuntimeEnvironment.getApplication()).nextStartedActivity
        assertEquals(Intent.ACTION_VIEW, opened.action)
        assertEquals("https://checkout.stripe.com/x", opened.dataString)

        tap("I've completed checkout")
        waitFor("We don't see your payment yet. It can take a minute, so please check again shortly.")
        answers[HELD] = 200 to GOLD
        backInTheApp()
        waitFor("Your plan: Gold")
        compose.onNodeWithText("I've completed checkout").assertDoesNotExist()
        assertEquals(1, app.plansBought)
    }

    @Test
    fun `a lifetime price has its own button`() {
        start(Route.Plans)
        tap("Choose Lifetime")
        compose.waitUntil(5_000) { checkouts.isNotEmpty() }
        assertTrue(checkouts.single().second.contains(""""priceId":"l""""))
    }

    @Test
    fun `an expired sign-in says so, and nothing opens`() {
        answers[CHECKOUT] = 401 to """{"error":"auth_required","message":"auth"}"""
        start(Route.Plans)
        tap("Choose Gold")
        waitFor("Your sign-in has expired. Sign in again to choose a plan.")
        assertNull(shadowOf(RuntimeEnvironment.getApplication()).nextStartedActivity)
    }

    @Test
    fun `with checkout off there's no price and nothing to buy`() {
        start(Route.Plans, checkout = PlanCheckout.Off)
        waitFor("Plans can't be bought in this app.")
        compose.onNodeWithText("Everything").assertExists()
        for (part in listOf("$", "Choose", "Monthly", "free trial", "Half off")) {
            assertEquals(part, 0, compose.onAllNodes(hasText(part, substring = true)).fetchSemanticsNodes().size)
        }
    }

    @Test
    fun `signed out, choosing a plan signs in and comes back`() {
        val app = start(Route.Plans, token = null)
        tap("Sign in to choose")
        compose.waitForIdle()
        assertEquals(Tab.Account, app.tab)
        assertTrue(app.stack.isEmpty())
        compose.runOnIdle { app.sessionToken = "tok-1" }
        waitFor("Choose Gold")
        assertTrue(checkouts.isEmpty())
    }

    @Test
    fun `members - signed out signs in, without a plan sees plans, with one gets in`() {
        val app = start(Route.Members, token = null)
        waitFor("Sign in to see this")
        compose.onNodeWithText("This page is only for customers with a plan.").assertDoesNotExist()
        tap("Sign in")
        compose.runOnIdle { app.sessionToken = "tok-1" }
        waitFor("This is part of a paid plan")
        compose.onNodeWithText("This page is only for customers with a plan.").assertDoesNotExist()
        tap("See plans")
        assertEquals(Route.Plans, app.stack.last().route)
        // They pay, and come back to the app: no signing out and in again.
        answers[PAYWALL] = 200 to """{"allowed":true,"reason":"plan"}"""
        backInTheApp()
        compose.runOnIdle { app.back() }
        waitFor("This page is only for customers with a plan.")
        // Signing out closes it again.
        compose.runOnIdle { app.sessionToken = null }
        waitFor("Sign in to see this")
        compose.onNodeWithText("This page is only for customers with a plan.").assertDoesNotExist()
    }

    @Test
    fun `members stays closed when BD can't say, and Try again asks again`() {
        answers[PAYWALL] = 500 to "{}"
        start(Route.Members)
        waitFor("We couldn't check your plan")
        answers[PAYWALL] = 200 to """{"allowed":true,"reason":"plan"}"""
        tap("Try again")
        waitFor("Welcome, member")
    }

    @Test
    fun `Stripe's return link opens the plans once`() {
        val app = start(Route.Plans)
        app.checkoutReturned("app.bdstarter://checkout/plan-success")
        assertEquals(listOf<Route>(Route.Plans), app.stack.map { it.route })
        app.showTab(Tab.Shop)
        app.checkoutReturned("app.bdstarter://checkout/plan-cancel")
        assertEquals(listOf<Route>(Route.Plans), app.stack.map { it.route })
    }

    private companion object {
        const val PLANS = "subscriptions"
        const val HELD = "customer-portal/subscription"
        const val CHECKOUT = "subscriptions/p1/checkout"
        const val PAYWALL = "customer-portal/paywall"
        const val NO_PLAN = """{"subscription":null,"offerings":[]}"""
        const val GOLD = """{"subscription":{"hasAccess":true,"cancelledButActive":false,"expiresAt":null,"plan":{"name":"Gold"}},"offerings":[]}"""
    }
}
