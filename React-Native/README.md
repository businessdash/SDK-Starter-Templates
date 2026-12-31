# BD SDK — React Native (Expo) starter

The one mobile starter that **reuses `@businessdash/sdk` directly**. Laravel, Phoenix, Swift, Flutter, Kotlin and Vapor all hand-write a client because the SDK is TypeScript; React Native *is* JavaScript, so it imports the real thing.

## Two things make that work

### 1. Import from `/native`, never the root

The root export re-exports the auth handler, which calls `Buffer.from(state, 'base64url')`. `Buffer` is a Node global React Native doesn't provide and Metro doesn't polyfill.

The call sits inside a function, so the root import **appears** to work — right up until a sign-in callback is decoded and it throws `ReferenceError: Buffer is not defined` in production, on a device, in front of a customer.

`@businessdash/sdk/native` is the same data layer with the server-only surface removed: no auth handler, no same-origin proxy, no `node:crypto` revalidation verifier. None of those mean anything in an app anyway — they're things a *server* mounts.

### 2. Metro needs package exports on

Subpath exports don't resolve without it, and the failure reads like a missing dependency rather than a resolver setting. `metro.config.js` sets it explicitly:

```js
config.resolver.unstable_enablePackageExports = true
```

Recent Expo SDKs default this to true. It's set anyway — "the default changed" isn't something a starter should depend on, and setting it when it's already true costs nothing.

## The token rule

`EXPO_PUBLIC_` vars are inlined into the JS bundle at build time, so anything here ships in the app. This app can only hold a **publishable `pk_…` token**, and `getBd()` throws on anything else, including a secret `bd_…` key, rather than letting a secret reach the store.

Barely limiting: the publishable scope set covers the entire customer-facing surface — storefront, cart, checkout, blog, marketing content, chat, forms, **the whole customer portal**, sign-in, and public custom-object reads. **No backend-for-frontend is needed.**

Expo is also the only mobile target with a real public-prefix convention. That prefix is an instruction to the bundler — *publish this* — so it is exactly and only correct for values that are safe to publish. Every var in `.env.example` is.

## Setup

```sh
cp .env.example .env
# Fill EXPO_PUBLIC_BD_SITE_ID and EXPO_PUBLIC_BD_PK

npm install
npx expo start
```

**With no env at all the app still launches** — screens render empty states and a setup banner. A starter you can't run before signing up isn't a starter.

For the schema + custom-database flows:

```sh
npm run sync-schema          # push bd.config.ts to BD's draft slot
npm run sync-data-model      # push the todos data model (+ generated form)
npm run seed                 # upsert the rows in ./bd-records
npm run view-data-model      # what's LIVE in BD right now
```

The CLI is Node, and it is the **only** part of any starter that needs Node.
It runs through `tsx` so the TypeScript config files load on any supported
Node version — the schema artifact carries a canonical checksum the platform
verifies, and reimplementing that in another language would mean matching the
canonicalisation byte for byte.

Seeding is language-neutral: `bd-records/` is plain JSON, identical across
every starter. Only the *schema* files are TypeScript.

Unlike the other non-web starters, the SDK here is a **real runtime
dependency** — the app imports it — so the CLI comes along for free rather
than being a dev-only escape hatch.

## The shape

