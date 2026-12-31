package app.bdstarter

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.bd.PaywallAccess
import app.bd.PaywallBlock

/**
 * Whether the customer has [name]: a plan's key, an unlock's name, or null for
 * any plan. Null until the first answer. Every screen that asks shares one.
 *
 * ```kotlin
 * val access = rememberPaywall("pro")
 * Paywall(access, Route.Members) { Report() }
 * ```
 */
@Composable
fun rememberPaywall(name: String?): PaywallAccess? {
    val app = LocalApp.current
    val answers by app.paywall.answers.collectAsState()
    LaunchedEffect(app, name, app.sessionToken) { app.paywall.check(name) }
    return answers[name]
}

/**
 * [content] for customers who may see it, and for everyone else why not and what
 * to do about it. [route] is the screen to come back to after signing in.
 *
 * It only decides what to draw. Anything built into the app can be read by
 * whoever has the phone, so load private content from a server that checks.
 */
@Composable
fun Paywall(access: PaywallAccess?, route: Route, modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    when (access) {
        PaywallAccess.Allowed -> content()
        is PaywallAccess.Blocked -> PaywallNotice(access.reason, route, modifier)
        null -> Box(modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) { CircularProgressIndicator() }
    }
}

@Composable
fun PaywallNotice(reason: PaywallBlock, route: Route, modifier: Modifier = Modifier) {
    val app = LocalApp.current
    Column(
        modifier.fillMaxWidth().padding(24.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Text(
            reason.title,
            style = MaterialTheme.typography.titleLarge,
            textAlign = TextAlign.Center,
            modifier = Modifier.semantics { heading() },
        )
        Text(reason.body, textAlign = TextAlign.Center)
        Button(
            onClick = {
                when (reason) {
                    PaywallBlock.SignIn -> app.signInFor(route)
                    PaywallBlock.Upgrade -> app.open(Route.Plans)
                    PaywallBlock.Unavailable -> app.paywall.recheck()
                }
            },
        ) { Text(reason.action) }
    }
}
