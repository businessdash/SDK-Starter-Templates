package app.bdstarter.wear

import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.wear.compose.material3.MaterialTheme
import androidx.wear.compose.material3.Text
import app.bd.AnswerBox
import app.bd.AnswerStorage
import app.bd.BdClient
import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.client.engine.mock.toByteArray
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.headersOf
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.time.ZonedDateTime

const val ALERTS = """{"alerts":[
{"id":"a1","title":"14 Oak St","body":"Second pass","object":{"name":"visit"},"recordId":"r1"},
{"id":"a2","title":"3 new orders","object":{"name":"order"},"rows":3}],"unread":2}"""

/** A BusinessDash that answers from [answers] by the end of the path, 500 for anything else, and keeps what it was sent. */
class FakeBd(vararg answers: Pair<String, String>) {
    val answers = mutableMapOf(*answers)
    val sent = mutableListOf<Pair<String, String>>()
    val client = BdClient("https://bd.test", "pk_test", "site-1", MockEngine { request ->
        val path = request.url.encodedPath
        sent += path to request.body.toByteArray().decodeToString()
        val answer = this@FakeBd.answers.entries.firstOrNull { path.endsWith(it.key) }?.value
        val status = when {
            answer == null -> HttpStatusCode.InternalServerError
            answer.startsWith("401") -> HttpStatusCode.Unauthorized
            else -> HttpStatusCode.OK
        }
        respond(answer?.removePrefix("401") ?: "{}", status, headersOf(HttpHeaders.ContentType, "application/json"))
    })
}

class FakeSession(override var token: String? = null, override var userId: String? = null) : WearSession {
    override fun save(token: String, userId: String) {
        this.token = token
        this.userId = userId
    }

    override fun clear() {
        token = null
        userId = null
    }
}

private class Memory : AnswerStorage {
    var text: String? = null
    override fun read() = text
    override fun write(text: String) {
        this.text = text
    }
}

fun model(bd: FakeBd?, session: WearSession = FakeSession("t", "u1"), now: () -> Long = System::currentTimeMillis) =
    AlertsModel(bd?.client, session, AnswerBox(Memory(), now), "Pixel Watch")

@RunWith(RobolectricTestRunner::class)
@Config(qualifiers = "w192dp-h192dp-small-notlong-round-watch-xhdpi")
class WearAppTest {
    @get:Rule
    val screen = createComposeRule()

    private fun open(model: AlertsModel, opened: String? = null) {
        runBlocking { model.load() }
        screen.setContent {
            val state by model.state.collectAsState()
            MaterialTheme { WearApp(state, model, client = null, opened = opened, onOpened = {}) }
        }
        screen.waitForIdle()
    }

    private fun waitFor(text: String) =
        screen.waitUntil(5_000) { screen.onAllNodes(hasText(text)).fetchSemanticsNodes().isNotEmpty() }

    @Test
    fun answersInTwoTapsAndCanTakeItBack() {
        val model = model(FakeBd("customer/alerts" to ALERTS))
        open(model)
        screen.onNodeWithText("14 Oak St").performClick()
        waitFor("Not home")
        screen.onNodeWithText("Not home").performClick()
        waitFor("Undo")
        assertEquals("a1", model.state.value.waiting.single().alertId)
        assertEquals(listOf("a2"), model.state.value.alerts?.map { it.id })
        screen.onNodeWithText("Undo").performClick()
        screen.waitForIdle()
        assertEquals(emptyList<Any>(), model.state.value.waiting)
        assertEquals(listOf("a1", "a2"), model.state.value.alerts?.map { it.id })
    }

    @Test
    fun aMeetingNeedsATime() {
        val model = model(FakeBd("customer/alerts" to ALERTS))
        // As from a notification.
        open(model, opened = "a1")
        waitFor("Meeting")
        screen.onNodeWithText("Meeting").performScrollTo().performClick()
        waitFor("In an hour")
        assertEquals(0, screen.onAllNodes(hasText("No set time")).fetchSemanticsNodes().size)
        screen.onNodeWithText("In an hour").performClick()
        screen.waitForIdle()
        val given = model.state.value.waiting.single()
        assertEquals("appointment", given.data["answer"])
        assertNotNull(given.data["at"])
    }

