# BD SDK — Phoenix starter

The same generic business site every BD starter renders, built on **Phoenix + Elixir**. Every page is server-rendered; the browser gets HTML, and the bearer key never leaves the BEAM.

## Why this one exists

Phoenix is the second starter that **cannot use `@businessdash/sdk`** — the SDK is TypeScript. `lib/bd_starter/bd/` is a ~600-line client that talks to the Package API directly, which turns out to be a small job: the surface is plain REST with a bearer key.

But unlike the Laravel starter, Phoenix isn't just a translation. It does one thing none of the JS starters can.

## The thing that makes this worth having

**The entire BD real-time surface is polling.** There is no SSE and no WebSocket anywhere in the Package API. The SDK's own guidance is `chatbot/messages` every **3–5 seconds** while a widget is open, and `chatbot/availability` every **20–30 seconds**.

In a browser-rendered starter that cost is *per tab*. Ten people watching a conversation is ten browsers independently hitting BD every few seconds, and the org pays for every one.

Here, `BdStarter.Bd.ChatSession` is one GenServer per conversation. It polls once and broadcasts deltas over `Phoenix.PubSub` to every attached LiveView. **N viewers collapse to 1 upstream request.** Open `/chat` in two tabs and watch both update from a single poll.

The same shape applies to the revalidation webhook: instead of busting a local cache map, a publish becomes a cluster-wide PubSub broadcast that drops the named tags on every node.

## Setup

```sh
mix deps.get
cp .env.example .env
# Fill BD_SITE_ID, BD_API_KEY (sign-in on /my-account needs nothing more)

mix phx.server
```

In dev, `config/runtime.exs` reads `.env` and then `.env.local`; anything already set in your shell wins. A release reads only the real environment.

Open <http://localhost:4000>. **With no BD credentials at all the site still renders** — every section falls back to local copy and a banner tells you what to set. A starter you can't run before signing up isn't a starter.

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

Node is **not** a runtime dependency — Phoenix ships a standalone esbuild binary. `package.json` exists only so `npx bd` resolves.

## The shape, file-by-file

```
lib/bd_starter/bd/
  client.ex          transport: bearer, Origin, access gate, query encoding;
                     sends X-BD-Client (Elixir, OTP, Phoenix and starter versions) so
                     BD can send your admins security advisories
  cache.ex           ETS + tag index; purge broadcasts on PubSub
  auth.ex            session validation / sign-out / older hosted page
  webhook.ex         HMAC verification for the publish webhook
  chat_session.ex    ONE poller per conversation, fanned out over PubSub
lib/bd_starter/forms/  the form + quiz engine, ported from the SDK (see below)
  resources/         storefront cart checkout blog forms marketing
                     parallel_pages portal data_model reviews
                     subscriptions followers donations
lib/bd_starter/bd.ex     app-facing entry: cache tags + fallbacks
lib/bd_starter/shop.ex   the product page's rules (option photos, prices, "from")
lib/bd_starter_web/
  plugs/cache_body_reader.ex the raw-body stash (see below)
  live/chat_live.ex          Front Desk chat
  live/form_live.ex          a form   ┐ LiveViews embedded in dead pages,
  live/quiz_live.ex          a quiz   │ drawn by the forms engine
  live/sign_in_live.ex       sign-in  ┘
  components/form_components.ex  a form's fields, in the SDK's bd-* classes
  components/shop_components.ex     the store bar, stars, an element's data as JSON
  components/product_components.ex  the product page's parts, and product_detail/1
  components/store_components.ex    the store list's and the cart's parts
  components/blog_components.ex     the blog's parts
  components/review_components.ex   the reviews' parts
  post_html.ex               a post's HTML rebuilt from an allowlist, reading time, dates
  cart_visitor.ex            the cart cookie, and the item count for the store bar
  controllers/               one per surface, all dead views
priv/static/shop/            the shop and blog elements (plain ES modules, no build)
priv/static/bd-*.css         their styles: bd-pages (shared), bd-shop, bd-blog
```

## Feature parity

