# BD SDK — Astro starter

A full generic business site built on **Astro SSR** (`output: "server"`, Node adapter). The data-fetch pattern is the cleanest of any framework — no separate proxy process, no in-browser SDK client. Each `.astro` component renders on the server and calls `bd.X.method(...)` directly during render; interactive surfaces ship a tiny inline `<script>` "island" that talks to same-origin Astro endpoints (which call the SDK). The bearer key never leaves the server.

This template is at **BD SDK feature parity** with the reference consumer (DGP-2026): marketing sections, scheduling, forms, storefront + cart + checkout, subscriptions, customer auth + portal, reviews, news banner, updates feed, JSON-LD + sitemap/robots, programmatic service-area pages, and graceful suspension handling.

## Why this shape

Astro's `output: "server"` mode runs every page render on the Node server (or Vercel / Cloudflare / Netlify edge — swap the adapter in `astro.config.mjs`). That puts the SDK exactly where it should be:

```
browser → page request → Astro renders → bd.gallery.list(...) → BD Package API
                                       ↑
                                       └ @businessdash/sdk + bearer key on the server
```

Every surface **degrades gracefully** when BD env is unset — pages render with placeholder/demo content or a clear "not connected" empty state instead of crashing.

## What's new (SDK 0.9.53)

Three additions, mirrored across every starter — all server endpoints or server renders, so the shape above doesn't change:

- **AEO / llms.txt** — `src/pages/llms.txt.ts` serves the answer-engine index the org curates at BD → Marketing → AI Distribution from this site's own root (`llmsTxtHandler` from `@businessdash/sdk/distribution`). The product feed needs no proxy — submit its BD URL (built by `productFeedUrl`) to merchant programs directly; `src/pages/ai/product-feed.ts` is a convenience redirect to it.
- **MCP connector proxy** — `src/pages/api/mcp.ts` (JSON-RPC) + `src/pages/.well-known/mcp.json.ts` (discovery manifest) give this self-hosted domain the same per-site MCP connector the platform serves natively, via `mcpHandler` + `mcpManifestHandler` from `@businessdash/sdk/mcp`. The URL an org hands to Claude / ChatGPT / Gemini is their own site; BD still enforces the org's MCP opt-in and per-tool write gates.
- **Relational custom collections (`/todos`)** — `bd.data-model.config.ts` declares two related collections (`todos`, and `todoImages` with a required RELATION to `todos`) with the 0.9.50+ `collection()` + `bd` builders. Push with `pnpm sync-data-model`, promote in the dashboard, set the generated "Todo Form" live, then open `/todos` — the page lists todos (images joined on, in `src/lib/bd-todos.ts`) via `dataModel.listRecords`, and creates go through the generated `todo-form` rendered by the `<bd-form>` element over the existing `/api/bd/forms/[slug]` proxy. Reads go through the data-model client, writes go through forms; there is no direct row-write API for consumers.

## Setup

```sh
bun install     # bun.lockb is committed; or npm install / pnpm install
cp .env.example .env.local
# Fill BD_API_KEY, BD_SITE_ID, BD_PACKAGE_API_BASE_URL
# (optional) BD_REVALIDATION_SECRET, BD_AUTH_CALLBACK_URL

bun run dev
```

Open http://localhost:4321 (Astro's default dev port).

For production:

```sh
bun run build      # → ./dist
bun run preview    # node ./dist/server/entry.mjs
bun run check      # astro check (typecheck)
```

<!-- [bd:tailwind] -->
## Tailwind CSS

Tailwind is set up for your own markup: `src/styles/tailwind.css` is imported in `src/layouts/Layout.astro`, and `@tailwindcss/vite` builds it (see `astro.config.mjs`). Use its classes anywhere in `src/`. The starter's pages, shop, blog and reviews style themselves with `global.css` and the `bd-*.css` files, so they look the same with Tailwind or without it. Preflight, Tailwind's reset, is off for that reason; `tailwind.css` says how to turn it on.

