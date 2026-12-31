# BD SDK — Laravel starter

The same generic business site every BD starter renders, built on **Laravel + Blade**. Every page is server-rendered; the browser gets HTML, and the bearer key never leaves PHP.

## Why this one is different

This is the first starter that **cannot use `@businessdash/sdk`**. The SDK is TypeScript, and Laravel is PHP — so instead of wrapping it, this starter talks to the Package API directly.

That turns out to be a small job, because the platform surface is plain REST with a bearer key. The client in `app/Bd/` is roughly 700 lines and covers everything the twelve pages here need. What it deliberately does *not* do is reimplement the parts of the SDK that are genuinely hard:

| Hard part | How this starter avoids porting it |
| --- | --- |
| Analytics beacon | `analytics-core` from esm.sh, one module script in the layout |
| Schema + data-model CLI, and its canonical checksum | `npm run sync-schema` runs the real `bd` CLI against the TypeScript config files |

Forms and quizzes used to be on that list. They're native now: the SDK's form
and quiz engine ported to PHP and drawn by Livewire, checked against the
TypeScript original — see [Forms and quizzes](#forms-and-quizzes).

Node is **not** a runtime dependency. `package.json` exists only so `npx bd` can resolve; `php artisan serve` needs nothing but PHP.

## Setup

```sh
composer install
cp .env.example .env
php artisan key:generate

# Fill BD_SITE_ID, BD_API_KEY (sign-in on /my-account needs nothing more)
php artisan serve
```

Open <http://localhost:8000>. **With no BD credentials at all the site still renders** — every section falls back to local copy and a banner tells you what to set. That is deliberate: a starter you can't run before signing up isn't a starter.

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

## PHP version

PHP **8.3.38, 8.4.29 or 8.5.14**, or later: the 17 December 2026 security
releases. They fix memory corruption in the Apache module (CVE-2026-151113,
CVE-2026-150630). Builds before the 19 November releases have critical holes too,
including remote code execution through the session extension
(CVE-2026-126714, CVE-2026-115560, CVE-2026-129481) and request smuggling in
PHP-FPM (CVE-2026-129289), on top of October's "PHP2Shell" (CVE-2026-109618,
CVE-2026-109619). PHP 8.2's fixes end on
31 December 2026, and 8.1 and older get none, so this starter needs 8.3 or later.

- `composer install` refuses an older PHP (`require.php` in `composer.json`).
- The site checks again when it runs (`App\Support\PhpSecurity`), because a
  server can run an older PHP than the one that installed it: a warning in the
  log once a day, and a banner when `APP_ENV=local`. Never a public banner,
  which would tell attackers.
- It tells BusinessDash the PHP it runs on: every request sends
  `X-BD-Client: laravel/1 php/8.4.29 laravel-framework/12.78.0`, followed by the
  starter version from `businessdash.json`, and nothing else about the app. When a PHP release fixes something serious, your org's
  admins get a security advisory (Developer → Security) listing the sites
  still on an older build, until each one reports a fixed version.
- Check with `php -v` on the server that serves the site, and restart PHP-FPM's
  workers after updating. Some distributions backport the fixes under the old
  version number; if yours does, the warning is a false alarm, so check its
  security advisory.
- Can't update today? php.net says updating is the only complete fix. Its
  stopgap for the session upload-progress path is
  `session.upload_progress.enabled=0` in `php.ini` (or the FPM pool), then a
  restart of every worker; `ini_set()` and `.user.ini` apply too late.

Use 8.4 or later for anything new.

## The shape, file-by-file

```
app/Bd/
  Client.php          transport: bearer, Origin, access gate, query encoding
  Bd.php            app-facing entry: memoised client, tagged cache, fallbacks
  Auth.php            session validation / sign-out / older hosted page
  Webhook.php         HMAC verification for the publish webhook
  BdException.php   BdApiException + BdAccessRejectedException
  Resources/          Storefront Cart Checkout Blog Forms Marketing
                      ParallelPages Portal DataModel Reviews
                      Subscriptions Followers Donations
  Forms/              the form + quiz engine, ported from the SDK (see below)
app/Http/Controllers/ one per surface
app/Livewire/         SignIn, BdForm, BdQuiz
app/Support/Money.php cents vs decimal — see the note below
app/Support/PostHtml.php    a post's HTML rebuilt from an allowlist, reading time, dates
app/Support/CartVisitor.php the cart cookie, and the item count for the store bar
app/Support/Shop.php        the product page's rules (option photos, prices, "from")
config/bd.php       every knob, all server-side
routes/web.php        the pages + the JSON and machine endpoints
resources/views/      layout.blade.php, pages/, components/, livewire/, forms/, quiz/
  components/shop/    the shop's parts, one Blade component each
  components/blog/    the blog's parts
  components/reviews/ the reviews' parts
public/shop/          the shop and blog elements (plain ES modules, no build)
public/bd-*.css       their styles: bd-pages (shared), bd-shop, bd-blog
```

