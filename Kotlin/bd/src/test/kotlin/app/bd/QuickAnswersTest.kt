package app.bd

import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.client.request.HttpRequestData
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.content.TextContent
import io.ktor.http.headersOf
import kotlinx.coroutines.test.runTest
import java.io.IOException
import java.time.Instant
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class QuickAnswersTest {
    private class Memory(var text: String? = null, var isFull: Boolean = false) : AnswerStorage {
        override fun read() = text
        override fun write(text: String) {
            if (isFull) throw IOException("No space left on device")
            this.text = text
        }
    }

    /** What BusinessDash answers, by the end of the path. */
    private class Server {
        val requests = mutableListOf<HttpRequestData>()
        var form: () -> Pair<HttpStatusCode, String> = { HttpStatusCode.OK to """{"success":true,"submissionId":"s1"}""" }
        var read: () -> Pair<HttpStatusCode, String> = { HttpStatusCode.OK to """{"marked":1,"unread":0}""" }
        val client = BdClient("https://bd.test", "pk_test", "site", MockEngine { request ->
            requests += request
            val (status, body) = if (request.url.encodedPath.endsWith("/read")) read() else form()
            respond(body, status, headersOf(HttpHeaders.ContentType, "application/json"))
        })
        val answers get() = requests.filter { "/forms/" in it.url.encodedPath }
    }

    private val storage = Memory()
    private val server = Server()
    private var clock = 1_000_000L
    private var box = AnswerBox(storage) { clock }
    private val alert = CustomerAlert("a1", "14 Oak St", `object` = CustomerAlertObject("visit"), recordId = "r1")
    private val comeBack = QuickAnswer("come_back", "Come back", QuickAnswer.Time.Optional)
    private val set = QuickAnswers("visit-answer-form", listOf(comeBack))

    private fun give(owner: String = "u1", from: CustomerAlert = alert) =
        box.give(from, set, comeBack, Instant.parse("2027-01-04T17:00:00Z"), owner)

    private suspend fun send(owner: String = "u1") = box.send(server.client, "token-$owner", owner)

    @Test
    fun waitsFiveSecondsThenSendsWhatWasTapped() = runTest {
        val given = give()
        assertEquals(5_000, send())
        assertEquals(0, server.requests.size)
        clock += 5_000
        assertNull(send())
        val request = server.answers.single()
        assertEquals("/api/package/v1/forms/visit-answer-form", request.url.encodedPath)
        assertEquals(given.id, request.headers["Idempotency-Key"])
        assertEquals("token-u1", request.headers["X-BD-Session-Token"])
        val body = (request.body as TextContent).text
        for (part in listOf(""""answer":"come_back"""", """"record":"r1"""", """"table":"visit"""", """"at":"2027-01-04T17:00:00Z""""))
            assertTrue(part in body, body)
        assertTrue(server.requests.last().url.encodedPath.endsWith("auth/customer/alerts/read"))
        assertEquals(emptyList(), box.waiting("u1"))
    }

    @Test
    fun undoWorksOnlyWhileItWaits() = runTest {
        assertTrue(box.undo(give().id))
        clock += 5_000
        assertNull(send())
        assertEquals(0, server.requests.size)
        val late = give()
        clock += 5_000
        assertFalse(box.undo(late.id))
        assertEquals(listOf(late), box.waiting("u1"))
    }

    @Test
    fun keepsAnAnswerThroughARestartAndNoNetwork() = runTest {
        val given = give()
        clock += 5_000
        server.form = { throw IOException("offline") }
        assertEquals(AnswerBox.RETRY_MS, send())
        box = AnswerBox(storage) { clock }
        server.form = { HttpStatusCode.OK to "not json" }
        assertNull(send())
        assertEquals(listOf(given.id, given.id), server.answers.map { it.headers["Idempotency-Key"] })
        assertEquals(emptyList(), box.waiting("u1"))
    }

    @Test
    fun sendsAnAnswerOnceWhenOnlyMarkingItReadFails() = runTest {
        give()
        clock += 5_000
        server.read = { HttpStatusCode.ServiceUnavailable to "{}" }
        assertEquals(AnswerBox.RETRY_MS, send())
        server.read = { HttpStatusCode.OK to "{}" }
        assertNull(send())
        assertEquals(1, server.answers.size)
    }

    @Test
    fun oneAlertTakesOneAnswer() {
        assertEquals(give(), give())
        assertEquals(1, box.waiting("u1").size)
    }

    @Test
    fun aRefusedAnswerSaysWhyAndLetsTheNextOneThrough() = runTest {
        val refused = give()
        give(from = alert.copy(id = "a2"))
        clock += 5_000
        server.form = {
            if (server.answers.size == 1) HttpStatusCode.NotFound to "{}" else HttpStatusCode.OK to """{"success":true}"""
        }
        assertNull(send())
        assertEquals("The form for this answer isn't live.", box.waiting("u1").single().refusal)
        box.retry(refused.id)
        assertNull(send())
        assertEquals(emptyList(), box.waiting("u1"))
    }

    @Test
    fun neverSendsUnderSomebodyElsesSession() = runTest {
        give(owner = "u1")
        clock += 5_000
        assertNull(send(owner = "u2"))
        assertEquals(0, server.requests.size)
        server.form = { HttpStatusCode.Unauthorized to """{"error":"signed_out"}""" }
        assertEquals(401, assertFailsWith<BdHttpException> { send() }.status)
        assertEquals(1, box.waiting("u1").size)
        box.forget("u1")
        assertEquals(emptyList(), AnswerBox(storage).waiting("u1"))
    }

    @Test
    fun saysNothingIsSavedWhenTheWatchIsFull() {
        storage.isFull = true
        assertFailsWith<IOException> { give() }
        assertEquals(emptyList(), box.waiting("u1"))
    }

    @Test
    fun readsAlertsAndSignsInWithACode() = runTest {
        val seen = mutableListOf<HttpRequestData>()
        val client = BdClient("https://bd.test", "pk_test", "site", MockEngine { request ->
            seen += request
            val path = request.url.encodedPath
            val body = when {
                path.endsWith("start") -> """{"deviceCode":"secret","userCode":"ABCDEFGH","expiresAt":"x","interval":3}"""
                path.endsWith("poll") && seen.size == 2 -> """{"status":"pending"}"""
                path.endsWith("poll") -> """{"status":"approved","session":{"sessionToken":"t","user":{"id":"u1"}}}"""
                else -> """{"alerts":[{"id":"a1","title":"14 Oak St","body":null,"object":{"name":"visit"},"recordId":"r1"}],"unread":1,"next":null}"""
            }
            respond(body, HttpStatusCode.OK, headersOf(HttpHeaders.ContentType, "application/json"))
        })
        val start = client.startDeviceSignIn("Pixel Watch")
        assertEquals("ABCD-EFGH", start.shownCode)
        assertNull(client.pollDeviceSignIn(start.deviceCode))
        val session = client.pollDeviceSignIn(start.deviceCode)
        assertEquals("u1", session?.user?.id)
        val alerts = client.alerts(session!!.sessionToken, unreadOnly = true)
        assertEquals("14 Oak St", alerts.alerts.single().title)
        assertEquals("1", seen.last().url.parameters["unread"])
        assertEquals("t", seen.last().headers["x-bd-session"])
    }
}
