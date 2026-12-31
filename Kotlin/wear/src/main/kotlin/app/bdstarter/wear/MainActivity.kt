package app.bdstarter.wear

import android.Manifest
import android.content.Intent
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.colorResource
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.dp
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import androidx.wear.compose.material3.MaterialTheme
import app.bd.BdClient
import app.bd.brand.BdLoading
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    /** The alert a notification was opened from. */
    private var opened by mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        // Before anything else: it swaps the launch screen's theme for the app's.
        installSplashScreen()
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) opened = intent?.getStringExtra(ALERT)
        val model = WearBd.model(this)
        setContent {
            MaterialTheme {
                val state by model.state.collectAsStateWithLifecycle()
                WhileOpen(model, state.isSignedIn)
                WearLoading(state.isSignedIn && state.alerts == null && state.problem == null, WearBd.client) {
                    WearApp(state, model, WearBd.client, opened) { opened = null }
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        opened = intent.getStringExtra(ALERT)
    }

    companion object {
        const val ALERT = "alert"
    }
}

/** Keeps the alerts current while the app is on screen, and the background work going when it isn't. */
@Composable
private fun MainActivity.WhileOpen(model: AlertsModel, isSignedIn: Boolean) {
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    val seen = remember { SeenAlerts(this) }
    val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {}
    LaunchedEffect(isSignedIn) {
        if (!isSignedIn) return@LaunchedEffect
        CheckAlerts.schedule(this@WhileOpen)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU && !Notices.allowed(this@WhileOpen)) {
            ask.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            launch { model.send() }
            while (true) {
                // On screen already, so they don't need to buzz.
                model.load()?.let { alerts -> seen.note(alerts.map { it.seenKey() }) }
                delay(60_000)
            }
        }
    }
}

/** The loading screen, where the launch screen leaves off: the business's logo once the watch has seen it. */
@Composable
fun WearLoading(loading: Boolean, client: BdClient?, content: @Composable () -> Unit) {
    BdLoading(
        loading = loading,
        client = client,
        background = colorResource(R.color.launch_background),
        spinner = MaterialTheme.colorScheme.primary,
        placeholder = {
            Image(
                painterResource(R.drawable.launch_logo),
                contentDescription = null,
                modifier = Modifier.size(80.dp).background(colorResource(R.color.launcher_icon_background), CircleShape),
            )
        },
        content = content,
    )
}
