# BD SDK — Qwik City starter

Same generic business site as the other framework starters, built on **Qwik City**. Qwik's contribution is *resumability* — the server renders the page, and the client picks up exactly where the server left off without rehydrating. For the SDK pattern, Qwik gives us the cleanest split between server and client without any explicit boundary code.

## Why Qwik's shape is interesting

Qwik has two built-in primitives that map directly onto the consumer-DX principle:

- **`routeLoader$`** — runs on the server during render. We use it in `src/routes/index.tsx` to fan the home page's SDK calls (`marketing.getPageBundle`, `gallery.list`, `scheduling.listEventTypes`, `blog.listPosts`, `forms.schema`) out in parallel. The page renders with the data already resolved.
- **`server$`** — defines a function whose body only ever runs on the server, callable from any client component. We use it inside `Booking.tsx` and `ContactForm.tsx` for slot-fetching, booking confirmation, and form submission. Qwik compiles the call sites into transparent fetches — no API endpoint files needed.

The `$` suffix on both is Qwik's marker that everything *inside* is server-only and serializable. The bearer key in `src/lib/bd.ts` is only imported from `$`-wrapped functions, so Qwik's optimizer drops it from the browser bundle.

```
browser → page load → routeLoader$()        → bd.gallery.list(...) → BD
        ↘ client click → server$()          → bd.scheduling.confirm(...) → BD
                                            ↑
                                            └ @businessdash/sdk lives only in server$ scope
```

## What's new (SDK 0.9.53)

Three additions, mirrored across every starter — all `RequestHandler`s or `routeLoader$`/`server$` bodies, so the split above doesn't change:

- **AEO / llms.txt** — `src/routes/llms.txt/index.ts` serves the answer-engine index the org curates at BD → Marketing → AI Distribution from this site's own root (`llmsTxtHandler` from `@businessdash/sdk/distribution`). The product feed needs no proxy — submit its BD URL (built by `productFeedUrl`) to merchant programs directly; `src/routes/ai/product-feed/index.ts` is a convenience redirect to it.
- **MCP connector proxy** — `src/routes/api/mcp/index.ts` (JSON-RPC) + `src/routes/.well-known/mcp.json/index.ts` (discovery manifest) give this self-hosted domain the same per-site MCP connector the platform serves natively, via `mcpHandler` + `mcpManifestHandler` from `@businessdash/sdk/mcp`. The URL an org hands to Claude / ChatGPT / Gemini is their own site; BD still enforces the org's MCP opt-in and per-tool write gates.
- **Relational custom collections (`/todos`)** — `bd.data-model.config.ts` declares two related collections (`todos`, and `todoImages` with a required RELATION to `todos`) with the 0.9.50+ `collection()` + `bd` builders. Push with `pnpm sync-data-model`, promote in the dashboard, set the generated "Todo Form" live, then open `/todos` — `routeLoader$` lists todos (images joined on, in `src/lib/bd-todos.ts`) via `dataModel.listRecords`, and creates go through the generated `todo-form` rendered by `<BdForm>` with a `server$` submit. Reads go through the data-model client, writes go through forms; there is no direct row-write API for consumers.

## Setup

```sh
bun install     # or npm / pnpm
cp .env.example .env.local
# Fill BD_API_KEY, BD_SITE_ID, BD_PACKAGE_API_BASE_URL

bun run dev
```

Open the URL Vite prints. The home page composes every section; on first paint the data is already there (no spinners) because `routeLoader$` resolved on the server.

For production:

```sh
bun run qwik add <adapter>    # node-server | vercel-edge | cloudflare-pages | …
bun run build
```

<!-- [bd:tailwind] -->
## Tailwind CSS

Tailwind is set up for your own markup: `src/tailwind.css` is imported in `src/root.tsx`, and `@tailwindcss/vite` builds it. Use its classes anywhere in `src/`. The starter's pages, shop, blog and reviews style themselves with `global.css` and the `bd-*.css` files, so they look the same with Tailwind or without it. Preflight, Tailwind's reset, is off for that reason; `src/tailwind.css` says how to turn it on.

