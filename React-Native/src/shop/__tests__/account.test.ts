import { strict as assert } from 'node:assert'
import { readFileSync } from 'node:fs'
import { describe, it } from 'node:test'

import { ACCOUNT_TEXT, type AccountJob, type AccountSubscription, describeJob, greeting, planSummary, showsPlan, splitJobs } from '../account'

const job = (fields: Partial<AccountJob>): AccountJob => ({
  id: 'j1',
  name: null,
  status: 'in_progress',
  startDate: null,
  dueDate: null,
  statusCompletedAt: null,
  ...fields,
})

const held = (fields: Partial<AccountSubscription>): AccountSubscription => ({
  type: 'monthly_subscribed',
  hasAccess: true,
  cancelledButActive: false,
  expiresAt: null,
  plan: { name: 'Gold' },
  ...fields,
})

describe('jobs on the account screen', () => {
  it('split on their completed date', () => {
    const { current, past } = splitJobs([job({ id: 'a' }), job({ id: 'b', statusCompletedAt: '2026-08-07' })])
    assert.deepEqual([current.map((j) => j.id), past.map((j) => j.id)], [['a'], ['b']])
  })

  it('read the same as on the web', () => {
    assert.deepEqual(describeJob(job({ name: ' ', startDate: '2026-09-03T00:00:00.000Z', dueDate: '2026-09-10' })), {
      title: 'Service job',
      badge: 'In progress',
      details: 'In Progress · Started Sep 3, 2026 · Due Sep 10, 2026',
    })
    assert.deepEqual(
      describeJob(
        job({ name: 'Roof', status: 'done', startDate: '2026-08-01', dueDate: '2026-08-09', statusCompletedAt: '2026-08-07T10:00:00Z' }),
      ),
      { title: 'Roof', badge: 'Completed', details: 'Done · Completed Aug 7, 2026' },
    )
  })

  it('greets by first name when there is one', () => {
    assert.equal(greeting('Ada'), 'Welcome back, Ada.')
    assert.equal(greeting(' '), ACCOUNT_TEXT.intro)
    assert.equal(greeting(null), ACCOUNT_TEXT.intro)
  })
})

describe('the plan on the account screen', () => {
  it('reads from hasAccess', () => {
    const until = '2026-12-01T00:00:00Z'
    assert.deepEqual(planSummary(held({ expiresAt: until })), {
      name: 'Gold',
      cancelPending: false,
      badge: 'Active',
      note: 'Renews Dec 1, 2026.',
      action: 'Cancel plan',
    })
    assert.deepEqual(planSummary(held({ cancelledButActive: true, expiresAt: until })), {
      name: 'Gold',
      cancelPending: true,
      badge: 'Cancelled',
      note: "It won't renew. You keep everything until Dec 1, 2026.",
      action: 'Keep my plan',
    })
    assert.equal(planSummary(held({}))?.note, 'Renews automatically.')
    assert.equal(planSummary(held({ plan: null }))?.name, 'Subscription')
    const lifetime = planSummary(held({ type: 'lifetime' }))
    assert.deepEqual([lifetime?.note, lifetime?.action], ['Yours for good. Nothing renews.', null])
    assert.equal(planSummary(held({ hasAccess: false })), null)
    assert.equal(planSummary(null), null)
  })

  it('shows only when it has something to say', () => {
    const nothing = { subscription: null, offerings: [] }
    assert.equal(showsPlan({ subscription: null, offerings: [{ id: 'p1' }] }), true)
    assert.equal(showsPlan(nothing), false)
    assert.equal(showsPlan(null), false)
    assert.equal(showsPlan(nothing, ACCOUNT_TEXT.planFailed), true)
    assert.equal(showsPlan({ subscription: held({}), offerings: [] }), true)
  })

  it('shows what the customer just did over the stored status', () => {
    assert.equal(planSummary(held({}), 'cancelled')?.note, "It won't renew. You keep everything.")
    assert.equal(planSummary(held({ cancelledButActive: true }), 'resumed')?.badge, 'Active')
  })
})

// The screens need a device to render; this pins what they call.
describe('the account screen', () => {
  const source = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8')

  it('sends the job with a review, and cancels or keeps the plan', () => {
    assert.match(source('../../components/account-parts.tsx'), /<ReviewWriter jobId=\{job\.id\} \/>/)
    assert.match(source('../../components/review-parts.tsx'), /submitReview\(jobId \? \{ \.\.\.checked\.review, jobId \} : checked\.review\)/)
    assert.match(
      source('../../components/account-parts.tsx'),
      /held\.cancelPending \? portal\.resumeSubscription\(\) : portal\.cancelSubscription\(\)/,
    )
  })
})
