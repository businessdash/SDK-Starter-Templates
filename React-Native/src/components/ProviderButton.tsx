import type { BdOAuthProvider } from '@businessdash/sdk/sign-in-core'
import { useFonts } from 'expo-font'
import type { ReactNode } from 'react'
import {
  ActivityIndicator,
  type ColorValue,
  Image,
  Platform,
  Pressable,
  StyleSheet,
  Text,
  type TextStyle,
  View,
} from 'react-native'
import Svg, { Path } from 'react-native-svg'

/**
 * The "Continue with Apple / Google / Discord" buttons, each drawn to its
 * owner's rules for a sign-in button. A brand's button is the brand's, not
 * the app's: its colours, logo and wording are never themed.
 *
 * The rules, the numbers and the artwork come from `sdk/brand-buttons` in the
 * BusinessDash repository (README.md there is the one source of truth; the
 * files under `assets/brand-buttons` and `assets/fonts` are copies of its
 * artwork).
 *
 * - Apple: Human Interface Guidelines, "Sign in with Apple". Black with a
 *   white logo and title on a light screen, white with black on a dark one.
 *   The title is the system font, medium, 43% of the button's height. The
 *   logo comes from ONE place: `AppleLogo` below.
 * - Google: "Sign in with Google" branding guidelines. Light: white fill,
 *   #747775 1px inside stroke, #1F1F1F title. Dark: #131314 fill, #8E918F
 *   stroke, #E3E3E3 title. Google's own colour "G" image at its own size,
 *   never recoloured. Google Sans Medium 14/20. iOS: 16 before the G, 12
 *   between G and title, 16 after. Web: 12 / 10 / 12. Android: Google's 40dp
 *   button scaled 1.2× to 48dp (G 24, title 17, spacing 14 / 12 / 14).
 * - Discord: discord.com/branding. Discord's white symbol, whole and in
 *   proportion, on Blurple (#5865F2), beside the word "Discord".
 *
 * Every provider button on a screen is the same height (44 on iOS and the
 * web, 48 on Android) and width. Pressed is 70% opacity and disabled 50%: a
 * brand is never recoloured to show state.
 */

/** The height every provider button shares. */
export const PROVIDER_BUTTON_HEIGHT = Platform.OS === 'android' ? 48 : 44

/** Google Sans Medium, under the OFL (assets/fonts/GoogleSans-OFL.txt). */
const GOOGLE_SANS = 'GoogleSans-Medium'

type Look = {
  fill: ColorValue
  stroke?: ColorValue
  ink: ColorValue
  logo: ReactNode
  /** The logo's footprint, which the spinner takes while this provider is busy. */
  logoSize: { width: number; height: number }
  gap: number
  edge: number
  title: TextStyle
}

export function ProviderButton({
  id,
  title,
  onPress,
  disabled = false,
  busy = false,
  dark,
  radius = 12,
  neutralInk,
  neutralBorder,
}: {
  id: BdOAuthProvider
  /** "Continue with Google" and so on, from the screen's strings. */
  title: string
  onPress: () => void
  disabled?: boolean
  /** This provider's sign-in is under way: a spinner stands in for its logo. */
  busy?: boolean
  /** The screen is dark. */
  dark: boolean
  /** The screen's own corner radius. */
  radius?: number
  /** Text and outline for a provider with no rules of its own (GitHub…). */
  neutralInk: ColorValue
  neutralBorder: ColorValue
}) {
  // Loaded once for the app; until then (or if it cannot load) the title is
  // the system font at the same weight.
  const [googleSans] = useFonts({ [GOOGLE_SANS]: require('../../assets/fonts/GoogleSans-Medium.ttf') })
  const height = PROVIDER_BUTTON_HEIGHT
  const look =
    id === 'apple'
      ? appleLook(height, dark)
      : id === 'google'
        ? googleLook(dark, googleSans)
        : id === 'discord'
          ? discordLook(height)
          : neutralLook(id, neutralInk, neutralBorder)

  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled, busy }}
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => [
        styles.button,
        {
          height,
          borderRadius: radius,
          backgroundColor: look.fill,
          // React Native draws a border inside the box: the stroke never
          // makes one button bigger than the next.
          borderWidth: look.stroke ? 1 : 0,
          borderColor: look.stroke,
          paddingHorizontal: look.edge,
          gap: look.gap,
          // The one whose sign-in is under way stays whole.
          opacity: disabled && !busy ? 0.5 : pressed ? 0.7 : 1,
        },
      ]}
    >
      <View style={[styles.logo, look.logoSize]} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
        {busy ? <ActivityIndicator size="small" color={look.ink} /> : look.logo}
      </View>
      {/* The proportions are the brand's, so the phone's text size does not
          stretch them; a long translation shrinks to fit. */}
      <Text
        allowFontScaling={false}
        numberOfLines={1}
        adjustsFontSizeToFit
        minimumFontScale={0.8}
        style={[styles.title, look.title, { color: look.ink }]}
      >
        {title}
      </Text>
    </Pressable>
  )
}

