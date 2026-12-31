package app.bd

import io.ktor.client.HttpClient
import io.ktor.client.engine.HttpClientEngine
import io.ktor.client.engine.okhttp.OkHttp
import io.ktor.client.plugins.contentnegotiation.ContentNegotiation
import io.ktor.client.request.header
import io.ktor.client.request.parameter
import io.ktor.client.request.request
import io.ktor.client.request.setBody
import io.ktor.client.statement.HttpResponse
import io.ktor.client.statement.bodyAsText
import io.ktor.http.ContentType
import io.ktor.http.HttpMethod
import io.ktor.http.contentType
import io.ktor.serialization.kotlinx.json.json
import kotlinx.coroutines.CancellationException
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerialName
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

/**
 * Transport for the BD Package API.
 *
 * ## The token rule
 *
 * A mobile app **holds its credential in the artifact** — `strings` on an APK
 * finds anything you ship. So this takes a **publishable `pk_…` token** and
 * `require`s that it is one. Secret keys start with `bd_`, so the check is "is
 * it a `pk_` token", never "is it some secret prefix".
 *
 * That is barely limiting: the publishable scope set covers the entire
 * customer-facing surface — storefront, cart, checkout, blog, marketing
 * content, chat, forms, **the whole customer portal**, sign-in, and public
 * custom-object reads. Only operator/admin writes need a secret key, and a
 * customer app never makes those. If you need one, put it behind a server you
 * control and point the app at that.
 *
 * ## What it does not leave to callers
 *
 * The **access gate**. A read against a lapsed plan answers HTTP **200** with
 * `available: false` in the BODY — reads use a body-only signal so a cached
 * CDN response can't hard-fail a page. A client that only checks the status
 * code decodes an empty screen and never notices, so [decode] inspects the
 * body first.
 */
public class BdClient(
    host: String,
    publishableKey: String,
    public val siteId: String,
    engine: HttpClientEngine? = null,
    /**
     * One of the business's verified domains, e.g. `https://example.com`,
     * sent as `Origin` on every request. The customer portal answers only
     * requests from a verified domain, and a native app has no page to send
     * one from. Null or empty sends none.
     */
    origin: String? = null,
) {
    init {
        // Empty means the app has no key yet; anything else must be a pk_ token.
        val key = publishableKey.trim()
        require(key.isEmpty() || key.startsWith("pk_")) {
            "BdClient takes a publishable pk_ token only. A mobile app ships its " +
                "credential inside the binary, where `strings` finds it — never put " +
                "a secret key there; route anything that genuinely needs one " +
                "through a server you control."
        }
    }

    // `@PublishedApi internal` rather than `private`: the request helpers
    // below are `inline` (they need `reified T` to decode), and a public
    // inline function cannot touch a private member. Marking them keeps the
    // inlining legal without widening the real public API.
    @PublishedApi internal val baseUrl: String = host.trimEnd('/') + "/api/package/v1"
    @PublishedApi internal val apiKey: String = publishableKey
    @PublishedApi internal val origin: String? = origin?.takeIf { it.isNotEmpty() }

    @PublishedApi internal val json: Json = Json {
        // The platform adds fields between releases; refusing to decode
        // because of one is how an app breaks on somebody else's deploy.
        ignoreUnknownKeys = true
        explicitNulls = false
    }

    @PublishedApi internal val http: HttpClient = HttpClient(engine ?: OkHttp.create()) {
        expectSuccess = false
        install(ContentNegotiation) { json(this@BdClient.json) }
    }

    /** Path prefix for every site-scoped route. */
    public fun sitePath(suffix: String): String = "sites/$siteId/$suffix"

    public suspend inline fun <reified T> get(
        path: String,
        query: Map<String, String?> = emptyMap(),
        headers: Map<String, String> = emptyMap(),
    ): T = send(HttpMethod.Get, path, query, null, headers)

    public suspend inline fun <reified T> post(
        path: String,
        body: Any? = null,
        headers: Map<String, String> = emptyMap(),
    ): T = send(HttpMethod.Post, path, emptyMap(), body, headers)

    public suspend inline fun <reified T> patch(
        path: String,
        body: Any,
        headers: Map<String, String> = emptyMap(),
    ): T = send(HttpMethod.Patch, path, emptyMap(), body, headers)

    public suspend inline fun <reified T> delete(
        path: String,
        headers: Map<String, String> = emptyMap(),
    ): T = send(HttpMethod.Delete, path, emptyMap(), null, headers)

    @PublishedApi
    internal suspend inline fun <reified T> send(
        method: HttpMethod,
        path: String,
        query: Map<String, String?>,
        body: Any?,
        headers: Map<String, String>,
    ): T {
        val response = try {
            http.request("$baseUrl/$path") {
                this.method = method
                header("Authorization", "Bearer $apiKey")
                header("Accept", "application/json")
                // Says what this is, so Business Dash can tell the app from an old
                // JavaScript SDK when it checks for security updates.
                header("X-BD-Client", "kotlin/1")
                origin?.let { header("Origin", it) }
                headers.forEach { (name, value) -> header(name, value) }

                // Nulls are dropped rather than sent as empty — the platform
                // treats an absent `search` differently from an empty one.
                query.forEach { (key, value) -> if (value != null) parameter(key, value) }

                if (body != null) {
                    contentType(ContentType.Application.Json)
                    // A JsonElement goes through its own serializer. Typed as
                    // Any, Ktor guesses at runtime, reads a JsonObject as a
                    // Map, and fails on its JsonPrimitive values.
                    if (body is JsonElement) setBody<JsonElement>(body) else setBody(body)
                }
            }
        } catch (error: CancellationException) {
            // A screen that moved on: cancellation, not a network failure.
            throw error
        } catch (error: Throwable) {
            throw BdTransportException(error)
        }

        return decode(response, path)
    }

    @PublishedApi
    internal suspend inline fun <reified T> decode(response: HttpResponse, path: String): T {
        val text = response.bodyAsText()

        // Checked BEFORE the status code, deliberately.
        runCatching { json.decodeFromString<AccessGateBody>(text) }
            .getOrNull()
            ?.takeIf { !it.available }
            ?.let { gate ->
                throw BdAccessRejectedException(
                    reason = AccessRejectionReason.parse(gate.reason),
                    upgradeUrl = gate.upgradeUrl,
                    message = gate.message,
                )
            }

        if (response.status.value >= 300) {
            // Each field on its own: a body whose `error` isn't a string still
            // gives its message. (No local function: this one is inline.)
            val problem = runCatching { json.parseToJsonElement(text) as? JsonObject }.getOrNull()
            val message = (problem?.get("message") as? JsonPrimitive)?.takeIf { it.isString }?.content
            val code = (problem?.get("error") as? JsonPrimitive)?.takeIf { it.isString }?.content
            throw BdHttpException(response.status.value, path, message, code)
        }

        return try {
            json.decodeFromString<T>(text)
        } catch (error: Throwable) {
            throw BdDecodingException(path, error)
        }
    }

    public fun close(): Unit = http.close()
}

/**
 * The access gate's body shape. Internal — callers see [BdException].
 * `@PublishedApi` because the inline `BdClient.decode` reads it.
 */
@Serializable
@PublishedApi
internal data class AccessGateBody(
    val available: Boolean,
    val reason: String = "plan_required",
    val message: String = "Unavailable.",
    @SerialName("upgradeUrl") val upgradeUrl: String? = null,
)