<!-- [/bd:tailwind] -->
## What's in each section

| Section | Where it lives | SDK call |
| --- | --- | --- |
| **Hero / About / Services** | `routeLoader$` reads marketing bundle, passes to component props | `bd.marketing.getPageBundle(...)` |
| **Gallery** | `routeLoader$` with const-generic field selection | `bd.gallery.list({ limit: 12, fields: [...] as const })` |
| **Blog** | `routeLoader$` → `<Blog />` | `bd.blog.listPosts({ limit: 6 })` | <!-- [bd-line:blog] -->
| **Booking** | Event-type list from `routeLoader$`; slot fetch + confirm via `server$` RPCs declared inside `Booking.tsx` | `bd.scheduling.listEventTypes()`, `getAvailableSlots(...)`, `confirmBooking(...)` | <!-- [bd-line:booking] -->
| **Contact form** | Form schema from `routeLoader$`; submit via `server$` inside `ContactForm.tsx` | `bd.forms.schema(slug)`, `bd.forms.submit(...)` |

## Adding a new SDK surface

Two patterns, both clean:

1. **Static data (loaded once per page render)** — add fields to the `useBdData` `routeLoader$` return in `src/routes/index.tsx`, and pass them as props to a new component.
2. **Interactive RPC (client event triggers a fresh server call)** — declare `const myCall = server$(async function (args) { … })` at the top of the component file, then call `await myCall(args)` from inside any `$()`-wrapped handler.

No API endpoint files needed for the second case — Qwik generates the transport.

## Full SDK surface (parity with the reference consumer)

Beyond the home page, this starter demonstrates every BD SDK surface the
canonical consumer (DGP-2026) uses — each in a Qwik idiom. The SDK key stays
server-side: everything below runs inside `routeLoader$`, `server$`,
`routeAction$`, or a request handler, all of which Qwik strips from the client
bundle.

### Server-only helper libraries

| File | What it wraps |
| --- | --- |
| `src/lib/bd.ts` | The `createBdClient` factory (returns `null` when unconfigured). |
| `src/lib/bd-store.ts` | Storefront / cart / checkout / subscriptions. Owns the `bd_cart_visitor` httpOnly cookie (read with `getVisitorToken`, mint with `ensureVisitorToken`). |
| `src/lib/bd-portal.ts` | `getTenantSession` on the `bd_session` cookie + `customerPortal(org).withSession(token)` (work bundle, review submit). |
| `src/lib/bd-content.ts` | `bundle.banner` / `bundle.updates` extraction and `localBusiness` + `website` JSON-LD via `@businessdash/sdk/seo`. |

<!-- [bd:store] -->
### Storefront + commerce

| Surface | File | SDK call |
| --- | --- | --- |
| **Product list** (search, category, price, rating, sort; save and compare on each card) | `src/routes/store/index.tsx` | `storefront.listProductsWithMeta(...)`, `storefront.listCategories()` |
| **Product page** (option photos, options, add to cart, add-ons, reviews, related) | `src/routes/store/[id]/index.tsx` → `<ProductDetail>` | `storefront.getProduct(id)`, reviews, add-ons, related |
| **Add to cart** for the product page | `src/routes/api/bd/cart/add/index.ts` (`POST`, JSON) | `cart.forVisitor(token).addItem(...)` |
| **Wishlist** · **Compare** | `src/routes/store/wishlist/index.tsx` · `src/routes/store/compare/index.tsx` | `storefront.getProduct(id)` per compared product |
| **Cart** (update / remove / coupon / clear / checkout) | `src/routes/cart/index.tsx` | `cart.forVisitor(token).*`, `checkout.forVisitor(token).start(...)` via `server$` |
| **Order confirmation** | `src/routes/store/order/index.tsx` | `checkout.getStatus(sessionId)` |