## Feature parity

| Surface | Route(s) | Calls |
| --- | --- | --- |
| **Home sections** | `/` | `marketing.getPageBundle`, `storefront.listProducts`, `blog.listPosts` |
| **Storefront** | `/store`, `/store/{id}` | `storefront.listProductsWithMeta` (search, category, price, rating and sort, all links in the URL), `listCategories`, `getProduct`, `getProductReviews`, `getProductAddons`, `getRelatedProducts`. The product page has option photos, option and size buttons, add to cart with the chosen options (`POST /api/bd/cart/add`), save, compare, share, add-ons, reviews, related and recently viewed. |
| **Wishlist + compare** | `/store/wishlist`, `/store/compare?ids=a,b` | Saved in the shopper's browser; the compare table loads each product with `storefront.getProduct` |
| **Cart** | `/cart` + mutations | `cart.{get,addItem,updateItem,removeItem,applyCoupon,removeCoupon,clear}` — `bd_cart_visitor` httpOnly cookie |
| **Checkout** | `POST /cart/checkout` → Stripe → `/store/order` | `checkout.start` → 303 to `stripeUrl`; back from Stripe, `checkout.get(sessionId)` says whether it's paid |
| **Plans** | `/subscriptions` (`?billing=year`), `POST /subscriptions/{id}/checkout` → Stripe | `subscriptions.plans`, `subscriptions.checkout` (as the signed-in customer). Every way to pay, worked out in `App\Bd\Plans`; sample plans show until you publish your first, and never when BD fails to answer. |
| **Members** | `/members` | `Bd::paywall()`: only customers with a plan get in. See [Pages for paying customers](#pages-for-paying-customers). |
| **Blog** | `/blog`, `/blog/{slug}`, `POST /blog/{slug}/like`, `POST /blog/{slug}/comment` | `blog.listPosts` (category, tag, paging), `listCategories`, `listTags`, `getPost` (HTML made safe on the server), `listComments`, `likeStatus`, `toggleLike`, `postComment` — liking and commenting need a signed-in customer |
| **Business reviews** | `/reviews` (`?source=` filters, `?shown=` shows more), `POST /reviews/write` | The bundle's `reviews` (average, count, count per star), `reviews.list(limit, offset, source)`, `portal.submitReview`. The page shows the rating with a bar per star, a platform filter, each review with its photos, Verified and a link to it on Google or Yelp, and more on demand; a signed-in customer writes one with `<bd-review-writer>` (`public/shop/reviews-elements.js`) and it waits for approval. The rules are `App\Support\Reviews` (tested in `tests/Unit/ReviewsTest.php`), the same as `reviews.ts` in the other BD starters. |
| **Updates** | `/updates` | `bundle.updates` |
| **Programmatic SEO** | `/services`, `/services/{service}/{area}` | `parallelPages.listVariants`, `render` |
| **Auth + portal** | `/my-account` (sign-in screen, a Livewire component: `App\Livewire\SignIn`, words, checks and brand colours in `App\Bd\SignInCore`; `?next=/path` comes back after), `/api/bd-auth/customer/*`, `/api/bd-auth/*` | `auth/customer/*` (password, codes, Google / Apple / GitHub / Discord links — WorkOS underneath), `auth.{me,signOut}`, `portal.{getWork,subscription,cancelSubscription,resumeSubscription,submitReview}`. Signed in, the page shows the customer's plan with Cancel or Keep (left out when they have none and you sell none), their current and past jobs, and a review form on each job. What it says is worked out in `App\Support\CustomerAccount` (tested in `tests/Unit/CustomerAccountTest.php` and `tests/Feature/MyAccountTest.php`); the POSTs are `/my-account/plan` and `/my-account/review`. |
| **Custom database** | `/todos` | `dataModel.listRecords` + `forms.submit` |
| **Newsletter** | `POST /subscribe` | `followers.join` (site action) |
| **SEO / AEO** | `/sitemap.xml`, `/robots.txt`, `/llms.txt` | proxied |
| **Forms** | `/forms/{slug}`, the home page's contact section (`BD_CONTACT_FORM`) | `forms/{slug}` — schema, collection options, uploads, submit (`App\Livewire\BdForm`) |
| **Quizzes** | `/quiz` (`BD_QUIZ`, or a sample), `/quiz/{slug}`, `/quiz-invite/{token}` | `quizzes/{slug}`, `quizzes/invitations/{token}` and their actions (`App\Livewire\BdQuiz`) |
| **Revalidation** | `POST /api/bd/revalidate` | HMAC verify → drop cache tags |

## Forms and quizzes

Forms and quizzes are drawn on this server. `app/Bd/Forms` is the SDK's form
and quiz engine in PHP — conditions, steps, calculations, validation, uploads
and submission; quizzes, their clock and grading — and two Livewire components
draw it: `<livewire:bd-form slug="…" />` and
`<livewire:bd-quiz source="practice" ref="…" />`. They use the SDK's
`bd-form__*` / `bd-quiz__*` classes, styled by `bd-forms.css` and
`public/forms.css`, and Livewire sends each change and button back so the page
updates in place.

- **It's checked against the SDK.** `tests/Fixtures/*-parity.json` are the
  TypeScript engine's answers to the same inputs, and `FormsData.php` its data
  tables; `pnpm gen:native-forms` in BD's `sdk/` writes them. `composer test`
  fails if the PHP drifts. Fix a difference in the PHP, not the fixtures.
- **The secret key stays here.** Uploads and submissions go through this server
  with `BD_API_KEY`; the browser never talks to BD. A picked file is held by
  Livewire until the form is sent, then uploaded to BD and submitted with it.
- **Quiz runs live in the cache.** A practice run (or the sample) is kept for
  3 hours under `bd.quiz.run.*` and found again by the `bd_quiz_run` cookie, so
  a reload picks up where it was. Behind several instances, use a shared cache
  (`redis`). Invitations are read from BD on every page — BD keeps their
  answers and clock.
- **Invitation links.** Set the quiz's invite domain (in BD's quiz builder) to
  this site and BD's invite emails link to `/quiz-invite/<token>`. One that
  needs the invited account sends the visitor to `/my-account?next=…` and back.

