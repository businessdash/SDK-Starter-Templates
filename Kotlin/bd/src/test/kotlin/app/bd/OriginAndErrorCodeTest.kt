package app.bd

import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.client.request.HttpRequestData
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.headersOf
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNull

/** `origin` on every call, and the platform's error code on a failure. */
class OriginAndErrorCodeTest {
    private class Stub(body: String, status: HttpStatusCode = HttpStatusCode.OK, origin: String?) {
        val requests = mutableListOf<HttpRequestData>()
        val client = BdClient(
            host = "https://www.businessdash.us",
            publishableKey = "pk_test",
            siteId = "",
            engine = MockEngine { request ->
                requests += request
                respond(body, status, headersOf(HttpHeaders.ContentType, "application/json"))
            },
            origin = origin,
        )
    }

    @Test
    fun anOriginIsSentWithTheSession() = runTest {
        val stub = Stub("""{"unlocks":[]}""", origin = "https://zude.app")
        stub.client.api(sessionToken = "tok").customerPortal.getUnlocks()
        val request = stub.requests.last()
        assertEquals("/api/package/v1/customer-portal/unlocks", request.url.encodedPath)
        assertEquals("https://zude.app", request.headers["Origin"])
        assertEquals("tok", request.headers["X-BD-Session-Token"])
        assertEquals("kotlin/1", request.headers["X-BD-Client"])
    }

    @Test
    fun noOriginOrAnEmptyOneSendsNone() = runTest {
        for (origin in listOf(null, "")) {
            val stub = Stub("{}", origin = origin)
            stub.client.api().customerPortal.getUnlocks()
            assertNull(stub.requests.last().headers["Origin"])
        }
    }

    @Test
    fun aFailureKeepsTheCodeAndMessage() = runTest {
        val stub = Stub(
            """{"error":"session_token_invalid","message":"Session token is invalid or expired."}""",
            HttpStatusCode.Unauthorized,
            origin = null,
        )
        val error = assertFailsWith<BdHttpException> { stub.client.api(sessionToken = "old").customerPortal.getLocker() }
        assertEquals(401, error.status)
        assertEquals("session_token_invalid", error.code)
        assertEquals("Session token is invalid or expired.", error.message)
    }

    @Test
    fun aBodyWhoseErrorIsNotAStringStillGivesItsMessage() = runTest {
        val stub = Stub("""{"error":{"x":1},"message":"Nope."}""", HttpStatusCode.BadRequest, origin = null)
        val error = assertFailsWith<BdHttpException> { stub.client.api().customerPortal.getLocker() }
        assertNull(error.code)
        assertEquals("Nope.", error.message)
    }
}
