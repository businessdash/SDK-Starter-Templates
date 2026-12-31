# BD SDK — Nuxt 4 starter

Same generic business site as the other starters, built on **Nuxt 4** (Vue 3 + Nitro). The shape is closest to the Astro + SvelteKit starters: every render runs on Nitro, the SDK lives in `server/utils/`, and the home page is `useFetch`-loaded against a Nitro endpoint that aggregates all the data.

## What's new (SDK 0.9.53)

Three additions, all following the same Nitro conventions as the rest of the starter:

- **AEO / `llms.txt`** — `server/routes/llms.txt.ts` serves the org-curated llms.txt (Dashboard → Marketing → AI Distribution) from this domain's root via `llmsTxtHandler` from `@businessdash/sdk/distribution` — the only place AI crawlers look for it. The companion **product feed** needs no route at all: build its URL with `productFeedUrl({ siteId, baseUrl })` and submit it straight to merchant/feed programs (it's an OpenAI merchant-feed-shaped artifact, submittable as-is).
- **MCP connector proxy** — `server/api/mcp.{post,get}.ts` + `server/routes/.well-known/mcp.json.ts` mount `mcpHandler` / `mcpManifestHandler` from `@businessdash/sdk/mcp`, so the URL an org hands to Claude / ChatGPT / Gemini is *this site's* `/api/mcp`. The proxy is thin by design — the platform still enforces the org's MCP opt-in and per-tool write gates.
- **Todos — relational custom-collections demo** — `bd.data-model.config.ts` declares two collections with the `collection()` + `bd` builders: `todos` (title / done / notes) and `todoImages`, whose `todo` field is a **relation** back to `todos`. `npm run sync-data-model` pushes the model (promote it in the dashboard, then set the generated "Todo Form" Live). `/todos` (`app/pages/todos.vue`) lists todos with their images via `dataModel.listRecords({ object })` — relations come back as links, joined in `server/api/bd/todos.get.ts` — and creates todos by submitting the generated form through the existing `/api/bd/forms/[slug]` proxy. Reads need the `metadata:read_records` scope on your key.

```sh
npm run sync-data-model    # push the todos data model (+ generated form) to BD's draft slot
npm run print-data-model   # print the resolved data model as JSON
```

## Why Nuxt's shape is clean

Nuxt 4 has clear conventions for the SDK boundary:

- **`server/utils/bd.ts`** — Nuxt auto-imports this into every Nitro route. It only bundles to the server output. The bearer key never enters the client chunk.
- **`server/api/bd/*.ts`** — file-based Nitro endpoints. One file per HTTP method (`home.get.ts`, `bookings.post.ts`). No router setup.
- **`useFetch`** in the page runs server-side during SSR and reuses the result on the client — no second round-trip. The home payload is one request that fans out five SDK calls server-side.
- **`runtimeConfig`** keeps env values under a non-public namespace by default — they're read at request time, never inlined into the bundle.

```
browser → page request → useFetch('/api/bd/home') → bd.gallery.list(...) → BD
        ↘ client event → $fetch('/api/bd/scheduling/slots') → bd.scheduling.getAvailableSlots(...) → BD
                                                              ↑
                                                              └ SDK only in server/utils + server/api
```

## Setup

```sh
npm install     # or pnpm / bun
cp .env.example .env
# Fill NUXT_BD_API_KEY, NUXT_BD_SITE_ID, NUXT_BD_PACKAGE_API_BASE_URL

npm run dev
```

### Env vars (Nuxt `runtimeConfig`)

Nuxt maps `NUXT_*` process env onto non-public `runtimeConfig` keys, so none of these reach the client bundle.

