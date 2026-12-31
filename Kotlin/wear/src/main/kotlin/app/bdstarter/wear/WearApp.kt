package app.bdstarter.wear

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import androidx.wear.compose.foundation.lazy.ScalingLazyColumn
import androidx.wear.compose.foundation.lazy.ScalingLazyListScope
import androidx.wear.compose.foundation.lazy.ScalingLazyListState
import androidx.wear.compose.foundation.lazy.items
import androidx.wear.compose.foundation.lazy.rememberScalingLazyListState
import androidx.wear.compose.material3.AppScaffold
import androidx.wear.compose.material3.Button
import androidx.wear.compose.material3.Card
import androidx.wear.compose.material3.CardDefaults
import androidx.wear.compose.material3.ChildButton
import androidx.wear.compose.material3.CompactButton
import androidx.wear.compose.material3.DatePicker
import androidx.wear.compose.material3.Dialog
import androidx.wear.compose.material3.FilledTonalButton
import androidx.wear.compose.material3.ListHeader
import androidx.wear.compose.material3.MaterialTheme
import androidx.wear.compose.material3.ScreenScaffold
import androidx.wear.compose.material3.Text
import androidx.wear.compose.material3.TimePicker
import androidx.wear.compose.navigation.SwipeDismissableNavHost
import androidx.wear.compose.navigation.composable
import androidx.wear.compose.navigation.rememberSwipeDismissableNavController
import app.bd.AnswerBox
import app.bd.BdClient
import app.bd.BdLogoKind
import app.bd.CustomerAlert
import app.bd.GivenAnswer
import app.bd.QuickAnswer
import app.bd.brand.BdLogo
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.time.DayOfWeek
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime
import java.time.temporal.ChronoUnit
import java.time.temporal.TemporalAdjusters

/** The last answer, and the alert to put back if it's undone. */
private data class Last(val answer: GivenAnswer, val alert: CustomerAlert)

/** The alerts, newest first, and one-tap answers. A swipe to the right goes back. */
@Composable
fun WearApp(state: WearState, model: AlertsModel, client: BdClient?, opened: String?, onOpened: () -> Unit) {
    AppScaffold {
        when {
            !state.hasKeys -> Page {
                item { Title("Not connected yet") }
                item { Quiet("Add your BusinessDash keys to local.properties, then build again.") }
            }
            !state.isSignedIn -> Connect(state, model, client)
            else -> {
                val screens = rememberSwipeDismissableNavController()
                val scope = rememberCoroutineScope()
                val haptics = LocalHapticFeedback.current
                // Stays after its time to undo is up. If it left, the rows would
                // move under a finger already on its way down.
                var last by remember { mutableStateOf<Last?>(null) }

                LaunchedEffect(opened, state.alerts) {
                    if (opened != null && state.alerts?.any { it.id == opened } == true) {
                        screens.navigate("alert/$opened") { launchSingleTop = true }
                        onOpened()
                    }
                }

                SwipeDismissableNavHost(screens, startDestination = "alerts") {
                    composable("alerts") {
                        Alerts(state, model, client, last, undone = { last = null }) { screens.navigate("alert/${it.id}") }
                    }
                    composable("alert/{id}") { entry ->
                        val id = entry.arguments?.getString("id")
                        // Kept while the screen slides away, once it's answered.
                        val alert = remember(id) { state.alerts?.firstOrNull { it.id == id } }
                        if (alert == null) LaunchedEffect(id) { screens.popBackStack() }
                        else AlertScreen(
                            alert = alert,
                            problem = state.problem,
                            answer = { answer, at ->
                                val given = ANSWERS[alert.`object`.name]?.let { model.answer(alert, it, answer, at) }
                                // Felt without looking.
                                haptics.performHapticFeedback(
                                    if (given == null) HapticFeedbackType.Reject else HapticFeedbackType.Confirm,
                                )
                                if (given != null) {
                                    last = Last(given, alert)
                                    scope.launch { model.send() }
                                    screens.popBackStack()
                                }
                            },
                            gotIt = {
                                scope.launch { model.gotIt(alert) }
                                screens.popBackStack()
                            },
                        )
                    }
                }
            }
        }
    }
}

/** A code to type on the phone. */
@Composable
private fun Connect(state: WearState, model: AlertsModel, client: BdClient?) {
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    var tries by remember { mutableIntStateOf(0) }
    LaunchedEffect(tries) { lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { model.connect() } }
    Page {
        item { BdLogo(BdLogoKind.Company, client, Modifier.height(24.dp)) }
        val code = state.code
        when {
            code != null -> {
                item { Title("Connect your watch") }
                item { Text(code, style = MaterialTheme.typography.displaySmall, maxLines = 1) }
                item { Quiet("On your phone, open Account, tap Connect a device and enter this code.") }
            }
            state.problem != null -> {
                item { Title(state.problem) }
                item { Button(onClick = { tries++ }, label = { Text("Try again") }) }
            }
            else -> item { Quiet("Getting a code…") }
        }
    }
}

