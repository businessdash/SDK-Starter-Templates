# BD SDK — T3 App starter

Same generic business site as the other framework starters, built on the **T3 Stack** (Next.js App Router + tRPC + Drizzle, with Tailwind if you chose it). The unique shape here is **tRPC for the SDK surface** — instead of REST endpoints or server functions, every BD call is a typed tRPC procedure with end-to-end type inference into the React components.

## What's new (SDK 0.9.53)

Three additions, mirrored across every starter:

| Surface | Route(s) | SDK entrypoint |
| --- | --- | --- |
| **AEO / llms.txt** | `/llms.txt` (+ `/ai/product-feed` redirect) | `llmsTxtHandler` + `productFeedUrl` from `@businessdash/sdk/distribution` |
| **MCP connector proxy** | `/api/mcp` + `/.well-known/mcp.json` | `mcpHandler` + `mcpManifestHandler` from `@businessdash/sdk/mcp` |
| **Relational custom collections** | `/todos` | `collection()` + `bd` builders, `dataModel.listRecords`, generated `todo-form` |

- **AEO surfaces.** Orgs curate an answer-engine index + product feed at BD → Marketing → AI Distribution; the llms.txt convention only works at the site's own root, so `src/app/llms.txt/route.ts` proxies it from this domain. The product feed needs no proxy — submit its BD URL (built by `productFeedUrl`) to merchant programs directly; `/ai/product-feed` is a convenience redirect to it.
- **MCP connector.** `src/app/api/mcp/route.ts` + `src/app/.well-known/mcp.json/route.ts` give this self-hosted domain the same per-site MCP connector the platform serves natively — the URL an org hands to Claude / ChatGPT / Gemini is their own site. The proxy is thin: BD still enforces the org's MCP opt-in and per-tool write gates.
- **Todos demo.** `bd.data-model.config.ts` declares two related collections (`todos`, and `todoImages` with a required RELATION to `todos`) with the 0.9.50+ `collection()` + `bd` builders. Push with `pnpm sync-data-model`, promote in the dashboard, set the generated "Todo Form" live, then open `/todos` — it lists todos (images joined on) via `dataModel.listRecords` and creates todos by submitting the generated `todo-form`. Reads go through the data-model client, writes go through forms; there is no direct row-write API for consumers.

## Why T3's shape is interesting

T3's whole identity is end-to-end type safety. For the BD integration that means:

- **One `bdRouter`** declares every SDK call as a tRPC procedure. Inputs validated with Zod, returns inferred. The TypeScript that flows from the SDK in `src/server/lib/bd.ts` through the tRPC router to the React components is unbroken — no type-script-shaped fetch wrappers, no manual response types.
- **Server Components call procedures directly** via `api.bd.home()`. No HTTP round-trip — the procedure runs in the same Node process as the page render.
- **Client Components use the tRPC react hooks** (`useQuery`, `useMutation`) — fully typed inputs, fully typed responses, optimistic updates and refetches handled by the existing TanStack Query layer the T3 template already wires up.
- **`src/server/lib/bd.ts`** uses `import "server-only";` so Next throws a build error if any client component imports it. The bearer key is impossible to leak.

```
browser → Server Component → api.bd.home() → bdRouter.home → bd.gallery.list(...) → BD
        ↘ Client Component → api.bd.confirmBooking.useMutation → bd.scheduling.confirmBooking(...)
                                                                  ↑
                                                                  └ SDK only in src/server/
```

## Setup

```sh
pnpm install     # or npm / bun
cp .env.example .env
# Fill BD_API_KEY + BD_SITE_ID + BD_PACKAGE_API_BASE_URL

pnpm dev
```

Open http://localhost:3000.

The pages style themselves with plain CSS: `src/styles/globals.css` pulls in `reset.css` (the page reset) and holds the starter's colours, spacing and components; `src/app/layout.tsx` adds the SDK's form styles and the shop's, blog's and reviews' `bd-*.css` files.

<!-- [bd:tailwind] -->
### Tailwind CSS