| Env var | `runtimeConfig` key | Used by |
| --- | --- | --- |
| `NUXT_BD_API_KEY` | `bdApiKey` | Every SDK call (server-only). |
| `NUXT_BD_SITE_ID` | `bdSiteId` | Site binding. |
| `NUXT_BD_PACKAGE_API_BASE_URL` | `bdPackageApiBaseUrl` | BD host (default `https://businessdash.us`). |
| `NUXT_BD_REVALIDATION_SECRET` | `bdRevalidationSecret` | Revalidation webhook HMAC. |
| `NUXT_BD_AUTH_CALLBACK_URL` | `bdAuthCallbackUrl` | Auth handler `/callback` (sign-in/up + customer portal). Prove its host once in Business Dash → Developer & API keys → Sign-in: `https://your-site.com/api/bd-auth/callback`. |

Every surface no-ops gracefully when these are unset — pages still render with placeholder/empty states.

### CLI scripts (schema sync)

```sh
npm run sync-schema    # publish bd.config.ts schema to BD's draft slot
npm run sync-content   # (optional) push local JSON content tree to BD
npm run print-schema   # print the resolved schema as JSON
```

Open http://localhost:3000.

For production:

```sh
npm run build
node .output/server/index.mjs
```

The output is a Node server by default; Nitro presets cover Vercel / Cloudflare / Netlify / Deno / Bun / static — set the preset via `NITRO_PRESET=vercel npm run build` or `nuxt.config.ts`.

<!-- [bd:tailwind] -->
## Tailwind CSS

Tailwind is set up for your own markup: `app/assets/css/tailwind.css` is in `nuxt.config.ts`'s `css` list, and `@tailwindcss/vite` builds it. Use its classes anywhere in `app/`. The starter's pages, shop, blog and reviews style themselves with `bd-tokens.css` and the other files in `app/assets/css/`, so they look the same with Tailwind or without it. Preflight, Tailwind's reset, is off for that reason; `tailwind.css` says how to turn it on.

<!-- [/bd:tailwind] -->
## What's in each section

### Home (baseline)

| Section | Where it lives | SDK call |
| --- | --- | --- |
| **Hero / About / Services** | `useFetch('/api/bd/home')` reads marketing bundle, passes to component props | `bd.marketing.getPageBundle(...)` |
| **Gallery** | Same endpoint with const-generic field selection | `bd.gallery.list({ limit: 12, fields: [...] as const })` |
| **Blog** | Same endpoint | `bd.blog.listPosts({ limit: 6 })` | <!-- [bd-line:blog] -->
| **Booking** | Event-type list server-rendered; slots + confirm via `/api/bd/scheduling/{slots,bookings}` | `bd.scheduling.listEventTypes()`, `getAvailableSlots(...)`, `confirmBooking(...)` | <!-- [bd-line:booking] -->
| **Contact form** | Form schema server-rendered; submit via `/api/bd/forms/[slug]` | `bd.forms.schema(slug)`, `bd.forms.submit(...)` |
| **News banner** | `bundle.banner` surfaced by the home aggregator → `components/bd/NewsBanner.vue` (dismissible bar) | `bd.marketing.getPageBundle(...)` (untyped `banner` passthrough) |
| **JSON-LD** | `useFetch('/api/bd/jsonld')` → injected into `<head>` via `useHead({ script })` | `localBusiness()` + `website()` from `@businessdash/sdk/seo`, one script per node |

<!-- [bd:store] -->
### Storefront / commerce

Visitor-token cart pattern: a UUID stored in an httpOnly cookie named `bd_cart_visitor` (`server/utils/bd-cart.ts`) keys the cart. Reads never mint the cookie; the first mutation does.

| Surface | Page | Endpoint(s) | SDK call |
| --- | --- | --- | --- |
| **Product list**: search, category, price, rating, sort | `app/pages/store/index.vue` | `GET /api/bd/store/products-meta` | `bd.storefront.listProductsWithMeta(...)`, `listCategories()` |
| **Product detail**: photos per option, option buttons, specs, add-ons, reviews, related, recently viewed | `app/pages/store/[id].vue` | `GET /api/bd/store/product/[id]?reviews=` | `bd.storefront.getProduct(id)`, `getProductReviews`, `getProductAddons`, `getRelatedProducts` |
| **Wishlist** | `app/pages/store/wishlist.vue` | none: kept in the browser | |
| **Compare** (up to four) | `app/pages/store/compare.vue` | `GET /api/bd/store/compare?ids=` | `bd.storefront.getProduct(id)` per product |
| **Cart** | `app/pages/cart.vue` (via `composables/useCart.ts`) | `GET /api/bd/cart`, `POST /api/bd/cart/{add,update,remove,coupon,clear}` | `bd.cart.forVisitor(token).{get,addItem,updateItem,removeItem,applyCoupon,removeCoupon,clear}` |
| **Checkout** | Cart page "Checkout" button | `POST /api/bd/checkout/start` → redirect to Stripe | `bd.checkout.forVisitor(token).start({ successUrl, cancelUrl })` |

