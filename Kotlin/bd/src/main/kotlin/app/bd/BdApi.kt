package app.bd

import io.ktor.http.HttpMethod
import io.ktor.http.encodeURLPathPart
import kotlinx.serialization.json.JsonElement

/**
 * Every call the JS SDK makes, as [JsonElement].
 *
 * ```kotlin
 * val api = client.api(sessionToken = session.token)
 * val invoices = api.customerPortal.listInvoices(query = mapOf("unpaid" to "true"))
 * val job = api.customerPortal.getJob(jobId)
 * ```
 *
 * The methods are generated from the JS SDK (`Endpoints.generated.kt`) and keep
 * its names: `api.customerPortal.listInvoices` here is
 * `client.customerPortal.listInvoices` there, so its docs apply. Only the calls
 * a publishable key may make are included, because that is the only key an app
 * can hold.
 *
 * Prefer a typed resource (`client.portal(...)`, `client.storefront`, …) where
 * one exists. This is the layer that guarantees nothing is missing.
 *
 * Pass the tokens the calls need and each call sends the right header:
 * [sessionToken] for anything about a signed-in customer, [cartVisitor] for an
 * anonymous shopper's cart, [portalOrganizationId] to pick one company's
 * portal, [visitorKey] for the consent banner, [donorToken] (the
 * `bd_donor_token` in a donor's emailed link) for their monthly gifts.
 */
public class BdApi(
    public val client: BdClient,
    public val sessionToken: String? = null,
    public val cartVisitor: String? = null,
    public val portalOrganizationId: String? = null,
    public val visitorKey: String? = null,
    public val donorToken: String? = null,
) {
    /** The site id, escaped for a path. Not `site`: that is a JS SDK group. */
    internal val siteSegment: String get() = segment(client.siteId)

    internal fun segment(value: String): String = value.encodeURLPathPart()

    internal suspend fun send(
        method: HttpMethod,
        path: String,
        query: Map<String, String?> = emptyMap(),
        body: JsonElement? = null,
        headers: List<BdApiHeader> = emptyList(),
    ): JsonElement {
        val out = buildMap {
            for (kind in headers) {
                val (name, value) = when (kind) {
                    BdApiHeader.Session -> "X-BD-Session-Token" to sessionToken
                    BdApiHeader.CartVisitor -> "X-BD-Cart-Visitor" to cartVisitor
                    BdApiHeader.PortalOrg -> "X-BD-Customer-Portal-Org" to portalOrganizationId
                    BdApiHeader.VisitorKey -> "x-bd-visitor" to visitorKey
                    BdApiHeader.AuthSession -> "x-bd-session" to sessionToken
                    BdApiHeader.DonorToken -> "x-bd-donor-token" to donorToken
                }
                if (value != null) put(name, value)
            }
        }
        return client.send(method, path, query, body, out)
    }
}

/** The customer headers a call sends, as the JS SDK names them. */
internal enum class BdApiHeader { Session, CartVisitor, PortalOrg, VisitorKey, AuthSession, DonorToken }

/** Every call the JS SDK makes. See [BdApi]. */
public fun BdClient.api(
    sessionToken: String? = null,
    cartVisitor: String? = null,
    portalOrganizationId: String? = null,
    visitorKey: String? = null,
    donorToken: String? = null,
): BdApi = BdApi(this, sessionToken, cartVisitor, portalOrganizationId, visitorKey, donorToken)
