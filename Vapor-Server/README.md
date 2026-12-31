# BD SDK — Vapor starter

The same generic business site every BD starter renders, on **server-side Swift**. Every page is Leaf-rendered; the browser gets HTML, and the bearer key never leaves the process.

## ⚠️ The directory name matters

This ships as `Vapor-Server`, not `Vapor`, and that is not cosmetic. SwiftPM derives a package's identity from its **directory name**, so a folder called `Vapor` collides with the `vapor` dependency and resolution dies with:

```
error: 'vapor': product 'Vapor' required by package 'vapor' target 'App'
       not found in package 'vapor'
```

…which reads like the dependency is broken when it's your folder. Rename the folder if you copy this somewhere; don't chase the dependency.

## Not the same client as the Swift app starter

The native Swift starter's `BdKit` **traps on anything but a publishable `pk_…` token**, because an app ships its credential inside the binary where `strings` finds it. A server is the opposite case: the key never leaves this process, so the client here takes a **secret key** and gets the full API rather than the publishable subset.

Keeping them separate also keeps each starter clonable on its own, which is how every other template in this repo works.

## Setup

```sh
cp .env.example .env
# Fill BD_SITE_ID and BD_API_KEY

swift run App serve --port 8080
```

Open <http://localhost:8080>. **With no BD credentials at all the site still renders** — every section falls back to local copy and a banner says what to set.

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


## The shape, file-by-file

```
Sources/App/
  configure.swift        Leaf + the client, nil-when-unconfigured
  routes.swift           every route in one place
  Bd/
    BdClient.swift     transport: bearer, Origin, the access gate
    BdCache.swift      actor, tag-addressed; + Application storage
    BdWebhook.swift    HMAC verification
    Models.swift         Content structs
    JSONValue.swift      the schema-driven surfaces + data passed to the elements
    Money.swift          cents vs decimal
    Plans.swift          the plans page: prices, sample plans, the comparison
    Paywall.swift        req.paywall(…): who may see what's kept for paying customers
    PostHtml.swift       a post's HTML rebuilt from an allowlist; reading time, date
    Resources.swift      the call surface
    Reviews.swift        the reviews' rules: breakdown, platforms, safe links, checks
    Updates.swift        the updates page's rules: kind, dates, safe links and pictures
    Shop.swift           the product page's rules: option photos, prices, "from"
    Donations.swift      giving page + checkout (see Donations below)
  Controllers/           one per surface + Contexts.swift
    ShopSupport.swift    cart cookie, element JSON, stars, the JSON-POST guard
    ShopContexts.swift   the store and blog pages' view contexts
    ProductDetail.swift  the product page's parts, worked out for the templates
  Forms/                 forms + quizzes, drawn here (FormPage, QuizPage)
Sources/BdForms/         BD's forms + quiz engine — a generated copy, see below
Resources/Views/         Leaf templates (store-nav.leaf: the store bar)
  shop/                  the shop's parts, one template each
  blog/                  the blog's parts
  reviews/               the reviews' parts
Resources/Forms/         the sample form + quiz shown until BD is connected
Public/shop/             the shop, blog and review elements, plain ES modules
Public/bd-*.css          their styles (pages, shop, blog, reviews, updates, sign-in)
Public/brand/            Google's "G" for the "Continue with Google" button
Tests/AppTests/          `swift test`: the post sanitizer and the product rules against the TypeScript's answers, the reviews' rules, /updates against a stand-in for BD
```

## Feature parity

