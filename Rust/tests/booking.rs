//! Booking a time, and moving or cancelling it.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use base64::Engine as _;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use bd_starter::zones::{Zone, day_label, days_after};
use jiff::{Timestamp, ToSpan};
use serde_json::{Value, json};
use stub::{Bd, Browser, Call, KEY, Page};

const HOSTILE: &str = "<script>alert(1)</script>\"'";
const TAKEN: &str = "Selected time is no longer available. Please refresh and pick another slot.";

/// As BD signs them: readable claims, then a signature.
fn token(booking: &str, kind: &str) -> String {
    let claims = json!({ "bookingId": booking, "type": kind, "expiresAt": 1 });
    format!("{}.sig-{kind}", URL_SAFE_NO_PAD.encode(claims.to_string()))
}

fn all_tokens() -> String {
    let all = ["manage", "reschedule", "cancel"].map(|kind| token("b1", kind));
    format!("bd_booking={}", all.join("~"))
}

/// 10:30 PM in Chicago three days from now, which is the next day in UTC.
fn late() -> Timestamp {
    let zone = Zone::named("America/Chicago").unwrap();
    let day = days_after(zone.day(Timestamp::now()), 3);
    zone.start_of(day).unwrap() + 22.hours().minutes(30)
}

fn event(questions: Value) -> Value {
    json!({
        "eventType": {
            "name": "Intro call", "slug": "intro", "description": "A first talk.",
            "durationMinutes": 30, "locationType": "google_meet", "requiresApproval": false,
        },
        "questions": questions,
    })
}

fn questions() -> Value {
    json!([
        { "id": "q-about", "label": "What about?", "fieldType": "textarea", "optionsJson": null, "isRequired": true },
        { "id": "q-size", "label": "Team size", "fieldType": "select", "optionsJson": "[\"1-5\",\"6+\"]", "isRequired": false },
        { "id": "q-news", "label": "News?", "fieldType": "checkbox", "optionsJson": "not json", "isRequired": false },
    ])
}

fn view(status: &str) -> Value {
    json!({
        "booking": {
            "id": "b1", "startAt": late().to_string(), "endAt": late().to_string(), "status": status,
            "title": "x", "notes": null, "conferenceLink": "https://meet.example/1",
        },
        "invitee": { "name": "Ada", "email": "ada@example.com", "timezone": "America/Chicago" },
        "eventType": { "name": "Intro call", "slug": "intro", "durationMinutes": 30, "locationType": "google_meet" },
    })
}

fn booked(waiting: bool) -> Value {
    json!({
        "bookingId": "b1", "startAt": late().to_string(), "endAt": late().to_string(),
        "manageToken": token("b1", "manage"), "rescheduleToken": token("b1", "reschedule"),
        "cancelToken": token("b1", "cancel"), "awaitingApproval": waiting, "payment": null,
    })
}

fn place(call: &Call) -> &str {
    let path = call.path.split('?').next().unwrap();
    path.strip_prefix("sites/site%201/scheduling/")
        .unwrap_or(path)
}

async fn bd(more: impl Fn(&Call) -> Option<(u16, Value)> + Send + Sync + 'static) -> Bd {
    Bd::start(move |call| {
        more(call).unwrap_or_else(|| match (call.method.as_str(), place(call)) {
            (_, "event-types") => (200, json!({ "items": [event(json!([]))["eventType"]] })),
            (_, "event-types/intro") => (200, event(questions())),
            (_, "event-types/intro/slots") => (
                200,
                json!({ "slots": [
                    // BD's route sends both names, the JS types only the second.
                    { "startUtc": late().to_string(), "startAt": late().to_string() },
                    { "startAt": (late() + 30.minutes()).to_string() },
                    { "startUtc": "nonsense" },
                ] }),
            ),
            ("POST", "bookings") => (200, booked(false)),
            ("GET", path) if path.starts_with("bookings/by-token/") => (200, view("confirmed")),
            _ => (
                404,
                json!({ "error": "not_found", "message": "Event type not found." }),
            ),
        })
    })
    .await
}

