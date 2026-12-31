# BD SDK — HTMX starter

Same generic business site as the other starters, built on **HTMX + Bun** with zero client-side JavaScript framework. Every section is server-rendered HTML; the browser asks for fragments and HTMX swaps them in.

## What's new (SDK 0.9.53)

Three additions — and because the SDK's new handlers are plain web `Request → Response` functions, they mount straight into `Bun.serve` with no adapter:

- **AEO / `llms.txt`** — `GET /llms.txt` (in `server.ts`) serves the org-curated llms.txt (Dashboard → Marketing → AI Distribution) from this domain's root via `llmsTxtHandler` from `@businessdash/sdk/distribution` — the only place AI crawlers look for it. The companion **product feed** needs no route: build its URL with `productFeedUrl({ siteId, baseUrl })` and submit it straight to merchant/feed programs (it's an OpenAI merchant-feed-shaped artifact, submittable as-is).
- **MCP connector proxy** — `POST /api/mcp` (JSON-RPC, with the spec's 405 on GET) and `GET /.well-known/mcp.json` (discovery manifest) via `mcpHandler` / `mcpManifestHandler` from `@businessdash/sdk/mcp`, so the URL an org hands to Claude / ChatGPT / Gemini is *this site's* `/api/mcp`. Thin by design — the platform still enforces the org's MCP opt-in and per-tool write gates. These take the BD app *origin* (`hostBase`), not the package API base.
- **Todos — relational custom-collections demo** — `bd.data-model.config.ts` declares two collections with the `collection()` + `bd` builders: `todos` (title / done / notes) and `todoImages`, whose `todo` field is a **relation** back to `todos`. `bun run sync-data-model` pushes the model (promote it in the dashboard, then set the generated "Todo Form" Live). `/todos` is a fully server-rendered page (`todosPage` in `src/pages.ts`) that lists todos with their images via `dataModel.listRecords({ object })` — relations come back as links, joined server-side — and the create form is pure HTMX: `hx-post="/todos"` re-renders the whole region, with the server calling `bd.forms.submit("todo-form", …)`, the SDK's documented create path for custom collections. Reads need the `metadata:read_records` scope on your key.

```sh
bun run sync-data-model    # push the todos data model (+ generated form) to BD's draft slot
bun run print-data-model   # print the resolved data model as JSON
```

## Why this shape

HTMX inverts the usual "build a JS app, fetch JSON" pattern:

```
browser → hx-get /sections/hero → Bun server → BD SDK → HTML fragment → swap
```

No bundler, no hydration step, no client-side state library. The same Bun server that holds the BD API key renders every section as HTML and returns it. The browser only ever sees HTML — your BD bearer key never leaves the server.

Five sections render server-side with the BD data:

- **Hero / About / Services** read the marketing bundle (Services also reads the product catalog) and fall back to local defaults
- **Blog** lists posts via `bd.blog.listPosts(...)` <!-- [bd-line:blog] -->
- **Header / Footer** are pure static

One section is interactive — and HTMX handles it without a single line of your own JS:

- **Contact** — a BusinessDash form rendered on this server (`src/form.ts`), with no web view and no form bundle. Every change posts the form back (`hx-post`); the server runs the SDK's form engine over it and swaps the new HTML in. Steps, show-if conditions, required checks, calculations, repeating rows and file uploads all behave as they do in the web form, and with JavaScript off it still works as plain posts. The secret key never leaves the server.

Analytics boots from a tiny `<script type="module">` that dynamically imports `@businessdash/sdk/analytics-core` from esm.sh once the page loads. Config is injected into the HTML shell server-side, so no env-reading code lives in the static file.

## Setup

```sh
bun install
cp .env.example .env.local
# Fill BD_API_KEY, BD_SITE_ID, BD_PACKAGE_API_BASE_URL

bun run dev
```

Open <http://localhost:3000>. Sections load progressively as HTMX fires each `hx-get`. Without BD env configured, every section renders its local defaults (no crash, no blank page).

For production:

```sh
bun run start
```

<!-- [bd:tailwind] -->
## Tailwind CSS

Tailwind is set up for your own markup. There's no bundler here, so the server builds `src/tailwind.css` with Tailwind's engine (`src/tailwind.ts`) and serves it at `/tailwind.css`, which every page links. Use Tailwind's classes anywhere in `src/` or `public/`; in development a new class shows up on reload, and in production the CSS is built once. The starter's pages, shop, blog and reviews style themselves with `public/styles.css` and the `bd-*.css` files, so they look the same with Tailwind or without it. Preflight, Tailwind's reset, is off for that reason; `src/tailwind.css` says how to turn it on.

<!-- [/bd:tailwind] -->
## The shape, file-by-file

```
SDK-Starter-Templates/HTMX/
├── package.json
├── bd.config.ts             # Marketing schema + brand tokens + parallel page
├── tsconfig.json
├── server.ts                  # Bun server — sections, feature pages, auth, webhook, SEO
├── public/
│   ├── index.html             # HTMX shell — banner + every region is hx-get-driven
│   ├── styles.css             # shared section + feature-page styles
│   ├── bd-shop.css            # the store's styles <!-- [bd-line:store] -->
│   ├── bd-blog.css            # the blog's styles <!-- [bd-line:blog] -->
│   └── forms.css              # the bd-* form classes src/form.ts renders
└── src/
    ├── bd.ts                # SDK client + auth handler + session + webhook (server-only)
    ├── form.ts                # BD forms rendered on the server (the SDK's form engine → HTML)
    ├── form-pages.ts          # the contact section + the /forms/<slug> page
    ├── forms/demo-form.json   # the sample form shown before BD is set up
    ├── quiz.ts                # BD quizzes rendered on the server (the SDK's quiz engine → HTML)
    ├── forms/demo-quiz.json   # the sample quiz at /quiz before BD_QUIZ is set
    ├── cache.ts               # in-memory tag cache (the webhook's target)
    ├── html.ts                # tag template helper with auto-escaping
    ├── layout.ts              # page shell, nav, banner, JSON-LD, money/cookie helpers
    ├── pages.ts               # feature-page + fragment renderers
    ├── store-pages.ts         # the store: products, a product, wishlist, compare, cart <!-- [bd-line:store] -->
    ├── plans-pages.ts         # the plans, their checkout, and the members page <!-- [bd-line:subscriptions] -->
    ├── store-nav.ts           # the store bar: products, plans, wishlist, compare, cart <!-- [bd-line:store,subscriptions] -->
    ├── blog-pages.ts          # the blog: the post list, a post, likes and comments <!-- [bd-line:blog] -->
    ├── elements.ts            # bundles src/shop/ for the browser, served at /shop/*.js <!-- [bd-line:store,blog] -->
    ├── shop/                  # the store's rules and custom elements, the blog's elements + safePostHtml <!-- [bd-line:store,blog] -->
    └── sections/
        ├── header.ts          # also exports renderFooter()
        ├── hero.ts  about.ts  services.ts  blog.ts  subscribe.ts
        ├── shop/              # the store's parts: product page, store, cart <!-- [bd-line:store] -->
        ├── plans.ts           # the plans page's parts: card, comparison <!-- [bd-line:subscriptions] -->
        ├── blog/              # the blog's parts: post card, meta, body, likes, comments <!-- [bd-line:blog] -->
        └── reviews/           # the reviews page's parts: summary, filter, card
```

> The contact form is rendered on the server by `src/form.ts`, from the form's
> schema in BD: a field added in the dashboard shows up here without a deploy.

## How a section renders

```ts
// src/sections/hero.ts
export async function renderHero(): Promise<string> {
  let hero = defaults;
  const bd = getBd();
  if (bd) {
    try {
      const bundle = await bd.marketing.getPageBundle({
        pageKey: "home", locale: "en",
      });
      // ...read bundle.sections.hero...
    } catch { /* keep defaults */ }
  }
  return render(html`
    <section class="hero" id="hero">
      <h1 class="hero__title">${hero.title}</h1>
      <p class="hero__sub">${hero.tagline}</p>
      <a class="bd-btn" href="${hero.ctaHref}">${hero.ctaLabel}</a>
    </section>
  `);
}
```

`html` is a tiny tag function that escapes every interpolation by default. `render()` returns the final HTML string. Pre-built HTML can be inlined via `raw(...)` or by nesting another `html` call.

## Two ways to do forms

**Simple forms — HTMX server-post (no JavaScript).** The newsletter subscribe is an `hx-post`:

```html
<form hx-post="/sections/subscribe" hx-target="this" hx-swap="outerHTML">
  <input name="email" type="email" required />
  <button type="submit">Subscribe</button>
</form>
```

The browser posts to the server, the Bun handler calls the SDK, and the server returns a fragment HTMX swaps in place. If you've used Rails or Django server-rendered forms, the pattern feels identical — except the server is Bun + the BD SDK.

**Forms you build in BD — rendered on the server.** `renderForm(slug)` in `src/form.ts` draws any form from your dashboard as plain HTML, and `/forms/<slug>` is a page for one (`/forms/general-inquiry`, say). Each request runs the SDK's form controller (`createFormController` from `@businessdash/sdk/forms`) over what the browser sent, so the rules are the web form's own, not a second copy:

```html
<form hx-post="/forms/general-inquiry" hx-trigger="submit" hx-target="this"
      hx-ext="morph" hx-swap="morph:{ignoreActiveValue:true}" hx-sync="this:replace">
  <div hx-post="/forms/general-inquiry" hx-trigger="change"
       hx-target="closest form" hx-sync="closest form:replace">
    …every step's fields, the ones you're not on hidden…
    <button type="submit" name="_action" value="next">Next</button>
  </div>
</form>
```

- A change to any field re-renders the form, so a show-if field appears, a calculation updates and an error clears once the answer is right.
- The swap is htmx's morph ([idiomorph](https://github.com/bigskysoftware/idiomorph), loaded next to htmx), so the box you're typing in keeps what you've typed while the rest of the form updates, and a newer change cancels an older one still on its way.
- Changes post from the `<div>`, buttons from the `<form>`: htmx sends the last button clicked with its form's later posts, so a change posted by the form itself would repeat "Add a row".
- **Next** checks the step, **Back** and the step dots move between steps, and **Submit** checks everything and sends it to BD with the server's key.
- Values travel with each post, so nothing is kept between requests — except a picked file, which waits in memory until Submit uploads it.
- With JavaScript off, the same form works as full-page posts.

The contact section shows `BD_CONTACT_FORM` (default `general-inquiry`). Before BD is set up it shows a sample form bundled with the starter (`src/forms/demo-form.json`), which is checked but never sent. Schedule, signature, payment, icon and image fields aren't drawn on the server yet; a form that has one says so in its place.

## Quizzes

`src/quiz.ts` renders BD's quizzes the same way — the quiz BD's hosted page shows (one question at a time with lettered choices, "I don't know" when the quiz offers it, the verdict and why after each answer or all at the end, a timer, the results), from the SDK's quiz engine (`createQuizController` in `@businessdash/sdk/forms`):

| Route | What |
| --- | --- |
| `/quiz` | `BD_QUIZ` — one of your quizzes with **Practice on your site** on — or, before that's set, a sample graded on this server (`src/forms/demo-quiz.json`) |
| `/quiz/<slug>` | any practice quiz: graded by BD, retakeable, never recorded |
| `/quiz-invite/<token>` | an invitation. Pick this site as the quiz's **invite domain** in the builder, and the invite emails link here. A quiz that needs the invited account sends the taker to sign in (`/my-account?next=…`) and back. |

A run lives on this server between requests — the engine holds the answers, the verdicts and the clock — and the page carries its id, so a reload picks up where it was. Answers post on change and buttons post their action, as in a form. While the clock runs, the timer re-reads itself once a second (`/quiz-timer/<run>`), and a timed quiz submits itself at zero on the server, whether or not the page is still open. Without JavaScript it's plain posts; the time shown is the time at each page.

## How analytics get loaded

The Bun server injects the BD analytics config into the shell HTML right before `</body>`:

```html
<script>window.__BD_ANALYTICS__={"siteId":"...","baseUrl":"...","apiKey":"..."};</script>
```

The `apiKey` there is the publishable token (`BD_PK`), never the secret `BD_API_KEY`. A `<script type="module">` already in the shell reads that config and dynamically imports `@businessdash/sdk/analytics-core` from esm.sh — only when env is configured. DNT + GPC are honoured by the SDK; no cookies are set.

For production you'd probably swap the esm.sh import for a self-hosted bundle, but for a starter, the CDN import keeps the build step at zero.

## Adding a section

Three steps:

1. **Write the renderer** in `src/sections/your-thing.ts`:
   ```ts
   export async function renderYourThing(): Promise<string> { ... }
   ```
2. **Register the route** in `server.ts`'s `sectionHandlers` map:
   ```ts
   "GET /sections/your-thing": () => renderYourThing(),
   ```
3. **Add the placeholder** in `public/index.html`:
   ```html
   <div hx-get="/sections/your-thing" hx-trigger="load" hx-swap="outerHTML"></div>
   ```

That's it. No tsconfig update, no router setup, no component registration.

## Feature parity (BD SDK 0.9.5)

This starter is aligned with the production reference consumer — every surface
below is server-rendered HTML and degrades gracefully when BD env is unset.

| Surface | Route(s) | SDK calls |
| --- | --- | --- |
| **Home sections** | `/` (`hx-get /sections/*`) | `marketing.getPageBundle`, `storefront.listProducts`, `blog.listPosts`, `forms.*` |
| **Forms** | `/forms/:slug`, the contact section | `createFormController` (`@businessdash/sdk/forms`) over `forms.schema`, `forms.uploadFile`, `forms.submit` |
| **Quizzes** | `/quiz`, `/quiz/:slug`, `/quiz-invite/:token` | `createQuizController` (`@businessdash/sdk/forms`) over `quizzes.practice` / `checkPracticeAnswer` / `scorePractice` and `quizzes.withSession(token).invitation` / `startInvitation` / `lockInvitationAnswer` / `submitInvitation` |
| **Storefront** | `/store`, `/store/:id` | `storefront.listProductsWithMeta` (search, category, price, rating and sort, all in the URL; `hx-boost` swaps the list in place), `storefront.listCategories`, `storefront.getProduct`, `storefront.getProductReviews`, `storefront.getProductAddons`, `storefront.getRelatedProducts`. The product page has option photos, option and size buttons, add to cart with the chosen options (`POST /api/bd/cart/add`), save, compare, share, add-ons, reviews, related and recently viewed. | <!-- [bd-line:store] -->
| **Wishlist + compare** | `/store/wishlist`, `/store/compare?ids=a,b` | Saved in the shopper's browser; the compare table loads each product with `storefront.getProduct` | <!-- [bd-line:store] -->
| **Cart** | `/cart` + `hx-post /cart/*` | `cart.forVisitor(token).{get,addItem,updateItem,removeItem,applyCoupon,removeCoupon,clear}` — `bd_cart_visitor` httpOnly cookie; changes return the `#cart-region` fragment and the store bar's count | <!-- [bd-line:store] -->
| **Checkout** | `POST /cart/checkout` → Stripe | `checkout.forVisitor(token).start` (303 redirect) | <!-- [bd-line:store] -->
| **Plans** | `/subscriptions`, `POST /subscriptions/checkout` | `subscriptions.listPlans`, `subscriptions.withSession(token).startCheckout` | <!-- [bd-line:subscriptions] -->
| **Blog** | `/blog`, `/blog/:slug` | `blog.listPosts` (category, tag, paging), `blog.listCategories`, `blog.listTags`, `blog.getPost` (HTML made safe on the server), `blog.withSession(token).{likeStatus,toggleLike,postComment}`, `blog.listComments` — liking and commenting need a signed-in customer | <!-- [bd-line:blog] -->
| **Business reviews** | `/reviews` (`?source=` filters), `hx-get /sections/reviews-more`, `POST /reviews/write` | The bundle's `reviews` (average, count, count per star), `reviews.list({ limit, offset, source })`, `customerPortal(org).withSession(token).submitReview`. The page shows the rating with a bar per star, a platform filter, each review with its photos, Verified and a link to it on Google or Yelp, and more on demand; a signed-in customer writes one with `<bd-review-writer>` (`src/shop/reviews-elements.ts`) and it waits for approval. The rules are `src/shop/reviews.ts`, the same in every BD starter. |
| **News banner + updates** | `hx-get /sections/banner`, `/updates` | `bundle.banner`, `bundle.updates` |
| **Auth + portal** | `/api/bd-auth/*`, `/my-account` (sign-in screen rendered on the server: `src/sign-in.ts`), `POST /account/review`, `POST /account/plan` | `createAuthHandler`, `@businessdash/sdk/sign-in-core` (words, checks, brand colours), `getTenantSession`, `customerPortal(org).withSession(token).{getWork,submitReview}` |
| **Programmatic SEO** | `/services`, `/services/:service/:area` | `parallelPages.listVariants`, `parallelPages.render` |
| **SEO files** | `/sitemap.xml`, `/robots.txt` | proxied from BD; JSON-LD via `@businessdash/sdk/seo` |
| **Revalidation webhook** | `POST /api/bd/revalidate` | `createGenericRevalidateHandler` → busts `src/cache.ts` |

Cart, reviews, and the contact form all work with **zero client JS framework** —
just HTMX attributes (`hx-post` / `hx-get` + `hx-target` + `hx-swap`).

<!-- [bd:store] -->
Every store page is laid out from parts in `src/sections/shop/`, one function
per file returning its HTML, so you can move, restyle or drop one, or build
your own pages from them:

| Page | Parts |
| --- | --- |
| Store | `storeSearch`, `categoryFilter`, `priceFilter`, `ratingFilter`, `clearFilters`, `sortSelect` (with `store-filters.ts` for the URL), `productGrid`, `productCard`, `saveButtons`, `compareBar` |
| Product (`productDetail`) | `productBreadcrumbs`, `productGallery`, `productTitle`, `productPrice`, `variantPicker`, `optionPicker`, `stockNote`, `quantityStepper`, `addToCartButton`, `cartNotice`, `saveButtons`, `shareButton`, `productPolicies`, `productSpecs`, `productAddons`, `productReviews`, `productRail`, `recentlyViewed`, `compareBar` |
| Cart | `cartLine`, `couponForm`, `cartSummary`, `cartActions` |

They're drawn on the server, so the product page arrives whole. What changes
in the browser comes from small custom elements (`src/shop/shop-elements.ts`):
`<bd-product-form>` keeps the price, options, stock, quantity and add to cart
in step with what's chosen, `<bd-gallery>` follows the chosen option's photos,
and `<bd-share>`, `<bd-addon>`, `<bd-save-buttons>`, `<bd-recently-viewed>` and
`<bd-compare-bar>` do one job each. They find the parts by their `data-bd-*`
attributes, so keep those when you change a part's markup. The wishlist and
compare table (`<bd-wishlist>`, `<bd-compare>`) draw themselves, since those
lists live in the shopper's browser.
<!-- [/bd:store] -->

<!-- [bd:blog] -->
The blog's pages are laid out from parts in `src/sections/blog/`: `blogFilters`
and `postCard` for the list; `postMeta`, `postBody` (or `membersOnly`),
`postCta`, `postTags`, `likeButton` and `comments` for a post. Likes and
comments are small custom elements (`src/shop/blog-elements.ts`), given their
data as JSON inside them.
<!-- [/bd:blog] -->

The reviews page is laid out from `src/sections/reviews/`: `ratingSummary`
(the average, a bar per star and the writer), `reviewFilter` (the platform
links) and `reviewCard` (one review).

There is still no bundler: the server builds the custom elements with
`Bun.build` and serves them at `/shop/*.js`.

<!-- [bd:subscriptions] -->
### Plans and members-only pages

`/subscriptions` shows every plan you've published in Business Dash (Store, then Plans) with all its prices: a monthly / yearly switch (a link, `?billing=year`), one-time prices, and a comparison table. Until you publish one it shows sample plans, which can't be bought. The cards are `src/sections/plans.ts`, styled by `public/bd-plans.css`. A button posts to `/subscriptions/checkout`, which signs the customer in first and then sends them to pay.

`/members` is an example of a page only customers with a plan can open. The check is one line on the server (`membersPage` in `src/plans-pages.ts`), and nothing after it is sent to anyone else:

```ts
const access = await checkPaywall(getCookie(req, SESSION_COOKIE), "pro", "/members"); // null instead of "pro" = any plan
if (!access.allowed) return redirect(access.href);
```

For part of a page, send it only when `access.allowed`, and otherwise `paywallNoticeHtml(access)` from `@businessdash/sdk/paywall`: a short notice with a link to the plans. A yes is kept for five minutes and a no is asked again every time, so somebody who has just paid gets in without signing out.
<!-- [/bd:subscriptions] -->

### Environment

| Var | Required | Purpose |
| --- | --- | --- |
| `BD_API_KEY` / `BD_SITE_ID` / `BD_PACKAGE_API_BASE_URL` | for live data | Server-side SDK credentials |
| `BD_PK` | for analytics | Publishable token (`pk_…`) for the page's analytics script; the only key the browser sees |
| `BD_REVALIDATION_SECRET` | for webhook | HMAC secret verifying publish events |
| `BD_AUTH_CALLBACK_URL` | for auth/portal | This server's `/api/bd-auth/callback` URL (register in WorkOS) |
| `BD_CONTACT_FORM` | no | The form the home page's contact section shows. Defaults to `general-inquiry` |
| `BD_QUIZ` | no | The practice quiz at `/quiz`. Unset: a bundled sample |
| `PORT` | no | Defaults to 3000 |

### Schema CLI

```sh
bun run sync-schema     # publish bd.config.ts schema to BD's draft slot
bun run sync-content    # (optional) push a local content tree
bun run print-schema    # print the resolved schema JSON
```

## Why HTMX for BD

HTMX is the closest shape to BD's own philosophy: the data + the business logic live on the server, the rendered output lives on your domain. Most JS frameworks ship a bundle that re-fetches the same data the server already has. HTMX renders once, swaps fragments on interaction, and never ships a JSON-fetcher. For a service business with mostly static content + a few forms, this is the lightest possible architecture.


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

A route in `server.ts` with `getBd()`. An `hx-post` form needs `HX-Redirect`, because htmx swaps a `303` into the page instead of following it to Stripe:

```ts
const bd = getBd()
if (bd && method === 'POST' && pathname === '/give') {
  const form = await req.formData()
  const { url: stripe } = await bd.donations.startCheckout({
    amountCents: Number(form.get('amount')),
    frequency: form.get('monthly') ? 'monthly' : 'one_time',
    donor: { name: String(form.get('name')), email: String(form.get('email')) },
    successUrl: `${url.origin}/give/thanks`,
    cancelUrl: `${url.origin}/give`,
  })
  return req.headers.get('HX-Request')
    ? new Response(null, { headers: { 'HX-Redirect': stripe } })
    : Response.redirect(stripe, 303)
}
// Render the form from (await bd.donations.get()) in the page's section.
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
| `BD_SITE_ID` | Which site this is. |
| `BD_PACKAGE_API_BASE_URL` | BusinessDash's address. `https://businessdash.us` if you leave it out. |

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
