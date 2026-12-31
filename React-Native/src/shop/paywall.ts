import type { createBdApiClient } from '@businessdash/sdk/native'
import type { PaywallAccess } from '@businessdash/sdk/react-native'

type Bd = Pick<ReturnType<typeof createBdApiClient>, 'paywall'>

/**
 * How the app's paywall asks BD: as whoever is signed in right now. The store
 * does the remembering, so this always asks. Without keys it throws, and the
 * store stays closed.
 */
export const askPaywall =
  (client: () => Bd | null, session: () => Promise<string | null>) =>
  async (name: string | null): Promise<PaywallAccess> => {
    const bd = client()
    if (!bd) throw new Error('Not connected to BD')
    return bd.paywall(name, await session(), { fresh: true })
  }
