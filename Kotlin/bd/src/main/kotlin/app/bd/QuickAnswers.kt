package app.bd

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.time.Instant
import java.util.UUID

/** One tap on a watch: "Not home", "Interested", "Come back". */
public data class QuickAnswer(
    /** What your form receives in its `answer` field. */
    val id: String,
    val label: String,
    val time: Time = Time.None,
) {
    /** Whether a tap also asks when. */
    public enum class Time { None, Optional, Required }
}

/** The answers to one kind of alert, and the form that receives them. */
public data class QuickAnswers(
    /** The form's slug. It must be Live, and it gets `answer`, `record`, `table`, `alert` and `at`. */
    val form: String,
    val answers: List<QuickAnswer>,
)

/** An answer on its way to BusinessDash. [id] is also its Idempotency-Key. */
@Serializable
public data class GivenAnswer(
    val id: String,
    val owner: String,
    val alertId: String,
    /** The alert's title, for the "Saved" row. */
    val title: String,
    val label: String,
    val form: String,
    val data: Map<String, String>,
    val givenAt: Long,
    /** BusinessDash has it; the alert is still to be marked read. */
    val sent: Boolean = false,
    /** Why BusinessDash refused it. It isn't sent again until [AnswerBox.retry]. */
    val refusal: String? = null,
)

/** Where answers wait. One string is enough: there are never many. */
public interface AnswerStorage {
    public fun read(): String?

    /** On disk by the time this returns, or it throws. */
    public fun write(text: String)
}

/**
 * The answers given on this device that BusinessDash doesn't have yet.
 *
 * Each is saved before the tap is confirmed, can be undone for five seconds,
 * then goes out once: it carries its own id, so sending again after a lost
 * reply can't store it twice. Without a network it waits. Answers belong to
 * the person who gave them and are only ever sent with that person's session.
 *
 * Use one per process: the app, the notification buttons and the background
 * work share it.
 */
public class AnswerBox(
    private val storage: AnswerStorage,
    private val now: () -> Long = System::currentTimeMillis,
) {
    private val json = Json { ignoreUnknownKeys = true }
    private val lock = Any()
    private val sendingLock = Mutex()
    private var sending: String? = null
    private var items: List<GivenAnswer> = storage.read()
        ?.let { runCatching { json.decodeFromString<List<GivenAnswer>>(it) }.getOrNull() }
        .orEmpty()

    /** [owner]'s answers, oldest first. */
    public fun waiting(owner: String): List<GivenAnswer> = synchronized(lock) { items.filter { it.owner == owner } }

    /** Saves an answer. Throws when the device can't keep it; nothing is sent then. */
    public fun give(alert: CustomerAlert, answers: QuickAnswers, answer: QuickAnswer, at: Instant?, owner: String): GivenAnswer {
        val given = GivenAnswer(
            id = UUID.randomUUID().toString(),
            owner = owner,
            alertId = alert.id,
            title = alert.title,
            label = answer.label,
            form = answers.form,
            data = buildMap {
                put("answer", answer.id)
                put("alert", alert.id)
                put("table", alert.`object`.name)
                alert.recordId?.let { put("record", it) }
                at?.let { put("at", it.toString()) }
            },
            givenAt = now(),
        )
        change { list ->
            // Two taps, or the app and the notification: the first one counts.
            list.firstOrNull { it.owner == owner && it.alertId == alert.id }?.let { return it }
            list + given
        }
        return given
    }

    /** Takes an answer back. False when its five seconds are up. */
    public fun undo(id: String): Boolean {
        change { list ->
            val item = list.firstOrNull { it.id == id }
            if (item == null || sending == id || item.sent || now() >= item.givenAt + UNDO_MS) return false
            list - item
        }
        return true
    }

    /** Puts a refused answer back in line, after the form was fixed. */
    public fun retry(id: String): Unit = change { list -> list.map { if (it.id == id) it.copy(refusal = null) else it } }

    /** Drops a refused answer, so its alert can be answered again. */
    public fun discard(id: String): Unit = change { list -> list.filterNot { it.id == id && it.refusal != null } }

    /** Signing out: forgets what [owner] hadn't sent. */
    public fun forget(owner: String): Unit = change { list -> list.filterNot { it.owner == owner } }

    /**
     * Sends [owner]'s answers whose five seconds are up, oldest first. Returns
     * how long until there's more to do in milliseconds: null when nothing is
     * waiting, [RETRY_MS] when BusinessDash couldn't be reached.
     *
     * Throws [BdHttpException] with status 401 when the session has ended.
     * The answers stay, for when the same person signs in again.
     */
    public suspend fun send(client: BdClient, sessionToken: String, owner: String): Long? = sendingLock.withLock {
        while (true) {
            val item = synchronized(lock) {
                val next = items.firstOrNull { it.owner == owner && it.refusal == null } ?: return@withLock null
                val wait = next.givenAt + UNDO_MS - now()
                // A clock set back mustn't hold an answer longer than its five seconds.
                if (!next.sent && wait > 0) return@withLock wait.coerceAtMost(UNDO_MS)
                sending = next.id
                next
            }
            try {
                if (!item.sent) {
                    submit(client, item, sessionToken)
                    change { list -> list.map { if (it.id == item.id) it.copy(sent = true) else it } }
                }
                client.markAlertsRead(sessionToken, listOf(item.alertId))
                change { list -> list.filterNot { it.id == item.id } }
            } catch (error: BdException) {
                if (error is BdHttpException && error.status == 401) throw error
                if (isWorthRetrying(error)) return@withLock RETRY_MS
                change { list ->
                    // The answer arrived and only its alert is left: gone, or somebody else's.
                    if (list.any { it.id == item.id && it.sent }) list.filterNot { it.id == item.id }
                    else list.map { if (it.id == item.id) it.copy(refusal = refusal(error)) else it }
                }
            } finally {
                synchronized(lock) { sending = null }
            }
        }
        @Suppress("UNREACHABLE_CODE")
        null
    }

    private suspend fun submit(client: BdClient, item: GivenAnswer, sessionToken: String) {
        try {
            val result = client.submitForm(item.form, item.data, sessionToken = sessionToken, idempotencyKey = item.id)
            if (!result.succeeded) throw BdHttpException(422, "forms/${item.form}", result.reason)
        } catch (error: CancellationException) {
            throw error
        } catch (_: BdDecodingException) {
            // A 2xx with a body this version doesn't read: BusinessDash has it.
        }
    }

    private inline fun change(edit: (List<GivenAnswer>) -> List<GivenAnswer>) = synchronized(lock) {
        val next = edit(items)
        // On disk first: what the screen shows as saved is saved.
        storage.write(json.encodeToString(next))
        items = next
    }

    public companion object {
        public const val UNDO_MS: Long = 5_000
        public const val RETRY_MS: Long = 30_000

        private fun isWorthRetrying(error: BdException): Boolean = when (error) {
            is BdHttpException -> error.status == 408 || error.status == 429 || error.status >= 500
            is BdTransportException, is BdAccessRejectedException -> true
            // An unreadable answer to "mark it read". It can wait.
            is BdDecodingException -> true
        }

        private fun refusal(error: BdException): String =
            if (error is BdHttpException && error.status == 404) "The form for this answer isn't live."
            else error.message?.takeUnless { it.startsWith("BD request to ") } ?: "It wasn't accepted."
    }
}
