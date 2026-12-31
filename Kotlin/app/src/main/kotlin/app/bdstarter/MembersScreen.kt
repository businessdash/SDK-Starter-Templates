package app.bdstarter

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp

/**
 * A screen for customers with a plan. `null` lets any plan in; put a plan's key
 * there ("pro") to ask for that one.
 *
 * These words ship inside the app, so they aren't secret. Load anything private
 * from a server that checks the customer's plan.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MembersScreen() {
    val access = rememberPaywall(null)
    Scaffold(topBar = { TopAppBar(title = { Text("Members") }, navigationIcon = { BackButton() }) }) { padding ->
        Column(Modifier.padding(padding).fillMaxSize().verticalScroll(rememberScrollState()).pageWidth()) {
            Paywall(access, Route.Members) {
                Column(Modifier.padding(24.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Text("Welcome, member", style = MaterialTheme.typography.headlineSmall)
                    Text("This page is only for customers with a plan.")
                    Text("To change what's here, or which plan opens it, edit MembersScreen.kt.")
                }
            }
        }
    }
}