The cart is keyed on a visitor token we own — an httpOnly `bd_cart_visitor`
cookie minted on the first mutation through Qwik's RequestEvent `cookie` API.
The cart page's mutations are `server$` RPCs that read/write the cookie via
`this.cookie` and return a fresh `CartSnapshot`. Cart amounts are dollars
(`formatDollars`); product prices are cents (`formatMoney`).

#### The shop's parts

Every page is laid out from parts in `src/components/bd/shop/`, one file
each, so you can move, restyle or drop one, or build your own pages from
them:

| Page | Parts |
| --- | --- |
| Store | `StoreFilters.tsx` (`StoreSearch`, `CategoryFilter`, `PriceFilter`, `RatingFilter`, `ClearFilters`, `SortSelect`, and `useStoreFilters` / `useSetFilter` for your own), `ProductGrid`, `ProductCard`, `SaveButtons`, `CompareBar` |
| Product (`ProductDetail`) | `ProductBreadcrumbs`, `ProductGallery`, `ProductTitle`, `ProductPrice`, `VariantPicker`, `OptionPicker`, `StockNote`, `QuantityStepper`, `AddToCartButton`, `CartNotice`, `SaveButtons`, `ShareButton`, `ProductPolicies`, `ProductSpecs`, `ProductAddons`, `ProductReviews`, `ProductRail`, `RecentlyViewed`, `CompareBar` |
| Cart | `CartLine`, `CouponForm`, `CartSummary`, `CheckoutButton` |

The product page's parts are plain functions drawn on the server; the
filters and the cart's parts are `component$`s, since they handle clicks.
What changes in the browser on the product page comes from small custom
elements in `src/lib/shop/shop-elements.ts`, the same ones every BD starter
ships: `<bd-product-form>` keeps the price, options, stock, quantity and add
to cart in step with what's chosen, `<bd-gallery>` follows the chosen
option's photos, and `<bd-share>`, `<bd-addon>`, `<bd-save-buttons>`,
`<bd-recently-viewed>` and `<bd-compare-bar>` do one job each. They find the
parts by their `data-bd-*` attributes, so keep those when you change a
part's markup. The elements that draw what's inside them (save buttons,
recently viewed, compare bar, and the wishlist and compare table) carry
`dangerouslySetInnerHTML=""` or are written as HTML (`elementHtml` in
`src/lib/bd-elements.ts`), so Qwik leaves what they draw alone.
`<StoreNav />` loads the elements in the browser. Styles: `src/bd-shop.css`.
<!-- [/bd:store] -->

<!-- [bd:subscriptions] -->
### Plans

`src/routes/subscriptions/index.tsx` shows every plan with every way to pay, a
Monthly / Yearly switch (`?billing=year`) and a compare table, from
`planPage((await bd.subscriptions.listPlans()).items, { period })`. Until you publish a
plan in Business Dash (Store, then Plans) it shows sample plans that can't be bought.
Choosing a plan calls `subscriptions.withSession(token).startCheckout(id, { priceId, ... })`
in a `server$` RPC and sends the customer to Stripe, which returns them to
`src/routes/store/order/index.tsx` (`checkout.getStatus(sessionId)`).

`src/routes/members/index.tsx` is a page for customers with a plan, linked from the
account page.

**Keep something for paying customers.** In a `routeLoader$`, one line decides, and the
content is only returned when it says yes:

```ts
const access = await customerPaywall(cookie, "pro", "/reports"); // null for any plan
if (!access.allowed) throw redirect(302, access.href);
```

For part of a page, wrap it in `<BdPaywall access={data.value.access}>` from
`@businessdash/sdk/qwik`. For menus and buttons, `usePaywall("pro")` shares one answer
across the browser; it only decides what to draw, so keep checking on the server.
<!-- [/bd:subscriptions] -->

<!-- [bd:blog] -->
### Blog

