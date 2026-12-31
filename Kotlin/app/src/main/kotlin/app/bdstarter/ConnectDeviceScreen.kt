package app.bdstarter

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.unit.dp
import app.bd.BdClient
import app.bd.BdException
import app.bd.WaitingDevice
import app.bd.answerWaitingDevice
import app.bd.waitingDevice
import kotlinx.coroutines.launch

/**
 * Signs a watch or a TV in as this customer: type the code it shows, check
 * what's asking, say yes. The device gets a session of its own.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ConnectDeviceScreen() {
    val app = LocalApp.current
    val scope = rememberCoroutineScope()
    var code by rememberSaveable { mutableStateOf("") }
    var device by remember { mutableStateOf<WaitingDevice?>(null) }
    var said by remember { mutableStateOf<String?>(null) }
    var isBusy by remember { mutableStateOf(false) }

    fun ask(work: suspend (client: BdClient, token: String) -> Unit) {
        val client = app.client ?: return
        val token = app.sessionToken ?: return
        isBusy = true
        said = null
        scope.launch {
            try {
                work(client, token)
            } catch (error: BdException) {
                said = bdProblem(error, "That didn't work. Try again.")
            } finally {
                isBusy = false
            }
        }
    }

    fun answer(waiting: WaitingDevice, approve: Boolean) = ask { client, token ->
        client.answerWaitingDevice(waiting.userCode, approve, token)
        device = null
        code = ""
        said = if (approve) "Connected. It's ready in a few seconds." else "Turned away."
    }

    Scaffold(topBar = { TopAppBar(title = { Text("Connect a device") }, navigationIcon = { BackButton() }) }) { padding ->
        Column(
            Modifier.padding(padding).verticalScroll(rememberScrollState()).padding(24.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            val waiting = device
            if (waiting == null) {
                Text("Open the app on your watch or TV. It shows a code.")
                OutlinedTextField(
                    value = code,
                    onValueChange = { code = it.uppercase().take(9) },
                    label = { Text("Code") },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(KeyboardCapitalization.Characters, autoCorrectEnabled = false),
                    modifier = Modifier.fillMaxWidth(),
                )
                Button(
                    onClick = { ask { client, token -> device = client.waitingDevice(code, token) } },
                    enabled = !isBusy && code.count(Char::isLetterOrDigit) == 8,
                ) { Text("Continue") }
            } else {
                Text("Sign in on ${waiting.deviceName ?: "this device"}?", style = MaterialTheme.typography.titleMedium)
                Text("It will show your alerts. Only say yes if it's yours and in front of you.")
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    Button(onClick = { answer(waiting, true) }, enabled = !isBusy) { Text("Connect") }
                    OutlinedButton(onClick = { answer(waiting, false) }, enabled = !isBusy) { Text("It's not mine") }
                }
            }
            said?.let { Text(it) }
        }
    }
}
