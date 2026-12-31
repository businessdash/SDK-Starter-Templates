import { businessDashAccessBackend, useBetaSignup } from '@businessdash/sdk/react-native'
import { useMemo } from 'react'
import { Platform } from 'react-native'

import { BD_HOST, PUBLISHABLE_KEY } from './client'
import { getSessionToken } from './session'

/**
 * Applying to a beta, early access or waitlist the business runs from its
 * dashboard (Support → Betas & waitlists).
 *
 *     const beta = useBeta('my-beta')
 *     if (!beta.signedIn) return <SignInScreen … />   // then beta.refresh()
 *     if (beta.canApply) return <Button title="Apply" onPress={() => beta.apply()} />
 *     return <Text>{beta.standing?.status}</Text>
 *
 * Problems land in `beta.error`, in words to show.
 */
export function useBeta(program: string) {
  const accessBackend = useMemo(
    () =>
      businessDashAccessBackend({
        publishableKey: PUBLISHABLE_KEY ?? '',
        host: BD_HOST,
        sessionToken: getSessionToken,
      }),
    [],
  )
  return useBetaSignup({ program, accessBackend, source: Platform.OS })
}