| Surface | File | SDK call |
| --- | --- | --- |
| **Post list** (pinned first, category and tag filters, older posts) | `src/routes/blog/index.tsx` | `blog.listPosts(...)`, `blog.listCategories()`, `blog.listTags()` |
| **Post** (body, cover, call to action, tags) | `src/routes/blog/[slug]/index.tsx` | `blog.getPost(slug)`, `blog.likeStatus(slug)`, `blog.listComments(slug)` |
| **Like** · **Comment** (signed-in customers) | `src/routes/api/bd/blog/post/[slug]/like/index.ts` · `…/comment/index.ts` | `blog.withSession(token).toggleLike(slug)` · `.postComment(slug, …)` |

The loader rebuilds the post's HTML from an allowlist (`safePostHtml` in
`src/lib/shop/blog.ts`), so the raw HTML never reaches the page. The like
button and comments are `<bd-post-like>` and `<bd-post-comments>`
(`src/lib/shop/blog-elements.ts`); signed out, they lead to sign-in and back
to the post. Styles: `src/bd-blog.css`.

The pages are laid out from parts in `src/components/bd/blog/`, one file
each: `BlogFilters` and `PostCard` for the list; `PostMeta`, `PostForm` (a form in the post), `PostBody` (or
`MembersOnly` for a members-only post when signed out), `PostCta`,
`PostTags`, `LikeButton` and `Comments` for a post.
<!-- [/bd:blog] -->

### Auth + customer portal

| Surface | File | SDK call |
| --- | --- | --- |
| **Auth handler** (catch-all) | `src/routes/api/bd-auth/[...slug]/index.ts` | `createAuthHandler({...})` — bridged through `onGet`/`onPost`, mirroring the revalidate endpoint |
| **My account** (session + work bundle + review form) | `src/routes/my-account/index.tsx` | `getTenantSession({ cookieValue })`, `customerPortal(org).withSession(token).getWork()` / `.submitReview(...)` |

Auth uses plain links — `/api/bd-auth/sign-in`, `/api/bd-auth/sign-up`,
`/api/bd-auth/sign-out` — no React `SignIn`/`useUser` needed. The header's
sign-in vs. account state is resolved server-side per route from the validated
`bd_session` cookie. Review submission is a `routeAction$` validated with
`zod$`.

### Reviews, banner, updates

| Surface | File | SDK call |
| --- | --- | --- |
| **Reviews**: the average and a bar per star, a platform filter (`?source=`), each review with its photos, Verified and a "Read on Google/Yelp" link, "Show more" (`?shown=`), and "Write a review" for signed-in customers | `src/routes/reviews/index.tsx` (data from `loadReviewsPage`, `src/lib/shop/reviews-page.ts`); `<bd-review-writer>` (`src/lib/shop/reviews-elements.ts`) posts to `src/routes/api/bd/reviews/write/` | `bundle.reviews` (`rating`, `counts`), `reviews.list({ limit, offset, source })`, `customerPortal(org).withSession(token).submitReview(...)` |
| **News banner** (dismissible) | `src/components/bd/Banner.tsx` (fed by the home loader) | `bundle.banner` |
| **Updates feed** | `src/routes/updates/index.tsx` | `bundle.updates` |

The reviews page is laid out from parts in `src/components/bd/reviews/`:
`RatingSummary` (the average, a bar per star and the writer), `ReviewFilter`
(the platform links) and `ReviewCard` (one review).

### SEO

| Surface | File | SDK call |
| --- | --- | --- |
| **JSON-LD** (`localBusiness` + `website`) | built in `src/lib/bd-content.ts`, injected via the home page `head.scripts` | `@businessdash/sdk/seo` |
| **sitemap.xml** (proxy) | `src/routes/sitemap.xml/index.ts` | `parallelPages.sitemapUrl()` |
| **robots.txt** (proxy) | `src/routes/robots.txt/index.ts` | `parallelPages.robotsUrl()` |