| Surface | Route(s) | Calls |
| --- | --- | --- |
| **Home sections** | `/` | `marketing.page_bundle`, `storefront.list`, `blog.list` |
| **Storefront** | `/store`, `/store/:id` | `storefront.grid` (search, category, price, rating and sort, all links in the URL), `categories`, `get`, `reviews`, `addons`, `related`. The product page has option photos, option and size buttons, add to cart with the chosen options (`POST /api/bd/cart/add`), save, compare, share, add-ons, reviews, related and recently viewed. |
| **Wishlist + compare** | `/store/wishlist`, `/store/compare?ids=a,b` | Saved in the shopper's browser; the compare table loads each product with `storefront.get` |
| **Cart** | `/cart` + mutations | `cart.*` — `bd_cart_visitor` httpOnly cookie |
| **Checkout** | `POST /cart/checkout` → Stripe → `/store/order` | `checkout.start` → 303 to `stripeUrl`; back from Stripe, `checkout.get` says whether it's paid |
| **Plans** | `/subscriptions` (`?billing=year`), `POST /subscriptions/:id/checkout` → Stripe | `subscriptions.plans`, `checkout` (as the signed-in customer). Every way to pay, worked out in `BdStarter.Bd.Plans`; sample plans show until you publish your first, and never when BD fails to answer. |
| **Members** | `/members` | `Bd.paywall/3`: only customers with a plan get in. See [Pages for paying customers](#pages-for-paying-customers). |
| **Blog** | `/blog`, `/blog/:slug`, `POST /blog/:slug/like`, `POST /blog/:slug/comment` | `blog.list` (category, tag, paging), `categories`, `tags`, `get` (HTML made safe on the server), `comments`, `like_status`, `toggle_like`, `post_comment` — liking and commenting need a signed-in customer |
| **Business reviews** | `/reviews` (`?source=` filters, `?shown=` shows more), `POST /reviews/write` | The bundle's `reviews` (average, count, count per star), `reviews.list` (limit, offset, source), `portal.submit_review`. The page shows the rating with a bar per star, a platform filter, each review with its photos, Verified and a link to it on Google or Yelp, and more on demand; a signed-in customer writes one with `<bd-review-writer>` (`priv/static/shop/reviews-elements.js`) and it waits for approval. The rules are `BdStarter.Reviews` (tested in `test/reviews_test.exs`), the same as `reviews.ts` in the other BD starters. |
| **Programmatic SEO** | `/services`, `/services/:service/:area` | `parallel_pages.variants`, `render` |
| **Auth + portal** | `/my-account` (sign-in screen, a LiveView: `SignInLive`, words, checks and brand colours in `BdStarter.Bd.SignInCore`), `/my-account/session`, `/api/bd-auth/customer/*`, `/api/bd-auth/*` | `auth/customer/*` (password, codes, Google / Apple / GitHub / Discord links — WorkOS underneath), `auth.*`, `portal.{work,subscription,cancel_subscription,resume_subscription,submit_review}`. Signed in, the page shows the customer's plan with Cancel or Keep (left out when they have none and you sell none), their current and past jobs, and a review form on each job. What it says is worked out in `BdStarter.CustomerAccount` (tested in `test/customer_account_test.exs` and `test/my_account_test.exs`); the POSTs are `/my-account/plan` and `/my-account/review`. |
| **Custom database** | `/todos` | `data_model.list` + `forms.submit` |
| **Front Desk chat** | `/chat` (LiveView) | `chatbot/messages` via one shared poller |
| **Forms** | `/forms/:slug`, the home page's contact section (`BD_CONTACT_FORM`) | `forms/{slug}` — schema, collection options, uploads, submit (`BdStarterWeb.FormLive`) |
| **Quizzes** | `/quiz` (`BD_QUIZ`, or a sample), `/quiz/:slug`, `/quiz-invite/:token` | `quizzes/{slug}`, `quizzes/invitations/{token}` and their actions (`BdStarterWeb.QuizLive`) |
| **SEO / AEO** | `/sitemap.xml`, `/robots.txt`, `/llms.txt` | proxied |
| **Revalidation** | `POST /api/bd/revalidate` | HMAC verify → PubSub purge |

## Forms and quizzes

Forms and quizzes are drawn on this server. `lib/bd_starter/forms/` is the
SDK's form and quiz engine in Elixir — conditions, steps, calculations,
validation, uploads and submission; quizzes, their clock and grading — and two
LiveViews draw it, embedded in ordinary pages:
`live_render(@conn, BdStarterWeb.FormLive, session: %{"slug" => "…"})` and
`BdStarterWeb.QuizLive` (see `FormPageController`). They use the SDK's
`bd-form__*` / `bd-quiz__*` classes, styled by `bd-forms.css` and
`priv/static/forms.css`, and each change and button goes back over the socket
so the page updates in place.

- **It's checked against the SDK.** `test/fixtures/*-parity.json` are the
  TypeScript engine's answers to the same inputs, and `forms_data.ex` its data
  tables; `pnpm gen:native-forms` in BD's `sdk/` writes them. `mix test` fails
  if the Elixir drifts. Fix a difference in the Elixir, not the fixtures.
- **The secret key stays here.** Uploads and submissions go through this server
  with `BD_API_KEY`; the browser never talks to BD. A picked file uploads to
  this server at once and waits in a temporary file until the form is sent,
  then goes to BD with it.
- **A timed quiz runs out on the server.** `QuizLive` ticks once a second while
  the clock runs, and submits at zero even if the taker stopped clicking.
- **Invitation links.** Set the quiz's invite domain (in BD's quiz builder) to
  this site and BD's invite emails link to `/quiz-invite/<token>`. One that
  needs the invited account sends the visitor to `/my-account?next=…` and back.