    @Test
    fun saysWhatsMissing() {
        open(model(null))
        screen.onNodeWithText("Not connected yet").assertIsDisplayed()
    }

    @Test
    fun offersToTryAgain() {
        open(model(FakeBd()))
        screen.onNodeWithText("Tap to try again").assertExists()
    }

    @Test
    fun theLoadingScreenLifts() {
        screen.mainClock.autoAdvance = false
        screen.setContent { MaterialTheme { WearLoading(true, client = null) { Text("Alerts") } } }
        screen.mainClock.advanceTimeBy(1_000)
        screen.onNodeWithContentDescription("Loading").assertIsDisplayed()
        screen.mainClock.advanceTimeBy(5_000)
        screen.onNodeWithText("Alerts").assertIsDisplayed()
    }
}

@RunWith(RobolectricTestRunner::class)
class AlertsModelTest {
    private val visits = ANSWERS.getValue("visit")

    @Test
    fun connectsWithACodeThePhoneApproved() = runBlocking {
        val session = FakeSession()
        val bd = FakeBd(
            "device/start" to """{"deviceCode":"secret","userCode":"ABCDEFGH","expiresAt":"x","interval":1}""",
            "device/poll" to """{"status":"approved","session":{"sessionToken":"t2","user":{"id":"u2"}}}""",
        )
        val model = model(bd, session)
        model.connect()
        assertTrue(model.state.value.isSignedIn)
        assertEquals("t2" to "u2", session.token to session.userId)
        assertTrue("Pixel Watch" in bd.sent.first().second)
    }

    @Test
    fun sendsTheAnswerAndMarksTheAlertRead() = runBlocking {
        var clock = 1_000L
        val bd = FakeBd(
            "customer/alerts" to ALERTS,
            "forms/$ANSWER_FORM" to """{"success":true}""",
            "alerts/read" to """{"marked":1,"unread":1}""",
        )
        val model = model(bd) { clock }
        val alert = model.load()!!.first()
        model.answer(alert, visits, visits.answers.first())
        clock += AnswerBox.UNDO_MS
        assertTrue(model.send(keepTrying = false))
        val (path, body) = bd.sent[1]
        assertTrue(path, path.endsWith("forms/$ANSWER_FORM"))
        for (part in listOf("not_home", "r1", "visit")) assertTrue(body, part in body)
        assertTrue("a1" in bd.sent.last().second)
        assertEquals(emptyList<Any>(), model.state.value.waiting)
    }

    @Test
    fun anEndedSignInKeepsTheAnswersForTheSamePerson() = runBlocking {
        var clock = 1_000L
        val session = FakeSession("t", "u1")
        val bd = FakeBd("customer/alerts" to ALERTS, "forms/$ANSWER_FORM" to """401{"error":"signed_out"}""")
        val model = model(bd, session) { clock }
        model.answer(model.load()!!.first(), visits, visits.answers.first())
        clock += AnswerBox.UNDO_MS
        model.send(keepTrying = false)
        assertFalse(model.state.value.isSignedIn)
        assertNull(model.state.value.alerts)
        bd.answers["forms/$ANSWER_FORM"] = """{"success":true}"""
        bd.answers["alerts/read"] = "{}"
        session.save("t3", "u2")
        model.send(keepTrying = false)
        assertEquals(1, bd.sent.count { "/forms/" in it.first })
        session.save("t4", "u1")
        model.send(keepTrying = false)
        assertEquals(2, bd.sent.count { "/forms/" in it.first })
    }

    @Test
    fun aNotificationOffersOnlyWhatNeedsNoTime() = runBlocking {
        val (visit, several) = model(FakeBd("customer/alerts" to ALERTS)).load()!!
        assertEquals(listOf("Not home", "Interested", "Come back"), Notices.buttons(visit).map { it.label })
        assertEquals(emptyList<Any>(), Notices.buttons(several))
    }

    @Test
    fun offersTimesStillToCome() {
        for (now in listOf("2027-01-04T09:15:00Z", "2027-01-08T21:40:00Z", "2027-01-09T23:59:00Z").map(ZonedDateTime::parse)) {
            val times = timeChoices(now).map { it.second }
            assertTrue(times.all { it.isAfter(now.toInstant()) })
            assertEquals(times.size, times.toSet().size)
        }
    }
}