| Surface | Route(s) | Calls |
| --- | --- | --- |
| **Home sections** | `/` | `pageBundle`, `products` |
| **Storefront** | `/store` (`?q`, `?category`, `?priceMin`, `?priceMax`, `?rating`, `?sort`), `/store/:id` (drawn from the shop's parts, `<bd-gallery>` and `<bd-product-form>`) | `productGrid`, `storeCategories`, `productData`, `productReviewPage`, `productAddons`, `relatedProducts` |
| **Wishlist + compare** | `/store/wishlist`, `/store/compare?ids=a,b` | `productData`, `productReviewPage` — the lists live in the browser |
| **Cart** | `/cart` + mutations, `POST /api/bd/cart/add` (JSON, from the product page) | `cart`, `cartAdd`, `cartClear` — `bd_cart_visitor` httpOnly cookie |
| **Checkout** | `POST /cart/checkout`, back to `/store/order` | `startCheckout` → redirect to `stripeUrl`; `checkoutStatus` |
| **Plans** | `/subscriptions` (`?billing=year`), `POST /subscriptions/:id/checkout` → Stripe | `subscriptions`, `startPlanCheckout` (as the signed-in customer). Every way to pay, worked out in `PlanPage` (`Bd/Plans.swift`); sample plans show until you publish your first, and never when BD fails to answer. |
| **Members** | `/members` | `Paywall()`: only customers with a plan get in. See [Pages for paying customers](#pages-for-paying-customers). |
| **Blog** | `/blog` (`?category`, `?tag`, `?cursor`), `/blog/:slug`, `POST /blog/:slug/like`, `POST /blog/:slug/comment` | `posts`, `post`, `blogCategories`, `blogTags`, `comments`, `likeStatus`, `toggleLike`, `postComment` |
| **Business reviews** | `/reviews` (`?source=` filters, `?shown=` shows more), `POST /reviews/write` (`<bd-review-writer>`) | The bundle's `reviews` (average, count, count per star), `reviews(limit:offset:source:)`, `PortalResource.submitReview`. The rules are `Reviews` (`Sources/App/Bd/Reviews.swift`, tested in `ReviewsTests`), the same as `reviews.ts` in the other BD starters. |
| **Updates** | `/updates` | The bundle's `updates`: the business's Google Business Profile posts and any written in the dashboard. No call of its own. The rules are `Updates` (`Sources/App/Bd/Updates.swift`, tested in `UpdatesTests`). |
| **Programmatic SEO** | `/services`, `/services/:service/:area` | `parallelVariants`, `renderParallelPage` |
| **Custom database** | `/todos` | `allRecords` |
| **Sign-in + account** | `/my-account` (the sign-in screen, rendered in Swift: `SignInController`, `Bd/SignInCore.swift`; `?next=/path` comes back after), `/api/bd-auth/customer/*`, `/api/bd-auth/sign-out` | `auth/customer/*` (password, codes, Google / Apple / GitHub / Discord), `auth/me`, `customer-portal/{work,subscription,subscription/cancel,reviews}` — `bd_session` httpOnly cookie. Signed in, the page shows the customer's plan with Cancel or Keep (left out when they have none and you sell none), their current and past jobs, and a review form on each job. What it says is worked out in `CustomerAccount` (`Sources/App/Bd/CustomerAccount.swift`, tested in `CustomerAccountTests` and `MyAccountTests`); the POSTs are `/my-account/plan` and `/my-account/review`. |
| **SEO / AEO** | `/sitemap.xml`, `/robots.txt`, `/llms.txt` | proxied |
| **Forms** | `/forms/:slug`, the home page's contact section (`BD_CONTACT_FORM`) | `forms/:slug` — schema, collection options, uploads, submit (`FormPage`) |
| **Quizzes** | `/quiz` (`BD_QUIZ`, or a sample), `/quiz/:slug`, `/quiz-invite/:token`, `/quiz-timer/:run` | `quizzes/practice/*`, `quizzes/invitations/*` (`QuizPage`) |
| **Revalidation** | `POST /api/bd/revalidate` | HMAC verify → purge cache tags |

## Forms and quizzes

Forms and quizzes are drawn on this server by the engine the Swift app starter
uses. `Sources/BdForms` is that starter's `BdForms` without its SwiftUI views —
conditions, steps, calculations, validation, uploads and submission; quizzes,
their clock and grading. `FormPage` and `QuizPage` turn the engine's state into
HTML with the SDK's `bd-form__*` / `bd-quiz__*` classes (styled by
`bd-forms.css` and `Public/forms.css`), and htmx posts each change and button
back so the page updates in place. Without JavaScript they're plain form posts.

- **The engine is a generated copy.** Don't edit `Sources/BdForms` here: change
  the Swift starter's and run `pnpm gen:native-forms` in BD's `sdk/`.
- **The secret key stays here.** Uploads and submissions go through this server
  with `BD_API_KEY`; the browser never talks to BD.
- **Quiz runs live in this process.** A practice run (or the sample) is kept in
  memory for 3 hours and found again by the `bd_quiz_run` cookie, and a timed
  quiz submits itself at zero even if the tab was closed. Behind several
  instances, pin each visitor to one (sticky sessions). Invitations are read
  from BD on every page — BD keeps their answers and clock.
- **Invitation links.** Set the quiz's invite domain (in BD's quiz builder) to
  this site and BD's invite emails link to `/quiz-invite/<token>`. One that
  needs the invited account sends the visitor to `/my-account?next=…` and back.

