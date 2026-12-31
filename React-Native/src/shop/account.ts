/**
 * The words the Account screen shows, and how a job and a plan read. The same
 * rules and words as every BD starter's account page.
 */

export const ACCOUNT_TEXT = {
  intro: 'Your jobs, quotes, and invoices live here.',
  unlinked:
    "We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here.",
  noJobs: "You don't have any jobs yet.",
  jobsFailed: "We couldn't load your jobs just now. Please try again in a minute.",
  noPlan: "You don't have a plan yet.",
  planFailed: "We couldn't change your plan. Please try again.",
  reviewSent: "Thanks! Your review was submitted and will appear once it's approved.",
} as const

/** What the screen reads of a job in the portal's work feed. */
export type AccountJob = {
  id: string
  name: string | null
  status: string
  startDate: string | null
  dueDate: string | null
  statusCompletedAt: string | null
}

/** What it reads of the portal's `getSubscription()`. */
export type AccountSubscription = {
  type: string | null
  hasAccess: boolean
  cancelledButActive: boolean
  expiresAt: string | null
  plan: { name: string } | null
}

/** The portal's `getSubscription()`: what they hold, and what's on sale. */
export type AccountPlanReply = { subscription: AccountSubscription | null; offerings: readonly unknown[] }

/** "Welcome back, Ada.", or what the screen is for when BD has no name. */
export function greeting(firstName: string | null | undefined): string {
  const name = firstName?.trim()
  return name ? `Welcome back, ${name}.` : ACCOUNT_TEXT.intro
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

/** "Sep 3, 2026" (in UTC), or null without a date. */
export function accountDate(iso: string | null | undefined): string | null {
  const date = new Date(iso ?? '')
  if (Number.isNaN(date.getTime())) return null
  return `${MONTHS[date.getUTCMonth()]} ${date.getUTCDate()}, ${date.getUTCFullYear()}`
}

/** "in_progress" reads "In Progress". */
export function prettyStatus(status: string | null | undefined): string {
  return (status ?? '')
    .split(/[_\-\s]+/)
    .filter(Boolean)
    .map((word) => word.charAt(0).toUpperCase() + word.slice(1))
    .join(' ')
}

/** Done jobs have the day they were completed. */
export const isPastJob = (job: AccountJob): boolean => Boolean(job.statusCompletedAt)

export function splitJobs<Job extends AccountJob>(jobs: readonly Job[]): { current: Job[]; past: Job[] } {
  return { current: jobs.filter((job) => !isPastJob(job)), past: jobs.filter(isPastJob) }
}

/** The job's name, badge and "Scheduled · Started Sep 3, 2026 · Due Sep 10, 2026". */
export function describeJob(job: AccountJob): { title: string; badge: string; details: string } {
  const past = isPastJob(job)
  const done = accountDate(job.statusCompletedAt)
  const started = accountDate(job.startDate)
  const due = past ? null : accountDate(job.dueDate)
  return {
    title: job.name?.trim() || 'Service job',
    badge: past ? 'Completed' : 'In progress',
    details: [
      prettyStatus(job.status),
      done ? `Completed ${done}` : started ? `Started ${started}` : '',
      due ? `Due ${due}` : '',
    ]
      .filter(Boolean)
      .join(' · '),
  }
}

/**
 * What the customer last did to their plan. It wins over the stored status,
 * which lags until the payment provider confirms.
 */
export type PlanChange = 'cancelled' | 'resumed'

export type PlanSummary = {
  name: string
  cancelPending: boolean
  badge: 'Active' | 'Cancelled'
  /** What happens next: "Renews Sep 3, 2026." */
  note: string
  /** The button, or null for a plan bought for good: there's nothing to cancel. */
  action: 'Cancel plan' | 'Keep my plan' | null
}

/**
 * The customer's plan, ready to show; null without one they have access to.
 * `hasAccess` decides, never `status`: a cancelled plan keeps its access until
 * the paid period ends.
 */
export function planSummary(
  subscription: AccountSubscription | null | undefined,
  change: PlanChange | null = null,
): PlanSummary | null {
  if (!subscription?.hasAccess) return null
  const name = subscription.plan?.name || 'Subscription'
  if (subscription.type === 'lifetime') {
    return { name, cancelPending: false, badge: 'Active', note: 'Yours for good. Nothing renews.', action: null }
  }
  const cancelPending = change ? change === 'cancelled' : subscription.cancelledButActive
  const until = accountDate(subscription.expiresAt)
  return cancelPending
    ? {
        name,
        cancelPending,
        badge: 'Cancelled',
        note: `It won't renew. You keep everything${until ? ` until ${until}` : ''}.`,
        action: 'Keep my plan',
      }
    : {
        name,
        cancelPending,
        badge: 'Active',
        note: until ? `Renews ${until}.` : 'Renews automatically.',
        action: 'Cancel plan',
      }
}

/**
 * Whether "Your plan" has something to say: a plan they hold, plans on
 * sale, or a change that failed. A reply that couldn't be read (null) says
 * nothing: "You don't have a plan yet." could be untrue.
 */
export function showsPlan(reply: AccountPlanReply | null, problem: string | null = null): boolean {
  return planSummary(reply?.subscription) !== null || (reply?.offerings.length ?? 0) > 0 || problem !== null
}
