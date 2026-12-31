package app.bdstarter

import android.annotation.SuppressLint
import android.app.Application
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.painter.BitmapPainter
import androidx.compose.ui.graphics.painter.Painter
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.dp
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import androidx.lifecycle.viewmodel.compose.viewModel
import app.bd.AccountText
import app.bd.BdClient
import app.bd.BdException
import app.bd.BdHttpException
import app.bd.BdLogoKind
import app.bd.brand.rememberBdLogo
import app.bd.signin.BdOAuthProvider
import app.bd.signin.BdSignIn
import app.bd.signin.BdSignInBrand
import app.bd.signin.BdSignInSession
import app.bd.deleteAccount
import app.bd.tenantSession
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
// [bd:devicestore]
import kotlinx.coroutines.flow.flowOf
// [/bd:devicestore]
import kotlinx.coroutines.launch

sealed interface AccountState {
    data object Checking : AccountState
    data object SignedOut : AccountState
    data class SignedIn(val name: String, val firstName: String?) : AccountState
}

/**
 * Who's signed in. The token is checked with BD on launch: one BD no longer
 * takes is dropped, and one that can't be checked (offline) is kept.
 */
class AccountViewModel(app: Application) : AndroidViewModel(app) {
    private val store = SessionStore(app)
    private val _state = MutableStateFlow<AccountState>(AccountState.Checking)
    val state: StateFlow<AccountState> = _state.asStateFlow()

    /** The signed-in customer's session token, for liking, commenting and writing reviews. */
    private val _token = MutableStateFlow<String?>(null)
    val token: StateFlow<String?> = _token.asStateFlow()

    /** Their user id: what they keep on this device (their todos) is filed under it. */
    private val _userId = MutableStateFlow<String?>(null)
    val userId: StateFlow<String?> = _userId.asStateFlow()

    init {
        viewModelScope.launch { restore() }
    }

    private suspend fun restore() {
        val token = store.token
        val client = BdApp.client()
        if (token == null || client == null) {
            _state.value = AccountState.SignedOut
            return
        }
        _state.value = try {
            val session = client.tenantSession(token)
            if (session == null) {
                store.clear()
                AccountState.SignedOut
            } else {
                store.saveName(session.user.displayName, session.user.firstName, session.user.id)
                _token.value = token
                _userId.value = session.user.id
                AccountState.SignedIn(session.user.displayName, session.user.firstName)
            }
        } catch (_: BdException) {
            // Offline: keep them signed in with what this device remembers.
            _token.value = token
            _userId.value = store.userId
            AccountState.SignedIn(store.name, store.firstName)
        }
    }

    fun adopt(session: BdSignInSession) {
        store.save(session.sessionToken, session.displayName, session.firstName, session.userId)
        _token.value = session.sessionToken
        _userId.value = session.userId
        _state.value = AccountState.SignedIn(session.displayName, session.firstName)
    }

    private var dashboard: Pair<String, AccountDashboard>? = null

    /** The signed-in customer's jobs and plan, kept while they stay signed in. */
    fun dashboard(client: BdClient, token: String): AccountDashboard {
        dashboard?.let { (owner, kept) -> if (owner == token) return kept }
        return AccountDashboard(client, token).also { dashboard = token to it }
    }

    /** BD's session tokens are signed, not stored: signing out is forgetting it. */
    fun signOut() {
        store.clear()
        dashboard = null
        _token.value = null
        _userId.value = null
        _state.value = AccountState.SignedOut
    }

    private val _deleting = MutableStateFlow(false)
    val deleting: StateFlow<Boolean> = _deleting.asStateFlow()
    private val _deleteError = MutableStateFlow<String?>(null)
    val deleteError: StateFlow<String?> = _deleteError.asStateFlow()

    /** Deletes the customer's account with this business, then forgets the token. */
    fun deleteAccount() {
        val token = store.token ?: return signOut()
        val client = BdApp.client() ?: return
        _deleting.value = true
        viewModelScope.launch {
            try {
                client.deleteAccount(token)
                signOut()
            } catch (error: BdHttpException) {
                if (error.status == 401) {
                    signOut()
                    _deleteError.value = "Your sign-in has expired. Sign in again, then delete your account."
                } else {
                    _deleteError.value = DELETE_FAILED
                }
            } catch (_: BdException) {
                _deleteError.value = DELETE_FAILED
            } finally {
                _deleting.value = false
            }
        }
    }

    fun dismissDeleteError() {
        _deleteError.value = null
    }

    private companion object {
        const val DELETE_FAILED = "Your account couldn't be deleted just now. Please try again in a minute."
    }
}

/**
 * Signed out, the SDK's native sign-in (`BdSignIn`): the business's name from
 * BD and the app's `brand_logo` drawable, never BD's. What a customer sees here
 * is this business's alone; the login (WorkOS) is one per email.
 */
