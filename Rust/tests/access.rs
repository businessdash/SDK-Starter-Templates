//! Beta sign-up and the business's logo, through this site's own routes and a
//! stand-in for BD.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use std::sync::{Arc, Mutex};

use bd_starter::app::{Config, Site};
use serde_json::{Value, json};
use stub::{BRANDING, Bd, Browser, Call};

const UNAVAILABLE: &str = "This isn't available just now. Try again in a minute.";

fn program(open: bool) -> Value {
    json!({
        "key": "my-beta", "kind": "beta", "name": "My beta", "description": null,
        "isOpen": open, "roles": [{ "key": "tester", "label": "Tester" }],
    })
}

/// BD answering whatever is in `answer` now, so a test can change it.
async fn bd_with(first: (u16, Value)) -> (Bd, Arc<Mutex<(u16, Value)>>) {
    let answer = Arc::new(Mutex::new(first));
    let now = answer.clone();
    let bd = Bd::start(move |_| now.lock().unwrap().clone()).await;
    (bd, answer)
}

fn signed_in(bd: &Bd) -> Browser {
    let mut browser = bd.browser();
    browser.cookie = "bd_session=tok".to_owned();
    browser
}

fn json_of(body: &str) -> Value {
    serde_json::from_str(body).unwrap()
}

#[tokio::test]
async fn reads_a_program_signed_out() {
    let (bd, _) = bd_with((200, json!({ "program": program(true), "standing": null }))).await;
    let page = bd.browser().get("/api/bd-auth/access/my-beta").await;
    assert_eq!(page.status, 200);
    assert_eq!(page.header("cache-control"), "no-store");
    assert_eq!(json_of(&page.body)["program"]["name"], "My beta");
    let sent = bd.calls_to("GET auth/access/my-beta");
    assert_eq!(sent.len(), 1);
    assert_eq!(sent[0].header("x-bd-session"), None);
    assert_eq!(
        sent[0].header("authorization"),
        Some("Bearer bd_secret_do_not_show")
    );
    // A JSON route has no page, so no logo is read for it.
    assert!(bd.calls_to(BRANDING).is_empty());
}

/// Each place a customer can stand, as BD sends it, reaches the page whole:
/// once approved, the program's links, and the Google group to join before
/// Google Play lets them opt in.
#[tokio::test]
async fn where_a_signed_in_customer_stands() {
    let links = json!({
        "testflight": "https://testflight.apple.com/join/abc",
        "googlePlay": "https://play.google.com/apps/testing/app.acme",
        "web": "https://beta.acme.test", "discord": "https://discord.gg/acme",
    });
    let with_group = json!({
        "googleGroup": "https://groups.google.com/g/acme-testers",
        "googlePlay": "https://play.google.com/apps/testing/app.acme",
    });
    let standings = [
        (
            true,
            json!({ "status": "none", "role": null, "appliedAt": null }),
        ),
        (
            true,
            json!({ "status": "pending", "role": "tester", "appliedAt": "2026-12-01T10:00:00.000Z" }),
        ),
        (
            true,
            json!({ "status": "approved", "role": "tester", "links": links }),
        ),
        (
            true,
            json!({ "status": "approved", "role": "tester", "links": with_group }),
        ),
        (true, json!({ "status": "declined", "role": "tester" })),
        (false, json!({ "status": "none", "role": null })),
    ];
    for (open, standing) in standings {
        let answer = json!({ "program": program(open), "standing": standing });
        let (bd, _) = bd_with((200, answer.clone())).await;
        let page = signed_in(&bd).get("/api/bd-auth/access/my-beta").await;
        assert_eq!(page.status, 200);
        assert_eq!(json_of(&page.body), answer);
        let sent = bd.calls_to("GET auth/access/my-beta");
        assert_eq!(sent[0].header("x-bd-session"), Some("tok"));
    }
}

#[tokio::test]
async fn an_expired_session_reads_as_signed_out() {
    let bd = Bd::start(|call: &Call| match call.header("x-bd-session") {
        Some(_) => (
            401,
            json!({ "error": "session_token_invalid", "message": "Expired." }),
        ),
        None => (200, json!({ "program": program(true), "standing": null })),
    })
    .await;
    let page = signed_in(&bd).get("/api/bd-auth/access/my-beta").await;
    assert_eq!(page.status, 200);
    assert_eq!(json_of(&page.body)["standing"], Value::Null);
    assert_eq!(bd.calls_to("GET auth/access/my-beta").len(), 2);
}