fn posts(bd: &Bd) -> Vec<Call> {
    let all = bd.calls().into_iter();
    all.filter(|c| c.method == "POST").collect()
}

/// The cookie a browser would send back.
fn cookie(page: &Page, name: &str) -> String {
    let all = page.cookies();
    let set = all.iter().find(|c| c.starts_with(&format!("{name}=")));
    let set = set.unwrap_or_else(|| panic!("no {name} in {all:?}"));
    set.split(';').next().unwrap().to_owned()
}

#[tokio::test]
async fn times_are_in_the_visitors_day() {
    let bd = bd(|_| None).await;
    let mut browser = bd.browser();
    let list = browser.get("/book").await;
    list.has("Intro call")
        .has("/book/intro")
        .has("30 minutes · Video call");
    let day = |name: &str| day_label(Zone::named(name).unwrap().day(late()));
    let chicago = browser.get("/book/intro?tz=America/Chicago").await;
    chicago
        .has("10:30 PM")
        .has("11:00 PM")
        .has(&day("America/Chicago"))
        .lacks("data-guessed");
    let tz = chicago.cookies()[0];
    assert!(tz.starts_with("bd_tz=America/Chicago; Path=/;"), "{tz}");
    // Kept, so the next visit needs no address.
    browser.cookie = cookie(&chicago, "bd_tz");
    browser.get("/book/intro").await.has("10:30 PM");
    let tokyo = browser.get("/book/intro?tz=Asia/Tokyo").await;
    tokyo.has(&day("Asia/Tokyo")).lacks("10:30 PM");
    // A zone that isn't on the list, and none at all.
    browser.cookie.clear();
    let listed = browser.get("/book/intro?tz=Europe/Oslo").await;
    listed.has("<option value=\"Europe/Oslo\" selected>");
    for odd in ["", "?tz=Mars/Base", "?tz=%22%3E%3Cscript%3E"] {
        let page = browser.get(&format!("/book/intro{odd}")).await;
        page.has("data-guessed")
            .has("<option value=\"UTC\" selected>")
            .lacks("<script>");
    }
}

/// BD walks every host's calendar, so only the week shown is asked for.
#[tokio::test]
async fn one_week_is_asked_for_at_a_time() {
    let bd = bd(|_| None).await;
    let browser = bd.browser();
    let today = Timestamp::now();
    let asked = async |from: &str| {
        browser
            .get(&format!("/book/intro?tz=UTC&from={from}"))
            .await;
        let path = bd.calls().pop().unwrap().path.replace("%3A", ":");
        let part = |name: &str| {
            let rest = path.split(&format!("{name}=")).nth(1).unwrap();
            rest.split('&')
                .next()
                .unwrap()
                .parse::<Timestamp>()
                .unwrap()
        };
        (part("from"), part("to"))
    };
    for from in ["", "1999-01-01", "9999-12-31", "2027-02-30", "x"] {
        let (start, end) = asked(from).await;
        assert!(start >= today, "{from}");
        let hours = (end.as_second() - start.as_second()) / 3600;
        assert!((143..=168).contains(&hours), "{from}: {hours}");
    }
    let next = days_after(Zone::utc().day(today), 7);
    let (start, _) = asked(&next.to_string()).await;
    assert_eq!(start.to_string(), format!("{next}T00:00:00Z"));
}

async fn form(bd: &Bd) -> (Browser, Page) {
    let browser = bd.browser();
    let at = bd_starter::bd::client::esc(&late().to_string());
    let page = browser
        .get(&format!("/book/intro?tz=America/Chicago&at={at}"))
        .await;
    (browser, page)
}

const GUEST: [(&str, &str); 3] = [
    ("name", "Ada"),
    ("email", "ada@example.com"),
    ("q0", "Roofs"),
];