```
app/                       expo-router
  (tabs)/index.tsx         the store: rating, search, categories, filters, grid
  (tabs)/cart.tsx          cart, coupon + Stripe hand-off
  (tabs)/blog.tsx          the blog: topics, tags, pinned first
  (tabs)/chat.tsx          Front Desk
  (tabs)/account.tsx       sign-in screen + portal
  product/[id].tsx         a product: options, add-ons, reviews, rails
  wishlist.tsx, compare.tsx
  reviews.tsx              the business's reviews + writing one
  plans.tsx, members.tsx   the plans, and a screen only customers with one can open
  blog/[slug].tsx          a post, likes, comments
  checkout/success.tsx     back from Stripe (bdstarter://checkout/success)
src/bd/
  client.ts    the two clients + the pk_ guard
  session.ts   session token → SecureStore, visitor id → AsyncStorage
  customer.ts  the signed-in customer, and their portal client
  paywall.ts   what the customer may open, one answer for the whole app
  cart-count.ts  the Cart tab's badge
  auth.ts      sign-in backend (BD's auth/customer/*) + provider links
  useBd.ts     useLoad / useVisitorToken
  money.ts     cents vs decimal
  useChat.ts   the polling chat loop
src/shop/      the rules every BD starter shares
  shop.ts      product shaping: photos per option, "from" prices, specs
  blog.ts      the post HTML allowlist, reading time
  reviews.ts   the summary, platforms, links, checking a review
  post-blocks.ts  a post's HTML as native blocks
  saved.ts     wishlist, compare, recently viewed (AsyncStorage)
  plans.ts     the Plans screen's words, its setting, and opening checkout
  paywall.ts   how the paywall asks BD
src/components/
  shop.tsx     stars, product card, save buttons, compare bar, rails
  product-parts.tsx  the product page's parts
  store-parts.tsx    the store list's and the cart's parts
  blog-parts.tsx     the blog's and a post's parts
  review-parts.tsx   the reviews' parts
  plan-parts.tsx     the Plans screen's parts
  Paywall.tsx  shows what's inside only to customers with a plan
  PostBody.tsx a post drawn with Text and Image
  SignInScreen.tsx  the business's own sign-in screen
```

## The store, the blog and reviews

The same shop, blog and reviews as the web starters and the Swift app, as native screens. `src/shop/shop.ts`, `blog.ts` and `reviews.ts` are the web starters' own files, so a product shows the same photos for the same option, a post keeps the same HTML, and a review is checked the same way on every platform.

- **Store.** The business's rating at the top (it opens Reviews), search, category chips with counts, and a sheet for price, rating and sort (`storefront.listProductsWithMeta`). Each card has its badges (Best seller, New, Sale), stars, a "From" or sale price, Low stock, and ♡ / ⇄ to save it or pick it to compare.
- **Product.** Photos for the chosen style, style and option buttons (sizes smallest first; sold-out ones struck through), the price for what's chosen, quantity, add to cart, add-ons, features and specs, reviews with "Show more", "You may also like" and "Recently viewed".
- **Wishlist and compare.** Kept on the phone in AsyncStorage (`src/shop/saved.ts`); nothing reaches the server. Compare holds four products side by side: price, rating, category, options and every spec.
- **Cart.** Quantity, remove, a coupon, clear, the subtotal, and checkout in Stripe's page. Stripe sends the customer back to `bdstarter://checkout/success`, where the app says whether the order is paid. The Cart tab shows how many things are in it.
- **Blog.** Topics, tags and pinned posts first, older posts on demand. A post is drawn natively from its HTML (`postBlocks`): headings, lists, quotes, code, photos with captions, tables; links open in the browser, mail or phone app, and nothing in a post runs in the app. A signed-in customer can like and comment; a members-only post asks them to sign in.
- **Reviews.** The average with a bar per star, Google / Yelp / Other filters, each review with its photos, Verified and a link to it on Google or Yelp, and "Show more". A signed-in customer can write one (stars, an optional title, the review); the business approves it before it shows.

Set `EXPO_PUBLIC_BD_SITE_URL` to your website's address and products and posts get a Share button that links to their web page.

### Laying out the screens your way

Every screen is laid out from exported components, each taking plain values and callbacks rather than the screen's state, so you can rearrange, restyle, drop or replace any of them, or lay out a screen of your own:

- **Product page** (`src/components/product-parts.tsx`): `ProductGallery`, `ProductTitle`, `ProductPriceText`, `StockNote`, `VariantPicker`, `OptionPicker` / `OptionRow`, `QuantityStepper`, `AddToCartButton`, `ProductNotice`, `ShareButton`, `ProductDetails`, `ProductAddons` / `AddonRow`, `ProductReviews` / `ProductReviewRow`.
- **Store and cart** (`store-parts.tsx`, `shop.tsx`): `StoreSearchField`, `WishlistLink`, `CategoryChips`, `StoreResultsBar`, `StoreFiltersSheet`, `StoreEmpty`, `ProductCard`, `ProductBadge`, `SaveButtons`, `CompareBar`, `ProductRail`, `ReviewStrip`, `CartLine`, `CouponField`, `CartSummary`; and the small pieces `Stars`, `Chip`, `ChipRow` and `EmptyNote`.
- **Blog** (`blog-parts.tsx`): `BlogFilters`, `PostCard`, `PostMeta`, `PostCover`, `PostBody` (`PostBody.tsx`), `PostForm`, `MembersOnly`, `PostCta`, `PostTags`, `LikeButton`, `PostComments` / `CommentRow`.
- **Plans** (`plan-parts.tsx`): `PlansHeader`, `PlansNote`, `HeldPlanBanner`, `PlanPeriodPicker`, `PlanCards` / `PlanCard`, `PlanComparison`; and `Paywall` (`Paywall.tsx`).
- **Reviews** (`review-parts.tsx`): `ReviewSummaryCard`, `ReviewSourceFilter`, `ReviewCard`, `ReviewWriter`.

