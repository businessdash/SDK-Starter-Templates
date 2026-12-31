//! /forms/<slug> as a browser uses it: every page's boxes are read back out
//! of its HTML and posted again.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use bd_starter::app::{Config, Site};
use serde_json::{Value, json};
use stub::{Bd, Browser, Page};

fn act(action: &str) -> (&str, &str) {
    ("_action", action)
}

async fn bd_with(form: Value) -> Bd {
    Bd::start(move |call| match call.path.split('?').next().unwrap() {
        "forms/contact" if call.method == "GET" => (200, form.clone()),
        "forms/contact" => (201, json!({ "ok": true })),
        "forms/contact/collection-options" => (
            200,
            json!({ "options": [
            { "value": "r1", "label": "Ann", "columns": { "team": "Red" } },
            { "value": "r2", "label": "Bo", "columns": { "team": "Blue" } },
        ] }),
        ),
        "forms/contact/schedule-slots" => (
            200,
            json!({ "slots": [
            { "startAt": "2030-01-02T15:00:00.000Z" }, { "startAt": "2030-01-02T16:00:00.000Z" },
        ] }),
        ),
        "/api/icons" => (200, json!({ "icons": ["house", "hammer", "key"] })),
        _ => (404, json!({})),
    })
    .await
}

const PATH: &str = "/forms/contact";

fn form(fields: Value) -> Value {
    json!({ "id": "f1", "slug": "contact", "name": "Contact", "fields": fields })
}

