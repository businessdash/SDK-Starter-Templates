//! One product's page, as it opens: the first variant that can be bought and
//! nothing else chosen.
//!
//! `<bd-gallery>` and `<bd-product-form>` (`Public/shop/shop-elements.js`)
//! take over from there. They find the parts by their `data-bd-*` attributes,
//! so move, restyle or drop any of them.

use std::collections::HashMap;

use maud::{Html, html};
use serde_json::{Value, json};

use super::layout::stars;
use super::store::compare_bar;
use crate::bd::client::esc;
use crate::bd::money;
use crate::bd::shop::{self, OptionGroup, Price, ProductView};
use crate::dates;
use crate::forms::js;
use crate::web::text;

/// What BD sent for the page.
pub struct Parts<'a> {
    pub product: &'a Value,
    /// `{ items, totalCount, avgRating }`.
    pub reviews: &'a Value,
    pub addons: &'a [Value],
    pub related: &'a [Value],
    /// Where "Show more reviews" goes, when there are more.
    pub more_reviews: Option<&'a str>,
}

pub fn detail(parts: &Parts<'_>) -> Html {
    let view = shop::product_view(parts.product);
    let variant = view
        .default_variant()
        .map(|v| v.id.clone())
        .unwrap_or_default();
    let price = view.price_for(&variant, &HashMap::new());
    let saved = json!(view.summary(&variant, &HashMap::new())).to_string();
    let average = number(parts.reviews, "avgRating").unwrap_or(0.0);
    let total = number(parts.reviews, "totalCount").unwrap_or(0.0) as i64;
    html! {
        (breadcrumbs(&view))
        div class="product-detail" {
            (gallery(&view, &variant))
            div class="product-detail__info bd-card" {
                div {
                    @if let Some(category) = &view.category_name {
                        p class="product-detail__eyebrow" { (category) }
                    }
                    h1 { (view.name) }
                    @if total > 0 {
                        a class="product-detail__rating" href="#reviews" {
                            (stars(average)) span { (format!("{average:.1}")) " · " (total) " reviews" }
                        }
                    }
                }
                bd-product-form data-add-url="/api/bd/cart/add" data-cart-href="/cart" {
                    script type="application/json" { (json!({ "product": parts.product })) }
                    (price_line(&price))
                    @if !view.description.is_empty() {
                        p class="product-detail__desc" { (view.description) }
                    }
                    (variants(&view, &variant))
                    @for group in view.all_option_groups() { (options(&group, &variant)) }
                    (stock(price.stock))
                    div class="buy" {
                        (quantity(price.stock))
                        button class="bd-btn buy__add" data-bd-add disabled[!price.ready] type="button" {
                            @if price.amount.is_none() { "Sold out" }
                            @else if price.ready { "Add to cart" }
                            @else { "Choose options" }
                        }
                    }
                    div class="product-detail__msg" data-bd-notice hidden role="status" {
                        span data-bd-notice-text {}
                        a class="bd-btn bd-btn--ghost" data-bd-notice-link href="/cart" { "View cart" }
                    }
                    div class="product-detail__tools" {
                        bd-save-buttons data-product=(saved) {}
                        bd-share data-title=(view.name) {
                            button class="share" data-bd-share type="button" {
                                span aria-hidden="true" { "↗" } " Share"
                            }
                            span class="share__note" data-bd-share-note hidden role="status" {}
                        }
                    }
                    ul class="policies" {
                        li { "Secure checkout with Stripe" }
                        li { "Questions? " a href="/#contact" { "Ask us" } " before you buy" }
                    }
                }
            }
        }
        (specs(&view))
        (addons(parts.addons))
        (reviews(parts, average, total))
        (related(parts.related))
        // What this browser opened before; this product joins it.
        bd-recently-viewed data-product=(saved) data-store-href="/store" {}
        (compare_bar())
    }
}

fn number(value: &Value, key: &str) -> Option<f64> {
    value.get(key).and_then(Value::as_f64)
}

fn breadcrumbs(view: &ProductView) -> Html {
    html! {
        nav aria-label="Breadcrumb" class="crumbs" {
            a href="/store" { "Store" } " "
            @if let Some(id) = &view.category_id {
                span aria-hidden="true" { "/" } " "
                a href={ "/store?category=" (esc(id)) } {
                    (view.category_name.as_deref().unwrap_or("Category"))
                } " "
            }
            span aria-hidden="true" { "/" } " "
            span aria-current="page" { (view.name) }
        }
    }
}

