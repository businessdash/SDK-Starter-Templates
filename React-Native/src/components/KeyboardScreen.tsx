import { type ComponentRef, type ReactNode, useEffect, useRef, useState } from 'react'
import { Keyboard, Platform, StyleSheet, View } from 'react-native'

import { keyboardTopInWindow } from '@/bd-forms/keyboard'

/**
 * A screen with a text box: it ends where the keyboard starts, so the box
 * stays in view. Android's window doesn't shrink for the keyboard. On iOS a
 * scrolling list makes room itself (`automaticallyAdjustKeyboardInsets`), so
 * only a box that sits still under one needs this: pass `pinned`.
 */
export function KeyboardScreen({ pinned = false, children }: { pinned?: boolean; children: ReactNode }) {
  const view = useRef<ComponentRef<typeof View>>(null)
  const [covered, setCovered] = useState(0)
  const active = Platform.OS === 'android' || (Platform.OS === 'ios' && pinned)

  useEffect(() => {
    if (!active) return
    const ios = Platform.OS === 'ios'
    const show = Keyboard.addListener(ios ? 'keyboardWillShow' : 'keyboardDidShow', (event) => {
      const top = keyboardTopInWindow(event.endCoordinates)
      view.current?.measureInWindow((_x, y, _width, height) => setCovered(Math.max(0, y + height - top)))
    })
    const hide = Keyboard.addListener(ios ? 'keyboardWillHide' : 'keyboardDidHide', () => setCovered(0))
    return () => {
      show.remove()
      hide.remove()
    }
  }, [active])

  return (
    <View ref={view} style={[styles.fill, { paddingBottom: covered }]}>
      {children}
    </View>
  )
}

const styles = StyleSheet.create({ fill: { flex: 1, backgroundColor: '#fff' } })