#[tokio::test]
async fn a_time_is_booked() {
    let bd = bd(|_| None).await;
    let (mut browser, page) = form(&bd).await;
    page.has("at 10:30 PM C")
        .has("What about?")
        .has("Team size (optional)")
        .has("Book this time");
    let set = [GUEST[0], GUEST[1], GUEST[2], ("q1", "6+"), ("notes", "Hi")];
    let sent = browser.fill("/book/intro", &page, &set).await;
    assert_eq!(
        (sent.status, sent.header("location")),
        (303, "/booking?done=booked")
    );
    assert_eq!(
        posts(&bd)[0].body,
        json!({
            "eventTypeSlug": "intro", "startAt": late().to_string(),
            "invitee": { "name": "Ada", "email": "ada@example.com", "phone": null, "timezone": "America/Chicago" },
            "answers": [
                { "questionId": "q-about", "valueText": "Roofs" },
                { "questionId": "q-size", "valueText": "6+" },
            ],
            "notes": "Hi",
        })
    );
    let kept = sent.cookies()[0];
    assert!(
        kept.contains("Path=/booking; ") && kept.contains("HttpOnly; SameSite=Lax"),
        "{kept}"
    );
    browser.cookie = cookie(&sent, "bd_booking");
    let mine = browser.get("/booking?done=booked").await;
    // In the zone it was booked in.
    mine.has("You're booked")
        .has("at 10:30 PM C")
        .has("https://meet.example/1");
    mine.has("/booking?move=1")
        .has("/booking/cancel")
        .lacks("sig-")
        .lacks(KEY);
}

#[tokio::test]
async fn pending_is_requested_not_booked() {
    let bd = bd(|call| match place(call) {
        "event-types/intro" => {
            let mut event = event(json!([]));
            event["eventType"]["requiresApproval"] = json!(true);
            Some((200, event))
        }
        "bookings" => Some((200, booked(true))),
        path if path.starts_with("bookings/by-token/") => Some((200, view("pending"))),
        _ => None,
    })
    .await;
    let (mut browser, page) = form(&bd).await;
    page.has("Request this time").lacks("Book this time");
    let sent = browser.fill("/book/intro", &page, &GUEST).await;
    browser.cookie = cookie(&sent, "bd_booking");
    let mine = browser.get(sent.header("location")).await;
    mine.has("You've requested a time")
        .has("It isn't set yet")
        .lacks("You're booked");
}

#[tokio::test]
async fn a_paid_time_says_it_isnt_confirmed() {
    let bd = bd(|call| match place(call) {
        "bookings" => {
            let mut paid = booked(true);
            paid["payment"] =
                json!({ "clientSecret": "pi_secret", "amountCents": 5000, "currency": "usd" });
            Some((200, paid))
        }
        path if path.starts_with("bookings/by-token/") => Some((200, view("pending"))),
        _ => None,
    })
    .await;
    let (mut browser, page) = form(&bd).await;
    let sent = browser.fill("/book/intro", &page, &GUEST).await;
    browser.cookie = cookie(&sent, "bd_booking");
    let mine = browser.get(sent.header("location")).await;
    mine.has("has to be paid for")
        .lacks("pi_secret")
        .lacks("You're booked");
}

/// Everything typed stays, and only the time is asked again.
#[tokio::test]
async fn a_time_someone_else_took() {
    // As BD answers today, and as its code means to.
    for (status, code) in [(400, "bad_request"), (409, "conflict")] {
        let bd = bd(move |call| {
            let first = call.body["startAt"] == json!(late().to_string());
            (place(call) == "bookings" && first)
                .then(|| (status, json!({ "error": code, "message": TAKEN })))
        })
        .await;
        let (browser, page) = form(&bd).await;
        let set = [GUEST[0], GUEST[1], GUEST[2], ("notes", HOSTILE)];
        let again = browser.fill("/book/intro", &page, &set).await;
        assert_eq!(again.status, 409);
        again
            .has("Someone just took that time")
            .has("11:00 PM")
            .radios_have_ids();
        assert_eq!(again.value("start_at"), None, "none is chosen for them");
        assert_eq!(again.value("q0").as_deref(), Some("Roofs"));
        assert_eq!(again.value("notes").as_deref(), Some(HOSTILE));
        let next = (late() + 30.minutes()).to_string();
        let sent = browser
            .fill("/book/intro", &again, &[("start_at", &next)])
            .await;
        assert_eq!(sent.status, 303);
    }
}