## Five things that will bite you

**1. The webhook needs the RAW body.** `Plug.Parsers` reads the body stream to exhaustion, and re-encoding the decoded map produces different bytes — different key order, different whitespace — so the HMAC never matches. It fails looking *exactly* like a wrong secret. `Plugs.CacheBodyReader` stashes the raw payload for that one path; it's wired via `body_reader:` in `endpoint.ex`. This is the single most common way a Phoenix webhook integration fails.

**2. A quiz run lives in one node's memory.** A practice run (or the sample) is kept for 3 hours in an ETS table (`BdStarter.Forms.QuizRuns`) and found again by the `bd_quiz_run` cookie, so a reload picks up where it was. Behind several nodes without sticky sessions, a reload can land on a node that never saw the run and start over. Invitations don't have this problem: BD keeps their answers and clock, and they're read from BD on every page.

**3. Money has two shapes.** Product, subscription, and checkout amounts are **integer cents**; cart `unitPrice`/`subtotal` arrive **decimal**. `Money.cents/2` and `Money.amount/2` exist so you pick deliberately — mixing them is a 100× error in either direction.

**4. Two different session headers.** `auth/me` takes a lowercase `x-bd-session`. Cart and customer-portal routes take `X-BD-Session-Token`. Not interchangeable, and the wrong one reads as "signed out" rather than as an error.

**5. The access gate answers reads with HTTP 200.** A lapsed plan returns `{"available": false, …}` in the *body*, not a 4xx — so a client that only matches on status renders a silently empty page. `Client.handle/1` checks the body clause first, deliberately above the status clause.

## The shop's, blog's and reviews' parts

The pages are laid out from parts, one function component each, so you can
move, restyle, drop or replace any of them, or lay a page out your own way:

- **Product page** (`BdStarterWeb.ProductComponents`): `<.product_detail>`
  lays it out from `product_breadcrumbs`, `product_gallery`, `product_title`,
  `product_price`, `variant_picker`, `option_picker`, `stock_note`,
  `quantity_stepper`, `add_to_cart_button`, `cart_notice`, `save_buttons`,
  `share_button`, `product_policies`, `product_specs`, `product_addons`,
  `product_reviews`, `product_rail`, `recently_viewed` and `compare_bar`.
- **Store list and cart** (`BdStarterWeb.StoreComponents`): `store_search`,
  `category_filter`, `price_filter`, `rating_filter`, `clear_filters`,
  `sort_select`, `product_grid` and `product_card`; `cart_line`,
  `cart_summary`, `coupon_form` and `cart_actions`.
- **Blog** (`BdStarterWeb.BlogComponents`): `blog_filters` and `post_card` for
  the list; `post_meta`, `post_body`, `members_only`, `post_cta`,
  `post_tags`, `like_button` and `comments` for a post.
- **Reviews** (`BdStarterWeb.ReviewComponents`): `rating_summary`,
  `review_filter` and `review_card`.

The product page is drawn on the server as it opens (the first option that
can be bought, nothing else chosen; the rules are `BdStarter.Shop`, the same
as `shop.js`, and `test/shop_test.exs` replays the TypeScript's answers to
keep them so). Then small custom elements, the same ones every BD starter
ships, bring the parts to life: `<bd-gallery>` steps through the photos and
follows the chosen option, and `<bd-product-form>` keeps the option buttons,
price, stock, quantity and add to cart current. They find the parts by their
`data-bd-*` attributes, so keep those on anything you restyle. The save
buttons, compare bar, add-ons, share button, recently viewed, the wishlist
and compare pages, and a post's likes and comments are elements too. They're
plain ES modules in `priv/static/shop/`; esbuild doesn't touch them, and the
browser loads them as they are.

Where an element needs server data, the template writes it inside the
element as JSON (`<.element_data>`). The store list, filters, cart, blog list
and post body are plain HEEx and work without JavaScript. A page asks for the styles and modules through its assigns:
`store_nav: true` for the store bar, `blog: :list` or `blog: :post`.