The shop's logic is framework-free, in `shared/bd/shop.ts` (Nuxt's `#shared`, usable from the app and the server): shaping a product for its page (photos per option, option groups, "from" prices, specs) and the wishlist, compare and recently viewed lists, which live in the browser's localStorage. The chosen options travel with the cart line (`options: { Size: "42" }`), and the cart prices them. Styles are in `app/assets/css/bd-shop.css`.

#### The shop's parts

`<ProductDetail>` is the whole product page, and the store and cart pages are laid out from the same kind of parts. Each part is its own file in `app/components/bd/shop/`, so you can move, restyle or drop one, or build your own pages from them:

| Page | Parts |
| --- | --- |
| Store | `StoreSearch`, `CategoryFilter`, `PriceFilter`, `RatingFilter`, `ClearFilters`, `SortSelect`, `ProductGrid`, `ProductCard`, `StarRating`, `SaveButtons`, `CompareBar` |
| Product (`ProductDetail`) | `ProductBreadcrumbs`, `ProductGallery`, `ProductTitle`, `ProductPrice`, `VariantPicker`, `OptionPicker`, `StockNote`, `QuantityStepper`, `AddToCartButton`, `CartNotice`, `SaveButtons`, `ShareButton`, `ProductPolicies`, `ProductSpecs`, `ProductAddons`, `ProductReviews`, `ProductRail`, `RecentlyViewed`, `CompareBar` |
| Cart | `CartLine`, `CouponForm`, `CartSummary`, `CartActions` |

`ProductDetail` holds what's chosen (option, sizes, photo, quantity) and hands it to the parts as props; the gallery's photo and the quantity are `v-model`s. The parts tell the page what happened through events (`@pick`, `@add`, `@search`…), so the store page keeps its filters in the URL and the cart page calls `useCart`. `StarRating`, `SaveButtons`, `ProductRail` and `CompareBar` are in `app/components/bd/`.
<!-- [/bd:store] -->

<!-- [bd:blog] -->
### Blog

| Surface | Page | Endpoint(s) | SDK call |
| --- | --- | --- | --- |
| **Posts**, by category or tag | `app/pages/blog/index.vue` | `GET /api/bd/blog/posts` | `bd.blog.listPosts(...)`, `listCategories()`, `listTags()` |
| **Post**, likes, comments | `app/pages/blog/[slug].vue` | `GET /api/bd/blog/post/[slug]`, `POST …/like`, `POST …/comment` | `bd.blog.getPost(slug)`, `listComments(slug)`, `withSession(token).{likeStatus,toggleLike,postComment}` |

Liking and commenting need a signed-in customer (the `bd_session` cookie from `/my-account`). A post's HTML is rebuilt from an allowlist by `safePostHtml` in `shared/bd/blog.ts` on the server, and only that rebuilt HTML reaches the page, so a post can't carry a script. Styles are in `app/assets/css/bd-blog.css`.

#### The blog's parts

Both pages are laid out from parts in `app/components/bd/blog/`, one file each:

| Page | Parts |
| --- | --- |
| Blog | `BlogFilters` (categories and tags), `PostCard` |
| Post | `PostMeta`, `PostForm` (a form in the post), `PostBody` (or `MembersOnly` for a members-only post signed out), `PostCta`, `PostTags`, `LikeButton`, `Comments` (`CommentForm`, `CommentList`) |

