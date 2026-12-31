package app.bdstarter

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.ListItem
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
// [bd:devicestore]
import androidx.compose.ui.platform.LocalContext
// [/bd:devicestore]
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import app.bd.dataModel
import app.bd.submitForm
// [bd:devicestore]
import app.bdstarter.devicestore.DeviceStore
import app.bdstarter.devicestore.networkAvailable
// [/bd:devicestore]
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull

/** The `todos` table's universalIdentifier (`TODOS_OBJECT_ID` in bd.data-model.config.ts). It's made from the table's name, so it's the same in every workspace. */
const val TODOS_OBJECT = "9c850fdb-31c5-52a7-a796-b23ffc242b1f"

/** The table's generated create form. Set it Live in the dashboard. */
const val TODO_FORM = "todo-form"

data class Todo(
    val id: String,
    val title: String,
    val done: Boolean,
    /** Added on this device; BusinessDash doesn't have it yet. */
    val queued: Boolean = false,
    /** Why BusinessDash refused it, when it did. */
    val refusal: String? = null,
)

/**
 * The signed-in customer's todos: the `todos` table in your custom database
 * (bd.data-model.config.ts). Row-level security gives each customer only the
 * todos they added, so every read and submission carries their session.
 */
class TodosModel(private val app: AppState) {
    var todos by mutableStateOf<List<Todo>?>(null)
        private set
    var problem by mutableStateOf<String?>(null)
        private set
    var adding by mutableStateOf(false)
        private set
    // [bd:devicestore]
    /** The list on screen is the copy saved on this device: BusinessDash couldn't be reached. */
    var showingSavedCopy by mutableStateOf(false)
        private set
    // [/bd:devicestore]

    /** Sends anything waiting, then reads the list. */
    suspend fun refresh() {
        // [bd:devicestore]
        sendQueued()
        // [/bd:devicestore]
        load()
    }

    suspend fun load() {
        val client = app.client ?: return
        val token = app.sessionToken ?: return
        try {
            val records = client.dataModel(client.siteId).allRecords(TODOS_OBJECT, sessionToken = token)
            // [bd:devicestore]
            app.userId?.let { owner -> app.deviceStore?.replaceRecords(records, TODOS_OBJECT, owner) }
            showingSavedCopy = false
            // [/bd:devicestore]
            todos = todos(records)
            problem = null
        } catch (error: Exception) {
            if (error is kotlinx.coroutines.CancellationException) throw error
            // [bd:devicestore]
            val store = app.deviceStore
            val owner = app.userId
            if (store != null && owner != null && DeviceStore.isUnreachable(error)) {
                showingSavedCopy = true
                todos = todos(store.records(TODOS_OBJECT, owner))
                return
            }
            // [/bd:devicestore]
            problem = bdProblem(error, "Your todos couldn't be loaded. Pull to try again.")
        }
    }

    /** Adds a todo. True when the field can be cleared. */
    suspend fun add(title: String): Boolean {
        val text = title.trim()
        val client = app.client ?: return false
        val token = app.sessionToken ?: return false
        if (text.isEmpty()) return false
        val data = mapOf("title" to text)
        problem = null
        // [bd:devicestore]
        // Saved on the device first, so a dropped connection can't lose it,
        // then sent with its queue id as the Idempotency-Key.
        val store = app.deviceStore
        val owner = app.userId
        if (store != null && owner != null) {
            store.enqueue(TODO_FORM, data, owner)
            refresh()
            return true
        }
        // [/bd:devicestore]
        adding = true
        return try {
            client.submitForm(TODO_FORM, data, sessionToken = token)
            load()
            true
        } catch (error: Exception) {
            if (error is kotlinx.coroutines.CancellationException) throw error
            problem = bdProblem(error, "That todo couldn't be added. Try again.")
            false
        } finally {
            adding = false
        }
    }

