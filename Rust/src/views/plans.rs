//! The plans, what's shown in place of something only paying customers see,
//! and the members page.

use maud::{Html, html};

use super::layout::{notice, problem};
use crate::bd::client::esc;
use crate::bd::paywall::PaywallAccess;
use crate::bd::plans::{Plan, PlanPage, Price};
use crate::web::link;

pub const PLANS_PATH: &str = "/subscriptions";
pub const SIGN_IN_PATH: &str = "/my-account";
pub const PLAN_STYLES: &[&str] = &["/bd-pages.css", "/bd-shop.css", "/bd-plans.css"];

/// What the visitor just did, from checkout's way back (`?status=`).
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Back {
    Paid,
    Cancelled,
}

impl Back {
    pub fn from_query(value: Option<&str>) -> Option<Self> {
        match value {
            Some("success") => Some(Back::Paid),
            Some("cancelled") => Some(Back::Cancelled),
            _ => None,
        }
    }
}

/// `page` is nothing when BD couldn't be read. Monthly / Yearly is a pair of
/// links and every buy button posts, so it all works without JavaScript.
pub fn plans(page: Option<&PlanPage>, back: Option<Back>, failed: Option<&str>) -> Html {
    html! {
        div class="plans" {
            h1 { "Plans" }
            p class="muted" {
                "Pick the one that suits you. You can change or cancel it from your account."
            }
            @match back {
                Some(Back::Paid) => p class="notice" role="status" {
                    "Thank you. Your plan will show on " a href="/my-account" { "your account" } " in a moment."
                },
                Some(Back::Cancelled) => (notice("You left before paying, so nothing was charged.")),
                None => {}
            }
            @if let Some(failed) = failed { (problem(failed)) }
            @match page {
                Some(page) => (offers(page)),
                None => (problem("We couldn't load the plans just now. Please try again in a minute.")),
            }
        }
    }
}

fn offers(page: &PlanPage) -> Html {
    let with_features = page.plans.iter().filter(|p| !p.features.is_empty());
    html! {
        @if page.is_sample {
            p class="plans-note" {
                "These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here."
            }
        }
        @if !page.periods.is_empty() {
            nav class="plans-switch" aria-label="How often you pay" {
                @for period in &page.periods {
                    a href=(link(PLANS_PATH, &[("billing", Some(period.id.id()))]))
                        aria-current=[period.selected.then_some("true")] { (period.label) }
                }
            }
        }
        ul class="plans-list" {
            @for plan in &page.plans { (card(plan, page)) }
        }
        @if with_features.count() > 1 { (comparison(page)) }
    }
}

fn card(plan: &Plan, page: &PlanPage) -> Html {
    html! {
        li class={ "plan-card" @if plan.is_featured { " plan-card--featured" } } {
            @if let Some(image) = &plan.image_url { img src=(image) alt="" loading="lazy"; }
            div class="plan-card__head" {
                h2 { (plan.name) }
                @if plan.is_featured { span class="plan-tag plan-tag--featured" { "Recommended" } }
            }
            @if let Some(tagline) = &plan.tagline { p class="muted" { (tagline) } }
            @if let Some(price) = &plan.price {
                p class="plan-card__price" { strong { (price.amount) } (price.per) }
                @if let Some(promotion) = &price.promotion { p { (promotion) } }
            }
            @if let Some(per_person) = &plan.per_person { p class="muted" { (per_person) } }
            @if let Some(trial) = &plan.trial { p { (trial) } }
            @if let Some(description) = &plan.description { p { (description) } }
            @if !plan.features.is_empty() {
                ul class="plan-card__features" {
                    @for feature in &plan.features {
                        li {
                            (feature.text)
                            @if feature.coming_soon { " " span class="plan-tag" { "Coming soon" } }
                        }
                    }
                }
            }
            @if page.is_sample {
                div class="plan-card__buy" {
                    button type="button" disabled { "Sample plan" }
                    @for price in &plan.other_prices {
                        p { (price.label) ": " (price.amount) (price.per) }
                    }
                }
            } @else if let Some(price) = &plan.price {
                form class="plan-card__buy" method="post"
                    action={ (PLANS_PATH) "/" (esc(&plan.id)) "/checkout" } {
                    input type="hidden" name="billing" value=(page.period.id());
                    button name="priceId" value=(price.id) { "Choose " (plan.name) }
                    @for price in &plan.other_prices { (other(price, &plan.name)) }
                }
            }
        }
    }
}

fn other(price: &Price, plan: &str) -> Html {
    html! {
        div class="plan-card__other" {
            p { (price.label) ": " strong { (price.amount) } (price.per) }
            @if let Some(promotion) = &price.promotion { p class="muted" { (promotion) } }
            button class="plan-quiet" name="priceId" value=(price.id) {
                "Choose " (price.label) span class="plans-unseen" { " for " (plan) }
            }
        }
    }
}

fn comparison(page: &PlanPage) -> Html {
    html! {
        section class="plans-compare" {
            h2 id="compare-plans" { "Compare plans" }
            div class="plans-compare__scroll" role="region" aria-labelledby="compare-plans" tabindex="0" {
                table {
                    thead {
                        tr { td {} @for plan in &page.plans { th scope="col" { (plan.name) } } }
                    }
                    tbody {
                        @for row in &page.comparison {
                            tr {
                                th scope="row" { (row.text) }
                                @for plan in &page.plans {
                                    td {
                                        @match plan.features.iter().find(|f| f.text == row.text) {
                                            Some(f) if f.coming_soon => span class="plan-tag" { "Coming soon" },
                                            has => {
                                                span aria-hidden="true" { @if has.is_some() { "✓" } @else { "–" } }
                                                span class="plans-unseen" { @if has.is_some() { "Yes" } @else { "No" } }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

/// Where someone who can't get in can do something about it. `back` is the
/// page they wanted.
pub fn paywall_href(access: PaywallAccess, back: Option<&str>) -> Option<String> {
    match access {
        PaywallAccess::SignIn => Some(link(SIGN_IN_PATH, &[("next", back)])),
        PaywallAccess::Upgrade => Some(PLANS_PATH.to_owned()),
        // Not the plans page when nobody could say: they may have paid.
        _ => None,
    }
}

/// In place of what's kept for paying customers. Nothing when they're in.
pub fn paywall_notice(access: PaywallAccess, back: Option<&str>) -> Html {
    let (title, body, action) = match access {
        PaywallAccess::Plan | PaywallAccess::Unlock | PaywallAccess::Staff => return html! {},
        PaywallAccess::SignIn => (
            "Sign in to see this",
            "This is for customers with a plan. Sign in to check yours.",
            "Sign in",
        ),
        PaywallAccess::Upgrade => (
            "This is part of a paid plan",
            "Choose a plan to open it.",
            "See plans",
        ),
        PaywallAccess::Unavailable => (
            "We couldn't check your plan",
            "Please try again in a minute.",
            "",
        ),
    };
    html! {
        link rel="stylesheet" href="/bd-plans.css";
        section class="bd-paywall" {
            h2 { (title) }
            p { (body) }
            @if let Some(href) = paywall_href(access, back) {
                p { a class="button bd-paywall__action" href=(href) { (action) } }
            }
        }
    }
}

/// Only customers with a plan get this far: see `/members` in `crate::app`.
pub fn members() -> Html {
    html! {
        h1 { "Members" }
        p { "Welcome. This page is only for customers with a plan, so thank you for being one." }
        p { "You can see, change or cancel your plan on " a href="/my-account" { "your account" } "." }
    }
}