/// A set of photos for the product, then one per variant with its own.
fn gallery(view: &ProductView, variant: &str) -> Html {
    let sets = view.photo_sets();
    let own = sets.iter().any(|set| set.variant_id == variant);
    let shown = if own { variant } else { "" };
    html! {
        bd-gallery data-product-id=(view.id) {
            @for set in &sets {
                @let hidden = set.variant_id != shown;
                @let many = set.photos.len() > 1;
                div class="gallery" data-bd-photos-for=(set.variant_id) hidden[hidden] {
                    div class="gallery__main" {
                        @if let Some(main) = set.photos.first() {
                            img alt=(view.name) data-bd-main loading=[hidden.then_some("lazy")]
                                referrerpolicy="no-referrer" src=(main);
                        } @else {
                            div class="gallery__placeholder" { "No photo yet" }
                        }
                        @if many {
                            button aria-label="Previous photo" class="gallery__step gallery__step--prev"
                                data-bd-step="-1" type="button" { "‹" }
                            button aria-label="Next photo" class="gallery__step gallery__step--next"
                                data-bd-step="1" type="button" { "›" }
                        }
                    }
                    @if many {
                        div class="gallery__thumbs" {
                            @for (i, photo) in set.photos.iter().enumerate() {
                                button aria-current=(i == 0) type="button" data-bd-photo=(i)
                                    aria-label={ "Photo " (i + 1) " of " (set.photos.len()) }
                                    class={ "gallery__thumb" @if i == 0 { " gallery__thumb--on" } } {
                                    img alt="" loading="lazy" referrerpolicy="no-referrer" src=(photo);
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

/// `<bd-product-form>` keeps this current as options and the quantity change.
fn price_line(price: &Price) -> Html {
    let from = price.amount.is_some() && price.from;
    html! {
        p class="product-detail__price" data-bd-price {
            span class="product-detail__from" data-bd-from hidden[!from] { "From" } " "
            span data-bd-amount {
                @if price.amount.is_some() { (money::amount(price.amount, None)) } @else { "Sold out" }
            }
            span class="product-detail__each" data-bd-each hidden {}
        }
    }
}

/// A button per variant, unless there's only one. Its price shows while it has
/// no options of its own.
fn variants(view: &ProductView, chosen: &str) -> Html {
    let show_prices = view.option_groups_for(chosen).is_empty();
    html! {
        @if view.variants.len() > 1 {
            fieldset class="choice" {
                legend class="bd-label" { "Option" }
                div class="choice__values" {
                    @for variant in &view.variants {
                        @let on = variant.id == chosen;
                        button aria-pressed=(on) class={ "choice__value" @if on { " choice__value--on" } }
                            data-bd-variant=(variant.id) disabled[!variant.available] type="button" {
                            (variant.name)
                            @if variant.price.is_some() {
                                small data-bd-variant-price hidden[!show_prices] {
                                    " " (money::amount(variant.price, None))
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

/// One option group. Another variant's groups start hidden.
fn options(group: &OptionGroup, variant: &str) -> Html {
    let own = group.variant_id.as_deref();
    html! {
        fieldset class="choice" data-bd-for-variant=[own] data-bd-group=(group.id)
            hidden[own.is_some_and(|id| id != variant)] {
            legend class="bd-label" {
                (group.title) span class="choice__picked" data-bd-picked hidden {}
            }
            div class="choice__values" {
                @for value in &group.values {
                    button aria-pressed="false" class="choice__value" data-bd-value=(value.id)
                        disabled[!value.available] title=[(!value.available).then_some("Sold out")]
                        type="button" { (value.value) }
                }
            }
        }
    }
}

fn stock(left: Option<f64>) -> Html {
    let low = left.filter(|n| *n > 0.0 && *n <= 5.0);
    html! {
        p class="product-detail__stock" data-bd-stock hidden[low.is_none()] {
            @if let Some(n) = low { "Only " (js::number_string(n)) " left" }
        }
    }
}

fn quantity(stock: Option<f64>) -> Html {
    html! {
        div aria-label="Quantity" class="qty" role="group" {
            button aria-label="One fewer" data-bd-qty="-1" disabled type="button" { "−" }
            span aria-live="polite" data-bd-qty-value { "1" }
            button aria-label="One more" data-bd-qty="1"
                disabled[stock.is_some_and(|n| n <= 1.0)] type="button" { "+" }
        }
    }
}

fn specs(view: &ProductView) -> Html {
    html! {
        @if !view.features.is_empty() || !view.specs.is_empty() {
            section class="product-section" id="specs" {
                h2 class="product-section__title" { "Details" }
                @if !view.features.is_empty() {
                    ul class="features" { @for feature in &view.features { li { (feature) } } }
                }
                @for group in &view.specs {
                    table class="specs" {
                        caption { (group.name) }
                        tbody {
                            @for row in &group.rows {
                                tr { th scope="row" { (row.label) } td { (row.value) } }
                            }
                        }
                    }
                }
            }
        }
    }
}

/// "Complete your purchase": `<bd-addon>` adds one to the cart.
fn addons(addons: &[Value]) -> Html {
    html! {
        @if !addons.is_empty() {
            section class="product-section" {
                h2 class="product-section__title" { "Complete your purchase" }
                div class="addon-grid" {
                    @for addon in addons {
                        @let name = text(addon, "/addonName").unwrap_or_default();
                        div class="addon-card bd-card" {
                            div class="addon-card__media" {
                                @if let Some(image) = text(addon, "/imageUrl") {
                                    img alt=(name) loading="lazy" referrerpolicy="no-referrer" src=(image);
                                } @else {
                                    div class="addon-card__noimg" { "No image" }
                                }
                            }
                            div class="addon-card__body" {
                                @if let Some(group) = text(addon, "/groupLabel") {
                                    span class="addon-card__group" { (group) }
                                }
                                p class="addon-card__name" { (name) }
                                @if let Some(cents) = number(addon, "priceCents") {
                                    span class="addon-card__price" { (money::cents(Some(cents as i64), None)) }
                                }
                            }
                            bd-addon data-add-url="/api/bd/cart/add"
                                data-product-id=(text(addon, "/addonProductId").unwrap_or_default())
                                data-variant-id=[shop::addon_variant(addon)] {
                                button class="bd-btn bd-btn--ghost addon-card__add" data-bd-add type="button" { "Add" }
                            }
                        }
                    }
                }
            }
        }
    }
}

fn reviews(parts: &Parts<'_>, average: f64, total: i64) -> Html {
    let items = parts.reviews.get("items").and_then(Value::as_array);
    let items = items.map(Vec::as_slice).unwrap_or_default();
    html! {
        section class="product-section" id="reviews" {
            h2 class="product-section__title" { "Reviews" }
            @if items.is_empty() {
                p class="reviews__none" { "No reviews yet." }
            } @else {
                p class="reviews__summary" {
                    (stars(average)) strong { (format!("{average:.1}")) " out of 5" }
                    span { "from " (total) " reviews" }
                }
                div class="review-list" {
                    @for review in items {
                        article class="review" {
                            div class="review__head" {
                                (stars(number(review, "rating").unwrap_or(0.0)))
                                span class="review__name" {
                                    (text(review, "/reviewerName").unwrap_or("Verified buyer"))
                                }
                                span class="review__date" { (dates::short(text(review, "/createdAt"))) }
                            }
                            @if let Some(title) = text(review, "/title") { p class="review__title" { (title) } }
                            @if let Some(body) = text(review, "/content").or(text(review, "/body")) {
                                p class="review__body" { (body) }
                            }
                        }
                    }
                }
                @if let Some(href) = parts.more_reviews {
                    a class="bd-btn bd-btn--ghost reviews__more" href=(href) { "Show more reviews" }
                }
            }
        }
    }
}

fn related(items: &[Value]) -> Html {
    html! {
        @if !items.is_empty() {
            section class="product-rail" {
                h2 class="product-rail__title" { "You may also like" }
                ul class="product-rail__row" {
                    @for item in items {
                        // Dollars here, unlike the store's cards.
                        @let price = number(item, "minPriceDollars");
                        li {
                            a class="bd-card product-rail__card"
                                href={ "/store/" (esc(text(item, "/id").unwrap_or_default())) } {
                                @if let Some(image) = text(item, "/coverImageUrl") {
                                    img alt="" loading="lazy" referrerpolicy="no-referrer" src=(image);
                                } @else {
                                    span aria-hidden="true" class="product-rail__noimg" {}
                                }
                                span class="product-rail__name" { (text(item, "/name").unwrap_or_default()) }
                                @if price.is_some() {
                                    span class="product-rail__price" { (money::amount(price, None)) }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
