//! The signed-in account page: the plan, the jobs and their reviews.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use serde_json::{Value, json};
use stub::{Bd, Browser, Call, KEY};

const NOW: &str = "6f1f7a52-8a57-4c1e-9a0b-1b5e3c0d7a11";
const PAST: &str = "0b8c6f3e-2f0d-4c53-8a2e-5b7d9e1f2c22";

fn work() -> Value {
    json!({ "unlinked": false, "jobs": [
        {
            "id": NOW, "name": "Roof <b>repair</b>", "status": "in_progress",
            "startDate": "2026-09-03", "dueDate": "2026-10-01T00:00:00.000Z",
            "statusCompletedAt": null,
        },
        {
            "id": PAST, "name": " ", "status": "done", "startDate": "2026-01-02",
            "dueDate": "2026-02-01", "statusCompletedAt": "2026-01-20T12:00:00.000Z",
        },
    ]})
}

/// A plan that renews, with some of it changed.
fn plan(changes: Value) -> Value {
    let mut plan = json!({
        "hasAccess": true, "cancelledButActive": false, "status": "active",
        "type": "monthly_subscribed", "expiresAt": "2026-11-20T15:00:00.000Z",
        "plan": { "name": "Gold" },
    });
    for (key, value) in changes.as_object().unwrap() {
        plan[key] = value.clone();
    }
    json!({ "subscription": plan, "offerings": [] })
}

/// BD with a signed-in Ada; `more` answers first.
async fn ada(
    more: impl Fn(&Call) -> Option<(u16, Value)> + Send + Sync + 'static,
) -> (Bd, Browser) {
    let bd = Bd::start(move |call| {
        more(call).unwrap_or_else(|| match call.path.as_str() {
            "auth/me" => (
                200,
                json!({
                    "user": { "email": "ada@example.com", "firstName": "Ada" },
                    "organizationId": "org_1",
                }),
            ),
            "customer-portal/work" => (200, work()),
            "customer-portal/subscription" => (200, plan(json!({}))),
            "customer-portal/subscription/cancel" => (200, json!({ "cancelAtPeriodEnd": true })),
            "customer-portal/reviews" => (200, json!({ "id": "r1", "status": "pending" })),
            _ => (404, json!({ "error": "not_found" })),
        })
    })
    .await;
    let mut browser = bd.browser();
    browser.cookie = "bd_session=cust_secret".to_owned();
    (bd, browser)
}

/// `path` answers with this.
fn when(path: &'static str, status: u16, body: Value) -> impl Fn(&Call) -> Option<(u16, Value)> {
    move |call| (call.path == path).then(|| (status, body.clone()))
}

#[tokio::test]
async fn the_page_has_the_plan_and_both_kinds_of_job() {
    let (bd, browser) = ada(|_| None).await;
    let page = browser.get("/my-account").await;
    page.has("Welcome back, Ada.")
        .has("Gold")
        .has("Renews Nov 20, 2026.")
        .has("Cancel plan")
        .has("Roof &lt;b&gt;repair&lt;/b&gt;")
        .has("In Progress · Started Sep 3, 2026 · Due Oct 1, 2026<")
        .has("Service job")
        .has("Done · Completed Jan 20, 2026<")
        .has("★★★★★ (5)")
        .has("/api/bd-auth/delete-account")
        .lacks("<details open")
        .lacks("cust_secret")
        .lacks(KEY);
    assert_eq!(page.header("cache-control"), "no-store");
    let (current, past) = page.body.split_once("Past jobs").unwrap();
    assert!(current.contains("Current jobs") && current.contains(NOW) && !current.contains(PAST));
    assert!(past.contains(PAST) && !past.contains(NOW));
    let call = &bd.calls_to("GET customer-portal/work")[0];
    assert_eq!(call.header("x-bd-session-token"), Some("cust_secret"));
}

