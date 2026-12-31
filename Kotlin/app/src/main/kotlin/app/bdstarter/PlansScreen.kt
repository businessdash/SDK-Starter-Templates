package app.bdstarter

import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.bd.BdHttpException
import app.bd.PlanCheckout
import app.bd.PlanPage
import app.bd.PlanPeriod
import app.bd.PlanSummary
import app.bd.SubscriptionPlan
import app.bd.portal
import app.bd.startPlanCheckout
import app.bd.subscriptionPlans
import kotlinx.coroutines.launch

/** The plans on sale, the customer's own, and the hand-off to Stripe for one. */
class PlansModel(private val app: AppState) {
    /** Null while loading, and when it failed ([failure]). Empty shows the made-up plans. */
    var published by mutableStateOf<List<SubscriptionPlan>?>(null)
        private set
    var failure by mutableStateOf<Throwable?>(null)
        private set

    /** The plan the signed-in customer has now. */
    var held by mutableStateOf<PlanSummary?>(null)
        private set
    var busyPlanId by mutableStateOf<String?>(null)
        private set

    /** Checkout is open in the browser, so "I've completed checkout" makes sense. */
    var awaitingPayment by mutableStateOf(false)
        private set
    var note by mutableStateOf<String?>(null)
        private set

    suspend fun load() {
        failure = null
        val client = app.client
        if (client == null) {
            published = emptyList()
            return
        }
        bdCall { client.subscriptionPlans() }
            .onSuccess { published = it }
            .onFailure {
                published = null
                failure = it
            }
    }

    /** Another customer, or nobody: forget the last one's plan. */
    suspend fun customerChanged() {
        held = null
        awaitingPayment = false
        note = null
        refreshHeld()
    }

    suspend fun refreshHeld() {
        val client = app.client ?: return
        val token = app.sessionToken ?: return
        // Unreadable is not "no plan": keep what was known.
        val reply = bdCall { client.portal(token).subscription() }.getOrNull() ?: return
        if (token != app.sessionToken) return
        val now = PlanSummary.from(reply)
        if (awaitingPayment && now != null && now != held) {
            awaitingPayment = false
            note = null
            app.planBought()
        }
        held = now
    }

    /** The customer says they've paid. BD decides, never the app. */
    suspend fun checkPayment() {
        refreshHeld()
        if (awaitingPayment) note = "We don't see your payment yet. It can take a minute, so please check again shortly."
    }

    /** Stripe's page to open, or null with the reason in [note]. */
    suspend fun startCheckout(planId: String, priceId: String): String? {
        val client = app.client ?: return null
        val token = app.sessionToken ?: return null
        // The made-up plans can't be bought, whatever a button says.
        if (published.isNullOrEmpty() || app.planCheckout != PlanCheckout.Browser || busyPlanId != null) return null
        busyPlanId = planId
        note = null
        return try {
            val session = bdCall { client.startPlanCheckout(planId, priceId, app.planSuccessUrl, app.planCancelUrl, token) }
            session.exceptionOrNull()?.let {
                note = if (it is BdHttpException && it.status == 401) {
                    "Your sign-in has expired. Sign in again to choose a plan."
                } else {
                    // A plan already held, a price just withdrawn: BD says why.
                    bdProblem(it, CHECKOUT_FAILED)
                }
            }
            session.getOrNull()?.stripeUrl.also { awaitingPayment = it != null }
        } finally {
            busyPlanId = null
        }
    }

    fun checkoutDidNotOpen() {
        awaitingPayment = false
        note = CHECKOUT_FAILED
    }

    private companion object {
        const val CHECKOUT_FAILED = "We couldn't start checkout. Please try again."
    }
}

/**
 * The plans a customer can choose from, fed by Store, then Plans in Business
 * Dash. Until the first one is published it shows made-up ones, labelled as
 * samples, whose buttons do nothing.
 *
 * It's laid out from the parts in PlanParts.kt. Payment happens on Stripe's
 * page in the browser, and only when `bd.planCheckout` allows it.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PlansScreen() {
    val app = LocalApp.current
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val model = remember(app) { PlansModel(app) }
    var period by rememberSaveable { mutableStateOf(PlanPeriod.Month) }
    var attempt by remember { mutableIntStateOf(0) }

    LaunchedEffect(model, attempt) { model.load() }
    LaunchedEffect(model, app.sessionToken) { model.customerChanged() }
    // Back from the browser: the payment may have gone through.
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) {
        if (model.awaitingPayment) scope.launch { model.refreshHeld() }
    }

    fun choose(planId: String, priceId: String) {
        if (!app.signedIn) {
            app.signInFor(Route.Plans)
            return
        }
        scope.launch {
            val url = model.startCheckout(planId, priceId) ?: return@launch
            try {
                context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
            } catch (_: ActivityNotFoundException) {
                model.checkoutDidNotOpen()
            }
        }
    }

    Scaffold(topBar = { TopAppBar(title = { Text("Plans") }, navigationIcon = { BackButton() }) }) { padding ->
        val published = model.published
        val failure = model.failure
        if (published == null) {
            if (failure == null) {
                Loading(Modifier.padding(padding))
            } else {
                Notice(loadProblem(failure, "plans"), Modifier.padding(padding)) {
                    TextButton(onClick = { attempt++ }) { Text("Try again") }
                }
            }
            return@Scaffold
        }
        val page = remember(published, period) { PlanPage.of(published, period) }
        val sells = page.isSample || app.planCheckout == PlanCheckout.Browser
        Column(
            Modifier.padding(padding).fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Column(
                Modifier.widthIn(max = 1100.dp).fillMaxWidth(),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(20.dp),
            ) {
                PlansHeader(sells)
                model.held?.let { HeldPlanBanner(it) }
                if (page.isSample) SamplePlansNotice()
                if (!sells) PlansNotSoldHere(signedIn = app.signedIn)
                if (sells && page.switches) PlanPeriodPicker(page.period) { period = it }
                PlanCards(page, sells, app.signedIn, model.busyPlanId, ::choose)
                model.note?.let { Text(it, textAlign = TextAlign.Center) }
                if (model.awaitingPayment) {
                    OutlinedButton(onClick = { scope.launch { model.checkPayment() } }) { Text("I've completed checkout") }
                }
                if (page.plans.size > 1 && page.comparison.isNotEmpty()) PlanComparison(page)
            }
        }
    }
}