@Composable
fun AccountScreen(modifier: Modifier = Modifier, model: AccountViewModel = viewModel()) {
    val state by model.state.collectAsState()
    val token by model.token.collectAsState()
    val deleting by model.deleting.collectAsState()
    val deleteError by model.deleteError.collectAsState()
    var confirmingDelete by rememberSaveable { mutableStateOf(false) }
    val backend = remember { BdApp.signInBackend() }
    val app = LocalApp.current
    // The business's logo as last seen, for when the app brings none.
    val savedLogo = rememberBdLogo(BdLogoKind.App, app.client)?.let { BitmapPainter(it.image) }
    // [bd:devicestore]
    // Todos added offline and not sent yet: signing out would drop them.
    val owner = app.userId
    val unsentFlow = remember(owner) { owner?.let { app.deviceStore?.unsentCount(it) } ?: flowOf(0) }
    val unsent by unsentFlow.collectAsState(0)
    var confirmingSignOut by rememberSaveable { mutableStateOf(false) }
    if (confirmingSignOut) {
        AlertDialog(
            onDismissRequest = { confirmingSignOut = false },
            title = { Text("Some of your changes haven't been sent yet") },
            text = { Text("They're saved on this device until you're back online. Signing out removes them.") },
            confirmButton = {
                TextButton(onClick = {
                    confirmingSignOut = false
                    model.signOut()
                }) { Text("Sign out and discard them", color = MaterialTheme.colorScheme.error) }
            },
            dismissButton = { TextButton(onClick = { confirmingSignOut = false }) { Text("Cancel") } },
        )
    }
    // [/bd:devicestore]

    if (confirmingDelete) {
        AlertDialog(
            onDismissRequest = { confirmingDelete = false },
            title = { Text("Delete your account?") },
            text = { Text("Your profile, saved settings and cart are deleted and you're signed out. This can't be undone.") },
            confirmButton = {
                TextButton(onClick = {
                    confirmingDelete = false
                    model.deleteAccount()
                }) { Text("Delete account", color = MaterialTheme.colorScheme.error) }
            },
            dismissButton = { TextButton(onClick = { confirmingDelete = false }) { Text("Cancel") } },
        )
    }
    deleteError?.let { message ->
        AlertDialog(
            onDismissRequest = model::dismissDeleteError,
            title = { Text("Account not deleted") },
            text = { Text(message) },
            confirmButton = { TextButton(onClick = model::dismissDeleteError) { Text("OK") } },
        )
    }

    when {
        backend == null -> Column(modifier) {
            PlanLinks(app)
            Text(
                text = "Not connected to BD — set bd.siteId and bd.publishableKey in local.properties to turn on sign-in.",
                style = MaterialTheme.typography.bodyMedium,
                modifier = Modifier.padding(24.dp),
            )
        }

        state is AccountState.Checking -> CircularProgressIndicator(modifier.padding(24.dp))

        state is AccountState.SignedIn -> Column(
            modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState()).pageWidth().padding(24.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            val customer = state as AccountState.SignedIn
            Text("My account", style = MaterialTheme.typography.headlineMedium)
            Text(AccountText.greeting(customer.firstName))
            Text("Signed in as ${customer.name}", style = MaterialTheme.typography.bodySmall)
            OutlinedButton(onClick = {
                // [bd:devicestore]
                if (unsent > 0) {
                    confirmingSignOut = true
                    return@OutlinedButton
                }
                // [/bd:devicestore]
                model.signOut()
            }) { Text("Sign out") }
            val client = app.client
            val signedInToken = token
            if (client != null && signedInToken != null) {
                AccountDashboardView(model.dashboard(client, signedInToken))
            }
            OutlinedButton(onClick = { app.open(Route.Plans) }) { Text("Plans") }
            OutlinedButton(onClick = { app.open(Route.Members) }) { Text("Members") }
            // Your custom database: the todos this customer added.
            OutlinedButton(onClick = { app.open(Route.Todos) }) { Text("My todos") }
            // A watch or a TV signs in with a code approved here.
            OutlinedButton(onClick = { app.open(Route.ConnectDevice) }) { Text("Connect a device") }
            // Google Play and the App Store require it in the app, not on a website.
            TextButton(onClick = { confirmingDelete = true }, enabled = !deleting) {
                Text("Delete my account", color = MaterialTheme.colorScheme.error)
            }
            Text(
                "Deletes your account with us. Records of past orders and invoices stay with us, as the law asks.",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }

        else -> Column(modifier) {
            PlanLinks(app)
            BdSignIn(
                brand = BdSignInBrand(logo = brandLogo() ?: savedLogo, tagline = "Sign in to see your jobs, quotes and invoices."),
                backend = backend,
                onSignedIn = model::adopt,
                modifier = Modifier.weight(1f),
                // bd.oauthProviders (local.properties): which "Continue with …"
                // buttons to show. Unset or empty: email and password only.
                oauthProviders = BdOAuthProvider.parse(BuildConfig.BD_OAUTH_PROVIDERS),
            )
        }
    }
}

/** To the plans and the members' page, above the sign-in screen. */
@Composable
private fun PlanLinks(app: AppState) {
    Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), horizontalArrangement = Arrangement.End) {
        TextButton(onClick = { app.open(Route.Plans) }) { Text("Plans") }
        TextButton(onClick = { app.open(Route.Members) }) { Text("Members") }
    }
}

/** The app's `brand_logo` drawable, if it has one. Add yours to res/drawable. */
@SuppressLint("DiscouragedApi")
@Composable
private fun brandLogo(): Painter? {
    val context = LocalContext.current
    val id = remember { context.resources.getIdentifier("brand_logo", "drawable", context.packageName) }
    return if (id != 0) painterResource(id) else null
}
