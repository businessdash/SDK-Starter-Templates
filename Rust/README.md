# BD SDK: Rust starter

The same business site every BD starter renders, in **Rust on Axum**. Every page is drawn on the server and the secret key never leaves it. The browser gets HTML, a little CSS and a few plain JavaScript modules. No bundler, and no Node to run it.

## Not the same client as the app starters

The app starters (Swift, Kotlin, Flutter) take only a **publishable** `pk_` key, because anyone can read a key out of an app. This is a server, so its client (`src/bd/client.rs`) takes your **secret** key and can call the whole API. Don't copy that key into an app.

## Setup

You need Rust 1.90 or newer.

```sh
cp .env.example .env
# Fill in BD_SITE_ID and BD_API_KEY

cargo run
```

Open <http://localhost:8080>. `PORT` picks another port. **Without keys the site still works**: every section shows its own local content, and a banner says what to set.

Variables already set in your shell win over `.env`.

The schema and database tools are Node, and only they need it:

```sh
npm install                               # once
npm run sync-schema                       # bd.config.ts to BD's draft
npm run sync-data-model -- --dry-run      # what the push would change
npm run sync-data-model                   # the todos model and its form
npm run seed                              # the rows in ./bd-records
npm run view-data-model                   # what's live in BD now
```

To put it on a server, build the image in `Dockerfile`:

```sh
docker build -t my-site .
docker run --env-file .env -p 8080:8080 my-site
```

Without Docker, `cargo build --release` makes one program, `target/release/bd-rust-starter`. Start it from a folder that holds `Public/`.

## The shape, file by file

```
src/
  main.rs                 reads .env, opens the port
  app.rs                  the settings, what requests share, every route
  web.rs                  cookies, the checks on a POST, answers and redirects
  dates.rs, util.rs       dates and small helpers
  zones.rs                times in the visitor's own time zone
  bd/                     BusinessDash
    client.rs             the key, Origin, errors, the access gate
    cache.rs              reads kept by tag, cleared by the webhook
    webhook.rs            checks BD's signature
    models.rs             what the pages read, as types
    resources.rs          shop, cart, checkout, blog, reviews, pages, records
    plans.rs              the plans page: prices, sample plans, the comparison
    paywall.rs            who may see what's kept for paying customers
    branding.rs           the business's logos, kept by the cache
    access.rs             beta sign-up: a program, and applying to it
    portal.rs             the signed-in customer and their settings
    chatbot.rs            the chat, kept at BD
    forms.rs, quizzes.rs  the calls behind forms and quizzes
    donations.rs, scheduling.rs, socials.rs
    shop.rs, reviews.rs, updates.rs, money.rs, sign_in.rs, seo.rs
                          each one's rules
    post_html.rs          a post's HTML, rebuilt from an allowlist
    post_forms.rs         where a post's forms go
    endpoints_generated.rs, social_platforms_generated.rs
                          every other call the JS SDK has. Generated
  forms/                  BD's forms and quiz engine
    schema.rs, rules.rs   fields, conditions, steps, checks, what's sent
    calculation.rs, formula.rs, units.rs
    controller.rs         one visitor's form
    quiz/                 questions, clock, grading, screens
  pages/                  one file per part of the site: what each route does
  views/                  its HTML, as Maud functions
Resources/Forms/          the sample form and quiz, until BD is connected
Public/                   served as it is: CSS, and the elements in shop/
tests/                    see Verification
```