#[tokio::test]
async fn what_is_missing_is_said_here() {
    let bd = bd(|_| None).await;
    let (browser, page) = form(&bd).await;
    let with = |change: (&'static str, &'static str)| {
        let mut set = GUEST.to_vec();
        set.retain(|(name, _)| *name != change.0);
        set.push(change);
        set
    };
    for (change, said) in [
        (("name", " "), "Add your name."),
        (("email", "x"), "Add an email address"),
        (("q0", ""), "Answer &quot;What about?&quot;."),
    ] {
        let again = browser.fill("/book/intro", &page, &with(change)).await;
        assert_eq!(again.status, 422, "{change:?}");
        again.has(said);
    }
    for at in ["", "x", "2001-01-01T00:00:00Z"] {
        let back = browser
            .fill("/book/intro", &page, &with(("start_at", at)))
            .await;
        assert_eq!(back.header("location"), "/book/intro?tz=America%2FChicago");
    }
    assert!(posts(&bd).is_empty());
}

#[tokio::test]
async fn when_booking_isnt_there() {
    let lapsed = json!({ "available": false, "reason": "plan_required", "message": "Growth" });
    let plan = bd(move |_| Some((200, lapsed.clone()))).await;
    for path in ["/book", "/book/intro"] {
        let page = plan.browser().get(path).await;
        page.has("Online booking isn't open right now.")
            .lacks("Growth");
    }
    let bd = bd(|call| place(call).ends_with("/slots").then(|| (500, json!({})))).await;
    assert_eq!(bd.browser().get("/book/nope").await.status, 404);
    let page = bd.browser().get("/book/intro").await;
    page.has("free times can't be read").lacks("No free times");
}

#[tokio::test]
async fn a_booking_moves_and_cancels_with_its_own_tokens() {
    let bd = bd(|call| (call.method == "POST").then(|| (200, json!({ "ok": true })))).await;
    let mut browser = bd.browser();
    browser.cookie = all_tokens();
    let pick = browser.get("/booking?move=1").await;
    pick.has("Pick a new time")
        .has("at 10:30 PM C")
        .radios_have_ids();
    let next = (late() + 30.minutes()).to_string();
    let set = [("start_at", next.as_str()), ("reason", " Traffic ")];
    let moved = browser.fill("/booking/reschedule", &pick, &set).await;
    assert_eq!(moved.header("location"), "/booking?done=moved");
    let canceled = browser.post("/booking/cancel", &[("reason", "")]).await;
    assert_eq!(canceled.header("location"), "/booking");
    let sent = posts(&bd);
    let by = |kind| format!("bookings/by-token/{}", token("b1", kind));
    assert_eq!(place(&sent[0]), by("reschedule"));
    let body = json!({ "action": "reschedule", "newStartAt": next, "reason": "Traffic" });
    assert_eq!(sent[0].body, body);
    assert_eq!(place(&sent[1]), by("cancel"));
    assert_eq!(sent[1].body, json!({ "action": "cancel" }));
    // And it's read with the first, saying which that is.
    let read = bd.calls().into_iter().find(|c| c.method == "GET").unwrap();
    assert!(read.path.ends_with("?type=manage"), "{read:?}");
}

#[tokio::test]
async fn a_change_bd_refuses() {
    let answers = [
        (400, TAKEN, 409, "Someone just took that time"),
        (
            400,
            "Cannot reschedule a canceled booking.",
            409,
            "Cannot reschedule a canceled booking.",
        ),
        (
            403,
            "Invalid or expired token.",
            403,
            "invalid or has expired",
        ),
        (500, "secret trace", 502, "didn't go through"),
    ];
    for (status, message, want, said) in answers {
        let bd = bd(move |call| {
            (call.method == "POST").then(|| (status, json!({ "message": message })))
        })
        .await;
        let mut browser = bd.browser();
        browser.cookie = all_tokens();
        let at = late().to_string();
        let refused = browser
            .post("/booking/reschedule", &[("start_at", &at)])
            .await;
        assert_eq!(refused.status, want, "{message}");
        refused.has(said).lacks("secret trace");
    }
}

