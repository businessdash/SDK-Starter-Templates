# BD SDK — SvelteKit starter

Same generic business site as the React-Bun / Vanilla-JS / Astro starters, built on **SvelteKit SSR** with **Svelte 5 runes**. SvelteKit pages render on the server, so the SDK lives at `src/lib/server/bd.ts` and the page's `+page.server.ts` `load()` function calls it directly. This template demonstrates the full BD SDK surface DGP-2026 (the reference consumer) uses, in SvelteKit idioms.

## What's new (SDK 0.9.53)

Three additions, each in the same `+server.ts` / `load()` / form-action idioms as the rest of the template:

- **AEO / `llms.txt`** — `src/routes/llms.txt/+server.ts` serves the org-curated llms.txt (Dashboard → Marketing → AI Distribution) from this domain's root via `llmsTxtHandler` from `@businessdash/sdk/distribution` — the only place AI crawlers look for it. The companion **product feed** needs no route: build its URL with `productFeedUrl({ siteId, baseUrl })` and submit it straight to merchant/feed programs (it's an OpenAI merchant-feed-shaped artifact, submittable as-is).
- **MCP connector proxy** — `src/routes/api/mcp/+server.ts` (JSON-RPC POST + spec-correct 405 GET) and `src/routes/.well-known/mcp.json/+server.ts` (discovery manifest) mount `mcpHandler` / `mcpManifestHandler` from `@businessdash/sdk/mcp`, so the URL an org hands to Claude / ChatGPT / Gemini is *this site's* `/api/mcp`. The SDK handlers are web-standard `Request → Response`, which is exactly SvelteKit's endpoint contract — no bridging at all. Shared env resolution lives in `src/lib/server/bd-ai.ts` (these take the BD app *origin*, not the package API base).
- **Todos — relational custom-collections demo** — `bd.data-model.config.ts` declares two collections with the `collection()` + `bd` builders: `todos` (title / done / notes) and `todoImages`, whose `todo` field is a **relation** back to `todos`. `npm run sync-data-model` pushes the model (promote it in the dashboard, then set the generated "Todo Form" Live). `/todos` loads both collections in `+page.server.ts` via `dataModel.listRecords({ object })` — relations come back as links and are joined in the load — and creates todos through a SvelteKit **form action** that calls `bd.forms.submit("todo-form", …)`, the SDK's documented create path for custom collections. Reads need the `metadata:read_records` scope on your key.

```sh
npm run sync-data-model    # push the todos data model (+ generated form) to BD's draft slot
npm run print-data-model   # print the resolved data model as JSON
```

## Why SvelteKit's shape is clean

SvelteKit has a hard boundary between client and server code: anything under `src/lib/server/` errors at build time if any client-side module imports it. That makes the SDK ergonomics very direct — no proxy, no transport, just call the SDK in `load()`:

```
browser → page request → SvelteKit load() → bd.gallery.list(...) → BD Package API
                                          ↑
                                          └ @businessdash/sdk + bearer key, server-only
```

The marketing sections render entirely from `load()` data (Hero, About, Services, Gallery, Blog) — no client-side fetch, just `<Hero hero={data.hero} />`. Interactive surfaces (Booking, ContactForm, cart, auth, reviews load-more) talk to SvelteKit `+server.ts` endpoints or form actions under `/api/bd/*` and `/api/bd-auth/*`, so the browser never holds the bearer key.

## Setup

```sh
bun install --ignore-workspace   # bun is the template's package manager (bun.lockb)
cp .env.example .env
# Fill BD_API_KEY, BD_SITE_ID, BD_PACKAGE_API_BASE_URL
# (optional) BD_REVALIDATION_SECRET, BD_AUTH_CALLBACK_URL

bun run dev
```

Open http://localhost:5173. **Everything degrades gracefully when BD env is unset** — pages still render with placeholder/demo content and storefront/portal surfaces show a "not connected" state.

## Styles

