package app.bd

import io.ktor.http.encodeURLPathPart
import java.util.Locale
import kotlinx.serialization.Serializable

/** What a person can join a program as, such as tester or reviewer. */
@Serializable
public data class AccessRole(val key: String, val label: String)

/** A beta, early access list or waitlist the business runs from its dashboard. */
@Serializable
public data class AccessProgram(
    val key: String,
    /** "beta", "early_access" or "waitlist". */
    val kind: String,
    val name: String,
    val description: String? = null,
    /** Taking new requests. A closed program still answers who's in. */
    val isOpen: Boolean,
    val roles: List<AccessRole> = emptyList(),
)

/** Where to go once they're in. */
@Serializable
public data class AccessLinks(
    val testflight: String? = null,
    val googlePlay: String? = null,
    /** A free Google group's join page: Google Play lets testers in through it, so it comes first. */
    val googleGroup: String? = null,
    val web: String? = null,
    val discord: String? = null,
)

/** Where the signed-in customer stands in a program. */
@Serializable
public data class AccessStanding(
    /** "none" until they apply, then "pending", "approved" or "declined". */
    val status: String,
    val role: String? = null,
    val appliedAt: String? = null,
    /** Sent only when they're approved. */
    val links: AccessLinks? = null,
) {
    public val isApproved: Boolean get() = status == "approved"
}

@Serializable
public data class AccessAnswer(
    val program: AccessProgram,
    /** Null when nobody is signed in. */
    val standing: AccessStanding? = null,
) {
    /** Signed in, taking requests, and not already asked or in. */
    public val canApply: Boolean get() = program.isOpen && standing?.status == "none"
}

@Serializable
private data class AccessApplication(
    val role: String?,
    val note: String?,
    val source: String?,
    val device: String?,
    val locale: String?,
)

/**
 * Beta sign-up: the [program] and where the customer stands in it.
 *
 * ```kotlin
 * val answer = client.accessProgram("my-beta", sessionToken)
 * if (answer.canApply) client.applyForAccess("my-beta", sessionToken, role = "tester")
 * ```
 *
 * Works signed out. A session that has expired reads as signed out.
 */
public suspend fun BdClient.accessProgram(program: String, sessionToken: String? = null): AccessAnswer {
    val path = "auth/access/${program.encodeURLPathPart()}"
    if (sessionToken.isNullOrEmpty()) return get(path)
    return try {
        get(path, headers = mapOf("x-bd-session" to sessionToken))
    } catch (error: BdHttpException) {
        if (error.status != 401 || error.code != "session_token_invalid") throw error
        get(path)
    }
}

/**
 * Ask to join [program]. It needs the customer's session, so show the sign-in
 * screen (`BdSignIn`) first. Asking twice is harmless: it answers with the
 * first request.
 *
 * [role] is a role's key, the program's first when null; [note] is what they
 * want to tell the business. Throws [BdHttpException] with status 401 when the
 * session has expired.
 */
public suspend fun BdClient.applyForAccess(
    program: String,
    sessionToken: String,
    role: String? = null,
    note: String? = null,
    device: String? = null,
    source: String? = "android",
    locale: String? = Locale.getDefault().toLanguageTag(),
): AccessAnswer = post(
    "auth/access/${program.encodeURLPathPart()}",
    AccessApplication(role = role, note = note, source = source, device = device, locale = locale),
    headers = mapOf("x-bd-session" to sessionToken),
)