The rules the parts follow are `src/shop/shop.ts`'s:

```tsx
const price = priceFor(view, variantId, chosen)

<ProductGallery urls={galleryFor(view, variantId)} name={view.name} width={width} />
<ProductPriceText price={price} />
<VariantPicker variants={view.variants} selected={variantId} onSelect={setVariantId} />
{optionGroupsFor(view, variantId).map((group) => (
  <OptionPicker key={group.id} group={group} selected={chosen[group.id] ?? null}
    onSelect={(id) => setChosen({ ...chosen, [group.id]: id })} />
))}
<AddToCartButton price={price} adding={false} hasOptions onPress={addToCart} />
```

`pnpm test:shop` runs the shared rules' tests, including the post-HTML cases every BD starter checks its port against (`src/shop/__tests__/post-html-parity.json`).

<!-- [bd:tailwind] -->
## Tailwind CSS (NativeWind)

Tailwind is set up for your own screens through [NativeWind](https://www.nativewind.dev): give any React Native component a `className`, such as `<View className="flex-1 items-center p-4">`. `src/tailwind.css` is imported by `app/_layout.tsx`; `metro.config.js` wraps the Metro config with NativeWind, and `postcss.config.mjs` runs Tailwind's PostCSS plugin. `nativewind-env.d.ts` types the `className` prop. The starter's screens use `StyleSheet` and no Tailwind classes, so they look the same with it or without it.

NativeWind 5, the version that runs on Tailwind 4, is a release candidate (`5.0.0-rc.1`, with `react-native-css` `3.1.0-rc.1`). Update both together when it's released. Its CSS compiler only works with lightningcss 1.30.1, so `package.json` pins that version (`pnpm.overrides`); newer ones fail the build with "failed to deserialize; expected an object-like struct named Specifier". Try removing the pin when you update NativeWind.

<!-- [/bd:tailwind] -->
## Five things that will bite you

**1. Every list response is keyed `items`.** Not `products`, not `posts`, not `reviews`. Reading the wrong key yields `undefined`, not an error — so a screen renders "no products" against a full catalog and nothing looks broken. This one cost me every other starter in this repo before a typed harness caught it.

**2. A single blog post arrives wrapped.** `getPost(slug)` returns `{ post, access }`, where `access` is `granted` or `paywall`. A paywalled post comes back **truncated**, not absent, so ignoring the flag renders a teaser as the whole article.

**3. Money has two shapes.** Product, subscription and invoice totals are **integer cents**; cart `unitPrice`/`subtotal` arrive **decimal**. `cents()` and `amount()` are separate functions so you pick deliberately.

**4. Checkout returns `stripeUrl`, not `url`.** Open it with `expo-web-browser`; no card data touches this process, which keeps the app out of PCI scope.

**5. Two clients, different surfaces.** `createBdClient` is content + commerce. `createBdApiClient` is where `chatbot`, `auth` and the site-scoped `dataModel` live. Both are exposed rather than papered over, because reaching for the wrong one fails as "property is undefined".

## Sign-in is the app's own screen

Signed in, the Account tab is the customer's own page, the same as the web
starters': a greeting, **Your plan** (cancel at the end of the paid period, or
keep it while a cancel is pending), **Current jobs** and **Past jobs** with
"Leave a review" on each, then sign out and delete the account. Plans and
Members are in the header, signed in or out. The
parts are in `src/components/account-parts.tsx`, the rules in
`src/shop/account.ts`.