## Four things that will bite you

**1. The revalidate webhook needs the RAW body.** `Webhook::verify()` takes `$request->getContent()`. Passing `$request->all()` re-encodes the JSON, which changes key order and whitespace, and the HMAC silently stops matching. The route is CSRF-exempt because it's authenticated by signature, not session.

**2. Money has two shapes.** Product, subscription, and checkout amounts are **integer cents**; cart `unitPrice`/`subtotal` come back **decimal**. `Money::cents()` and `Money::amount()` exist so you pick deliberately — mixing them is a 100× error in either direction. Check which shape a field is before rendering a new one.

**3. Two different session headers.** `auth/me` takes a lowercase `x-bd-session`. The cart and customer-portal routes take `X-BD-Session-Token`. They are not interchangeable, and sending the wrong one reads as "not signed in" rather than as an error.

**4. Tagged cache needs a tag-capable store.** `file` and `database` don't support tags, so the publish webhook falls back to flushing everything. Use `redis` or `memcached` in production.

## The shop's, blog's and reviews' parts

The pages are laid out from parts, one Blade component each, so you can move,
restyle, drop or replace any of them, or lay a page out your own way:

- **Shop** (`resources/views/components/shop/`): `<x-shop.product-detail>`
  lays out the product page from `product-breadcrumbs`, `product-gallery`,
  `product-title`, `product-price`, `variant-picker`, `option-picker`,
  `stock-note`, `quantity-stepper`, `add-to-cart-button`, `cart-notice`,
  `save-buttons`, `share-button`, `product-policies`, `product-specs`,
  `product-addons`, `product-reviews`, `product-rail`, `recently-viewed` and
  `compare-bar`. The store list uses `store-search`, `category-filter`,
  `price-filter`, `rating-filter`, `clear-filters`, `sort-select`,
  `product-grid` and `product-card`; the cart, `cart-line`, `cart-summary`,
  `coupon-form` and `cart-actions`.
- **Blog** (`components/blog/`): `blog-filters` and `post-card` for the list;
  `post-meta`, `post-body`, `members-only`, `post-cta`, `post-tags`,
  `like-button` and `comments` for a post.
- **Reviews** (`components/reviews/`): `rating-summary`, `review-filter` and
  `review-card`.

The product page is drawn on the server as it opens (the first option that
can be bought, nothing else chosen; the rules are `App\Support\Shop`, the
same as `shop.js`). Then small custom elements, the same ones every BD
starter ships, bring the parts to life: `<bd-gallery>` steps through the
photos and follows the chosen option, and `<bd-product-form>` keeps the
option buttons, price, stock, quantity and add to cart current. They find the
parts by their `data-bd-*` attributes, so keep those on anything you restyle.
The save buttons, compare bar, add-ons, share button, recently viewed, the
wishlist and compare pages, and a post's likes and comments are elements too.
They're plain ES modules in `public/shop/`: there is no bundler and no npm at
runtime, and the browser loads them as they are.

Where an element needs server data, the view writes it inside the element as
JSON (`<x-element-data>`). The store list, filters, cart, blog list and post
body are plain Blade and work without JavaScript.

- **CSRF.** The elements send the `<meta name="csrf-token">` from the layout as
  `X-CSRF-Token` on every POST, so the JSON endpoints stay behind Laravel's
  CSRF check.