The pages style themselves with plain CSS: `src/routes/layout.css` pulls in `reset.css` (the page reset), `bd-tokens.css` (the starter's colours, spacing and components) and the SDK's form styles. Components keep their own styles in their `<style>` blocks, and the reviews page adds `src/lib/bd/bd-reviews.css`.

<!-- [bd:tailwind] -->
## Tailwind CSS

Tailwind is set up for your own markup: `src/routes/tailwind.css` is imported by `src/routes/+layout.svelte`, and `@tailwindcss/vite` builds it. Use its classes anywhere in `src/`. The typography plugin (`prose`) and the forms plugin (`form-input` and the rest) come with it. The starter's pages, shop, blog and reviews don't use Tailwind, so they look the same with it or without it. Preflight, Tailwind's reset, is left out because `reset.css` does the same job.

<!-- [/bd:tailwind] -->
## Environment variables

Declared in `src/env.ts` and read when the app starts. Secrets come from `$app/env/private`, a server-only module, so they never reach the client; `PUBLIC_` variables come from `$app/env/public`. Every variable is optional, which is what lets the starter run with no `.env`. See `.env.example`.

| Var | Required for | Notes |
| --- | --- | --- |
| `BD_API_KEY` | everything | Site Settings → API Keys → New Key. Bearer key — server-only. |
| `BD_SITE_ID` | everything | The site UUID this app represents. |
| `BD_PACKAGE_API_BASE_URL` | everything | Where BD is hosted (e.g. `https://businessdash.us`). |
| `BD_REVALIDATION_SECRET` | webhook | `whsec_…` revealed at `/dashboard/settings/integrations`. |
| `BD_AUTH_CALLBACK_URL` | auth + portal | Public URL of `/api/bd-auth/callback`; prove its host once in Business Dash → Developer & API keys → Sign-in. |

## Surfaces & file map

### Marketing home (`/`)

| Section | Where it lives | SDK call |
| --- | --- | --- |
| **Hero / About / Services** | `src/routes/+page.server.ts` `load()` → `Hero/About/Services.svelte` | `bd.marketing.getPageBundle(...)` (via `fetchBundleSafe`) |
| **Gallery** | `+page.server.ts`, const-generic field selection | `bd.gallery.list({ limit: 12, fields: [...] as const })` |
| **Blog** | `+page.server.ts` → `Blog.svelte` | `bd.blog.listPosts({ limit: 6 })` | <!-- [bd-line:blog] -->
| **Booking** | event-types server-rendered; slots + confirm hit `/api/bd/scheduling/*` | `scheduling.listEventTypes()`, `getAvailableSlots(...)`, `confirmBooking(...)` | <!-- [bd-line:booking] -->
| **Contact form** | schema server-rendered; submit hits `/api/bd/forms/[slug]` | `forms.schema(slug)`, `forms.submit(...)` |
| **News banner** | `bundle.banner` → `Banner.svelte` (dismissible, remembered per message id) | bundle passthrough |

<!-- [bd:store] -->
### Storefront (`/store`)

Visitor-token cart pattern: this app owns a UUID in the **httpOnly `bd_cart_visitor`** cookie (`src/lib/server/bd-store.ts`), minted on the first cart mutation via `event.cookies`. Reads never mint the cookie (safe in `load`); mutations do.

| Route | File | SDK call |
| --- | --- | --- |
| Product list: search, category, price, rating, sort | `src/routes/store/+page.{server.ts,svelte}` | `storefront.listProductsWithMeta(...)`, `storefront.listCategories()` |
| Product detail: gallery, options, specs, reviews, add-ons, related, recently viewed | `src/routes/store/[id]/+page.{server.ts,svelte}` | `storefront.getProduct(id)`, `getProductReviews`, `getProductAddons`, `getRelatedProducts` |
| Wishlist | `src/routes/store/wishlist/+page.{server.ts,svelte}` | none: kept in the browser |
| Compare (up to four) | `src/routes/store/compare/+page.{server.ts,svelte}` | `storefront.getProduct(id)` per product |
| Cart | `src/routes/store/cart/+page.{server.ts,svelte}` | `cart.forVisitor(token).{get,addItem,updateItem,removeItem,applyCoupon,removeCoupon,clear}` |
| Order / return | `src/routes/store/order/+page.{server.ts,svelte}` | `checkout.getStatus(sessionId)` |

Cart + checkout endpoints (browser → these, never the SDK):

```
src/routes/api/bd/cart/+server.ts                       GET    cart snapshot
src/routes/api/bd/cart/items/+server.ts                 POST   add item
src/routes/api/bd/cart/items/[itemId]/+server.ts        PATCH  set qty · DELETE remove
src/routes/api/bd/cart/coupon/+server.ts                POST   apply · DELETE remove
src/routes/api/bd/cart/clear/+server.ts                 POST   clear
src/routes/api/bd/checkout/start/+server.ts             POST   → Stripe URL
```

The browser-side helpers in `src/lib/bd/cart-client.ts` wrap those endpoints and return the new `CartSnapshot`. `src/lib/bd/shop.ts` holds the rest of the shop's logic, framework-free: shaping a product for its page (photos per option, option groups, "from" prices, specs) and the wishlist, compare and recently viewed lists, which live in the browser's localStorage. Money: cart `unitPrice`/`subtotal` and variant `price` are **dollars** (`formatDollars`); subscription `amountCents` and checkout totals are **cents** (`formatCents`).

#### The shop's parts

`<ProductDetail>` is the whole product page, and the store and cart pages are laid out from the same kind of parts. Each part is its own file in `src/lib/components/bd/shop/`, with its own styles, so you can move, restyle or drop one, or build your own pages from them:

| Page | Parts |
| --- | --- |
| Store | `StoreSearch`, `CategoryFilter`, `PriceFilter`, `RatingFilter`, `ClearFilters`, `SortSelect`, `ProductGrid`, `ProductCard`, `StarRating`, `SaveButtons`, `CompareBar` |
| Product (`ProductDetail`) | `ProductBreadcrumbs`, `ProductGallery`, `ProductTitle`, `ProductPrice`, `VariantPicker`, `OptionPicker`, `StockNote`, `QuantityStepper`, `AddToCartButton`, `CartNotice`, `SaveButtons`, `ShareButton`, `ProductPolicies`, `ProductSpecs`, `ProductAddons`, `ProductReviews`, `ProductRail`, `RecentlyViewed`, `CompareBar` |
| Cart | `CartLine`, `CouponForm`, `CartSummary`, `CartActions` |

`ProductDetail` holds what's chosen (option, sizes, photo, quantity) and hands it to the parts as props; the gallery and quantity are `bind:`able. The parts tell the page what happened through callbacks (`onPick`, `onAdd`, `onSearch`…), so the store page keeps its filters in the URL and the cart page calls `cart-client.ts`. `SaveButtons`, `ProductRail` and `CompareBar` are in `src/lib/components/bd/`.
<!-- [/bd:store] -->

<!-- [bd:blog] -->
### Blog (`/blog`)

| Route | File | SDK call |
| --- | --- | --- |
| Posts, by category or tag | `src/routes/blog/+page.{server.ts,svelte}` | `blog.listPosts(...)`, `blog.listCategories()`, `blog.listTags()` |
| Post, likes, comments | `src/routes/blog/[slug]/+page.{server.ts,svelte}` | `blog.getPost(slug)`, `blog.listComments(slug)`, `blog.withSession(token).{likeStatus,toggleLike,postComment}` |

Liking and commenting need a signed-in customer (the `bd_session` cookie from `/my-account`); they are form actions, so they work without JavaScript. A post's HTML is rebuilt from an allowlist by `safePostHtml` in `src/lib/bd/blog.ts` before it reaches the page, so a post can't carry a script.

#### The blog's parts

Both pages are laid out from parts in `src/lib/components/bd/blog/`, one file each, with their own styles:

| Page | Parts |
| --- | --- |
| Blog | `BlogFilters` (categories and tags), `PostCard` |
| Post | `PostMeta`, `PostForm` (a form in the post), `PostBody` (or `MembersOnly` for a members-only post signed out), `PostCta`, `PostTags`, `LikeButton`, `Comments` (`CommentForm`, `CommentList`) |

`LikeButton` and `CommentForm` post to the page's `?/like` and `?/comment` actions; pass `action` to point them somewhere else.
<!-- [/bd:blog] -->

<!-- [bd:subscriptions] -->
### Plans (`/store/subscriptions`)

- `src/routes/store/subscriptions/+page.{server.ts,svelte}` shows every plan with every way to pay, a Monthly / Yearly switch (`?billing=year`) and a compare table, from `planPage((await bd.subscriptions.listPlans()).items, { period })`. Its parts are in `src/lib/components/bd/plans/`.
- Until you publish a plan in Business Dash (Store, then Plans) it shows sample plans that can't be bought.
- Choosing a plan posts its `priceId` to `src/routes/api/bd/subscriptions/[id]/checkout/+server.ts`, which calls `subscriptions.withSession(token).startCheckout(id, ...)` and sends the browser to Stripe.
- Stripe sends them back to `src/routes/store/order/+page.{server.ts,svelte}`, which confirms with `checkout.getStatus(sessionId)`.
- `src/routes/members/+page.{server.ts,svelte}` is a page for customers with a plan, linked from the account page.

**Keep something for paying customers.** On the server, one line decides, and the content is only returned when it says yes:

```ts
const access = await customerPaywall(cookies.get(SESSION_COOKIE), 'pro', '/reports'); // null for any plan
if (!access.allowed) redirect(303, access.href);
```

For part of a page, wrap it in `<BdPaywall access={data.access}>` from `@businessdash/sdk/svelte`. For menus and buttons, `createPaywall('pro')` shares one answer across the browser; it only decides what to draw, so keep checking on the server.
<!-- [/bd:subscriptions] -->

### Auth + customer portal

- **Auth handler** — `src/routes/api/bd-auth/[...slug]/+server.ts` mounts `createAuthHandler` as a catch-all. Each sub-route (`sign-in`, `sign-up`, `callback`, `sign-out`, `password-reset`, `me`) receives `event.request` and returns the handler's `Response`. It sets the **httpOnly `bd_session`** cookie. Header links are plain `<a href="/api/bd-auth/sign-in">` etc.
- **My account** — `src/routes/my-account/+page.server.ts` reads `bd_session` via `getTenantSession({ baseUrl, apiKey, cookieValue })`, then loads the work bundle with `customerPortal(orgId).withSession(token).getWork()` and exposes a `submitReview` **form action**. Signed-out → sign-in prompt; unconfigured → placeholder. Helpers in `src/lib/server/bd-portal.ts`.

### Business reviews (`/reviews`)

`src/routes/reviews/+page.server.ts` loads the rating with its count per star (off `bundle.reviews`) and the reviews from `reviews.list({ limit, offset, source })`. The page shows a bar per star, a platform filter (`?source=`), each review with its photos, Verified and a link to it on Google or Yelp, and "Show more" (`?shown=`), all plain links. A signed-in customer writes a review with `ReviewWriter.svelte`, which posts to the page's `write` form action; it waits for the business to approve it. The page is laid out from `RatingSummary` (the average and a bar per star, with the writer beside it), `ReviewFilter` (the platform links) and `ReviewCard` (one review), each its own file in `src/lib/components/bd/reviews/`, so you can lay them out your own way. The rules (breakdown, platform names, safe links, what a review must be) are `src/lib/bd/reviews.ts`, the same in every BD starter, and the styles `src/lib/bd/bd-reviews.css`. `src/routes/api/bd/reviews/+server.ts` pages the reviews as JSON for your own components. Note the **two different shapes**: bundle reviews are `{ reviewee, description, date, rating }`; wall items are `{ reviewerName, text, timeCreated, rating }`.

### Updates feed (`/updates`)

`src/routes/updates/+page.server.ts` reads `bundle.updates` (Google-Business-style posts feed, untyped passthrough at 0.9.5) and renders the list.

### SEO

- **JSON-LD** — `src/lib/server/bd-seo.ts` builds `localBusiness` + `website` nodes from `@businessdash/sdk/seo`; the home `load()` returns the rendered HTML and `+page.svelte` injects it into `<svelte:head>` with `{@html data.jsonLd}` (server-rendered, crawler-visible on first byte).
- **sitemap.xml / robots.txt** — `src/routes/sitemap.xml/+server.ts` and `src/routes/robots.txt/+server.ts` proxy the BD-hosted endpoints (`parallelPages.sitemapUrl()` / `.robotsUrl()` resolved against the API base URL in `src/lib/server/bd-parallel.ts`). They serve a valid empty/permissive default when unconfigured.

### Parallel pages (programmatic SEO)

- **Index** — `src/routes/services/+page.server.ts` calls `parallelPages.listVariants("service-area")` and links each variant.
- **Render** — `src/routes/services/[service]/[area]/+page.server.ts` calls `parallelPages.render("service-area", { service, area })`, returning `meta.{title,description,canonical,ogImage}` + body. `+page.svelte` injects them into `<svelte:head>`. (SvelteKit has no Next-style `generateStaticParams`; the index page is the human directory, the sitemap is the crawler's.)

### Suspension handling

`fetchBundleSafe` (`bd-bundle.ts`) and `renderServiceArea` (`bd-parallel.ts`) catch `BdPaymentLapsedError` / `BdServiceSuspendedError`. The home page renders a minimal "site temporarily unavailable" state; the parallel-page route throws a **503** (SEO-safe temporary outage) for suspension and **404** for an unknown variant.

### Webhook revalidation

`src/routes/api/bd/revalidate/+server.ts` mounts `@businessdash/sdk/adapters/revalidate`. Register the URL in BD, paste the `whsec_…` into `BD_REVALIDATION_SECRET`. SvelteKit SSR re-fetches per request, so the callback logs today — wire your response cache purge (Vercel `Cache-Tag`, CDN tag delete, static rebuild trigger) there.

## CLI scripts (publish schema / content)

`bd.config.ts` at the root is the dashboard-editable content model. Publish + inspect it with:

```sh
bun run sync-schema    # publish bd.config.ts → BD draft slot (promote in dashboard)
bun run sync-content   # (optional) push a local JSON content tree up
bun run print-schema   # print the resolved schema as JSON
```

## Svelte 5 runes

BD-specific code uses runes mode (forced via `compilerOptions.runes` in `vite.config.ts`):

- `let { data }: { data: PageData } = $props();` — typed props
- `let snapshot = $state<CartSnapshot | null>(data.snapshot);` — reactive state
- `const cartCount = $derived(snapshot?.itemCount ?? 0);` — derived values
- `$effect(() => { … });` — side effects (e.g. default the variant once data is in)

Form actions use `use:enhance` from `$app/forms` (see `my-account/+page.svelte`).

## Project layout (BD-relevant only)

```
bd.config.ts                                   # marketing schema + parallel-page def
src/
├── lib/
│   ├── server/
│   │   ├── bd.ts                               # SDK client (server-only)
│   │   ├── bd-bundle.ts                        # bundle banner/updates/reviews + suspension
<!-- [bd:store,subscriptions] -->
│   │   ├── bd-store.ts                         # storefront/cart/checkout + visitor cookie
<!-- [/bd:store,subscriptions] -->
│   │   ├── bd-blog.ts                          # blog reads, likes and comments <!-- [bd-line:blog] -->
│   │   ├── bd-portal.ts                        # session + customer-portal helpers
│   │   ├── bd-parallel.ts                      # parallel-pages + sitemap/robots URLs
│   │   └── bd-seo.ts                           # JSON-LD builders
<!-- [bd:store,subscriptions] -->
│   ├── bd/cart-client.ts                       # browser cart helpers (call our endpoints)
<!-- [/bd:store,subscriptions] -->
│   ├── bd/shop.ts                              # product shaping, wishlist, compare, recently viewed <!-- [bd-line:store] -->
│   ├── bd/blog.ts                              # safe post HTML, reading time <!-- [bd-line:blog] -->
│   └── components/bd/
│       ├── Header.svelte  Footer.svelte  Hero.svelte  About.svelte
│       ├── Services.svelte  Gallery.svelte  Blog.svelte
│       ├── Booking.svelte  ContactForm.svelte    # Svelte 5 runes, client-driven
│       ├── Banner.svelte                         # dismissible bundle.banner bar
│       ├── blog/                                 # the blog pages' parts <!-- [bd-line:blog] -->
│       ├── reviews/  ReviewWriter.svelte         # the reviews page's parts
<!-- [bd:store,subscriptions] -->
│       ├── SaveButtons.svelte  ProductRail.svelte  CompareBar.svelte <!-- [bd-line:store] -->
│       ├── shop/                                 # the store, product and cart pages' parts <!-- [bd-line:store] -->
│       └── StoreNav.svelte                       # storefront sub-nav + cart badge
<!-- [/bd:store,subscriptions] -->
└── routes/
    ├── +page.{server.ts,svelte}                  # home: marketing + banner + JSON-LD
<!-- [bd:store,subscriptions] -->
    ├── store/…                                   # storefront (list, [id], wishlist, compare, cart, subscriptions, order)
<!-- [/bd:store,subscriptions] -->
    ├── blog/+page.{server.ts,svelte}  blog/[slug]/…  # blog index and posts <!-- [bd-line:blog] -->
    ├── members/+page.{server.ts,svelte}          # for customers with a plan <!-- [bd-line:subscriptions] -->
    ├── reviews/+page.{server.ts,svelte}          # business reviews: rating, filter, more, write
    ├── updates/+page.{server.ts,svelte}          # bundle.updates feed
    ├── my-account/+page.{server.ts,svelte}       # customer portal + review action
    ├── services/…                                # parallel-pages index + [service]/[area]
    ├── sitemap.xml/+server.ts  robots.txt/+server.ts
    └── api/
        ├── bd/  (revalidate, scheduling, forms, cart, checkout, subscriptions, reviews)
        └── bd-auth/[...slug]/+server.ts        # createAuthHandler catch-all
```

## Adapter

The starter uses `@sveltejs/adapter-auto`. To pin one:

```ts
// vite.config.ts (SvelteKit 3 has no svelte.config.js)
import vercel from '@sveltejs/adapter-vercel';
// …
sveltekit({ adapter: vercel(), /* other options */ })
```

The BD layer doesn't change — only the runtime where the SDK calls happen.
```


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

`src/routes/give/+page.server.ts`:

```ts
const bd = () => createBdApiClient({ apiKey: BD_API_KEY, baseUrl: PUBLIC_BD_PACKAGE_API_BASE_URL })

export const load = async () => ({ page: await bd().donations.get() })

export const actions = {
  default: async ({ request, url }) => {
    const form = await request.formData()
    const { url: stripe } = await bd().donations.startCheckout({
      amountCents: Number(form.get('amount')),
      frequency: form.get('monthly') ? 'monthly' : 'one_time',
      donor: { name: String(form.get('name')), email: String(form.get('email')) },
      successUrl: `${url.origin}/give/thanks`,
      cancelUrl: `${url.origin}/give`,
    })
    redirect(303, stripe)
  },
}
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