@Composable
private fun Alerts(
    state: WearState,
    model: AlertsModel,
    client: BdClient?,
    last: Last?,
    undone: () -> Unit,
    open: (CustomerAlert) -> Unit,
) {
    val scope = rememberCoroutineScope()
    val list = rememberScalingLazyListState(initialCenterItemIndex = 0)
    var isLeaving by remember { mutableStateOf(false) }
    LaunchedEffect(last?.answer?.id) { if (last != null) list.scrollToItem(0) }
    val alerts = state.alerts.orEmpty()

    Page(list) {
        item {
            ListHeader {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    BdLogo(BdLogoKind.Company, client, Modifier.height(24.dp).padding(bottom = 4.dp))
                    Text("Alerts")
                }
            }
        }
        if (last != null) item(key = "last") {
            val given = state.waiting.firstOrNull { it.id == last.answer.id }
            Saved(last.answer, canUndo = given != null && !given.sent && given.refusal == null) {
                if (model.undo(last.answer, last.alert)) undone()
            }
        }
        state.problem?.let { problem ->
            item(key = "problem") {
                FilledTonalButton(
                    onClick = { scope.launch { model.load() } },
                    modifier = Modifier.fillMaxWidth(),
                    secondaryLabel = { Text("Tap to try again") },
                    label = { Text(problem) },
                )
            }
        }
        items(state.waiting.filter { it.refusal != null }, key = { "refused-${it.id}" }) { answer ->
            Refused(
                answer,
                retry = {
                    model.retry(answer)
                    scope.launch { model.send() }
                },
                discard = {
                    model.discard(answer)
                    scope.launch { model.load() }
                },
            )
        }
        items(alerts, key = { it.id }) { alert ->
            FilledTonalButton(
                onClick = { open(alert) },
                modifier = Modifier.fillMaxWidth(),
                secondaryLabel = alert.body?.let { { Text(it, maxLines = 2, overflow = TextOverflow.Ellipsis) } },
                label = { Text(alert.title, maxLines = 2, overflow = TextOverflow.Ellipsis) },
            )
        }
        if (alerts.isEmpty() && state.problem == null) item { Quiet("You're all caught up.") }
        val unsent = state.waiting.count { it.refusal == null }
        if (unsent > 0 && state.problem != null) item {
            Quiet(if (unsent == 1) "1 answer goes out when you're back online." else "$unsent answers go out when you're back online.")
        }
        item { ChildButton(onClick = { isLeaving = true }, modifier = Modifier.fillMaxWidth()) { Text("Sign out") } }
    }

    if (isLeaving) Dialog(visible = true, onDismissRequest = { isLeaving = false }) {
        Page {
            item { Title("Sign out on this watch?") }
            if (state.waiting.isNotEmpty()) item { Quiet("Answers that haven't been sent are lost.") }
            item { Button(onClick = model::signOut, modifier = Modifier.fillMaxWidth()) { Text("Sign out") } }
            item { FilledTonalButton(onClick = { isLeaving = false }, modifier = Modifier.fillMaxWidth()) { Text("Stay") } }
        }
    }
}

@Composable
private fun AlertScreen(alert: CustomerAlert, problem: String?, answer: (QuickAnswer, Instant?) -> Unit, gotIt: () -> Unit) {
    // Several rows in one alert can't share one answer.
    val answers = if (alert.recordId == null) emptyList() else ANSWERS[alert.`object`.name]?.answers.orEmpty()
    var timing by remember { mutableStateOf<QuickAnswer?>(null) }
    fun tap(one: QuickAnswer) = if (one.time == QuickAnswer.Time.None) answer(one, null) else timing = one

    Page {
        item { Title(alert.title) }
        alert.body?.let { item { Quiet(it) } }
        problem?.let { item { Text(it, color = MaterialTheme.colorScheme.error, textAlign = TextAlign.Center) } }
        items(answers.take(4).chunked(2)) { pair ->
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(6.dp)) {
                for (one in pair) Card(
                    onClick = { tap(one) },
                    modifier = Modifier.weight(1f).heightIn(min = 52.dp),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer),
                ) {
                    Text(
                        one.label,
                        Modifier.fillMaxWidth(),
                        style = MaterialTheme.typography.labelMedium,
                        textAlign = TextAlign.Center,
                        maxLines = 2,
                    )
                }
            }
        }
        items(answers.drop(4)) { one ->
            FilledTonalButton(onClick = { tap(one) }, modifier = Modifier.fillMaxWidth()) { Text(one.label, maxLines = 2) }
        }
        if (answers.isEmpty()) item { Button(onClick = gotIt, modifier = Modifier.fillMaxWidth()) { Text("Got it") } }
    }

    timing?.let { one ->
        WhenDialog(one, close = { timing = null }) { at ->
            timing = null
            answer(one, at)
        }
    }
}