    private suspend fun todos(records: List<JsonElement>): List<Todo> {
        val stored = records.mapNotNull { record ->
            val obj = record as? JsonObject ?: return@mapNotNull null
            val fields = obj["fields"] as? JsonObject
            Todo(
                id = (obj["id"] as? JsonPrimitive)?.contentOrNull ?: return@mapNotNull null,
                title = (fields?.get("title") as? JsonPrimitive)?.contentOrNull ?: "Untitled",
                done = (fields?.get("done") as? JsonPrimitive)?.booleanOrNull ?: false,
            )
        }
        // [bd:devicestore]
        // Then what was added on this device and isn't there yet.
        val store = app.deviceStore
        val owner = app.userId
        if (store != null && owner != null) {
            return stored + store.queued(owner, TODO_FORM).map {
                Todo(it.id, it.data["title"] ?: "Untitled", done = false, queued = true, refusal = it.refusal)
            }
        }
        // [/bd:devicestore]
        return stored
    }
    // [bd:devicestore]

    /** Sends the todos added on this device that BusinessDash doesn't have yet. */
    suspend fun sendQueued() {
        val client = app.client ?: return
        val token = app.sessionToken ?: return
        val owner = app.userId ?: return
        app.deviceStore?.send(owner) { form, data, key ->
            client.submitForm(form, data, sessionToken = token, idempotencyKey = key)
        }
    }

    /** Drops a todo that was never sent. */
    suspend fun discard(todo: Todo) {
        app.deviceStore?.remove(todo.id)
        load()
    }

    /** Sends a refused todo again (after the form was fixed, say). */
    suspend fun retry(todo: Todo) {
        app.deviceStore?.retry(todo.id)
        refresh()
    }
    // [/bd:devicestore]
}

/** The signed-in customer's own todos, from your custom database. Opened from the Account tab. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun TodosScreen() {
    val app = LocalApp.current
    val model = remember(app) { TodosModel(app) }
    val scope = rememberCoroutineScope()
    var draft by rememberSaveable { mutableStateOf("") }

    LaunchedEffect(app.sessionToken) { model.refresh() }
    // [bd:devicestore]
    // Send what's waiting as soon as there's a network.
    val context = LocalContext.current
    LaunchedEffect(Unit) {
        context.networkAvailable().collect { online -> if (online) model.refresh() }
    }
    // [/bd:devicestore]

    fun add() {
        val title = draft
        scope.launch { if (model.add(title)) draft = "" }
    }

    Scaffold(topBar = { TopAppBar(title = { Text("My todos") }, navigationIcon = { BackButton() }) }) { padding ->
        LazyColumn(Modifier.padding(padding).fillMaxSize().pageWidth()) {
            // [bd:devicestore]
            if (model.showingSavedCopy) {
                item {
                    Text(
                        "You're offline. These are the todos saved on this device; new ones are sent when you're back online.",
                        Modifier.fillMaxWidth().padding(24.dp),
                        textAlign = TextAlign.Center,
                    )
                }
            }
            // [/bd:devicestore]
            item {
                Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedTextField(
                            value = draft,
                            onValueChange = { draft = it },
                            label = { Text("Add a todo") },
                            singleLine = true,
                            modifier = Modifier.weight(1f),
                        )
                        Button(onClick = ::add, enabled = draft.isNotBlank() && !model.adding) { Text("Add") }
                    }
                    model.problem?.let { Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
                    Text(
                        "Only you see your todos. Your team sees them all in the dashboard.",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            val todos = model.todos
            if (todos != null && todos.isEmpty()) {
                item { EmptyNote("Nothing yet", "Add your first todo above.", Modifier.fillMaxWidth().padding(24.dp)) }
            }
            items(todos.orEmpty(), key = { it.id }) { todo ->
                ListItem(
                    headlineContent = {
                        Text(todo.title, textDecoration = if (todo.done) TextDecoration.LineThrough else null)
                    },
                    // [bd:devicestore]
                    supportingContent = if (!todo.queued) null else ({
                        Column {
                            if (todo.refusal != null) Text(todo.refusal, color = MaterialTheme.colorScheme.error) else Text("Waiting to send")
                            Row {
                                if (todo.refusal != null) TextButton(onClick = { scope.launch { model.retry(todo) } }) { Text("Try again") }
                                TextButton(onClick = { scope.launch { model.discard(todo) } }) { Text("Remove") }
                            }
                        }
                    }),
                    // [/bd:devicestore]
                )
                HorizontalDivider()
            }
        }
    }
}
