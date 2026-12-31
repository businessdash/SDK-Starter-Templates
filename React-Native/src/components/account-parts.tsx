import { useFocusEffect } from 'expo-router'
import { useCallback, useRef, useState } from 'react'
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native'

import { type Customer, portalFor } from '@/bd/customer'
import { ReviewWriter } from '@/components/review-parts'
import { shop, styles as ui } from '@/components/shop'
import {
  ACCOUNT_TEXT,
  type AccountJob,
  type AccountPlanReply,
  describeJob,
  isPastJob,
  type PlanChange,
  type PlanSummary,
  planSummary,
  showsPlan,
  splitJobs,
} from '@/shop/account'

// The Account screen's parts. `app/(tabs)/account.tsx` lays them out; the
// sections and cards take plain values, so you can move, restyle, drop or
// replace any of them. The rules and the words are `src/shop/account.ts`.

type Work = { unlinked: boolean; jobs: AccountJob[] }

/**
 * The signed-in customer's plan, then their current and past jobs, read again
 * each time the tab opens. Give it the session token as its `key`, so another
 * customer's account starts empty.
 */
export function AccountDashboard({ customer }: { customer: Customer }) {
  const [work, setWork] = useState<Work | 'failed' | null>(null)
  // Null while loading, and when it can't be read.
  const [reply, setReply] = useState<AccountPlanReply | null>(null)
  const [change, setChange] = useState<PlanChange | null>(null)
  const [changing, setChanging] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)
  const current = useRef(customer)
  current.current = customer

  useFocusEffect(
    useCallback(() => {
      const portal = portalFor(current.current)
      let alive = true
      if (!portal) {
        setWork('failed')
        setReply(null)
        return
      }
      portal.getWork().then(
        (loaded) => alive && setWork(loaded),
        () => alive && setWork('failed'),
      )
      portal.getSubscription().then(
        (loaded) => alive && setReply(loaded),
        () => alive && setReply(null),
      )
      return () => {
        alive = false
      }
    }, []),
  )

  const plan = planSummary(reply?.subscription, change)

  /** Cancels at the end of the paid period, or takes a pending cancel back. */
  async function changePlan(held: PlanSummary) {
    const portal = portalFor(customer)
    if (!portal) return
    setChanging(true)
    setProblem(null)
    try {
      await (held.cancelPending ? portal.resumeSubscription() : portal.cancelSubscription())
      setChange(held.cancelPending ? 'resumed' : 'cancelled')
    } catch {
      setProblem(ACCOUNT_TEXT.planFailed)
    } finally {
      setChanging(false)
    }
  }

  return (
    <View style={styles.dashboard}>
      {showsPlan(reply, problem) ? (
        <PlanSection plan={plan} changing={changing} problem={problem} onChange={() => plan && void changePlan(plan)} />
      ) : null}
      <JobsSection work={work} />
    </View>
  )
}

/** The customer's plan, with Cancel, or Keep my plan while a cancel is pending. */
export function PlanSection({
  plan,
  changing,
  problem,
  onChange,
}: {
  plan: PlanSummary | null
  changing: boolean
  problem: string | null
  onChange: () => void
}) {
  return (
    <View style={styles.section}>
      <Text style={ui.sectionTitle} accessibilityRole="header">
        Your plan
      </Text>
      <View style={styles.card}>
        {plan ? (
          <>
            <TitleAndBadge title={plan.name} badge={plan.badge} active={!plan.cancelPending} />
            <Text style={ui.muted}>{plan.note}</Text>
            {plan.action ? (
              <Pressable
                accessibilityRole="button"
                accessibilityState={{ disabled: changing }}
                disabled={changing}
                onPress={onChange}
                style={[ui.ghostButton, changing && { opacity: 0.6 }]}
              >
                <Text style={ui.ghostButtonText}>{plan.action}</Text>
              </Pressable>
            ) : null}
          </>
        ) : (
          <Text>{ACCOUNT_TEXT.noPlan}</Text>
        )}
        {problem ? <Text style={{ color: shop.sale }}>{problem}</Text> : null}
      </View>
    </View>
  )
}

/** Current jobs, then past ones; or why there are none to show. */
export function JobsSection({ work }: { work: Work | 'failed' | null }) {
  if (work === null) return <ActivityIndicator />
  if (work === 'failed') return <Text>{ACCOUNT_TEXT.jobsFailed}</Text>
  if (work.unlinked) return <Text>{ACCOUNT_TEXT.unlinked}</Text>
  if (work.jobs.length === 0) return <Text>{ACCOUNT_TEXT.noJobs}</Text>
  const { current, past } = splitJobs(work.jobs)
  return (
    <>
      <JobList title="Current jobs" jobs={current} />
      <JobList title="Past jobs" jobs={past} />
    </>
  )
}

function JobList({ title, jobs }: { title: string; jobs: AccountJob[] }) {
  if (jobs.length === 0) return null
  return (
    <View style={styles.section}>
      <Text style={ui.sectionTitle} accessibilityRole="header">
        {title}
      </Text>
      {jobs.map((job) => (
        <JobCard key={job.id} job={job} />
      ))}
    </View>
  )
}

/** One job: its name and badge, where it stands, and a way to review it. */
export function JobCard({ job }: { job: AccountJob }) {
  const { title, badge, details } = describeJob(job)
  return (
    <View style={styles.card}>
      <TitleAndBadge title={title} badge={badge} active={!isPastJob(job)} />
      <Text style={ui.muted}>{details}</Text>
      <ReviewWriter jobId={job.id} />
    </View>
  )
}

function TitleAndBadge({ title, badge, active }: { title: string; badge: string; active: boolean }) {
  return (
    <View style={styles.head}>
      <Text style={styles.name}>{title}</Text>
      <Text style={[styles.badge, active && styles.badgeActive]}>{badge}</Text>
    </View>
  )
}

const styles = StyleSheet.create({
  dashboard: { gap: 24, marginVertical: 12 },
  section: { gap: 10 },
  card: { gap: 10, padding: 14, borderWidth: 1, borderColor: shop.border, borderRadius: 14, backgroundColor: '#fff' },
  // The badge goes under a long title instead of squeezing it.
  head: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between', columnGap: 8, rowGap: 4 },
  name: { flexShrink: 1, minWidth: 0, fontWeight: '700', color: shop.text },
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
  badgeActive: { color: shop.accent, backgroundColor: shop.accentSoft },
})