`LikeButton` posts to its `like-url` and `CommentForm` to its `comment-url`; after a comment, `refresh` reloads the list.
<!-- [/bd:blog] -->

<!-- [bd:subscriptions] -->
### Plans

| Surface | Page | Endpoint(s) | SDK call |
| --- | --- | --- | --- |
| **Plans** | `app/pages/subscriptions.vue`: every plan with every way to pay, a Monthly / Yearly switch (`?billing=year`) and a compare table, laid out from `components/bd/plans/` | `GET /api/bd/store/subscriptions?billing=` | `planPage((await bd.subscriptions.listPlans()).items, { period })` |
| **Checkout** | The plan's button, for a signed-in customer | `POST /api/bd/store/subscriptions/:id/checkout` with `{ priceId }` | `subscriptions.withSession(token).startCheckout(planId, { priceId, … })` |
| **Members** | `app/pages/members.vue`, linked from the account page | `GET /api/members` | `client.paywall(null, token, { returnTo })` |

Until you publish a plan in Business Dash (Store, then Plans) the page shows sample plans that can't be bought.

**Keep something for paying customers.** On the server, one line decides, and the content goes out only when it says yes:

```ts
const access = await customerPaywall(event, "pro", "/reports"); // null for any plan
if (!access.allowed) return { access, content: null };
```

For part of a page, wrap it in `<BdPaywall :access="access">` from `@businessdash/sdk/vue`. For menus and buttons, `usePaywall("pro")` shares one answer across the browser; it only decides what to draw, so keep checking on the server.
<!-- [/bd:subscriptions] -->

### Auth + customer portal

| Surface | Page / route | SDK call |
| --- | --- | --- |
| **Auth handler** | `server/api/bd-auth/[...slug].ts` (catch-all) — bridges H3 ⇄ web `Request`/`Response` via `toWebRequest` + `sendWebResponse` | `createAuthHandler({ ... })` → `{ GET, POST }`. Sub-routes: `sign-in`, `sign-up`, `callback`, `sign-out`, `password-reset`, `me`. Mints the `bd_session` cookie. |
| **My account** | `app/pages/my-account.vue` | `GET /api/bd/portal/context` → `getTenantSession(...)` + `customerPortal(org).withSession(token).getWork()` |
| **Review submission** | `components/bd/ReviewForm.vue` | `POST /api/bd/portal/submit-review` → `customerPortal(org).withSession(token).submitReview(...)` |

Sign-in / sign-up / sign-out are plain links (`<a href="/api/bd-auth/sign-in">` …) — no client SDK needed.

### Reviews wall, updates, SEO, parallel pages

| Surface | Page / route | Endpoint | SDK call |
| --- | --- | --- | --- |
| **Business reviews** | `app/pages/reviews.vue`: the rating with a bar per star, a platform filter (`?source=`), each review with its photos, Verified and a link to it on Google or Yelp, "Show more" (`?shown=`); the page is laid out from `RatingSummary`, `ReviewFilter` and `ReviewCard` in `components/bd/reviews/`, one file each; `components/bd/ReviewWriter.vue` writes one, which waits for approval. The rules are `shared/bd/reviews.ts`, the same in every BD starter. | `GET /api/bd/reviews/page?source=&shown=`, `POST /api/bd/reviews/write`, `GET /api/bd/reviews?limit=&offset=&source=` (JSON paging for your own components) | the bundle's `reviews` (count per star), `bd.reviews.list({ limit, offset, source })`, `customerPortal(org).withSession(token).submitReview(...)` |
| **Updates feed** | `app/pages/updates.vue` | `GET /api/bd/home` (`updates`) | `bundle.updates` (untyped passthrough) |
| **Sitemap** | `server/routes/sitemap.xml.ts` (proxy) | `GET /sitemap.xml` | `bd.parallelPages.sitemapUrl()` |
| **robots.txt** | `server/routes/robots.txt.ts` (proxy) | `GET /robots.txt` | `bd.parallelPages.robotsUrl()` |
| **Service-area index** | `app/pages/services/index.vue` | `GET /api/bd/parallel/variants?key=service-area` | `bd.parallelPages.listVariants("service-area")` |
| **Service-area page** | `app/pages/services/[service]/[area].vue` | `GET /api/bd/parallel/render?key=service-area&service=&area=` | `bd.parallelPages.render("service-area", { service, area })` |

