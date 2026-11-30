package app.bd

import io.ktor.http.encodeURLPathPart
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonObjectBuilder
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject

/**
 * The customer portal, and the notification settings that hang off it.
 *
 * ## Every call is scoped to a signed-in customer
 *
 * [sessionToken] identifies the PERSON. Without it these routes are
 * unauthenticated, which does not error so much as return an empty portal —
 * and an empty portal reads like a bug in your own code.
 *
 * ## [organizationId] chooses WHOSE data
 *
 * A customer can buy from several businesses on this platform. The org id says
 * which tenant's records to read; the server still checks the customer belongs
 * to it, so passing one widens nothing.
 *
 * It matters most for notification preferences, which are stored per
 * (org, customer): muting marketing email from one company must not mute it
 * from the others. They are separate relationships, and collapsing them into a
 * single setting would either leak a decision across companies or force the
 * customer to accept the loudest of them.
 *
 * Build one of these per company from [otherOrgs].
 */
public class PortalResource internal constructor(
    private val client: BdClient,
    private val sessionToken: String,
    private val organizationId: String? = null,
) {
    private val headers: Map<String, String>
        get() = buildMap {
            put("X-BD-Session-Token", sessionToken)
            organizationId?.let { put("X-BD-Customer-Portal-Org", it) }
        }

    /** Org branding and which portal features are on. Call before rendering. */
    public suspend fun context(): JsonElement =
        client.get("customer-portal/context", emptyMap(), headers)

    /** The work feed: jobs, quotes, invoices and orders in one bundle. */
    public suspend fun work(): JsonElement =
        client.get("customer-portal/work", emptyMap(), headers)

    public suspend fun profile(): JsonElement =
        client.get("customer-portal/profile", emptyMap(), headers)

    /**
     * The other companies this customer belongs to.
     *
     * Each returned `orgId` builds another [PortalResource] — that is how a
     * dashboard offers per-company notification settings.
     */
    public suspend fun otherOrgs(): JsonElement =
        client.get("customer-portal/other-orgs", emptyMap(), headers)

    public suspend fun orders(limit: Int? = null): JsonElement =
        client.get("customer-portal/orders", mapOf("limit" to limit?.toString()), headers)

    public suspend fun order(id: String): JsonElement =
        client.get("customer-portal/orders/${id.encodeURLPathPart()}", emptyMap(), headers)

    /** `unpaid = true` filters on the computed BALANCE, not the status string. */
    public suspend fun invoices(unpaid: Boolean = false): JsonElement =
        client.get(
            "customer-portal/invoices",
            mapOf("unpaid" to if (unpaid) "1" else null),
            headers,
        )

    public suspend fun quotes(status: String? = null): JsonElement =
        client.get("customer-portal/quotes", mapOf("status" to status), headers)

    public suspend fun contracts(status: String? = null): JsonElement =
        client.get("customer-portal/contracts", mapOf("status" to status), headers)

    public suspend fun shipments(active: Boolean = false): JsonElement =
        client.get(
            "customer-portal/shipments",
            mapOf("active" to if (active) "1" else null),
            headers,
        )

    // ── Notification preferences ──────────────────────────────────────────

    /**
     * This company's preference matrix, plus the category and channel
     * definitions needed to render it.
     */
    public suspend fun notificationPreferences(): JsonElement =
        client.get("customer-portal/notification-preferences", emptyMap(), headers)

    /**
     * Merge a sparse preference update into this company's stored matrix.
     *
     * Send `mapOf("marketing" to mapOf("email" to false))` and only that flips;
     * send the full matrix to overwrite. The response is the MERGED result and
     * that is what you should render — echoing the request back shows the
     * customer a matrix the server never agreed to.
     */
    public suspend fun updateNotificationPreferences(
        preferences: Map<String, Map<String, Boolean>>,
    ): JsonElement = client.post(
        "customer-portal/notification-preferences",
        mapOf("preferences" to preferences),
        headers,
    )

    // ── Order and shipping updates ────────────────────────────────────────

    /**
     * Which order and shipping updates (`order.shipped`,
     * `order.out_for_delivery`, `order.delivered`, `order.exception`,
     * `order.return_label_created`) reach the customer by in-app, email, SMS
     * or webhook, and the address, number and webhook they go to.
     *
     * Read `smsEvents` with `phoneVerified`: texts go out only to a verified
     * number. Always this site's business, whatever [organizationId] the
     * portal was opened with.
     */
    public suspend fun shippingNotificationPreferences(): JsonElement =
        client.get("notifications/preferences", emptyMap(), headers)

    /**
     * A sparse change: pass only what moves. Event maps merge key by key. For
     * the address, number, URL and secret, [SettingChange.Set] replaces and
     * [SettingChange.Clear] removes; `null` leaves it as saved. A new phone
     * number needs [startPhoneVerification] before texts go to it.
     */
    public suspend fun updateShippingNotificationPreferences(
        inAppEvents: Map<String, Boolean>? = null,
        emailEvents: Map<String, Boolean>? = null,
        smsEvents: Map<String, Boolean>? = null,
        webhookEvents: Map<String, Boolean>? = null,
        emailAddress: SettingChange? = null,
        phoneNumber: SettingChange? = null,
        webhookUrl: SettingChange? = null,
        webhookSigningSecret: SettingChange? = null,
    ): JsonElement = client.patch(
        "notifications/preferences",
        // A JsonObject, not a Map: the body mixes event maps, strings and
        // explicit nulls, and only JSON keeps the null that clears a field.
        buildJsonObject {
            events("inAppEvents", inAppEvents)
            events("emailEvents", emailEvents)
            events("smsEvents", smsEvents)
            events("webhookEvents", webhookEvents)
            change("emailAddress", emailAddress)
            change("phoneNumber", phoneNumber)
            change("webhookUrl", webhookUrl)
            change("webhookSigningSecret", webhookSigningSecret)
        },
        headers,
    )

    private fun JsonObjectBuilder.events(key: String, events: Map<String, Boolean>?) {
        if (events != null) put(key, JsonObject(events.mapValues { (_, on) -> JsonPrimitive(on) }))
    }

    private fun JsonObjectBuilder.change(key: String, change: SettingChange?) {
        when (change) {
            null -> Unit
            is SettingChange.Set -> put(key, JsonPrimitive(change.value))
            SettingChange.Clear -> put(key, JsonNull)
        }
    }

    /**
     * Send a verification link (`kind = "email"`, 15-minute TTL) or a 6-digit
     * OTP (`kind = "phone"`, 5 minutes) to [destination].
     *
     * A destination stays **inert until verified**. That is the point of the
     * flow, not an inconvenience in it: without it anyone holding a session
     * could point a company's notifications at an address they do not control.
     */
    public suspend fun startVerification(kind: String, destination: String): JsonElement =
        client.post(
            "notifications/preferences/verify",
            mapOf("kind" to kind, "destination" to destination),
            headers,
        )

    public suspend fun startEmailVerification(destination: String): JsonElement =
        startVerification("email", destination)

    public suspend fun startPhoneVerification(destination: String): JsonElement =
        startVerification("phone", destination)

    // ── Invitations ───────────────────────────────────────────────────────

    /**
     * Hand a customer-portal invite link out again.
     * 
     * ROTATES the token — the previous link stops working. That is the point rather
     * than a side effect: if the reason for resending was "it went to the wrong
     * address", rotating IS the fix, and reusing the token would leave the wrong
     * recipient holding a working invitation.
     * 
     * Rate limited to one send a minute per invitation, answering 429 with a retry
     * hint — resend mails an address the caller chose, so an unbounded one is a
     * mail-bombing tool. Refuses a revoked invitation (resending would quietly
     * un-revoke it) and a fully-redeemed one.
     */
    public suspend fun resendCustomerInvite(
        inviteId: String,
        expiresInDays: Int? = null,
    ): JsonElement = client.post(
        "customer-invites/${inviteId.encodeURLPathPart()}/resend",
        buildMap { expiresInDays?.let { put("expiresInDays", it) } },
        headers,
    )

    // ── Dispatch ──────────────────────────────────────────────────────────

    /**
     * Dispatch status for a job the customer owns.
     *
     * Read `dispatchStatus` (job-level) for "is anyone on the way" and
     * `assignments[].dispatchStatus` for per-technician detail. They differ on
     * purpose: the job is `completed` only once the LAST assignee finishes,
     * so aggregating client-side tells a customer the work is done while
     * someone is still on site.
     *
     * Nothing about the dispatch cascade is exposed — who was offered the job,
     * who declined, how many were asked. That is staff-internal.
     */
    public suspend fun dispatchStatus(jobId: String): JsonElement =
        client.get(
            "customer-portal/jobs/${jobId.encodeURLPathPart()}/eta",
            emptyMap(),
            headers,
        )

    // ── Subscription ──────────────────────────────────────────────────────

    /**
     * Subscription state plus the org's live offerings.
     *
     * Render entitlement from `hasAccess`, never from `status`: a lifetime
     * purchase has no period to expire, and a cancelled subscription keeps
     * access until the period already paid for ends. `hasAccess` is computed
     * server-side by the same function the content gates use.
     */
    public suspend fun subscription(): JsonElement =
        client.get("customer-portal/subscription", emptyMap(), headers)

    /**
     * Cancel at the end of the paid period.
     *
     * Ends the RENEWAL, not the access — the customer keeps everything until
     * `accessUntil`. Say "active until <that>", because that is what is true.
     */
    public suspend fun cancelSubscription(): JsonElement =
        client.post(
            "customer-portal/subscription/cancel",
            mapOf("resume" to false),
            headers,
        )

    /** Clear a pending cancellation. */
    public suspend fun resumeSubscription(): JsonElement =
        client.post(
            "customer-portal/subscription/cancel",
            mapOf("resume" to true),
            headers,
        )

    /**
     * What the subscription entitles them to.
     *
     * When `entitled` is false these are LOCKED previews, not an empty
     * entitlement — show them beside the offer.
     */
    public suspend fun subscriberContent(limit: Int? = null): JsonElement =
        client.get(
            "customer-portal/subscription/content",
            mapOf("limit" to limit?.toString()),
            headers,
        )

    /**
     * Consume the token from the email link or the SMS code.
     *
     * Takes only the token: the server already knows which destination it was
     * issued for, and accepting a caller-supplied one would let a token minted
     * for one address verify another.
     */
    public suspend fun confirmVerification(token: String): JsonElement =
        client.post(
            "notifications/preferences/verify/confirm",
            mapOf("token" to token),
            headers,
        )

    /**
     * Write a review of the business as this customer. It waits for the
     * business to approve it; show [Reviews.SENT]. Check the input with
     * [Reviews.check] first.
     */
    public suspend fun submitReview(review: ReviewInput): JsonElement =
        client.post("customer-portal/reviews", review, headers)
}

/**
 * The portal for one company.
 *
 * Pass [organizationId] from `otherOrgs()` to read or write a different
 * company's data — notification preferences especially, which are stored per
 * company.
 */
public fun BdClient.portal(
    sessionToken: String,
    organizationId: String? = null,
): PortalResource = PortalResource(this, sessionToken, organizationId)

/**
 * For a saved address, number, URL or secret: set a new value, or clear it.
 * Leaving the argument `null` keeps what's saved.
 */
public sealed interface SettingChange {
    public data class Set(val value: String) : SettingChange
    public data object Clear : SettingChange
}
