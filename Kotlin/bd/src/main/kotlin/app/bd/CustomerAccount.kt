package app.bd

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull

/**
 * The words the Account screen shows, and how a job and a plan read. The same
 * rules and words as every BD starter's account page.
 */
public object AccountText {
    public const val INTRO: String = "Your jobs, quotes, and invoices live here."
    public const val UNLINKED: String =
        "We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here."
    public const val NO_JOBS: String = "You don't have any jobs yet."
    public const val JOBS_FAILED: String = "We couldn't load your jobs just now. Please try again in a minute."
    public const val NO_PLAN: String = "You don't have a plan yet."
    public const val PLAN_FAILED: String = "We couldn't change your plan. Please try again."
    public const val REVIEW_SENT: String = "Thanks! Your review was submitted and will appear once it's approved."

    /** "Welcome back, Ada.", or what the screen is for when BD has no name. */
    public fun greeting(firstName: String?): String =
        firstName?.trim()?.takeIf { it.isNotEmpty() }?.let { "Welcome back, $it." } ?: INTRO

    /** "Sep 3, 2026" (in UTC), or null without a date. */
    public fun date(iso: String?): String? = PostHtml.formatDate(iso, short = true).ifEmpty { null }

    /** "in_progress" reads "In Progress". */
    public fun status(status: String?): String =
        status.orEmpty().split('_', '-', ' ').filter { it.isNotEmpty() }
            .joinToString(" ") { word -> word.replaceFirstChar { it.uppercaseChar() } }
}

/** One of the customer's jobs. */
public data class CustomerJob(
    val id: String,
    val name: String? = null,
    val status: String? = null,
    val startDate: String? = null,
    val dueDate: String? = null,
    val statusCompletedAt: String? = null,
) {
    /** Done jobs have the day they were completed. */
    public val isPast: Boolean get() = !statusCompletedAt.isNullOrEmpty()

    public val title: String get() = name?.trim()?.takeIf { it.isNotEmpty() } ?: "Service job"

    public val badge: String get() = if (isPast) "Completed" else "In progress"

    /** "Scheduled · Started Sep 3, 2026 · Due Sep 10, 2026". */
    public val details: String
        get() {
            val done = AccountText.date(statusCompletedAt)
            val started = AccountText.date(startDate)
            return listOfNotNull(
                AccountText.status(status).ifEmpty { null },
                done?.let { "Completed $it" } ?: started?.let { "Started $it" },
                if (isPast) null else AccountText.date(dueDate)?.let { "Due $it" },
            ).joinToString(" · ")
        }
}

/** The jobs in the portal's work feed ([PortalResource.work]). */
public data class CustomerWork(
    /** The sign-in's email matches no customer of this business yet. */
    val unlinked: Boolean,
    val jobs: List<CustomerJob>,
) {
    public val currentJobs: List<CustomerJob> get() = jobs.filterNot { it.isPast }
    public val pastJobs: List<CustomerJob> get() = jobs.filter { it.isPast }

    public companion object {
        public fun from(work: JsonElement): CustomerWork = CustomerWork(
            unlinked = work.flag("unlinked"),
            jobs = (work.path("jobs") as? JsonArray).orEmpty().mapNotNull { job ->
                CustomerJob(
                    id = job.string("id") ?: return@mapNotNull null,
                    name = job.string("name"),
                    status = job.string("status"),
                    startDate = job.string("startDate"),
                    dueDate = job.string("dueDate"),
                    statusCompletedAt = job.string("statusCompletedAt"),
                )
            },
        )
    }
}

/**
 * What the customer last did to their plan. It wins over the stored status,
 * which lags until the payment provider confirms.
 */
public enum class PlanChange { Cancelled, Resumed }

/** The customer's plan, ready to show. */
public data class PlanSummary(
    val name: String,
    val cancelPending: Boolean,
    /** What happens next: "Renews Sep 3, 2026." */
    val note: String,
    /** False for a plan bought for good: there's nothing to cancel. */
    val canChange: Boolean,
) {
    public val badge: String get() = if (cancelPending) "Cancelled" else "Active"
    public val action: String get() = if (cancelPending) "Keep my plan" else "Cancel plan"

    public companion object {
        /**
         * Whether "Your plan" has something to say: a plan they hold, plans on
         * sale, or a change that failed. A reply that couldn't be read (null) says
         * nothing: "You don't have a plan yet." could be untrue.
         */
        public fun isShown(reply: JsonElement?, problem: String? = null): Boolean =
            from(reply) != null || !(reply.path("offerings") as? JsonArray).isNullOrEmpty() || problem != null

        /**
         * From [PortalResource.subscription]; null without a plan they have
         * access to. `hasAccess` decides, never `status`: a cancelled plan
         * keeps its access until the paid period ends.
         */
        public fun from(reply: JsonElement?, change: PlanChange? = null): PlanSummary? {
            val plan = reply.path("subscription") ?: return null
            if (!plan.flag("hasAccess")) return null
            val name = plan.string("plan", "name") ?: "Subscription"
            if (plan.string("type") == "lifetime") {
                return PlanSummary(name, cancelPending = false, note = "Yours for good. Nothing renews.", canChange = false)
            }
            val pending = change?.let { it == PlanChange.Cancelled } ?: plan.flag("cancelledButActive")
            val until = AccountText.date(plan.string("expiresAt"))
            val note = when {
                pending -> "It won't renew. You keep everything${until?.let { " until $it" }.orEmpty()}."
                until != null -> "Renews $until."
                else -> "Renews automatically."
            }
            return PlanSummary(name, pending, note, canChange = true)
        }
    }
}

private fun JsonElement?.flag(key: String): Boolean = (path(key) as? JsonPrimitive)?.booleanOrNull == true