The static `public/robots.txt` was removed so the dynamic `server/routes/robots.txt.ts` proxy serves it (Nitro serves `public/` files ahead of server routes).

### Suspension handling

The store and parallel-page render endpoints catch `BdPaymentLapsedError` / `BdServiceSuspendedError` and degrade to a "temporarily unavailable" state (the parallel-page render returns a 503 when suspended). The plans page says it couldn't load the plans, and never falls back to the samples.

## Adding a new SDK surface

1. **Static section** — add a field to `HomeData` in `server/api/bd/home.get.ts` and a new component that takes the prop.
2. **Interactive surface** — add a new file under `server/api/bd/<route>.<method>.ts` (Nuxt auto-routes based on filename), then `$fetch('/api/bd/<route>', …)` from the Vue component.

## Webhook revalidation (built in)

`server/api/bd/revalidate.post.ts` mounts the SDK's framework-agnostic handler. Register the URL in BD at `/dashboard/settings/integrations`, paste the `whsec_…` into `NUXT_BD_REVALIDATION_SECRET`, and BD POSTs a signed `content.published` event on every publish.

Nuxt SSR re-fetches per request so the callback is a logger today — when you add response caching (Nitro route rules with `cache: true`, Vercel edge `Cache-Tag` purge, etc.), the `onTagsRevalidated` callback is where to wire it.

## Project layout (BD-relevant only)

```
.
├── bd.config.ts                              # Marketing schema + parallel-page def
├── nuxt.config.ts                              # CSS, runtimeConfig
├── server/
│   ├── utils/
│   │   ├── bd.ts                             # High-level SDK client (auto-imported)
│   │   ├── bd-env.ts                         # Raw baseUrl/apiKey/callback resolution
│   │   ├── bd-cart.ts                        # Visitor-token cookie + cart-mutation runner
│   │   └── bd-portal.ts                      # Session + customer-portal helpers
│   ├── routes/
│   │   ├── sitemap.xml.ts                      # Proxy → parallelPages.sitemapUrl()
│   │   └── robots.txt.ts                       # Proxy → parallelPages.robotsUrl()
│   └── api/
│       ├── bd-auth/
│       │   └── [...slug].ts                    # createAuthHandler catch-all (H3 ⇄ Fetch)
│       └── bd/
│           ├── home.get.ts                     # Aggregator (sections + banner + updates + company)
│           ├── jsonld.get.ts                   # JSON-LD (LocalBusiness + WebSite)
│           ├── reviews.get.ts                  # Reviews, a page at a time (JSON)
│           ├── reviews/page.get.ts  write.post.ts  # The reviews page's data; writing one
│           ├── revalidate.post.ts              # Webhook receiver
<!-- [bd:store] -->
│           ├── cart/
│           │   ├── index.get.ts                # Read-only snapshot
│           │   ├── add.post.ts  update.post.ts  remove.post.ts
│           │   ├── coupon.post.ts  clear.post.ts
│           ├── checkout/start.post.ts          # Stripe-hosted checkout
<!-- [/bd:store] -->
<!-- [bd:store,subscriptions] -->
│           ├── store/
<!-- [/bd:store,subscriptions] -->
<!-- [bd:store] -->
│           │   ├── products.get.ts  products-meta.get.ts  compare.get.ts
│           │   └── product/[id].get.ts
<!-- [/bd:store] -->
<!-- [bd:subscriptions] -->
│           │   └── subscriptions.get.ts  subscriptions/[id]/checkout.post.ts
<!-- [/bd:subscriptions] -->
│           ├── blog/posts.get.ts  blog/post/[slug]{.get,/like.post,/comment.post}.ts <!-- [bd-line:blog] -->
│           ├── portal/
│           │   ├── context.get.ts              # Session + work bundle
│           │   └── submit-review.post.ts
│           ├── parallel/
│           │   ├── variants.get.ts  render.get.ts
│           │   ├── scheduling/{slots.get.ts,bookings.post.ts}
│           └── forms/[slug].post.ts
├── app/
│   ├── app.vue                                 # Root layout
│   ├── composables/useCart.ts                  # Client cart helper + formatMoney
│   ├── pages/
│   │   ├── index.vue                           # Home (useFetch + sections + banner + JSON-LD)
<!-- [bd:store] -->
│   │   ├── store/index.vue  store/[id].vue  store/wishlist.vue  store/compare.vue  cart.vue
<!-- [/bd:store] -->
<!-- [bd:subscriptions] -->
│   │   ├── subscriptions.vue  members.vue
<!-- [/bd:subscriptions] -->
│   │   ├── blog/index.vue  blog/[slug].vue <!-- [bd-line:blog] -->
│   │   ├── my-account.vue  reviews.vue  updates.vue
│   │   └── services/index.vue  services/[service]/[area].vue
│   ├── components/bd/
│   │   ├── BdHeader.vue  BdFooter.vue
│   │   ├── Hero.vue  About.vue  Services.vue  Gallery.vue  Blog.vue
│   │   ├── Booking.vue  ContactForm.vue
│   │   ├── StoreNav.vue  SaveButtons.vue  StarRating.vue  ProductRail.vue  CompareBar.vue <!-- [bd-line:store] -->
│   │   ├── shop/                               # The store, product and cart pages' parts <!-- [bd-line:store] -->
│   │   ├── blog/                               # The blog pages' parts <!-- [bd-line:blog] -->
│   │   ├── reviews/                            # The reviews page's parts
│   │   ├── NewsBanner.vue                      # Dismissible bundle.banner bar
│   │   ├── ReviewWriter.vue                    # Write a review (the reviews page)
│   │   └── ReviewForm.vue                      # Customer review form (my account)
│   └── assets/css/bd-tokens.css              # BD CSS variables (+ bd-shop.css, bd-blog.css, bd-reviews.css)
├── shared/bd/shop.ts  blog.ts  reviews.ts     # Shop, blog and reviews logic for app + server
├── .env.example
└── package.json
```