<!-- [/bd:tailwind] -->
## Schema sync (CLI)

`bd.config.ts` is the single source of truth for the dashboard-editable content model + brand tokens + the `service-area` parallel page. Three scripts run the SDK CLI via `tsx`:

```sh
bun run sync-schema    # publish the JSON-Schema artifact to BD's draft slot
bun run sync-content   # (optional) push a local JSON content tree up to BD
bun run print-schema   # print the resolved schema (debugging)
```

## Surfaces

### Marketing sections (home, `/`)

Composed in `src/pages/index.astro` through the shared `src/layouts/Layout.astro` shell (banner + JSON-LD + header + footer).

| Section | SDK call | Render strategy |
| --- | --- | --- |
| **Hero / About / Services** | `bd.marketing.getPageBundle({ pageKey: "home" })` | Server-only |
| **Gallery** | `bd.gallery.list({ limit, fields: [...] as const })` | Server-only, typed const-generic field selection |
| **Reviews** | home: the average and the first few from `bundle.reviews`, linking to `/reviews`; `/reviews`: bars per star, platform filter, "Show more", writing one (`reviews.list`, `submitReview`) | Server-render + custom element |
| **Blog** | `bd.blog.listPosts({ limit: 6 })`, with a link to `/blog` | Server-only | <!-- [bd-line:blog] -->
| **Booking** | `bd.scheduling.listEventTypes()` + `/api/bd/scheduling/*` island | Hybrid | <!-- [bd-line:booking] -->
| **Contact form** | `bd.forms.schema(slug)` + `/api/bd/forms/[slug]` island | Hybrid |

<!-- [bd:store] -->
### Storefront (`/store`)

The same shop as the Business Dash demo store, server-rendered:

- `src/pages/store/index.astro` — the product list via `storefront.listProductsWithMeta()`: search, category, price, rating and sort, all in the URL (`?q`, `?category`, `?min`, `?max`, `?rating`, `?sort`). The facets are links and the rest are GET forms, so it works without JavaScript and a filtered list can be shared.
- `src/pages/store/[id].astro` — one product: photos that follow the chosen option, option and size buttons, the price for what's chosen, quantity, add to cart, save, compare, share, details and specs, add-ons, reviews (`?reviews=20` shows more), related products and recently viewed.
- `src/pages/store/wishlist.astro` and `compare.astro` — saved products, and up to four side by side (`?ids=a,b`, so a comparison can be shared).
- `src/pages/store/cart.astro` — full cart: quantity / remove / coupon / clear / checkout, all driven by islands that POST to the cart endpoints and re-render from the returned `CartSnapshot`
- `src/components/StoreNav.astro` — the bar on every store page: products and plans, then wishlist, compare and the cart with their counts.

Every page is laid out from Astro components in `src/components/shop/`, one file each, so you can move, restyle or drop one, or build your own pages from them:

