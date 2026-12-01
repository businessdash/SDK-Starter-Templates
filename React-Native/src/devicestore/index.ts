// [bd-file:devicestore]
import * as Crypto from 'expo-crypto'
import * as Network from 'expo-network'
import { openDatabaseSync } from 'expo-sqlite'
import { useEffect, useRef } from 'react'
import { AppState, Platform } from 'react-native'

import { DeviceStore } from './store'

export * from './store'

let store: DeviceStore | null | undefined

/**
 * The device store on disk, kept between launches. See `./store.ts`.
 *
 * Null on the web (expo-sqlite needs its WebAssembly build and
 * cross-origin isolation headers there) or if the database can't be opened:
 * the app then works online only, as it would without a device store.
 */
export function getDeviceStore(): DeviceStore | null {
  if (store !== undefined) return store
  try {
    store =
      Platform.OS === 'web'
        ? null
        : new DeviceStore(openDatabaseSync('businessdash-device-store.db'), () => Crypto.randomUUID())
  } catch {
    store = null
  }
  return store
}

/**
 * Calls `whenBack` when the device gets a network again and when the app
 * comes back to the foreground: the moments worth sending what's waiting.
 */
export function useWhenBack(whenBack: () => void) {
  const latest = useRef(whenBack)
  latest.current = whenBack
  useEffect(() => {
    let online: boolean | undefined
    const network = Network.addNetworkStateListener((state) => {
      const now = state.isConnected === true
      if (now && online === false) latest.current()
      online = now
    })
    const app = AppState.addEventListener('change', (state) => {
      if (state === 'active') latest.current()
    })
    return () => {
      network.remove()
      app.remove()
    }
  }, [])
}
