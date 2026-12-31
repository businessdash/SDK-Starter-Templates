//! The site's pages and routes, through the real router.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use axum::http::Request;
use bd_starter::app::{Config, Site};
use serde_json::{Value, json};
use stub::{Bd, Browser, KEY};

const HOSTILE: &str = "<script>alert(1)</script>\"'";

/// Without credentials every page is the site's own content, not an error.
#[tokio::test]
async fn every_page_draws_without_credentials() {
    let browser = Browser::new(Site::new(Config::default()));
    let pages = [
        ("/", 200),
        ("/store", 200),
        ("/store/abc", 200),
        ("/store/wishlist", 200),
        ("/store/compare?ids=a,b", 200),
        ("/store/order?session_id=x", 200),
        ("/cart", 200),
        ("/subscriptions", 200),
        ("/subscriptions?billing=year", 200),
        ("/todos", 200),
        ("/services", 200),
        ("/services/a/b", 404),
        ("/blog", 200),
        ("/blog/x", 200),
        ("/reviews", 200),
        ("/my-account", 200),
        ("/api/bd-auth/delete-account", 200),
        ("/forms/demo", 200),
        ("/quiz", 200),
        ("/quiz/sample", 200),
        ("/quiz/other", 404),
        ("/quiz-invite/abc", 404),
        ("/give", 200),
        ("/give/thanks?gift=monthly", 200),
        ("/give/manage", 200),
        ("/book", 200),
        ("/book/intro", 200),
        ("/booking", 200),
        ("/chat", 200),
        ("/no-such-page", 404),
    ];
    for (path, status) in pages {
        let page = browser.get(path).await;
        assert_eq!(page.status, status, "{path}");
        page.has("Not connected to BD.").has("</html>");
    }
    for path in ["/sitemap.xml", "/robots.txt", "/llms.txt", "/styles.css"] {
        assert_eq!(browser.get(path).await.status, 200, "{path}");
    }
}

#[tokio::test]
async fn every_page_draws_while_bd_is_down_and_never_shows_the_key() {
    let bd = Bd::start(|_| (500, json!({ "message": "down" }))).await;
    let mut browser = bd.browser();
    browser.cookie =
        "bd_session=tok; bd_cart_visitor=v; bd_donor=d; bd_booking=a.b~~; bd_chat=s.visitor-1"
            .to_owned();
    for path in [
        "/",
        "/store",
        "/store/a",
        "/store/compare?ids=a",
        "/cart",
        "/subscriptions",
        "/todos",
        "/services",
        "/services/a/b",
        "/blog",
        "/blog/a",
        "/reviews",
        "/my-account",
        "/forms/contact",
        "/quiz/a",
        "/quiz-invite/a",
        "/give",
        "/give/thanks",
        "/give/manage",
        "/book",
        "/book/intro",
        "/booking",
        "/chat",
        "/chat/panel",
        "/sitemap.xml",
        "/robots.txt",
        "/llms.txt",
    ] {
        let page = browser.get(path).await;
        assert!(page.status < 500, "{path}: {}", page.status);
        page.lacks(KEY).lacks("Not connected to BD.");
    }
}

/// Everything BD holds was typed by someone. It's text here, never markup.
#[tokio::test]
async fn content_from_bd_is_escaped() {
    let bd = Bd::start(|call| {
        let h = HOSTILE;
        let path = call.path.split('?').next().unwrap_or_default();
        let body = match path {
            "storefront/products" => json!({ "items": [
                { "id": h, "name": h, "slug": h, "description": h, "priceCents": 100, "imageUrl": h }
            ] }),
            "blog/posts" => json!({ "items": [{ "slug": h, "title": h, "excerpt": h }] }),
            "forms/x" => json!({ "id": "x", "slug": "x", "name": h, "description": h, "fields": [
                { "id": h, "type": h, "label": h, "placeholder": h, "helpText": h },
                { "id": "c", "type": "color_picker", "label": "c", "options": ["red;} body{x:y", "#fff"] },
                { "id": "r", "type": "radio", "label": "r", "options": [h] },
                { "id": "t", "type": "richtext", "label": "t", "content": "<b>ok</b><img src=x onerror=alert(1)><script>alert(1)</script>" },
            ] }),
            "quizzes/x" => json!({ "name": h, "description": h, "feedbackMode": "end", "fields": [
                { "id": h, "type": "radio", "label": h, "options": [h] },
            ], "questionFieldIds": [h] }),
            _ if path.ends_with("pages/home/bundle") || path.contains("page-bundle") => {
                json!({ "sections": { "hero": { "data": { "headline": h, "subheadline": h } } } })
            }
            _ => json!({}),
        };
        (200, body)
    })
    .await;
    let browser = bd.browser();
    for path in [
        "/",
        "/store",
        "/blog",
        "/forms/x",
        "/quiz/x",
        "/my-account?next=%22%3E%3Cscript%3E",
    ] {
        let page = browser.get(path).await;
        page.lacks("<script>alert")
            .lacks("onerror=")
            .lacks("\"\"'")
            .lacks("color:red;}");
    }
    browser
        .get("/forms/x")
        .await
        .has("&lt;script&gt;alert(1)")
        .has("<b>ok</b>");
    browser.get("/").await.has("&lt;script&gt;alert(1)");
}