#[tokio::test]
async fn the_sample_walks_its_steps() {
    let browser = Browser::new(Site::new(Config::default()));
    let path = "/forms/demo";
    let first = browser.get(path).await;
    first.lacks("bd-form__error-summary");

    let refused = browser.fill(path, &first, &[act("next")]).await;
    refused.has("Please complete the highlighted fields.");
    assert_eq!(refused.value("_step").unwrap(), "0");
    assert_eq!(refused.value("_errors").unwrap(), "name,email,contact_by");

    // A change clears what it fixes and marks nothing new.
    let fixed = browser
        .fill(path, &refused, &[("f.email", "a@example.com")])
        .await;
    assert_eq!(fixed.value("_errors").unwrap(), "name,contact_by");
    let bad = browser
        .fill(path, &fixed, &[("f.email", "nope"), act("next")])
        .await;
    assert_eq!(bad.value("_errors").unwrap(), "name,email,contact_by");
    assert_eq!(bad.value("f.email").unwrap(), "nope");

    // The condition's field is there either way; it's shown once it applies.
    bad.has(r#"<div class="bd-condition" hidden>"#);
    let done = [
        ("f.name.first", "Ann"),
        ("f.name.last", "Lee"),
        ("f.email", "a@example.com"),
        ("f.contact_by", "Phone call"),
    ];
    let shown = browser.fill(path, &bad, &done).await;
    shown.has(r#"<div class="bd-condition">"#);
    let second = browser.fill(path, &shown, &[act("default")]).await;
    assert_eq!(second.value("_step").unwrap(), "1", "Enter goes on");
    let sums = [("f.hours", "10"), ("f.rate", "125.5")];
    let summed = browser.fill(path, &second, &sums).await;
    summed.has("$1255.00");
    // A step ahead isn't reachable by asking for it.
    let ahead = browser.fill(path, &summed, &[act("step:2")]).await;
    assert_eq!(ahead.value("_step").unwrap(), "1");
    let service = ahead
        .body
        .split("name=\"f.service\" value=\"")
        .nth(1)
        .unwrap();
    let service = service.split('"').next().unwrap().to_owned();
    let third = browser
        .fill(path, &ahead, &[("f.service", &service), act("next")])
        .await;
    assert_eq!(third.value("_step").unwrap(), "2");

    let two = browser.fill(path, &third, &[act("add-row:pages")]).await;
    assert_eq!(two.value("f.pages.rows").unwrap(), "2");
    let named = [
        ("f.pages.0.page_name", "Home"),
        ("f.pages.1.page_name", "Blog"),
    ];
    let one = [&named[..], &[act("remove-row:pages:0")]].concat();
    let one = browser.fill(path, &two, &one).await;
    assert_eq!(one.value("f.pages.rows").unwrap(), "1");
    assert_eq!(one.value("f.pages.0.page_name").unwrap(), "Blog");

    let unsure = browser.fill(path, &one, &[act("submit")]).await;
    assert_eq!(unsure.value("_errors").unwrap(), "consent");
    let agreed = [("f.consent", "true"), act("submit")];
    let sent = browser.fill(path, &unsure, &agreed).await;
    sent.has("Thanks, we got it.").has("nothing was sent");
}

/// One of every type, answered, posted and sent.
#[tokio::test]
async fn every_field_type_reaches_bd() {
    let typed = |kind: &str| json!({ "id": kind, "type": kind, "label": kind });
    let with = |kind: &str, extra: Value| {
        let mut field = typed(kind);
        field
            .as_object_mut()
            .unwrap()
            .extend(extra.as_object().unwrap().clone());
        field
    };
    let bd = bd_with(form(json!([
        typed("text"),
        typed("textarea"),
        typed("email"),
        typed("phone"),
        typed("url"),
        typed("number"),
        typed("currency"),
        typed("date"),
        typed("date_range"),
        typed("month_year"),
        typed("boolean"),
        typed("tags"),
        typed("name"),
        typed("address"),
        with("select", json!({ "options": ["A", "B"] })),
        with("radio", json!({ "options": ["A", "B"] })),
        with("checkbox", json!({ "options": ["A", "B", "C"] })),
        with("color_picker", json!({ "options": ["#ff0000", "#00ff00"] })),
        typed("slider"),
        typed("star_rating"),
        typed("happiness_rating"),
        with(
            "measurement",
            json!({ "unitConfig": { "category": "length", "units": ["ft", "m"] } })
        ),
        with(
            "schedule",
            json!({ "scheduleConfig": { "mode": "availability" } })
        ),
        with("icon_select", json!({})),
        typed("image_input"),
        with("collection_select", json!({ "collection": "people" })),
        with(
            "service_selector",
            json!({ "serviceConfig": { "options": [
            { "id": "s1", "title": "Roof", "estimatedHours": 2 }, { "id": "s2", "title": "Floor" }
        ] } })
        ),
        typed("a_type_from_the_future"),
    ])))
    .await;
    let browser = bd.browser();
    let blank = browser.get(PATH).await;
    let answers = [
        ("f.text", "Hi \"you\" <b>"),
        ("f.textarea", "\nline two"),
        ("f.email", "a@example.com"),
        ("f.phone", "(555) 010-0100"),
        ("f.url", "https://a.example"),
        ("f.number", "4"),
        ("f.currency", "9.5"),
        ("f.date", "2030-02-03"),
        ("f.date_range.start", "2030-01-01"),
        ("f.date_range.end", "2030-01-05"),
        ("f.month_year.month", "03"),
        ("f.month_year.year", "2024"),
        ("f.boolean", "true"),
        ("f.tags", "red, blue"),
        ("f.name.first", "Ann"),
        ("f.name.last", "Lee"),
        ("f.address.line1", "1 Main St"),
        ("f.select", "B"),
        ("f.radio", "A"),
        ("f.checkbox", "A"),
        ("f.checkbox", "C"),
        ("f.color_picker", "#00ff00"),
        ("f.slider", "40"),
        ("f.star_rating", "4"),
        ("f.happiness_rating", "0"),
        ("f.measurement.value", "6"),
        ("f.measurement.unit", "ft"),
        ("f.schedule.asap", "true"),
        ("f.schedule.days", "mon"),
        ("f.schedule.days", "tue"),
        ("f.schedule.times", "morning"),
        ("f.schedule.notes", "After 9"),
        ("f.icon_select", "hammer"),
        ("f.image_input", "https://a.example/a.png"),
        ("f.collection_select", "r2"),
        ("f.service_selector", "s2"),
        ("f.a_type_from_the_future", "still here"),
    ];
    // A change first: what it draws has to hold every answer, since the next
    // post comes from it.
    let drawn = browser.fill(PATH, &blank, &answers).await;
    drawn.radios_have_ids();
    for (name, _) in answers {
        let kept: Vec<_> = drawn
            .boxes()
            .into_iter()
            .filter(|(n, _)| n == name)
            .collect();
        for (_, value) in answers.iter().filter(|(n, _)| *n == name) {
            let there = kept
                .iter()
                .any(|(_, v)| v.trim_start() == value.trim_start());
            assert!(there, "{name}: {kept:?}");
        }
    }
    let sent = browser.fill(PATH, &drawn, &[act("submit")]).await;
    sent.has("Thanks, we got it.").lacks("nothing was sent");

    let calls = bd.calls_to("POST forms/contact");
    let body = &calls[0].body;
    assert_eq!(body["source"], "rust-starter");
    let data = &body["data"];
    for (id, want) in [
        ("text", json!("Hi \"you\" <b>")),
        ("url", json!({ "url": "https://a.example" })),
        ("number", json!(4)),
        ("currency", json!(9.5)),
        (
            "date_range",
            json!({ "start": "2030-01-01", "end": "2030-01-05" }),
        ),
        ("month_year", json!("2024-03")),
        ("boolean", json!(true)),
        ("tags", json!(["red", "blue"])),
        ("checkbox", json!(["A", "C"])),
        ("happiness_rating", json!(0)),
        ("star_rating", json!(4)),
        (
            "schedule",
            json!({ "asap": true, "days": ["mon", "tue"], "times": ["morning"], "notes": "After 9" }),
        ),
        ("icon_select", json!("hammer")),
        ("image_input", json!("https://a.example/a.png")),
        ("collection_select", json!("r2")),
        ("service_selector", json!(["s2"])),
        ("a_type_from_the_future", json!("still here")),
    ] {
        assert_eq!(
            data[id].to_string().replace(".0", ""),
            want.to_string(),
            "{id}"
        );
    }
    assert_eq!(data["measurement"]["unit"], "ft");
    assert_eq!(data["name"]["first"], "Ann");
}

#[tokio::test]
async fn a_booked_time_carries_the_visitors_zone() {
    let field = json!([{ "id": "when", "type": "schedule", "label": "When", "required": true,
        "scheduleConfig": { "mode": "auto", "eventTypeId": "e1" } }]);
    let bd = bd_with(form(field)).await;
    let browser = bd.browser();
    let page = browser.get(PATH).await;
    page.has(r#"data-at="2030-01-02T15:00:00.000Z""#);
    let empty = browser.fill(PATH, &page, &[act("submit")]).await;
    assert_eq!(empty.value("_errors").unwrap(), "when");
    let when = [
        ("f.when", "2030-01-02T16:00:00.000Z"),
        ("_tz", "America/Boise"),
        act("submit"),
    ];
    browser
        .fill(PATH, &page, &when)
        .await
        .has("Thanks, we got it.");
    let calls = bd.calls_to("POST forms/contact");
    assert_eq!(
        calls[0].body["data"]["when"],
        json!({ "slotStartAt": "2030-01-02T16:00:00.000Z", "timezone": "America/Boise" })
    );
}

fn with_files() -> Value {
    form(json!([
        { "id": "email", "type": "email", "label": "Email", "required": true },
        { "id": "docs", "type": "file_upload", "label": "Docs",
          "fileConfig": { "maxFiles": 2, "allowedTypes": [".txt"], "maxSize": 1 } },
        { "id": "photo", "type": "image_input", "label": "Photo" },
    ]))
}

/// A stub that also takes the files, at an address of its own.
async fn bd_with_files() -> Bd {
    let form = with_files();
    let own = std::sync::Arc::new(std::sync::OnceLock::<String>::new());
    let url = own.clone();
    let bd = Bd::start(
        move |call| match (call.method.as_str(), call.path.as_str()) {
            ("GET", "forms/contact") => (200, form.clone()),
            ("POST", "forms/contact") => (201, json!({})),
            ("POST", "forms/contact/upload-url") => {
                let name = call.body["filename"].as_str().unwrap();
                let base = url.get().unwrap();
                (
                    200,
                    json!({
                        "uploadUrl": format!("{base}/put/{name}"),
                        "storageId": format!("st-{name}"),
                        "publicUrl": format!("https://files.example/{name}"),
                    }),
                )
            }
            ("PUT", _) => (200, Value::Null),
            _ => (404, json!({})),
        },
    )
    .await;
    own.set(bd.url.clone()).unwrap();
    bd
}

#[tokio::test]
async fn files_wait_here_and_upload_on_submit() {
    let bd = bd_with_files().await;
    let browser = bd.browser();
    let page = browser.get(PATH).await;
    let picks: [(&str, &str, &str, &[u8]); 3] = [
        ("f.docs.add", "a.txt", "text/plain", b"one"),
        ("f.docs.add", "b.exe", "application/x-msdownload", b"two"),
        ("f.photo.add", "p.png", "image/png", b"png"),
    ];
    let held = browser.post_files(PATH, &page.boxes(), &picks).await;
    held.has("a.txt").has("sends with the form").has("p.png");
    held.lacks("b.exe</span>").has("bd-field--error");
    let uploads = |bd: &Bd| bd.calls().iter().filter(|c| c.method == "PUT").count();
    assert_eq!(uploads(&bd), 0);

    // Still refused for the email: nothing is uploaded, and the files stay.
    let refused = browser.fill(PATH, &held, &[act("submit")]).await;
    refused.has("a.txt").has("p.png");
    assert_eq!(uploads(&bd), 0);

    let sent = [("f.email", "a@example.com"), act("submit")];
    browser
        .fill(PATH, &refused, &sent)
        .await
        .has("Thanks, we got it.");
    let put: Vec<_> = bd
        .calls()
        .into_iter()
        .filter(|c| c.method == "PUT")
        .collect();
    assert_eq!(put.len(), 2);
    assert_eq!(
        (put[0].path.as_str(), &put[0].raw[..]),
        ("/put/a.txt", &b"one"[..])
    );
    // The address is presigned: the key doesn't go there.
    assert!(put.iter().all(|c| c.header("authorization").is_none()));
    let data = &bd.calls_to("POST forms/contact")[0].body["data"];
    assert_eq!(data["docs"][0]["storageId"], "st-a.txt");
    assert_eq!(data["photo"], "https://files.example/p.png");
}

#[tokio::test]
async fn a_picked_file_can_be_removed_and_a_lost_one_is_named() {
    let bd = bd_with_files().await;
    let browser = bd.browser();
    let page = browser.get(PATH).await;
    let picks: [(&str, &str, &str, &[u8]); 2] = [
        ("f.docs.add", "a.txt", "text/plain", b"one"),
        ("f.docs.add", "b.txt", "text/plain", b"two"),
    ];
    let held = browser.post_files(PATH, &page.boxes(), &picks).await;
    held.has("That's the most files this takes (2).");
    let one = browser
        .fill(PATH, &held, &[act("remove-file:docs:0")])
        .await;
    one.lacks("a.txt").has("b.txt");
    // Another server (or a restart) doesn't have it.
    let other = bd.browser().fill(PATH, &one, &[]).await;
    other
        .has("b.txt waited too long; pick it again.")
        .lacks("sends with the form");
}

#[tokio::test]
async fn bds_refusal_goes_under_its_field() {
    let form = with_files();
    let bd = Bd::start(move |call| match call.method.as_str() {
        "GET" => (200, form.clone()),
        _ => (
            422,
            json!({ "message": "Check the form.", "issues": [
            { "id": "email", "label": "Email", "reason": "required" }
        ] }),
        ),
    })
    .await;
    let browser = bd.browser();
    let page = browser.get(PATH).await;
    let set = [("f.email", "a@example.com"), act("submit")];
    let refused = browser.fill(PATH, &page, &set).await;
    assert_eq!(refused.value("_errors").unwrap(), "email");
    assert_eq!(refused.value("f.email").unwrap(), "a@example.com");
}

/// Names and numbers in a post are the browser's word: none may panic.
#[tokio::test]
async fn odd_posts_are_survived() {
    let bd = bd_with(form(json!([
        { "id": "rows", "type": "multi_populator", "label": "Rows", "populatorConfig": { "maxInstances": 3 },
          "children": [{ "id": "a", "type": "text", "label": "A" }] },
        { "id": "docs", "type": "file_upload", "label": "Docs" },
        { "id": "n", "type": "number", "label": "N" },
        { "id": "m", "type": "month_year", "label": "M" },
    ])))
    .await;
    let browser = bd.browser();
    let page = browser.get(PATH).await;
    for set in [
        vec![("_step", "99999999999999999999"), act("next")],
        vec![("_step", "7"), act("back")],
        vec![("f.rows.rows", "99999999")],
        vec![act("remove-row:rows:9999")],
        vec![act("remove-row:")],
        vec![act("remove-file:docs:5"), ("f.docs.kept", "[1,null,{}]")],
        vec![("f.docs.kept", "{not json")],
        vec![("f.n", "1e999"), act("submit")],
        vec![("f.m.month", "é"), ("f.m.year", "-"), act("submit")],
    ] {
        let page = browser.fill(PATH, &page, &set).await;
        assert_eq!(page.status, 200, "{set:?}");
        assert!(
            page.value("f.rows.rows")
                .is_none_or(|n| n.parse::<u8>().unwrap() <= 3)
        );
    }
    let nothing: Page = browser.post(PATH, &[]).await;
    assert_eq!(nothing.status, 200);
}
