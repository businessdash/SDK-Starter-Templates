package app.bdstarter

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.Button
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.bd.PlanPage
import app.bd.PlanPeriod
import app.bd.PlanPriceView
import app.bd.PlanSummary
import app.bd.PlanView
import app.bd.SubscriptionPlanFeature

// The Plans screen's parts. PlansScreen lays them out; each takes plain values,
// so you can move, restyle, drop or replace any of them. What a plan's price and
// features read comes from Plans.kt in `:bd`.

@Composable
fun PlansHeader(sells: Boolean) {
    Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Text(
            if (sells) "Choose your plan" else "Our plans",
            style = MaterialTheme.typography.headlineMedium,
            textAlign = TextAlign.Center,
            modifier = Modifier.semantics { heading() },
        )
        Text(
            if (sells) "Payment is handled securely by Stripe." else "What each plan includes.",
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = TextAlign.Center,
        )
    }
}

@Composable
fun SamplePlansNotice() {
    PlansNote("These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.")
}

/** This copy of the app doesn't sell plans. No price, no link, and nowhere else to buy one: the app stores' rules. */
@Composable
fun PlansNotSoldHere(signedIn: Boolean) {
    PlansNote(
        if (signedIn) "Plans can't be bought in this app." else "Plans can't be bought in this app. Already have one? Sign in from the Account tab to use it here.",
    )
}

@Composable
private fun PlansNote(text: String) {
    Surface(color = MaterialTheme.colorScheme.secondaryContainer, shape = RoundedCornerShape(12.dp)) {
        Text(text, Modifier.padding(14.dp), style = MaterialTheme.typography.bodyMedium)
    }
}

/** The plan the customer already has. */
@Composable
fun HeldPlanBanner(plan: PlanSummary) {
    OutlinedCard(Modifier.fillMaxWidth()) {
        Row(Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text("Your plan: ${plan.name}", style = MaterialTheme.typography.titleMedium)
                Text(plan.note, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            PlanBadge(plan.badge, strong = !plan.cancelPending)
        }
    }
}

@Composable
fun PlanPeriodPicker(period: PlanPeriod, onSelect: (PlanPeriod) -> Unit) {
    SingleChoiceSegmentedButtonRow(Modifier.widthIn(max = 320.dp).fillMaxWidth()) {
        PlanPeriod.entries.forEachIndexed { index, each ->
            SegmentedButton(
                selected = each == period,
                onClick = { onSelect(each) },
                shape = SegmentedButtonDefaults.itemShape(index, PlanPeriod.entries.size),
                label = { Text(each.label) },
            )
        }
    }
}

/** The cards: one column on a phone, up to three side by side when there's room, each row at one height. */
@Composable
fun PlanCards(
    page: PlanPage,
    sells: Boolean,
    signedIn: Boolean,
    busyPlanId: String?,
    onChoose: (planId: String, priceId: String) -> Unit,
) {
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val columns = ((maxWidth + 16.dp) / (250.dp * LocalDensity.current.fontScale + 16.dp)).toInt().coerceIn(1, minOf(3, page.plans.size))
        Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
            for (row in page.plans.chunked(columns)) {
                Row(Modifier.fillMaxWidth().height(IntrinsicSize.Min), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                    for (plan in row) {
                        PlanCard(
                            plan = plan,
                            isSample = page.isSample,
                            sells = sells,
                            signedIn = signedIn,
                            busy = busyPlanId == plan.id,
                            enabled = !page.isSample && busyPlanId == null,
                            modifier = Modifier.weight(1f).fillMaxHeight(),
                        ) { onChoose(plan.id, it) }
                    }
                    // A short last row keeps its cards the same width as the others.
                    repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                }
            }
        }
    }
}

