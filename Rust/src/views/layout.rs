//! The page around every page: head, header, footer, and the store's bar.

use maud::{DOCTYPE, Html, html};

use crate::app::Site;
use crate::bd::branding::{self, logo_name, logo_url};

pub struct Page {
    title: String,
    /// In place of `<title>`, when BD has SEO settings for the page.
    head: Option<Html>,
    styles: &'static [&'static str],
    script: Option<&'static str>,
    /// The cart's count, on store pages.
    cart_count: Option<i64>,
    wide: bool,
    /// The chat's own page, which has no second chat in the corner.
    chat_page: bool,
}

pub const STORE_STYLES: &[&str] = &["/bd-pages.css", "/bd-shop.css"];
const STORE_SCRIPT: &str = "/shop/shop-elements.js";

impl Page {
    pub fn new(title: impl Into<String>) -> Self {
        Page {
            title: title.into(),
            head: None,
            styles: &[],
            script: None,
            cart_count: None,
            wide: false,
            chat_page: false,
        }
    }

    /// A page with the store's bar.
    pub fn store(title: impl Into<String>, cart_count: i64) -> Self {
        Page {
            styles: STORE_STYLES,
            script: Some(STORE_SCRIPT),
            cart_count: Some(cart_count),
            ..Page::new(title)
        }
    }

    pub fn head(mut self, head: Option<Html>) -> Self {
        self.head = head;
        self
    }

    pub fn styles(mut self, styles: &'static [&'static str]) -> Self {
        self.styles = styles;
        self
    }

    pub fn script(mut self, script: Option<&'static str>) -> Self {
        self.script = script;
        self
    }

    /// The full width that store, blog and review pages use.
    pub fn wide(mut self) -> Self {
        self.wide = true;
        self
    }

    pub fn chat_page(mut self) -> Self {
        self.chat_page = true;
        self
    }

    pub fn show(self, site: &Site, content: Html) -> Html {
        html! {
            (DOCTYPE)
            html lang="en" {
                head {
                    meta charset="utf-8";
                    meta name="viewport" content="width=device-width, initial-scale=1";
                    @if let Some(head) = &self.head { (head) } @else { title { (self.title) } }
                    link rel="stylesheet" href="/styles.css";
                    // Forms and quizzes are drawn here with the SDK's bd-*
                    // classes: its stylesheet, then /forms.css on top. One
                    // exact version, since a link has no lockfile and @latest
                    // would change this page on someone else's release.
                    link rel="stylesheet" href="https://esm.sh/@businessdash/sdk@1.1.0/bd-forms.css";
                    link rel="stylesheet" href="/forms.css";
                    link rel="stylesheet" href="/form-controls.css";
                    link rel="stylesheet" href="/chat.css";
                    @for href in self.styles { link rel="stylesheet" href=(href); }
                    // htmx: the sign-in screen checks boxes and changes steps
                    // with it, and a form redraws on each change. Its morph
                    // swap (idiomorph) keeps what's being typed.
                    script src="https://unpkg.com/htmx.org@2.0.4" integrity="sha384-HGfztofotfshcF7+8n44JQL2oJmowVChPTg48S+jvZoztPfvwD79OC/LTtG6dMp+" crossorigin="anonymous" {}
                    script src="https://unpkg.com/idiomorph@0.7.4/dist/idiomorph-ext.min.js" integrity="sha384-SsScJKzATF/w6suEEdLbgYGsYFLzeKfOA6PY+/C5ZPxOSuA+ARquqtz/BZz9JWU8" crossorigin="anonymous" {}
                }
                body {
                    @if site.bd.is_none() {
                        div class="banner banner-setup" {
                            strong { "Not connected to BD." }
                            " Copy " code { ".env.example" } " to " code { ".env" } " and set "
                            code { "BD_SITE_ID" } " and " code { "BD_API_KEY" }
                            ". Until then, every section shows its local content."
                        }
                    }
                    header class="site-header" {
                        a class="brand" href="/" { (logo("company", "BD Rust starter")) }
                        nav {
                            @for (href, label) in LINKS { a href=(href) { (label) } " " }
                        }
                    }
                    @if let Some(count) = self.cart_count { (store_nav(count)) }
                    main class=[self.wide.then_some("bd-page")] { (content) }
                    footer class="site-footer" { p class="muted" { "Powered by BusinessDash" } }
                    // Asked for after the page, so BD's settings hold nothing
                    // up. Without JavaScript the header's link does.
                    @if site.bd.is_some() && !site.config.chat_off && !self.chat_page {
                        div hx-get="/chat/panel" hx-trigger="load" hx-swap="outerHTML" {}
                    }
                    @if let Some(src) = self.script { script type="module" src=(src) {} }
                }
            }
        }
    }
}

