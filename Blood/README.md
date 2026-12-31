# BD SDK: Blood starter

> **Experimental.** [Blood](https://github.com/anomalyco/blood) is a young language: it is before 1.0 and its rules change between releases, so this starter pins its compiler to 0.0.27 (`workspace.blood` and the `Dockerfile`). Blood's own encryption code has not been checked by outside experts, and neither has its HTTP server. The development server uses Blood's TLS (`tls.Unaudited`) and says so when it starts. The Docker image uses OpenSSL 3 for its calls to Business Dash instead. Blood's own code still does the hashing for webhook signatures and sign-in. For a business that depends on its site today, pick one of the other starters.

The same generic business site every BD starter renders, as one small native program. Every page is drawn on the server; the browser gets HTML, and the secret key never leaves the process. There is no framework here: just Blood's own `http`, `html` and `regex` packages.

## Setup

Install Blood 0.0.27 from its [releases page](https://github.com/anomalyco/blood/releases/tag/v0.0.27), then:

```sh
cp .env.example .env
# Fill BD_SITE_ID and BD_API_KEY

blood run
```

Open <http://localhost:8080>. **With no BD credentials at all the site still renders**: every section falls back to local copy and a banner says what to set.

**A value already set in your shell wins over `.env`.** The server reads its real environment first and `.env` only for what is missing there. If the site shows another business's data, look for an old value with `env | grep -o '^BD_[A-Z_]*'` and `unset` it. An empty value counts as missing. `PORT` (default 8080) is read from the real environment only.

For the schema and custom database:

```sh
npm install                          # dev-only, for the CLI
npm run sync-schema                  # push bd.config.ts to BD's draft slot
npm run sync-data-model -- --dry-run # show what would change
npm run sync-data-model              # push the todos data model (+ generated form)
npm run seed                         # upsert the rows in ./bd-records
npm run view-data-model              # what's LIVE in BD right now
```

The CLI is Node, and it is the only part of this starter that needs Node.

### Production

```sh
docker build -t my-site .
docker run -p 8080:8080 --env-file .env my-site
```

- **Set `BD_SITE_ORIGIN`** to the site's public address. It is sent to BD and used to refuse posts from other sites.
- **Put a proxy that speaks HTTPS in front** (Caddy, nginx, or your host's load balancer). This program serves plain HTTP. Have the proxy set `X-Forwarded-Proto`, which is what marks the cookies `Secure`, and don't let visitors reach the program around it.
- **The production program is Linux only**, because Blood's OpenSSL package is. It is `server/main.blood`, a package of its own, so a Mac can still build and test the site without OpenSSL. It shares every line of the site with the development server.
- Without Docker, on Linux with Clang 16 or newer and OpenSSL 3's development files: `blood build bdserver.main -o site`. Run it from this folder: it reads `Public/` and `Resources/`.

## The shape, file by file

```
main.blood               the development server (this computer only)
server/main.blood        the production server (Linux, OpenSSL)
package.blood            what it depends on, and what each may touch
workspace.blood          the two packages, and the pinned compiler
bd/                      Business Dash
  client.blood           transport: the key, Origin, the access gate
  site.blood             the settings, and a cache cleared by tag
  resources.blood        store, cart, checkout, blog, pages, custom database
  portal.blood           the signed-in customer
  plans.blood            the plans page: prices, sample plans, the comparison
  paywall.blood          who may see what's kept for paying customers
  branding.blood         the business's logos, kept by the cache
  access.blood           beta sign-up: a program, and applying to it
  chat.blood             the chat: config, messages, a person
  forms.blood            a form's schema, options, uploads, submit
  quizzes.blood          practice quizzes and invitations
  scheduling.blood       booking
  donations.blood        giving page, checkout, monthly gifts
  shop.blood             the product page's rules: photos, options, prices
  reviews.blood          the reviews' rules: breakdown, safe links, checks
  post_html.blood        a post's HTML rebuilt from an allowlist
  post_forms.blood       where a post's forms go
  money.blood            cents vs decimal
  webhook.blood          HMAC verification
  seo.blood              the head tags
  endpoints_generated.blood  every other call, generated (`bd.api`)
forms/                   the forms and quiz engine, no pages in it
web/                     the pages
  server.blood           every route in one place, and the server
  layout.blood           the page around every page, and the logo
  access.blood           beta sign-up and the logos, as JSON
  store, cart, blog, reviews, pages, account   one file per surface
  plans.blood            the plans, their checkout, the paywall, /members
  give*.blood            /give, and a donor's monthly gifts
  book*.blood            /book, and one booking
  zone.blood             times in the visitor's time zone
  chat.blood             /chat, and the panel on every page
  dashboard.blood        the signed-in account: plan, jobs, job reviews
  sign_in*.blood         the sign-in screen
  form*.blood            a form drawn and posted
  quiz*.blood            a quiz drawn, posted and timed
  desk.blood             files and quiz runs held in memory
  settings.blood         reads the environment and .env
core/                    JSON, text and number helpers
Resources/Forms/         the sample form + quiz shown until BD is connected
Public/shop/             the shop, blog, review and form elements, plain ES modules
Public/bd-*.css          their styles
tests/                   `blood test`
```

`*_generated.blood` files are written by BD's `sdk/`. Don't edit them here.

## Feature parity

| Surface | Route(s) | Calls |
| --- | --- | --- |
| **Home sections** | `/` | `bd.page_bundle`, `bd.products` |
| **Storefront** | `/store` (`?q`, `?category`, `?priceMin`, `?priceMax`, `?rating`, `?sort`), `/store/:id` | `bd.product_grid`, `bd.store_categories`, `bd.product`, `bd.product_reviews`, `bd.product_addons`, `bd.related_products` |
| **Wishlist + compare** | `/store/wishlist`, `/store/compare?ids=a,b` | `bd.product`, `bd.product_reviews`; the lists live in the browser |
| **Cart** | `/cart` + form posts, `POST /api/bd/cart/add` (JSON) | `bd.cart`, `bd.cart_add`, `bd.cart_clear`; `bd_cart_visitor` cookie |
| **Checkout** | `POST /cart/checkout`, back to `/store/order` | `bd.checkout_start`, then a redirect to `stripeUrl`; `bd.checkout_status` |
| **Plans** | `/subscriptions` (`?billing=year`), `POST /subscriptions/:id/checkout`, then a redirect to `stripeUrl` | `bd.subscriptions`, `bd.plan_checkout_start` (as the signed-in customer). Every way to pay, worked out in `bd/plans.blood`; sample plans show until you publish your first, and never when Business Dash fails to answer |
| **Members** | `/members` | `bd.paywall`. Only customers with a plan get in: see [Pages for paying customers](#pages-for-paying-customers) |
| **Blog** | `/blog` (`?category`, `?tag`, `?cursor`), `/blog/:slug`, its `like` and `comment` posts | `bd.posts`, `bd.post_by_slug`, `bd.blog_categories`, `bd.blog_tags`, `bd.comments`, `bd.like_status`, `bd.toggle_like`, `bd.post_comment`, and `bd.form_schema` for each form in the post |
| **Business reviews** | `/reviews` (`?source=`, `?shown=`), `POST /reviews/write` | The bundle's `reviews`, `bd.review_page`, `Portal.submit_review` |
| **Programmatic SEO** | `/services`, `/services/:service/:area` | `bd.parallel_variants`, `bd.render_parallel_page` |
| **Custom database** | `/todos` | `bd.all_records` |
| **Sign-in + account** | `/my-account` (`?next=/path` comes back after): sign-in, then the customer's plan (cancel or keep it), current and past jobs, and a review form on each; `/api/bd-auth/customer/*`, `/api/bd-auth/sign-out`, `/api/bd-auth/delete-account` | `auth/customer/*` (password, codes, Google / Apple / GitHub / Discord), `bd.auth_me`, `Portal.work`, `Portal.subscription`, `Portal.submit_review`, `bd.delete_customer_account`; `bd_session` cookie |
| **SEO / AEO** | `/sitemap.xml`, `/robots.txt`, `/llms.txt` | `bd.document` |
| **Forms** | `/forms/:slug`, the home page's contact section (`BD_CONTACT_FORM`) | `bd.form_schema`, `bd.form_options`, `bd.form_slots`, `bd.form_upload`, `bd.form_submit` |
| **Quizzes** | `/quiz` (`BD_QUIZ`, or a sample), `/quiz/:slug`, `/quiz-invite/:token`, `/quiz-timer/:run` | `bd.quiz_read`, `bd.quiz_start`, `bd.quiz_draft`, `bd.quiz_check`, `bd.quiz_finish` |
| **Giving** | `/give`, `/give/fee`, `/give/thanks`, `/give/manage` | `bd.donations.page`, `.start_checkout`, `.recurring`, `.pause`, `.resume`, `.change_amount`, `.end`, `.request_manage_link`; `bd_donor` cookie |
| **Booking** | `/book`, `/book/:slug` (`?week`, `?tz`, `?at`), `/book/manage` | `bd.scheduling.event_types`, `.event_type`, `.slots`, `.book`, `.booking`, `.reschedule`, `.cancel`; `bd_booking` cookie |
| **Chat** | A panel on every page, `/chat`, `/chat/messages`, `/chat/panel` | `bd.chat_config`, `bd.chat_availability`, `bd.chat_start`, `Chat.messages`, `.say`, `.reply`, `.keep_reply`, `.request_human`; `bd_chat` cookie |
| **Logo** | The header of every page; `GET /api/bd-auth/branding` (JSON, for the SDK's `<bd-logo>`) | `bd.api.site_branding` through `bd.branding`, kept under `bd:marketing` |
| **Beta sign-up** | `GET` and `POST /api/bd-auth/access/:program` (JSON, for the SDK's `createBetaSignup`) | `bd.access.program`, `bd.access.apply_for`; `bd_session` cookie |
| **Revalidation** | `POST /api/bd/revalidate` | HMAC check, then clears cache tags |

Every call takes the client first. In a page, `bd.read` finds the client, keeps the answer and falls back when BD isn't connected:

```blood
let found = bd.read("plans", ["bd:subscriptions"], { c => bd.heard(try bd.subscriptions(c)) }) ?? .Null
```

## Forms and quizzes

The full engine is here, written in Blood: conditions, steps, repeating rows, calculations and formulas, units, validation, uploads and submission; quizzes, their clock, feedback and grading. `forms/` holds the rules. `web/form*.blood` and `web/quiz*.blood` turn their state into HTML with the SDK's `bd-form__*` and `bd-quiz__*` classes, and htmx posts each change back so the page updates in place. Without JavaScript they're plain form posts.

- **Forms in blog posts.** A form the author put in a post is drawn right there, and what it sends has `blog:<post slug>` as its source. A form that's turned off or deleted is left out and the text reads on. One inside a quote or a list stays a link. `bd/post_forms.blood` finds them, and `blood test` replays the SDK's `post-forms-parity.json`.
- **It answers like the TypeScript engine.** BD's `sdk/` runs a set of inputs through the TypeScript engine and writes the answers to `tests/fixtures/`. `blood test` replays every one and checks that none was skipped.
- **The secret key stays here.** Uploads and submissions go through this server; the browser never talks to BD.
- **Quiz runs and picked files live in this process.** A practice run is kept in memory for 3 hours and found again by the `bd_quiz_run` cookie, and a timed quiz submits itself at zero even if the tab was closed. Restarting the server ends them. Behind several instances, pin each visitor to one (sticky sessions). Invitations are read from BD on every page, because BD keeps their answers and clock.
- **Invitation links.** Set the quiz's invite domain (in BD's quiz builder) to this site and BD's invite emails link to `/quiz-invite/<token>`. One that needs the invited account sends the visitor to `/my-account?next=…` and back.
- **Card fields show what is asked for, and take nothing.** A card needs Stripe's own fields in the page, so `credit_card` draws the amount and a note, as the SDK's own form does. To take cards, replace `card` in `web/form_inputs.blood`.
- **Booking times follow the visitor.** `Public/shop/form-elements.js` shows each open time in the browser's time zone and sends its name with the form. Without JavaScript the times are in this server's time zone, and say so.

## Booking and chat

Both are drawn on the server and work without JavaScript. The key needs `marketing:read` to list times and `chatbot:read` plus `chatbot:chat` for the chat.

- **Times are in the visitor's time zone.** `Public/shop/booking.js` tells the server which one the browser is in; without JavaScript there's a menu. The server reads the zones from `/usr/share/zoneinfo`, which the Docker image has. A server without it shows UTC.
- **A time somebody else just took** brings the form back with other times and everything the visitor typed.
- **"Requested" isn't "booked".** An event that needs approval says so until you accept it.
- **`/book/manage`** opens right after a booking. To link to it from your own email, add the three tokens `bd.scheduling.book` returns: `/book/manage?manage=…&reschedule=…&cancel=…`. They move into an HttpOnly cookie and leave the address.
- **The chat starts with the first message**, not when the page opens. The chat's settings include your assistant's private instructions, so `web/chat.blood` keeps only three facts from them. Don't print the rest.
- **The panel shows only when Business Dash returns the chat's settings.** Set `p.chat = false` to leave it off a page.

## The shop's, blog's and reviews' parts

The pages are laid out from small functions that return `html.Html`, one per part, in `web/store.blood`, `web/cart.blood`, `web/blog.blood` and `web/reviews.blood`. Move, restyle, drop or replace any of them.

Then small custom elements, the same ones every BD starter ships, bring the parts to life: `<bd-gallery>` follows the chosen option, and `<bd-product-form>` keeps the price, stock, quantity and add to cart current. They find the parts by their `data-bd-*` attributes, so keep those on anything you restyle. They're plain ES modules in `Public/shop/`, with no bundler. The store list, filters, cart, blog list and post body work without JavaScript.

- **`html"…"` escapes every value** you put in it. `made(…)` prints text as HTML without escaping it, so give it only constants and what `post_html.safe` returns.
- **Post HTML** is rebuilt from an allowlist by `post_html.safe` before it reaches the page. `blood test` replays the TypeScript's answers to keep it the same.
- **Posts from other sites are refused.** The JSON endpoints take JSON only and check the browser's `Origin`; so do the forms. The cookies are HttpOnly and SameSite=Lax. Keep these checks on any new endpoint that acts with the visitor's cookies.
- **Wishlist and compare** are kept in the shopper's browser, not at BD.
- **Likes and comments** go out with the customer's session. Signed out, they become links to `/my-account?next=…`, which comes back to the post.

## Your logo and beta sign-up

`logo("company", "Your Business")` draws the business's logo from the dashboard, or the text until there is one. `bd.access` reads a beta or waitlist (`program`) and applies to it for a signed-in customer (`apply_for`). Both also answer as JSON under `/api/bd-auth`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## Pages for paying customers

Make this a page's first line and only customers with that plan see it. Signed out, they sign in and come back; without the plan, they go to `/subscriptions`:

```blood
if paywall(req, "pro") is .Some(no) { return no }   // the plan's key or id
if paywall(req, "") is .Some(no) { return no }      // any plan
```

Send such a page with `private_page`, so no browser or proxy keeps it. For part of a page:

```blood
let access = bd.paywall(cookie(req, SESSION_COOKIE), "pro")
${if access.allowed { reports() } else { paywall_notice(req, access) }}
```

Business Dash decides, and the check runs on this server. A yes is kept in this process's memory for five minutes. A no is never kept, so someone who has just paid gets in on the next page. When Business Dash can't be reached it stays closed.

## Six things that will bite you

**1. A trap stops the whole server.** Blood ends the program when a number overflows or an index is out of range. Anything from outside goes through `get`, `get_view` and checked math, never `list[i]` on a number a visitor sent. `blood test` and `tests/slow_and_hostile.py` throw broken input at every route; add your new ones.

**2. `html"…"` leaves things out without a word.** A value inside `<select>` or `<svg>`, or a tag inside `<noscript>`, is dropped, and sometimes the whole template with it. Use `with_options` for a menu and `made` with a constant for the rest. If a part of a page is missing, change that template to `html.strict"…"?` and it tells you why.

**3. Never wait on the reading thread.** Blood's server reads every connection on one thread. Routes here run on a pool of 48 workers (`web/server.blood`), so a slow answer from BD holds up only the visitor who asked. Keep new routes in that list.

**4. The access gate answers reads with HTTP 200.** A lapsed plan returns `{"available": false, …}` in the body. `bd/client.blood` checks the body too, so it reaches you as an error, not as an empty page.

**5. Money has two shapes.** Product, subscription and invoice totals are whole cents; the cart's `unitPrice` and `subtotal` are decimal. `money.cents` and `money.amount` are separate so you pick on purpose. Checkout returns `stripeUrl`, not `url`.

**6. The webhook needs the raw body.** Its signature covers the exact bytes BD sent. Read the JSON after the check, never before.

## What this starter does not do

- **No pages for quotes, invoices, orders or messages.** `/my-account` has the plan, the jobs and a review form for each, like the Next.js starter. The rest of `Portal` is there to build on.
- **The Apple logo is a stand-in.** Apple allows only its own logo artwork, which needs its licence accepted first. `apple_logo` in `web/brand.blood` says how to paste Apple's files in. Do that before you offer Apple sign-in.
- **Paid bookings can't be paid here.** The time is held and the page says it isn't confirmed until it's paid. Taking the card needs Stripe's own fields in the page.
- **Links in Business Dash's booking emails open Business Dash's page,** not `/book/manage`. They carry one token, which can show a booking here but not change it.
- **An event with the address `manage`** can't be opened at `/book/manage`. Give it another address.
- **No files in the chat.** Visitors can send text only.
- **No HTTPS of its own,** and no HTTP/2. The proxy in front does both.
- **TLS 1.3 only** for calls to BD.

## Verification

```sh
blood check
blood lint
blood test
blood build -o /tmp/bd-site && python3 tests/slow_and_hostile.py /tmp/bd-site
```

`blood test` covers the forms, quiz, product, plan, post and post-form answers against the TypeScript's; the webhook against RFC 4231; and every route against a stand-in for BD: escaping, cookies, redirects, sign-in, the logo, beta sign-up, other sites' posts and hostile input. The last command runs the built server and proves that slow answers don't hold up other visitors and that broken requests don't stop it. The server has not been run against a live BD site.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. BusinessDash
records the gift, adds the donor as a contact, notifies the org and emails the
receipt. The full guide, with this starter's code in its own tab:
[Donations](https://businessdash.us/docs/developer/byFeature/donations).

- **`/give`** is the form: one-time or monthly, set amounts or another one, a
  note, and the processing fee if you offer it. It posts here, then goes to
  Stripe. The donor always sees the exact fee before agreeing to it.
- **`/give/thanks`** is where Stripe sends them back.
- **`/give/manage`** lists a donor's monthly gifts to pause, resume, change or
  end. A donor gets in with the link BusinessDash emails, or by signing in. The
  link's token moves into an HttpOnly cookie and leaves the address.

The pages are `web/give.blood` and `web/give_manage.blood`, and the calls are in
`bd/donations.blood`. Until BusinessDash is connected, `/give` shows a sample
that can't be paid. Four rules if you change them:

- **Render `taxStatement` as given.** It says whether the gift is
  tax-deductible (it isn't, unless the org registered as a 501(c)(3) and
  entered its EIN), and it matches the receipt word for word. Don't write that
  sentence yourself.
- **Check `bd.donations.is_accepting` first.** When it's false there is no
  form to show; use a fallback instead.
- **The key needs `donations:give`.** Keys made under Site Builder ▸ Developer
  include it by default; keys made before donations shipped don't, and scopes
  can't be added later, so make a new key.
- **Return URLs must be on a verified domain** (Settings → Organization), or
  the call fails with `400 return_url_not_verified`. `localhost` works in
  development.
<!-- [/bd:donations] -->

## Data: environment, schema, seeding, CRUD

The CLI and the seed module are the same tools in every starter, whatever
language the app is written in.

### 1. Environment variables

From **Dashboard → Developers → API keys**. The rest are in `.env.example`.

| Variable | What it is |
|---|---|
| `BD_API_KEY` | The secret key. **Server-side only.** |
| `BD_SITE_ID` | Which site this app is. |
| `BD_HOST` | `https://businessdash.us` unless you were given another. |

Copy `.env.example` to `.env` and fill them in. A value already set in the
shell wins over the file, here and in the CLI's own shell.

### 2. Define and push a schema

`bd.data-model.config.ts` describes the org's custom database.

```sh
npm run sync-data-model -- --dry-run
npm run sync-data-model
```

`--dry-run` prints the plan and uploads nothing. Run it first, and run it on
pull requests.

> A push lands in the **draft** slot. Promotion is a separate step in the
> dashboard (Site Builder → Site Data → Database), and nothing in the CLI can
> do it. An automated deploy can't drop a customer's column.

### 3. Seed data

`bd-records/` holds plain JSON rows, the same in every starter:

```sh
npm run seed -- --dry-run
npm run seed
```

Each row has a `universalIdentifier`, so running it again updates the row
instead of making a second one. To seed products, posts, coupons and
collections too, write a `businessdash.seed.ts` with `defineSeed` from
`@businessdash/sdk/seed` and run the CLI's `seed` command.

### 4. Forms

Forms are made in the dashboard and fetched by slug. A field added there
appears here without a deploy.

### 5. CRUD against the custom database

```blood
let c = bd.client()?
let page = bd.records(c, "todos", 50, "")?

// Follows the cursor for you, and stops after 50 pages.
let everything = bd.all_records(c, "todos")?
```

Record **writes** go through the CLI and the seed files above. They are
batched and matched on `universalIdentifier`, which is what makes a second run
update a row.
