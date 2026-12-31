package app.bdstarter

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import app.bd.AccountText
import app.bd.BdClient
import app.bd.CustomerJob
import app.bd.CustomerWork
import app.bd.PlanChange
import app.bd.PlanSummary
import app.bd.portal
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonElement

// The Account screen's parts. AccountScreen lays them out; each takes plain
// values, so you can move, restyle, drop or replace any of them. The rules and
// the words are CustomerAccount.kt in `:bd`.

/**
 * One signed-in customer's jobs and plan. AccountViewModel keeps it while they
 * stay signed in, so what they just did to their plan outlasts a tab change.
 */
class AccountDashboard(client: BdClient, token: String) {
    private val portal = client.portal(token)
    private var subscription by mutableStateOf<JsonElement?>(null)
    private var planChange by mutableStateOf<PlanChange?>(null)

    /** Null while loading, and when it failed ([workFailed]). */
    var work by mutableStateOf<CustomerWork?>(null)
        private set
    var workFailed by mutableStateOf(false)
        private set
    var changingPlan by mutableStateOf(false)
        private set
    var planProblem by mutableStateOf<String?>(null)
        private set

    /** Null without a plan, and when the plan can't be read. */
    val plan: PlanSummary? get() = PlanSummary.from(subscription, planChange)

    /** False while it loads, and with no plan and none on sale. */
    val showsPlan: Boolean get() = PlanSummary.isShown(subscription, planProblem)

    suspend fun load() = coroutineScope {
        launch {
            bdCall { CustomerWork.from(portal.work()) }
                .onSuccess {
                    work = it
                    workFailed = false
                }
                .onFailure {
                    work = null
                    workFailed = true
                }
        }
        launch {
            subscription = bdCall { portal.subscription() }.getOrNull()
        }
        Unit
    }

    /** Cancels at the end of the paid period, or takes a pending cancel back. */
    suspend fun changePlan() {
        val held = plan ?: return
        if (!held.canChange || changingPlan) return
        changingPlan = true
        planProblem = null
        try {
            bdCall { if (held.cancelPending) portal.resumeSubscription() else portal.cancelSubscription() }
                .onSuccess { planChange = if (held.cancelPending) PlanChange.Resumed else PlanChange.Cancelled }
                .onFailure { planProblem = AccountText.PLAN_FAILED }
        } finally {
            changingPlan = false
        }
    }
}

/** The customer's plan, then their current and past jobs. */
@Composable
fun AccountDashboardView(dashboard: AccountDashboard, modifier: Modifier = Modifier) {
    val scope = rememberCoroutineScope()
    // Again when they buy a plan on the Plans screen, which opens over this one.
    LaunchedEffect(dashboard, LocalApp.current.plansBought) { dashboard.load() }
    Column(modifier, verticalArrangement = Arrangement.spacedBy(24.dp)) {
        if (dashboard.showsPlan) {
            PlanSection(
                plan = dashboard.plan,
                changing = dashboard.changingPlan,
                problem = dashboard.planProblem,
                onChange = { scope.launch { dashboard.changePlan() } },
            )
        }
        JobsSection(dashboard.work, dashboard.workFailed)
    }
}

/** The customer's plan, with Cancel, or Keep my plan while a cancel is pending. */
@Composable
fun PlanSection(plan: PlanSummary?, changing: Boolean, problem: String?, onChange: () -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text("Your plan", style = MaterialTheme.typography.titleMedium)
        OutlinedCard(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (plan != null) {
                    TitleAndBadge(plan.name, plan.badge, active = !plan.cancelPending)
                    Text(plan.note, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    if (plan.canChange) OutlinedButton(onClick = onChange, enabled = !changing) { Text(plan.action) }
                } else {
                    Text(AccountText.NO_PLAN)
                }
                problem?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        }
    }
}

/** Current jobs, then past ones; or why there are none to show. */
@Composable
fun JobsSection(work: CustomerWork?, failed: Boolean) {
    when {
        failed -> Text(AccountText.JOBS_FAILED)
        work == null -> CircularProgressIndicator()
        work.unlinked -> Text(AccountText.UNLINKED)
        work.jobs.isEmpty() -> Text(AccountText.NO_JOBS)
        else -> {
            JobList("Current jobs", work.currentJobs)
            JobList("Past jobs", work.pastJobs)
        }
    }
}

@Composable
private fun JobList(title: String, jobs: List<CustomerJob>) {
    if (jobs.isEmpty()) return
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(title, style = MaterialTheme.typography.titleMedium)
        // Keyed, so a review being written stays with its job.
        for (job in jobs) key(job.id) { JobCard(job) }
    }
}

/** One job: its name and badge, where it stands, and a way to review it. */
@Composable
fun JobCard(job: CustomerJob, modifier: Modifier = Modifier) {
    OutlinedCard(modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            TitleAndBadge(job.title, job.badge, active = !job.isPast)
            Text(job.details, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            ReviewWriter(jobId = job.id)
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun TitleAndBadge(title: String, badge: String, active: Boolean) {
    val colors = MaterialTheme.colorScheme
    // A long title takes the whole line and the badge goes under it.
    FlowRow(
        Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        Text(title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.align(Alignment.CenterVertically).padding(end = 8.dp))
        Text(
            badge,
            style = MaterialTheme.typography.labelMedium,
            color = if (active) colors.onPrimaryContainer else colors.onSurfaceVariant,
            modifier = Modifier
                .background(if (active) colors.primaryContainer else colors.surfaceVariant, CircleShape)
                .padding(horizontal = 10.dp, vertical = 4.dp),
        )
    }
}
