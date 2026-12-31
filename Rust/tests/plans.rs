//! The plans page, buying a plan, the paywall and the members page.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;
mod support;

use std::sync::{Arc, Mutex};

use bd_starter::bd::models::SubscriptionPlan;
use bd_starter::bd::paywall::PaywallAccess;
use bd_starter::bd::plans::{Period, PlanPage};
use bd_starter::views::plans::{paywall_href, paywall_notice};
use serde_json::{Value, json};
use stub::{Bd, Browser};
use support::{Tally, diff, fixture};

const SECRET: &str = "thank you for being one";
const PAYWALL: &str = "GET customer-portal/paywall";
const CHECKOUT: &str = "POST subscriptions/p2/checkout";

/// What BD answers now, which a test can change.
#[derive(Clone)]
struct Answers {
    plans: (u16, Value),
    paywall: (u16, Value),
    checkout: (u16, Value),
}

fn yes() -> (u16, Value) {
    (200, json!({ "allowed": true, "reason": "plan" }))
}

fn no() -> (u16, Value) {
    (200, json!({ "allowed": false, "reason": "upgrade" }))
}

/// Every kind of price.
fn real_plans() -> (u16, Value) {
    let items = fixture("plans-parity.json")["cases"][2]["items"].clone();
    (200, json!({ "items": items }))
}

async fn site() -> (Bd, Browser, Arc<Mutex<Answers>>) {
    let answers = Arc::new(Mutex::new(Answers {
        plans: (200, json!({ "items": [] })),
        paywall: yes(),
        checkout: (200, json!({ "stripeUrl": "https://pay.test/1" })),
    }));
    let now = answers.clone();
    let bd = Bd::start(move |call| {
        let now = now.lock().unwrap().clone();
        match call.path.split('?').next().unwrap() {
            "subscriptions" => now.plans,
            "customer-portal/paywall" => now.paywall,
            "subscriptions/p2/checkout" => now.checkout,
            _ => (404, json!({})),
        }
    })
    .await;
    let browser = bd.browser();
    (bd, browser, answers)
}

fn sign_in(browser: &mut Browser, token: &str) {
    browser.cookie = format!("bd_session={token}");
}

#[test]
fn shows_what_the_sdk_shows() {
    let mut tally = Tally::new("plans-parity.json", "cases");
    for case in tally.cases() {
        let items: Vec<SubscriptionPlan> = serde_json::from_value(case["items"].clone()).unwrap();
        let period = Period::from_query(case["period"].as_str());
        let got = serde_json::to_value(PlanPage::new(&items, period)).unwrap();
        let wrong = diff(&got, &case["page"], 0.0, "$");
        tally.check(&case, wrong.is_none(), &wrong);
    }
    tally.finish();
}

#[tokio::test]
async fn samples_until_a_plan_is_published() {
    let (bd, browser, answers) = site().await;
    let page = browser.get("/subscriptions").await;
    page.has("These are sample plans.")
        .has("$49.00")
        .has("14-day free trial")
        .has("Compare plans")
        .lacks("/checkout");
    let page = browser.get("/subscriptions?billing=year").await;
    page.has("$490.00").lacks("$49.00");
    assert!(!bd.calls_to("GET subscriptions?include=prices").is_empty());

    // The first real plan shows on the next visit.
    answers.lock().unwrap().plans = real_plans();
    let page = browser.get("/subscriptions").await;
    page.has("Crew").lacks("sample");
}

#[tokio::test]
async fn a_failed_call_shows_an_error_and_no_samples() {
    let (_, browser, answers) = site().await;
    for failed in [
        (500, json!({})),
        (403, json!({})),
        (200, json!({ "odd": true })),
    ] {
        answers.lock().unwrap().plans = failed;
        let page = browser.get("/subscriptions").await;
        page.has("We couldn't load the plans")
            .lacks("sample plans")
            .lacks("$49.00");
    }
}

#[tokio::test]
async fn every_way_to_pay() {
    let (_, browser, answers) = site().await;
    answers.lock().unwrap().plans = real_plans();
    let page = browser.get("/subscriptions").await;
    for text in [
        "One &lt;van&gt; &amp; a phone.",
        "Recommended",
        "50% off for 3 months",
        "plus $5.00 per rep, at least 3",
        "Coming soon",
        "value=\"p2m\"",
        "$129.00",
        "/3 months",
        "value=\"p2q\"",
        "$999.00",
        "value=\"p2l\"",
        "<td><span class=\"plan-tag\">Coming soon</span></td>",
    ] {
        page.has(text);
    }
    let page = browser.get("/subscriptions?billing=year").await;
    page.has("value=\"p2y\"")
        .has("billing=year\" aria-current=\"true\"");
}

#[tokio::test]
async fn checkout_goes_out_as_the_customer() {
    let (bd, mut browser, _) = site().await;
    sign_in(&mut browser, "tok");
    let form = [
        ("priceId", "p2y"),
        ("billing", "year"),
        ("amountCents", "1"),
    ];
    let sent = browser.post("/subscriptions/p2/checkout", &form).await;
    assert_eq!(sent.status, 303);
    assert_eq!(sent.header("location"), "https://pay.test/1");
    let call = &bd.calls_to(CHECKOUT)[0];
    assert_eq!(call.header("x-bd-session-token"), Some("tok"));
    let back = "https://shop.example/subscriptions?billing=year&status=";
    assert_eq!(
        call.body,
        json!({
            "priceId": "p2y",
            "successUrl": format!("{back}success"),
            "cancelUrl": format!("{back}cancelled"),
        })
    );
}