#[tokio::test]
async fn applies_with_the_customers_session() {
    let pending =
        json!({ "program": program(true), "standing": { "status": "pending", "role": "tester" } });
    let (bd, _) = bd_with((200, pending)).await;
    let input =
        json!({ "role": "tester", "note": "Hello", "source": "", "device": 3, "other": "x" });
    let page = signed_in(&bd)
        .post_json("/api/bd-auth/access/my-beta", &input)
        .await;
    assert_eq!(page.status, 200);
    assert_eq!(json_of(&page.body)["standing"]["status"], "pending");
    let sent = bd.calls_to("POST auth/access/my-beta");
    assert_eq!(sent[0].header("x-bd-session"), Some("tok"));
    assert_eq!(sent[0].body, json!({ "role": "tester", "note": "Hello" }));
}

#[tokio::test]
async fn a_key_is_one_path_segment() {
    let (bd, _) = bd_with((200, json!({ "program": program(true), "standing": null }))).await;
    let page = bd.browser().get("/api/bd-auth/access/my%20beta%2F..").await;
    assert_eq!(page.status, 200);
    assert_eq!(bd.calls_to("GET auth/access/my%20beta%2F..").len(), 1);
}

#[tokio::test]
async fn applying_needs_a_session_and_json() {
    let (bd, _) = bd_with((200, json!({ "program": program(true), "standing": null }))).await;
    let path = "/api/bd-auth/access/my-beta";

    let no_session = bd
        .browser()
        .post_json(path, &json!({ "role": "tester" }))
        .await;
    assert_eq!(no_session.status, 401);
    assert_eq!(json_of(&no_session.body)["error"], "session_required");

    let signed = signed_in(&bd);
    let form = signed.post(path, &[("role", "tester")]).await;
    assert_eq!(form.status, 415);
    let list = signed.post_json(path, &json!(["tester"])).await;
    assert_eq!(list.status, 400);
    assert_eq!(json_of(&list.body)["error"], "invalid_json");

    // Another site's page can't apply for a visitor.
    let request = axum::http::Request::post(path)
        .header("content-type", "application/json")
        .header("origin", "https://evil.example");
    assert_eq!(signed.send(request, b"{}".to_vec()).await.status, 403);
    assert!(bd.all_calls().is_empty());
}

#[tokio::test]
async fn passes_on_what_bd_refuses() {
    let cases = [
        (
            404,
            json!({ "error": "not_found", "message": "No program \"x\"." }),
            "not_found",
            "No program \"x\".",
        ),
        (
            409,
            json!({ "error": "program_closed", "message": "This isn't taking requests." }),
            "program_closed",
            "This isn't taking requests.",
        ),
        (
            429,
            json!({}),
            "too_many_tries",
            "That's a lot of tries. Wait a few minutes, then try again.",
        ),
        (500, json!({ "message": " " }), "unavailable", UNAVAILABLE),
        // An answer without a program isn't one.
        (200, json!({ "ok": true }), "unavailable", UNAVAILABLE),
    ];
    for (status, answer, code, message) in cases {
        let (bd, _) = bd_with((status, answer)).await;
        for page in [
            bd.browser().get("/api/bd-auth/access/x").await,
            signed_in(&bd)
                .post_json("/api/bd-auth/access/x", &json!({}))
                .await,
        ] {
            let want = if status == 200 { 502 } else { status };
            assert_eq!(page.status, want, "{status}");
            assert_eq!(
                json_of(&page.body),
                json!({ "error": code, "message": message })
            );
        }
    }
}

