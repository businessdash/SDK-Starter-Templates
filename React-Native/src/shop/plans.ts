import type { createBdApiClient } from '@businessdash/sdk/native'

import type { PlanSummary } from './account'

/**
 * The Plans screen's words and rules. What each plan's price and features read
 * comes from the SDK's `planPage`.
 */

export const PLANS_TEXT = {
  samples:
    'These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.',
  // Nowhere else to buy one, either: the app stores' rules.
  notSold: "Plans can't be bought in this app.",
  notSoldSignedOut:
    "Plans can't be bought in this app. Already have one? Sign in from the Account tab to use it here.",
  checkoutFailed: "We couldn't start checkout. Please try again.",
  expired: 'Your sign-in has expired. Sign in again to choose a plan.',
  notPaidYet: "We don't see your payment yet. It can take a minute, so please check again shortly.",
} as const

/**
 * Whether this copy of the app may sell plans (`EXPO_PUBLIC_BD_PLAN_CHECKOUT`).
 * Only `browser` turns it on: a typo must not break a store's rules.
 */
export const sellsPlans = (setting: string | undefined): boolean => setting?.trim().toLowerCase() === 'browser'

/** The screens someone can be sent back to after signing in; null for any other address. */
export function returnScreen(next: string | undefined): '/plans' | '/members' | null {
  return next === '/plans' || next === '/members' ? next : null
}

/** Whether the plan they hold changed since checkout opened: the payment went through. */
export const boughtPlan = (before: PlanSummary | null, now: PlanSummary | null): boolean =>
  now !== null && (now.name !== before?.name || now.note !== before.note)

/** Where checkout comes back to: the Plans screen, whether they paid or not. */
export const PLANS_URL = 'bdstarter://plans'

type Plans = Pick<ReturnType<typeof createBdApiClient>, 'subscriptions'>

/**
 * Open checkout for a plan as the signed-in customer. Finishes when they're
 * back in the app, whether they paid or closed it.
 */
export async function openPlanCheckout(
  bd: Plans,
  { token, planId, priceId, open }: { token: string; planId: string; priceId: string; open: (url: string) => Promise<unknown> },
): Promise<void> {
  const { stripeUrl } = await bd.subscriptions
    .withSession(token)
    .startCheckout(planId, { priceId, successUrl: PLANS_URL, cancelUrl: PLANS_URL })
  // With nothing to pay it's already the way back to the app.
  if (!stripeUrl.startsWith(PLANS_URL)) await open(stripeUrl)
}

/** What to say when checkout didn't open. A plan already held, a price just withdrawn: BD says why. */
export function checkoutProblem(error: unknown): string {
  const status = (error as { status?: number } | null)?.status
  if (status === 401) return PLANS_TEXT.expired
  return status !== undefined && status < 500 && error instanceof Error && error.message
    ? error.message
    : PLANS_TEXT.checkoutFailed
}