- **CSRF.** The JSON POSTs go through the `:page_json` pipeline, which keeps the
  session and `protect_from_forgery`. The elements send the root layout's
  `<meta name="csrf-token">` as `X-CSRF-Token`.
- **Wishlist and compare** are kept in the shopper's browser (`localStorage`),
  not at BD. The compare page puts its picks in the URL (`?ids=a,b`), so a
  comparison can be shared.
- **Post HTML** is rebuilt from an allowlist by `BdStarterWeb.PostHtml.safe/1`
  before it reaches the page: unknown tags are dropped, links and images are
  limited to web, mail, phone and same-site addresses, and every attribute is
  escaped. It is a port of the SDK's `safePostHtml`, and
  `test/post_html_test.exs` replays the TypeScript's answers
  (`test/fixtures/post-html-parity.json`) to keep it so. Don't pass `content`
  to `raw/1` anywhere else.
- **Likes and comments** go out with the customer's `bd_session` cookie as
  `X-BD-Session-Token`. Signed out, the like button and comment box become
  links to `/my-account?next=…`, which comes back to the post.

## The CDN pin

`root.html.heex` links the SDK's forms stylesheet (`bd-forms.css`) from esm.sh at an **exact version**, not `@latest`. A CDN import has no lockfile: `@latest` would roll this page forward on somebody else's release, with no PR and no way to pin a rollback. Bump it deliberately, in step with `package.json`.

## Pages for paying customers

One line keeps a page for customers with a plan, in a controller or a router
pipeline. Signed out, they sign in and come back; without the plan, they go to
`/subscriptions`:

```elixir
plug BdStarterWeb.Plugs.Paywall, "pro"   # the plan's key or id
plug BdStarterWeb.Plugs.Paywall          # any plan
```

Part of a page: pass `access: Bd.paywall(conn, "pro")` to the template, then

```heex
<.paywall access={@access}>What they paid for</.paywall>
```

In a LiveView, pass the customer's session token instead of the `conn`.

BusinessDash decides, and the check runs on this server, so what's kept back
never reaches the browser. A yes is kept in memory for five minutes, on each
node. A no is never kept, so someone who has just paid gets in on the next page.
When BusinessDash can't be reached it stays closed.

## Your logo and beta sign-up

`<.bd_logo>Your Business</.bd_logo>` draws the business's logo from the dashboard, or what's inside until there is one. `BdStarter.Bd.Access` reads a beta or waitlist (`program/3`) and applies to it for a signed-in customer (`apply_for/4`). Both also answer as JSON under `/api/bd-auth`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## A picture with wrapped text

`<.bd_wrapped_image src="/oven.jpg" alt="Our oven">…</.bd_wrapped_image>` wraps text around a picture. In a narrow column, such as a phone, the picture is full width and the text goes under it. It comes in a third, half or full width, on either side.

More in the docs: [Picture with wrapped text](https://businessdash.us/docs/developer/byFeature/wrapped-image).

## What this starter does not do

- **No typed structs.** Responses are maps with string keys. Real structs would be the natural next step if this graduates from a starter to a Hex package.
- **No shipping / address / coupons-admin surfaces.** The endpoints exist; the client covers what these pages use.
- **`/chat` assumes a session already exists.** Minting one (`chatbot/session`) and the human-handoff queue are wired in the API but not in this UI.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. Your app
reads the giving page, posts the gift, and sends the donor to the Stripe URL it
gets back; BusinessDash records the gift, adds the donor as a contact, notifies
the org and emails the receipt. The full guide, with this starter's code in its
own tab: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

`BdStarter.Bd.Resources.Donations`; like every resource here it returns
`{:ok, body}` or `{:error, reason}` and never raises:

```elixir
alias BdStarter.Bd.Resources.Donations

{:ok, page} = Donations.page(BdStarter.Bd.client())

{:ok, %{"url" => checkout_url}} =
  Donations.start_checkout(BdStarter.Bd.client(), %{
    "amountCents" => 2500,
    "frequency" => "monthly",
    "coverFees" => true,
    "donor" => %{"name" => name, "email" => email},
    "successUrl" => url(~p"/give/thanks"),
    "cancelUrl" => url(~p"/give")
  })

conn |> put_status(303) |> redirect(external: checkout_url)
# Cover-fees label: Donations.cover_fee_cents(2500, page["coverFee"])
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

```elixir
alias BdStarter.Bd.Resources.DataModel

{:ok, page} = DataModel.list(client, site_id, "projects")
{:ok, everything} = DataModel.all(client, site_id, "projects")
```

Record **writes** go through the CLI/seed file above rather than this client:
they are batched and keyed on row identity (`universalIdentifier`), which is
what makes a re-run update the row rather than create a second one.