#[tokio::test]
async fn no_jobs_no_link_and_no_answer_read_differently() {
    const WORK: &str = "customer-portal/work";
    let none = json!({ "unlinked": false, "jobs": [] });
    let (_, browser) = ada(when(WORK, 200, none)).await;
    let page = browser.get("/my-account").await;
    page.has("You don't have any jobs yet.").lacks("Past jobs");

    let unlinked = json!({ "unlinked": true, "jobs": [] });
    let (_, browser) = ada(when(WORK, 200, unlinked)).await;
    let page = browser.get("/my-account").await;
    page.has("We couldn't find any jobs linked to your account yet.")
        .lacks("You don't have any jobs");

    let (_, browser) = ada(when(WORK, 500, json!({}))).await;
    let page = browser.get("/my-account").await;
    page.has("We couldn't load your jobs just now.")
        .has("Gold")
        .lacks("You don't have any jobs");
}

#[tokio::test]
async fn each_state_of_a_plan() {
    const PLAN: &str = "customer-portal/subscription";
    // The access counts, not the status.
    let ending = plan(json!({ "cancelledButActive": true, "status": "cancelled" }));
    let (_, browser) = ada(when(PLAN, 200, ending)).await;
    let page = browser.get("/my-account").await;
    page.has("It won't renew. You keep everything until Nov 20, 2026.")
        .has("Keep my plan")
        .has("Cancelled");
    // The stored state lags behind what they just did.
    let page = browser.get("/my-account?plan=resumed").await;
    page.has("Cancel plan").has("Renews Nov 20, 2026.");

    let undated = plan(json!({ "expiresAt": null }));
    let (_, browser) = ada(when(PLAN, 200, undated)).await;
    let page = browser.get("/my-account").await;
    page.has("Renews automatically.");
    let page = browser.get("/my-account?plan=cancelled").await;
    page.has("You keep everything.").has("Keep my plan");

    let lifetime = plan(json!({ "type": "lifetime" }));
    let (_, browser) = ada(when(PLAN, 200, lifetime)).await;
    let page = browser.get("/my-account").await;
    page.has("Yours for good. Nothing renews.")
        .lacks("/my-account/plan");

    // No plan, with some on sale.
    let mut gone = plan(json!({ "hasAccess": false }));
    gone["offerings"] = json!([{ "id": "p1", "name": "Gold" }]);
    let never = json!({ "subscription": null, "offerings": [{ "id": "p1", "name": "Gold" }] });
    for body in [gone, never] {
        let (_, browser) = ada(when(PLAN, 200, body)).await;
        let page = browser.get("/my-account").await;
        page.has("Your plan")
            .has("You don't have a plan yet.")
            .has("href=\"/subscriptions\">See plans")
            .has("Current jobs");
    }
}

#[tokio::test]
async fn the_plan_is_left_out_when_there_is_nothing_to_say() {
    const PLAN: &str = "customer-portal/subscription";
    let nothing = json!({ "subscription": null, "offerings": [] });
    for (status, body) in [(200, nothing), (500, json!({}))] {
        let (_, browser) = ada(when(PLAN, status, body)).await;
        let page = browser.get("/my-account").await;
        page.has("Current jobs")
            .lacks("Your plan")
            .lacks("You don't have a plan yet.")
            .lacks("See plans");
        // A change that failed still says so.
        let page = browser.get("/my-account?plan=error").await;
        page.has("Your plan")
            .has("We couldn't change your plan. Please try again.")
            .lacks("See plans");
        assert_eq!(page.body.contains("have a plan yet"), status == 200);
    }
}