/// A link opens at `/b/<token>`, as in BD's emails, or `/booking?token=`.
#[tokio::test]
async fn an_emailed_link() {
    let bd = bd(|_| None).await;
    let mut browser = bd.browser();
    let manage = token("b1", "manage");
    for path in [format!("/b/{manage}"), format!("/booking?token={manage}")] {
        let opened = browser.get(&path).await;
        assert_eq!(
            (opened.status, opened.header("location")),
            (303, "/booking")
        );
        assert_eq!(
            cookie(&opened, "bd_booking"),
            format!("bd_booking={manage}~~")
        );
    }
    // BD's API lets this token look, not change: BD's own page does both.
    browser.cookie = format!("bd_booking={manage}~~");
    let mine = browser.get("/booking").await;
    mine.has(&format!("{}/b/{manage}", bd.url));
    mine.lacks("/booking/cancel").lacks("move=1");
    // Another token for the same booking joins it; another booking's replaces it.
    let cancel = token("b1", "cancel");
    let opened = browser.get(&format!("/b/{cancel}")).await;
    assert_eq!(
        cookie(&opened, "bd_booking"),
        format!("bd_booking={manage}~~{cancel}")
    );
    let other = token("b2", "cancel");
    let opened = browser.get(&format!("/b/{other}")).await;
    assert_eq!(
        cookie(&opened, "bd_booking"),
        format!("bd_booking=~~{other}")
    );
    for bad in ["x", "%3Cscript%3E.y", "e30.x"] {
        let opened = browser.get(&format!("/b/{bad}")).await;
        assert!(opened.cookies().is_empty(), "{bad}");
    }
    let expired = self::bd(|call| {
        place(call)
            .starts_with("bookings/by-token/")
            .then(|| (403, json!({ "error": "forbidden", "message": "x" })))
    })
    .await;
    let mut browser = expired.browser();
    browser.cookie = format!("bd_booking={manage}~~");
    let gone = browser.get("/booking").await;
    gone.has("invalid or has expired");
    assert!(gone.cookies()[0].starts_with("bd_booking=; Path=/booking; Max-Age=0"));
}

#[tokio::test]
async fn words_from_bd_are_text() {
    let bd = bd(|call| {
        let h = HOSTILE;
        let kind = json!({ "name": h, "slug": h, "description": h, "durationMinutes": 5, "locationType": h });
        let body = match place(call) {
            "event-types" => json!({ "items": [kind] }),
            "event-types/intro" => json!({ "eventType": kind, "questions": [
                { "id": h, "label": h, "fieldType": h, "optionsJson": null, "isRequired": false },
                { "id": "s", "label": h, "fieldType": "select", "optionsJson": json!([h]).to_string(), "isRequired": false },
            ] }),
            path if path.starts_with("bookings/by-token/") => json!({
                "booking": { "startAt": h, "endAt": h, "status": h, "conferenceLink": "javascript:alert(1)" },
                "invitee": { "name": h, "email": h, "timezone": h },
                "eventType": kind,
            }),
            _ => return None,
        };
        Some((200, body))
    })
    .await;
    let (mut browser, page) = form(&bd).await;
    let mut pages = vec![
        page,
        browser.get("/book").await,
        browser.get("/book/intro").await,
    ];
    browser.cookie = all_tokens();
    pages.push(browser.get("/booking").await);
    for page in &pages {
        page.has("&lt;script&gt;");
    }
    pages.push(browser.get("/booking?move=1").await);
    for page in &pages {
        assert_eq!(page.status, 200);
        page.lacks("<script>alert")
            .lacks("javascript:")
            .lacks("\"\"'");
    }
}