// MARK: Apple

function appleLook(height: number, dark: boolean): Look {
  const ink = dark ? '#000000' : '#FFFFFF'
  return {
    fill: dark ? '#FFFFFF' : '#000000',
    ink,
    logo: <AppleLogo buttonHeight={height} color={ink} />,
    logoSize: { width: appleLogoWidth(height), height },
    // The logo's own side padding sets the gap to the title.
    gap: 0,
    edge: 16,
    // The system font, medium, 43% of the button's height: 19 at 44, 21 at 48.
    title: { fontSize: Math.round(height * 0.43), fontWeight: '500' },
  }
}

/*
 * ─────────────────────────────────────────────────────────────────────────
 * THE APPLE LOGO: the ONE place it comes from.
 *
 * PLACEHOLDER, TO BE REPLACED. Apple allows only its own artwork (Apple
 * Design Resources, "logo for a button with text") on this button; a drawn
 * or icon-set logo is not allowed. That download needs Apple's licence
 * accepted by the account owner, so the files are not in the repository yet.
 * Until they are, this component draws the mark the starter already had.
 *
 * When `sdk/brand-buttons/apple/apple-logo-white.svg` and
 * `apple-logo-black.svg` arrive:
 *   1. copy both into `assets/brand-buttons/`;
 *   2. make `AppleLogo` show the white file when `color` is white and the
 *      black file when it is black, `buttonHeight` tall, whole: not cropped
 *      and with no padding added (the file's own side padding sets the gap
 *      to the title, which is why the button's gap is 0), and make
 *      `appleLogoWidth` the file's width at that height;
 *   3. delete `APPLE_LOGO_PLACEHOLDER`.
 * Nothing else draws an Apple logo. Do not draw a new one here.
 * ─────────────────────────────────────────────────────────────────────────
 */
function AppleLogo({ buttonHeight, color }: { buttonHeight: number; color: ColorValue }) {
  const box = applePlaceholderBox(buttonHeight)
  return (
    <View style={{ width: appleLogoWidth(buttonHeight), height: buttonHeight, justifyContent: 'center' }}>
      <Svg width={box} height={box} viewBox="0 0 24 24">
        <Path d={APPLE_LOGO_PLACEHOLDER} fill={color} />
      </Svg>
    </View>
  )
}

/** The placeholder sits in a square 44% of the button's height, beside the title at about the title's own height. */
function applePlaceholderBox(buttonHeight: number): number {
  return buttonHeight * 0.44
}

/** The width the logo takes in the button (the placeholder's square and a 2 gap to the title). */
function appleLogoWidth(buttonHeight: number): number {
  return applePlaceholderBox(buttonHeight) + 2
}

/**
 * PLACEHOLDER (see `AppleLogo`): the mark this starter drew before Apple's
 * artwork was available, in a 24 × 24 box. Not Apple's file. Replace, never
 * redraw.
 */
const APPLE_LOGO_PLACEHOLDER =
  'M16.37 12.6c-.02-2.2 1.8-3.26 1.88-3.31-1.03-1.5-2.62-1.7-3.18-1.73-1.35-.14-2.64.8-3.33.8-.69 0-1.74-.78-2.87-.76-1.47.02-2.83.86-3.59 2.18-1.53 2.66-.39 6.6 1.1 8.75.73 1.05 1.6 2.24 2.73 2.2 1.1-.05 1.51-.71 2.84-.71 1.32 0 1.7.71 2.86.69 1.18-.02 1.93-1.07 2.65-2.13.84-1.22 1.18-2.4 1.2-2.46-.03-.01-2.3-.88-2.32-3.5zM14.2 6.13c.6-.73 1.01-1.75.9-2.76-.87.04-1.92.58-2.54 1.3-.56.64-1.05 1.67-.92 2.66.97.08 1.96-.49 2.56-1.2z'

// MARK: Google

