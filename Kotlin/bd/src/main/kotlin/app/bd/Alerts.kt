package app.bd

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.put

/** The table an alert's row was added to. */
@Serializable
public data class CustomerAlertObject(
    val name: String,
    val label: String = "",
    val universalIdentifier: String? = null,
)

/**
 * Something new for the signed-in customer: a row in a table you chose to
 * tell them about. Set it up on the table, in the dashboard: Alerts > In your
 * app.
 */
@Serializable
public data class CustomerAlert(
    val id: String,
    val title: String,
    val body: String? = null,
    val `object`: CustomerAlertObject,
    /** The new row. Null when the alert counts several. */
    val recordId: String? = null,
    /** Rows added within the hour are one alert. */
    val rows: Int = 1,
    val read: Boolean = false,
    /** When it last changed, as ISO 8601. */
    val updatedAt: String = "",
)

@Serializable
public data class CustomerAlerts(
    val alerts: List<CustomerAlert> = emptyList(),
    val unread: Int = 0,
    /** Pass as `before` for older ones. */
    val next: String? = null,
)

/** The signed-in customer's alerts, newest first. */
public suspend fun BdClient.alerts(
    sessionToken: String,
    unreadOnly: Boolean = false,
    limit: Int? = null,
    before: String? = null,
): CustomerAlerts = get(
    "auth/customer/alerts",
    query = mapOf("unread" to if (unreadOnly) "1" else null, "limit" to limit?.toString(), "before" to before),
    headers = mapOf("x-bd-session" to sessionToken),
)

@Serializable
public data class AlertsRead(val marked: Int = 0, val unread: Int = 0)

/** Marks these alerts read, on every device the customer has. */
public suspend fun BdClient.markAlertsRead(sessionToken: String, ids: List<String>): AlertsRead = post(
    "auth/customer/alerts/read",
    buildJsonObject { put("ids", buildJsonArray { ids.forEach { add(JsonPrimitive(it)) } }) },
    headers = mapOf("x-bd-session" to sessionToken),
)

/** A watch or TV waiting to be let in. Show [shownCode]; keep [deviceCode] to yourself. */
@Serializable
public data class DeviceSignIn(
    val deviceCode: String,
    val userCode: String,
    val expiresAt: String,
    /** Seconds between two [pollDeviceSignIn]s. */
    val interval: Int = 3,
) {
    /** "ABCD-EFGH". */
    public val shownCode: String get() = userCode.chunked(4).joinToString("-")
}

@Serializable
public data class DeviceSession(val sessionToken: String, val user: TenantUser)

@Serializable
public data class DeviceSignInAnswer(val status: String, val session: DeviceSession? = null)

/** Asks to be signed in from a phone that already is. Good for ten minutes. */
public suspend fun BdClient.startDeviceSignIn(deviceName: String): DeviceSignIn =
    post("auth/customer/device/start", buildJsonObject { put("deviceName", deviceName) })

/**
 * The session, once somebody has approved the code; null while they haven't.
 * Throws [BdHttpException] with the code `code_expired` or `denied` when they
 * won't.
 */
public suspend fun BdClient.pollDeviceSignIn(deviceCode: String): DeviceSession? =
    post<DeviceSignInAnswer>(
        "auth/customer/device/poll",
        buildJsonObject { put("deviceCode", deviceCode) },
    ).session

/** What is asking to be signed in, to check before saying yes. */
@Serializable
public data class WaitingDevice(val userCode: String, val deviceName: String? = null)

/** On the phone: the device showing [code]. The portal's rules apply, so the client needs an `origin`. */
public suspend fun BdClient.waitingDevice(code: String, sessionToken: String): WaitingDevice =
    get("customer-portal/device-sign-in", mapOf("code" to code), mapOf("X-BD-Session-Token" to sessionToken))

@Serializable
public data class DeviceApproval(val approved: Boolean)

/** On the phone: lets the device in as this customer, or turns it away. */
public suspend fun BdClient.answerWaitingDevice(userCode: String, approve: Boolean, sessionToken: String): DeviceApproval =
    post(
        "customer-portal/device-sign-in/approve",
        buildJsonObject {
            put("userCode", userCode)
            put("approve", approve)
        },
        mapOf("X-BD-Session-Token" to sessionToken),
    )