## The shop's, blog's and reviews' parts

The pages are laid out from parts, one Leaf template each, so you can move,
restyle, drop or replace any of them, or lay a page out your own way:

- **Shop** (`Resources/Views/shop/`): `product-detail` lays out the product
  page from `product-breadcrumbs`, `product-gallery`, `product-title`,
  `product-price`, `variant-picker`, `option-picker`, `stock-note`,
  `quantity-stepper`, `add-to-cart-button`, `cart-notice`, `save-buttons`,
  `share-button`, `product-policies`, `product-specs`, `product-addons`,
  `product-reviews`, `product-rail`, `recently-viewed` and `compare-bar`. The
  store list uses `store-search`, `category-filter`, `price-filter`,
  `rating-filter`, `clear-filters`, `sort-select`, `product-grid` and
  `product-card`; the cart, `cart-line`, `cart-summary` and `cart-actions`.
- **Blog** (`Resources/Views/blog/`): `blog-filters` and `post-card` for the
  list; `post-meta`, `post-body`, `members-only`, `post-cta`, `post-tags`,
  `like-button` and `comments` for a post.
- **Reviews** (`Resources/Views/reviews/`): `rating-summary`, `review-filter`
  and `review-card`.

A page includes a part with `#extend("shop/product-gallery")`. Leaf can't
call methods, so the controllers work out what each part shows: the product
page's parts read their piece of `detail` (`ProductDetail.swift`), drawn as
the page opens (the first option that can be bought, nothing else chosen;
the rules are `Shop`, the same as `shop.js`, and `ShopParityTests` replays
the TypeScript's answers to keep them so).

Then small custom elements, the same ones every BD starter ships, bring the
parts to life: `<bd-gallery>` steps through the photos and follows the chosen
option, and `<bd-product-form>` keeps the option buttons, price, stock,
quantity and add to cart current. They find the parts by their `data-bd-*`
attributes, so keep those on anything you restyle. The save buttons, compare
bar, add-ons, share button, recently viewed, the wishlist and compare pages,
and a post's likes and comments are elements too. They're plain ES modules in
`Public/shop/`: there is no bundler and no npm at runtime, and the browser
loads them as they are.

Where an element needs server data, the template writes it inside the element
as JSON (`<script type="application/json">#unsafeHTML(…)</script>`, with
`<`, `>` and `&` escaped by `ElementData.json`). The store list, filters,
cart, blog list and post body are plain Leaf and work without JavaScript.

- **The POSTs are guarded without CSRF middleware**, which Vapor doesn't have.
  The add-to-cart, like and comment endpoints take JSON only (a form on another
  site can't send that without a CORS preflight, which this app never answers)
  and refuse a browser `Origin` that isn't this site (`PageJSON.refusal`). The
  cookies are SameSite=Lax too. Keep both checks on any new endpoint that acts
  with the visitor's cookies.
- **Wishlist and compare** are kept in the shopper's browser (`localStorage`),
  not at BD. The compare page puts its picks in the URL (`?ids=a,b`), so a
  comparison can be shared.
- **Post HTML** is rebuilt from an allowlist by `PostHtml.safe(_:)` before it
  reaches the page: unknown tags are dropped, links and images are limited to
  web, mail, phone and same-site addresses, and every attribute is escaped. It
  is a port of the SDK's `safePostHtml`, and `swift test` replays the
  TypeScript's answers (`Tests/AppTests/Fixtures/post-html-parity.json`) to
  keep it so. Don't print `content` with `#unsafeHTML` anywhere else.
- **Likes and comments** go out with the customer's `bd_session` cookie as
  `X-BD-Session-Token`. Signed out, the like button and comment box become
  links to `/my-account?next=…`, which comes back to the post.
- **A literal `#` in a template is a Leaf tag** when a letter follows it
  (`href="/#contact"`, even inside an HTML comment). Write `\#`.

## Five things that will bite you

**1. The webhook needs the RAW body.** `WebhookController` reads `req.body.string`, never `req.content.decode`. Decoding and re-encoding changes key order and whitespace, so the HMAC stops matching — and it fails looking exactly like a wrong secret. Vapor doesn't consume the body before your handler the way Phoenix's `Plug.Parsers` does, so no custom body reader is needed here; just don't round-trip it.

**2. The access gate answers reads with HTTP 200.** A lapsed plan returns `{"available": false, …}` in the *body*. `BdClient` checks the body *before* the status, deliberately — a status-first check renders an empty page and never notices.

**3. Money has two shapes.** Product, subscription and invoice totals are **integer cents**; cart `unitPrice`/`subtotal` arrive **decimal**. `Money.cents` and `Money.amount` are separate so you pick deliberately. Leaf can't call methods, so contexts format money in Swift — which is also what keeps the decision where the type system helps.

**4. Checkout returns `stripeUrl`, not `url`.**

**5. The cart visitor token is generated locally.** There is no endpoint that mints one — `cart/session` is a tokenized iframe embed, a different feature. It lives in an httpOnly cookie; the cart itself lives at BD, which is why this works behind a load balancer with no sticky sessions.

## Pages for paying customers

One line keeps routes for customers with a plan. Signed out, they sign in and
come back; without the plan, they go to `/subscriptions`:

```swift
app.grouped(Paywall("pro")).get("reports", use: ReportsController.page)  // the plan's key or id
app.grouped(Paywall()).get("members", use: PlansController.members)      // any plan

try await req.paywall("pro")  // the same, inside a handler
```

Part of a page: pass `access: await req.paywallAccess("pro")` in the view's
context, then

```
#if(access.allowed):
  What they paid for
#else:
  #extend("paywall-notice")
#endif
```

BusinessDash decides, and the check runs on this server. A yes is kept in this
process's memory for five minutes. A no is never kept, so someone who has just
paid gets in on the next page. When BusinessDash can't be reached it stays
closed. With `paywallAccess`, load what they paid for only when `access.allowed`.

## Your logo and beta sign-up

`#bdLogo("company", "Your Business")` draws the business's logo from the dashboard, or the text until there is one. `bd.access` reads a beta or waitlist (`program`) and applies to it for a signed-in customer (`apply`). Both also answer as JSON under `/api/bd-auth`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## A picture with wrapped text

`#bdWrappedImage("/oven.jpg", "Our oven", "half", "right")` places a picture for the text after it to wrap around. Put both in a `<div style="display:flow-root">`. In a narrow column, such as a phone, the picture is full width and the text goes under it. It comes in a third, half or full width, on either side.

More in the docs: [Picture with wrapped text](https://businessdash.us/docs/developer/byFeature/wrapped-image).

## What this starter does not do

- **Part of the customer portal.** `/my-account` has the sign-in screen (password, emailed codes, Google / Apple / GitHub / Discord — WorkOS underneath, through BD's `auth/customer/*`) and, signed in, the customer's plan, jobs and reviews. The rest of `PortalResource` is there to build on.
- **The Apple logo is a stand-in.** The "Continue with Apple / Google / Discord" buttons follow each brand's rules (`Bd/SignInProviderButtons.swift`, and the "Provider buttons" block of `Public/bd-sign-in.css`): Google's own "G" and Discord's own symbol are in. Apple allows only its own logo artwork, which needs Apple's licence accepted before it can be downloaded, so the logo is a placeholder drawing in one place, `AppleLogoArtwork`; its comment says how to paste Apple's two files in. Do that before shipping a site that offers Apple sign-in.
- **Few tests.** `swift test` covers the rules (posts, products, reviews, updates) and `/my-account` and `/updates` against a stand-in for BD. The other pages are exercised by running them.

## Verification

`swift build` passes under **Swift 6 language mode**, and `Sources/BdForms` also builds on Linux (Swift 6.0). The forms and quizzes were driven in a browser against the bundled samples and a stand-in for BD's API: a form's steps, validation, uploads and submit; practice, timed and invitation quizzes, including sign-in and back. The store and blog were driven in a browser at desktop and phone widths against a stand-in for BD's shop and blog API: filters and sort, options and price, add to cart, the cart's lines, wishlist, compare, the order page, the post list's tag filter, a post's body, and a signed-in like and comment. `swift test` passes. The server has not been run against a live BD site from this machine.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. Your app
reads the giving page, posts the gift, and sends the donor to the Stripe URL it
gets back; BusinessDash records the gift, adds the donor as a contact, notifies
the org and emails the receipt. The full guide, with this starter's code in its
own tab: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

`Bd/Donations.swift` adds two calls to the app's client
(`req.application.bd`, nil until configured):

```swift
app.post("give") { req async throws -> Response in
    guard let bd = req.application.bd else { throw Abort(.serviceUnavailable) }
    let origin = Environment.get("BD_SITE_ORIGIN") ?? "http://localhost:8080"
    let checkout = try await bd.startDonationCheckout(DonationCheckoutInput(
        amountCents: 2500,
        frequency: "monthly",
        coverFees: true,
        donor: DonationDonor(name: name, email: email),
        message: nil,
        successUrl: "\(origin)/give/thanks",
        cancelUrl: "\(origin)/give"
    ))
    return req.redirect(to: checkout.url, redirectType: .normal) // 303
}
// The page: try await bd.donationPage(); print taxStatement with #(…)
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
- **Return URLs must be on a verified domain** (Settings → Organization), or
  the call fails with `400 return_url_not_verified`. `localhost` works in
  development.
<!-- [/bd:donations] -->

## Data: environment, schema, seeding, CRUD

Everything below is the same in every starter — the CLI and the seed module are
the same tools whatever language the app is written in.

### 1. Environment variables

Copy `.env.example` to `.env` and fill these in. The site reads them, and so do
the commands below:

| Variable | What it is |
|---|---|
| `BD_API_KEY` | A **secret** key, from the dashboard's API keys page. |
| `BD_SITE_ID` | Which site this is. |
| `BD_HOST` | BusinessDash's address. `https://businessdash.us` if you leave it out. |

> The secret key is for the server and these commands. Never give it a name
> your framework sends to the browser.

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

```swift
let page = try await client.dataModel.records(object: "projects")

// Follows the cursor for you, capped so a background refresh cannot hang.
let everything = try await client.dataModel.allRecords(object: "projects")
```

Record **writes** go through the CLI/seed file above rather than this client:
they are batched and keyed on row identity (`universalIdentifier`), which is
what makes a re-run update the row rather than create a second one.