- **Wishlist and compare** are kept in the shopper's browser (`localStorage`),
  not at BD. The compare page puts its picks in the URL (`?ids=a,b`), so a
  comparison can be shared.
- **Post HTML** is rebuilt from an allowlist by `App\Support\PostHtml::safe()`
  before it reaches the page: unknown tags are dropped, links and images are limited to
  web, mail, phone and same-site addresses, and every attribute is escaped. It is a
  port of the SDK's `safePostHtml`, and `tests/Unit/PostHtmlParityTest.php`
  replays the TypeScript's answers (`tests/Fixtures/post-html-parity.json`) to
  keep it so. Don't print `content` with `{!! !!}` anywhere else.
- **Likes and comments** go out with the customer's `bd_session` cookie as
  `X-BD-Session-Token`. Signed out, the like button and comment box become
  links to `/my-account?next=…`, which comes back to the post.

## The CDN pin

`layout.blade.php` imports the analytics island, and `forms/styles.blade.php` the forms stylesheet, from esm.sh at an **exact version**, not `@latest`. A CDN import has no lockfile: `@latest` would roll this page forward on somebody else's release, with no PR and no way to pin a rollback. Bump it deliberately, and keep it in step with `package.json`.

## Pages for paying customers

One line keeps a route for customers with a plan. Signed out, they sign in and
come back; without the plan, they go to `/subscriptions`:

```php
Route::get('/reports', ReportsController::class)->middleware('paywall:pro'); // the plan's key or id
Route::view('/members', 'pages.members')->middleware('paywall');             // any plan
```

Part of a page, and in your own code:

```blade
@paywall('pro')
    …
@else
    <x-paywall-notice name="pro" />
@endpaywall
```

```php
$access = Bd::paywall('pro');
if (! $access->allowed) return redirect($access->href);
```

BusinessDash decides, and the check runs on this server, so what's kept back
never reaches the browser. A yes is kept in Laravel's cache for five minutes
(the customer's token is hashed in the key). A no is never kept, so someone who
has just paid gets in on the next page. When BusinessDash can't be reached it
stays closed.

## Your logo and beta sign-up

`<x-bd-logo>Your Business</x-bd-logo>` draws the business's logo from the dashboard, or what's inside until there is one. `App\Bd\Access` reads a beta or waitlist (`program`) and applies to it for a signed-in customer (`apply`). Both also answer as JSON under `/api/bd-auth`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## A picture with wrapped text

`<x-bd-wrapped-image src="/oven.jpg" alt="Our oven">…</x-bd-wrapped-image>` wraps text around a picture. In a narrow column, such as a phone, the picture is full width and the text goes under it. It comes in a third, half or full width, on either side.

More in the docs: [Picture with wrapped text](https://businessdash.us/docs/developer/byFeature/wrapped-image).

## What this starter does not do

- **No native chatbot UI.** Front Desk chat is a polling API (`chatbot/messages`, every 3–5s while open). A Blade page can poll it, but the SDK's widget isn't ported. Wire `<bd-chat>` from the CDN, or build it.
- **No typed models.** Responses are PHP arrays; the views use `data_get()` with defaults. Real DTOs would be the natural next step if this graduates from a starter to a package.
- **No shipping / address / coupons-admin surfaces.** The endpoints exist; the client covers what these pages use.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. Your app
reads the giving page, posts the gift, and sends the donor to the Stripe URL it
gets back; BusinessDash records the gift, adds the donor as a contact, notifies
the org and emails the receipt. The full guide, with this starter's code in its
own tab: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

`App\Bd\Resources\Donations`, reached through `Bd::client()`:

```php
Route::get('/give', fn () => view('give', ['page' => Bd::client()?->donations()->page()]));

Route::post('/give', function (Request $request) {
    $checkout = Bd::client()->donations()->startCheckout([
        'amountCents' => (int) $request->input('amount'),
        'frequency' => $request->boolean('monthly') ? 'monthly' : 'one_time',
        'coverFees' => $request->boolean('coverFees'),
        'donor' => ['name' => $request->input('name'), 'email' => $request->input('email')],
        'successUrl' => url('/give/thanks'),
        'cancelUrl' => url('/give'),
    ]);
    return redirect()->away($checkout['url'], 303);
});
// Cover-fees label: Donations::coverFeeCents(2500, $page['coverFee'])
```

Print `taxStatement` with `{{ }}` (escaped), never `{!! !!}`.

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

```php
$dataModel = $client->dataModel($siteId);

$page = $dataModel->listRecords('projects');
$everything = $dataModel->listAllRecords('projects');
```

Record **writes** go through the CLI/seed file above rather than this client:
they are batched and keyed on row identity (`universalIdentifier`), which is
what makes a re-run update the row rather than create a second one.
