package app.bd

/** How often to show prices for. */
public enum class PlanPeriod(public val interval: String, public val label: String) {
    Month("month", "Monthly"),
    Year("year", "Yearly"),
}

/** One way to pay, written out. */
public data class PlanPriceView(
    /** Pass as `priceId` to [startPlanCheckout]. */
    val id: String,
    /** "Monthly", "Lifetime". */
    val label: String,
    /** "$49.00" */
    val amount: String,
    /** "/month", "/3 months", " once". Goes right after the amount. */
    val per: String,
    /** "50% off for 3 months, then $49.00/month", applied with no code. */
    val promotion: String?,
)

/** One plan, ready to show. */
public data class PlanView(
    val id: String,
    val name: String,
    val tagline: String?,
    val description: String?,
    val isFeatured: Boolean,
    /** "14-day free trial" */
    val trial: String?,
    /** "$5.00 per rep, at least 3" */
    val perPerson: String?,
    val price: PlanPriceView?,
    /** Ways to pay the Monthly / Yearly switch doesn't reach (lifetime). */
    val otherPrices: List<PlanPriceView>,
    val features: List<SubscriptionPlanFeature>,
)

/** One feature, and whether each plan (in order) has it. */
public data class PlanComparisonRow(val text: String, val included: List<Boolean>)

/** What a plans screen shows. The same rules as the JS SDK's `planPage`. */
public data class PlanPage(
    val plans: List<PlanView>,
    /** True for the made-up plans: say so, and don't open checkout. */
    val isSample: Boolean,
    val period: PlanPeriod,
    /** Whether there's anything for a Monthly / Yearly switch to switch. */
    val switches: Boolean,
    val comparison: List<PlanComparisonRow>,
) {
    public companion object {
        /**
         * From [subscriptionPlans]. With no plans published you get the made-up
         * ones. Only pass what BD answered: when the call fails, show the error,
         * or an outage would put made-up prices in front of customers.
         */
        public fun of(published: List<SubscriptionPlan>, period: PlanPeriod = PlanPeriod.Month): PlanPage {
            val source = published.ifEmpty { SAMPLE_PLANS }
            val prices = source.flatMap { it.prices }
            val switches = PlanPeriod.entries.all { each -> prices.any { it.isEvery(each) } }
            val shown = if (switches) period else PlanPeriod.Month
            val plans = source.map { it.view(shown, switches) }
            return PlanPage(
                plans = plans,
                isSample = published.isEmpty(),
                period = shown,
                switches = switches,
                comparison = plans.flatMap { plan -> plan.features.map { it.text } }.distinct().map { text ->
                    PlanComparisonRow(text, plans.map { plan -> plan.features.any { it.text == text } })
                },
            )
        }
    }
}

private fun SubscriptionPlanPrice.isEvery(period: PlanPeriod): Boolean =
    kind == "recurring" && interval == period.interval && intervalCount == 1

private fun SubscriptionPlanPrice.view() = PlanPriceView(
    id = id,
    label = label,
    amount = Money.cents(amountCents, currency),
    per = when {
        kind == "one_time" -> " once"
        intervalCount > 1 -> "/$intervalCount ${interval}s"
        else -> "/$interval"
    },
    promotion = promotion?.description,
)

private fun SubscriptionPlan.view(period: PlanPeriod, switches: Boolean): PlanView {
    val shown = prices.firstOrNull { it.isEvery(period) } ?: prices.firstOrNull { it.isDefault } ?: prices.firstOrNull()
    val others = prices.filter { price -> price != shown && !(switches && PlanPeriod.entries.any { price.isEvery(it) }) }
    return PlanView(
        id = id,
        name = name,
        tagline = tagline,
        description = description?.ifBlank { null },
        isFeatured = isFeatured,
        trial = trialDays?.takeIf { it > 0 }?.let { "$it-day free trial" },
        perPerson = perUnit?.let { unit ->
            val added = if (unit.basis == "added") "plus " else ""
            val least = if (unit.minimum > 1) ", at least ${unit.minimum}" else ""
            shown?.let { "$added${Money.cents(unit.amountCents, it.currency)} per ${unit.name}$least" }
        },
        price = shown?.view(),
        otherPrices = others.map { it.view() },
        features = features.ifEmpty { highlights.map { SubscriptionPlanFeature(it) } },
    )
}

private val PRO = listOf("10 users", "Core features", "Advanced reports", "Priority support")

/**
 * Made-up plans, the same in every starter. They go away by themselves when the
 * first plan is published in Business Dash (Store, then Plans).
 */
public val SAMPLE_PLANS: List<SubscriptionPlan> = listOf(
    SubscriptionPlan(
        id = "sample-starter",
        name = "Starter",
        tagline = "For trying things out",
        description = "The essentials for one person getting set up.",
        features = listOf("1 user", "Core features", "Email support").map { SubscriptionPlanFeature(it) },
        prices = listOf(
            samplePrice("starter-month", "Monthly", "month", 1900),
            samplePrice("starter-year", "Annual", "year", 19000),
        ),
    ),
    SubscriptionPlan(
        id = "sample-pro",
        name = "Pro",
        tagline = "For growing teams",
        description = "More room, more people and faster help.",
        isFeatured = true,
        trialDays = 14,
        features = PRO.map { SubscriptionPlanFeature(it) },
        prices = listOf(
            samplePrice("pro-month", "Monthly", "month", 4900),
            samplePrice("pro-year", "Annual", "year", 49000),
        ),
    ),
    SubscriptionPlan(
        id = "sample-lifetime",
        name = "Lifetime",
        tagline = "Pay once, keep it",
        description = "Everything in Pro with a single payment.",
        features = PRO.map { SubscriptionPlanFeature(it) },
        prices = listOf(samplePrice("lifetime-once", "Lifetime", null, 99900)),
    ),
)

private fun samplePrice(id: String, label: String, interval: String?, cents: Int) = SubscriptionPlanPrice(
    id = "sample-$id",
    label = label,
    kind = if (interval == null) "one_time" else "recurring",
    interval = interval,
    amountCents = cents,
    isDefault = interval != "year",
)

/** Whether this copy of the app may send a customer to web checkout for a plan. */
public enum class PlanCheckout {
    Browser,
    Off;

    public companion object {
        /** Only `browser` turns it on: a typo must not break a store's rules. */
        public fun parse(setting: String?): PlanCheckout =
            if (setting?.trim().equals("browser", ignoreCase = true)) Browser else Off
    }
}
