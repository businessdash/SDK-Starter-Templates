//! The business's reviews, and writing one.

use axum::body::Bytes;
use axum::extract::State;
use axum::http::StatusCode;
use axum::response::Response;
use maud::Html;
use serde_json::{Value, json};

use super::home::home_bundle;
use crate::app::{App, Site};
use crate::bd::client::BdError;
use crate::bd::models::ReviewList;
use crate::bd::reviews::{self as rules, PAGE_SIZE};
use crate::views::layout::Page;
use crate::views::reviews as view;
use crate::web::{Visit, json_body, refused, reply, text};

/// The most "Show more" asks for.
const MOST: usize = 200;

pub async fn page(State(app): State<App>, visit: Visit) -> Html {
    let Some(bd) = &app.bd else {
        return Page::new("Reviews")
            .styles(view::STYLES)
            .wide()
            .show(&app, view::not_connected());
    };
    let source = rules::source_param(visit.query("source"));
    let asked = visit.query("shown").and_then(|n| n.parse().ok());
    let shown: usize = asked.unwrap_or(PAGE_SIZE).clamp(PAGE_SIZE, MOST);
    let shown = shown - shown % PAGE_SIZE;
    let tags = ["bd:reviews"];
    let key = format!("reviews:{}:{shown}", source.unwrap_or("all"));
    let list = app.cache.fetch(&key, &tags, ReviewList::default(), async {
        first_reviews(&app, shown, source).await
    });
    // The platforms to filter by, from the newest 50.
    let newest = app
        .cache
        .fetch("reviews:sources", &tags, Vec::new(), async {
            Ok(bd.reviews(50, 0, None).await?.items)
        });
    let customer = async { bd.customer(visit.session()?).await };
    let (list, newest, bundle, customer) = tokio::join!(list, newest, home_bundle(&app), customer);

    let total = list.total_count.and_then(|n| u64::try_from(n).ok());
    let summary = rules::summarize(bundle.get("reviews"), total.unwrap_or(0));
    let sources = rules::sources_in(if newest.is_empty() {
        &list.items
    } else {
        &newest
    });
    let wall = view::Wall {
        summary: &summary,
        signed_in: customer.is_some(),
        sources: &sources,
        source,
        reviews: &list.items,
        more: (list.next_offset.is_some() && shown < MOST).then_some(shown + PAGE_SIZE),
    };
    Page::new("Reviews")
        .styles(view::STYLES)
        .script(Some(view::SCRIPT))
        .wide()
        .show(&app, view::wall(&wall))
}

/// The first `shown`, newest first, up to 50 at a time.
async fn first_reviews(
    app: &Site,
    shown: usize,
    source: Option<&str>,
) -> Result<ReviewList, BdError> {
    let mut all = ReviewList {
        next_offset: Some(0),
        ..ReviewList::default()
    };
    while let Some(offset) = all.next_offset.and_then(|n| usize::try_from(n).ok())
        && all.items.len() < shown
    {
        let limit = (shown - all.items.len()).min(50);
        let page = app.bd()?.reviews(limit, offset, source).await?;
        all.total_count = page.total_count.or(all.total_count);
        all.next_offset = page.next_offset.filter(|_| !page.items.is_empty());
        all.items.extend(page.items);
    }
    Ok(all)
}

/// `{ rating, title, body }` from `<bd-review-writer>`, for the signed-in
/// customer. It shows once the business approves it.
pub async fn write(State(app): State<App>, visit: Visit, body: Bytes) -> Response {
    let input: Value = match json_body(&visit, &body) {
        Ok(input) => input,
        Err(refusal) => return *refusal,
    };
    let Some(bd) = &app.bd else {
        return refused(
            StatusCode::SERVICE_UNAVAILABLE,
            "Reviews aren't connected yet.",
        );
    };
    let sign_in = || refused(StatusCode::UNAUTHORIZED, "Sign in to write a review.");
    let Some(session) = visit.session() else {
        return sign_in();
    };
    let Some(me) = bd.customer(session).await else {
        return sign_in();
    };
    let review = match rules::check(&input) {
        Ok(review) => review,
        Err(problem) => return refused(StatusCode::BAD_REQUEST, problem),
    };
    let portal = bd.portal(session, text(&me, "/organizationId"));
    match portal.submit_review(&review).await {
        Ok(_) => reply(StatusCode::OK, json!({ "ok": true })),
        Err(error) => {
            eprintln!("review: {error}");
            refused(
                StatusCode::BAD_GATEWAY,
                "Couldn't send your review. Try again.",
            )
        }
    }
}
