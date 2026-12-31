//! The chat: with htmx, without it, and what's never shown.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use std::sync::{Arc, Mutex};

use serde_json::{Value, json};
use stub::{Bd, Browser, Call, KEY, Page};

const HOSTILE: &str = "<script>alert(1)</script>\"'";

/// BD's side of one chat.
#[derive(Default)]
struct Desk {
    messages: Vec<Value>,
    status: String,
    place: Option<i64>,
    stalled: bool,
}

type Shared = Arc<Mutex<Desk>>;

fn log(desk: &Desk) -> Value {
    json!({
        "session": {
            "sessionId": "s-1", "status": desk.status, "assignedUserId": null,
            "placeInLine": desk.place, "stalled": desk.stalled,
        },
        "messages": desk.messages,
    })
}

async fn bd(
    email: &'static str,
    more: impl Fn(&Call) -> Option<(u16, Value)> + Send + Sync + 'static,
) -> (Bd, Shared) {
    let desk: Shared = Arc::default();
    desk.lock().unwrap().status = "bot".to_owned();
    let shared = desk.clone();
    let bd = Bd::start(move |call| {
        if let Some(answer) = more(call) {
            return answer;
        }
        let mut desk = shared.lock().unwrap();
        let path = call.path.split('?').next().unwrap();
        let body = match (call.method.as_str(), path) {
            (_, "chatbot/config") => json!({
                "systemPrompt": "SECRET PROMPT", "knowledgeBase": "SECRET KNOWLEDGE",
                "frontDeskEnabled": true, "emailCaptureMode": email,
            }),
            (_, "chatbot/availability") => json!({
                "frontDeskEnabled": true, "staffAvailable": true, "offline": false,
                "estimateLabel": "~1 min", "onlineHandlers": [{ "userId": "u-1", "name": "Bo", "avatarUrl": null }],
            }),
            (_, "chatbot/persisted-session") => {
                // As BD does: a closed chat is left, and another begins.
                if desk.status == "closed" {
                    desk.status = "bot".to_owned();
                    desk.messages.clear();
                }
                json!({ "sessionId": "s-1", "status": desk.status, "startedAt": "x", "visitorToken": call.body["visitorToken"] })
            }
            ("POST", "chatbot/messages") => {
                let id = desk.messages.len();
                desk.messages.push(json!({
                    "id": format!("m{id}"), "role": call.body["role"], "content": call.body["content"],
                    "createdAt": "x", "authorUserId": "u-1",
                }));
                log(&desk)
            }
            (_, "chatbot/messages") => log(&desk),
            (_, "chatbot/chat") => json!({ "text": "We open at 9.", "model": "m", "uiActions": [] }),
            (_, "chatbot/request-human") => {
                desk.status = "awaiting_human".to_owned();
                desk.place = Some(2);
                json!({ "available": true, "status": "awaiting_human" })
            }
            _ => return (404, json!({})),
        };
        (200, body)
    })
    .await;
    (bd, desk)
}

fn htmx(bd: &Bd) -> Browser {
    let mut browser = bd.browser();
    browser.htmx = true;
    browser
}

fn keep(browser: &mut Browser, page: &Page) {
    let cookie = page.cookies()[0].split(';').next().unwrap();
    browser.cookie = cookie.to_owned();
}