## Vue 3 idioms used

- `<script setup lang="ts">` + Composition API throughout
- `defineProps<{ … }>()` for typed component props
- `ref` / `reactive` for client state, `watch` for "re-run when X changes"
- `v-for`, `v-if`, `v-else`, `<template v-if=…>` for control flow
- `v-model` two-way binding on form inputs
- `$fetch` for client-side calls to the Nitro endpoints
- `useFetch` for SSR-aware data loading

The BD layer doesn't care which framework lives on top — Vue components just receive plain data from the endpoint and call `$fetch` for mutations.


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

Two server routes; the page fetches `/api/give` and posts its form to `/give`:

```ts
// server/api/give.get.ts
export default defineEventHandler(() => bdDonations().get())

// server/routes/give.post.ts
export default defineEventHandler(async (event) => {
  const form = await readFormData(event)
  const origin = getRequestURL(event).origin
  const { url } = await bdDonations().startCheckout({
    amountCents: Number(form.get('amount')),
    frequency: form.get('monthly') ? 'monthly' : 'one_time',
    donor: { name: String(form.get('name')), email: String(form.get('email')) },
    successUrl: `${origin}/give/thanks`,
    cancelUrl: `${origin}/give`,
  })
  return sendRedirect(event, url, 303)
})

// server/utils/donations.ts (auto-imported)
export const bdDonations = () =>
  createBdApiClient({
    apiKey: process.env.BD_API_KEY!,
    baseUrl: process.env.NUXT_PUBLIC_BD_PACKAGE_API_BASE_URL!,
  }).donations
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
| `NUXT_PUBLIC_BD_SITE_ID` | Which site this is. |
| `NUXT_PUBLIC_BD_PACKAGE_API_BASE_URL` | BusinessDash's address. `https://businessdash.us` if you leave it out. |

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
