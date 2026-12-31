//! The client's promises: what it sends, what counts as an answer, and that
//! the key stays here.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use std::collections::BTreeMap;

use bd_starter::bd::client::{BdClient, BdError};
use bd_starter::bd::endpoints_generated::Customer;
use reqwest::Method;
use serde_json::{Value, json};
use stub::{Bd, KEY};

fn client(bd: &Bd) -> BdClient {
    BdClient::new(&bd.url, "site 1", KEY, "https://shop.example/")
}

#[tokio::test]
async fn every_call_says_who_is_asking() {
    let bd = Bd::start(|_| (200, json!({ "items": [] }))).await;
    client(&bd).products(3).await.unwrap();
    let call = &bd.calls()[0];
    assert!(call.is("GET storefront/products?limit=3"), "{call:?}");
    assert_eq!(
        call.header("authorization"),
        Some("Bearer bd_secret_do_not_show")
    );
    assert_eq!(call.header("accept"), Some("application/json"));
    assert_eq!(call.header("origin"), Some("https://shop.example"));
    assert!(
        call.header("x-bd-client")
            .is_some_and(|v| v.starts_with("axum/1"))
    );
}

/// A lapsed plan answers 200. Read as success, it would draw an empty shop.
#[tokio::test]
async fn a_200_that_says_unavailable_is_an_error() {
    let lapsed = json!({ "available": false, "reason": "payment_required", "message": "Lapsed" });
    let bd = Bd::start(move |_| (200, lapsed.clone())).await;
    let error = client(&bd).products(1).await.unwrap_err();
    assert!(error.is_unavailable(), "{error:?}");
    assert_eq!(error.message(), Some("Lapsed"));
    let sent = client(&bd).submit_form("contact", json!({})).await;
    assert_eq!(sent.unwrap_err().message, "Lapsed");
}

#[tokio::test]
async fn errors_keep_bds_words() {
    let bd = Bd::start(|call| match call.path.as_str() {
        "a" => (422, json!({ "message": "Too short" })),
        "b" => (500, json!("<h1>oops</h1>")),
        "c" => (200, json!("<h1>hello</h1>")),
        "d" => (204, Value::Null),
        // A redirect would drop the key and look like a wrong one.
        _ => (302, Value::Null),
    })
    .await;
    let client = client(&bd);
    let get = async |path: &str| client.get::<Value>(path, &[], &[]).await;
    let error = get("a").await.unwrap_err();
    assert_eq!(
        (error.status(), error.message()),
        (Some(422), Some("Too short"))
    );
    assert_eq!(get("b").await.unwrap_err().message(), None);
    assert!(matches!(get("c").await, Err(BdError::Decoding { .. })));
    assert_eq!(get("d").await, Ok(Value::Null));
    assert_eq!(get("e").await.unwrap_err().status(), Some(302));
    let gone = BdClient::new("http://127.0.0.1:1", "s", KEY, "https://a.example");
    let error = gone.products(1).await.unwrap_err();
    assert!(matches!(error, BdError::Unreachable(_)), "{error:?}");
}

#[tokio::test]
async fn the_key_is_in_no_message() {
    let bd = Bd::start(|_| (401, json!({ "message": "No" }))).await;
    let client = client(&bd);
    let error = client.products(1).await.unwrap_err();
    let printed = format!("{client:?} {error:?} {error}");
    assert!(!printed.contains(KEY), "{printed}");
}

#[tokio::test]
async fn an_id_cannot_reach_another_path() {
    let bd = Bd::start(|_| (200, json!({}))).await;
    client(&bd).product("../../auth/me?x=1#y").await.unwrap();
    client(&bd).product("..").await.unwrap();
    let paths: Vec<_> = bd.calls().into_iter().map(|c| c.path).collect();
    assert_eq!(
        paths,
        [
            "storefront/products/..%2F..%2Fauth%2Fme%3Fx%3D1%23y",
            "storefront/products/%252E%252E"
        ]
    );
}

#[tokio::test]
async fn a_customers_calls_carry_their_session_and_business() {
    let bd = Bd::start(|_| (200, json!({ "preferences": {} }))).await;
    let client = client(&bd);
    let portal = client.portal("tok", Some("org2"));
    portal.notification_preferences().await.unwrap();
    let marketing = BTreeMap::from([("email".to_owned(), false)]);
    let changes = BTreeMap::from([("marketing".to_owned(), marketing)]);
    portal
        .update_notification_preferences(&changes)
        .await
        .unwrap();
    portal.shipping_notification_preferences().await.unwrap();
    let changes = json!({ "email": null });
    portal
        .update_shipping_notification_preferences(changes.as_object().unwrap())
        .await
        .unwrap();
    portal
        .start_phone_verification("+15555550100")
        .await
        .unwrap();
    portal.confirm_verification("123456").await.unwrap();
    let calls = bd.calls();
    for call in &calls {
        assert_eq!(call.header("x-bd-session-token"), Some("tok"));
        assert_eq!(call.header("x-bd-customer-portal-org"), Some("org2"));
    }
    let sent: Vec<_> = calls
        .iter()
        .map(|c| (format!("{} {}", c.method, c.path), c.body.clone()))
        .collect();
    let line = |at: &str, body: Value| (at.to_owned(), body);
    let settings = "customer-portal/notification-preferences";
    assert_eq!(
        sent,
        [
            line(&format!("GET {settings}"), Value::Null),
            line(
                &format!("POST {settings}"),
                json!({ "preferences": { "marketing": { "email": false } } })
            ),
            line("GET notifications/preferences", Value::Null),
            // Null clears it, so it has to be sent.
            line("PATCH notifications/preferences", json!({ "email": null })),
            line(
                "POST notifications/preferences/verify",
                json!({ "kind": "phone", "destination": "+15555550100" })
            ),
            line(
                "POST notifications/preferences/verify/confirm",
                json!({ "token": "123456" })
            ),
        ]
    );
}

#[tokio::test]
async fn the_generated_calls_go_through_the_same_client() {
    let bd = Bd::start(|_| (200, json!({}))).await;
    let client = client(&bd);
    let customer = Customer {
        session: Some("tok".to_owned()),
        ..Customer::default()
    };
    client
        .api(customer)
        .customer_portal()
        .get_work()
        .await
        .unwrap();
    let call = &bd.calls()[0];
    assert!(call.is("GET customer-portal/work"), "{call:?}");
    assert_eq!(call.header("x-bd-session-token"), Some("tok"));
    assert!(
        call.header("x-bd-client")
            .is_some_and(|v| v.starts_with("axum/1"))
    );
    client
        .send(
            Method::DELETE,
            "x",
            &[("a", Some("b c".into())), ("d", None)],
            None,
            &[],
        )
        .await
        .unwrap();
    assert!(bd.calls()[1].is("DELETE x?a=b%20c"));
}

#[test]
fn the_client_header_names_the_starter_only_when_the_record_is_sound() {
    use bd_starter::bd::client::client_header;
    assert_eq!(
        client_header(r#"{"starter":"rust","version":"1.2.0"}"#),
        "axum/1 starter-rust/1.2.0"
    );
    for record in [
        "",
        "{",
        "{}",
        r#"{"version":7}"#,
        r#"{"version":""}"#,
        r#"{"version":"1.0\r\nX: y"}"#,
    ] {
        assert_eq!(client_header(record), "axum/1", "{record}");
    }
}