#[tokio::test]
async fn a_message_is_kept_and_answered() {
    let (bd, _) = bd("off", |_| None).await;
    let mut browser = htmx(&bd);
    let empty = browser.get("/chat").await;
    empty
        .has("What can we help with?")
        .has("Someone from the team is here, ~1 min to join.");
    empty
        .lacks("<html")
        .lacks("SECRET")
        .lacks("u-1")
        .lacks("Your name")
        .lacks("Start over");
    assert!(empty.cookies().is_empty(), "looking starts no chat");
    assert!(bd.calls_to("POST chatbot/persisted-session").is_empty());

    let sent = browser
        .post("/chat", &[("message", " When do you open? ")])
        .await;
    sent.has("When do you open?")
        .has("We open at 9.")
        .has("Start over");
    sent.lacks("<html").lacks(KEY);
    let cookie = sent.cookies()[0];
    assert!(cookie.starts_with("bd_chat=s-1."), "{cookie}");
    assert!(cookie.contains("; HttpOnly; SameSite=Lax"), "{cookie}");
    keep(&mut browser, &sent);
    let visitor = browser.cookie.split_once('.').unwrap().1.to_owned();
    assert_eq!(visitor.len(), 48);
    sent.lacks(&visitor);

    let kept = bd.calls_to("POST chatbot/messages").into_iter();
    let kept: Vec<_> = kept.map(|c| c.body).collect();
    let message = |role: &str, content: &str| json!({ "sessionId": "s-1", "visitorToken": visitor, "role": role, "content": content });
    assert_eq!(
        kept,
        [
            message("visitor", "When do you open?"),
            message("assistant_bot", "We open at 9.")
        ]
    );
    browser.post("/chat", &[("message", "Thanks")]).await;
    assert_eq!(
        bd.calls_to("POST chatbot/chat")[1].body,
        json!({ "messages": [
            { "role": "user", "content": "When do you open?" },
            { "role": "assistant", "content": "We open at 9." },
            { "role": "user", "content": "Thanks" },
        ] })
    );
    for call in bd.calls_to("POST chatbot/persisted-session") {
        assert_eq!(call.body, json!({ "visitorToken": visitor }), "one chat");
    }
}

#[tokio::test]
async fn it_works_without_javascript() {
    let (bd, _) = bd("off", |_| None).await;
    let mut browser = bd.browser();
    let page = browser.get("/chat").await;
    page.has("</html>")
        .has("action=\"/chat\"")
        .has("action=\"/chat/human\"");
    page.lacks("hx-get=\"/chat/panel\"");
    let sent = browser.fill("/chat", &page, &[("message", "Hello")]).await;
    // A redirect, so a reload doesn't send it twice.
    assert_eq!((sent.status, sent.header("location")), (303, "/chat"));
    keep(&mut browser, &sent);
    browser
        .get("/chat")
        .await
        .has("Hello")
        .has("We open at 9.")
        .has("</html>");
    let asked = browser.post("/chat/human", &[]).await;
    assert_eq!(asked.header("location"), "/chat");
    browser
        .get("/chat")
        .await
        .has("number 2 in line")
        .lacks("Talk to a person");
    let over = browser.post("/chat/new", &[]).await;
    assert_eq!(over.header("location"), "/chat");
    assert!(over.cookies()[0].starts_with("bd_chat=; Path=/; Max-Age=0"));
}

#[tokio::test]
async fn a_person_joins_and_the_assistant_stops() {
    let (bd, desk) = bd("off", |_| None).await;
    let mut browser = htmx(&bd);
    let asked = browser.post("/chat/human", &[]).await;
    asked
        .has("number 2 in line")
        .has("every 5s")
        .lacks("Talk to a person");
    keep(&mut browser, &asked);
    let sent = browser.post("/chat", &[("message", "Anyone?")]).await;
    sent.has("Anyone?").lacks("We open at 9.");
    assert!(bd.calls_to("POST chatbot/chat").is_empty());
    desk.lock().unwrap().stalled = true;
    browser.get("/chat/messages").await.has("Everyone is busy");
    {
        let mut desk = desk.lock().unwrap();
        desk.status = "assigned".to_owned();
        let said = [
            ("staff", "Bo here"),
            ("staff_note", "Private"),
            ("system", "Bo joined"),
        ];
        for (role, content) in said {
            desk.messages.push(
                json!({ "id": role, "role": role, "content": content, "authorUserId": "u-1" }),
            );
        }
    }
    let polled = browser.get("/chat/messages").await;
    polled
        .has("Bo here")
        .has("Bo joined")
        .has("Our team")
        .has("talking to our team");
    polled
        .lacks("Private")
        .lacks("u-1")
        .lacks("<html")
        .lacks("<form");
    desk.lock().unwrap().status = "closed".to_owned();
    // Nothing more to ask for.
    let ended = browser.get("/chat/messages").await;
    ended.has("This chat has ended").lacks("hx-trigger");
    let more = browser
        .post("/chat", &[("message", "One more thing")])
        .await;
    more.has("One more thing")
        .has("We open at 9.")
        .lacks("Bo here");
}