The Account tab shows `SignInScreen` — the same screen as `<BdSignIn>` on the web and the Swift / Kotlin starters' native ones, drawn with this app's BdForm controls: the business's name, logo and brand colours from BD (primary on the button, secondary on links), each box checked when you leave it and all of them when you press the button, password sign-in, create account and reset with an emailed code. It runs on the SDK's `createSignInController` (`@businessdash/sdk/sign-in-core`), against BD's `auth/customer/*` routes with the publishable key. WorkOS is underneath every step.

"Continue with Google / Apple / GitHub / Discord" (whichever `EXPO_PUBLIC_BD_OAUTH_PROVIDERS` lists, e.g. `google,apple,discord`, of those the business has switched on; empty shows none) opens WorkOS's page for the provider with `WebBrowser.openAuthSessionAsync`, which closes itself when the redirect fires and **returns the URL to the calling function** — no deep-link listener, no state stashed across an app restart. It comes back to `bdstarter://bd-oauth` (`Linking.createURL('bd-oauth')`, from the `scheme` in `app.json`) with a one-time code that only this sign-in's PKCE verifier can redeem. Nothing needs registering: BD accepts an app's own scheme.

## Plans and the members' screen

**Plans** (`app/plans.tsx`, laid out from `src/components/plan-parts.tsx`) opens from the Shop and Account tabs. It shows what you publish in Business Dash under Store, then Plans: a Monthly / Yearly switch, each plan's price and features, other ways to pay, a table comparing them, and the customer's own plan. Until you publish one it shows three sample plans, marked as samples, that can't be bought.

**Buying a plan is off to begin with.** App stores have their own rules about selling digital plans, so `EXPO_PUBLIC_BD_PLAN_CHECKOUT` decides, on Android and iOS alike:

- `off` (the default): the screen says plans can't be bought in the app and shows no prices or buy buttons. Customers who have a plan can still use it.
- `browser`: checkout opens in the browser, and the customer's plan is read again when they come back. On iOS it suits a copy you hand out yourself, or one sold only in the US App Store.

Check Google Play's and Apple's current payments rules before you turn it on for a copy you publish there. Checkout comes back to `bdstarter://plans`; if you change `scheme` in `app.json`, change `PLANS_URL` in `src/shop/plans.ts` too.

**Members** (`app/members.tsx`) is a screen only customers with a plan can open. Put the same check around anything:

```tsx
// A plan's key, an unlock's name, or null for any plan. `screen` is where to
// come back to after signing in.
<Paywall name="pro" screen="/members"><Report /></Paywall>
```

Every screen that asks shares one answer (`src/bd/paywall.ts`). A yes is kept for five minutes and a no isn't kept, so someone who has just paid gets in when they come back to the app, without signing out. Signing in or out clears it.

The check decides what the app draws. Anything built into the app can be read by whoever has the phone, so load private content from a server that checks the plan too.

## Chat is polling, and that's the API

There is no SSE or WebSocket anywhere in the Package API. `useChat` runs `createPersistedSession` → `postMessage` → `pollMessages` every 4s, and the effect's cleanup stops the loop: an interval left running in a mobile app burns battery and the org's rate limit for as long as the process lives. It de-duplicates on message id, because `since` only advances when the server returns a usable timestamp.

## Native forms

`src/bd-forms` renders a Live BusinessDash form with native views — no web view. It runs the SDK's own `createFormController`, the one every web binding uses, so conditions, steps, calculations, validation and the submit payload match the web exactly. iOS gets filled fields, system colors and page sheets; Android gets Material 3 outlined fields, dynamic color and bottom sheets.

```tsx
<BdForm form="contact" client={getBd()} pickFiles={pickFiles} renderIcon={renderIcon} />
```

The **Form** tab shows a built-in sample with every kind of field. It submits nowhere and logs the payload to the Metro console. Set `EXPO_PUBLIC_BD_FORM` in `.env` to a Live form's slug to show that form instead.

`src/bd-forms` needs only `@businessdash/sdk` (0.9.93+) and `react-native-safe-area-context`, so the folder copies into any app. File picking and icons need native modules, so they're wired in `src/bd/forms.tsx` with `expo-document-picker`, `expo-image-picker` and `react-native-svg`. `pnpm test:forms` runs the renderer's logic tests.

