import {
  type BdOAuthProvider,
  type BdSignInField,
  type BdSignInSession,
  type BdSignInStart,
  BdSignInError,
  DEFAULT_SIGN_IN_STRINGS,
  type SignInController,
  createSignInController,
  parseOAuthProviders,
  signInPalette,
} from '@businessdash/sdk/sign-in-core'
import {
  type ComponentRef,
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  useSyncExternalStore,
} from 'react'
import {
  ActivityIndicator,
  type ColorValue,
  Image,
  type ImageSourcePropType,
  Pressable,
  ScrollView,
  StyleSheet,
  type TextInput,
  type TextInputProps,
  View,
  useColorScheme,
} from 'react-native'

import { appSignInBackend, continueWithProvider } from '@/bd/auth'
import { BdButton, BdText, BdTextField } from '@/bd-forms'
import { BdFormContext, defaultStrings, resolveTheme } from '@/bd-forms/theme'

import { ProviderButton } from './ProviderButton'
import { styles as ui } from './shop'

/**
 * The "Continue with …" buttons to show, from EXPO_PUBLIC_BD_OAUTH_PROVIDERS
 * (`google,apple,discord`). Unset or empty: email and password only.
 */
const OAUTH_PROVIDERS = parseOAuthProviders(process.env.EXPO_PUBLIC_BD_OAUTH_PROVIDERS)

/**
 * The business's own sign-in screen — the same screen as `<BdSignIn>` on the
 * web, the Swift `BdSignInView` and the Kotlin `BdSignIn`, drawn with this
 * app's BdForm controls:
 *
 * - its name, logo and brand colours from BD (Settings → Branding): the
 *   primary on the main button, the secondary on links;
 * - each box checked when the person leaves it, and every box when they press
 *   the button — the SDK's checks, the same rules BD runs again;
 * - password sign-in, create account and reset with an emailed code, and
 *   "Continue with Google / Apple / GitHub / Discord" — whichever the business
 *   offers — all through WorkOS, behind BD's `auth/customer/*` routes.
 */