#[tokio::test]
async fn an_email_when_the_business_wants_one() {
    let (required, _) = bd("require", |_| None).await;
    let browser = htmx(&required);
    browser
        .get("/chat")
        .await
        .has("name=\"email\" type=\"email\" required");
    let asked = browser
        .post("/chat", &[("message", "Hi"), ("email", "x")])
        .await;
    asked.has("Add your email address first");
    assert_eq!(asked.value("message").as_deref(), Some("Hi"));
    assert!(required.calls().iter().all(|c| c.method == "GET"));
    let set = [
        ("message", "Hi"),
        ("name", "Ada"),
        ("email", "ada@example.com"),
    ];
    let sent = browser.post("/chat", &set).await;
    sent.has("We open at 9.").lacks("name=\"email\"");
    let session = &required.calls_to("POST chatbot/persisted-session")[0].body;
    assert_eq!(session["visitorName"], "Ada");
    assert_eq!(session["visitorEmail"], "ada@example.com");

    let (asked, _) = bd("request", |_| None).await;
    let browser = htmx(&asked);
    browser.get("/chat").await.has("Email (optional)");
    let sent = browser
        .post("/chat", &[("message", "Hi"), ("email", "")])
        .await;
    sent.has("We open at 9.");
}

#[tokio::test]
async fn the_panel_shows_only_when_there_is_a_chat() {
    let (on, _) = bd("off", |_| None).await;
    on.browser()
        .get("/services")
        .await
        .has("hx-get=\"/chat/panel\"");
    let browser = htmx(&on);
    for _ in 0..3 {
        let panel = browser.get("/chat/panel").await;
        panel.has("<details").lacks("SECRET");
    }
    assert_eq!(on.calls_to("GET chatbot/config").len(), 1, "kept");

    let off = [
        (403, json!({ "message": "No chatbot:read" })),
        (
            200,
            json!({ "available": false, "reason": "plan_required" }),
        ),
    ];
    for (status, body) in off {
        let (bd, _) = bd("off", move |call| {
            (call.path == "chatbot/config").then(|| (status, body.clone()))
        })
        .await;
        let browser = htmx(&bd);
        for _ in 0..2 {
            assert_eq!(browser.get("/chat/panel").await.body, "");
        }
        browser.get("/chat").await.has("Chat isn't open right now.");
        let sent = browser.post("/chat", &[("message", "Hi")]).await;
        sent.has("Chat isn't open right now.");
        assert_eq!(bd.calls().len(), 1, "kept, since every page asks");
    }
    let mut config = on.config();
    config.chat_off = true;
    let browser = Browser::new(bd_starter::app::Site::new(config));
    browser.get("/services").await.lacks("/chat/panel");
    browser.get("/chat").await.has("Chat isn't open right now.");
}

#[tokio::test]
async fn when_part_of_it_fails() {
    // The assistant can't answer: the message is kept all the same.
    let (busy, _) = bd("off", |call| {
        let limit = json!({ "error": "rate_limited", "message": "Resets at x" });
        (call.path == "chatbot/chat").then_some((429, limit))
    })
    .await;
    let sent = htmx(&busy).post("/chat", &[("message", "Hello")]).await;
    sent.has("Hello")
        .has("Your message is saved")
        .lacks("Resets");
    let plain = busy.browser().post("/chat", &[("message", "Hello")]).await;
    assert_eq!(plain.header("location"), "/chat?e=quiet");
    // Nothing is kept: what they typed is.
    let (down, _) = bd("off", |call| {
        call.path
            .starts_with("chatbot/persisted")
            .then(|| (500, json!({ "message": "trace" })))
    })
    .await;
    let sent = htmx(&down).post("/chat", &[("message", HOSTILE)]).await;
    sent.has("didn't go through")
        .lacks("trace")
        .lacks("<script>");
    assert_eq!(sent.value("message").as_deref(), Some(HOSTILE));
    assert!(sent.cookies().is_empty());
    // Nobody to talk to.
    let (alone, _) = bd("off", |call| {
        let plan = json!({ "available": false, "reason": "plan_required" });
        (call.path == "chatbot/request-human").then_some((402, plan))
    })
    .await;
    let asked = htmx(&alone).post("/chat/human", &[]).await;
    asked.has("Nobody can join the chat");
    // A chat BD no longer has.
    let (lost, _) = bd("off", |call| {
        call.path
            .starts_with("chatbot/messages?")
            .then(|| (404, json!({ "error": "chat_session_not_found" })))
    })
    .await;
    let mut browser = htmx(&lost);
    browser.cookie = "bd_chat=gone.visitor-token".to_owned();
    let fresh = browser.get("/chat").await;
    fresh
        .has("What can we help with?")
        .lacks("didn't go through");
    assert!(fresh.cookies()[0].starts_with("bd_chat=; "));
    let polled = browser.get("/chat/messages").await;
    assert_eq!(polled.status, 502, "htmx swaps nothing");
    let blank = browser.post("/chat", &[("message", "  ")]).await;
    blank.has("Type a message first.");
    assert!(lost.calls().iter().all(|c| c.method == "GET"));
}

