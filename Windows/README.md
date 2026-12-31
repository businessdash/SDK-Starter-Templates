# BusinessDash Windows starter

A Windows app in C# and WPF on .NET 10: the store, cart and checkout, blog, reviews, chat, forms, a quiz, sign-in and the customer's account.

```
src/BusinessDash.Sdk    the client, the forms and quiz rules, sign-in. Plain C#, runs anywhere
src/BusinessDash.Wpf    BdForm, BdQuiz, BdSignIn, BdLogo, BdLoading, BdWrappedImage, BdIcon and BdStars
src/BdStarter.Core      what each screen knows and does, and the layout rules. Plain C#
src/BdStarter           the window and the screens' look, in XAML
tests/                  the tests. Only BdStarter.Ui.Tests needs Windows
```

The first two folders are BusinessDash's: an update replaces them. The rest is yours to change.

## Setup

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
copy bd.env.example bd.env
dotnet run --project src/BdStarter
```

`bd.env` holds your site's id and a **publishable** key (`pk_…`). It's built into the program, where anyone can read it, so `BdClient` refuses a secret key. With nothing filled in the app still opens and says what's missing. That note shows only in a Debug build, never to a customer.

A Mac or Linux computer can build it and run every test except the ones that open a window:

```sh
dotnet test
```

To make a program to hand out:

```sh
dotnet publish src/BdStarter -c Release
```

## Any window size

`src/BdStarter.Core/Layout.cs` is the one place the width rules live, and its tests need no window.

| Window | Sections | Store |
| --- | --- | --- |
| Under 640 | A bar along the bottom | Two columns, filters open over the store |
| 640 to 1007 | Icons down the side | More columns as there's room |
| 1008 and up | Icons with names | Filters beside the products; product, cart and account in two columns |

The narrowest window is 360. Windows' text size setting makes everything larger and moves these limits with it. The window opens where it was last, or on the main screen if that monitor is gone.

`BdStarter.Ui.Tests` opens every screen at 360, 700, 1100 and 1920 wide, light and dark, checks that nothing is cut off, and saves pictures in `artifacts/screens`. Run it on Windows after changing a screen:

```sh
dotnet test tests/BdStarter.Ui.Tests
```

## Sign-in

The Account section is `BdSignIn`: the business's own screen, with its name, logo and colors from Settings → Branding. Customers use an email and password with an emailed code, or the providers you list in `BD_OAUTH_PROVIDERS`. Those open the browser, which returns to a one-time address on this computer (`http://127.0.0.1`), so there's no link scheme to register.

Signed in, it shows the customer's plan, current and past jobs, sign out and delete account. The session token is encrypted for this Windows user with DPAPI. Signing out is forgetting it.

The Apple button has no logo yet. Apple gives out its own artwork after you accept its license; add it before you offer Apple sign-in.

## Logo and loading screen

`BdLogo` shows the business's logo and changes when the dashboard's does, with no app update. `BdLoading` covers the window until the app knows who's signed in, for four seconds at most. The picture before that is `src/BdStarter/Assets/splash.png`, and the taskbar icon is `app.ico`: replace both. Upload the logo as a PNG, since Windows doesn't draw SVG here.

A beta or a waitlist is two calls: `client.AccessProgramAsync(…)` and `client.ApplyForAccessAsync(…)`.

## Blog posts

A form placed in a post is drawn in the post with `BdForm`, and each submission has `blog:` and the post's slug as its source. A form that's off or deleted leaves no gap, and a members-only post shows none. `PostForms.Split` finds them; `tests/BusinessDash.Sdk.Tests/post-forms-parity.json` holds the SDK's own answers, so don't edit it by hand.

Pictures sit at the width and side the writer picked, with the text wrapped around them by `BdWrappedImage`. In a column under 544 pixels they take the full width. Use the control on your own screens too:

```xml
<bd:BdWrappedImage Size="Third" Side="Left" Text="We bake from four in the morning…">
  <bd:BdWrappedImage.Picture>
    <Image Source="oven.jpg" Stretch="Uniform" AutomationProperties.Name="Our oven" />
  </bd:BdWrappedImage.Picture>
</bd:BdWrappedImage>
```

## Icons and stars

The app draws its icons and rating stars itself, in the colour of the text around them, so they look the same on Windows 10 and 11 without an icon font. The icons are Lucide shapes (ISC license), kept in `src/BdStarter.Core/Icons.cs`. To add one, paste the shapes from inside its SVG:

```xml
<bd:BdIcon Svg="{x:Static core:Icons.Cart}" Size="20" />
<bd:BdStars Rating="4.5" AutomationProperties.Name="4.5 out of 5" />
```

<!-- [bd:devicestore] -->
## Without a connection

The to-do list keeps a copy of what the customer last read, and holds what they add until BusinessDash has it. `src/BdStarter.Core/DeviceStore` does it with JSON files in the Windows user's own folder, and signing out deletes them.
<!-- [/bd:devicestore] -->

