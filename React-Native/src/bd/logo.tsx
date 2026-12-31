import AsyncStorage from '@react-native-async-storage/async-storage'
import { createBdLogo } from '@businessdash/sdk/react-native'
import type { ReactNode } from 'react'
import { AppState, Image, type ImageStyle, type StyleProp } from 'react-native'

import { BD_HOST, PUBLISHABLE_KEY, SITE_ID } from './client'

const Logo = createBdLogo<StyleProp<ImageStyle>>({ AppState, Image, storage: AsyncStorage })

/**
 * The business's own logo, kept on the device and current with the dashboard:
 * change it there and it changes here, with no app update.
 *
 *     <BdLogo kind="app" style={{ width: 32, height: 32 }} />
 *
 * `app` is the square one (Settings → Organization), `company` the company
 * profile's, `website` the site's. What's inside shows until there's a logo.
 * The launcher icon is part of the app and takes a new version to change.
 */
export function BdLogo({
  kind,
  style,
  children,
}: {
  kind: 'app' | 'company' | 'website'
  style: StyleProp<ImageStyle>
  children?: ReactNode
}) {
  return (
    <Logo
      kind={kind}
      host={BD_HOST}
      publishableKey={PUBLISHABLE_KEY ?? undefined}
      siteId={SITE_ID ?? undefined}
      style={style}
    >
      {children}
    </Logo>
  )
}
