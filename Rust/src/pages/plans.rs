//! The plans, buying one, the paywall and the members page.

use axum::Form;
use axum::extract::{Path, Request, State};
use axum::http::{Method, StatusCode};
use axum::middleware::Next;
use axum::response::{IntoResponse, Response};
use serde::Deserialize;

use super::home::cart_count;
use crate::app::{App, Site};
use crate::bd::client::BdError;
use crate::bd::models::SubscriptionPlan;
use crate::bd::paywall::PaywallAccess;
use crate::bd::plans::{Period, PlanPage};
use crate::views::layout::Page;
use crate::views::plans as view;
use crate::web::{Visit, link, no_store, redirect, safe_path};

const FAILED: &str = "We couldn't start your checkout. Please try again in a minute.";

pub async fn page(State(app): State<App>, visit: Visit) -> Response {
    let period = Period::from_query(visit.query("billing"));
    draw(&app, &visit, period, None).await
}

async fn draw(app: &Site, visit: &Visit, period: Period, failed: Option<&str>) -> Response {
    let (published, count) = tokio::join!(published(app), cart_count(app, visit));
    let plans = published.map(|plans| PlanPage::new(&plans, period));
    let back = view::Back::from_query(visit.query("status"));
    let content = view::plans(plans.as_ref(), back, failed);
    let page = Page::store("Plans", count).styles(view::PLAN_STYLES);
    let mut response = page.show(app, content).into_response();
    if failed.is_some() {
        *response.status_mut() = StatusCode::UNPROCESSABLE_ENTITY;
    }
    response
}

/// The plans for sale: none before the first is published or without keys,
/// and nothing when BD didn't answer.
async fn published(app: &Site) -> Option<Vec<SubscriptionPlan>> {
    const TAG: &str = "bd:subscriptions";
    let load = async { app.bd()?.subscriptions().await };
    match app.cache.try_fetch("subscriptions", &[TAG], load).await {
        Ok(plans) => {
            if plans.is_empty() {
                // Not kept, so the first one published shows straight away.
                app.cache.purge(&[TAG.to_owned()]);
            }
            Some(plans)
        }
        Err(BdError::NotConfigured) => Some(Vec::new()),
        Err(error) => {
            eprintln!("plans: {error}");
            None
        }
    }
}

#[derive(Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Choice {
    price_id: Option<String>,
    billing: Option<String>,
}

/// Off to pay for a plan, as the signed-in customer.
pub async fn checkout(
    State(app): State<App>,
    Path(id): Path<String>,
    visit: Visit,
    Form(choice): Form<Choice>,
) -> Response {
    let period = Period::from_query(choice.billing.as_deref());
    let yearly = (period == Period::Year).then_some("year");
    let here = link(view::PLANS_PATH, &[("billing", yearly)]);
    let sign_in = || redirect(&link(view::SIGN_IN_PATH, &[("next", Some(here.as_str()))]));
    let Some(session) = visit.session() else {
        return sign_in();
    };
    let Some(bd) = &app.bd else {
        return draw(&app, &visit, period, Some(FAILED)).await;
    };
    let back = |status| bd.origin().to_owned() + &link(&here, &[("status", Some(status))]);
    let price = choice.price_id.as_deref().filter(|id| !id.is_empty());
    // BD checks both ids, and takes the amount from the plan.
    let (success, cancel) = (back("success"), back("cancelled"));
    let started = bd.start_plan_checkout(session, &id, price, &success, &cancel);
    match started.await {
        Ok(url) => redirect(&url),
        Err(error) => match (error.status(), error.message()) {
            (Some(401), _) => sign_in(),
            // A plan already held: BD says why in words the customer can act on.
            (Some(..500), Some(message)) => draw(&app, &visit, period, Some(message)).await,
            _ => {
                eprintln!("plan checkout: {error}");
                draw(&app, &visit, period, Some(FAILED)).await
            }
        },
    }
}

pub async fn members(State(app): State<App>) -> Response {
    Page::new("Members")
        .show(&app, view::members())
        .into_response()
}

/// Keeps a route for customers with a plan, by its key or id (`None` is any
/// plan):
///
/// ```ignore
/// .route("/reports", get(reports::page).layer(paid(Some("pro"))))
/// ```
///
/// The page doesn't run at all for someone who can't see it: signed out, they
/// sign in and come back; without the plan, they go to the plans page.
pub async fn paywall(
    State((app, name)): State<(App, Option<&'static str>)>,
    visit: Visit,
    request: Request,
    next: Next,
) -> Response {
    let access = access(&app, &visit, name).await;
    if access.allowed() {
        return no_store(next.run(request).await);
    }
    // A form's address can't be opened after signing in.
    let wanted = request.uri().path_and_query().map(|p| p.as_str());
    let wanted = safe_path(wanted.filter(|_| visit.method == Method::GET));
    match view::paywall_href(access, wanted) {
        Some(href) => redirect(&href),
        None => {
            let content = view::paywall_notice(access, None);
            let page = Page::new("Please try again").show(&app, content);
            no_store((StatusCode::SERVICE_UNAVAILABLE, page).into_response())
        }
    }
}

/// The same answer for part of a page: draw what they paid for when it's
/// `allowed()`, else `views::plans::paywall_notice`. Send that page with
/// `no_store`, since it's one customer's.
pub async fn access(app: &Site, visit: &Visit, name: Option<&str>) -> PaywallAccess {
    match (&app.bd, visit.session()) {
        (_, None) => PaywallAccess::SignIn,
        (None, _) => PaywallAccess::Unavailable,
        (Some(bd), session) => bd.paywall(session, name).await,
    }
}
