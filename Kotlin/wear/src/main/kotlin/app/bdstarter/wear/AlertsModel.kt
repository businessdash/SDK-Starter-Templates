package app.bdstarter.wear

import app.bd.AnswerBox
import app.bd.BdClient
import app.bd.BdException
import app.bd.BdHttpException
import app.bd.CustomerAlert
import app.bd.GivenAnswer
import app.bd.QuickAnswer
import app.bd.QuickAnswers
import app.bd.alerts
import app.bd.markAlertsRead
import app.bd.pollDeviceSignIn
import app.bd.startDeviceSignIn
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.io.IOException
import java.time.Instant

data class WearState(
    /** False until `local.properties` has your keys. */
    val hasKeys: Boolean = true,
    val isSignedIn: Boolean = false,
    /** The code to approve on a phone, while signed out. */
    val code: String? = null,
    /** Unread and not answered yet, newest first. Null until they've been read once. */
    val alerts: List<CustomerAlert>? = null,
    /** Answers BusinessDash doesn't have yet. */
    val waiting: List<GivenAnswer> = emptyList(),
    val problem: String? = null,
)

/** The signed-in customer's alerts, and the answers given to them on this watch. */
class AlertsModel(
    private val client: BdClient?,
    private val session: WearSession,
    private val box: AnswerBox,
    private val deviceName: String,
    /** Sends the answers even if the app is closed. */
    private val onAnswered: () -> Unit = {},
    /** What the watch face and the notifications show has changed. */
    private val onChanged: (List<CustomerAlert>) -> Unit = {},
) {
    private val _state = MutableStateFlow(
        WearState(hasKeys = client != null, isSignedIn = session.token != null, waiting = waiting()),
    )
    val state: StateFlow<WearState> = _state.asStateFlow()

    private val pumping = Mutex()

    private fun waiting(): List<GivenAnswer> = session.userId?.let(box::waiting).orEmpty()

    /** Shows a code and waits for a phone to approve it. Runs until it is, or it's cancelled. */
    suspend fun connect() {
        val client = client ?: return
        while (!_state.value.isSignedIn) {
            try {
                val asked = client.startDeviceSignIn(deviceName)
                _state.update { it.copy(code = asked.shownCode, problem = null) }
                val signedIn = poll(client, asked.deviceCode, asked.interval) ?: continue
                session.save(signedIn.sessionToken, signedIn.user.id)
                _state.update { WearState(isSignedIn = true, waiting = waiting()) }
            } catch (error: BdException) {
                _state.update { it.copy(code = null, problem = problem(error)) }
                // Turned down on the phone: a new code only when they ask.
                if (error is BdHttpException && error.code == "denied") return
                delay(10_000)
            }
        }
    }

    /** Null when the code ran out. */
    private suspend fun poll(client: BdClient, deviceCode: String, seconds: Int) = run {
        while (true) {
            delay(seconds.coerceAtLeast(2) * 1_000L)
            try {
                client.pollDeviceSignIn(deviceCode)?.let { return@run it }
            } catch (error: BdHttpException) {
                if (error.code == "code_expired") return@run null
                // A blip mustn't change the code somebody is typing.
                if (error.status < 500 && error.status != 429) throw error
            } catch (_: app.bd.BdTransportException) {
            }
        }
        @Suppress("UNREACHABLE_CODE")
        null
    }

    /** Reads the alerts. Null when they couldn't be read. */
    suspend fun load(): List<CustomerAlert>? {
        val client = client ?: return null
        val token = session.token ?: return null
        return try {
            val unread = client.alerts(token, unreadOnly = true).alerts
            // Signed out, or in as someone else, while it was loading.
            if (session.token != token) return null
            show(unread)
        } catch (error: BdException) {
            if (session.token == token) failed(error)
            null
        }
    }

    private fun show(unread: List<CustomerAlert>): List<CustomerAlert> {
        val waiting = waiting()
        val answered = waiting.mapTo(mutableSetOf()) { it.alertId }
        val open = unread.filterNot { it.id in answered }
        _state.update { it.copy(alerts = open, waiting = waiting, problem = null) }
        onChanged(open)
        return open
    }

    /** Saves an answer on the watch. Null when it couldn't be, and the alert stays. */
    fun answer(alert: CustomerAlert, answers: QuickAnswers, answer: QuickAnswer, at: Instant? = null): GivenAnswer? {
        val owner = session.userId ?: return null
        val given = try {
            box.give(alert, answers, answer, at, owner)
        } catch (_: IOException) {
            _state.update { it.copy(problem = "The watch couldn't save that. Try again.") }
            return null
        }
        show(_state.value.alerts.orEmpty())
        onAnswered()
        return given
    }

    /** False when it has already gone. */
    fun undo(answer: GivenAnswer, alert: CustomerAlert?): Boolean {
        if (!box.undo(answer.id)) return false
        show((listOfNotNull(alert) + _state.value.alerts.orEmpty()).distinctBy { it.id })
        return true
    }

    /** Marks an alert read, for the ones that need no answer. */
    suspend fun gotIt(alert: CustomerAlert) {
        val client = client ?: return
        val token = session.token ?: return
        try {
            client.markAlertsRead(token, listOf(alert.id))
            show(_state.value.alerts.orEmpty() - alert)
        } catch (error: BdException) {
            failed(error)
        }
    }

    /** Sends what's waiting, once each answer's five seconds are up. True when nothing is left. */
    suspend fun send(keepTrying: Boolean = true): Boolean = pumping.withLock {
        while (true) {
            val client = client ?: return@withLock true
            val token = session.token ?: return@withLock true
            val owner = session.userId ?: return@withLock true
            val wait = try {
                box.send(client, token, owner)
            } catch (error: BdException) {
                failed(error)
                return@withLock true
            }
            _state.update { it.copy(waiting = waiting()) }
            if (wait == null) return@withLock true
            if (wait == AnswerBox.RETRY_MS && !keepTrying) return@withLock false
            delay(wait)
        }
        @Suppress("UNREACHABLE_CODE")
        true
    }

    fun retry(answer: GivenAnswer) {
        box.retry(answer.id)
        _state.update { it.copy(waiting = waiting()) }
        onAnswered()
    }

    fun discard(answer: GivenAnswer) {
        box.discard(answer.id)
        _state.update { it.copy(waiting = waiting()) }
    }

    fun signOut() {
        session.userId?.let(box::forget)
        signedOut(null)
    }

    private fun signedOut(problem: String?) {
        session.clear()
        _state.value = WearState(hasKeys = client != null, problem = problem)
        onChanged(emptyList())
    }

    private fun failed(error: BdException) {
        // Their unsent answers stay on the watch, for when they sign in again.
        if (error is BdHttpException && error.status == 401) signedOut("Your sign-in ended. Connect again.")
        else _state.update { it.copy(problem = problem(error)) }
    }

    private fun problem(error: BdException): String = when {
        error is BdHttpException && error.code == "denied" -> "It was turned down on the phone."
        error is app.bd.BdTransportException -> "No connection."
        else -> "Couldn't load. Try again."
    }
}
