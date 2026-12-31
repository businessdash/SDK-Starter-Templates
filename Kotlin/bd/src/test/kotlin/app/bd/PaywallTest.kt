package app.bd

import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.headersOf
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

private fun blocked(reason: PaywallBlock) = PaywallAccess.Blocked(reason)

@OptIn(ExperimentalCoroutinesApi::class)
class PaywallTest {
    private var status = 200
    private var body = """{"allowed":true,"reason":"plan"}"""
    private val asked = mutableListOf<String?>()
    private val client = BdClient("https://bd.test", "pk_test", "s1", MockEngine { request ->
        assertEquals("/api/package/v1/customer-portal/paywall", request.url.encodedPath)
        assertEquals("tok", request.headers["X-BD-Session-Token"])
        asked += request.url.parameters["name"]
        respond(body, HttpStatusCode.fromValue(status), headersOf(HttpHeaders.ContentType, "application/json"))
    })

    @Test
    fun `only a true from BD opens it`() = runTest {
        assertEquals(PaywallAccess.Allowed, client.paywall("pro", "tok"))
        assertEquals(PaywallAccess.Allowed, client.paywall(null, "tok"))
        assertEquals(listOf("pro", null), asked)
        body = """{"allowed":false,"reason":"upgrade"}"""
        assertEquals(blocked(PaywallBlock.Upgrade), client.paywall("pro", "tok"))
        for (odd in listOf("""{"allowed":"true"}""", """{"allowed":1}""", "{}", "[]", "<html>", """{"available":false}""")) {
            body = odd
            assertEquals(blocked(PaywallBlock.Unavailable), client.paywall("pro", "tok"), odd)
        }
    }

    @Test
    fun `signed out asks nothing, an old session signs in again, and a failure stays closed`() = runTest {
        assertEquals(blocked(PaywallBlock.SignIn), client.paywall("pro", null))
        assertEquals(blocked(PaywallBlock.SignIn), client.paywall("pro", " "))
        assertEquals(emptyList(), asked)
        status = 401
        assertEquals(blocked(PaywallBlock.SignIn), client.paywall("pro", "tok"))
        status = 500
        assertEquals(blocked(PaywallBlock.Unavailable), client.paywall("pro", "tok"))
    }

    private var clock = 0L
    private var loads = 0
    private var answer: PaywallAccess = PaywallAccess.Allowed

    private fun TestScope.store() = PaywallStore(backgroundScope, now = { clock }) {
        loads++
        answer
    }

    @Test
    fun `a yes is kept five minutes, and a no never`() = runTest {
        val store = store()
        answer = blocked(PaywallBlock.Upgrade)
        store.check("pro")
        answer = PaywallAccess.Allowed
        assertEquals(PaywallAccess.Allowed, store.check("pro"))
        assertEquals(2, loads)
        clock = PaywallStore.KEEP_MS - 1
        store.check("pro")
        store.recheck()
        runCurrent()
        assertEquals(2, loads)
        clock = PaywallStore.KEEP_MS
        answer = blocked(PaywallBlock.Upgrade)
        assertEquals(blocked(PaywallBlock.Upgrade), store.check("pro"))
    }

    @Test
    fun `coming back to the app asks again about a no`() = runTest {
        val store = store()
        answer = blocked(PaywallBlock.Upgrade)
        store.check(null)
        answer = PaywallAccess.Allowed
        store.recheck()
        runCurrent()
        assertEquals(PaywallAccess.Allowed, store.answers.value[null])
    }

    @Test
    fun `a call that throws stays closed, but doesn't take away what's on screen`() = runTest {
        var fails = true
        val store = PaywallStore(backgroundScope, now = { clock }) { if (fails) error("offline") else PaywallAccess.Allowed }
        assertEquals(blocked(PaywallBlock.Unavailable), store.check("pro"))
        fails = false
        assertEquals(PaywallAccess.Allowed, store.check("pro"))
        fails = true
        clock = PaywallStore.KEEP_MS
        assertEquals(PaywallAccess.Allowed, store.check("pro"))
    }

    @Test
    fun `two asks at once share one call, and an answer after sign-out is dropped`() = runTest {
        val reply = CompletableDeferred<PaywallAccess>()
        val store = PaywallStore(backgroundScope) {
            loads++
            reply.await()
        }
        val first = async { store.check("pro") }
        val second = async { store.check("pro") }
        runCurrent()
        assertEquals(1, loads)
        store.clear()
        reply.complete(PaywallAccess.Allowed)
        assertEquals(blocked(PaywallBlock.Unavailable), first.await())
        assertEquals(blocked(PaywallBlock.Unavailable), second.await())
        assertNull(store.answers.value["pro"])
    }
}
