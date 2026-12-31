import { createBdPaywall } from '@businessdash/sdk/react-native'
import { router } from 'expo-router'
import type { ReactNode } from 'react'
import { ActivityIndicator, Pressable, Text, View } from 'react-native'

import { paywallStore, useAccess } from '@/bd/paywall'
import { styles as ui } from '@/components/shop'

const BdPaywall = createBdPaywall({ View, Text, Pressable })

/**
 * `children` for customers who have `name` (a plan's key, an unlock's name, or
 * null for any plan). Everyone else sees why not, with a button to sign in or
 * see the plans.
 *
 * ```tsx
 * <Paywall name="pro" screen="/members"><Report /></Paywall>
 * ```
 *
 * Anything built into the app can be read by whoever has the phone, so load
 * private content from a server that checks the customer's plan.
 */
export function Paywall({
  name,
  screen,
  children,
}: {
  name: string | null
  /** Where to come back to after signing in. A new one goes in `returnScreen` (`src/shop/plans.ts`). */
  screen: '/plans' | '/members'
  children: ReactNode
}) {
  const access = useAccess(name)
  if (!access) return <ActivityIndicator style={{ padding: 32 }} />
  return (
    <>
      <BdPaywall
        access={access}
        onAction={(reason) =>
          reason === 'sign_in'
            ? router.dismissTo({ pathname: '/account', params: { next: screen } })
            : router.push('/plans')
        }
      >
        {children}
      </BdPaywall>
      {access.reason === 'unavailable' ? (
        <Pressable
          accessibilityRole="button"
          onPress={() => void paywallStore.check(name, true)}
          style={{ minHeight: 44, justifyContent: 'center', alignSelf: 'center', paddingHorizontal: 16 }}
        >
          <Text style={ui.link}>Try again</Text>
        </Pressable>
      ) : null}
    </>
  )
}