The templates are [Maud](https://maud.lambda.xyz): HTML written as Rust, checked when it compiles. A value in parentheses is always escaped. The few places that print HTML as it is go through `post_html::safe`, or say why they're safe.

## Feature parity

| Surface | Route(s) | Calls |
| --- | --- | --- |
| **Home sections** | `/` | `page_bundle`, `products` |
| **Storefront** | `/store` (`?q`, `?category`, `?priceMin`, `?priceMax`, `?rating`, `?sort`), `/store/:id` | `product_grid`, `store_categories`, `product`, `product_reviews`, `product_addons`, `related_products` |
| **Wishlist and compare** | `/store/wishlist`, `/store/compare?ids=a,b` | `product`, `product_reviews`. The lists live in the browser |
| **Cart** | `/cart` and its posts, `POST /api/bd/cart/add` (JSON, from the product page) | `cart`, `cart_add`, `cart_clear`, with the `bd_cart_visitor` cookie |
| **Checkout** | `POST /cart/checkout`, back to `/store/order` | `start_checkout`, `checkout_status` |
| **Plans** | `/subscriptions` (`?billing=year`), `POST /subscriptions/:id/checkout` | `subscriptions`, `start_plan_checkout` (as the signed-in customer). Every way to pay, worked out in `bd/plans.rs`. Sample plans show until you publish your first, and never when BD fails to answer |
| **Members** | `/members` | `paywall`. Only customers with a plan get in: see [Pages for paying customers](#pages-for-paying-customers) |
| **Blog** | `/blog` (`?category`, `?tag`, `?cursor`), `/blog/:slug`, `POST /blog/:slug/like`, `POST /blog/:slug/comment` | `posts`, `blog_post`, `blog_categories`, `blog_tags`, `comments`, `like_status`, `toggle_like`, `post_comment`, and `form` for each form in the post |
| **Business reviews** | `/reviews` (`?source=`, `?shown=`), `POST /reviews/write` | the home page's bundle, `reviews`, `submit_review` |
| **Updates** | `/updates` | the home page's bundle: its `updates`, the business's Google Business Profile posts and any written in the dashboard. No call of its own. The rules are in `bd/updates.rs` |
| **Programmatic SEO** | `/services`, `/services/:service/:area` | `parallel_variants`, `render_parallel_page` |
| **Custom database** | `/todos` | `all_records` |
| **Sign-in and account** | `/my-account` (`?next=/path` comes back after): sign-in, then the customer's plan (cancel or keep it), current and past jobs, and a review form on each; `/api/bd-auth/customer/*`, `/api/bd-auth/sign-out`, `/api/bd-auth/delete-account` | `auth/customer/*`, `customer`, `portal`, with the `bd_session` cookie |
| **SEO** | `/sitemap.xml`, `/robots.txt`, `/llms.txt` | `site_file` |
| **Forms** | `/forms/:slug`, the home page's contact section | `form`, `submit_form`, `upload_form_file`, `form_options`, `form_slots` |
| **Quizzes** | `/quiz`, `/quiz/:slug`, `/quiz-invite/:token`, `/quiz-timer/:run` | `quizzes` |
| **Giving** | `/give`, `/give/thanks`, `/give/manage` and its posts | `donation_page`, `start_donation_checkout`, `recurring_gifts` and its changes, with the `bd_donor` cookie |
| **Booking** | `/book`, `/book/:slug` (`?tz`, `?from`, `?at`), `/booking` and its posts, `/b/:token` | `scheduling()`: `event_types`, `event_type`, `available_slots`, `book`, `booking`, `change`, with the `bd_booking` cookie |
| **Chat** | `/chat`, `/chat/human`, `/chat/new`, and the corner of every page (`/chat/panel`, `/chat/messages`) | `chatbot()`, with the `bd_chat` cookie |
| **Logo** | the header of every page; `GET /api/bd-auth/branding` (JSON, for the SDK's `<bd-logo>`) | `site().branding()`, kept under `bd:marketing` |
| **Beta sign-up** | `GET` and `POST /api/bd-auth/access/:program` (JSON, for the SDK's `createBetaSignup`) | `auth().access`, `auth().apply_for_access`, with the `bd_session` cookie |
| **Revalidation** | `POST /api/bd/revalidate` | checks the signature, clears those tags |

Anything else the JS SDK can call is there too, as plain JSON:

```rust
let me = Customer { session: Some(token), ..Customer::default() };
let work = bd.api(me).customer_portal().get_work().await?;
```

## Forms and quizzes

BD's whole forms engine runs here, in `src/forms/`: conditions, steps, repeaters, calculations and formulas, units, checks, uploads and submission. So does the quiz engine: feedback after each answer or at the end, the clock, shuffled choices, "I don't know", grading and invitations. The HTML has the SDK's `bd-form__*` and `bd-quiz__*` classes, so its stylesheet fits.

htmx posts each change and button, and only the form is swapped. Without JavaScript they're plain form posts.

- **The rules match the SDK's.** `cargo test` replays the TypeScript engine's own answers, every case in `tests/fixtures/forms-parity.json` and `quiz-parity.json`.
- **Forms in blog posts.** A form the author put in a post is drawn right there, and what it sends has `blog:<post slug>` as its source. A form that's turned off or deleted is left out and the text reads on. One inside a quote or a list stays a link. `bd/post_forms.rs` finds them, and replays the SDK's `post-forms-parity.json`.
- **Picked files wait here** until Submit, in memory, for up to an hour. An abandoned form leaves no file at BD.
- **Quiz runs live in this process.** A practice run is kept for 3 hours and found again by the `bd_quiz_run` cookie, and a timed quiz sends itself at zero even if the tab was closed. With several instances, send each visitor to the same one (sticky sessions). BD keeps an invitation's answers and clock, so those are read again on every visit. A picked file needs the same instance too.
- **Invitation links.** Set the quiz's invite domain in BD's quiz builder to this site, and BD's emails link to `/quiz-invite/<token>`.
- **Card fields don't take a card yet.** `credit_card` shows what the form asks for, as the SDK's own component does. Taking one needs Stripe's fields in the page.

## Booking

`/book` lists the event types from Scheduling in BD. A visitor picks a time, answers the event's questions, and gets `/booking`, where they can move or cancel it.

- **Times are in the visitor's zone**, days included. The browser says which on the first visit, and a cookie keeps it. Without JavaScript it's UTC until they choose. The time zones are built in (`jiff`), so the server needs none installed.
- **"Requested" isn't "booked".** An event type that needs approval, or a payment, says so until staff accept it.
- **A time someone else took** brings the form back with everything typed and the times still free. BD sends that refusal as a plain 400, so `scheduling::is_taken` goes by its words.
- **Three tokens.** One reads the booking, one moves it, one cancels it. They stay in an HttpOnly cookie, for the last booking made in that browser.
- **BD's emails link to BD's own page**, `/b/<token>` on businessdash.us. The same path opens here too, but BD's API lets that token only read, so this page links to BD's to move or cancel.

## Chat

BD's assistant answers, and staff can join from BD's front desk. The conversation is at BD; the browser holds only a cookie no script can read.

- **On every page** in the corner, read when it's opened, and at `/chat` without JavaScript.
- **Only when there is one.** BD has no switch for it, so it shows when the key can read `chatbot/config`. `BD_CHAT=off` takes it away.
- **BD's settings stay here.** That answer has your prompt and knowledge base, and only the email setting is read from it.
- **"Talk to a person"** shows when the plan has the front desk. The assistant then stays quiet, and new messages come in every 5 seconds.
- **Set a limit in front of `POST /chat`** on a busy site. BD limits the assistant by key, so one visitor can use up everyone's.

## The shop's, blog's and reviews' parts

Each page is made of small functions in `src/views/`, so you can move, restyle or drop any of them: `product.rs` has the breadcrumbs, gallery, options, stock, specs, add-ons, reviews and related products, `store.rs` the filters, cards and cart lines, `blog.rs`, `reviews.rs` and `updates.rs` theirs.

Small custom elements in `Public/shop/`, the same ones every BD starter ships, bring them to life. `<bd-gallery>` follows the chosen option, and `<bd-product-form>` keeps the price, stock and add to cart current. They find the parts by their `data-bd-*` attributes, so keep those on anything you restyle. The list, filters, cart and posts work without JavaScript.

- **Posts are guarded.** `web::same_site` refuses a POST from another site's page, the cookies are `SameSite=Lax`, and the page scripts' routes take JSON only. A new route in `app.rs` gets the first check by itself.
- **Wishlist and compare** are kept in the shopper's browser, not at BD.
- **Post HTML** is rebuilt from an allowlist by `post_html::safe` before it's shown. Don't print BD's HTML any other way.
- **Likes and comments** need a signed-in customer. Signed out, they become links to `/my-account?next=…`.

## Your logo and beta sign-up

`layout::logo("company", "Your Business")` draws the business's logo from the dashboard, or the text until there is one. `bd.access()` reads a beta or waitlist (`program`) and applies to it for a signed-in customer (`apply`). Both also answer as JSON under `/api/bd-auth`.

More in the docs: [Logo & beta sign-up](https://businessdash.us/docs/developer/byFeature/logo-and-beta).

## Five things that will bite you

**1. The webhook needs the raw body.** `pages/webhook.rs` takes `Bytes`, never `Json`. Parsing and writing it again changes the spacing, the signature stops matching, and it looks just like a wrong secret.

**2. A lapsed plan answers with HTTP 200.** The body says `{"available": false, …}`. `BdClient::send` checks that before the status. Without it you'd draw an empty page and never notice.

**3. Money has two shapes.** Product, plan and invoice totals are **whole cents**. A cart's `unitPrice` and `subtotal` are **decimal**. `money::cents` and `money::amount` are separate, so you pick one on purpose.

**4. Checkout returns `stripeUrl`, not `url`.** Gifts return `url`.

**5. The cart's token is made here.** No call hands one out: BD makes a cart for whatever token arrives. It's in an httpOnly cookie and the cart is at BD, so carts work across several instances.

## What this starter does not do

- **No pages for quotes, invoices, orders or messages.** `/my-account` has the plan, the jobs and a review form for each, like the Next.js starter. `Portal` in `src/bd/portal.rs` has the calls for the rest.
- **No payment for a paid booking.** The time is requested and the page says it isn't confirmed. BD's answer has a Stripe client secret but not the publishable key Stripe's fields need.
- **No files or forms inside the chat.** A form the assistant offers is a link to `/forms/<slug>`.
- **The Apple logo is a stand-in.** Apple allows only its own artwork, which you download after accepting its license. The comment on `APPLE_PLACEHOLDER` in `src/bd/sign_in.rs` says where it goes. Swap it before you offer Apple sign-in.
- **No card entry in forms**, as above.

## Pages for paying customers

One line in `app.rs` keeps a route for customers with a plan. Signed out, they sign in and come back; without the plan, they go to `/subscriptions`:

```rust
.route("/reports", get(reports::page).layer(paid(Some("pro"))))  // the plan's key or id
.route("/members", get(plans::members).layer(paid(None)))        // any plan
```

For part of a page, ask in the handler, and send that page with `no_store`:

```rust
let access = plans::access(&app, &visit, Some("pro")).await;
html! {
    @if access.allowed() { (reports()) }
    @else { (views::plans::paywall_notice(access, Some("/dashboard"))) }
}
```

Anywhere else, `bd.paywall(session, Some("pro")).await` gives the same answer.

BusinessDash decides, and the check runs on this server. A yes is kept in this process's memory for five minutes. A no is never kept, so someone who has just paid gets in on the next page. When BusinessDash can't be reached it stays closed. On part of a page, load what they paid for only when `allowed()`.

## Verification

```sh
cargo fmt --check
cargo clippy --all-targets -- -D warnings
cargo test
```

`cargo test` never touches the network. It replays the SDK's answers for forms, quizzes, products, plans, post HTML and the forms in a post. Against a stand-in for BD on a local port it checks the client (headers, the access gate, errors), every page with and without BD, sign-in, the cart, a form of every field type with uploads, practice, timed and invited quizzes, giving, booking, the chat, the logo and beta sign-up.

`unsafe` is forbidden, and `unwrap`, `expect`, `panic!` and indexing fail clippy in the site's own code, so odd data can't stop the server.

It hasn't been run against a live BD site.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the business's own Stripe account. `/give` shows the giving page set up in BD (Donations, Page settings), sends the donor to Stripe and thanks them at `/give/thanks`. BD records the gift, adds the donor as a contact and emails the receipt. The full guide: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

`/give/manage` is where a monthly donor pauses, changes or ends their gift. They come with the link BD emails them, or signed in. The link's token moves to a cookie at once, so it isn't left in the address.

The routes are in `src/pages/give.rs`, and the calls in `src/bd/donations.rs`:

```rust
let page = bd.donation_page().await?;
if page.is_accepting_gifts() {
    let checkout = bd.start_donation_checkout(&gift).await?;
    return Ok(redirect(&checkout.url)); // web::redirect, a 303
}
```

- **The fee is shown to the cent before it's paid.** It follows the amount as it changes. Without JavaScript the form comes back once with the total.
- **Show `tax_statement` as given.** It says whether the gift is tax-deductible and matches the receipt. Don't write that sentence yourself.
- **Check `is_accepting_gifts` first**, and show something else when it's false.
- **The key needs `donations:give`.** Keys made before donations shipped don't have it. Make a new one.
- **Return addresses must be on a verified domain** (Settings, Organization). `localhost` works while you build.
<!-- [/bd:donations] -->

## Data: environment, schema, seeding, CRUD

### 1. Environment variables

| Variable | What it is |
|---|---|
| `BD_SITE_ID`, `BD_API_KEY` | Which site this is, and its **secret** key. Both, or the site shows local content |
| `BD_HOST` | BusinessDash itself. `https://businessdash.us` |
| `BD_SITE_ORIGIN` | This site's public address |
| `BD_REVALIDATION_SECRET` | Checks the webhook's signature |
| `BD_CACHE_TTL` | Seconds content is kept. 300 |
| `BD_CONTACT_FORM`, `BD_QUIZ` | The home page's form and the quiz at `/quiz` |
| `BD_OAUTH_PROVIDERS` | Which "Continue with" buttons to offer |
| `BD_CHAT` | `off` takes the chat away |
| `BD_PACKAGE_API_BASE_URL` | Only for the npm scripts |
| `PORT` | 8080 |

### 2. Define and push a schema

`bd.data-model.config.ts` describes your database, and `bd.config.ts` your pages.

```sh
npm run sync-data-model -- --dry-run
npm run sync-data-model
```

`--dry-run` shows what would change and uploads nothing. Run it first.

A push lands in the **draft**. Making it live is a step you take in the dashboard (Site Builder, Site Data, Database), so a deploy can't drop a column.

### 3. Seed data

The rows in `bd-records/` are plain JSON (see its README):

```sh
npm run seed
```

Running it again updates the same rows rather than adding more.

### 4. Forms

Forms are made in the dashboard and read by their slug, so a field added there shows up here without a deploy. Pushing the todos model also makes a form for adding one.

### 5. CRUD against the custom database

```rust
let page = bd.records("todos", 50, None).await?;

// Every page, up to 10,000 rows.
let todos = bd.all_records("todos").await?;
let title = todos.first().and_then(|todo| todo.string("title"));
```

Rows are added through the model's form (`/forms/<slug>`) or the seed files. Both check each row against the model.
