import { createPaywallStore, usePaywall } from '@businessdash/sdk/react-native'
import { useFocusEffect } from 'expo-router'
import { useCallback } from 'react'
import { AppState } from 'react-native'

import { askPaywall } from '@/shop/paywall'

import { getBdDev } from './client'
import { getSessionToken, onSessionChange } from './session'

/**
 * One answer for the whole app: every screen that asks shares it. A yes is kept
 * five minutes and a no never is, so someone who has just paid gets in without
 * signing out.
 */
export const paywallStore = createPaywallStore({ load: askPaywall(getBdDev, getSessionToken) })

// The next customer's plan isn't the last one's.
onSessionChange(() => paywallStore.clear())

// Back from the browser, or after a while away: they may have a plan now.
AppState.addEventListener('change', (state) => {
  if (state === 'active') paywallStore.recheck()
})

/**
 * Whether the customer has `name`: a plan's key, an unlock's name, or null for
 * any plan. Null until the first answer.
 *
 * It decides what to draw and nothing more. The app is in the customer's
 * hands, so load private content from a server that checks too.
 */
export function useAccess(name: string | null) {
  const access = usePaywall(name, { store: paywallStore })
  useFocusEffect(
    useCallback(() => {
      void paywallStore.check(name)
    }, [name]),
  )
  return access
}