#[tokio::test]
async fn checkout_signed_out_or_refused() {
    let (bd, mut browser, answers) = site().await;
    let sign_in_first = "/my-account?next=%2Fsubscriptions%3Fbilling%3Dyear";
    let form = [("priceId", "p2y"), ("billing", "year")];
    let sent = browser.post("/subscriptions/p2/checkout", &form).await;
    assert_eq!(sent.header("location"), sign_in_first);
    assert!(bd.calls_to(CHECKOUT).is_empty());

    sign_in(&mut browser, "old");
    answers.lock().unwrap().checkout = (401, json!({}));
    let sent = browser.post("/subscriptions/p2/checkout", &form).await;
    assert_eq!(sent.header("location"), sign_in_first);

    let held = json!({ "message": "You already have this plan." });
    answers.lock().unwrap().checkout = (409, held);
    let page = browser.post("/subscriptions/p2/checkout", &form).await;
    assert_eq!(page.status, 422);
    page.has("You already have this plan.");

    answers.lock().unwrap().checkout = (500, json!({ "message": "stack trace" }));
    let page = browser.post("/subscriptions/p2/checkout", &form).await;
    page.has("We couldn't start your checkout.")
        .lacks("stack trace");
}

#[tokio::test]
async fn members_signed_out_goes_to_sign_in_and_back() {
    let (bd, mut browser, answers) = site().await;
    let page = browser.get("/members?a=1").await;
    assert_eq!(page.status, 303);
    assert_eq!(
        page.header("location"),
        "/my-account?next=%2Fmembers%3Fa%3D1"
    );
    page.lacks(SECRET);
    assert!(bd.calls_to(PAYWALL).is_empty());

    sign_in(&mut browser, "old");
    answers.lock().unwrap().paywall = (401, json!({}));
    let page = browser.get("/members").await;
    assert_eq!(page.header("location"), "/my-account?next=%2Fmembers");
}

#[tokio::test]
async fn members_without_a_plan_who_then_pays() {
    let (_, mut browser, answers) = site().await;
    sign_in(&mut browser, "tok");
    answers.lock().unwrap().paywall = no();
    let page = browser.get("/members").await;
    assert_eq!(page.status, 303);
    assert_eq!(page.header("location"), "/subscriptions");
    page.lacks(SECRET);

    // A no isn't kept, so the next page opens.
    answers.lock().unwrap().paywall = yes();
    let page = browser.get("/members").await;
    assert_eq!(page.status, 200);
    assert_eq!(page.header("cache-control"), "no-store");
    page.has(SECRET);
}

#[tokio::test]
async fn stays_closed_when_nobody_can_say() {
    let (_, mut browser, answers) = site().await;
    sign_in(&mut browser, "tok");
    let lapsed = json!({ "available": false, "reason": "payment_required", "message": "x" });
    for odd in [
        (500, json!({})),
        (200, json!({ "allowed": "yes" })),
        (200, json!({ "allowed": 1 })),
        (200, json!({})),
        (200, Value::Null),
        (200, lapsed),
    ] {
        answers.lock().unwrap().paywall = odd;
        let page = browser.get("/members").await;
        assert_eq!(page.status, 503);
        page.has("We couldn't check your plan").lacks(SECRET);
    }
}

#[tokio::test]
async fn a_yes_is_kept_for_that_customer_and_name() {
    let (bd, mut browser, answers) = site().await;
    sign_in(&mut browser, "tok");
    assert_eq!(browser.get("/members").await.status, 200);
    answers.lock().unwrap().paywall = no();
    assert_eq!(browser.get("/members").await.status, 200);
    let calls = bd.calls_to(PAYWALL);
    assert_eq!(calls.len(), 1);
    assert_eq!(calls[0].header("x-bd-session-token"), Some("tok"));

    let client = browser.app.bd.clone().unwrap();
    let ask = |token, name| client.paywall(Some(token), name);
    assert_eq!(ask("tok", None).await, PaywallAccess::Plan);
    assert_eq!(ask("tok", Some("pro")).await, PaywallAccess::Upgrade);
    assert_eq!(bd.calls_to(&format!("{PAYWALL}?name=pro")).len(), 1);
    assert_eq!(ask("other", None).await, PaywallAccess::Upgrade);
    assert_eq!(client.paywall(None, None).await, PaywallAccess::SignIn);
    let fresh = client.paywall_fresh(Some("tok"), None).await;
    assert_eq!(fresh, PaywallAccess::Upgrade);
    assert_eq!(ask("tok", None).await, PaywallAccess::Upgrade);
}

#[test]
fn the_notice_says_what_to_do() {
    let html = |access| paywall_notice(access, Some("/reports?a=1")).into_string();
    assert!(html(PaywallAccess::SignIn).contains("/my-account?next=%2Freports%3Fa%3D1"));
    assert!(html(PaywallAccess::Upgrade).contains("href=\"/subscriptions\""));
    assert!(!html(PaywallAccess::Unavailable).contains("href=\"/subscriptions\""));
    assert!(html(PaywallAccess::Staff).is_empty());
    assert_eq!(paywall_href(PaywallAccess::Plan, None), None);
}