export function SignInScreen({
  start = 'signIn',
  tagline,
  logo,
  onSignedIn,
}: {
  start?: BdSignInStart
  /** A line under the sign-in title. */
  tagline?: string
  /** The app's own logo. Without one, the logo from BD's branding settings. */
  logo?: ImageSourcePropType
  onSignedIn: (session: BdSignInSession) => void | Promise<void>
}) {
  const backend = useMemo(() => appSignInBackend(), [])
  const signedIn = useRef(onSignedIn)
  signedIn.current = onSignedIn

  const [controller, setController] = useState<SignInController | null>(null)
  useEffect(() => {
    if (!backend) return
    const next = createSignInController({
      backend,
      start,
      tagline: tagline ?? null,
      // No address bar here: provider sign-ins come back through the auth
      // session (continueWithProvider), not through the page's URL.
      currentUrl: null,
      // EXPO_PUBLIC_BD_OAUTH_PROVIDERS: which "Continue with …" buttons to
      // show. Unset or empty: email and password only.
      oauthProviders: OAUTH_PROVIDERS,
      onSignedIn: (session) => signedIn.current(session),
    })
    setController(next)
    void next.load()
    return () => next.destroy()
  }, [backend, start, tagline])

  const subscribe = useCallback(
    (listener: () => void) => controller?.subscribe(listener) ?? (() => {}),
    [controller],
  )
  const snap = useSyncExternalStore(subscribe, () => controller?.getSnapshot() ?? null)

  const dark = useColorScheme() === 'dark'
  const palette = signInPalette(snap?.options.primaryColor, snap?.options.secondaryColor)
  const theme = useMemo(
    () =>
      resolveTheme(
        palette ? { colors: { tint: palette.accent, onTint: palette.onAccent } } : undefined,
        dark,
      ),
    [palette?.accent, palette?.onAccent, dark],
  )
  const linkColor: ColorValue = palette ? (dark ? palette.linkDark : palette.link) : theme.colors.tint

  const [oauthBusy, setOauthBusy] = useState<BdOAuthProvider | null>(null)
  const [oauthProblem, setOauthProblem] = useState<string | null>(null)

  const inputs = useRef<Partial<Record<BdSignInField, ComponentRef<typeof TextInput> | null>>>({})
  useEffect(() => {
    if (snap?.focus) inputs.current[snap.focus]?.focus()
  }, [snap?.focusTick])

  if (!backend) {
    return (
      <View style={styles.center}>
        <BdText variant="caption" style={styles.centerText}>
          Sign-in needs EXPO_PUBLIC_BD_PK (a publishable key) — see .env.example.
        </BdText>
      </View>
    )
  }
  if (!controller || !snap) {
    return (
      <View style={styles.center}>
        <ActivityIndicator />
      </View>
    )
  }

  const c = theme.colors
  const strings = DEFAULT_SIGN_IN_STRINGS
  const busy = snap.busy || oauthBusy !== null
  const creating = snap.step.kind === 'createAccount'
  const problem = oauthProblem ?? snap.problem
  const logoSource = logo ?? (snap.options.logoUrl ? { uri: snap.options.logoUrl } : null)
  const names = snap.fields.filter((f) => f === 'firstName' || f === 'lastName')
  const boxes = snap.fields.filter((f) => f !== 'firstName' && f !== 'lastName')
  const order = [...names, ...boxes]

  async function provider(id: BdOAuthProvider) {
    if (busy || !backend) return
    setOauthBusy(id)
    setOauthProblem(null)
    try {
      const outcome = await continueWithProvider(backend, id)
      if (outcome.status === 'signed-in') await signedIn.current(outcome.session)
    } catch (error) {
      setOauthProblem(
        error instanceof BdSignInError ? error.message : BdSignInError.unavailable().message,
      )
    } finally {
      setOauthBusy(null)
    }
  }

  function submit() {
    setOauthProblem(null)
    void controller?.submit()
  }

  function field(name: BdSignInField) {
    const index = order.indexOf(name)
    const last = index === order.length - 1
    return (
      <View key={name} style={name === 'firstName' || name === 'lastName' ? styles.half : undefined}>
        <BdTextField
          label={label(name)}
          value={snap?.values[name] ?? ''}
          isError={Boolean(snap?.errors[name])}
          editable={!busy}
          inputRef={(node) => {
            inputs.current[name] = node
          }}
          onChangeText={(text) => {
            setOauthProblem(null)
            controller?.setValue(name, text)
          }}
          onBlur={() => controller?.blur(name)}
          returnKeyType={last ? 'go' : 'next'}
          submitBehavior={last ? 'blurAndSubmit' : 'submit'}
          onSubmitEditing={() => {
            const next = order[index + 1]
            if (next) inputs.current[next]?.focus()
            else submit()
          }}
          {...traits(name, creating)}
        />
        {snap?.errors[name] ? (
          <BdText variant="error" style={styles.under}>
            {snap.errors[name]}
          </BdText>
        ) : (name === 'password' || name === 'newPassword') && snap?.hint ? (
          <BdText variant="caption" style={styles.under}>
            {snap.hint}
          </BdText>
        ) : null}
      </View>
    )
  }

  return (
    <BdFormContext.Provider value={{ theme, strings: defaultStrings }}>
      <View style={[styles.flex, { backgroundColor: c.background }]}>
        <ScrollView
          automaticallyAdjustKeyboardInsets
          contentContainerStyle={styles.content}
          keyboardShouldPersistTaps="handled"
        >
          {logoSource ? (
            <Image source={logoSource} style={styles.logo} resizeMode="contain" accessibilityIgnoresInvertColors />
          ) : null}
          <BdText variant="title" accessibilityRole="header">
            {snap.title}
          </BdText>
          {snap.subtitle ? <BdText variant="caption">{snap.subtitle}</BdText> : null}

          {snap.providers.length > 0 ? (
            <View style={styles.stack}>
              {snap.providers.map((p) => (
                <ProviderButton
                  key={p.id}
                  id={p.id}
                  title={p.label}
                  disabled={busy}
                  busy={oauthBusy === p.id}
                  onPress={() => void provider(p.id)}
                  dark={dark}
                  // The screen's own radius.
                  radius={theme.variant === 'ios' ? 12 : 22}
                  neutralInk={c.text}
                  neutralBorder={c.border}
                />
              ))}
            </View>
          ) : null}

          {snap.providers.length > 0 && snap.fields.length > 0 ? (
            <View style={styles.divider}>
              <View style={[styles.rule, { backgroundColor: c.separator }]} />
              <BdText variant="caption">{strings.or}</BdText>
              <View style={[styles.rule, { backgroundColor: c.separator }]} />
            </View>
          ) : null}

          <View style={styles.stack}>
            {names.length > 0 ? <View style={styles.row}>{names.map(field)}</View> : null}
            {boxes.map(field)}
          </View>

          {problem ? (
            <BdText variant="error" accessibilityLiveRegion="polite" accessibilityRole="alert">
              {problem}
            </BdText>
          ) : null}
          {snap.notice ? (
            <BdText variant="caption" accessibilityLiveRegion="polite">
              {snap.notice}
            </BdText>
          ) : null}

          <BdButton title={snap.primaryLabel} onPress={submit} busy={snap.busy} disabled={busy} />

          <View style={styles.links}>
            {snap.links.map((l) => (
              <Pressable
                key={l.id}
                accessibilityRole="link"
                disabled={busy}
                style={ui.textButton}
                onPress={() => {
                  setOauthProblem(null)
                  controller.follow(l.id)
                }}
              >
                <BdText variant="label" color={linkColor}>
                  {l.label}
                </BdText>
              </Pressable>
            ))}
          </View>
        </ScrollView>
      </View>
    </BdFormContext.Provider>
  )
}