Tailwind is set up for your own markup: `src/styles/tailwind.css` is imported by `src/app/layout.tsx`, and `@tailwindcss/postcss` builds it (`postcss.config.js`). Use its classes anywhere in `src/`; `font-sans` is Geist. The starter's pages, shop, blog and reviews don't use Tailwind, so they look the same with it or without it. Preflight, Tailwind's reset, is left out because `reset.css` does the same job.

<!-- [/bd:tailwind] -->
For production:

```sh
pnpm build
pnpm start
```

## What's in each section

### Home page (`src/app/page.tsx`)

| Section | Where it lives | SDK call |
| --- | --- | --- |
| **Hero / About / Services** | `api.bd.home()` (server) reads marketing bundle, passes to React components | `bd.marketing.getPageBundle(...)` |
| **Gallery** | Same `api.bd.home()` with const-generic field selection | `bd.gallery.list({ limit: 12, fields: [...] as const })` |
| **Blog** | Same `api.bd.home()` | `bd.blog.listPosts({ limit: 6 })` | <!-- [bd-line:blog] -->
| **Booking** | Event-type list from `home()`; slots via `api.bd.fetchSlots.useQuery`, confirm via `api.bd.confirmBooking.useMutation` | `bd.scheduling.listEventTypes()`, `getAvailableSlots(...)`, `confirmBooking(...)` | <!-- [bd-line:booking] -->
| **Contact form** | Form schema from `home()`; submit via `api.bd.submitForm.useMutation` | `bd.forms.schema(slug)`, `bd.forms.submit(...)` |
| **Reviews teaser** | `Reviews.tsx`: the average and the newest three from the bundle, with a link to `/reviews` | `bundle.reviews` |
| **`/reviews`** | `app/reviews/page.tsx` + `_components/bd/reviews/`: the average with a bar per star, a platform filter (`?source=`), each review with its photos and a "Read on Google/Yelp" link, "Show more" (`?shown=`), and "Write a review" for signed-in customers (`writeReviewAction`) | `bundle.reviews` (`rating`, `counts`), `bd.reviews.list({ limit, offset, source })` |
| **News banner** | `NewsBanner.tsx` (dismissible bar, `sessionStorage`) fed by `bundle.banner` | `bundle.banner` (passthrough) |
| **Updates feed + `/updates`** | `Updates.tsx` on the home page and `app/updates/page.tsx`, fed by `bundle.updates` (Google Business posts) | `bundle.updates` (passthrough) |
| **JSON-LD (SEO)** | `homeJsonLd()` in `src/server/lib/bd-seo.ts`, injected server-side into the page | `localBusiness()` + `website()` from `@businessdash/sdk/seo` |

`/reviews` draws `<ReviewsView>`, the whole page, built from `RatingSummary` (the average and a bar per star, with the writer beside it), `ReviewFilter` (the platform links) and `ReviewCard` (one review), each its own file in `src/app/_components/bd/reviews/`, so you can lay them out your own way.

<!-- [bd:store] -->
### Storefront (`src/app/store/*`)

The cart is keyed on a visitor token we own — an httpOnly `bd_cart_visitor`
cookie minted by the cart Server Actions on first mutation. All cart/checkout
logic lives in `src/app/_actions/store.ts` (Server Actions); the SDK only ever
runs server-side.

| Route | Where it lives | SDK call |
| --- | --- | --- |
| `/store`: search, category, price, rating, sort | `page.tsx` + `_components/StoreView.tsx` | `bd.storefront.listProductsWithMeta(...)`, `listCategories()` |
| `/store/[id]`: photos per option, option buttons, specs, add-ons, reviews (`?reviews=`), related, recently viewed | `page.tsx` + the shared `ProductDetail` | `bd.storefront.getProduct(id)`, `getProductReviews`, `getProductAddons`, `getRelatedProducts`, `cart.forVisitor(token).addItem(...)` |
| `/store/wishlist` | the shared `WishlistView` | none: kept in the browser |
| `/store/compare` (up to four, `?ids=`) | `page.tsx` + the shared `CompareTable` | `bd.storefront.getProduct(id)` per product |
| `/store/cart` | `CartClient.tsx` — qty ±, remove, clear, coupon, checkout | `cart.forVisitor(token).{updateItem,removeItem,clear,applyCoupon,removeCoupon}`, `checkout.forVisitor(token).start(...)` |
| `/store/order` | Stripe return page — confirms payment | `bd.checkout.getStatus(sessionId)` |

