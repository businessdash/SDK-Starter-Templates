//! The store: the list with its filters, a product, the wishlist, the
//! comparison and the order.

use axum::extract::{Path, State};
use axum::http::StatusCode;
use axum::response::{IntoResponse, Response};
use maud::Html;
use serde_json::{Value, json};

use super::home::cart_count;
use crate::app::App;
use crate::bd::client::{BdClient, BdError, esc};
use crate::bd::resources::StoreFilters;
use crate::views::layout::Page;
use crate::views::product::{self, Parts};
use crate::views::store as view;
use crate::web::{Visit, text};

/// Reviews shown at first, and how many more each "Show more" adds.
const REVIEWS: usize = 10;

pub async fn index(State(app): State<App>, visit: Visit) -> Html {
    let query: Vec<(&'static str, String)> =
        ["category", "priceMax", "priceMin", "q", "rating", "sort"]
            .into_iter()
            .filter_map(|key| Some((key, visit.query(key)?.to_owned())))
            .collect();
    let value = |name: &str| visit.query(name).map(str::to_owned);
    let sort = view::SORTS
        .iter()
        .map(|(name, _)| *name)
        .find(|name| visit.query("sort") == Some(name))
        .unwrap_or("featured");
    let filters = StoreFilters {
        search: value("q"),
        category_id: value("category"),
        min_price_cents: cents(visit.query("priceMin")),
        max_price_cents: cents(visit.query("priceMax")),
        min_rating: visit
            .query("rating")
            .and_then(|r| r.parse().ok())
            .filter(|r| (1..=5).contains(r)),
        sort: sort.to_owned(),
    };
    let key = format!("storefront:grid:{}", filters.cache_key());
    let tags = ["bd:storefront"];
    let grid = app.cache.fetch(&key, &tags, None, async {
        app.bd()?.product_grid(&filters, 48).await.map(Some)
    });
    let categories = app
        .cache
        .fetch("storefront:categories", &tags, Vec::new(), async {
            app.bd()?.store_categories().await
        });
    let (grid, categories, count) = tokio::join!(grid, categories, cart_count(&app, &visit));
    let listing = view::Listing {
        query: &query,
        sort,
        rating: filters.min_rating,
        grid: grid.as_ref(),
        categories: &categories,
    };
    Page::store("Store", count)
        .wide()
        .show(&app, view::list(app.bd.is_some(), &listing))
}

/// Dollars someone typed, in cents.
fn cents(dollars: Option<&str>) -> Option<i64> {
    let dollars: f64 = dollars?.trim_start_matches('$').parse().ok()?;
    (dollars.is_finite() && dollars >= 0.0).then(|| (dollars * 100.0).round() as i64)
}

pub async fn show(State(app): State<App>, visit: Visit, Path(id): Path<String>) -> Response {
    let asked = visit.query("reviews").and_then(|n| n.parse().ok());
    let shown = asked.unwrap_or(REVIEWS).clamp(REVIEWS, 100);
    let (product, count) = tokio::join!(
        async { app.bd()?.product(&id).await },
        cart_count(&app, &visit)
    );
    let bd = app.bd.as_ref();
    let (Some(bd), Ok(product)) = (bd, &product) else {
        let error = product.err().unwrap_or(BdError::NotConfigured);
        let lapsed = error.is_unavailable();
        // A 404, so the page isn't indexed; the store's bar still shows.
        let status = if bd.is_some() && !lapsed {
            StatusCode::NOT_FOUND
        } else {
            StatusCode::OK
        };
        let page = Page::store("Product · Store", count).wide();
        let page = page.show(&app, view::no_product(bd.is_some(), lapsed));
        return (status, page).into_response();
    };
    // The rest of the page still shows when one of these fails.
    let (reviews, addons, related) = tokio::join!(
        bd.product_reviews(&id, shown),
        bd.product_addons(&id),
        bd.related_products(&id, 6),
    );
    let reviews = reviews.unwrap_or_default();
    let (addons, related) = (addons.unwrap_or_default(), related.unwrap_or_default());
    let total = reviews
        .get("totalCount")
        .and_then(Value::as_u64)
        .unwrap_or(0);
    let more = (total > items(&reviews).len() as u64 && shown < 100)
        .then(|| format!("/store/{}?reviews={}#reviews", esc(&id), shown + REVIEWS));
    let parts = Parts {
        product,
        reviews: &reviews,
        addons: items(&addons),
        related: items(&related),
        more_reviews: more.as_deref(),
    };
    let name = text(product, "/name").unwrap_or("Product");
    Page::store(format!("{name} · Store"), count)
        .wide()
        .show(&app, product::detail(&parts))
        .into_response()
}

fn items(list: &Value) -> &[Value] {
    let items = list.get("items").and_then(Value::as_array);
    items.map(Vec::as_slice).unwrap_or_default()
}

pub async fn wishlist(State(app): State<App>, visit: Visit) -> Html {
    let count = cart_count(&app, &visit).await;
    Page::store("Wishlist · Store", count)
        .wide()
        .show(&app, view::wishlist())
}

/// Up to four products side by side. They come from `?ids=a,b`, so a
/// comparison can be shared; without ids, `<bd-compare>` moves this browser's
/// picks into the address.
pub async fn compare(State(app): State<App>, visit: Visit) -> Html {
    let ids: Vec<&str> = visit
        .query("ids")
        .unwrap_or_default()
        .split(',')
        .map(str::trim)
        .filter(|id| !id.is_empty())
        .take(4)
        .collect();
    let mut columns = Vec::new();
    if let Some(bd) = &app.bd {
        for id in &ids {
            columns.extend(column(bd, id).await);
        }
    }
    let count = cart_count(&app, &visit).await;
    let data = json!({ "ids": ids, "columns": columns });
    Page::store("Compare · Store", count)
        .wide()
        .show(&app, view::compare(&data))
}

async fn column(bd: &BdClient, id: &str) -> Option<Value> {
    let (product, reviews) = tokio::join!(bd.product(id), bd.product_reviews(id, 1));
    let reviews = reviews.unwrap_or_default();
    let count = reviews.get("totalCount").filter(|n| n.as_f64() > Some(0.0));
    let rating = count.map(|count| json!({ "avg": reviews.get("avgRating"), "count": count }));
    Some(json!({ "product": product.ok()?, "rating": rating }))
}

/// Back from Stripe: whether the order is paid.
pub async fn order(State(app): State<App>, visit: Visit) -> Html {
    let status = match (&app.bd, visit.query("session_id")) {
        (Some(bd), Some(session)) => bd.checkout_status(session).await.unwrap_or_default(),
        _ => Default::default(),
    };
    let paid = status.payment_status.as_deref() == Some("paid");
    let email = status.customer_email.as_deref().filter(|e| !e.is_empty());
    let count = cart_count(&app, &visit).await;
    Page::store("Order · Store", count)
        .wide()
        .show(&app, view::order(paid, email))
}