### Parallel pages (programmatic SEO)

| Surface | File | SDK call |
| --- | --- | --- |
| **Variant index** | `src/routes/services/index.tsx` | `parallelPages.listVariants("service-area")` |
| **Per-variant render** | `src/routes/services/[service]/[area]/index.tsx` | `parallelPages.render("service-area", { service, area })` |

Token resolution (`{service.type}`, `{area.name}`, …) happens server-side inside
BD, so crawlers see fully-resolved HTML. `meta.title` / `meta.description` /
`meta.canonical` feed the page `head`.

### Suspension handling + graceful degradation

Store and parallel-page loaders catch
`BdPaymentLapsedError` / `BdServiceSuspendedError` and render a minimal
"temporarily unavailable" state (the parallel-page route also sets HTTP 503).
Every new surface no-ops gracefully when the BD env vars are unset — the page
renders an "isn't connected yet" hint instead of crashing.

## CLI scripts

```sh
bun run sync-schema    # publish bd.config.ts schema to BD's draft slot
bun run sync-content   # (optional) push local JSON content up
bun run print-schema   # print the resolved schema for debugging
```

## Webhook revalidation (built in)

`src/routes/api/bd/revalidate/index.ts` mounts the SDK's framework-agnostic handler via `onPost`. Register the URL in BD at `/dashboard/settings/integrations`, paste the `whsec_…` into `BD_REVALIDATION_SECRET`, and BD will POST a signed `content.published` event on every publish.

Qwik re-runs `routeLoader$` per request so the callback is a logger today — when you add response-level caching (Vercel `Cache-Tag` purge, Cloudflare KV, etc.), the `onTagsRevalidated` callback in `revalidate/index.ts` is where to wire it.

## Project layout (BD-relevant only)