#[tokio::test]
async fn cancel_and_keep() {
    const LINE: &str = "POST customer-portal/subscription/cancel";
    let (bd, mut browser) = ada(|_| None).await;
    for (intent, resume, done) in [("cancel", false, "cancelled"), ("resume", true, "resumed")] {
        let sent = browser
            .post("/my-account/plan", &[("intent", intent)])
            .await;
        assert_eq!(sent.status, 303);
        assert_eq!(sent.header("location"), format!("/my-account?plan={done}"));
        let call = bd.calls_to(LINE).pop().unwrap();
        assert_eq!(call.body, json!({ "resume": resume }));
        assert_eq!(call.header("x-bd-session-token"), Some("cust_secret"));
    }
    let odd = browser.post("/my-account/plan", &[("intent", "x")]).await;
    assert_eq!(odd.header("location"), "/my-account?plan=error");
    browser.cookie.clear();
    let out = browser
        .post("/my-account/plan", &[("intent", "cancel")])
        .await;
    assert_eq!(out.header("location"), "/my-account");
    assert_eq!(bd.calls_to(LINE).len(), 2);

    let (_, browser) = ada(when("customer-portal/subscription/cancel", 500, json!({}))).await;
    let failed = browser
        .post("/my-account/plan", &[("intent", "cancel")])
        .await;
    assert_eq!(failed.header("location"), "/my-account?plan=error");
    let page = browser.get("/my-account?plan=error").await;
    page.has("We couldn't change your plan. Please try again.")
        .has("Cancel plan");
}

#[tokio::test]
async fn a_review_goes_with_its_job() {
    let (bd, browser) = ada(|_| None).await;
    let typed = [
        ("jobId", PAST),
        ("rating", "4"),
        ("title", " Tidy "),
        ("body", " Great work "),
    ];
    let sent = browser.post("/my-account/review", &typed).await;
    assert_eq!(sent.header("location"), "/my-account?review=sent");
    assert_eq!(
        bd.calls_to("POST customer-portal/reviews")[0].body,
        json!({ "rating": 4, "title": "Tidy", "body": "Great work", "jobId": PAST })
    );
    let page = browser.get("/my-account?review=sent").await;
    page.has("Thanks! Your review was submitted and will appear once it's approved.");

    // Nothing to send: what they typed is still there, in that job's form.
    let blank = [
        ("jobId", PAST),
        ("rating", "2"),
        ("title", "\"Tidy\""),
        ("body", " "),
    ];
    let page = browser.post("/my-account/review", &blank).await;
    assert_eq!(page.status, 422);
    page.has("Write a few words")
        .has("value=\"&quot;Tidy&quot;\"")
        .has("value=\"2\" selected");
    assert_eq!(page.body.matches("<details open").count(), 1);
    assert_eq!(bd.calls_to("POST customer-portal/reviews").len(), 1);
}

#[tokio::test]
async fn a_review_bd_refuses_is_never_a_thank_you() {
    let (_, browser) = ada(when("customer-portal/reviews", 500, json!({}))).await;
    let typed = [("jobId", NOW), ("rating", "5"), ("body", "Kept <b>")];
    let page = browser.post("/my-account/review", &typed).await;
    assert_eq!(page.status, 502);
    page.has("We couldn't submit your review. You may need to be signed in to your account.")
        .has("Kept &lt;b&gt;</textarea>")
        .lacks("Thanks!");
}

#[tokio::test]
async fn another_sites_forms_are_refused() {
    let (bd, browser) = ada(|_| None).await;
    for path in ["/my-account/plan", "/my-account/review"] {
        let request = axum::http::Request::post(path)
            .header("host", "shop.example")
            .header("origin", "https://evil.example")
            .header("content-type", "application/x-www-form-urlencoded");
        let page = browser.send(request, b"intent=cancel".to_vec()).await;
        assert_eq!(page.status, 403);
    }
    assert!(bd.calls().is_empty());
}

#[tokio::test]
async fn the_sign_in_screens_script_is_sent_as_written() {
    let (_, mut browser) = ada(|_| None).await;
    browser.cookie = String::new();
    let page = browser.get("/my-account").await;
    page.has(r#"addEventListener("bd-sign-in-focus""#)
        .lacks("&quot;bd-sign-in-focus");
}
