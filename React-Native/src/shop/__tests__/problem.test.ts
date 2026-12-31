import assert from 'node:assert/strict'
import { test } from 'node:test'

import { z } from 'zod'

import { problemText } from '../problem'

// The SDK's native build is ESM only, so it's imported at run time.
const native = import('@businessdash/sdk/native')

const FALLBACK = "Couldn't update your cart. Try again."

test('a refused request keeps the reason Business Dash gave', async () => {
  const { BdApiError } = await native
  const error = new BdApiError({ status: 422, path: 'cart/coupon', message: 'That coupon has expired.', body: null })
  assert.equal(problemText(error, FALLBACK), 'That coupon has expired.')
})

test('a malformed answer, a server fault or a dropped connection never shows its own words', async () => {
  const { BdApiError } = await native
  const malformed = z.object({ items: z.array(z.string()) }).safeParse({ items: 3 }).error
  assert.match(String(malformed?.message), /invalid_type/)
  assert.equal(problemText(malformed, FALLBACK), FALLBACK)
  assert.equal(
    problemText(new BdApiError({ status: 500, path: 'cart', message: 'relation "carts" failed', body: null }), FALLBACK),
    FALLBACK,
  )
  assert.equal(problemText(new TypeError('Network request failed'), FALLBACK), FALLBACK)
  assert.equal(problemText('odd', FALLBACK), FALLBACK)
})
