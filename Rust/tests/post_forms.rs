//! A form in a blog post: drawn where the author put it, filled in like any
//! other, and sent with the post as its source.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use serde_json::{Value, json};
use stub::Bd;

fn marker(slug: &str) -> String {
    format!(
        r#"<div class="bd-form-embed bd-form-id--3f0c bd-form--{slug}"><a href="https://acme.example/f/{slug}">Call me back</a></div>"#
    )
}

fn post(content: &str, access: &str) -> Value {
    json!({
        "post": { "slug": "spring-tips", "title": "Spring tips", "content": content },
        "access": access,
    })
}

async fn bd_with(content: String, access: &'static str) -> Bd {
    Bd::start(move |call| match call.path.split('?').next().unwrap() {
        "blog/posts/spring-tips" => (200, post(&content, access)),
        "forms/call-me" if call.method == "GET" => (
            200,
            json!({ "id": "f1", "slug": "call-me", "name": "Call me back", "fields": [
                { "id": "phone", "type": "phone", "label": "Your phone", "required": true },
            ] }),
        ),
        "forms/call-me" => (201, json!({ "ok": true })),
        "forms/gone" => (404, json!({ "code": "form_not_found" })),
        _ => (404, json!({})),
    })
    .await
}

#[tokio::test]
async fn the_form_is_drawn_in_the_post_and_sends_the_post_as_its_source() {
    let content = format!("<p>Before</p>{}<p>After</p>", marker("call-me"));
    let bd = bd_with(content, "full").await;
    let browser = bd.browser();
    let page = browser.get("/blog/spring-tips").await;
    assert_eq!(page.status, 200);
    let before = page.body.find("<p>Before</p>").unwrap();
    let form = page.body.find(r#"<div class="post__form">"#).unwrap();
    let after = page.body.find("<p>After</p>").unwrap();
    assert!(before < form && form < after);
    page.has(r#"<form class="bd-form" id="bd-form-call-me""#)
        .has("Your phone")
        .has(r#"name="_source" value="blog:spring-tips""#)
        .has(r#"src="/shop/form-elements.js""#)
        .lacks("bd-form-embed")
        .lacks("https://acme.example/f/call-me");

    // Checked here first, as on the form's own page.
    let refused = browser
        .fill("/forms/call-me", &page, &[("_action", "submit")])
        .await;
    refused.has("Please complete the highlighted field.");
    assert_eq!(refused.value("_source").unwrap(), "blog:spring-tips");
    assert!(bd.calls_to("POST forms/call-me").is_empty());

    let sent = browser
        .fill(
            "/forms/call-me",
            &refused,
            &[("f.phone", "(555) 123-4567"), ("_action", "submit")],
        )
        .await;
    sent.has("Thanks, we got it.");
    let calls = bd.calls_to("POST forms/call-me");
    assert_eq!(calls.len(), 1);
    assert_eq!(calls[0].body["source"], "blog:spring-tips");
    assert_eq!(calls[0].body["data"]["phone"], "(555) 123-4567");
}

#[tokio::test]
async fn a_form_bd_no_longer_shows_leaves_the_text_whole() {
    let content = format!("<p>Before</p>{}<p>After</p>", marker("gone"));
    let bd = bd_with(content, "full").await;
    let page = bd.browser().get("/blog/spring-tips").await;
    assert_eq!(page.status, 200);
    page.has(r#"<div class="post__body"><p>Before</p><p>After</p></div>"#)
        .lacks("post__form")
        .lacks("bd-form-embed")
        .lacks("form-elements.js");
}

#[tokio::test]
async fn a_members_post_draws_no_form() {
    let bd = bd_with(marker("call-me"), "paywall").await;
    let page = bd.browser().get("/blog/spring-tips").await;
    page.has("This post is for members.")
        .lacks("post__form")
        .lacks("bd-form-embed")
        .lacks(r#"class="bd-form""#);
    assert!(bd.calls_to("GET forms/call-me").is_empty());
}

#[tokio::test]
async fn a_form_in_a_quote_stays_a_link() {
    let content = format!("<blockquote>{}</blockquote>", marker("call-me"));
    let bd = bd_with(content, "full").await;
    let page = bd.browser().get("/blog/spring-tips").await;
    page.has(r#"href="https://acme.example/f/call-me""#)
        .lacks("post__form");
}