function label(field: BdSignInField): string {
  const s = DEFAULT_SIGN_IN_STRINGS
  return {
    firstName: s.firstName,
    lastName: s.lastName,
    email: s.email,
    password: s.password,
    code: s.code,
    newPassword: s.newPassword,
  }[field]
}

type Traits = Pick<
  TextInputProps,
  | 'autoComplete'
  | 'textContentType'
  | 'autoCapitalize'
  | 'autoCorrect'
  | 'keyboardType'
  | 'secureTextEntry'
  | 'maxLength'
>

/** Autofill, keyboard and secure entry for each box. */
function traits(field: BdSignInField, creating: boolean): Traits {
  const plain = { autoCapitalize: 'none', autoCorrect: false } as const
  switch (field) {
    case 'firstName':
      return { autoComplete: 'given-name', textContentType: 'givenName', autoCapitalize: 'words', autoCorrect: false }
    case 'lastName':
      return { autoComplete: 'family-name', textContentType: 'familyName', autoCapitalize: 'words', autoCorrect: false }
    case 'email':
      return { ...plain, autoComplete: 'email', textContentType: 'emailAddress', keyboardType: 'email-address' }
    case 'password':
      return creating
        ? { ...plain, secureTextEntry: true, autoComplete: 'new-password', textContentType: 'newPassword' }
        : { ...plain, secureTextEntry: true, autoComplete: 'current-password', textContentType: 'password' }
    case 'newPassword':
      return { ...plain, secureTextEntry: true, autoComplete: 'new-password', textContentType: 'newPassword' }
    case 'code':
      return { autoComplete: 'one-time-code', textContentType: 'oneTimeCode', keyboardType: 'number-pad', maxLength: 6 }
  }
}

const styles = StyleSheet.create({
  flex: { flex: 1 },
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', padding: 24 },
  centerText: { textAlign: 'center' },
  content: { padding: 24, paddingTop: 48, gap: 16, maxWidth: 480, width: '100%', alignSelf: 'center' },
  logo: { height: 48, width: 160, marginBottom: 8 },
  stack: { gap: 12 },
  row: { flexDirection: 'row', gap: 12 },
  half: { flex: 1 },
  under: { marginTop: 4 },
  divider: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  rule: { flex: 1, height: StyleSheet.hairlineWidth },
  links: { alignItems: 'center' },
})
