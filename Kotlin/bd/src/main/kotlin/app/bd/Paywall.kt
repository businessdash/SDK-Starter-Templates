package app.bd

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonPrimitive

/** Why something for paying customers stays closed, and the words to say so. */
public enum class PaywallBlock(public val title: String, public val body: String, public val action: String) {
    /** Nobody is signed in. */
    SignIn("Sign in to see this", "This is for customers with a plan. Sign in to check yours.", "Sign in"),

    /** Signed in, without it. */
    Upgrade("This is part of a paid plan", "Choose a plan to open it.", "See plans"),

    /** BD couldn't say, so it stays closed. */
    Unavailable("We couldn't check your plan", "Please try again in a minute.", "Try again"),
}

public sealed interface PaywallAccess {
    public data object Allowed : PaywallAccess

    public data class Blocked(val reason: PaywallBlock) : PaywallAccess
}

/**
 * Whether the customer has what [name] asks for: a plan's key or id, or an
 * unlock's name. Null asks for any plan.
 *
 * ```kotlin
 * val access = bd.paywall("pro", session)
 * ```
 *
 * It decides what to draw and nothing more. The app is in the customer's
 * hands, so load anything private from a server that checks too.
 */
public suspend fun BdClient.paywall(
    name: String?,
    session: String?,
    organizationId: String? = null,
): PaywallAccess {
    if (session.isNullOrBlank()) return PaywallAccess.Blocked(PaywallBlock.SignIn)
    val headers = buildMap {
        put("X-BD-Session-Token", session)
        organizationId?.let { put("X-BD-Customer-Portal-Org", it) }
    }
    val answer = try {
        get<JsonElement>("customer-portal/paywall", mapOf("name" to name), headers)
    } catch (error: CancellationException) {
        throw error
    } catch (error: Exception) {
        val signedOut = error is BdHttpException && error.status == 401
        return PaywallAccess.Blocked(if (signedOut) PaywallBlock.SignIn else PaywallBlock.Unavailable)
    }
    // Only a real true opens it: "true" in quotes, 1 or nothing at all doesn't.
    val allowed = (answer.path("allowed") as? JsonPrimitive)?.takeUnless { it.isString }?.content
    return when (allowed) {
        "true" -> PaywallAccess.Allowed
        "false" -> PaywallAccess.Blocked(PaywallBlock.Upgrade)
        else -> PaywallAccess.Blocked(PaywallBlock.Unavailable)
    }
}

/**
 * The app's one memory of what the paywall answered, shared by everything on
 * screen that asks.
 *
 * A yes is kept five minutes and a no never is, so a customer who has just paid
 * gets in without signing out. Use it from one thread (the main one).
 *
 * @param scope outlives the screens that ask, so one that closes doesn't cancel
 * an answer another is waiting for.
 */
public class PaywallStore(
    private val scope: CoroutineScope,
    private val now: () -> Long = System::currentTimeMillis,
    private val load: suspend (name: String?) -> PaywallAccess,
) {
    private val _answers = MutableStateFlow<Map<String?, PaywallAccess>>(emptyMap())

    /** The last answer about each name; a name not here hasn't been answered. */
    public val answers: StateFlow<Map<String?, PaywallAccess>> = _answers.asStateFlow()

    private val allowedAt = mutableMapOf<String?, Long>()
    private val asking = mutableMapOf<String?, Deferred<PaywallAccess>>()

    // An answer asked for before `clear()` is the last customer's.
    private var customer = 0

    private fun isKept(name: String?): Boolean =
        allowedAt[name]?.let { now() - it in 0 until KEEP_MS } == true

    /** Ask, unless there's a yes from the last five minutes. */
    public suspend fun check(name: String?): PaywallAccess {
        if (isKept(name)) return PaywallAccess.Allowed
        return ask(name).await()
    }

    private fun ask(name: String?): Deferred<PaywallAccess> {
        asking[name]?.let { return it }
        val mine = customer
        val answer = scope.async {
            val access = try {
                load(name)
            } catch (error: CancellationException) {
                throw error
            } catch (_: Exception) {
                PaywallAccess.Blocked(PaywallBlock.Unavailable)
            }
            if (mine != customer) return@async PaywallAccess.Blocked(PaywallBlock.Unavailable)
            asking.remove(name)
            val before = _answers.value[name]
            // A dropped connection doesn't take away what's already on screen.
            if (before == PaywallAccess.Allowed && access == PaywallAccess.Blocked(PaywallBlock.Unavailable)) return@async before
            if (access == PaywallAccess.Allowed) allowedAt[name] = now() else allowedAt.remove(name)
            _answers.update { it + (name to access) }
            access
        }
        // An unconfined scope may have finished already.
        if (answer.isActive) asking[name] = answer
        return answer
    }

    /** Ask again about whatever isn't a recent yes: when the app comes back, or a payment went through. */
    public fun recheck() {
        for (name in _answers.value.keys) if (!isKept(name)) ask(name)
    }

    /** Forget everything: on signing in or out. */
    public fun clear() {
        customer += 1
        allowedAt.clear()
        asking.clear()
        _answers.value = emptyMap()
    }

    public companion object {
        /** How long a yes is kept. */
        public const val KEEP_MS: Long = 5 * 60_000
    }
}