function googleLook(dark: boolean, fontLoaded: boolean): Look {
  // Android: Google's 40dp button scaled 1.2× to 48dp, proportions kept.
  const android = Platform.OS === 'android'
  const g = android ? 24 : 20
  return {
    fill: dark ? '#131314' : '#FFFFFF',
    stroke: dark ? '#8E918F' : '#747775',
    ink: dark ? '#E3E3E3' : '#1F1F1F',
    // Google's own "G", on the fill Google ships it on: white, or #131314 in
    // the dark. Never a drawn G. (@2x / @3x / @4x files sit beside each.)
    logo: (
      <Image
        source={
          dark
            ? require('../../assets/brand-buttons/g_dark.png')
            : require('../../assets/brand-buttons/g_light.png')
        }
        style={{ width: g, height: g }}
        accessibilityIgnoresInvertColors
      />
    ),
    logoSize: { width: g, height: g },
    gap: Platform.OS === 'web' ? 10 : 12,
    edge: Platform.OS === 'ios' ? 16 : android ? 14 : 12,
    title: {
      // 14 / 20, or 17 / 24 scaled on Android.
      fontSize: android ? 17 : 14,
      lineHeight: android ? 24 : 20,
      ...(fontLoaded ? { fontFamily: GOOGLE_SANS } : { fontWeight: '500' }),
    },
  }
}

// MARK: Discord

/**
 * Discord's own symbol: the one path of `Discord-Symbol-White.svg`
 * (`assets/brand-buttons/`, from discord.com/branding), character for
 * character, in its 126.644 × 96 box. Never edit, recolour or crop it; if
 * Discord's file changes, copy the new `d` here.
 */
const DISCORD_SYMBOL = { width: 126.644, height: 96 }
const DISCORD_SYMBOL_WHITE =
  'M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z'

function discordLook(height: number): Look {
  // 18 tall in a 44 button, 20 in a 48 one; the width follows the artwork.
  const tall = height >= 48 ? 20 : 18
  const wide = (tall * DISCORD_SYMBOL.width) / DISCORD_SYMBOL.height
  return {
    fill: '#5865F2',
    ink: '#FFFFFF',
    logo: (
      <Svg width={wide} height={tall} viewBox={`0 0 ${DISCORD_SYMBOL.width} ${DISCORD_SYMBOL.height}`}>
        <Path d={DISCORD_SYMBOL_WHITE} fill="#FFFFFF" />
      </Svg>
    ),
    logoSize: { width: wide, height: tall },
    gap: 12,
    edge: 16,
    // The system font, semibold, 17.
    title: { fontSize: 17, fontWeight: '600' },
  }
}

// MARK: Everyone else

/** Marks for providers with no rules of their own, in a 24 × 24 box, drawn in the screen's text colour. */
const NEUTRAL_MARKS: Partial<Record<BdOAuthProvider, string>> = {
  github:
    'M12 .5a11.5 11.5 0 0 0-3.64 22.41c.58.1.79-.25.79-.56v-2c-3.2.7-3.88-1.37-3.88-1.37-.52-1.33-1.28-1.69-1.28-1.69-1.05-.71.08-.7.08-.7 1.16.08 1.77 1.19 1.77 1.19 1.03 1.77 2.7 1.26 3.36.96.1-.75.4-1.26.73-1.55-2.55-.29-5.24-1.28-5.24-5.68 0-1.26.45-2.28 1.19-3.09-.12-.29-.52-1.46.11-3.04 0 0 .97-.31 3.17 1.18a10.9 10.9 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.63 1.58.23 2.75.11 3.04.74.81 1.19 1.83 1.19 3.09 0 4.41-2.69 5.38-5.26 5.67.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 12 .5z',
}

function neutralLook(id: BdOAuthProvider, ink: ColorValue, border: ColorValue): Look {
  const mark = NEUTRAL_MARKS[id]
  return {
    fill: 'transparent',
    stroke: border,
    ink,
    logo: mark ? (
      <Svg width={18} height={18} viewBox="0 0 24 24">
        <Path d={mark} fill={ink} />
      </Svg>
    ) : null,
    logoSize: { width: 18, height: 18 },
    gap: 10,
    edge: 16,
    title: { fontSize: 16, lineHeight: 20, fontWeight: '600' },
  }
}

const styles = StyleSheet.create({
  button: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
  },
  logo: { alignItems: 'center', justifyContent: 'center' },
  title: { flexShrink: 1, includeFontPadding: false },
})
