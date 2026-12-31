# BD SDK — Flutter starter

Three packages:

- **`packages/businessdash_sdk`** — the client, and the forms engine (`package:businessdash_sdk/forms.dart`). **Pure Dart**: it imports nothing from Flutter, so it analyzes, tests and runs anywhere Dart does — a server, a CLI, a test runner with no Flutter toolchain installed. Its only dependency is `http`.
- **`packages/businessdash_forms`** — `BdForm`, the widget that renders a Live BusinessDash form natively: Material controls on Android, Cupertino on iOS. See [Native forms](#native-forms).
- **the root package** — the Flutter app built on them: the store (product pages, wishlist, compare, cart and checkout), the blog, the business's reviews, Front Desk chat, and Form and Quiz tabs. See [The store, the blog and reviews](#the-store-the-blog-and-reviews).

The split is not tidiness. It means the part most likely to be wrong — decoding, error mapping, the access gate — is testable without an emulator, and stays reusable if you later want the same client in a Dart backend.

## The one rule that shapes everything here

**A mobile app ships its credential inside the artifact.** `strings` on an APK or IPA finds anything you bundle, so `BdClient` takes a **publishable `pk_…` token** only and throws on anything else, including a secret `bd_…` key, in release builds too.

That turns out to be barely limiting. The publishable scope set covers the entire customer-facing surface:

> storefront · cart · checkout · blog · marketing content · chat · forms · **the whole customer portal** · sign-in · public custom-object reads · careers

So **this app needs no backend-for-frontend.** Only operator/admin writes need a secret key, and a customer app never makes those.

## Setup

The client verifies on its own, with no Flutter installed:

```sh
cd packages/businessdash_sdk
dart pub get
dart analyze
dart test
```

The app:

```sh
flutter create --platforms=ios,android .   # once: the starter ships without platform folders
flutter pub get
flutter pub run flutter_native_splash:create      # the launch screen, once, or after changing it
flutter run \
  --dart-define=BD_SITE_ID=… \
  --dart-define=BD_PK=pk_… \
  --dart-define=BD_FORM=contact            # optional: a Live form for the Form tab
  --dart-define=BD_SITE_URL=https://…      # optional: your website, for a product's "Copy link"
```

Configuration comes from `--dart-define`, not a `.env` file. There is no env in an APK, and dart-defines are compiled in — which is exactly what an app credential is. **With no defines at all the app still launches**, showing a setup banner and empty states.

For the schema + custom-database flows:

```sh
npm install                  # dev-only, for the CLI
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


## What's in the client

```
packages/businessdash_sdk/lib/src/
  client.dart      transport, bearer, the access gate, the pk_ assert
  errors.dart      sealed exception hierarchy + isUnavailable
  models.dart      typed models for every fixed-shape surface
  resources.dart   storefront · cart · checkout · blog · reviews
                   subscriptions · marketing · forms · data model
  chat.dart        the polling chat API as a Stream
  bundle.dart      key-path reads for the two schema-driven surfaces
  money.dart       cents vs decimal — read this before rendering money
  plans.dart       PlanPage: what a plans page shows, and the sample plans
  paywall.dart     paywall() and the store that remembers what it answered
  shop.dart        the product page's rules: photos per style, option groups,
                   "from" prices, the cart line's options
  reviews.dart     the reviews' rules: the summary, platforms, safe links,
                   what a written review must be
  post_html.dart   a post's HTML cleaned to what BD allows, reading time, dates
  post_blocks.dart that HTML as blocks the app draws with its own widgets
  donations.dart   giving page + checkout, and the cover-fees math
  forms/           the native forms engine: conditions, formulas, validation,
                   the submission payload, and BdFormController
```

## The store, the blog and reviews

The same shop, blog and reviews as the web starters and the Swift and React Native apps, as Flutter screens. The rules live in the pure-Dart package (`shop.dart`, `reviews.dart`, `post_html.dart`, `post_blocks.dart`), ported line for line from the web starters' `src/shop/*.ts`, so a product shows the same photos for the same option, a post keeps the same HTML, and a review is checked the same way on every platform.

- **Store** (`lib/ui/storefront_page.dart`). The business's rating at the top (it opens Reviews), search, category chips with counts, and a sheet for sort, price and rating (`productListing`). Each card has its badges (Best seller, New, Sale), stars, a "From" or sale price, Low stock, and ♡ / ⇄ to save it or pick it to compare. The results on screen stay while new ones load.
- **Product** (`product_page.dart`). Photos for the chosen style, style and option chips (sizes smallest first; sold-out ones disabled), the price for what's chosen, quantity, add to cart, add-ons, features and specs, reviews with "Show more", "You may also like" and "Recently viewed".
- **Wishlist and compare** (`wishlist_page.dart`, `compare_page.dart`). Kept on the device with `shared_preferences` (`lib/ui/app_state.dart`); nothing reaches the server. Compare holds four products side by side: price, rating, category, options and every spec.
- **Cart** (`cart_page.dart`). Quantity, remove, a coupon, clear, the subtotal, and checkout on Stripe's page (`flutter_web_auth_2`). Stripe sends the customer back to `bdstarter://checkout/success`, where `order_page.dart` says whether the order is paid. The Cart tab shows how many things are in it.
- **Blog** (`blog_page.dart`, `post_page.dart`). Topics, tags and pinned posts first, older posts on demand. A post is drawn with Flutter's own text and images from its HTML (`PostBlocks`, rendered by `post_body.dart`): headings, lists, quotes, code, photos with captions, tables; links open in the browser, mail or phone app, and nothing in a post runs in the app. A signed-in customer can like and comment; a members-only post asks them to sign in.
- **Reviews** (`reviews_page.dart`). The average with a bar per star, Google / Yelp / Other filters, each review with its photos, Verified and a link to it on Google or Yelp, and "Show more". A signed-in customer can write one (stars, an optional title, the review); the business approves it before it shows.

Signing in on the Account tab is what the blog and reviews use: `AppState` keeps the session, and liking, commenting and writing a review send its token as `X-BD-Session-Token`.

### Laying out the screens your way

Every screen is laid out from public widgets, each taking plain values and callbacks rather than the screen's state, so you can rearrange, restyle, drop or replace any of them, or lay out a screen of your own (`test/parts_test.dart` builds a product page that way):

- **Product page** (`lib/ui/product_parts.dart`): `ProductGallery`, `ProductTitle`, `ProductPriceText`, `StockNote`, `VariantPicker`, `OptionPicker` / `OptionRow`, `QuantityStepper`, `AddToCartButton`, `ProductNotice`, `ProductAddons` / `AddonTile`, `ProductDetails`, `ProductReviews` / `ProductReviewTile`.
- **Store and cart** (`lib/ui/store_parts.dart`, `lib/ui/shop_parts.dart`): `StoreSearchField`, `CategoryChips`, `StoreResultsBar`, `SliverProductGrid`, `StoreFilterSheet`, `StoreNotice`, `ProductCard`, `SaveButtons`, `CompareBar`, `ProductRail`, `ReviewStrip`, `CartLine`, `CouponField`, `CartSummaryBar`; and the small pieces `StarRating`, `Photo` and `EmptyNote`.
- **Blog** (`lib/ui/blog_parts.dart`): `BlogFilters` / `ChipRow`, `PostCard`, `PostMeta`, `PostCover`, `PostBody` (`post_body.dart`), `PostFormView` (`post_form.dart`), `MembersOnly`, `PostCta`, `PostTags`, `LikeButton`, `PostComments` / `CommentTile`, `InfoBox`.
- **Plans** (`lib/ui/plan_parts.dart`): `PlansHeader`, `SamplePlansNotice`, `PlansNotSoldHere`, `HeldPlanBanner`, `PlanPeriodPicker`, `PlanCards` / `PlanCard`, `PlanComparison`; and `Paywall` / `PaywallNotice` (`lib/ui/paywall.dart`).
- **Reviews** (`lib/ui/review_parts.dart`): `ReviewSummaryCard`, `ReviewSourceFilter`, `ReviewCard`, `ReviewWriter`.

While a product has a running launch price, `view.priceRelease` carries its ladder of prices and `view.price(variantId, chosen)` answers the launch price, because that is what checkout charges. `Unlocks.alreadyUnlocked(catalog, unlocks, productId)` says whether a product would give a signed-in customer nothing new (they bought it, or a bundle that includes it), so an app can hide its "buy".

The rules the parts follow are `ProductView`'s, in the pure-Dart package:

```dart
final price = view.price(variantId, chosen);
ProductGallery(urls: view.gallery(variantId), name: view.name);
ProductPriceText(price: price);
VariantPicker(variants: view.variants, selected: variantId, onSelect: (id) => setState(() => variantId = id));
for (final group in view.optionGroups(variantId))
  OptionPicker(group: group, selected: chosen[group.id], onSelect: (id) => setState(() => chosen[group.id] = id));
AddToCartButton(price: price, adding: false, hasOptions: true, onPressed: () { /* client.cartAdd(…) */ });
```

## Five things that will bite you

**1. The access gate answers reads with HTTP 200.** A lapsed plan returns `{"available": false, …}` in the *body*, not a 4xx — a client that only checks `statusCode` parses an empty screen and never notices. `_decode` inspects the body **before** the status, and a test pins that order.

**2. Money has two shapes.** Product, subscription and invoice totals are **integer cents**. Cart `unitPrice`/`subtotal` arrive **decimal**. `Money.cents` and `Money.amount` are separate functions so you pick deliberately — mixing them is a 100× error in either direction. Every model field says which it is.

**3. Checkout returns `stripeUrl`, not `url`.** Open it in a browser; no card data touches this process, which keeps the app out of PCI scope.

**4. The cart visitor token is generated locally.** There is no endpoint that mints one — `cart/session` is a tokenized iframe embed, a different feature. It's an opaque id, not a secret, so ordinary storage is right for it: `main.dart` makes one on first launch and keeps it with `shared_preferences`, so a cart survives a relaunch.

**5. Nullable everywhere is deliberate.** The platform returns a superset that grows release to release. An app that hard-fails parsing because a new nullable column appeared is an app that breaks on somebody else's deploy.

## Chat is polling, and that's the API

There is no SSE or WebSocket anywhere in the Package API. The platform's guidance is `chatbot/messages` every 3–5 seconds while a widget is open. `ChatFeed` wraps that loop in a `Stream` so a widget can use `StreamBuilder` instead of owning a `Timer`:

```dart
StreamBuilder<List<ChatMessage>>(stream: feed.messages(), builder: …)
```

Cancelling the subscription stops the network work through `onCancel`. The loop also de-duplicates on message id: `since` is only as good as what the server returns, and with no cursor **and** no timestamp it can't advance, replaying rows a naive listener would render twice.

## Native forms

`<bd-form>` is a DOM web component, so a Flutter app needs its own renderer. `packages/businessdash_forms` is that renderer: `BdForm` draws every form element with native widgets and runs the form's conditions, steps, calculations and validation on the device, then uploads and submits. No web view.

```dart
BdForm(
  form: 'contact',
  publishableKey: const String.fromEnvironment('BD_PK'),
  pickFiles: pickFiles,   // lib/forms/form_hooks.dart: file_selector + image_picker
  openLink: openLink,     // url_launcher
)
```

The **Form tab** (`lib/ui/form_page.dart`) shows the Live form named by `--dart-define=BD_FORM`. Without it, it shows a bundled sample with every kind of field (`lib/forms/demo_form.dart`) that submits nowhere and prints the payload to the `flutter run` console.

`BdForm` takes no plugins itself; file picking, links and the booking time zone are callbacks, and `lib/forms/form_hooks.dart` wires them to Flutter's own `file_selector`, `image_picker` and `url_launcher`. For iOS, add `NSPhotoLibraryUsageDescription` to `ios/Runner/Info.plist`, as `image_picker` asks.

Styling, localization, custom renderers, the headless `BdFormController` and card collection are covered in [Native Forms (Flutter)](https://businessdash.us/docs/developer/byFeature/forms/native-flutter).

## Your logo, the launch screen and beta sign-up

`BdLogo(BdLogoKind.app)`, under a `BdLogos`, draws the business's logo and keeps it on the device; a new one from the dashboard replaces it with no app update. `BdLoadingScreen` covers the app with that logo until it's ready, for four seconds at most.

`client.accessProgram(…)` reads a beta or waitlist, and `client.applyForAccess(…)` asks to join it.

The icon and the launch screen's picture are part of the app, so they can't follow the dashboard. Replace the placeholders before you ship: `assets/launch-logo.png` and `assets/launch-logo-android.png`, then run `flutter pub run flutter_native_splash:create`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## A picture with wrapped text

`BdWrappedImage(image: …, aspectRatio: 3 / 2, text: '…')` (in `businessdash_forms`) wraps text around a picture. With less than 544 points of room, such as on a phone, the picture is full width and the text goes under it. It comes in a third, half or full width, on either side.

More in the docs: [Picture with wrapped text](https://businessdash.us/docs/developer/byFeature/wrapped-image).

## Quizzes

A BD quiz is a form with an answer key, and `BdQuiz` (in `businessdash_forms`) runs one the way BD's hosted quiz page does, drawn like `BdForm` (Material on Android, Cupertino on iOS). It covers:

- **Questions**: lettered multiple choice, plus "I don't know" when the quiz allows it. Open answers go in a text field or text area. An open answer can match any accepted wording, or wait for BD's AI grader.
- **Feedback**: a verdict and rationale after each answer, or everything at the end.
- **Timing**: elapsed time, or a countdown that submits on its own when it runs out.
- **Results**: a score with per-question review, a thank-you when the org hides scores, or "sign in to see your results".

```dart
final quizzes = BdQuizzes.packageApi(publishableKey: const String.fromEnvironment('BD_PK'), sessionToken: session?.sessionToken);

