import type { PlanPage, PlanPeriod, PlanPriceView, PlanView } from '@businessdash/sdk/plans'
import { useState } from 'react'
import { Pressable, ScrollView, StyleSheet, Text, useWindowDimensions, View } from 'react-native'

import { shop, styles as ui, TAP } from '@/components/shop'
import type { PlanSummary } from '@/shop/account'

// The Plans screen's parts. `app/plans.tsx` lays them out; each takes plain
// values, so you can move, restyle, drop or replace any of them.

export function PlansHeader({ sells }: { sells: boolean }) {
  return (
    <View style={{ gap: 6 }}>
      <Text accessibilityRole="header" style={styles.title}>
        {sells ? 'Choose your plan' : 'Our plans'}
      </Text>
      <Text style={[ui.muted, { textAlign: 'center' }]}>
        {sells ? 'Payment is handled securely by Stripe.' : 'What each plan includes.'}
      </Text>
    </View>
  )
}

export function PlansNote({ children }: { children: string }) {
  return <Text style={styles.notice}>{children}</Text>
}

/** The plan the customer already has. */
export function HeldPlanBanner({ plan }: { plan: PlanSummary }) {
  return (
    <View style={[styles.card, styles.head]}>
      <View style={{ flex: 1, gap: 2 }}>
        <Text style={ui.sectionTitle}>Your plan: {plan.name}</Text>
        <Text style={ui.muted}>{plan.note}</Text>
      </View>
      <Badge text={plan.badge} strong={!plan.cancelPending} />
    </View>
  )
}

export function PlanPeriodPicker({
  periods,
  onSelect,
}: {
  periods: PlanPage['periods']
  onSelect: (period: PlanPeriod) => void
}) {
  return (
    <View accessibilityRole="radiogroup" accessibilityLabel="Show prices" style={styles.periods}>
      {periods.map(({ id, label, selected }) => (
        <Pressable
          key={id}
          accessibilityRole="radio"
          accessibilityState={{ checked: selected }}
          onPress={() => onSelect(id)}
          style={[styles.period, selected && { backgroundColor: shop.accent }]}
        >
          <Text style={[ui.ghostButtonText, selected && { color: '#fff' }]}>{label}</Text>
        </Pressable>
      ))}
    </View>
  )
}

const GAP = 16
const NARROWEST = 240

/** The cards: one column on a phone, up to three side by side when there's room. */
export function PlanCards({
  plans,
  isSample,
  sells,
  signedIn,
  busyPlan,
  disabled,
  onChoose,
}: {
  plans: PlanView[]
  isSample: boolean
  sells: boolean
  signedIn: boolean
  busyPlan: string | null
  disabled: boolean
  onChoose: (planId: string, priceId: string) => void
}) {
  const [width, setWidth] = useState(0)
  const { fontScale } = useWindowDimensions()
  const fit = Math.floor((width + GAP) / (NARROWEST * fontScale + GAP))
  const columns = Math.max(1, Math.min(fit, 3, plans.length))
  const cardWidth = Math.floor((width - GAP * (columns - 1)) / columns)
  return (
    <View style={styles.cards} onLayout={(event) => setWidth(event.nativeEvent.layout.width)}>
      {width > 0
        ? plans.map((plan) => (
            <View key={plan.id} style={{ width: cardWidth }}>
              <PlanCard
                plan={plan}
                isSample={isSample}
                sells={sells}
                signedIn={signedIn}
                busy={busyPlan === plan.id}
                disabled={disabled}
                onChoose={(priceId) => onChoose(plan.id, priceId)}
              />
            </View>
          ))
        : null}
    </View>
  )
}

export function PlanCard({
  plan,
  isSample,
  sells,
  signedIn,
  busy,
  disabled,
  onChoose,
}: {
  plan: PlanView
  isSample: boolean
  sells: boolean
  signedIn: boolean
  busy: boolean
  disabled: boolean
  onChoose: (priceId: string) => void
}) {
  const { price } = plan
  const small = price ? [plan.perPerson, price.promotion, plan.trial].filter((line) => line !== null) : []
  return (
    <View style={[styles.card, { flexGrow: 1 }, plan.isFeatured && styles.featured]}>
      <View style={[styles.wrap, { justifyContent: 'space-between' }]}>
        <Text accessibilityRole="header" style={styles.name}>
          {plan.name}
        </Text>
        {plan.isFeatured ? <Badge text="Most popular" strong /> : null}
      </View>
      {plan.tagline ? <Text style={{ color: shop.muted }}>{plan.tagline}</Text> : null}
      {sells && price ? (
        <View style={{ gap: 4 }}>
          <Text style={styles.price}>{price.amount + price.per}</Text>
          {small.map((line) => (
            <Text key={line} style={ui.muted}>
              {line}
            </Text>
          ))}
        </View>
      ) : null}
      {plan.description ? <Text>{plan.description}</Text> : null}
      {plan.features.map((feature) => (
        <View key={feature.text} style={styles.head}>
          <Text aria-hidden style={{ color: feature.comingSoon ? shop.muted : shop.accent, fontWeight: '700' }}>
            ✓
          </Text>
          <View style={[styles.wrap, { flex: 1 }]}>
            <Text style={{ flexShrink: 1, minWidth: 0, color: shop.text }}>{feature.text}</Text>
            {feature.comingSoon ? <Badge text="Coming soon" /> : null}
          </View>
        </View>
      ))}
      {sells && price ? (
        <Pressable
          accessibilityRole="button"
          accessibilityState={{ disabled, busy }}
          disabled={disabled}
          onPress={() => onChoose(price.id)}
          style={[ui.button, planStyles.tall, styles.buy, disabled && styles.off]}
        >
          <Text style={ui.buttonText}>
            {isSample ? 'Sample' : busy ? 'Opening checkout…' : signedIn ? `Choose ${plan.name}` : 'Sign in to choose'}
          </Text>
        </Pressable>
      ) : null}
      {sells
        ? plan.otherPrices.map((other) => (
            <OtherPrice key={other.id} price={other} signedIn={signedIn} disabled={disabled} onChoose={onChoose} />
          ))
        : null}
    </View>
  )
}

