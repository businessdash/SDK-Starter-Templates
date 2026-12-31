//! The home page, todos and service areas.

use axum::extract::{Path, State};
use axum::http::StatusCode;
use axum::response::{IntoResponse, Response};
use maud::{Html, html};
use serde_json::Value;

use super::forms;
use crate::app::{App, Site};
use crate::bd::seo;
use crate::views::home as view;
use crate::views::layout::Page;
use crate::web::{Visit, safe_href, text};

/// The home page's content from the dashboard, shared with the reviews and
/// updates pages.
pub async fn home_bundle(app: &Site) -> Value {
    app.cache
        .fetch("marketing:home", &["bd:marketing"], Value::Null, async {
            let bd = app.bd()?;
            bd.page_bundle("home").await
        })
        .await
}

pub async fn home(State(app): State<App>) -> Html {
    let products = app.cache.fetch(
        "storefront:featured",
        &["bd:storefront"],
        Vec::new(),
        async {
            let bd = app.bd()?;
            bd.products(6).await
        },
    );
    let (bundle, products, form) =
        tokio::join!(home_bundle(&app), products, forms::contact_form(&app));
    // The sections are `bd.config.ts`'s: hero { headline, subheadline,
    // ctaText, ctaLink }, services { heading } and about { heading, body }. Whatever isn't written yet shows this instead.
    let copy = view::Home {
        headline: text(&bundle, "/sections/hero/data/headline").unwrap_or("A business, in a box."),
        subhead: text(&bundle, "/sections/hero/data/subheadline")
            .unwrap_or("Everything the operation needs, on your own domain."),
        cta_text: text(&bundle, "/sections/hero/data/ctaText").unwrap_or("Browse the store"),
        cta_link: text(&bundle, "/sections/hero/data/ctaLink")
            .and_then(safe_href)
            .unwrap_or("/store"),
        services_title: text(&bundle, "/sections/services/data/heading").unwrap_or("What we offer"),
        about_title: text(&bundle, "/sections/about/data/heading").unwrap_or("About us"),
        about_body: text(&bundle, "/sections/about/data/body").unwrap_or(
            "Tell your story here. This copy lives in the BD dashboard once you're connected.",
        ),
    };
    let head = bundle
        .get("seo")
        .filter(|s| s.is_object())
        .map(|s| seo::head(s, copy.headline, Some(&app.config.origin)));
    Page::new(copy.headline)
        .head(head)
        .script(Some("/shop/form-elements.js"))
        .show(&app, view::home(&copy, &products, &form))
}

/// The units in this visitor's cart, for the store's bar. Each visitor has
/// their own, so it's never cached.
pub async fn cart_count(app: &Site, visit: &Visit) -> i64 {
    let (Some(bd), Some(token)) = (&app.bd, visit.cart()) else {
        return 0;
    };
    let cart = bd.cart(token).await.unwrap_or_default();
    cart.item_count.unwrap_or(0)
}

/// Rows from the org's own database (`bd.data-model.config.ts`).
pub async fn todos(State(app): State<App>) -> Html {
    let todos = app
        .cache
        .fetch("data-model:todos", &["bd:data-model"], Vec::new(), async {
            let bd = app.bd()?;
            bd.all_records("todos").await
        })
        .await;
    Page::new("Todos").show(&app, view::todos(&todos))
}

pub async fn services(State(app): State<App>) -> Html {
    let found = app
        .cache
        .fetch(
            "parallel:variants",
            &["bd:parallel-pages"],
            Value::Null,
            async {
                let bd = app.bd()?;
                bd.parallel_variants("service-area").await
            },
        )
        .await;
    let variants = found.get("variants").and_then(Value::as_array);
    let areas: Vec<_> = variants
        .into_iter()
        .flatten()
        .filter_map(|variant| {
            let service = text(variant, "/service")?;
            let area = text(variant, "/area")?;
            let label = format!("{} in {}", readable(service), readable(area));
            Some((service.to_owned(), area.to_owned(), label))
        })
        .collect();
    Page::new("Service areas").show(&app, view::services(&areas))
}

pub async fn service_area(
    State(app): State<App>,
    Path((service, area)): Path<(String, String)>,
) -> Response {
    let key = format!("parallel:{service}:{area}");
    let page = app
        .cache
        .fetch(&key, &["bd:parallel-pages"], Value::Null, async {
            let bd = app.bd()?;
            let params = [("service", service.as_str()), ("area", area.as_str())];
            bd.render_parallel_page("service-area", &params).await
        })
        .await;
    if !page.is_object() {
        return missing(&app);
    }
    let own = format!("{} in {}", readable(&service), readable(&area));
    let heading = text(&page, "/heading").unwrap_or(&own);
    let title = text(&page, "/meta/title").unwrap_or(heading);
    let head = html! {
        title { (title) }
        @if let Some(about) = text(&page, "/meta/description") {
            meta name="description" content=(about);
        }
        @if let Some(url) = text(&page, "/meta/canonical").filter(|u| u.starts_with("https://")) {
            link rel="canonical" href=(url);
        }
    };
    Page::new(title)
        .head(Some(head))
        .show(&app, view::service_area(heading, &page))
        .into_response()
}

/// "saint-paul" as "Saint Paul".
fn readable(slug: &str) -> String {
    let words = slug.split(['-', '_', ' ']).filter(|w| !w.is_empty());
    let capital = |word: &str| {
        let mut chars = word.chars();
        let first = chars.next().into_iter().flat_map(char::to_uppercase);
        first.chain(chars.as_str().chars()).collect::<String>()
    };
    words.map(capital).collect::<Vec<_>>().join(" ")
}

pub fn missing(app: &Site) -> Response {
    let page = Page::new("Page not found").show(app, view::not_found());
    (StatusCode::NOT_FOUND, page).into_response()
}

pub async fn not_found(State(app): State<App>) -> Response {
    missing(&app)
}
