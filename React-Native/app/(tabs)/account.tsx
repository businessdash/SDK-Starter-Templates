import { useLocalSearchParams, useRouter } from 'expo-router'
import { useEffect, useState } from 'react'
import { Alert, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native'

import { getBdDev } from '@/bd/client'
import { type Customer, getCustomer } from '@/bd/customer'
import { clearSessionToken, getSessionToken, setSessionToken } from '@/bd/session'
import { AccountDashboard } from '@/components/account-parts'
import { KeyboardScreen } from '@/components/KeyboardScreen'
import { SignInScreen } from '@/components/SignInScreen'
import { shop, styles as ui } from '@/components/shop'
// [bd:devicestore]
import { getDeviceStore } from '@/devicestore'
// [/bd:devicestore]
import { greeting } from '@/shop/account'
import { returnScreen } from '@/shop/plans'

/**
 * Customer portal.
 *
 * The whole portal is reachable with a **publishable** token —
 * `customer_portal:self` and `tenant_auth:public` are both publishable-safe —
 * so this needs no backend-for-frontend. That is the fact that makes a native
 * BD app practical at all.
 *
 * Signed out, it's the business's own sign-in screen (`SignInScreen`): its
 * name, logo and brand colours from BD; password, emailed codes, and
 * "Continue with Google / Apple / GitHub / Discord" — WorkOS underneath,
 * through BD's `auth/customer/*` routes. The session token goes to the
 * Keychain / Keystore (`expo-secure-store`).
 */
export default function AccountScreen() {
  const router = useRouter()
  // The screen that sent them here to sign in, to go back to.
  const { next } = useLocalSearchParams<{ next?: string }>()
  const [session, setSession] = useState<Customer | null | undefined>(undefined)
  const [deleting, setDeleting] = useState(false)

  async function refresh() {
    const bd = getBdDev()
    const token = await getSessionToken()
    if (!bd || !token) {
      setSession(null)
      return
    }

    try {
      const me = await bd.auth.me({ sessionToken: token })
      setSession(
        me
          ? {
              token,
              userId: me.user.id,
              organizationId: me.organizationId,
              email: me.user.email ?? null,
              firstName: me.user.firstName ?? null,
            }
          : null,
      )
      // A token the server rejected is dead weight — drop it so the next
      // launch doesn't pay for another round trip to learn the same thing.
      if (!me) await clearSessionToken()
    } catch {
      setSession(null)
    }
  }

  useEffect(() => {
    void refresh()
  }, [])

  async function handleSignOut() {
    // [bd:devicestore]
    // What this customer kept on the device goes with them.
    if (session?.userId) await getDeviceStore()?.forget(session.userId)
    // [/bd:devicestore]
    await clearSessionToken()
    setSession(null)
  }

  async function signOut() {
    // [bd:devicestore]
    // Todos added offline and not sent yet: signing out would drop them.
    const unsent = session?.userId ? ((await getDeviceStore()?.unsentCount(session.userId)) ?? 0) : 0
    if (unsent > 0) {
      Alert.alert(
        "Some of your changes haven't been sent yet",
        "They're saved on this device until you're back online. Signing out removes them.",
        [
          { text: 'Cancel', style: 'cancel' },
          { text: 'Sign out and discard them', style: 'destructive', onPress: () => void handleSignOut() },
        ],
      )
      return
    }
    // [/bd:devicestore]
    await handleSignOut()
  }

  function confirmDelete() {
    Alert.alert(
      'Delete your account?',
      "Your profile, saved settings and cart are deleted and you're signed out. This can't be undone.",
      [
        { text: 'Cancel', style: 'cancel' },
        { text: 'Delete account', style: 'destructive', onPress: () => void deleteAccount() },
      ],
    )
  }

  /** Deletes the customer's account with this business, then forgets the token. */
  async function deleteAccount() {
    const bd = getBdDev()
    const token = await getSessionToken()
    if (!bd || !token) return handleSignOut()
    setDeleting(true)
    try {
      await bd.auth.customer.deleteAccount({ sessionToken: token })
      await handleSignOut()
    } catch (error) {
      if ((error as { status?: number }).status === 401) {
        await handleSignOut()
        Alert.alert('Account not deleted', 'Your sign-in has expired. Sign in again, then delete your account.')
      } else {
        Alert.alert('Account not deleted', "Your account couldn't be deleted just now. Please try again in a minute.")
      }
    } finally {
      setDeleting(false)
    }
  }

  if (session === undefined) return <View style={styles.screen} />

  if (!session) {
    return (
      <KeyboardScreen>
        <SignInScreen
          tagline="Sign in to see your jobs, quotes and invoices."
          onSignedIn={async (signedIn) => {
            if (signedIn.sessionToken) await setSessionToken(signedIn.sessionToken)
            setSession(await getCustomer())
            const wanted = returnScreen(next)
            if (wanted) {
              router.setParams({ next: undefined })
              router.push(wanted)
            }
          }}
        />
      </KeyboardScreen>
    )
  }

  return (
    <KeyboardScreen>
      <ScrollView
        automaticallyAdjustKeyboardInsets
        keyboardShouldPersistTaps="handled"
        contentContainerStyle={[ui.page, styles.account]}
      >
        <Text style={styles.title} accessibilityRole="header">
          My account
        </Text>
        <Text>{greeting(session.firstName)}</Text>
        <Text style={ui.muted}>Signed in as {session.email ?? 'a customer'}.</Text>
        <AccountButton title="Sign out" onPress={() => void signOut()} />
        <AccountDashboard key={session.token} customer={session} />
        {/* Your custom database: the todos this customer added. */}
        <AccountButton title="My todos" onPress={() => router.push('/todos')} />
        {/* Google Play and the App Store require it in the app, not on a website. */}
        <AccountButton title="Delete my account" danger disabled={deleting} onPress={confirmDelete} />
        <Text style={styles.note}>
          Deletes your account with us. Records of past orders and invoices stay with us, as the law asks.
        </Text>
      </ScrollView>
    </KeyboardScreen>
  )
}

function AccountButton({
  title,
  danger = false,
  disabled = false,
  onPress,
}: {
  title: string
  danger?: boolean
  disabled?: boolean
  onPress: () => void
}) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={onPress}
      style={[ui.ghostButton, disabled && { opacity: 0.6 }]}
    >
      <Text style={[ui.ghostButtonText, danger && { color: shop.sale }]}>{title}</Text>
    </Pressable>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, padding: 24, gap: 12, justifyContent: 'center' },
  account: { padding: 24, gap: 12 },
  title: { fontSize: 28, fontWeight: '800' },
  note: { fontSize: 12, color: '#5b6472', textAlign: 'center' },
})
