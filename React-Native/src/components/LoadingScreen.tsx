import { useEffect, useRef, useState, type ReactNode } from 'react'
import { ActivityIndicator, Animated, Image, StyleSheet, View } from 'react-native'

import { BdLogo } from '@/bd/logo'

const SLOW_MS = 600

/**
 * The app under a loading screen until it's ready: the business's own logo,
 * with a spinner if it takes more than a moment.
 *
 * It opens in the same place and color as the launch screen (the
 * expo-splash-screen plugin in app.json), so one runs into the other.
 * `onShown` is when to put the launch screen away. It lifts after `limitMs`
 * whatever happens, so a slow start never keeps someone out.
 */
export function LoadingScreen({
  loading,
  onShown,
  limitMs = 4000,
  children,
}: {
  loading: boolean
  onShown: () => void
  limitMs?: number
  children: ReactNode
}) {
  const [waited, setWaited] = useState(false)
  const [slow, setSlow] = useState(false)
  const [gone, setGone] = useState(false)
  const opacity = useRef(new Animated.Value(1)).current
  const covered = loading && !waited

  useEffect(() => {
    // A spinner that flashes by is worse than none.
    const spinner = setTimeout(() => setSlow(true), SLOW_MS)
    const limit = setTimeout(() => setWaited(true), limitMs)
    return () => {
      clearTimeout(spinner)
      clearTimeout(limit)
    }
  }, [limitMs])

  useEffect(() => {
    if (covered) return
    const fade = Animated.timing(opacity, { toValue: 0, duration: 250, useNativeDriver: true })
    fade.start(() => setGone(true))
    return () => fade.stop()
  }, [covered, opacity])

  return (
    <View style={styles.fill}>
      <View
        style={styles.fill}
        accessibilityElementsHidden={covered}
        importantForAccessibility={covered ? 'no-hide-descendants' : 'auto'}
      >
        {children}
      </View>
      {gone ? null : (
        <Animated.View
          style={[StyleSheet.absoluteFill, styles.screen, { opacity }]}
          pointerEvents={covered ? 'auto' : 'none'}
          accessible
          accessibilityRole="progressbar"
          accessibilityLabel="Loading"
          onLayout={onShown}
        >
          <BdLogo kind="app" style={styles.logo}>
            <Image source={require('../../assets/launch-logo.png')} style={styles.logo} />
          </BdLogo>
          {slow ? <ActivityIndicator style={styles.spinner} /> : null}
        </Animated.View>
      )}
    </View>
  )
}

const styles = StyleSheet.create({
  fill: { flex: 1 },
  screen: { alignItems: 'center', justifyContent: 'center', backgroundColor: '#fff' },
  logo: { width: 120, height: 120, borderRadius: 26 },
  spinner: { position: 'absolute', top: '50%', marginTop: 88 },
})