const LINKS: [(&str, &str); 11] = [
    ("/store", "Store"),
    ("/services", "Services"),
    ("/book", "Book"),
    ("/blog", "Blog"),
    ("/reviews", "Reviews"),
    ("/updates", "Updates"),
    ("/todos", "Todos"),
    ("/quiz", "Quiz"),
    ("/give", "Give"),
    ("/chat", "Chat"),
    ("/my-account", "My account"),
];

/// The store's bar. The cart's count comes from here, and `<bd-cart-count>`
/// follows each add after that. The wishlist and comparison live in the
/// browser, so their counts are filled in there.
fn store_nav(cart_count: i64) -> Html {
    html! {
        nav aria-label="Store" class="store-nav" {
            div class="store-nav__links" {
                a href="/store" { "Products" } " "
                a href="/subscriptions" { "Plans" }
            }
            div class="store-nav__links" {
                a href="/store/wishlist" { "Wishlist" bd-saved-count data-list="wishlist" {} } " "
                a href="/store/compare" { "Compare" bd-saved-count data-list="compare" {} } " "
                a class="store-nav__cart" href="/cart" {
                    "Cart"
                    bd-cart-count data-count=(cart_count) {
                        @if cart_count > 0 { span class="store-nav__badge" { (cart_count) } }
                    }
                }
            }
        }
    }
}

/// The business's own logo, or `text` until there is one:
///
/// ```ignore
/// logo("company", "Your Business")
/// ```
///
/// `app` is the square one, `company` the company profile's, `website` this
/// site's. A new one in the dashboard shows here with no deploy.
pub fn logo(kind: &str, text: &str) -> Html {
    let drawn = branding::current(|found| {
        let src = logo_url(found, kind)?;
        Some(html! { img class="bd-logo" src=(src) alt=(logo_name(found)) height="32"; })
    });
    drawn.unwrap_or_else(|| html! { (text) })
}

/// A section's eyebrow, title and line below.
pub fn lead(eyebrow: &str, title: &str, sub: Option<&str>) -> Html {
    html! {
        div class="bd-section__lead" {
            span class="bd-section__eyebrow" { (eyebrow) }
            h1 class="bd-section__title" { (title) }
            @if let Some(sub) = sub { p class="bd-section__sub" { (sub) } }
        }
    }
}

pub fn notice(text: &str) -> Html {
    html! { p class="notice" role="status" { (text) } }
}

pub fn problem(text: &str) -> Html {
    html! { p class="notice notice-error" role="alert" { (text) } }
}

/// Stars for a rating, the same markup the shop's elements draw.
pub fn stars(rating: f64) -> Html {
    html! {
        span aria-label=(format!("{rating:.1} out of 5")) class="stars" role="img" {
            @for value in [1.0, 2.0, 3.0, 4.0, 5.0] {
                @let half = rating >= value - 0.5;
                span class={
                    "stars__star"
                    @if rating >= value { " stars__star--on" } @else if half { " stars__star--half" }
                } { "★" }
            }
        }
    }
}