## Good to know

- **A lapsed plan answers with HTTP 200** and `available: false`. The client checks that first and throws. `error.IsUnavailable` tells you.
- **Money comes in two shapes.** Product prices and invoices are cents; a cart's `unitPrice` and `subtotal` are decimals. `Money.Cents` and `Money.Amount` keep them apart.
- **Checkout opens in the browser.** No card details touch the app. It listens on `127.0.0.1` for the customer to come back, and asks BusinessDash whether the order is paid.
- **Set `BD_ORIGIN` to one of your verified domains.** The customer's jobs and plan are only answered for one.
- **WebP pictures** need Windows' WebP extension from the Microsoft Store.

## Updates and repairs

```sh
npm install          # once; Node is only for these commands
npm run bd:doctor    # the starter's version, and what's been edited or deleted
npm run bd:audit     # known security problems in the NuGet and npm packages
npm run bd:update    # brings fixes in on a branch, with the tests before and after
npm run bd:restore   # puts back a deleted or changed file
```

`bd:doctor` needs `BD_API_KEY` in `.env`. `bd:audit` reads each project's `packages.lock.json`, so keep those in git.

<!-- [bd:donations] -->
## Donations

One-time and monthly gifts, paid to the org's own Stripe account. Your app
reads the giving page, posts the gift, and sends the donor to the Stripe URL it
gets back; BusinessDash records the gift, adds the donor as a contact, notifies
the org and emails the receipt. The full guide, with this starter's code in its
own tab: [Donations](https://businessdash.us/docs/developer/byFeature/donations).

`src/BusinessDash.Sdk/Donations.cs`, on the publishable token you already use:

```csharp
var page = await client.DonationPageAsync();
if (page.IsAcceptingGifts)
{
    var checkout = await client.StartDonationCheckoutAsync(new DonationCheckoutInput
    {
        AmountCents = 2500,
        Frequency = "monthly",
        Donor = new DonationDonor(name, email),
        CoverFees = page.OfferCoverFees,
    });
    Process.Start(new ProcessStartInfo(checkout.Url) { UseShellExecute = true });
}
// Cover-fees label: page.CoverFeeCents(2500)
```

Four rules:

- **Show `TaxStatement` as given.** It says whether the gift is
  tax-deductible (it isn't, unless the org registered as a 501(c)(3) and
  entered its EIN), and it matches the receipt word for word. Don't write that
  sentence yourself.
- **Check `IsAcceptingGifts` first.** `"disabled"` or `"payments_not_ready"` in
  `Unavailable` means no form; show a fallback instead.
- **The key needs `donations:give`.** Keys made under Site Builder ▸ Developer
  include it by default; keys made before donations shipped don't, and scopes
  can't be added later, so mint a new key.
- **Leave the return URLs out.** The donor lands on the hosted thank-you page
  and closes the browser.
<!-- [/bd:donations] -->

## Data: environment, schema, seeding, CRUD

Everything below is the same in every starter — the CLI and the seed module are
the same tools whatever language the app is written in.

### 1. Environment variables

The commands below run on your computer, not in the app. They need two values:

| Variable | What it is |
|---|---|
| `BD_API_KEY` | A **secret** key, from the dashboard's API keys page. |
| `BD_SITE_ID` | Which site this app is. |

Copy `.env.example` to `.env` and fill them in.

> The secret key stays on your computer. The app itself only ever holds a
> publishable token (`pk_…`), because anyone can read what's inside an app.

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

Forms are made in the dashboard, so a field added there appears here without a new version of the app:

```xml
<bd:BdForm Client="{Binding Client}" Slug="contact" Submitted="OnSubmitted" />
<bd:BdQuiz Client="{Binding Client}" Slug="capitals" />
```

`bd` is `clr-namespace:BusinessDash.Wpf;assembly=BusinessDash.Wpf`. The Form and Quiz sections show samples until you set `BD_FORM` and `BD_QUIZ` in `bd.env`. The samples send nothing. The full guide: [Native Forms (WPF)](https://businessdash.us/docs/developer/byFeature/forms/native-wpf).

### 5. CRUD against the custom database

```csharp
var database = client.DataModel();

// Read one page, or follow the cursor with AllRecordsAsync.
var page = await database.RecordsAsync("todos", sessionToken: token);
var everything = await database.AllRecordsAsync("todos", sessionToken: token);
```

With row-level security, the customer's session token decides which rows come
back. `AllRecordsAsync` stops after 50 pages, so a growing table can't hang the
app; pass `pageLimit` to change that.

A customer adds a row through a form that points at the table:
`client.SubmitFormAsync(slug, data, sessionToken: token)`. Rows you add yourself
go through the seed file above. It matches each row by its identity, so running
it again updates rather than adds.
