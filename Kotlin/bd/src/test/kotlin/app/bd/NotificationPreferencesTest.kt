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
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** Records each request and answers with [body]. */
private class PrefsRecorder(body: String) {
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
    val request: HttpRequestData get() = requests.single()
    val sent: JsonElement get() = Json.parseToJsonElement((request.body as TextContent).text)
}

class NotificationPreferencesTest {
    @Test
    fun shippingSettingsAreReadWithTheSession() = runTest {
        val stub = PrefsRecorder("""{"exists":true,"smsEvents":{"order.delivered":true},"phoneVerified":true}""")
        val prefs = stub.client.portal("tok").shippingNotificationPreferences()

        assertEquals("true", prefs.jsonObject["phoneVerified"]?.jsonPrimitive?.content)
        assertEquals(HttpMethod.Get, stub.request.method)
        assertTrue(stub.request.url.encodedPath.endsWith("/notifications/preferences"))
        assertEquals("tok", stub.request.headers["X-BD-Session-Token"])
    }

    @Test
    fun shippingUpdatesArePatchedAndClearSendsNull() = runTest {
        val stub = PrefsRecorder("""{"ok":true}""")
        stub.client.portal("tok").updateShippingNotificationPreferences(
            smsEvents = mapOf("order.shipped" to true),
            phoneNumber = SettingChange.Set("+15558675309"),
            webhookUrl = SettingChange.Clear,
        )

        assertEquals(HttpMethod.Patch, stub.request.method)
        val sent = stub.sent.jsonObject
        assertEquals("true", sent["smsEvents"]?.jsonObject?.get("order.shipped")?.jsonPrimitive?.content)
        assertEquals("+15558675309", sent["phoneNumber"]?.jsonPrimitive?.content)
        assertEquals(JsonNull, sent["webhookUrl"])
        // Left null means "keep what's saved", so it isn't sent at all.
        assertFalse("emailAddress" in sent)
        assertFalse("emailEvents" in sent)
    }

    @Test
    fun portalMatrixAndVerificationUseTheirRoutes() = runTest {
        val stub = PrefsRecorder("""{"ok":true}""")
        val portal = stub.client.portal("tok", organizationId = "org-9")
        portal.updateNotificationPreferences(mapOf("marketing" to mapOf("sms" to false)))
        portal.startPhoneVerification("+15558675309")
        portal.confirmVerification("123456")

        assertEquals(
            listOf(
                "customer-portal/notification-preferences",
                "notifications/preferences/verify",
                "notifications/preferences/verify/confirm",
            ),
            stub.requests.map { it.url.encodedPath.substringAfter("/api/package/v1/") },
        )
        assertTrue(stub.requests.all { it.headers["X-BD-Session-Token"] == "tok" })
        assertEquals("org-9", stub.requests.first().headers["X-BD-Customer-Portal-Org"])
    }
}
