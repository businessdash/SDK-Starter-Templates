//! The updates page: the home page's bundle's `updates`, a card each.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use bd_starter::app::{Config, Site};
use serde_json::{Value, json};
use stub::{Bd, Browser, Call, KEY};

const HOSTILE: &str = "<script>alert(1)</script>\"'";

/// BD with these updates in the home page's bundle, and nothing else.
async fn bd_with(updates: Value) -> Bd {
    Bd::start(move |call: &Call| {
        if call.path.contains("marketing/bundle") {
            (200, json!({ "sections": {}, "updates": updates }))
        } else {
            (404, json!({}))
        }
    })
    .await
}

#[tokio::test]
async fn lists_each_update() {
    let bd = bd_with(json!({ "items": [
        {
            "id": "u1", "kind": "offer", "title": "Half off gutters", "body": "All week.\nCall us.",
            "link": "https://g.page/r/example", "imageUrl": "https://img.example/gutters.jpg", "images": [],
            "postedAt": "2026-12-01T10:00:00.000Z",
            "startsAt": "2026-12-01T00:00:00.000Z", "endsAt": "2026-12-24T00:00:00.000Z",
        },
        {
            "id": "u2", "kind": "update", "title": null, "body": "Open late on Fridays.",
            "link": "/store", "imageUrl": null, "images": ["https://img.example/late.jpg"],
            "postedAt": null, "startsAt": null, "endsAt": null,
        },
    ] }))
    .await;
    let page = bd.browser().get("/updates").await;
    assert_eq!(page.status, 200);
    page.has("<title>Updates</title>")
        .has("class=\"site-header\"")
        .has("<a href=\"/updates\">Updates</a>")
        .has("/bd-updates.css")
        .has("News, offers and events")
        .has("<h2 class=\"update-card__title\">Half off gutters</h2>")
        .has("All week.\nCall us.")
        .has("Open late on Fridays.")
        .has("<span class=\"bd-badge\">Offer</span>")
        .has("<span>Dec 1, 2026</span>")
        .has("Dec 1, 2026 to Dec 24, 2026")
        .has("src=\"https://img.example/gutters.jpg\"")
        .has("src=\"https://img.example/late.jpg\"")
        .has("loading=\"lazy\"")
        .has("href=\"https://g.page/r/example\" target=\"_blank\" rel=\"noopener noreferrer\"")
        .has("<a class=\"update-card__link\" href=\"/store\">Read more</a>")
        .lacks(">Update</span>")
        .lacks("bd-empty")
        .lacks("Not connected to BD.");
    assert_eq!(bd.calls().len(), 1, "one bundle call, for the whole page");
}

#[tokio::test]
async fn says_so_when_there_are_none() {
    for updates in [json!(null), json!({ "items": [] })] {
        let bd = bd_with(updates).await;
        let page = bd.browser().get("/updates").await;
        assert_eq!(page.status, 200);
        page.has("No updates posted yet.")
            .has("class=\"site-header\"")
            .lacks("update-card");
    }
}

#[tokio::test]
async fn draws_while_bd_is_down() {
    let bd = Bd::start(|_| (500, json!({ "message": "down" }))).await;
    let page = bd.browser().get("/updates").await;
    assert_eq!(page.status, 200);
    page.has("class=\"site-header\"")
        .has("No updates posted yet.")
        .lacks(KEY)
        .lacks("Not connected to BD.");
}

#[tokio::test]
async fn draws_without_credentials() {
    let browser = Browser::new(Site::new(Config::default()));
    let page = browser.get("/updates").await;
    assert_eq!(page.status, 200);
    page.has("Not connected to BD.")
        .has("class=\"site-header\"")
        .has("Updates aren't connected yet.")
        .has("</html>");
}

/// Everything in an update was typed by someone. It's text here, never markup.
#[tokio::test]
async fn an_update_is_text() {
    let h = HOSTILE;
    let bd = bd_with(json!({ "items": [{
        "id": h, "kind": h, "title": h, "body": h, "link": "javascript:alert(1)",
        "imageUrl": "javascript:alert(1)", "images": ["data:image/svg+xml,<svg onload=alert(1)>"],
        "postedAt": h, "startsAt": h, "endsAt": h,
    }] }))
    .await;
    let page = bd.browser().get("/updates").await;
    page.lacks("<script>alert")
        .lacks("javascript:")
        .lacks("data:image")
        .lacks("\"\"'")
        .has("<p class=\"update-card__text\">&lt;script&gt;alert(1)&lt;/script&gt;&quot;'</p>")
        .lacks("update-card__img")
        .lacks("update-card__link")
        .lacks("update-card__runs");
}