BdQuiz(source: BdQuizSource.invitation(token), quizzes: quizzes, onSignIn: showSignIn)
BdQuiz(source: BdQuizSource.practice('food-safety', questionLimit: 10), quizzes: quizzes)
```

The **Quiz tab** (`lib/ui/quiz_page.dart`) shows a bundled sample (`lib/forms/demo_quiz.dart`), graded on the device, until you run with `--dart-define=BD_QUIZ=<slug>` for one of your practice quizzes.

- **Invitations**: an invitation that must be taken by the invited account shows "Sign in to continue" and calls `onSignIn`. Pass a `BdQuizzes` with the new session (`withSession`) and the quiz reloads. The taker sees the same question and choice order on every visit, because the invitation seeds the shuffle. BD grades every answer, and the app never receives the answer key.
- **Practice**: BD grades it and records nothing, open answers included. The clock pauses while a verdict is on screen, and each retake gets a new order.
- **Local quizzes**: give the fields their answer keys and grade on the device with `BdQuiz.controller(BdQuizController(BdQuizOptions(fields: fields, feedbackMode: BdQuizFeedbackMode.immediate)))`. The controller is yours to dispose.
- **Order**: `shuffleChoices` and `shuffleQuestions` come from the quiz's settings in BD, and a question marked "keep these choices in order" (for "All of the above") is never shuffled.
- **Reword or localize** with `words:` (`BdQuizWords`). Looks follow `style:` (`BdFormStyle`) and the app's theme.
- **Your own UI**: listen to `BdQuizController` and read its `screen`, which holds exactly what to show, texts included; call `choose`, `setAnswer` and `perform`.

The quiz engine lives in `businessdash_sdk` (pure Dart) and is a port of the JS SDK's `forms-core/quiz.ts`.

## Sign-in

Signed in, the Account tab is the customer's own page, the same as the web
starters': a greeting, **Your plan** (cancel at the end of the paid period, or
keep it while a cancel is pending), **Current jobs** and **Past jobs** with
"Leave a review" on each, then sign out and delete the account. Plans and
Members are in the top bar, signed in or out. The
parts are in `lib/ui/account_parts.dart`, the rules in the SDK package's
`account.dart`.

The **Account tab** (`lib/ui/account_page.dart`) is the business's own sign-in screen, `BdSignIn` from `businessdash_forms` — the same screen as `<BdSignIn>` on the web and the Swift / Kotlin starters' native ones, drawn like `BdForm` (Material on Android, Cupertino on iOS): the business's name, logo and brand colours from BD (primary on the button, secondary on links), each box checked when you leave it and all of them when you press the button, password sign-in, create account and reset with an emailed code. Every step is BD's `auth/customer/*` routes with the publishable key; WorkOS is underneath.

"Continue with Google / Apple / GitHub / Discord" (whichever the business has switched on) opens WorkOS's page for the provider with `flutter_web_auth_2` — ASWebAuthenticationSession on iOS, a Custom Tab on Android — and comes back to `bdstarter://bd-oauth` with a one-time code only this sign-in's PKCE verifier can redeem. iOS needs no setup. On Android, add the plugin's callback activity to `android/app/src/main/AndroidManifest.xml`, inside `<application>`:

```xml
<activity
  android:name="com.linusu.flutter_web_auth_2.CallbackActivity"
  android:exported="true"
  android:taskAffinity="">
  <intent-filter android:label="flutter_web_auth_2">
    <action android:name="android.intent.action.VIEW" />
    <category android:name="android.intent.category.DEFAULT" />
    <category android:name="android.intent.category.BROWSABLE" />
    <data android:scheme="bdstarter" />
  </intent-filter>
</activity>
```

## Plans and the members' page

**Plans** (`lib/ui/plans_page.dart`, laid out from `plan_parts.dart`) opens from the Shop and Account tabs. It shows what you publish in Business Dash under Store, then Plans: a Monthly / Yearly switch, each plan's price and features, other ways to pay, a table comparing them, and the customer's own plan. Until you publish one it shows three sample plans, marked as samples, that can't be bought.

**Buying a plan is off to begin with.** App stores have their own rules about selling digital plans, so `--dart-define=BD_PLAN_CHECKOUT=…` decides, on Android and iOS alike:

- `off` (the default): the page says plans can't be bought in the app and shows no prices or buy buttons. Customers who have a plan can still use it.
- `browser`: checkout opens in the browser, and the customer's plan is read again when they come back. On iOS it suits a copy you hand out yourself, or one sold only in the US App Store.

Check Google Play's and Apple's current payments rules before you turn it on for a copy you publish there. On Android, coming back from checkout needs the callback activity from "Sign-in" above.

**Members** (`lib/ui/members_page.dart`) is a page only customers with a plan can open. Put the same check around anything:

```dart
// A plan's key, an unlock's name, or null for any plan. `page` is where to
// come back to after signing in.
Paywall('pro', page: (_) => const ReportPage(), builder: (_) => const Report())
```

Every page that asks shares one answer (`AppState.paywall`). A yes is kept for five minutes and a no isn't kept, so someone who has just paid gets in when they come back to the app, without signing out. Signing in or out clears it.

The check decides what the app draws. Anything built into the app can be read by whoever has the phone, so load private content from a server that checks the plan too.

## What this starter does not do
- **The session isn't persisted.** Keep `session.sessionToken` in `flutter_secure_storage` so a sign-in survives a relaunch; the customer-portal screens are yours to build on it.
- **No widget tests for the chat screen.** The store, product, cart, blog and reviews screens have them (`test/`).

## Verification

`dart test` passes in `packages/businessdash_sdk`. The client tests cover the parts most likely to break silently: the 200-with-`available:false` gate, a real 4xx, `stripeUrl`, nil-query dropping, the bearer + site path, the cart header, both relation shapes, cents-vs-decimal, and empty-string-as-missing. The forms tests replay the fixtures `pnpm gen:native-forms` generates from the TypeScript forms engine, so the Dart port agrees with the web, Swift and Kotlin ones. The quiz tests replay `test/fixtures/quiz-parity.json` the same way: every screen and state of nine scripted quizzes, the seeded shuffle, scoring, and the page around the quiz.

`flutter test` passes in `packages/businessdash_forms`: rendering, validation, submit, conditions, steps, Cupertino and Material controls, sheets, repeaters, collections, retry, the leave guard, custom renderers, and hosting in a `CupertinoApp`. The quiz widget tests take a quiz through choices, typed answers, verdicts, a countdown that runs out, results and a retake, and load practice quizzes and invitations from a mocked BD.

`flutter test` passes in the root package: against a fake BD (`MockClient`), the store's categories and filters, a product's options going into the cart and the Cart tab's badge, a coupon BD refuses and one it takes, the blog's pinned posts, a tag and a post liked and commented on as a signed-in customer, the reviews' summary, "Show more", a platform filter and a written review, and the saved lists outlasting a relaunch. `test/parts_test.dart` lays out a product page from the public parts and drives its style, size, quantity and add to cart, and checks the blog, reviews and store parts on their own. The package's `test/shop_blog_reviews_test.dart` replays the post-HTML cases every BD starter checks its port against (`test/fixtures/post-html-parity.json`) and pins the product, review and request rules.

The app builds and runs on the iOS simulator with Flutter 3.50 (from `flutter create --platforms=ios .`). There, against a mock BD, the Account tab was signed in to, its plan cancelled and kept, and a review sent. The store, product, compare, cart, blog, post and reviews screens were also checked at phone size in a web build (`flutter create --platforms=web .`) against a mock BD. Splitting the screens into parts left every one of those screenshots unchanged.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. Your app
reads the giving page, posts the gift, and sends the donor to the Stripe URL it
gets back; BusinessDash records the gift, adds the donor as a contact, notifies
the org and emails the receipt. The full guide, with this starter's code in its
own tab: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

`businessdash_sdk/lib/src/donations.dart`, on the publishable token you already
use. Opening the URL needs `url_launcher` in the app's `pubspec.yaml`:

```dart
final page = await client.donationPage();
if (page.isAcceptingGifts) {
  final checkout = await client.startDonationCheckout(
    amountCents: 2500,
    donorName: name,
    donorEmail: email,
    monthly: true,
    coverFees: page.offerCoverFees,
  );
  await launchUrl(Uri.parse(checkout.url), mode: LaunchMode.externalApplication);
}
// Cover-fees label: page.coverFeeCents(2500)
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
| `BD_SITE_ID` | Which site this app is. |

Copy `.env.example` to `.env` and fill them in.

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

```dart
final page = await client.get(
  'sites/$siteId/data-model/records',
  query: {'object': 'projects'},
);
```

Record **writes** go through the CLI/seed file above rather than this client:
they are batched and keyed on row identity (`universalIdentifier`), which is
what makes a re-run update the row rather than create a second one.
