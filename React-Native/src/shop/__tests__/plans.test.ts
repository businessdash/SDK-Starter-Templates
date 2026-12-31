import { strict as assert } from 'node:assert'
import { readFileSync } from 'node:fs'
import { describe, it } from 'node:test'

import type { PlanSummary } from '../account'
import { askPaywall } from '../paywall'
import { boughtPlan, checkoutProblem, openPlanCheckout, PLANS_TEXT, returnScreen, sellsPlans } from '../plans'

type Asked = { path: string; headers: Headers; body: unknown }

// The SDK is ES modules only, and these files run as CommonJS.
const native = import('@businessdash/sdk/native')
const plans = import('@businessdash/sdk/plans')
const reactNative = import('@businessdash/sdk/react-native')

/** A BD that answers every call with `reply`, and what it was asked. */
async function fakeBd(reply: () => { status?: number; body: unknown }) {
  const asked: Asked[] = []
  const { createBdApiClient } = await native
  const bd = createBdApiClient({
    apiKey: 'pk_test',
    baseUrl: 'https://bd.test/api/package/v1',
    fetch: async (input, init) => {
      const url = new URL(String(input))
      asked.push({
        path: url.pathname.replace('/api/package/v1/', '') + url.search,
        headers: new Headers(init?.headers),
        body: init?.body ? JSON.parse(String(init.body)) : null,
      })
      const { status = 200, body } = reply()
      return new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
    },
  })
  return { bd, asked }
}

async function paywallFor(bd: Awaited<ReturnType<typeof fakeBd>>['bd'] | null, token: string | null = 'tok') {
  const { createPaywallStore } = await reactNative
  return createPaywallStore({ load: askPaywall(() => bd, async () => token) })
}

const SESSION = { sessionId: 'cs', amountCents: 2500, currency: 'USD', interval: 'year' }
const YES = { body: { allowed: true, reason: 'plan' } }
const NO = { body: { allowed: false, reason: 'upgrade' } }

describe('the plans screen', () => {
  it('sells plans only when the setting says browser', () => {
    assert.equal(sellsPlans(' Browser '), true)
    for (const setting of [undefined, '', 'off', 'true', 'brwser']) assert.equal(sellsPlans(setting), false)
  })

  it('shows samples for an empty list, never for a failed call', async () => {
    const empty = await fakeBd(() => ({ body: { items: [] } }))
    const { planPage } = await plans
    const page = planPage((await empty.bd.subscriptions.listPlans()).items, { locale: 'en-US', period: 'year' })
    assert.equal(page.isSample, true)
    assert.deepEqual(page.plans.map((plan) => plan.price?.amount), ['$190.00', '$490.00', '$999.00'])
    assert.equal(empty.asked[0]?.path, 'subscriptions?include=prices')
    const down = await fakeBd(() => ({ status: 500, body: {} }))
    await assert.rejects(down.bd.subscriptions.listPlans())
  })

  it('checks out as the customer, for the price they chose', async () => {
    const { bd, asked } = await fakeBd(() => ({ body: { ...SESSION, stripeUrl: 'https://checkout.stripe.com/x' } }))
    const opened: string[] = []
    await openPlanCheckout(bd, { token: 'tok', planId: 'p1', priceId: 'y', open: async (url) => opened.push(url) })
    assert.deepEqual(opened, ['https://checkout.stripe.com/x'])
    assert.equal(asked[0]?.path, 'subscriptions/p1/checkout')
    assert.equal(asked[0]?.headers.get('X-BD-Session-Token'), 'tok')
    assert.deepEqual(asked[0]?.body, { priceId: 'y', successUrl: 'bdstarter://plans', cancelUrl: 'bdstarter://plans' })
  })

  it("opens no browser when there's nothing to pay", async () => {
    const { bd } = await fakeBd(() => ({ body: { ...SESSION, stripeUrl: 'bdstarter://plans' } }))
    await openPlanCheckout(bd, { token: 'tok', planId: 'p1', priceId: 'y', open: () => assert.fail('opened') })
  })

  it('says why checkout failed', () => {
    const failed = (status: number, message: string) => Object.assign(new Error(message), { status })
    assert.equal(checkoutProblem(failed(401, 'auth_required')), PLANS_TEXT.expired)
    assert.equal(checkoutProblem(failed(409, 'You already have this plan.')), 'You already have this plan.')
    assert.equal(checkoutProblem(failed(500, 'boom')), PLANS_TEXT.checkoutFailed)
    assert.equal(checkoutProblem(new TypeError('fetch failed')), PLANS_TEXT.checkoutFailed)
  })

  it('knows a new plan from the one they had', () => {
    const gold: PlanSummary = { name: 'Gold', cancelPending: false, badge: 'Active', note: 'Renews.', action: 'Cancel plan' }
    assert.equal(boughtPlan(null, gold), true)
    assert.equal(boughtPlan(gold, { ...gold }), false)
    assert.equal(boughtPlan(gold, { ...gold, name: 'Pro' }), true)
    assert.equal(boughtPlan(null, null), false)
  })

  it('comes back from sign-in only to its own screens', () => {
    assert.equal(returnScreen('/members'), '/members')
    for (const next of [undefined, '/todos', 'https://elsewhere.test', '//elsewhere.test']) {
      assert.equal(returnScreen(next), null)
    }
  })
})

