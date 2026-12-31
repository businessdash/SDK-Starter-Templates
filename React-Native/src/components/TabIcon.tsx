import type { ColorValue } from 'react-native'
import Svg, { Path } from 'react-native-svg'

/** 24 × 24 outlines, one per tab. */
const PATHS = {
  shop: 'M5 8h14l1 12H4L5 8ZM8.5 10.5V7a3.5 3.5 0 0 1 7 0v3.5',
  cart: 'M2.5 4H5l2.4 11.5h10.4L20.5 7.5H5.7M9 20.5a.75.75 0 1 0 0-1.5.75.75 0 0 0 0 1.5ZM16.5 20.5a.75.75 0 1 0 0-1.5.75.75 0 0 0 0 1.5Z',
  blog: 'M5 3.5h14v17H5v-17ZM8.5 8h7M8.5 12h7M8.5 16h4',
  chat: 'M4 4.5h16v12h-9L6.5 20.5v-4H4v-12ZM8.5 9h7M8.5 12.5h4.5',
  form: 'M8.5 5H5v15.5h14V5h-3.5M8.5 3.5h7v3h-7v-3ZM8.5 13l2.5 2.5 4.5-5',
  account: 'M12 11.5a4 4 0 1 0 0-8 4 4 0 0 0 0 8ZM4.5 20.5c.6-3.6 3.6-5.5 7.5-5.5s6.9 1.9 7.5 5.5',
} as const

/** A `tabBarIcon` for the tab: `options={{ tabBarIcon: tabIcon('cart') }}`. */
export function tabIcon(name: keyof typeof PATHS) {
  return function TabIcon({ color, size, focused }: { color: ColorValue; size: number; focused: boolean }) {
    return (
      <Svg width={size} height={size} viewBox="0 0 24 24" fill="none">
        <Path
          d={PATHS[name]}
          stroke={color}
          strokeWidth={focused ? 2.2 : 1.7}
          strokeLinecap="round"
          strokeLinejoin="round"
        />
      </Svg>
    )
  }
}