#[tokio::test]
async fn says_so_when_bd_is_unreachable_or_not_set_up() {
    let gone = Config {
        host: "http://127.0.0.1:1".to_owned(),
        site_id: Some("site 1".to_owned()),
        api_key: Some("bd_secret_do_not_show".to_owned()),
        origin: "https://shop.example".to_owned(),
        ..Config::default()
    };
    let mut browser = Browser::new(Site::new(gone));
    browser.cookie = "bd_session=tok".to_owned();
    let read = browser.get("/api/bd-auth/access/my-beta").await;
    assert_eq!(read.status, 502);
    assert_eq!(json_of(&read.body)["message"], UNAVAILABLE);
    let apply = browser
        .post_json("/api/bd-auth/access/my-beta", &json!({}))
        .await;
    assert_eq!(apply.status, 502);
    assert_eq!(browser.get("/api/bd-auth/branding").await.status, 503);
    // The page still draws, with the words in place of the logo.
    let page = browser.get("/updates").await;
    page.has(r#"<a class="brand" href="/">BD Rust starter</a>"#);

    let mut browser = Browser::new(Site::new(Config::default()));
    browser.cookie = "bd_session=tok".to_owned();
    for page in [
        browser.get("/api/bd-auth/access/my-beta").await,
        browser
            .post_json("/api/bd-auth/access/my-beta", &json!({}))
            .await,
        browser.get("/api/bd-auth/branding").await,
    ] {
        assert_eq!(page.status, 503);
        assert_eq!(
            json_of(&page.body),
            json!({ "error": "unavailable", "message": UNAVAILABLE })
        );
    }
}

fn brand(logo: &str) -> Value {
    json!({
        "orgName": "Acme & Sons", "siteName": "Acme shop",
        "companyLogoUrl": "http://f.test/plain.png", "logoUrl": logo,
        "orgIcon": "https://f.test/square.png",
    })
}

const DRAWN: &str = r#"<a class="brand" href="/"><img class="bd-logo" src="https://f.test/a.png" alt="Acme &amp; Sons" height="32"></a>"#;
const WORDS: &str = r#"<a class="brand" href="/">BD Rust starter</a>"#;

#[tokio::test]
async fn every_page_shows_the_businesss_logo() {
    let (bd, _) = bd_with((200, brand("https://f.test/a.png"))).await;
    let browser = bd.browser();
    for path in ["/updates", "/todos", "/no-such-page"] {
        browser.get(path).await.has(DRAWN).lacks(WORDS);
    }
    // Read once, then kept like the rest of BD's content.
    assert_eq!(bd.calls_to(BRANDING).len(), 1);
}

#[tokio::test]
async fn a_new_logo_shows_with_no_deploy() {
    let (bd, answer) = bd_with((200, brand("https://f.test/a.png"))).await;
    let browser = bd.browser();
    browser.get("/updates").await.has("https://f.test/a.png");
    *answer.lock().unwrap() = (200, brand("https://f.test/b.png"));
    // Kept until BD says the marketing content changed, or BD_CACHE_TTL.
    browser.get("/updates").await.has("https://f.test/a.png");
    browser.app.cache.purge(&["bd:marketing".to_owned()]);
    browser
        .get("/updates")
        .await
        .has("https://f.test/b.png")
        .lacks("a.png");
}

#[tokio::test]
async fn the_words_show_until_there_is_a_logo() {
    // No https logo of the kind, or none of its stand-ins.
    let none = json!({ "orgName": "Acme", "logoUrl": "javascript:alert(1)", "companyLogoUrl": "http://f.test/a.png" });
    let (bd, answer) = bd_with((200, none)).await;
    let browser = bd.browser();
    browser
        .get("/updates")
        .await
        .has(WORDS)
        .lacks("bd-logo")
        .lacks("javascript:");

    // A failed read isn't kept: the next page asks again.
    browser.app.cache.purge(&["bd:marketing".to_owned()]);
    *answer.lock().unwrap() = (500, json!({ "message": "down" }));
    browser.get("/updates").await.has(WORDS);
    *answer.lock().unwrap() = (200, brand("https://f.test/a.png"));
    browser.get("/updates").await.has(DRAWN);
    assert_eq!(bd.calls_to(BRANDING).len(), 3);

    // Not connected: the words, and nothing asked.
    Browser::new(Site::new(Config::default()))
        .get("/updates")
        .await
        .has(WORDS);
}

#[tokio::test]
async fn the_logos_as_json() {
    let (bd, _) = bd_with((200, brand("https://f.test/a.png"))).await;
    let page = bd.browser().get("/api/bd-auth/branding").await;
    assert_eq!(page.status, 200);
    assert_eq!(page.header("cache-control"), "private, max-age=60");
    assert_eq!(json_of(&page.body), brand("https://f.test/a.png"));

    let (bd, _) = bd_with((500, json!({ "message": "down" }))).await;
    let page = bd.browser().get("/api/bd-auth/branding").await;
    assert_eq!(page.status, 503);
    assert_eq!(json_of(&page.body)["error"], "unavailable");
}