#[tokio::test]
async fn a_form_the_assistant_offers_is_a_link() {
    let (bd, _) = bd("off", |call| {
        let form = json!([{ "kind": "show_form", "formSlug": "a quote/../x" }]);
        let answer = json!({ "text": "Sure.", "uiActions": form });
        (call.path == "chatbot/chat").then_some((200, answer))
    })
    .await;
    let sent = htmx(&bd).post("/chat", &[("message", "A quote?")]).await;
    sent.has("<a href=\"https://shop.example/forms/a%20quote%2F..%2Fx\">");
}

#[tokio::test]
async fn messages_are_text() {
    let (bd, desk) = bd("off", |_| None).await;
    let content = format!(
        "{HOSTILE} https://a.example/x?y=\"onmouseover=alert(1) javascript:alert(1) https://ok.example. https://shop.example.evil.test/"
    );
    for role in ["visitor", "assistant_bot", "staff", "system"] {
        let message = json!({ "id": HOSTILE, "role": role, "content": content });
        desk.lock().unwrap().messages.push(message);
    }
    let mut browser = htmx(&bd);
    browser.cookie = "bd_chat=s-1.visitor-token".to_owned();
    let away = "target=\"_blank\" rel=\"noopener noreferrer nofollow\">";
    for path in ["/chat", "/chat/messages", "/chat?e=%3Cscript%3E"] {
        let page = browser.get(path).await;
        page.lacks("<script>")
            .lacks("href=\"javascript:")
            .lacks("\"onmouseover");
        page.has("&lt;script&gt;");
        page.has(&format!(
            "<a href=\"https://ok.example\" {away}https://ok.example</a>."
        ));
        page.has(&format!(
            "<a href=\"https://shop.example.evil.test/\" {away}"
        ));
    }
    // A cookie's value reaches BD only as a value.
    browser.cookie = "bd_chat=a&visitorToken=z.visitor-token".to_owned();
    browser.get("/chat/messages").await;
    assert_eq!(
        bd.calls().pop().unwrap().path,
        "chatbot/messages?sessionId=a%26visitorToken%3Dz&visitorToken=visitor-token"
    );
}

#[tokio::test]
async fn only_the_last_messages_go_to_the_assistant() {
    let (bd, desk) = bd("off", |_| None).await;
    for i in 0..60 {
        let long = format!("{i} {}", "x".repeat(17_000));
        let message = json!({ "id": i.to_string(), "role": "visitor", "content": long });
        desk.lock().unwrap().messages.push(message);
    }
    let mut browser = htmx(&bd);
    browser.cookie = "bd_chat=s-1.visitor-token".to_owned();
    browser.post("/chat", &[("message", "Last")]).await;
    let sent = &bd.calls_to("POST chatbot/chat")[0].body["messages"];
    let turns = sent.as_array().unwrap();
    assert_eq!(turns.len(), 40);
    assert_eq!(turns[39]["content"], "Last");
    let short = |t: &Value| t["content"].as_str().unwrap().len() <= 16_000;
    assert!(turns.iter().all(short));
}
