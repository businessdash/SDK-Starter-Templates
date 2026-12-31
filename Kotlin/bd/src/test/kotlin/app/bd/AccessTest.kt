package app.bd

import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.client.request.HttpRequestData
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpMethod
import io.ktor.http.HttpStatusCode
import io.ktor.http.content.TextContent
import io.ktor.http.headersOf
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

private class Beta(vararg answers: Pair<String, HttpStatusCode>) {
    private val left = answers.toMutableList()
    val requests = mutableListOf<HttpRequestData>()
    val client = BdClient(
        host = "https://bd.test",
        publishableKey = "pk_test",
        siteId = "site-1",
        engine = MockEngine { request ->
            requests += request
            val (body, status) = if (left.size > 1) left.removeAt(0) else left[0]
            respond(body, status, headersOf(HttpHeaders.ContentType, "application/json"))
        },
    )
}

private fun answer(standing: String, open: Boolean = true) =
    """{"program":{"key":"my-beta","kind":"beta","name":"My beta","description":null,"isOpen":$open,
        "roles":[{"key":"tester","label":"Tester"}]},"standing":$standing}""" to HttpStatusCode.OK

class AccessTest {
    @Test
    fun readsAProgramSignedOut() = runTest {
        val beta = Beta(answer("null"))
        val result = beta.client.accessProgram("my-beta")
        assertEquals("My beta", result.program.name)
        assertEquals("tester", result.program.roles.single().key)
        assertFalse(result.canApply)
        assertEquals("/api/package/v1/auth/access/my-beta", beta.requests.single().url.encodedPath)
        assertNull(beta.requests.single().headers["x-bd-session"])
    }

    @Test
    fun anExpiredSessionReadsAsSignedOut() = runTest {
        val beta = Beta(
            """{"error":"session_token_invalid","message":"Expired."}""" to HttpStatusCode.Unauthorized,
            answer("null"),
        )
        assertNull(beta.client.accessProgram("my-beta", "old").standing)
        assertEquals(2, beta.requests.size)
    }

    @Test
    fun appliesWithTheCustomersSession() = runTest {
        val beta = Beta(
            answer("""{"status":"approved","role":"tester","appliedAt":null,"links":{"googlePlay":"https://play.google.com/x","googleGroup":"https://groups.google.com/g/x"}}"""),
        )
        val result = beta.client.applyForAccess("my-beta", "tok", role = "tester", note = "Hello")
        assertTrue(result.standing!!.isApproved)
        assertEquals("https://play.google.com/x", result.standing!!.links?.googlePlay)
        assertEquals("https://groups.google.com/g/x", result.standing!!.links?.googleGroup)
        val request = beta.requests.single()
        assertEquals(HttpMethod.Post, request.method)
        assertEquals("tok", request.headers["x-bd-session"])
        val sent = Json.parseToJsonElement((request.body as TextContent).text).jsonObject
        assertEquals("tester", sent["role"]?.jsonPrimitive?.content)
        assertEquals("Hello", sent["note"]?.jsonPrimitive?.content)
        assertEquals("android", sent["source"]?.jsonPrimitive?.content)
        // BD takes a missing field, not a null one.
        assertFalse(sent.values.any { it is JsonNull })
    }

    @Test
    fun aClosedProgramOrAnEarlierRequestCantBeAppliedTo() = runTest {
        val none = """{"status":"none","role":null,"appliedAt":null}"""
        assertTrue(Beta(answer(none)).client.accessProgram("b", "t").canApply)
        assertFalse(Beta(answer(none, open = false)).client.accessProgram("b", "t").canApply)
        assertFalse(Beta(answer("""{"status":"pending"}""")).client.accessProgram("b", "t").canApply)
    }
}