```
bd.config.ts                                 # marketing schema + parallel-page def
src/
├── lib/
│   ├── bd.ts                                # SDK client (server-only)
<!-- [bd:store,subscriptions] -->
│   ├── bd-store.ts                          # storefront / cart / checkout / subs + visitor cookie
<!-- [/bd:store,subscriptions] -->
│   ├── bd-portal.ts                         # session + customer portal
│   ├── bd-content.ts                        # banner / updates / reviews / JSON-LD
│   ├── bd-elements.ts                       # writes a custom element with its data
<!-- [bd:store] -->
│   ├── shop/shop.ts · shop-elements.ts      # shop rules; the elements that bring its parts to life
<!-- [/bd:store] -->
<!-- [bd:blog] -->
│   ├── shop/blog.ts · blog-elements.ts      # safePostHtml, like button, comments
<!-- [/bd:blog] -->
│   ├── shop/reviews.ts · reviews-page.ts · reviews-elements.ts  # review rules, page data, writer
│   └── shop/bd-dom.ts                       # the elements' small DOM helpers
├── global.css                                 # BD CSS vars + section styles
├── bd-shop.css                                # shop styles <!-- [bd-line:store] -->
├── bd-plans.css                               # plans page styles <!-- [bd-line:subscriptions] -->
├── bd-blog.css                                # blog styles <!-- [bd-line:blog] -->
├── bd-reviews.css                             # reviews page styles
├── components/bd/
│   ├── Header.tsx                             # home anchor nav
│   ├── SiteHeader.tsx                         # cross-page nav (store/blog/auth)
<!-- [bd:store,subscriptions] -->
│   ├── StoreNav.tsx                           # store bar: products, plans, wishlist, compare, cart
<!-- [/bd:store,subscriptions] -->
<!-- [bd:store] -->
│   ├── ShopStars.tsx                          # star rating in the shop's markup
│   ├── shop/                                  # the shop's parts: product page, store, cart
<!-- [/bd:store] -->
<!-- [bd:blog] -->
│   ├── blog/                                  # the blog's parts: post card, meta, body, likes, comments
<!-- [/bd:blog] -->
│   ├── plans/                                 # the plans page's parts: card, compare table <!-- [bd-line:subscriptions] -->
│   ├── reviews/                               # the reviews page's parts: summary, filter, card
│   ├── Banner.tsx                             # dismissible bundle.banner bar
│   ├── Footer.tsx
│   ├── Hero.tsx · About.tsx · Services.tsx · Gallery.tsx
│   ├── Blog.tsx                               # latest posts on the home page <!-- [bd-line:blog] -->
│   ├── Booking.tsx                            # useSignal + server$ RPCs <!-- [bd-line:booking] -->
│   └── ContactForm.tsx                        # useSignal + server$ RPC
└── routes/
    ├── index.tsx                              # routeLoader$ + banner + JSON-LD
<!-- [bd:store] -->
    ├── store/index.tsx                        # product list
    ├── store/[id]/index.tsx                   # product page (<ProductDetail>)
    ├── store/wishlist/index.tsx               # saved products
    ├── store/compare/index.tsx                # products side by side
    ├── api/bd/cart/add/index.ts               # add to cart, for the product page
<!-- [/bd:store] -->
<!-- [bd:store,subscriptions] -->
    ├── store/order/index.tsx                  # Stripe checkout return
<!-- [/bd:store,subscriptions] -->
<!-- [bd:store] -->
    ├── cart/index.tsx                         # cart mutations + checkout
<!-- [/bd:store] -->
<!-- [bd:subscriptions] -->
    ├── subscriptions/index.tsx               # plans, monthly and yearly
    ├── members/index.tsx                      # for customers with a plan
<!-- [/bd:subscriptions] -->
<!-- [bd:blog] -->
    ├── blog/index.tsx                         # post list + filters
    ├── blog/[slug]/index.tsx                  # post, likes, comments
    ├── api/bd/blog/post/[slug]/like/index.ts  # like (signed in)
    ├── api/bd/blog/post/[slug]/comment/index.ts # comment (signed in)
<!-- [/bd:blog] -->
    ├── reviews/index.tsx                      # reviews: rating + bars, filter, show more, write one
    ├── updates/index.tsx                      # bundle.updates feed
    ├── my-account/index.tsx                   # portal: work bundle + review form
    ├── services/index.tsx                     # parallel-page variant index
    ├── services/[service]/[area]/index.tsx    # parallel-page render
    ├── sitemap.xml/index.ts                   # SEO proxy
    ├── robots.txt/index.ts                    # SEO proxy
    ├── api/bd-auth/[...slug]/index.ts       # auth handler (onGet/onPost)
    └── api/bd/revalidate/index.ts           # Webhook receiver
```

## Adapters

Out of the box this starter has no production adapter. Pick one:

```sh
npm run qwik add node-server
npm run qwik add vercel-edge
npm run qwik add cloudflare-pages
npm run qwik add netlify-edge
```

The BD layer doesn't change — only the runtime where `routeLoader$` and `server$` execute.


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

`routeLoader$` and `routeAction$` in `src/routes/give/index.tsx`:

```ts
const bd = (env: { get(k: string): string | undefined }) =>
  createBdApiClient({ apiKey: env.get('BD_API_KEY')!, baseUrl: env.get('PUBLIC_BD_PACKAGE_API_BASE_URL')! })

export const useGivePage = routeLoader$(({ env }) => bd(env).donations.get())

export const useGive = routeAction$(async (data, { env, url, redirect }) => {
  const { url: stripe } = await bd(env).donations.startCheckout({
    amountCents: Number(data.amount),
    frequency: data.monthly ? 'monthly' : 'one_time',
    donor: { name: String(data.name), email: String(data.email) },
    successUrl: `${url.origin}/give/thanks`,
    cancelUrl: `${url.origin}/give`,
  })
  throw redirect(303, stripe)
})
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

Copy `.env.example` to `.env.local` and fill these in. The site reads them, and so do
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