The shop's parts are in `src/app/_components/bd/shop/`: the product page,
compare table, wishlist, save and compare buttons, compare bar and product
rails, plus `shop.ts`, the framework-free logic behind them (shaping a product
for its page, and the wishlist, compare and recently viewed lists, which live in
the browser's localStorage). The chosen options travel with the cart line
(`options: { Size: "42" }`), and the cart prices them. Styles are in
`src/styles/bd-shop.css`.

#### The shop's parts

`<ProductDetail>` is the whole product page, and the store and cart pages are laid out from the same kind of parts. Each part is its own file, so you can move, restyle or drop one, or build your own pages from them:

| Page | Parts |
| --- | --- |
| Store | the filters (`StoreSearch`, `CategoryFilter`, `PriceFilter`, `RatingFilter`, `ClearFilters`, `SortSelect`), `ProductGrid`, `ProductCard`, `StarRating`, `SaveButtons`, `CompareBar` |
| Product (`ProductDetail`) | `ProductBreadcrumbs`, `ProductGallery`, `ProductTitle`, `ProductPrice`, `VariantPicker`, `OptionPicker`, `StockNote`, `QuantityStepper`, `AddToCartButton`, `CartNotice`, `SaveButtons`, `ShareButton`, `ProductPolicies`, `ProductSpecs`, `ProductAddons`, `ProductReviews`, `ProductRail`, `CompareBar` |
| Cart | `CartLine`, `CouponForm`, `CartSummary` |
| Wishlist, compare | `WishlistView`, `CompareTable` |

The product page's parts are in `src/app/_components/bd/shop/`; the store page's (`ProductCard`, `ProductGrid`, and `StoreFilters.tsx`: `StoreSearch`, `CategoryFilter`, `PriceFilter`, `RatingFilter`, `ClearFilters`, `SortSelect`) and the cart's are next to `StoreView.tsx` and `CartClient.tsx` in `src/app/store/_components/`.
<!-- [/bd:store] -->

<!-- [bd:blog] -->
### Blog (`src/app/blog/*`)

| Route | Where it lives | SDK call |
| --- | --- | --- |
| `/blog`: by category or tag, older posts | `page.tsx` + the shared `BlogIndex` | `bd.blog.listPosts(...)`, `listCategories()`, `listTags()` |
| `/blog/[slug]`: likes, comments | `page.tsx` + the shared `BlogPost`, actions in `src/app/_actions/blog.ts` | `bd.blog.getPost(slug)`, `listComments(slug)`, `withSession(token).{likeStatus,toggleLike,postComment}` |

Liking and commenting need a signed-in customer (the `bd_session` cookie from
`/my-account`). A post's HTML is rebuilt from an allowlist by `safePostHtml` in
`src/app/_components/bd/blog/blog.ts` on the server, and only that rebuilt HTML
reaches the page, so a post can't carry a script. Styles are in
`src/styles/bd-blog.css`.

#### The blog's parts

`<BlogIndex>` and `<BlogPost>` are the whole pages, built from parts in `src/app/_components/bd/blog/`, one file each:

| Page | Parts |
| --- | --- |
| Blog (`BlogIndex`) | `BlogFilters` (categories and tags), `PostCard` |
| Post (`BlogPost`) | `PostMeta`, `PostForm` (a form in the post), `PostBody` (or `MembersOnly` for a members-only post signed out), `PostCta`, `PostTags`, `LikeButton`, `Comments` (`CommentForm`, `CommentList`) |
<!-- [/bd:blog] -->

<!-- [bd:subscriptions] -->
### Plans (`/store/subscriptions`)

`src/app/store/subscriptions/page.tsx` shows every plan you've published in
Business Dash (Store, then Plans) with all its prices: a monthly / yearly switch
(a link, `?billing=year`), one-time prices, and a comparison table. Until you
publish one it shows sample plans, which can't be bought. The cards are
`_components/bd/plans/PlanList.tsx`, styled by `src/styles/bd-plans.css`.
Choosing one runs `subscribeAction`, which signs the customer in first and then
starts `subscriptions.withSession(token).startCheckout(planId, { priceId })`.

### Members-only pages (`/members`)

`src/app/members/page.tsx` is an example of a page only customers with a plan
can open. The check is one line on the server:

```ts
const access = await checkPaywall("pro", "/members"); // null instead of "pro" = any plan
if (!access.allowed) redirect(access.href);
```

Keep what's paid for in server components. Anything in a `"use client"` file is
in the site's JavaScript, where everyone can read it.

For part of a page, wrap it in `<BdPaywall access={access}>` from
`@businessdash/sdk/react-paywall`: others see a short notice with a link to the
plans. To draw something differently for customers with a plan (a lock in a menu,
an upgrade button), use `usePaywall("pro")` from `@businessdash/sdk/react`, as
`MembersLink.tsx` does. Every component shares one answer, kept for five
minutes, so it doesn't ask again on each page; a "no" is asked again when the
customer comes back from paying, and nobody has to sign out and in.
<!-- [/bd:subscriptions] -->

### Auth + customer portal

| Surface | Where it lives | SDK call |
| --- | --- | --- |
| Auth handler | `src/app/api/bd-auth/[...slug]/route.ts` (catch-all: sign-in / sign-up / callback / sign-out / me) | `createAuthHandler({...})` |
| Header sign-in/up/out | `src/app/_components/bd/AuthButtons.tsx` (`SignIn`/`SignUp`/`SignOut`/`useUser` from `@businessdash/sdk/react`) | — |
| `/my-account` | signed-in user + work bundle + review form | `getTenantSession(...)`, `customerPortal(org).withSession(token).getWork()` |
| Review submit | `src/app/_actions/review.ts`: `submitReviewAction` for `ReviewForm.tsx`, `writeReviewAction` for the `/reviews` writer | `customerPortal(org).withSession(token).submitReview(...)` |

### SEO routes + programmatic pages

| Route | Where it lives | SDK call |
| --- | --- | --- |
| `/sitemap.xml` | proxies the BD endpoint | `parallelPages.sitemapUrl()` (path) |
| `/robots.txt` | proxies the BD endpoint | `parallelPages.robotsUrl()` (path) |
| `/services/[service]/[area]` | programmatic SEO page (`generateStaticParams` + render) | `bd.parallelPages.listVariants("service-area")`, `.render("service-area", { service, area })` |

### Suspension handling

`src/server/lib/bd.ts` exports `readOrUnavailable(...)` and a
`SiteUnavailableError`. Reads that can hit a suspended org (the marketing
bundle, the storefront) are wrapped so a fully-suspended account surfaces a
minimal "site unavailable" state instead of a stack trace. The parallel-page
route re-throws `BdServiceSuspendedError` to the framework error boundary.

Every surface no-ops gracefully when the BD env is unset — the home page
renders local fallback content, and the store / account / SEO routes show a
"not connected" notice or an empty-but-valid response.

## Adding a new SDK surface

One pattern, two halves:

1. **Server** — add a procedure to `src/server/api/routers/bd.ts`:
   ```ts
   myNewCall: publicProcedure
     .input(z.object({ ... }))
     .query(async ({ input }) => {
       const bd = getBd();
       return await bd.x.y(input);
     }),
   ```
2. **Client** — call it from a component:
   - Server Component: `await api.bd.myNewCall({...})`
   - Client Component: `api.bd.myNewCall.useQuery({...})` or `.useMutation()`

That's it. tRPC handles transport + types end-to-end.

## Webhook revalidation (built in)

`src/app/api/bd/revalidate/route.ts` is one line:

```ts
export { POST } from "@businessdash/sdk/next/revalidate";
```

The SDK handler reads `BD_REVALIDATION_SECRET` from env, verifies the HMAC, and calls Next's `revalidateTag(...)`. Register the URL at BD → Settings → Integrations and paste the revealed `whsec_…` into your env.

Since this starter uses `export const dynamic = "force-dynamic"` on the home page, every request re-renders server-side — the webhook is the right wiring for once you add cache-tag-based ISR.

## Environment variables

Validated in `src/env.js`, documented in `.env.example`:

| Var | Required for | Notes |
| --- | --- | --- |
| `BD_API_KEY` | everything | secret site key (server-only) |
| `BD_SITE_ID` | everything | site UUID |
| `BD_PACKAGE_API_BASE_URL` | everything | e.g. `https://businessdash.us` |
| `BD_REVALIDATION_SECRET` | webhook | `whsec_…` HMAC secret |
| `BD_AUTH_CALLBACK_URL` | auth / portal | your `/api/bd-auth/callback` URL, with its host proven once in Business Dash → Developer & API keys → Sign-in |
| `NEXT_PUBLIC_SITE_URL` | JSON-LD | production origin; defaults to `https://example.com` |

## Project layout (BD-relevant only)

```
.
├── bd.config.ts                                # marketing schema + parallel-page def
├── src/
│   ├── env.js                                    # BD env vars (+ auth callback, site URL)
│   ├── server/
│   │   ├── lib/
│   │   │   ├── bd.ts                           # SDK client + bundle/banner/updates/reviews + suspension
<!-- [bd:store,subscriptions] -->
│   │   │   ├── bd-store.ts                     # storefront / cart / checkout / subscriptions helpers
<!-- [/bd:store,subscriptions] -->
│   │   │   ├── bd-blog.ts                      # blog reads, likes and comments <!-- [bd-line:blog] -->
│   │   │   ├── bd-portal.ts                    # session + customer-portal helpers
│   │   │   └── bd-seo.ts                        # server-side JSON-LD builder
│   │   └── api/
│   │       ├── root.ts                           # registers bdRouter
│   │       └── routers/bd.ts                   # tRPC procedures (home + RPCs + reviewsPage)
│   ├── app/
│   │   ├── page.tsx                              # home: sections + banner + updates + reviews + JSON-LD
│   │   ├── _actions/                             # Server Actions
<!-- [bd:store] -->
│   │   │   ├── store.ts                          # cart / checkout (mints bd_cart_visitor cookie)
<!-- [/bd:store] -->
│   │   │   ├── blog.ts                           # like and comment <!-- [bd-line:blog] -->
│   │   │   └── review.ts                         # customer review submit (my-account form + /reviews writer)
│   │   ├── _components/bd/
│   │   │   ├── Header.tsx / Footer.tsx / Hero.tsx / About.tsx / Services.tsx
│   │   │   ├── Gallery.tsx / Blog.tsx / Booking.tsx / ContactForm.tsx
│   │   │   ├── shop/                             # shared shop parts + shop.ts <!-- [bd-line:store] -->
│   │   │   ├── blog/                             # shared blog parts + blog.ts <!-- [bd-line:blog] -->
│   │   │   ├── AuthButtons.tsx                   # SignIn/SignUp/SignOut + useUser
│   │   │   ├── ReviewForm.tsx                    # "use client" review submit form
│   │   │   ├── Reviews.tsx                       # home teaser: average + newest three
│   │   │   ├── reviews/                          # /reviews page parts + reviews.ts rules
│   │   │   ├── Updates.tsx                       # bundle.updates feed
│   │   │   └── NewsBanner.tsx                    # dismissible bundle.banner bar
<!-- [bd:store] -->
│   │   ├── store/                                # /store, /store/[id], wishlist, compare, cart, order
<!-- [/bd:store] -->
<!-- [bd:subscriptions] -->
│   │   ├── store/subscriptions/                  # plans
│   │   ├── members/page.tsx                      # example page for customers with a plan
<!-- [/bd:subscriptions] -->
│   │   ├── blog/                                 # /blog, /blog/[slug] <!-- [bd-line:blog] -->
│   │   ├── reviews/page.tsx                      # /reviews: rating, filter, reviews, write one
│   │   ├── my-account/page.tsx                   # signed-in portal + review form
│   │   ├── services/[service]/[area]/page.tsx    # programmatic SEO page
│   │   ├── sitemap.xml/route.ts                  # proxies BD sitemap
│   │   ├── robots.txt/route.ts                   # proxies BD robots
│   │   └── api/
│   │       ├── bd/revalidate/route.ts          # one-liner webhook receiver
│   │       └── bd-auth/[...slug]/route.ts      # createAuthHandler catch-all
│   └── styles/globals.css                        # reset + BD tokens + parity-surface styles (+ bd-shop.css, bd-blog.css)
├── .env.example
├── README.md
└── package.json
```

The BD layer plugs into the existing T3 conventions cleanly — the tRPC client/server boundary, the Drizzle DB layer all stay as-is.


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

A server action in `src/app/give/page.tsx`, using the secret key:

```ts
async function give(form: FormData) {
  'use server'
  const bd = createBdApiClient({
    apiKey: process.env.BD_API_KEY!,
    baseUrl: process.env.NEXT_PUBLIC_BD_PACKAGE_API_BASE_URL!,
  })
  const site = process.env.NEXT_PUBLIC_SITE_URL!
  const { url } = await bd.donations.startCheckout({
    amountCents: Number(form.get('amount')),
    frequency: form.get('monthly') ? 'monthly' : 'one_time',
    coverFees: form.get('coverFees') === 'on',
    donor: { name: String(form.get('name')), email: String(form.get('email')) },
    successUrl: `${site}/give/thanks`,
    cancelUrl: `${site}/give`,
  })
  redirect(url)
}
// The page itself: const page = await bd.donations.get()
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

## Where your content comes from

Nothing business-specific is hardcoded in this template — it all comes from BD,
through **two distinct sources**. Keep them straight:

### 1. Company Profile — managed in the dashboard

Your **service hours, service areas, payment options, warranties, social links,
and phone number** are edited in your BD dashboard under
**Settings → Company Profile**, and arrive on the marketing bundle. Read them off
the bundle — never hardcode them in this template:

```ts
const bundle = await client.marketing.getPageBundle({ pageKey, locale });
bundle.company.profile.operationHours; // service hours
bundle.company.profile.serviceAreas;   // areas served
bundle.company.profile.paymentOptions; // accepted payments
bundle.company.profile.warranties;     // warranty terms
bundle.company.profile.socials;        // footer social links
bundle.company.profile.phone;          // footer phone
```

Change them in the dashboard and the site follows. They are **not** part of the
content sync below.

### 2. Marketing content — schema + content sync

Your page copy (hero, about, services, …) is declared as a schema in
`bd.config.ts` and seeded from `src/content/<locale>/…`. Push both with the
package scripts:

```sh
sync-schema    # push the content SCHEMA to BD's draft slot, then promote it in the dashboard
sync-content   # seed the section VALUES from src/content/**
```

Put one JSON file per section under `src/content/<locale>/<page>/<section>.json`
(matching `bd.config.ts`), then run `sync-content`. Edit and re-run any time.

## Data: environment, schema, seeding, CRUD

Everything below is the same in every starter — the CLI and the seed module are
the same tools whatever language the app is written in.

### 1. Environment variables

Copy `.env.example` to `.env` and fill these in. The site reads them, and so do
the commands below:

| Variable | What it is |
|---|---|
| `BD_API_KEY` | A **secret** key, from the dashboard's API keys page. |
| `NEXT_PUBLIC_BD_SITE_ID` | Which site this is. |
| `NEXT_PUBLIC_BD_PACKAGE_API_BASE_URL` | BusinessDash's address. `https://businessdash.us` if you leave it out. |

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