Full guide: [Native Forms (React Native)](https://businessdash.us/docs/developer/byFeature/forms/native-react-native).

## Your logo, the launch screen and beta sign-up

`BdLogo` (`src/bd/logo.tsx`) draws the business's logo and keeps it on the device; a new one from the dashboard replaces it with no app update. `LoadingScreen` shows it while the app gets ready.

`useBeta("my-beta")` (`src/bd/beta.ts`) reads a beta or waitlist and asks to join it.

The icon and the launch screen's picture are part of the app, so they can't follow the dashboard. Replace the placeholders before you ship: `assets/launch-logo.png`, and `icon` in `app.json`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## A picture with wrapped text

`BdWrappedImage` (`src/bd/wrapped-image.tsx`) wraps text around a picture. With less than 544 points of room, such as on a phone, the picture is full width and the text goes under it. It comes in a third, half or full width, on either side.

More in the docs: [Picture with wrapped text](https://businessdash.us/docs/developer/byFeature/wrapped-image).

## What this starter does not do

- **No screens for a single job, quote, invoice or contract.** The Account tab lists the customer's plan and jobs; the scopes allow the rest of the portal.
- **Few tests.** `pnpm test` runs the tests for the forms renderer, the shop rules, and the plans and paywall rules; the screens themselves have none.

## ⚠️ Verification

**The Account tab has run in the iPhone simulator, in Expo Go,** against a mock of BD's API: signing in, the plan with cancelling and keeping it, the jobs, and sending a review.

**The Form tab has run on a device.** The form was walked end to end on an Android 16 emulator in Expo Go: every step, validation and scroll-to-error, a condition, the searchable sheets, calculations, color, date and time pickers, a picked PDF uploading on submit, the success screen and reset, light and dark. On iOS it has been rendered in the simulator, light and dark, but not tapped through.

**The store, blog and reviews have run on the web, not yet on a device.** The Expo web build (react-native-web) was driven in a browser against a mock of BD's API at phone size: search, filters and sort, saving and comparing, a product with its options, add-ons, reviews and rails, adding to the cart, quantity and a coupon, the order screen, reviews with their filters, "Show more" and writing one signed in, the blog's topics and tags, a post, and liking and commenting signed in, with no console errors. Splitting the screens into parts left every screenshot of that walk-through unchanged, apart from the counts that each run adds to (likes, comments).

The rest is **bundled, not yet run on a device.** On Expo SDK 58 (React Native 0.88, React 19.3), `npx expo export --platform ios --platform android` bundles both platforms, `npx expo install --check` reports every dependency at the SDK's expected version, and `pnpm typecheck` passes. Every SDK call typechecks against the real published types (`createBdClient`, `createBdApiClient`, storefront, cart, checkout, chat, auth, blog, reviews, subscriptions, marketing) — that harness is what caught the `items` bug. Nobody has opened the chat, cart and order screens in a simulator yet.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. Your app
reads the giving page, posts the gift, and sends the donor to the Stripe URL it
gets back; BusinessDash records the gift, adds the donor as a contact, notifies
the org and emails the receipt. The full guide, with this starter's code in its
own tab: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

> `client.donations` needs `@businessdash/sdk` 0.9.91 or later, which this
> starter pins. An app made from an older copy upgrades zod in the same step,
> since 0.9.91 is built on zod 4: `pnpm up @businessdash/sdk zod@^4.6.7`.

With the app's publishable token (`EXPO_PUBLIC_BD_PK`):

```tsx
import { donationCoverFeeCents } from '@businessdash/sdk/native'
import * as WebBrowser from 'expo-web-browser'
import { getBd } from '../src/bd/client'

const bd = getBd()
const page = await bd?.donations.get()
if (bd && page && !page.unavailable) {
  const { url } = await bd.donations.startCheckout({
    amountCents: 2500,
    frequency: 'monthly',
    coverFees: true,
    donor: { name, email },
  })
  await WebBrowser.openBrowserAsync(url)
}
// Cover-fees label: donationCoverFeeCents(2500, page.coverFee)
```

Three rules:

- **Render `taxStatement` as given.** It says whether the gift is
  tax-deductible (it isn't, unless the org registered as a 501(c)(3) and
  entered its EIN), and it matches the receipt word for word. Don't write that
  sentence yourself.
- **Check `unavailable` first.** `"disabled"` or `"payments_not_ready"` means
  no form; show a fallback instead.
- **The key needs `donations:give`.** Keys made under Site Builder ▸ Developer
  include it by default; keys made before donations shipped don't, and scopes
  can't be added later, so mint a new key.
- **Leave the return URLs out.** The donor lands on the hosted thank-you page
  and closes the browser back into the app.
<!-- [/bd:donations] -->

## Data: environment, schema, seeding, CRUD

Everything below is the same in every starter — the CLI and the seed module are
the same tools whatever language the app is written in.

### 1. Environment variables

The commands below run on your computer, not in the app. They need two values:

| Variable | What it is |
|---|---|
| `BD_API_KEY` | A **secret** key, from the dashboard's API keys page. |
| `EXPO_PUBLIC_BD_SITE_ID` | Which site this app is. |
| `EXPO_PUBLIC_BD_PLAN_CHECKOUT` | `browser` lets customers buy a plan; `off` (the default) doesn't. See "Plans and the members' screen". |

Put `BD_API_KEY` in `.env.local`. `.env` already has the site.

> The secret key stays on your computer. The app itself only ever holds a
> publishable token (`pk_…`), because anyone can read what's inside an app.

### 2. Define and push a schema

`bd.data-model.config.ts` describes your database, and `bd.config.ts` your
pages. Change either one, then push it:

```sh
npm run sync-data-model -- --dry-run   # shows what would change
npm run sync-data-model                # your database
npm run sync-schema                    # your pages
npm run view-data-model                # what's live right now
```

`--dry-run` uploads nothing. Run it first, and on pull requests.

> A push lands in the **draft**. Making it live is a step you take in the
> dashboard (Site Builder → Site Data → Database), so a deploy can't drop a
> column.

### 3. Seed data

The rows in `bd-records/` are plain JSON (its README has the shape):

```sh
npm run seed -- --dry-run
npm run seed
```

Running it again updates the same rows rather than adding more. Make the
database live first, so the rows have somewhere to go.

To seed products, blog posts and coupons too, describe them in one file:

```ts
// businessdash.seed.ts
import { defineSeed } from '@businessdash/sdk/seed'

import schema from './bd.data-model.config'

export default defineSeed({
  dataModel: schema,
  records: { todos: [{ title: 'Order the parts', done: false }] },
  products: [{ name: 'Thermal survey', variants: [{ name: 'Standard', price: 249 }] }],
  posts: [{ title: 'Why surveys pay', slug: 'why-surveys-pay', content: '…' }],
  coupons: [{ code: 'WELCOME10', discountType: 'percent', value: 10 }],
})
```

```sh
npx tsx node_modules/@businessdash/sdk/dist/cli.js seed --dry-run
npx tsx node_modules/@businessdash/sdk/dist/cli.js seed
```

- **It refuses a change that would delete data** and names it. Pass `--yes`
  once you have decided.
- **Products and posts are created unpublished**, so nothing half-finished
  reaches your site or your followers.
- **Running it again is safe.** A coupon code or post address that's already
  taken is reported, and the rest still go in.
- **Products aren't sent to Stripe.** That is a separate step.

### 4. Forms

Forms are defined in the dashboard and fetched by slug — the schema drives the
rendering, so a field added there appears here without a deploy.

```sh
npx tsx node_modules/@businessdash/sdk/dist/cli.js sync-schema
```

### 5. CRUD against the custom database

**Reads** are on the site client:

```ts
const site = client.site(process.env.BD_SITE_ID!)

const page = await site.dataModel.listRecords({ object: 'projects' })
const everything = await site.dataModel.listAllRecords({ object: 'projects' })
```

**Writes** go through the seed module rather than a per-row method:

```ts
import { seedRecords, seedTargetFromEnv } from '@businessdash/sdk/seed'

await seedRecords(seedTargetFromEnv(), {
  projects: [
    {
      // Idempotent: a re-run updates this row rather than creating a second.
      universalIdentifier: 'riverside-retrofit',
      values: { title: 'Riverside retrofit', status: 'complete' },
    },
  ],
})
```

That is deliberate — writes are batched and keyed on row identity, so the same
call works for one row or nine hundred and re-running a deploy does not
duplicate anything.

Reads need the `data_model:read` scope, writes `data_model:write`.
