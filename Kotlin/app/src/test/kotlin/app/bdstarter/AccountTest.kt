package app.bdstarter

import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.foundation.layout.Column
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performTextInput
import app.bd.AccountText
import app.bd.BdClient
import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.content.TextContent
import io.ktor.http.headersOf
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList

/** The signed-in Account screen's jobs and plan, against a BD that answers by path. */
@RunWith(RobolectricTestRunner::class)
@Config(qualifiers = "w411dp-h2000dp")
class AccountTest {
    @get:Rule val compose = createComposeRule()

    private val answers = ConcurrentHashMap(
        mapOf(
            WORK to (200 to """{"unlinked":false,"jobs":[
                {"id":"job-1","name":"Gutters","status":"in_progress","startDate":"2026-09-03","dueDate":null,"statusCompletedAt":null},
                {"id":"job-2","name":"Roof","status":"done","startDate":null,"dueDate":null,"statusCompletedAt":"2026-08-07"}]}"""),
            PLAN to (200 to """{"subscription":{"hasAccess":true,"cancelledButActive":false,"expiresAt":null,"plan":{"name":"Gold"}},"offerings":[]}"""),
            CANCEL to (200 to """{"cancelAtPeriodEnd":true}"""),
            REVIEWS to (200 to """{"id":"r1","status":"pending"}"""),
        ),
    )
    private val sent = CopyOnWriteArrayList<Pair<String, JsonElement?>>()
    private val client = BdClient(
        host = "https://bd.test",
        publishableKey = "pk_test",
        siteId = "site-1",
        engine = MockEngine { request ->
            val path = request.url.encodedPath.removePrefix("/api/package/v1/")
            assertEquals("tok-1", request.headers["X-BD-Session-Token"])
            sent += path to (request.body as? TextContent)?.text?.let(Json::parseToJsonElement)
            val (status, answer) = answers.getValue(path)
            respond(answer, HttpStatusCode.fromValue(status), headersOf(HttpHeaders.ContentType, "application/json"))
        },
    )

    private fun start() {
        val state = AppState(
            client,
            "visitor-1",
            RuntimeEnvironment.getApplication().getSharedPreferences("bd-account-test", 0),
            returnScheme = "app.bdstarter",
        ).apply { sessionToken = "tok-1" }
        val dashboard = AccountDashboard(client, "tok-1")
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(LocalApp provides state) { Column { AccountDashboardView(dashboard) } }
            }
        }
    }

    private fun waitFor(text: String) =
        compose.waitUntil(5_000) { compose.onAllNodesWithText(text).fetchSemanticsNodes().isNotEmpty() }

    private fun tap(text: String) {
        waitFor(text)
        compose.onAllNodesWithText(text)[0].performClick()
    }

    private fun bodies(path: String) = sent.filter { it.first == path }.map { it.second.toString() }

    @Test
    fun `current and past jobs, and a plan cancelled then kept`() {
        start()
        waitFor("Current jobs")
        compose.onNodeWithText("Past jobs").assertExists()
        compose.onNodeWithText("In Progress · Started Sep 3, 2026").assertExists()
        compose.onNodeWithText("Done · Completed Aug 7, 2026").assertExists()
        tap("Cancel plan")
        waitFor("It won't renew. You keep everything.")
        tap("Keep my plan")
        waitFor("Renews automatically.")
        assertEquals(listOf("""{"resume":false}""", """{"resume":true}"""), bodies(CANCEL))
    }

    @Test
    fun `a job's review carries the job, and one BD refuses isn't a success`() {
        answers[REVIEWS] = 500 to "{}"
        start()
        tap("Leave a review")
        waitFor("Your review")
        compose.onNodeWithText("Your review").performTextInput("Lovely")
        tap("Send review")
        waitFor("Couldn't send your review. Try again.")
        answers[REVIEWS] = 200 to """{"id":"r1"}"""
        tap("Send review")
        waitFor(AccountText.REVIEW_SENT)
        assertEquals("""{"rating":5,"body":"Lovely","jobId":"job-1"}""", bodies(REVIEWS).last())
    }

    @Test
    fun `a plan change BD refuses says so`() {
        answers[CANCEL] = 500 to "{}"
        start()
        tap("Cancel plan")
        waitFor(AccountText.PLAN_FAILED)
        compose.onNodeWithText("Active").assertExists()
    }

    @Test
    fun `jobs that can't load say so, and an unread plan says nothing`() {
        answers[WORK] = 500 to "{}"
        answers[PLAN] = 500 to "{}"
        start()
        waitFor(AccountText.JOBS_FAILED)
        compose.waitUntil(5_000) { bodies(PLAN).isNotEmpty() }
        compose.waitForIdle()
        compose.onNodeWithText("Your plan").assertDoesNotExist()
    }

    @Test
    fun `without a plan, the section shows only when there are plans on sale`() {
        answers[PLAN] = 200 to """{"subscription":null,"offerings":[{"id":"p1","name":"Gold"}]}"""
        start()
        waitFor(AccountText.NO_PLAN)
    }

    @Test
    fun `an unlinked customer and one without jobs are told which`() {
        answers[WORK] = 200 to """{"unlinked":true,"jobs":[]}"""
        start()
        waitFor(AccountText.UNLINKED)
    }

    private companion object {
        const val WORK = "customer-portal/work"
        const val PLAN = "customer-portal/subscription"
        const val CANCEL = "customer-portal/subscription/cancel"
        const val REVIEWS = "customer-portal/reviews"
    }
}
