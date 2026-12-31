//! The store's list, cart, wishlist, comparison and order pages, in parts to
//! move, restyle or drop.

use std::collections::HashMap;

use maud::{Html, html};
use serde_json::{Value, json};

use super::layout::{lead, stars};
use crate::bd::client::esc;
use crate::bd::models::{Cart, CartItem, Product, ProductGrid, StoreCategory};
use crate::bd::money;
use crate::web::link;

pub const SORTS: [(&str, &str); 5] = [
    ("featured", "Featured"),
    ("newest", "Newest"),
    ("price-asc", "Price: low to high"),
    ("price-desc", "Price: high to low"),
    ("rating-desc", "Top rated"),
];

/// Everything the list page shows.
pub struct Listing<'a> {
    /// The filters as they are in the address: name and value.
    pub query: &'a [(&'static str, String)],
    pub sort: &'a str,
    pub rating: Option<i64>,
    /// Nothing when BD didn't answer.
    pub grid: Option<&'a ProductGrid>,
    pub categories: &'a [StoreCategory],
}

impl Listing<'_> {
    fn value(&self, name: &str) -> Option<&str> {
        let found = self.query.iter().find(|(key, _)| *key == name);
        found.map(|(_, value)| value.as_str())
    }

    /// This list with one filter changed, or taken away.
    fn href(&self, name: &str, value: Option<&str>) -> String {
        let kept = self.query.iter().filter(|(key, _)| *key != name);
        let mut pairs: Vec<_> = kept.map(|(k, v)| (*k, Some(v.as_str()))).collect();
        pairs.push((name, value));
        pairs.sort_unstable();
        link("/store", &pairs)
    }

    /// The other filters, carried along by a form that changes some of them.
    fn keep(&self, changed: &[&str]) -> Html {
        html! {
            @for (name, value) in self.query.iter().filter(|(key, _)| !changed.contains(key)) {
                input type="hidden" name=(name) value=(value);
            }
        }
    }

    fn is_filtered(&self) -> bool {
        self.query.iter().any(|(key, _)| *key != "sort")
    }
}

fn not_connected() -> Html {
    html! {
        div class="bd-empty" {
            "The store isn't connected yet. Set " code { "BD_SITE_ID" } " and " code { "BD_API_KEY" }
            " in " code { ".env" } "."
        }
    }
}

fn unavailable() -> Html {
    html! { div class="bd-empty" { "The store is temporarily unavailable. Please check back soon." } }
}

/// The list: filters and a sort in the address, so a filtered list can be
/// shared and Back steps through them.
pub fn list(connected: bool, listing: &Listing<'_>) -> Html {
    let sub = "Filter, sort, and open a product to choose its options and add it to your cart.";
    html! {
        (lead("Shop", "Products", Some(sub)))
        @if !connected {
            (not_connected())
        } @else if let Some(grid) = listing.grid {
            div class="store-layout" {
                aside aria-label="Product filters" class="store-sidebar" {
                    (search(listing))
                    (categories(listing, grid))
                    (prices(listing, grid))
                    (ratings(listing))
                    @if listing.is_filtered() {
                        a class="store-clear" href="/store" { "Clear all filters" }
                    }
                }
                div class="store-results" {
                    div class="store-results__bar" {
                        p class="bd-loading" {
                            (grid.items.len()) @if grid.items.len() == 1 { " product" } @else { " products" }
                        }
                        (sort(listing))
                    }
                    @if !grid.items.is_empty() {
                        div class="bd-grid-3" { @for product in &grid.items { (card(product)) } }
                    } @else if listing.is_filtered() {
                        div class="bd-empty" {
                            "No products match these filters. Try clearing a filter or broadening your search."
                        }
                    } @else {
                        div class="bd-empty" {
                            "No live products yet. Add and publish products in the BD dashboard and they'll appear here."
                        }
                    }
                    (compare_bar())
                }
            }
        } @else {
            (unavailable())
        }
    }
}

fn search(listing: &Listing<'_>) -> Html {
    html! {
        search {
            form action="/store" method="get" {
                label class="bd-label" for="store-search" { "Search" }
                input autocomplete="off" class="bd-input" id="store-search" name="q"
                    placeholder="Search products…" type="search"
                    value=(listing.value("q").unwrap_or_default());
                (listing.keep(&["q"]))
            }
        }
    }
}

