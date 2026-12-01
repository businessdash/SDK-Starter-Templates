package app.bd

import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.client.request.HttpRequestData
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpMethod
import io.ktor.http.content.TextContent
import io.ktor.http.headersOf
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertIs
import kotlin.test.assertNull

/** Records each request and answers with [body]. */
private class ApiRecorder(body: String = """{"ok":true}""") {
    val requests = mutableListOf<HttpRequestData>()
    val client = BdClient(
        host = "https://www.businessdash.us",
        publishableKey = "pk_test",
        siteId = "site-123",
        engine = MockEngine { request ->
            requests += request
            respond(body, headers = headersOf(HttpHeaders.ContentType, "application/json"))
        },
    )
    val request: HttpRequestData get() = requests.last()
    val sent: JsonObject get() = Json.parseToJsonElement((request.body as TextContent).text).jsonObject
}

/** `client.api(...)`: every call the JS SDK makes that a publishable key may. */
class BdApiTest {
    @Test
    fun siteRoutesFillInTheSiteAndTakeAQuery() = runTest {
        val stub = ApiRecorder()
        stub.client.api().scheduling.getAvailableSlots("intro", query = mapOf("from" to "a", "to" to "b"))

        assertEquals(HttpMethod.Get, stub.request.method)
        assertEquals("/api/package/v1/sites/site-123/scheduling/event-types/intro/slots", stub.request.url.encodedPath)
        assertEquals("a", stub.request.url.parameters["from"])
        assertEquals("b", stub.request.url.parameters["to"])
    }

    @Test
    fun portalCallsSendTheSessionAndTheCompany() = runTest {
        val stub = ApiRecorder()
        stub.client.api(sessionToken = "tok", portalOrganizationId = "org-9").customerPortal.getJob("job-1")

        assertEquals("/api/package/v1/customer-portal/jobs/job-1", stub.request.url.encodedPath)
        assertEquals("tok", stub.request.headers["X-BD-Session-Token"])
        assertEquals("org-9", stub.request.headers["X-BD-Customer-Portal-Org"])
    }

    @Test
    fun cartCallsSendTheVisitorAndTheBody() = runTest {
        val stub = ApiRecorder()
        stub.client.api(cartVisitor = "v1").cart.addItem(JsonObject(mapOf("variantId" to JsonPrimitive("x"))))

        assertEquals(HttpMethod.Post, stub.request.method)
        assertEquals("v1", stub.request.headers["X-BD-Cart-Visitor"])
        // No session given, so none is sent.
        assertNull(stub.request.headers["X-BD-Session-Token"])
        assertEquals("x", stub.sent["variantId"]?.jsonPrimitive?.content)
    }

    @Test
    fun deleteCanCarryABody() = runTest {
        val stub = ApiRecorder()
        stub.client.api(sessionToken = "tok").customerPortal.unsubscribePush(JsonObject(mapOf("deviceToken" to JsonPrimitive("d"))))

        assertEquals(HttpMethod.Delete, stub.request.method)
        assertEquals("d", stub.sent["deviceToken"]?.jsonPrimitive?.content)
    }

    @Test
    fun consentAndSignInUseTheirOwnHeaders() = runTest {
        val stub = ApiRecorder()
        stub.client.api(visitorKey = "vk").consent.get()
        assertEquals("vk", stub.request.headers["x-bd-visitor"])

        stub.client.api(sessionToken = "tok").customerAuth.deleteAccount()
        assertEquals("tok", stub.request.headers["x-bd-session"])
    }

    @Test
    fun aListComesBackAsAList() = runTest {
        val stub = ApiRecorder("""[{"orgId":"o1"},{"orgId":"o2"}]""")
        val orgs = stub.client.api(sessionToken = "tok").customerPortal.myOtherCustomerOrgs()
        assertIs<JsonArray>(orgs)
        assertEquals(2, orgs.size)
    }

    @Test
    fun theAccessGateStillThrows() = runTest {
        val stub = ApiRecorder("""{"available":false,"reason":"plan_required","message":"Upgrade"}""")
        assertFailsWith<BdAccessRejectedException> { stub.client.api().storefront.listProducts() }
    }
}
