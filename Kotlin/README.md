# BD SDK — Kotlin starter

The Gradle modules:

- **`:bd`** — the client, plus the native forms engine (`app.bd.forms`: conditions, formulas, validation, the submission payload). **Pure Kotlin/JVM**: no Android dependency, so it builds and tests with `./gradlew :bd:test` and no Android SDK, and stays reusable in a server or a Kotlin Multiplatform target later.
- **`:bd-forms`** — `BdForm`, the drop-in Compose renderer: any Live BusinessDash form, drawn with Material 3 controls. See [Native Forms (Jetpack Compose)](https://businessdash.us/docs/developer/byFeature/forms/native-compose).
- **`:bd-sign-in`** — the customer sign-in screen, in the business's own brand.
- **`:bd-brand`** — the business's logo and the loading screen, current with the dashboard.
<!-- [app:phone] -->
- **`:app`** — the Android app (Compose) built on them.
<!-- [/app:phone] -->
<!-- [app:wear] -->
- **`:wear`** — the Wear OS app, built on `:bd` and `:bd-brand`. See [The watch app](#the-watch-app).
<!-- [/app:wear] -->

The split is not tidiness. It means the part most likely to be wrong — decoding, error mapping, the access gate — is testable without an emulator.

## The one rule that shapes everything here

**A mobile app ships its credential in the artifact.** `strings` on an APK finds anything in `BuildConfig`, so `BdClient` `require`s a **publishable `pk_…` token** and refuses anything else, including a secret `bd_…` key, at construction.

That turns out to be barely limiting. The publishable scope set covers the entire customer-facing surface:

> storefront · cart · checkout · blog · marketing content · chat · forms · **the whole customer portal** · sign-in · public custom-object reads · careers

So **this app needs no backend-for-frontend.** Only operator/admin writes need a secret key, and a customer app never makes those.

## Setup

The client verifies on its own, with no Android SDK:

```sh
./gradlew :bd:test
```

<!-- [app:project] -->
The app:

```sh
cp local.properties.example local.properties
# Fill bd.siteId and bd.publishableKey (and sdk.dir, which Android Studio writes)

<!-- [app:phone] -->
./gradlew :app:installDebug    # a phone or tablet
<!-- [/app:phone] -->
<!-- [app:wear] -->
./gradlew :wear:installDebug   # a watch
<!-- [/app:wear] -->
```

Configuration goes through `local.properties` → `BuildConfig`, which is gitignored by Android convention — the right home for a value that ends up in the binary. **With nothing filled in the app still launches** and says what's missing.
<!-- [/app:project] -->
<!-- [app:package] -->
To add the modules to an app you have, put this folder in or beside your project and include it in your app's `settings.gradle.kts`:

```kotlin
includeBuild("businessdash")   // the path to this folder
```

Then ask for the modules you want in the app module's `build.gradle.kts`:

```kotlin
dependencies {
    implementation("us.businessdash:bd")          // the client
    implementation("us.businessdash:bd-forms")    // BdForm
    implementation("us.businessdash:bd-sign-in")  // BdSignIn
    implementation("us.businessdash:bd-brand")    // BdLogo, BdLoading
}
```

Gradle builds them with your app, so there's nothing to publish. Two things have to match: the Android Gradle plugin and Kotlin versions in this folder's `gradle/libs.versions.toml` must be the ones your app uses, and your app's `minSdk` must be 26 or higher.

The modules aren't on Maven Central or any other repository; this folder is where they come from. A build with Groovy scripts says the same thing its own way: `includeBuild 'businessdash'` in `settings.gradle`, `implementation 'us.businessdash:bd'` in the app's `build.gradle`. A Maven build can use the client (`:bd`) once it is in your local Maven repository: see `bd/README.md`.

```kotlin
val client = BdClient(host = "https://businessdash.us", publishableKey = "pk_…", siteId = "…")
```
<!-- [/app:package] -->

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


## Why Ktor, not Retrofit

Retrofit is the Android-default answer and it would work. Ktor is here because it keeps `:bd` free of any Android dependency and leaves the **Kotlin Multiplatform** door open — a KMP client could serve Android *and* iOS from one codebase.

Worth knowing that's a real fork in the road: BD also ships a native Swift starter with its own `BusinessDashKit`. If you go KMP later, one of those two becomes redundant. Decide that deliberately rather than ending up with both.

## What's in the client

```
bd/src/main/kotlin/app/bd/
  BdClient.kt   transport, bearer, the access gate, the pk_ require
  BdError.kt    sealed exception hierarchy + isUnavailable
  Models.kt       @Serializable models for every fixed-shape surface
  Resources.kt    storefront · cart · checkout · blog · reviews
                  subscriptions · forms
  Shop.kt         ProductView: a product's photos, options and price for a choice
  Reviews.kt      the reviews summary, platform names, safe links, the review rules
  PostHtml.kt     a post's HTML made safe, reading time, dates
  PostBlocks.kt   a post's HTML as blocks to draw natively
  ChatFeed.kt     the polling chat API as a cold Flow
  Bundle.kt       key-path reads for the two schema-driven surfaces
  Plans.kt        PlanPage: what a plans screen shows, and the sample plans
  Paywall.kt      paywall("pro", session), and the app's one memory of its answers
  Money.kt        cents vs decimal — read this before rendering money
  Donations.kt    giving page + checkout, and the cover-fees math
  Auth.kt         tenantSession(token): who a sign-in token belongs to
```

## Sign-in

The Account tab is the SDK's native sign-in (`:bd-sign-in`, `BdSignIn`): the
business's own screen, with its name, logo and brand colours from BD
(Settings → Branding) — or your `brand_logo` drawable — never BD's.
Customers make an account with an email and password, confirmed by a 6-digit
emailed code, reset a forgotten password the same way, or continue with
Google, Apple, GitHub or Discord — whichever `bd.oauthProviders` in
local.properties lists, e.g. `google,apple,discord` (empty: email and
password only). Every box is checked as the person leaves it and again on
submit.

Signed in, the Account tab is the customer's own page, the same as the web
starters': a greeting, **Your plan** (cancel at the end of the paid period, or
keep it while a cancel is pending), **Current jobs** and **Past jobs** with
"Leave a review" on each, links to the plans and the members' page, then sign
out and delete the account. The
parts are in `AccountParts.kt`, the rules in `:bd`'s `CustomerAccount.kt`.

It's WorkOS underneath, through BD — the same accounts as BD's hosted
sign-in, so a password and each provider reach one person. It runs on the
publishable key (`BdServerSignInBackend.businessDash`), with no server.
Provider sign-ins open in a Custom Tab and come back to
`{applicationId}://bd-oauth`, which `:bd-sign-in`'s manifest claims for you
(`BdSignInRedirectActivity`) — keep the `applicationId` lowercase, as URL
schemes are. `SessionStore` keeps the session token encrypted with an
Android Keystore key, and `tenantSession` checks it on launch. Signing out
is forgetting the token: BD's tokens are signed, not stored.

"Continue with Apple / Google / Discord" are drawn to each brand's own rules
(`bd-sign-in/…/BdProviderButtons.kt`; the rules and artwork are BD's
`sdk/brand-buttons`): all 48dp tall and full width, never themed with the
business's colours. Google's "G" and Google Sans Medium ship in `:bd-sign-in`
(the font's licence is `assets/licenses/GoogleSans-OFL.txt`). The Apple
button has no logo yet: Apple allows only its own artwork, which goes in one
place, `BdAppleLogo`, once its licence has been accepted. Other providers
keep a neutral outlined button of the same height.

## The store, the blog and reviews

The same shop, blog and reviews as the web starters and the Swift, React Native and Flutter apps, as Compose screens. The rules live in `:bd` (`Shop.kt`, `Reviews.kt`, `PostHtml.kt`, `PostBlocks.kt`), ported line for line from the web starters' `src/shop/*.ts`, so a product shows the same photos for the same option, a post keeps the same HTML, and a review is checked the same way on every platform.

- **Store** (`StoreScreen.kt`). The business's rating at the top (it opens Reviews), search, category chips with counts, and a sheet for sort, price and rating (`productListing`). Each card has its badges (Best seller, New, Sale), stars, a "From" or sale price, Low stock, and ♡ / ⇄ to save it or pick it to compare. The grid widens to more columns on a tablet.
- **Product** (`ProductScreen.kt`). Photos for the chosen style, style and option chips (sizes smallest first; sold-out ones disabled), the price for what's chosen, quantity, add to cart, add-ons, features and specs, reviews with "Show more", "You may also like" and "Recently viewed". Set `bd.siteUrl` for a "Copy link" to the product on your web store.
- **Wishlist and compare** (`SavedScreens.kt`). Kept on the device in `SharedPreferences` (`AppState.kt`); nothing reaches the server. Compare holds four products side by side: price, rating, category, options and every spec.
- **Cart** (`CartScreen.kt`). Quantity, remove, a coupon, clear, the subtotal, and checkout on Stripe's page in the browser. Stripe sends the customer back to `{applicationId}://checkout/success?session_id=…` (or `…/cancel`), which `MainActivity` claims (`launchMode="singleTask"`, so the running app gets it in `onNewIntent`); `OrderScreen` then says whether the order is paid. The Cart tab shows how many things are in it.
- **Blog** (`BlogScreens.kt`). Topics, tags and pinned posts first, older posts on demand. A post is drawn with Compose's own text and images from its HTML (`PostBlocks`, rendered by `PostBody`): headings, lists, quotes, code, photos with captions, tables; links open in the browser, mail or phone app, and nothing in a post runs in the app. A signed-in customer can like and comment; a members-only post asks them to sign in.
- **Reviews** (`ReviewsScreen.kt`). The average with a bar per star, Google / Yelp / Other filters, each review with its photos, Verified and a link to it on Google or Yelp, and "Show more". A signed-in customer can write one (stars, an optional title, the review); the business approves it before it shows.

Screens open over the tabs on a small stack in `AppState` (no navigation library); Back closes the top one, and the one under it keeps its scroll position and what it loaded. Signing in on the Account tab is what the blog and reviews use: `AccountViewModel.token` feeds `AppState.sessionToken`, and liking, commenting and writing a review send it as `X-BD-Session-Token`. Photos load with [Coil](https://coil-kt.github.io/coil/).

## Plans and the members' page

**Plans** (`PlansScreen.kt`, laid out from `PlanParts.kt`) opens from the Shop and Account tabs. It shows what you publish in Business Dash under Store, then Plans: a Monthly / Yearly switch, each plan's price and features, other ways to pay, a table comparing them, and the customer's own plan. Until you publish one it shows three sample plans, marked as samples, that can't be bought.

**Buying a plan is off to begin with.** App stores have their own rules about selling digital plans, so `bd.planCheckout` in `local.properties` decides:

- `off` (the default): the screen says plans can't be bought in the app and shows no prices or buy buttons. Customers who have a plan can still use it.
- `browser`: checkout opens in the browser, and the customer's plan is read again when they come back.

Check Google Play's current payments policy before you turn it on for a copy you publish there.

**Members** (`MembersScreen.kt`) is a screen only customers with a plan can open. Put the same check around anything:

```kotlin
val access = rememberPaywall("pro") // a plan's key, an unlock's name, or null for any plan
Paywall(access, Route.Members) { Report() }
```

Every screen that asks shares one answer (`AppState.paywall`). A yes is kept for five minutes and a no isn't kept, so someone who has just paid gets in when they come back to the app, without signing out. Signing in or out clears it.

The check decides what the app draws. Anything built into the app can be read by whoever has the phone, so load private content from a server that checks the plan too.

### Laying out the screens your way

Every screen is laid out from public composables, each taking plain values and callbacks rather than the screen's state, so you can rearrange, restyle, drop or replace any of them, or lay out a screen of your own (`PartsTest.kt` builds a product page that way, with the button under the name):

- **Product page** (`ProductParts.kt`): `ProductGallery`, `ProductTitle`, `ProductPriceText`, `StockNote`, `VariantPicker`, `OptionPicker` / `OptionRow`, `QuantityStepper`, `AddToCartButton`, `ProductNotice`, `ProductAddons` / `AddonRow`, `ProductDetails`, `ProductReviews` / `ProductReviewRow`.
- **Store and cart** (`StoreParts.kt`, `ShopParts.kt`): `StoreSearchField`, `CategoryChips`, `StoreResultsBar`, `StoreEmpty`, `StoreFilterSheet`, `ProductCard`, `ProductBadge`, `SaveButtons`, `CompareBar`, `ProductRail`, `ReviewStrip`, `CartLine`, `CouponField`, `CartSummaryBar`; and the small pieces `StarRating`, `Photo`, `Notice` and `EmptyNote`.
- **Blog** (`BlogParts.kt`): `BlogFilters` / `ChipRow`, `PostCard`, `PostMeta`, `PostCover`, `PostBody` (`BlogScreens.kt`), `PostForm`, `MembersOnly`, `PostCta`, `PostTags`, `LikeButton`, `CommentForm`, `CommentRow`, `InfoPanel`.
- **Plans** (`PlanParts.kt`): `PlansHeader`, `SamplePlansNotice`, `PlansNotSoldHere`, `HeldPlanBanner`, `PlanPeriodPicker`, `PlanCards` / `PlanCard`, `PlanComparison`; and `Paywall` / `PaywallNotice` (`Paywall.kt`).
- **Reviews** (`ReviewParts.kt`): `ReviewSummaryCard`, `ReviewSourceFilter`, `ReviewCard`, `ReviewWriter`.

The rules the parts follow are `ProductView`'s, in `:bd`:

```kotlin
val price = view.price(variantId, chosen)
ProductGallery(view.gallery(variantId), view.name)
ProductPriceText(price)
VariantPicker(view.variants, variantId) { variantId = it; chosen = emptyMap() }
for (group in view.optionGroups(variantId)) {
    OptionPicker(group, chosen[group.id]) { chosen = chosen + (group.id to it) }
}
AddToCartButton(price, adding = false, hasOptions = true) { /* client.cartAdd(…) */ }
```

## Five things that will bite you

**1. The access gate answers reads with HTTP 200.** A lapsed plan returns `{"available": false, …}` in the *body*, not a 4xx — a client that only checks the status code decodes an empty screen and never notices. `decode` inspects the body **before** the status, and a test pins that order.

**2. Money has two shapes.** Product, subscription and invoice totals are **integer cents**. Cart `unitPrice`/`subtotal` arrive **decimal**. `Money.cents` and `Money.amount` are separate functions so you pick deliberately — mixing them is a 100× error in either direction. Every model property says which it is. `BigDecimal`, not `Double`, so formatting doesn't round-trip through binary floating point.

**3. Checkout returns `stripeUrl`, not `url`.** Open it in a browser; no card data touches this process, which keeps the app out of PCI scope.

**4. The cart visitor token is generated locally and must be persisted.** There is no endpoint that mints one — `cart/session` is a tokenized iframe embed, a different feature. `BdApp.visitorToken` keeps it in `SharedPreferences`, which is right because it's an opaque id, **not** a secret. The sign-in's session token is a secret, so `SessionStore` encrypts it with a Keystore key.

**5. `ignoreUnknownKeys = true` is load-bearing.** The platform returns a superset that grows release to release. Without it, one new column breaks the app on somebody else's deploy.

## Sending an Origin from an app

The customer portal (`customer-portal/*`) answers only requests from one of the business's verified domains, and a key
limited to a host (Developer & API keys) checks sign-in the same way. A browser sends `Origin` itself; a native app has
no page, so hand the client one of the business's verified domains:

```kotlin
val client = BdClient(host, publishableKey, siteId, origin = "https://example.com")
val signIn = BdServerSignInBackend.businessDash(publishableKey, origin = "https://example.com")
```

A failed call's `BdHttpException.code` is BD's `error` (`session_token_invalid`, `storage_limit_reached`, …), for
telling apart failures that share a status.

<!-- [app:wear] -->
## The watch app

`:wear` shows the signed-in customer's alerts on a Wear OS 3 or later watch, with one-tap answers under each. It reads BusinessDash itself, so it works without a phone nearby.

**Make it yours in `Answers.kt`.** It lists the answers for each of your tables. Two are there to start from: `todo` (Done, Later, Can't do it) and `visit`, for door-to-door work (Not home, Interested, Come back, Meeting, Not interested). An alert from any other table gets "Got it".

To see it work:

1. Run `npm run sync-data-model`, then promote the draft in the dashboard at **Site Builder > Site Data > Database**. The `quickAnswers` table comes with a form, `quick-answer-form`. Set it and `todo-form` **Live**.
2. Open a table such as `todos` in **Schema** and turn on its alerts. Set the message to `{title}`, which is what the watch shows. Under **In your app**, choose **The person a row belongs to**: each customer then hears about their own rows only. You can also pick people by name, who hear about every row.
   A to-do someone adds in the app themselves doesn't alert them, so add one from your server with the secret key, with `owner` set to the customer's id (`user.id` in their session).
3. Open the watch app. It shows a code. On the phone, open **Account > Connect a device** and enter it. Your website must be a verified domain, in `bd.siteUrl`.
4. Answer an alert. It's a new row in `quickAnswers` with the answer, the row it's about and the time that was picked. Start a workflow from there to act on it.

An answer is saved on the watch first, can be undone for five seconds, and is sent once. With no network it waits and goes out later, even after a restart.

**Notifications.** The watch looks for new alerts about every 15 minutes in the background and shows them as notifications with up to three answers on them. For alerts that arrive at once, send your own push with Firebase and start `CheckAlerts` when it arrives.

- `Answers.kt` is the file to edit, and `WearApp.kt` has the screens.
- `AlertsModel.kt` and `Background.kt` do the reading, the sending and the notifications.
<!-- [app:tile] -->
- `AlertsTile.kt` is the tile: how many alerts are open and the newest one, a swipe from the watch face. Its picture in the watch's list of tiles is `tile_preview.xml`.
<!-- [/app:tile] -->
<!-- [app:complication] -->
- `AlertsComplication.kt` is the complication: the number of open alerts, on the watch face.
<!-- [/app:complication] -->

The watch app has the phone app's `applicationId`, which is how Google Play offers it to someone with the phone app. If you change one, change both and sign them with the same key.

`./gradlew :wear:testDebugUnitTest` runs its tests on the JVM, with no emulator.
<!-- [/app:wear] -->

<!-- [app:project] -->
## Google Play

`node scripts/play.mjs upload` builds, signs and uploads your apps to Google Play as a draft for your testers. Nothing reaches the public until you say so in Play Console.

Once, by hand, because Google has no API for it:

1. Create the app in [Play Console](https://play.google.com/console) with your `applicationId`. A Play Console account has a one-time registration fee.
2. Run `node scripts/play.mjs key`. It makes your upload key and `keystore.properties`. Keep a copy of both somewhere safe; git ignores them.
3. Run `./gradlew bundleRelease` and upload that first bundle in Play Console yourself. It is in `build/outputs/bundle/release` inside the app's folder.
4. In Google Cloud, turn on the Google Play Android Developer API, create a service account and download its JSON key as `play-service-account.json`. Invite its email address in Play Console > Users and permissions, with permission to release to testing.
<!-- [app:wear] -->
5. For the watch: turn on Wear OS in Test and release > Advanced settings > Form factors, add a watch screenshot, and mention Wear OS in the description.
<!-- [/app:wear] -->

Then, for each release:

```bash
node scripts/play.mjs check                   # is everything in place?
node scripts/play.mjs upload --dry-run        # says what it would do
node scripts/play.mjs upload --notes "Faster start"
```

Raise `versionCode` first: Google takes each number once, across the phone and the watch. `--track` picks the track (internal testing unless you say otherwise), `--only phone` or `--only wear` sends one app, and `--release` sends it to that track's testers instead of leaving a draft. In CI, put the key in `GOOGLE_PLAY_SERVICE_ACCOUNT` and the signing details in `PLAY_KEYSTORE_FILE`, `PLAY_KEYSTORE_PASSWORD`, `PLAY_KEY_ALIAS` and `PLAY_KEY_PASSWORD`.
<!-- [/app:project] -->

## Your logo, the launch screen and beta sign-up

`BdLogo(BdLogoKind.App, client)` (in `:bd-brand`) draws the business's logo and keeps it on the device; a new one from the dashboard replaces it with no app update. `BdLoading` covers a screen with that logo until it's ready, for four seconds at most.

`client.accessProgram(…)` reads a beta or waitlist, and `client.applyForAccess(…)` asks to join it.

The icon and the launch screen's picture are part of the app, so they can't follow the dashboard. Replace the placeholders before you ship: `launch_logo.xml` and `ic_launcher.xml` in each app's `src/main/res`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## A picture with wrapped text

`BdWrappedImage(painter, contentDescription, text)` (in `:bd-brand`) wraps text around a picture. With less than 544 points of room, such as on a phone, the picture is full width and the text goes under it. It comes in a third, half or full width, on either side.

More in the docs: [Picture with wrapped text](https://businessdash.us/docs/developer/byFeature/wrapped-image).

## Quizzes

A BD quiz is a form with an answer key, and `BdQuiz` (in `:bd-forms`) runs one the way BD's hosted quiz page does. It covers:

- **Questions**: lettered multiple choice, plus "I don't know" when the quiz allows it. Open answers go in a text field or text area. An open answer can match any accepted wording, or wait for BD's AI grader.
- **Feedback**: a verdict and rationale after each answer, or everything at the end.
- **Timing**: elapsed time, or a countdown that submits on its own when it runs out.
- **Results**: a score with per-question review, a thank-you when the org hides scores, or "sign in to see your results".

```kotlin
val quizzes = BdQuizzes.packageApi(BuildConfig.BD_PK, BuildConfig.BD_HOST, sessionToken = session?.sessionToken)

BdQuiz(BdQuizSource.Invitation(token), quizzes, onSignIn = { showSignIn = true })
BdQuiz(BdQuizSource.Practice("food-safety", questionLimit = 10), quizzes)
```

The Quiz tab shows a bundled sample (`app/src/main/assets/bd-demo-quiz.json`), graded on the device, until you set `bd.quiz` in `local.properties` to a practice quiz's slug.

- **Invitations**: an invitation that must be taken by the invited account shows "Sign in to begin" and calls `onSignIn`. Pass a `BdQuizzes` with the new session (`withSession`) and the quiz reloads. The taker sees the same question and choice order on every visit, because the invitation seeds the shuffle. BD grades every answer, and the app never receives the answer key.
- **Practice**: BD grades it and records nothing, open answers included. The clock pauses while a verdict is on screen, and each retake gets a new order.
- **Local quizzes**: give the fields their answer keys and grade on the device with `BdQuiz(BdQuizController(BdQuizOptions(fields, feedbackMode = BdQuizFeedbackMode.IMMEDIATE), scope))`.
- **Order**: `shuffleChoices` and `shuffleQuestions` come from the quiz's settings in BD, and a question marked "keep these choices in order" (for "All of the above") is never shuffled.
- **Reword or localize** with `words =` (`BdQuizWords`). Looks follow `style =` (`BdFormStyle`), and the app's Material theme.
- **Your own UI**: collect `BdQuizController.screen`, which holds exactly what to show, texts included, and call `choose`, `setAnswer` and `perform`.
- **Rotation and leaving**: `BdQuiz` keeps the quiz in a ViewModel, and a submit runs in the quiz's own scope, so it finishes even if the screen goes away.

The quiz engine is a port of the JS SDK's `forms-core/quiz.ts`. `./gradlew :bd:test` replays its fixtures (`bd/src/test/resources/quiz-parity.json`): every screen and state of nine scripted quizzes, the seeded shuffle, scoring, and the page around the quiz.

## Chat is polling, and that's the API

There is no SSE or WebSocket anywhere in the Package API. The platform's guidance is `chatbot/messages` every 3–5 seconds while a widget is open. `ChatFeed` wraps that in a **cold** `Flow`, so the poll starts when someone collects and stops when the collecting coroutine is cancelled — `delay` is cancellable, so leaving a screen halts the network work at the next suspension point. Nothing to unregister, nothing to leak.

The loop also de-duplicates on message id: `since` is only as good as what the server returns, and with no cursor **and** no timestamp it can't advance, replaying rows a naive collector would render twice.

## What this starter does not do

- **No customer portal UI.** Sign-in is there; the portal's jobs, quotes and invoices (`customer_portal:self`) are wired in the client but have no Compose screen yet.
- **No chat screen.** `ChatFeed` is in the client; the screen is yours to build.

## ⚠️ Verification status

Built with Gradle 9.8, AGP 8.7, Kotlin 2.0 and JDK 21 (toolchain 17). There is no Gradle wrapper in the repo; a system `gradle` works, or let Android Studio add one.

- `gradle :bd:test` passes, including the forms parity suite that replays the TypeScript forms-core fixtures. It needs no Android SDK. `ShopBlogReviewsTest.kt` replays the post-HTML cases every BD starter checks its port against (`post-html-parity.json`) and pins the product, review and request rules.
- `gradle :bd-forms:testDebugUnitTest` and `gradle :bd-sign-in:testDebugUnitTest` pass.
- `gradle :app:testDebugUnitTest` passes: Compose tests run on the JVM by Robolectric (no emulator) against a fake BD — the store's categories and filters, a product's options going into the cart and the cart count, a coupon BD refuses and one it takes, the blog's pinned posts, a tag and a post liked and commented on as a signed-in customer, the reviews' summary, "Show more", a platform filter and a written review, the saved lists outlasting a relaunch, and Stripe's return link. `PartsTest.kt` lays out a product page from the public parts and drives its style, size, quantity and add to cart, and checks the store, cart and blog parts on their own. Robolectric's Android 15 needs Java 21 to run the tests; the build sets that up.
- `gradle :app:assembleDebug` builds and `gradle :app:lintDebug` is clean. The Form tab was walked through on an API 36 emulator: steps, conditions, calculations, validation, pickers, rich text and submit. The store, product, compare, cart, order, blog, post and reviews screens were checked at phone and tablet size, light and dark, against a mock BD. Splitting the screens into parts left the store, product, cart, blog, post and reviews pixel for pixel the same in Robolectric renders.
- `BdPackageFormsBackend` and the shop against a live site have not been run from this app; they need a real site id and publishable key.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. Your app
reads the giving page, posts the gift, and sends the donor to the Stripe URL it
gets back; BusinessDash records the gift, adds the donor as a contact, notifies
the org and emails the receipt. The full guide, with this starter's code in its
own tab: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

`bd/…/Donations.kt`, on the publishable token you already use:

```kotlin
val page = client.donationPage()
if (page.isAcceptingGifts) {
    val checkout = client.startDonationCheckout(
        DonationCheckoutInput(
            amountCents = 2500,
            frequency = "monthly",
            donor = DonationDonor(name, email),
            coverFees = page.offerCoverFees,
        ),
    )
    context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(checkout.url)))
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
rendering, so a field added there appears here without a deploy. `BdForm`
draws them natively:

```kotlin
BdForm(form = "contact", publishableKey = BuildConfig.BD_PK)
```

The Form tab shows a bundled sample (`app/src/main/assets/bd-demo-form.json`)
until you set `bd.form` in `local.properties` to a Live form's slug. The sample
submits nowhere; it logs the payload a live form would send:
`adb logcat -s BdStarter`.

```sh
npx tsx node_modules/@businessdash/sdk/dist/cli.js sync-schema
```

### 5. CRUD against the custom database

```kotlin
val dataModel = client.dataModel(siteId)

// Read one page, or follow the cursor with allRecords().
val page = dataModel.records("projects")
val everything = dataModel.allRecords("projects")

// Schema changes: compute the plan, look at it, then push to the DRAFT slot.
val plan = dataModel.plan(schemaJson)
dataModel.pushDraftSchema(schemaJson)
```

`allRecords` caps at 50 pages — an unbounded loop against a growing collection
is a way to hang a phone on a background refresh.

Record **writes** go through the CLI/seed file above rather than this client:
they are batched and keyed on row identity, which is what makes a re-run update
rather than duplicate.