/// A link per category with its count. The chosen one again clears it.
fn categories(listing: &Listing<'_>, grid: &ProductGrid) -> Html {
    let counts = grid.category_counts.iter().flatten();
    let counts: HashMap<_, _> = counts
        .map(|c| (c.category_id.as_str(), c.count.unwrap_or(0)))
        .collect();
    let chosen = listing.value("category");
    html! {
        @if !listing.categories.is_empty() {
            div class="store-facet" {
                p class="store-facet__title" { "Category" }
                ul class="store-facet__list" {
                    li {
                        a class={ "store-facet__item" @if chosen.is_none() { " store-facet__item--active" } }
                            href=(listing.href("category", None)) { "All products" }
                    }
                    @for category in listing.categories {
                        @let on = chosen == Some(category.id.as_str());
                        li {
                            a class={ "store-facet__item store-facet__item--row" @if on { " store-facet__item--active" } }
                                href=(listing.href("category", (!on).then_some(category.id.as_str()))) {
                                span { (category.name) }
                                span class="store-facet__count" {
                                    (counts.get(category.id.as_str()).copied().unwrap_or(0))
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

fn prices(listing: &Listing<'_>, grid: &ProductGrid) -> Html {
    let range = grid.price_range;
    let lowest = range.map_or("Min".to_owned(), |r| format!("${}", r.min_dollars.floor()));
    let highest = range.map_or("Max".to_owned(), |r| format!("${}", r.max_dollars.ceil()));
    html! {
        form action="/store" class="store-facet" method="get" {
            p class="store-facet__title" { "Price" }
            div class="store-price" {
                input aria-label="Lowest price" class="bd-input" inputmode="decimal" name="priceMin"
                    placeholder=(lowest) value=(listing.value("priceMin").unwrap_or_default());
                span aria-hidden="true" class="store-price__sep" { "–" }
                input aria-label="Highest price" class="bd-input" inputmode="decimal" name="priceMax"
                    placeholder=(highest) value=(listing.value("priceMax").unwrap_or_default());
            }
            (listing.keep(&["priceMin", "priceMax"]))
            button class="bd-btn bd-btn--ghost store-price__apply" type="submit" { "Apply" }
        }
    }
}

fn ratings(listing: &Listing<'_>) -> Html {
    html! {
        div class="store-facet" {
            p class="store-facet__title" { "Rating" }
            ul class="store-facet__list" {
                @for (value, count) in [("4", 4), ("3", 3), ("2", 2)] {
                    @let on = listing.rating == Some(count);
                    li {
                        a class={ "store-facet__item store-facet__rating" @if on { " store-facet__item--active" } }
                            href=(listing.href("rating", (!on).then_some(value))) {
                            (stars(count as f64)) span class="store-facet__count" { "& up" }
                        }
                    }
                }
            }
        }
    }
}

/// Applies as soon as it changes, or with its button without JavaScript.
fn sort(listing: &Listing<'_>) -> Html {
    html! {
        form action="/store" class="store-sort" method="get" {
            label for="store-sort" { "Sort" }
            select class="bd-select" id="store-sort" name="sort" onchange="this.form.requestSubmit()" {
                @for (value, label) in SORTS {
                    option value=(value) selected[value == listing.sort] { (label) }
                }
            }
            (listing.keep(&["sort"]))
            noscript { button class="bd-btn bd-btn--ghost" type="submit" { "Sort" } }
        }
    }
}

/// A product in the list, with the buttons that save or compare it.
fn card(product: &Product) -> Html {
    let reviews = product.review_count.unwrap_or(0);
    let on = |flag: Option<bool>| flag == Some(true);
    let image = product.cover_image.as_deref().filter(|i| !i.is_empty());
    let name = if product.name.is_empty() {
        "Untitled"
    } else {
        &product.name
    };
    let from = if on(product.has_multiple_variants) {
        "From "
    } else {
        ""
    };
    let price = product.cheapest_price_cents.map_or_else(
        || "View details".to_owned(),
        |cents| format!("{from}{}", money::cents(Some(cents), None)),
    );
    let before = product
        .compare_price_cents
        .filter(|_| on(product.is_on_sale));
    let saved = json!({
        "id": product.id,
        "name": product.name,
        "image": product.cover_image,
        "priceCents": product.cheapest_price_cents,
    });
    html! {
        div class="bd-card product-card" {
            a class="product-card__link" href={ "/store/" (esc(&product.id)) } {
                div class="product-card__media" {
                    @if let Some(image) = image {
                        img alt=(name) class="product-card__img" loading="lazy"
                            referrerpolicy="no-referrer" src=(image);
                    } @else {
                        div class="product-card__noimg" { "No image" }
                    }
                    div class="product-card__badges" {
                        @if on(product.is_best_seller) { span class="bd-badge" { "Best seller" } }
                        @if on(product.is_new) { span class="bd-badge" { "New" } }
                        @if on(product.is_on_sale) { span class="bd-badge product-card__badge--sale" { "Sale" } }
                    }
                }
                div class="product-card__body" {
                    h3 { (name) }
                    @if reviews > 0 {
                        div class="product-card__rating" {
                            (stars(product.avg_rating.unwrap_or(0.0)))
                            " " span class="product-card__count" { "(" (reviews) ")" }
                        }
                    }
                    div class="product-card__price" {
                        span class="product-card__amount" { (price) }
                        @if before.is_some() {
                            " " span class="product-card__compare" { (money::cents(before, None)) }
                        }
                    }
                    @if on(product.is_low_stock) { span class="product-card__lowstock" { "Low stock" } }
                }
            }
            div class="product-card__save" {
                bd-save-buttons compact data-product=(saved.to_string()) {}
            }
        }
    }
}

/// The products picked to compare, along the bottom.
pub fn compare_bar() -> Html {
    html! { bd-compare-bar data-store-href="/store" {} }
}

/// Products saved on this device; `<bd-wishlist>` draws them there.
pub fn wishlist() -> Html {
    html! {
        (lead("Shop", "Wishlist", Some("Products you saved on this device.")))
        bd-wishlist { p class="bd-loading" { "Loading your wishlist…" } }
    }
}

/// `{ ids, columns: [{ product, rating }] }` for `<bd-compare>`.
pub fn compare(data: &Value) -> Html {
    html! {
        (lead("Shop", "Compare", Some("Up to four products side by side.")))
        bd-compare { script type="application/json" { (data) } }
    }
}

/// Back from Stripe.
pub fn order(paid: bool, email: Option<&str>) -> Html {
    let title = if paid {
        "Thank you for your order"
    } else {
        "Your order"
    };
    let sub = match email {
        Some(email) if paid => {
            format!("Your payment went through. A receipt is on its way to {email}.")
        }
        _ if paid => "Your payment went through.".to_owned(),
        _ => "We're confirming your payment. You'll get an email when it's done.".to_owned(),
    };
    html! {
        (lead("Shop", title, Some(&sub)))
        p { a class="bd-btn" href="/store" { "Continue shopping" } }
    }
}

pub fn cart(cart: &Cart) -> Html {
    let currency = cart.currency.as_deref();
    html! {
        h1 { "Cart" }
        @if cart.items.is_empty() {
            p class="muted" { "Your cart is empty. " a href="/store" { "Browse the store" } "." }
        } @else {
            ul class="cart-lines" { @for item in &cart.items { (cart_line(item, currency)) } }
            p class="total" { "Subtotal: " (money::amount(cart.subtotal, currency)) }
            form method="post" action="/cart/clear" { button type="submit" { "Clear" } }
            form method="post" action="/cart/checkout" {
                button type="submit" class="button" { "Checkout" }
            }
        }
    }
}

fn cart_line(item: &CartItem, currency: Option<&str>) -> Html {
    let name = item.product_name.as_deref().filter(|n| !n.is_empty());
    let variant = item.variant_title.as_deref().filter(|n| !n.is_empty());
    html! {
        li {
            span { (name.unwrap_or("Item")) @if let Some(variant) = variant { " · " (variant) } } " "
            span class="muted" { (money::amount(item.unit_price, currency)) " each × " (item.quantity) }
        }
    }
}

/// What a product's page says when there's no product to show.
pub fn no_product(connected: bool, lapsed: bool) -> Html {
    if !connected {
        return not_connected();
    }
    if lapsed {
        return unavailable();
    }
    html! {
        div class="bd-empty" {
            "That product isn't available. " a href="/store" { "Browse the store" }
        }
    }
}