@Composable
fun PlanCard(
    plan: PlanView,
    isSample: Boolean,
    sells: Boolean,
    signedIn: Boolean,
    busy: Boolean,
    enabled: Boolean,
    modifier: Modifier = Modifier,
    onChoose: (priceId: String) -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    val edge = if (plan.isFeatured) BorderStroke(2.dp, colors.primary) else BorderStroke(1.dp, colors.outlineVariant)
    OutlinedCard(modifier, border = edge) {
        Column(Modifier.fillMaxHeight().padding(20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            // The badge goes under the name, so a long name has the whole line.
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(plan.name, style = MaterialTheme.typography.titleLarge, modifier = Modifier.semantics { heading() })
                if (plan.isFeatured) PlanBadge("Most popular", strong = true)
            }
            plan.tagline?.let { Text(it, color = colors.onSurfaceVariant) }
            if (sells) plan.price?.let { PlanPriceText(it, plan.perPerson, plan.trial) }
            plan.description?.let { Text(it, style = MaterialTheme.typography.bodyMedium) }
            for (feature in plan.features) PlanFeatureRow(feature)
            if (!sells) return@Column
            Spacer(Modifier.weight(1f))
            plan.price?.let { price ->
                Button(onClick = { onChoose(price.id) }, enabled = enabled, modifier = Modifier.fillMaxWidth()) {
                    Text(
                        when {
                            isSample -> "Sample"
                            busy -> "Opening checkout…"
                            !signedIn -> "Sign in to choose"
                            else -> "Choose ${plan.name}"
                        },
                        textAlign = TextAlign.Center,
                    )
                }
            }
            for (other in plan.otherPrices) {
                HorizontalDivider()
                Text("${other.label}: ${other.amount}${other.per}", style = MaterialTheme.typography.titleSmall)
                other.promotion?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = colors.onSurfaceVariant) }
                OutlinedButton(onClick = { onChoose(other.id) }, enabled = enabled, modifier = Modifier.fillMaxWidth()) {
                    Text(
                        if (signedIn || isSample) "Choose ${other.label}" else "Sign in to choose ${other.label}",
                        textAlign = TextAlign.Center,
                    )
                }
            }
        }
    }
}

@Composable
private fun PlanPriceText(price: PlanPriceView, perPerson: String?, trial: String?) {
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Text(price.amount + price.per, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
        for (line in listOfNotNull(perPerson, price.promotion, trial)) {
            Text(line, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun PlanFeatureRow(feature: SubscriptionPlanFeature) {
    val colors = MaterialTheme.colorScheme
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Icon(
            Icons.Filled.Check,
            contentDescription = null,
            tint = if (feature.comingSoon) colors.outline else colors.primary,
            modifier = Modifier.size(18.dp),
        )
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(feature.text, style = MaterialTheme.typography.bodyMedium)
            if (feature.comingSoon) PlanBadge("Coming soon", strong = false)
        }
    }
}

@Composable
private fun PlanBadge(text: String, strong: Boolean) {
    val colors = MaterialTheme.colorScheme
    Text(
        text,
        style = MaterialTheme.typography.labelMedium,
        color = if (strong) colors.onPrimaryContainer else colors.onSurfaceVariant,
        modifier = Modifier
            .background(if (strong) colors.primaryContainer else colors.surfaceVariant, CircleShape)
            .padding(horizontal = 10.dp, vertical = 4.dp),
    )
}

/** What each plan includes, side by side. It scrolls sideways inside its card when the plans don't fit. */
@Composable
fun PlanComparison(page: PlanPage) {
    OutlinedCard(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text("Compare plans", style = MaterialTheme.typography.titleLarge, modifier = Modifier.semantics { heading() })
            BoxWithConstraints(Modifier.fillMaxWidth()) {
                // Wide enough for every plan, never narrower than the card, and wider for larger text.
                val scale = LocalDensity.current.fontScale
                val first = minOf(150.dp * scale, 220.dp)
                val cell = maxOf(100.dp * scale, (maxWidth - first) / page.plans.size)
                Column(Modifier.horizontalScroll(rememberScrollState())) {
                    Row(Modifier.padding(vertical = 10.dp)) {
                        Text("Feature", Modifier.width(first), style = MaterialTheme.typography.titleSmall)
                        for (plan in page.plans) {
                            Text(plan.name, Modifier.width(cell).padding(horizontal = 4.dp), style = MaterialTheme.typography.titleSmall, textAlign = TextAlign.Center)
                        }
                    }
                    for (row in page.comparison) {
                        HorizontalDivider(Modifier.width(first + cell * page.plans.size))
                        Row(Modifier.padding(vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                            Text(row.text, Modifier.width(first).padding(end = 8.dp), style = MaterialTheme.typography.bodyMedium)
                            page.plans.zip(row.included) { plan, has ->
                                // The plan lists it, but customers don't have it yet.
                                val soon = plan.features.any { it.text == row.text && it.comingSoon }
                                Text(
                                    if (soon) "Coming soon" else if (has) "✓" else "–",
                                    style = if (soon) MaterialTheme.typography.labelMedium else LocalTextStyle.current,
                                    color = if (has && !soon) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                                    textAlign = TextAlign.Center,
                                    modifier = Modifier.width(cell).padding(horizontal = 4.dp).clearAndSetSemantics {
                                        contentDescription = when {
                                            soon -> "Coming soon to ${plan.name}"
                                            has -> "Included in ${plan.name}"
                                            else -> "Not in ${plan.name}"
                                        }
                                    },
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}