@Composable
private fun Saved(answer: GivenAnswer, canUndo: Boolean, undo: () -> Unit) {
    var isFresh by remember(answer.id) { mutableStateOf(true) }
    LaunchedEffect(answer.id) {
        delay(answer.givenAt + AnswerBox.UNDO_MS - System.currentTimeMillis())
        isFresh = false
    }
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 12.dp).heightIn(min = 48.dp),
        Arrangement.SpaceBetween,
        Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text(answer.label, style = MaterialTheme.typography.labelMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Quiet(answer.title, TextAlign.Start, lines = 1)
        }
        if (canUndo && isFresh) CompactButton(onClick = undo) { Text("Undo") } else Quiet("Saved")
    }
}

@Composable
private fun Refused(answer: GivenAnswer, retry: () -> Unit, discard: () -> Unit) {
    Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
        Text("${answer.label}: ${answer.title}", style = MaterialTheme.typography.labelMedium, textAlign = TextAlign.Center)
        Quiet(answer.refusal.orEmpty())
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            CompactButton(onClick = retry) { Text("Resend") }
            CompactButton(onClick = discard) { Text("Remove") }
        }
    }
}

private enum class Step { Choices, Day, Time }

/** When to come back, or when they agreed to meet. */
@Composable
private fun WhenDialog(answer: QuickAnswer, close: () -> Unit, choose: (Instant?) -> Unit) {
    var step by remember { mutableStateOf(Step.Choices) }
    var day by remember { mutableStateOf(LocalDate.now()) }
    Dialog(visible = true, onDismissRequest = close) {
        when (step) {
            Step.Choices -> Page {
                item { Title(answer.label) }
                items(timeChoices(ZonedDateTime.now())) { (label, at) ->
                    FilledTonalButton(onClick = { choose(at) }, modifier = Modifier.fillMaxWidth()) { Text(label) }
                }
                item { FilledTonalButton(onClick = { step = Step.Day }, modifier = Modifier.fillMaxWidth()) { Text("Pick a time") } }
                if (answer.time == QuickAnswer.Time.Optional) item {
                    ChildButton(onClick = { choose(null) }, modifier = Modifier.fillMaxWidth()) { Text("No set time") }
                }
            }
            Step.Day -> DatePicker(
                initialDate = day,
                onDatePicked = {
                    day = it
                    step = Step.Time
                },
                minValidDate = LocalDate.now(),
            )
            Step.Time -> TimePicker(
                initialTime = LocalTime.now().plusHours(1).withMinute(0),
                onTimePicked = {
                    val at = day.atTime(it).atZone(ZoneId.systemDefault()).toInstant()
                    // A time that has passed goes back to the day, rather than being saved.
                    if (at.isAfter(Instant.now())) choose(at) else step = Step.Day
                },
            )
        }
    }
}

/** Times worth one tap, from [now]. */
fun timeChoices(now: ZonedDateTime): List<Pair<String, Instant>> = buildList {
    val today = now.truncatedTo(ChronoUnit.DAYS)
    add("In an hour" to now.plusHours(1))
    if (now.hour < 16) add("Today at 6" to today.withHour(18))
    add("Tomorrow at 10" to today.plusDays(1).withHour(10))
    add("Tomorrow at 6" to today.plusDays(1).withHour(18))
    val saturday = today.with(TemporalAdjusters.next(DayOfWeek.SATURDAY)).withHour(10)
    if (saturday.isAfter(today.plusDays(2))) add("Saturday at 10" to saturday)
}.map { (label, at) -> label to at.toInstant() }

@Composable
private fun Title(text: String) = Text(
    text,
    Modifier.padding(horizontal = 8.dp).semantics { heading() },
    style = MaterialTheme.typography.titleMedium,
    textAlign = TextAlign.Center,
)

@Composable
private fun Quiet(text: String, align: TextAlign = TextAlign.Center, lines: Int = 6) = Text(
    text,
    style = MaterialTheme.typography.bodySmall,
    color = MaterialTheme.colorScheme.onSurfaceVariant,
    textAlign = align,
    maxLines = lines,
    overflow = TextOverflow.Ellipsis,
)

/** A page scrolled with a finger or the crown. */
@Composable
private fun Page(
    list: ScalingLazyListState = rememberScalingLazyListState(initialCenterItemIndex = 0),
    content: ScalingLazyListScope.() -> Unit,
) {
    ScreenScaffold(scrollState = list) { padding ->
        ScalingLazyColumn(state = list, contentPadding = padding, modifier = Modifier.fillMaxWidth(), content = content)
    }
}