describe('the paywall', () => {
  it('stays closed when BD fails, and signed out asks nothing', async () => {
    const down = await fakeBd(() => ({ status: 500, body: {} }))
    assert.equal((await (await paywallFor(down.bd)).check('pro')).reason, 'unavailable')
    const odd = await fakeBd(() => ({ body: { allowed: 'true' } }))
    assert.equal((await (await paywallFor(odd.bd)).check('pro')).allowed, false)
    assert.equal((await (await paywallFor(null)).check('pro')).reason, 'unavailable')
    const expired = await fakeBd(() => ({ status: 401, body: {} }))
    assert.equal((await (await paywallFor(expired.bd)).check('pro')).reason, 'sign_in')
    const out = await fakeBd(() => YES)
    assert.equal((await (await paywallFor(out.bd, null)).check('pro')).reason, 'sign_in')
    assert.equal(out.asked.length, 0)
  })

  it('keeps a yes and never a no', async () => {
    let reply = NO
    const { bd, asked } = await fakeBd(() => reply)
    const store = await paywallFor(bd)
    assert.equal((await store.check('pro')).reason, 'upgrade')
    reply = YES
    // They've paid: no signing out and in again.
    assert.equal((await store.check('pro')).allowed, true)
    await store.check('pro')
    store.recheck()
    assert.equal(asked.length, 2)
    assert.equal(asked[0]?.path, 'customer-portal/paywall?name=pro')
    assert.equal(asked[0]?.headers.get('X-BD-Session-Token'), 'tok')
  })

  it("drops an answer that arrives after signing out, and doesn't reuse the last customer's", async () => {
    const { bd, asked } = await fakeBd(() => YES)
    const store = await paywallFor(bd)
    const late = store.check(null)
    store.clear()
    await late
    assert.equal(store.get(null), null)
    await store.check(null)
    store.clear()
    await store.check(null)
    assert.equal(asked.length, 3)
  })
})

// The screens need a device to render; this pins what they're wired to.
describe('the plans and members screens', () => {
  const source = (path: string) => readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8')

  it('clear the paywall on signing in or out, and ask again when the app comes back', () => {
    assert.match(source('src/bd/paywall.ts'), /onSessionChange\(\(\) => paywallStore\.clear\(\)\)/)
    assert.match(source('src/bd/paywall.ts'), /state === 'active'\) paywallStore\.recheck\(\)/)
    assert.equal(source('src/bd/session.ts').match(/^ {2}sessionChanged\(\)$/gm)?.length, 2)
  })

  it('open from the shop and the account', () => {
    const tabs = source('app/(tabs)/_layout.tsx')
    assert.equal(tabs.match(/href="\/plans"/g)?.length, 2)
    assert.match(tabs, /href="\/members"/)
    assert.match(source('app/plans.tsx'), /sellsPlans\(process\.env\.EXPO_PUBLIC_BD_PLAN_CHECKOUT\)/)
  })
})
