import { Stack } from 'expo-router'
import * as SplashScreen from 'expo-splash-screen'
import { StatusBar } from 'expo-status-bar'
import { useEffect, useState } from 'react'
import { Appearance, Platform } from 'react-native'

import '../src/tailwind.css' // [bd-line:tailwind]
import { getSessionToken, getVisitorToken } from '@/bd/session'
import { LoadingScreen } from '@/components/LoadingScreen'

// The launch screen stays until the loading screen has drawn in its place.
void SplashScreen.preventAutoHideAsync().catch(() => {})

// The screens are drawn on white, so a phone in dark mode mustn't turn the
// typed text white too. Android only takes this from here, not from app.json.
if (Platform.OS !== 'web') Appearance.setColorScheme('light')

/**
 * The tabs, and the screens that open over them. Each pushed screen shows a
 * chevron alone: the screen behind is the "(tabs)" group, whose name iOS
 * would otherwise print as the back button's label.
 */
const pushed = {
  headerShown: true,
  headerBackButtonDisplayMode: 'minimal',
  contentStyle: { backgroundColor: '#fff' },
} as const

export default function RootLayout() {
  const [ready, setReady] = useState(false)

  // What this device kept from last time, before any screen asks for it.
  useEffect(() => {
    void Promise.allSettled([getSessionToken(), getVisitorToken()]).then(() => setReady(true))
  }, [])

  return (
    <LoadingScreen loading={!ready} onShown={() => void SplashScreen.hideAsync().catch(() => {})}>
      <Stack screenOptions={{ headerShown: false }}>
        <Stack.Screen name="(tabs)" />
        <Stack.Screen name="product/[id]" options={{ ...pushed, title: 'Product' }} />
        <Stack.Screen name="wishlist" options={{ ...pushed, title: 'Wishlist' }} />
        <Stack.Screen name="compare" options={{ ...pushed, title: 'Compare' }} />
        <Stack.Screen name="reviews" options={{ ...pushed, title: 'Reviews' }} />
        <Stack.Screen name="plans" options={{ ...pushed, title: 'Plans' }} />
        <Stack.Screen name="members" options={{ ...pushed, title: 'Members' }} />
        <Stack.Screen name="todos" options={{ ...pushed, title: 'My todos' }} />
        <Stack.Screen name="blog/[slug]" options={{ ...pushed, title: '' }} />
        {/* Stripe sends the customer back to bdstarter://checkout/success. */}
        <Stack.Screen name="checkout/success" options={{ ...pushed, title: 'Your order' }} />
      </Stack>
      <StatusBar style="dark" />
    </LoadingScreen>
  )
}