#[tokio::test]
async fn the_home_page_shows_the_dashboards_words_until_the_webhook_clears_them() {
    let words = std::sync::Mutex::new(vec!["Second", "First"]);
    let bd = Bd::start(move |call| {
        if !call.path.contains("home") {
            return (404, json!({}));
        }
        let headline = words.lock().unwrap().pop();
        (
            200,
            json!({
                "sections": { "hero": { "data": { "headline": headline } } },
                "seo": { "seoTitle": "The shop & more" },
            }),
        )
    })
    .await;
    let browser = bd.browser();
    browser
        .get("/")
        .await
        .has("First")
        .has("The shop &amp; more");
    browser.get("/").await.has("First");

    let body = json!({ "event": "content.published", "orgId": "o", "tags": ["bd:marketing"] });
    let refused = browser.post_json("/api/bd/revalidate", &body).await;
    assert_eq!(refused.status, 400);
    browser.get("/").await.has("First");

    use hmac::{Hmac, KeyInit, Mac};
    let at = (bd_starter::dates::now_ms() / 1000.0) as i64;
    let mut mac = Hmac::<sha2::Sha256>::new_from_slice(b"whsec_test").unwrap();
    mac.update(format!("{at}.{body}").as_bytes());
    let hex: String = mac
        .finalize()
        .into_bytes()
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect();
    let request = Request::post("/api/bd/revalidate")
        .header("origin", "https://businessdash.us")
        .header("x-bd-signature", format!("t={at},v1={hex}"));
    let done = browser.send(request, body.to_string().into_bytes()).await;
    assert_eq!(
        (done.status, done.body.as_str()),
        (200, r#"{"ok":true,"purged":1}"#)
    );
    browser.get("/").await.has("Second");
}

#[tokio::test]
async fn the_home_pages_button_and_headings_come_from_the_dashboard() {
    let cases = [
        (
            json!("Book now"),
            json!("#contact"),
            "Our work",
            "<a class=\"button\" href=\"#contact\">Book now</a>",
        ),
        (
            json!(HOSTILE),
            json!("javascript:alert(1)"),
            "Our work",
            "href=\"/store\">&lt;script&gt;",
        ),
        (
            json!(null),
            json!(" "),
            "",
            "<a class=\"button\" href=\"/store\">Browse the store</a>",
        ),
    ];
    for (words, link, heading, button) in cases {
        let bd = Bd::start(move |call| {
            let body = match call.path.split('?').next().unwrap() {
                "storefront/products" => json!({ "items": [{ "id": "p", "name": "P" }] }),
                _ if call.path.contains("home") => json!({ "sections": {
                    "hero": { "data": { "ctaText": words, "ctaLink": link } },
                    "services": { "data": { "heading": heading } },
                } }),
                _ => json!({}),
            };
            (200, body)
        })
        .await;
        let page = bd.browser().get("/").await;
        page.has(button).lacks("javascript:");
        page.has(if heading.is_empty() {
            "What we offer"
        } else {
            heading
        });
    }
}

#[tokio::test]
async fn posts_from_another_site_are_refused() {
    let bd = Bd::start(|_| (200, json!({}))).await;
    let browser = bd.browser();
    for path in [
        "/cart/items",
        "/cart/checkout",
        "/forms/contact",
        "/quiz/sample",
        "/api/bd-auth/sign-out",
        "/api/bd-auth/delete-account",
        "/blog/a/like",
        "/give",
        "/give/fee",
        "/give/manage/link",
        "/give/manage/forget",
        "/give/manage/g1/end",
        "/book/intro",
        "/booking/reschedule",
        "/booking/cancel",
        "/chat",
        "/chat/human",
        "/chat/new",
    ] {
        let request = Request::post(path).header("origin", "https://evil.example");
        assert_eq!(
            browser.send(request, Vec::new()).await.status,
            403,
            "{path}"
        );
    }
    // The page scripts' routes take JSON only, which a form can't send.
    for path in [
        "/api/bd/cart/add",
        "/blog/a/like",
        "/reviews/write",
        "/api/bd-auth/customer/sign-in",
    ] {
        assert_eq!(
            browser.post(path, &[("a", "b")]).await.status,
            415,
            "{path}"
        );
    }
    assert!(bd.calls().is_empty());
}

#[tokio::test]
async fn adding_to_the_cart_keeps_one_cart() {
    let bd = Bd::start(|_| (200, json!({ "itemCount": 2, "items": [] }))).await;
    let mut browser = bd.browser();
    let added = browser
        .post_json(
            "/api/bd/cart/add",
            &json!({ "productId": "p1", "quantity": 2 }),
        )
        .await;
    assert_eq!(added.body, r#"{"itemCount":2,"ok":true}"#);
    let cookie = added.cookies()[0].to_owned();
    assert!(cookie.starts_with("bd_cart_visitor=") && cookie.contains("HttpOnly; SameSite=Lax"));
    browser.cookie = cookie.split(';').next().unwrap().to_owned();
    let page = browser.get("/cart").await;
    assert!(page.cookies().is_empty());
    let sent: Vec<_> = bd
        .calls()
        .iter()
        .map(|c| c.header("x-bd-cart-visitor").unwrap().to_owned())
        .collect();
    assert_eq!(
        sent[0],
        browser.cookie.trim_start_matches("bd_cart_visitor=")
    );
    assert!(sent.iter().all(|v| *v == sent[0]));
}

fn session() -> Value {
    json!({ "sessionToken": "tok-1", "expiresAt": "2099-01-01T00:00:00Z", "user": { "id": "u" } })
}

#[tokio::test]
async fn signing_in_keeps_the_token_in_the_cookie() {
    let bd = Bd::start(|call| match call.path.as_str() {
        "auth/customer/sign-in" if call.body["password"] == "right-password" => (200, session()),
        "auth/customer/sign-in" => (
            401,
            json!({ "error": "wrong_password", "message": "Not that one." }),
        ),
        _ => (
            200,
            json!({ "password": true, "oauth": ["google", "github"] }),
        ),
    })
    .await;
    let mut browser = bd.browser();
    let page = browser.get("/my-account?next=/quiz").await;
    // Google is chosen here; GitHub is only offered by BD.
    page.has("oauth/google").lacks("oauth/github");
    let form = |password| {
        [
            ("step", "signIn"),
            ("email", "a@example.com"),
            ("password", password),
            ("next", "/quiz"),
        ]
    };
    let wrong = browser
        .post("/my-account/sign-in", &form("wrong-password"))
        .await;
    wrong.has("Not that one.");
    assert!(wrong.cookies().is_empty());

    browser.htmx = true;
    let right = browser
        .post("/my-account/sign-in", &form("right-password"))
        .await;
    assert_eq!(right.header("hx-redirect"), "/quiz", "{}", right.body);
    let cookie = right.cookies()[0];
    assert!(cookie.starts_with("bd_session=tok-1; Path=/;"), "{cookie}");
    assert!(cookie.contains("HttpOnly; SameSite=Lax"));
    right.lacks("tok-1");

    let details = json!({ "email": "a@example.com", "password": "right-password" });
    let json = browser
        .post_json("/api/bd-auth/customer/sign-in", &details)
        .await;
    json.lacks("tok-1").has("\"user\"");
    assert!(json.cookies()[0].starts_with("bd_session=tok-1"));
}

#[tokio::test]
async fn a_provider_signs_in_with_the_cookies_verifier() {
    let bd = Bd::start(|call| match call.path.as_str() {
        "auth/customer/oauth/start" => (200, json!({ "url": "https://bd.example/go" })),
        "auth/customer/oauth/exchange" => (200, session()),
        _ => (200, json!({})),
    })
    .await;
    let mut browser = bd.browser();
    let start = browser
        .get("/api/bd-auth/customer/oauth/google?returnTo=/quiz")
        .await;
    assert_eq!(
        (start.status, start.header("location")),
        (303, "https://bd.example/go")
    );
    assert_eq!(
        browser
            .get("/api/bd-auth/customer/oauth/github")
            .await
            .status,
        404
    );
    let cookie = start.cookies()[0].split(';').next().unwrap().to_owned();
    let sent = &bd.calls()[0].body;
    assert_eq!(
        sent["redirectUri"],
        "https://shop.example/api/bd-auth/customer/oauth/callback"
    );
    let verifier = cookie.split_once('=').unwrap().1;
    assert!(
        !sent.to_string().contains(verifier),
        "only its hash goes along"
    );

    let back = "/api/bd-auth/customer/oauth/callback?bd_oauth_code=c1&bd_return_to=";
    let lost = browser.get(&format!("{back}/quiz")).await;
    assert!(
        lost.header("location")
            .starts_with("/quiz?bd_oauth_error=failed")
    );
    browser.cookie = cookie.clone();
    let done = browser.get(&format!("{back}//evil.example")).await;
    assert_eq!(done.header("location"), "/my-account");
    assert!(done.cookies()[0].starts_with("bd_session=tok-1"));
    let exchange = bd.calls_to("POST auth/customer/oauth/exchange");
    assert_eq!(
        exchange[0].body,
        json!({ "code": "c1", "codeVerifier": verifier })
    );
}

#[tokio::test]
async fn deleting_an_account_asks_first() {
    let bd = Bd::start(|_| (200, json!({ "user": { "id": "u" }, "organizationId": "o" }))).await;
    let mut browser = bd.browser();
    browser.cookie = "bd_session=tok".to_owned();
    browser
        .get("/my-account")
        .await
        .has("/api/bd-auth/delete-account");
    let asked = browser.get("/api/bd-auth/delete-account").await;
    asked.has("<form");
    let line = "POST auth/customer/delete-account";
    assert!(bd.calls_to(line).is_empty());
    let done = browser.post("/api/bd-auth/delete-account", &[]).await;
    assert_eq!(done.status, 200);
    assert_eq!(bd.calls_to(line)[0].header("x-bd-session"), Some("tok"));
    assert!(done.cookies()[0].starts_with("bd_session=; Path=/; Max-Age=0"));
}