| Page | Parts |
| --- | --- |
| Store | `StoreSearch`, `CategoryFilter`, `PriceFilter`, `RatingFilter`, `ClearFilters`, `SortSelect` (with `store-filters.ts` for the URL), `ProductGrid`, `ProductCard`, `SaveButtons`, `CompareBar` |
| Product (`ProductDetail`) | `ProductBreadcrumbs`, `ProductGallery`, `ProductTitle`, `ProductPrice`, `VariantPicker`, `OptionPicker`, `StockNote`, `QuantityStepper`, `AddToCartButton`, `CartNotice`, `SaveButtons`, `ShareButton`, `ProductPolicies`, `ProductSpecs`, `ProductAddons`, `ProductReviews`, `ProductRail`, `RecentlyViewed`, `CompareBar` |
| Cart | `CartLine`, `CouponForm`, `CartSummary`, `CartActions` (the cart page's script finds them by their `data-*` attributes; each carries its own styles) |

They're drawn on the server. What changes in the browser comes from small framework-free custom elements in `src/lib/bd-shop/shop-elements.ts`, the same ones every BD starter ships, imported by a page's `<script>`, so no UI framework is needed: `<bd-product-form>` keeps the price, options, stock, quantity and add to cart in step with what's chosen, `<bd-gallery>` follows the chosen option's photos, and `<bd-share>`, `<bd-addon>`, `<bd-save-buttons>`, `<bd-recently-viewed>` and `<bd-compare-bar>` do one job each. They find the parts by their `data-bd-*` attributes, so keep those when you change a part's markup. The wishlist and compare table (`<bd-wishlist>`, `<bd-compare>`) draw themselves, since the wishlist, compare picks and recently viewed live in the shopper's browser (`localStorage`). Styles: `src/styles/bd-shop.css`.

Cart mutations live in Astro API endpoints under `src/pages/api/bd/cart/*` and `checkout/start`. The shopper is identified by a **visitor token** — an httpOnly `bd_cart_visitor` cookie minted on the first mutation (`src/lib/bd-store.ts`):

| Endpoint | SDK call |
| --- | --- |
| `GET  /api/bd/cart/get` | `cart.forVisitor(t).get()` (read-only, no mint) |
| `POST /api/bd/cart/add` | `cart.forVisitor(t).addItem({ productId, variantId, quantity, options })` (mints cookie; answers `{ ok, itemCount, cart }`) |
| `POST /api/bd/cart/update` | `cart.forVisitor(t).updateItem(id, { quantity })` |
| `POST /api/bd/cart/remove` | `cart.forVisitor(t).removeItem(id)` |
| `POST /api/bd/cart/coupon` | `applyCoupon({ code })` / `removeCoupon()` |
| `POST /api/bd/cart/clear` | `cart.forVisitor(t).clear()` |
| `POST /api/bd/checkout/start` | `checkout.forVisitor(t).start({ successUrl, cancelUrl })` → Stripe redirect |
<!-- [/bd:store] -->

<!-- [bd:subscriptions] -->
### Plans (`/store/subscriptions`)

`src/pages/store/subscriptions.astro` shows every plan you've published in Business Dash (Store, then Plans) with all its prices: a monthly / yearly switch (a link, `?billing=year`), one-time prices, and a comparison table. Until you publish one it shows sample plans, which can't be bought. The parts are in `src/components/plans/`, styled by `src/styles/bd-plans.css`. Choosing one posts to `/api/bd/subscriptions/checkout`, which signs the customer in first and then starts `subscriptions.withSession(token).startCheckout(planId, { priceId })`.

### Members-only pages (`/members`)

`src/pages/members.astro` is an example of a page only customers with a plan can open. The check is one line on the server, and nothing below it is sent to anyone else:

```ts
const access = await checkPaywall(Astro.cookies, "pro", "/members"); // null instead of "pro" = any plan
if (!access.allowed) return Astro.redirect(access.href);
```

For part of a page, show it only when `access.allowed`, and otherwise the SDK's notice, which links to the plans:

```astro
{access.allowed ? <Report /> : <Fragment set:html={paywallNoticeHtml(access)} />}
```

`paywallNoticeHtml` comes from `@businessdash/sdk/paywall`. A yes is kept for five minutes and a no is asked again every time, so somebody who has just paid gets in without signing out.
<!-- [/bd:subscriptions] -->

<!-- [bd:blog] -->
### Blog (`/blog`)

- `src/pages/blog/index.astro` — posts newest first (pinned ones lead), category and tag filters and "Older posts" paging, all links in the URL (`?category`, `?tag`, `?cursor`).
- `src/pages/blog/[slug].astro` — one post. Its HTML is rebuilt from an allowlist on the server (`safePostHtml` in `src/lib/bd-shop/blog.ts`) and only that reaches the page. Members-only posts ask the reader to sign in.
- Likes and comments are for signed-in customers: `<bd-post-like>` and `<bd-post-comments>` (`src/lib/bd-shop/blog-elements.ts`) post to `/api/bd/blog/[slug]/like` and `/comment`, which call the SDK with the customer's session (`src/lib/bd-blog.ts`). Signed out, they lead to sign-in and back.
- The pages are laid out from parts in `src/components/blog/`, one file each: `BlogFilters` and `PostCard` for the list; `PostMeta`, `PostForm` (a form in the post), `PostBody` (or `MembersOnly` for a members-only post when signed out), `PostCta`, `PostTags`, `LikeButton` and `Comments` for a post.
<!-- [/bd:blog] -->

### Auth + customer portal

- **Auth handler** — `src/pages/api/bd-auth/[...slug].ts` mounts `createAuthHandler` as a catch-all. Astro hands an `APIRoute` a web `Request` and expects a web `Response`, which is exactly the handler's `GET`/`POST` shape, so the request passes straight through. It serves `sign-in`, `sign-up`, `callback`, `sign-out`, `password-reset`, `me` and sets the `bd_session` httpOnly cookie.
- **Header links** — `src/components/Header.astro` reads the session server-side and renders plain `<a href="/api/bd-auth/sign-in">` / `sign-up` / `sign-out` links. The cart and its count are in the store bar (`StoreNav.astro`).
- **My account** — `src/pages/my-account.astro` reads the `bd_session` cookie via `getTenantSession` (`src/lib/bd-portal.ts`), shows the user + their work bundle (`customerPortal(org).withSession(token).getWork()` → jobs / quotes / invoices), and a review-submit form that posts to `/api/bd/portal/submit-review` (which calls the portal's `submitReview`).

### Reviews (`/reviews`)

`src/pages/reviews.astro` shows the business's reviews from Google, Yelp and the ones added in the dashboard:

- the average and a bar per star, from the marketing bundle's `reviews` (`rating`, `counts`);
- a platform filter (`?source=google`), and "Show more reviews", which is a link (`?shown=20`);
- each review with the reviewer's photo or initial, the stars, the date, the text, any photos, the platform, Verified, and a "Read on Google/Yelp" link;
- "Write a review" for a signed-in customer: `<bd-review-writer>` (`src/lib/bd-shop/reviews-elements.ts`) posts JSON to `/api/bd/reviews/write`, which checks it again and sends it with `submitReview`. It shows once the business approves it. Signed out, it's a link to sign in.

The page is laid out from parts in `src/components/reviews/`: `RatingSummary` (the average, a bar per star and the writer), `ReviewFilter` (the platform links) and `ReviewCard` (one review). The page's data comes from `loadReviewsPage` (`src/lib/bd-shop/reviews-page.ts`, which reads `reviews.list({ limit, offset, source })`); `src/lib/bd-shop/reviews.ts` holds the rules every BD starter shares, and `src/styles/bd-reviews.css` the styles. The home page's `Reviews` section shows the average and the first few, with a link here.

### News banner + updates feed

- **Banner** — `src/components/Banner.astro` renders `bundle.banner` as a dismissible strip (rendered in the layout). Untyped passthrough mirrored locally in `src/lib/bd-bundle.ts`.
- **Updates** — `src/pages/updates.astro` lists `bundle.updates` (Google-Business-style posts).

### SEO

- **JSON-LD** — `src/lib/bd-seo.ts` builds `localBusiness` + `website` nodes (from `@businessdash/sdk/seo`) off the bundle's company profile and injects them into `<head>` server-side via the layout.
- **`src/pages/sitemap.xml.ts`** and **`src/pages/robots.txt.ts`** proxy the BD endpoints (`parallelPages.sitemapUrl()` / `.robotsUrl()` resolved against the API base URL), forwarding the bearer key and falling back to a valid empty/permissive document when unconfigured.

### Programmatic service-area pages

- `src/pages/services/index.astro` — enumerates every `(service × area)` variant via `parallelPages.listVariants("service-area")` and links to each URL.
- `src/pages/services/[service]/[area].astro` — SSR-renders one variant via `parallelPages.render("service-area", { service, area })` (`getStaticPaths` is unidiomatic under `output: "server"`), rendering `meta.title` / `description` / `canonical` / `ogImage` + the resolved body.

### Suspension handling

`src/lib/bd-suspension.ts` catches `BdPaymentLapsedError` / `BdServiceSuspendedError` around store / parallel-page reads and returns a minimal **503 "site unavailable"** document instead of a broken page.

## Webhook revalidation (built in)

`src/pages/api/bd/revalidate.ts` mounts the `@businessdash/sdk/adapters/revalidate` handler. Register this URL in BD at `/dashboard/settings/integrations`, paste the revealed `whsec_…` into `BD_REVALIDATION_SECRET`, and the route verifies HMAC + replay window and invokes the callback on every BD publish. Astro SSR re-fetches on every render so the callback is a logger today; wire your cache invalidation there when you add response-level caching.

## Environment

| Var | Required for | Notes |
| --- | --- | --- |
| `BD_API_KEY` | everything | Server-side bearer key; never exposed to the browser |
| `BD_SITE_ID` | everything | The site UUID this app represents |
| `BD_PACKAGE_API_BASE_URL` | everything | e.g. `https://businessdash.us` (normalized to `…/api/package/v1`) |
| `BD_REVALIDATION_SECRET` | revalidate webhook | `whsec_…` from Settings → Integrations |
| `BD_AUTH_CALLBACK_URL` | auth + portal | Public `…/api/bd-auth/callback`, with its host proven once in Business Dash → Developer & API keys → Sign-in |
| `PUBLIC_BD_SITE_ID` / `PUBLIC_BD_PACKAGE_API_BASE_URL` / `PUBLIC_BD_PUBLIC_KEY` | client analytics | Optional; boots `initBdAnalytics` in the browser |

## Project layout

```
.
├── astro.config.mjs                  # output: "server", Node adapter
├── bd.config.ts                    # schema + brand tokens + service-area parallel page
├── src/
│   ├── lib/
│   │   ├── bd.ts                    # server createBdClient + getBdEnv()
│   │   ├── bd-bundle.ts             # bundle fetch + banner / updates / reviews extraction
<!-- [bd:store,subscriptions] -->
│   │   ├── bd-store.ts              # storefront / cart / checkout / subscriptions helpers
<!-- [/bd:store,subscriptions] -->
│   │   ├── bd-shop/                 # the shop, blog and review custom elements and helpers
│   │   ├── bd-blog.ts               # blog posts, likes and comments (server) <!-- [bd-line:blog] -->
│   │   ├── bd-portal.ts             # session + customer-portal (getWork / submitReview)
│   │   ├── bd-seo.ts                # localBusiness + website JSON-LD
│   │   └── bd-suspension.ts         # payment-lapsed / service-suspended handling
│   ├── layouts/Layout.astro           # shared shell: banner + JSON-LD + header + footer
│   ├── styles/global.css              # BD tokens + section styles
│   ├── components/
│   │   ├── Header.astro               # nav + auth links (server session)
│   │   ├── StoreNav.astro             # the store bar: products, plans, wishlist, compare, cart <!-- [bd-line:store,subscriptions] -->
<!-- [bd:store] -->
│   │   ├── shop/                      # the shop's parts: product page, store, cart, stars
<!-- [/bd:store] -->
<!-- [bd:blog] -->
│   │   ├── blog/                      # the blog's parts: post card, meta, body, likes, comments
<!-- [/bd:blog] -->
│   │   ├── plans/                     # the plans page's parts: card, price, comparison <!-- [bd-line:subscriptions] -->
│   │   ├── reviews/                   # the reviews page's parts: summary, filter, card
│   │   ├── Banner.astro               # bundle.banner dismissible strip
│   │   ├── Hero / About / Services / Gallery / Blog / Booking / ContactForm / Reviews
│   │   └── Footer.astro
│   └── pages/
│       ├── index.astro                # home (marketing sections)
│       ├── reviews.astro              # reviews: rating + bars, platform filter, show more, write one
│       ├── updates.astro              # updates feed (bundle.updates)
│       ├── my-account.astro           # customer portal
│       ├── members.astro              # example page for customers with a plan <!-- [bd-line:subscriptions] -->
│       ├── sitemap.xml.ts             # proxy → BD sitemap
│       ├── robots.txt.ts              # proxy → BD robots
<!-- [bd:store,subscriptions] -->
│       ├── store/
<!-- [bd:store] -->
│       │   ├── index.astro            # product list
│       │   ├── [id].astro             # product page (<ProductDetail>)
│       │   ├── wishlist.astro         # saved products
│       │   ├── compare.astro          # products side by side
│       │   ├── cart.astro             # cart (update/remove/coupon/clear/checkout)
<!-- [/bd:store] -->
<!-- [bd:subscriptions] -->
│       │   └── subscriptions.astro    # plans (every price, monthly / yearly)
<!-- [/bd:subscriptions] -->
<!-- [/bd:store,subscriptions] -->
<!-- [bd:blog] -->
│       ├── blog/                      # index.astro (posts) + [slug].astro (one post)
<!-- [/bd:blog] -->
│       ├── services/
│       │   ├── index.astro            # service-area variant index
│       │   └── [service]/[area].astro # programmatic service-area page
│       └── api/
│           ├── bd-auth/[...slug].ts # createAuthHandler catch-all
│           └── bd/
│               ├── revalidate.ts      # webhook receiver
│               ├── reviews/write.ts   # POST — write a review as the signed-in customer
│               ├── scheduling/        # slots.ts (GET) + bookings.ts (POST) <!-- [bd-line:booking] -->
│               ├── blog/[slug]/       # like.ts + comment.ts (POST, signed in) <!-- [bd-line:blog] -->
│               ├── forms/[slug].ts    # POST — submit a form
│               ├── portal/submit-review.ts  # POST — customer review via portal
<!-- [bd:store] -->
│               ├── cart/              # get / add / update / remove / coupon / clear
│               └── checkout/start.ts  # POST — start Stripe checkout
<!-- [/bd:store] -->
├── .env.example
└── package.json
```

## Adding a new SDK surface

1. **Server-only section** — a `.astro` component that imports `bd` from `../lib/bd` and calls a method in the frontmatter, with a local fallback.
2. **Interactive section** — an Astro endpoint under `src/pages/api/bd/<route>.ts` that wraps the SDK call, plus a component `<script>` island that `fetch()`es it. (Mutations that need a stable visitor identity should mint the `bd_cart_visitor` cookie via `ensureVisitorToken(cookies)`.)

## Swapping the adapter

The starter ships with `@astrojs/node` for portability. To deploy elsewhere, swap the adapter in `astro.config.mjs`:

```ts
// Vercel
import vercel from "@astrojs/vercel";
export default defineConfig({ output: "server", adapter: vercel() });

// Cloudflare
import cloudflare from "@astrojs/cloudflare";
export default defineConfig({ output: "server", adapter: cloudflare() });
```

The component layer doesn't change — only the runtime where the SDK calls happen.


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

`src/pages/give.astro` (the starter already builds with `output: 'server'`):

```astro
---
const bd = createBdApiClient({
  apiKey: import.meta.env.BD_API_KEY,
  baseUrl: import.meta.env.PUBLIC_BD_PACKAGE_API_BASE_URL,
})
if (Astro.request.method === 'POST') {
  const form = await Astro.request.formData()
  const { url } = await bd.donations.startCheckout({
    amountCents: Number(form.get('amount')),
    frequency: form.get('monthly') ? 'monthly' : 'one_time',
    donor: { name: String(form.get('name')), email: String(form.get('email')) },
    successUrl: `${Astro.url.origin}/give/thanks`,
    cancelUrl: `${Astro.url.origin}/give`,
  })
  return Astro.redirect(url, 303)
}
const page = await bd.donations.get()
---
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
| `PUBLIC_BD_SITE_ID` | Which site this is. |
| `PUBLIC_BD_PACKAGE_API_BASE_URL` | BusinessDash's address. `https://businessdash.us` if you leave it out. |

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
