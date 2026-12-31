import { type PlanPeriod, planPage } from '@businessdash/sdk/plans'
import { router, useFocusEffect } from 'expo-router'
import * as WebBrowser from 'expo-web-browser'
import { useCallback, useEffect, useRef, useState } from 'react'
import { AppState, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native'

import { getBdDev } from '@/bd/client'
import { portalFor, useCustomer } from '@/bd/customer'
import { paywallStore } from '@/bd/paywall'
import { useLoad } from '@/bd/useBd'
import { LoadState } from '@/components/LoadState'
import {
  HeldPlanBanner,
  PlanCards,
  PlanComparison,
  PlanPeriodPicker,
  PlansHeader,
  PlansNote,
  planStyles,
} from '@/components/plan-parts'
import { styles as ui } from '@/components/shop'
import { type PlanSummary, planSummary } from '@/shop/account'
import { boughtPlan, checkoutProblem, openPlanCheckout, PLANS_TEXT, PLANS_URL, sellsPlans } from '@/shop/plans'

/**
 * Whether customers can buy a plan here: `browser` opens checkout in the
 * browser, anything else doesn't sell them. Google Play and Apple limit selling
 * digital plans outside their own billing. On iOS, `browser` suits a copy you
 * hand out yourself, or one sold only in the US App Store. Check the store's
 * current rules before you turn it on.
 */
const SELLS = sellsPlans(process.env.EXPO_PUBLIC_BD_PLAN_CHECKOUT)

/**
 * The plans a customer can choose from, fed by Store, then Plans in Business
 * Dash. Until the first one is published it shows made-up ones, labelled as
 * samples, whose buttons do nothing. Laid out from `plan-parts.tsx`.
 */
export default function PlansScreen() {
  const { customer, refresh } = useCustomer()
  const [period, setPeriod] = useState<PlanPeriod>('month')
  const [held, setHeld] = useState<PlanSummary | null>(null)
  const [busyPlan, setBusyPlan] = useState<string | null>(null)
  // Checkout was opened, so "I've completed checkout" makes sense.
  const [awaiting, setAwaiting] = useState(false)
  const [note, setNote] = useState<string | null>(null)
  // The plan they had when checkout opened.
  const before = useRef<PlanSummary | null>(null)

  // With no keys there's nothing to ask for, so the samples show. A failed
  // call shows the error, never samples.
  const plans = useLoad(async () => (await getBdDev()?.subscriptions.listPlans())?.items ?? [], [])

  // They may have signed in or out since.
  useFocusEffect(useCallback(() => refresh(), []))

  const readHeld = useCallback(async (): Promise<PlanSummary | null | undefined> => {
    if (!customer) return null
    // Unreadable is not "no plan": undefined keeps what was known.
    const reply = await portalFor(customer)?.getSubscription().catch(() => undefined)
    return reply && planSummary(reply.subscription)
  }, [customer])

  useEffect(() => {
    let alive = true
    void readHeld().then((plan) => {
      if (alive && plan !== undefined) setHeld(plan)
    })
    return () => {
      alive = false
    }
  }, [readHeld])

  /** Reads their plan again; true once the payment shows. */
  const checkPayment = useCallback(async (): Promise<boolean> => {
    const now = await readHeld()
    if (now === undefined) return false
    setHeld(now)
    if (!boughtPlan(before.current, now)) return false
    setAwaiting(false)
    setNote(null)
    paywallStore.recheck()
    return true
  }, [readHeld])

  // Back from the browser: the payment may have gone through.
  useEffect(() => {
    if (!awaiting) return
    const listener = AppState.addEventListener('change', (state) => {
      if (state === 'active') void checkPayment()
    })
    return () => listener.remove()
  }, [awaiting, checkPayment])

  async function choose(planId: string, priceId: string) {
    const bd = getBdDev()
    if (!bd || !SELLS || busyPlan) return
    if (!customer) {
      router.dismissTo({ pathname: '/account', params: { next: '/plans' } })
      return
    }
    setBusyPlan(planId)
    setNote(null)
    before.current = held
    try {
      await openPlanCheckout(bd, {
        token: customer.token,
        planId,
        priceId,
        open: (url) => {
          setAwaiting(true)
          return WebBrowser.openAuthSessionAsync(url, PLANS_URL)
        },
      })
      setAwaiting(true)
      await checkPayment()
    } catch (error) {
      setAwaiting(false)
      setNote(checkoutProblem(error))
    } finally {
      setBusyPlan(null)
    }
  }

  if (plans.status !== 'loaded') {
    return (
      <View style={styles.screen}>
        <LoadState state={plans}>{() => null}</LoadState>
      </View>
    )
  }

  const page = planPage(plans.value, { period })
  const sells = page.isSample || SELLS
  return (
    <ScrollView style={styles.screen} contentContainerStyle={styles.content}>
      <PlansHeader sells={sells} />
      {held ? <HeldPlanBanner plan={held} /> : null}
      {page.isSample ? <PlansNote>{PLANS_TEXT.samples}</PlansNote> : null}
      {sells ? null : <PlansNote>{customer ? PLANS_TEXT.notSold : PLANS_TEXT.notSoldSignedOut}</PlansNote>}
      {sells && page.periods.length > 0 ? <PlanPeriodPicker periods={page.periods} onSelect={setPeriod} /> : null}
      <PlanCards
        plans={page.plans}
        isSample={page.isSample}
        sells={sells}
        signedIn={Boolean(customer)}
        busyPlan={busyPlan}
        // Undefined while we find out who's signed in.
        disabled={page.isSample || customer === undefined || busyPlan !== null}
        onChoose={(planId, priceId) => void choose(planId, priceId)}
      />
      {note ? (
        <Text accessibilityLiveRegion="polite" style={styles.note}>
          {note}
        </Text>
      ) : null}
      {awaiting ? (
        <Pressable
          accessibilityRole="button"
          style={[ui.ghostButton, planStyles.tall]}
          onPress={() => void checkPayment().then((paid) => !paid && setNote(PLANS_TEXT.notPaidYet))}
        >
          <Text style={ui.ghostButtonText}>I've completed checkout</Text>
        </Pressable>
      ) : null}
      {page.plans.length > 1 && page.comparison.length > 0 ? <PlanComparison page={page} /> : null}
    </ScrollView>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: '#fff' },
  content: { padding: 16, gap: 20, width: '100%', maxWidth: 1100, alignSelf: 'center' },
  note: { textAlign: 'center' },
})