/** Another way to pay (lifetime), with its own button. */
function OtherPrice({
  price,
  signedIn,
  disabled,
  onChoose,
}: {
  price: PlanPriceView
  signedIn: boolean
  disabled: boolean
  onChoose: (priceId: string) => void
}) {
  return (
    <View style={styles.other}>
      <Text style={ui.ghostButtonText}>{`${price.label}: ${price.amount}${price.per}`}</Text>
      {price.promotion ? <Text style={ui.muted}>{price.promotion}</Text> : null}
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ disabled }}
        disabled={disabled}
        onPress={() => onChoose(price.id)}
        style={[ui.ghostButton, planStyles.tall, disabled && styles.off]}
      >
        <Text style={ui.ghostButtonText}>{`${signedIn ? 'Choose' : 'Sign in to choose'} ${price.label}`}</Text>
      </Pressable>
    </View>
  )
}

function Badge({ text, strong = false }: { text: string; strong?: boolean }) {
  return <Text style={[styles.badge, strong && styles.badgeStrong]}>{text}</Text>
}

const FEATURE_WIDTH = 150

/** What each plan includes. It scrolls sideways inside its card when the plans don't fit. */
export function PlanComparison({ page }: { page: Pick<PlanPage, 'plans' | 'comparison'> }) {
  const [width, setWidth] = useState(0)
  const { plans, comparison } = page
  // Larger text gets wider columns.
  const { fontScale } = useWindowDimensions()
  const feature = { width: Math.min(FEATURE_WIDTH * fontScale, 220) }
  const column = { width: Math.max(100 * fontScale, Math.floor((width - feature.width) / plans.length)), paddingHorizontal: 4 }
  return (
    <View style={styles.card}>
      <Text accessibilityRole="header" style={styles.name}>
        Compare plans
      </Text>
      <ScrollView horizontal onLayout={(event) => setWidth(event.nativeEvent.layout.width)}>
        <View>
          <View style={styles.tableRow}>
            <Text style={[styles.feature, feature, styles.tableHead]}>Feature</Text>
            {plans.map((plan) => (
              <Text key={plan.id} style={[styles.tableHead, { textAlign: 'center' }, column]}>
                {plan.name}
              </Text>
            ))}
          </View>
          {comparison.map(({ text, included }) => (
            <View key={text} style={[styles.tableRow, styles.line]}>
              <Text style={[styles.feature, feature]}>{text}</Text>
              {plans.map((plan, i) => {
                // The plan lists it, but customers don't have it yet.
                const soon = plan.features.some((listed) => listed.text === text && listed.comingSoon)
                return (
                  <Text
                    key={plan.id}
                    accessibilityLabel={`${soon ? 'Coming soon to' : included[i] ? 'Included in' : 'Not in'} ${plan.name}`}
                    style={[styles.mark, included[i] && !soon && { color: shop.accent }, soon && { fontSize: 12 }, column]}
                  >
                    {soon ? 'Coming soon' : included[i] ? '✓' : '–'}
                  </Text>
                )
              })}
            </View>
          ))}
        </View>
      </ScrollView>
    </View>
  )
}

/** A button tall enough for a thumb. */
export const planStyles = StyleSheet.create({ tall: { minHeight: 48, justifyContent: 'center' } })

const styles = StyleSheet.create({
  title: { fontSize: 26, fontWeight: '800', color: shop.text, textAlign: 'center' },
  notice: { padding: 14, borderRadius: 12, overflow: 'hidden', backgroundColor: shop.accentSoft, color: shop.text },
  periods: {
    flexDirection: 'row',
    alignSelf: 'center',
    borderWidth: 1,
    borderColor: shop.border,
    borderRadius: 999,
    padding: 3,
  },
  period: { minHeight: TAP, justifyContent: 'center', paddingHorizontal: 22, borderRadius: 999 },
  cards: { flexDirection: 'row', flexWrap: 'wrap', gap: GAP },
  card: { gap: 12, padding: 18, borderWidth: 1, borderColor: shop.border, borderRadius: 14, backgroundColor: '#fff' },
  featured: { borderWidth: 2, borderColor: shop.accent },
  head: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  /** A badge goes under a long name instead of squeezing it. */
  wrap: { minWidth: 0, flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', columnGap: 8, rowGap: 4 },
  name: { flexShrink: 1, minWidth: 0, fontSize: 20, fontWeight: '700', color: shop.text },
  price: { fontSize: 22, fontWeight: '800', color: shop.text },
  buy: { marginTop: 'auto' },
  off: { opacity: 0.5 },
  other: { gap: 8, paddingTop: 12, borderTopWidth: 1, borderTopColor: shop.border },
  badge: {
    fontSize: 12,
    fontWeight: '600',
    color: shop.muted,
    backgroundColor: shop.soft,
    paddingHorizontal: 10,
    paddingVertical: 4,
    borderRadius: 999,
    overflow: 'hidden',
  },
  badgeStrong: { color: shop.accent, backgroundColor: shop.accentSoft },
  tableRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10 },
  tableHead: { fontWeight: '700', color: shop.text },
  feature: { paddingRight: 8, color: shop.text },
  mark: { textAlign: 'center', color: shop.muted },
  line: { borderTopWidth: 1, borderTopColor: shop.border },
})
