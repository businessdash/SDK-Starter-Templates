//! The quiz pages as a browser uses them.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use std::sync::{Arc, Mutex};
use std::time::Duration;

use bd_starter::app::{Config, Site};
use bd_starter::dates;
use serde_json::{Value, json};
use stub::{Bd, Browser, Page};

fn act(action: &str) -> (&str, &str) {
    ("_action", action)
}

fn phase(page: &Page) -> &str {
    let after = page.body.split("data-phase=\"").nth(1);
    after.and_then(|a| a.split('"').next()).unwrap_or("")
}

#[tokio::test]
async fn the_sample_is_taken_and_graded_here() {
    let mut browser = Browser::new(Site::new(Config::default()));
    let path = "/quiz/sample";
    let ready = browser.get("/quiz").await;
    assert_eq!(phase(&ready), "ready");
    let cookie = ready.cookies()[0].split(';').next().unwrap().to_owned();
    assert!(cookie.starts_with("bd_quiz_run="));

    let first = browser.fill(path, &ready, &[act("start")]).await;
    assert_eq!(phase(&first), "question");
    first
        .has("/quiz-timer/")
        .has("What is the capital of France?");
    // The page never holds the answer key.
    first.lacks("o_paris").lacks("since 987");

    let unanswered = browser.fill(path, &first, &[act("primary")]).await;
    unanswered.has("is required.");
    let checked = [("q.q_capital", "Paris"), act("lock")];
    let verdict = browser.fill(path, &unanswered, &checked).await;
    assert_eq!(phase(&verdict), "feedback");
    verdict.has("Correct").has("since 987");
    // Locked: another answer changes nothing.
    let changed = [("q.q_capital.~", "1"), ("q.q_capital", "Lyon")];
    let same = browser.fill(path, &verdict, &changed).await;
    same.has(r#"data-state="correct""#)
        .lacks(r#"data-state="incorrect""#);

    // A reload comes back to it, but only in this browser.
    browser.cookie = cookie;
    let again = browser.get(path).await;
    assert_eq!(phase(&again), "feedback");
    browser.cookie.clear();
    assert_eq!(phase(&browser.get(path).await), "ready");

    let run = verdict.value("_run").unwrap();
    let clock = browser.get(&format!("/quiz-timer/{run}")).await;
    clock.has("bd-quiz__timer").has("Paused").lacks("<form");
    assert_eq!(browser.get("/quiz-timer/none").await.status, 286);

    let mut page = again;
    for _ in 0..40 {
        let action = match phase(&page) {
            "done" => break,
            _ => page.with(&[act("primary")]),
        };
        // "I don't know" where it's offered, any text elsewhere.
        let mut boxes = action;
        for (name, _) in page.boxes() {
            if let Some(question) = name.strip_suffix(".~") {
                boxes.retain(|(name, _)| name != question);
                let unsure = page.body.contains("~dont-know");
                let option = page
                    .body
                    .split(&format!("name=\"{question}\" value=\""))
                    .nth(1);
                let option = option.and_then(|o| o.split('"').next()).unwrap_or("x");
                let answer = if unsure { "~dont-know" } else { option };
                boxes.push((
                    question.to_owned(),
                    if answer.is_empty() { "x" } else { answer }.to_owned(),
                ));
            }
        }
        page = browser.post_files(path, &boxes, &[]).await;
    }
    assert_eq!(phase(&page), "done", "{}", page.body);
    page.has("Quiz results").has("bd-quiz__review");
    let fresh = browser.fill(path, &page, &[act("retake")]).await;
    assert_eq!(phase(&fresh), "ready");
}

fn practice() -> Value {
    json!({
        "quizId": "z", "slug": "p", "name": "Practice", "description": "", "passingScore": 50,
        "feedbackMode": "end", "showTimer": false, "questionFieldIds": ["a", "b"],
        "settings": { "quiz": { "allowDontKnow": true } },
        "fields": [
            { "id": "a", "type": "checkbox", "label": "Pick some", "options": ["One", "Two", "Three"] },
            { "id": "b", "type": "text", "label": "Say it" },
        ],
    })
}

fn graded() -> Value {
    json!({ "status": "scored", "results": [], "scorePercent": 80, "passed": true })
}

#[tokio::test]
async fn a_practice_run_is_graded_by_bd() {
    let bd = Bd::start(|call| match call.path.as_str() {
        "quizzes/p" => (200, practice()),
        "quizzes/p/score" => (200, graded()),
        _ => (404, json!({})),
    })
    .await;
    let browser = bd.browser();
    let page = browser.get("/quiz/p").await;
    let some = [("q.a", "One"), ("q.a", "Three")];
    let page = browser.fill("/quiz/p", &page, &some).await;
    let page = browser.fill("/quiz/p", &page, &[act("next")]).await;
    let back = browser.fill("/quiz/p", &page, &[act("back")]).await;
    assert_eq!(back.boxes().iter().filter(|(n, _)| n == "q.a").count(), 2);
    // "I don't know" beside boxes takes the picks away, and a pick takes it.
    let unsure = browser.fill("/quiz/p", &back, &[("q.a.dk", "1")]).await;
    assert!(unsure.value("q.a").is_none() && unsure.value("q.a.dk").is_some());
    let picked = browser.fill("/quiz/p", &unsure, &[("q.a", "Two")]).await;
    assert!(picked.value("q.a.dk").is_none());
    let page = browser.fill("/quiz/p", &picked, &[act("next")]).await;
    let done = browser
        .fill("/quiz/p", &page, &[("q.b", "it"), act("primary")])
        .await;
    done.has("80%").has("Passing score achieved").has("Retake");
    assert_eq!(
        bd.calls_to("POST quizzes/p/score")[0].body,
        json!({ "answers": { "a": ["Two"], "b": "it" }, "questionFieldIds": ["a", "b"] })
    );
    assert_eq!(browser.get("/quiz/gone").await.status, 404);
}

fn invitation(extra: Value) -> Value {
    let mut quiz = practice();
    let own = json!({
        "id": "i1", "showScore": true, "status": "sent", "active": true, "expired": false,
        "authenticationStatus": "ok", "serverNow": dates::now_ms(), "recipientName": "Ann",
        "lockedAnswers": {}, "lockedResults": [],
    });
    for part in [own, extra] {
        quiz.as_object_mut()
            .unwrap()
            .extend(part.as_object().unwrap().clone());
    }
    quiz
}

const INVITE: &str = "/quiz-invite/t%2F1";

#[tokio::test]
async fn an_invitation_says_why_it_cant_be_taken() {
    let answer = Arc::new(Mutex::new((200, Value::Null)));
    let now = answer.clone();
    let bd = Bd::start(move |_| now.lock().unwrap().clone()).await;
    let mut browser = bd.browser();
    browser.cookie = "bd_session=tok".to_owned();
    let see = async |status: u16, quiz: Value| {
        *answer.lock().unwrap() = (status, quiz);
        browser.get(INVITE).await
    };
    let gone = see(404, json!({})).await;
    assert_eq!(gone.status, 404);
    gone.has("isn't valid or has been withdrawn")
        .has(r#"data-kind="invalid""#);
    let page = see(200, invitation(json!({ "expired": true }))).await;
    page.has("has expired");
    let needs =
        invitation(json!({ "authenticationStatus": "required", "recipientEmailHint": "a…@x.com" }));
    let page = see(200, needs).await;
    page.has("Sign in to begin").has("a…@x.com");
    page.has("/my-account?next=%2Fquiz-invite%2Ft%252F1")
        .lacks("Pick some");
    let page = see(
        200,
        invitation(json!({ "authenticationStatus": "mismatch" })),
    )
    .await;
    page.has("/api/bd-auth/sign-out");
    see(500, json!({}))
        .await
        .has("We couldn't load this quiz.")
        .has("Try again");
    let call = &bd.calls()[0];
    assert!(call.is("GET quizzes/invitations/t%2F1"), "{call:?}");
    assert_eq!(call.header("x-bd-session-token"), Some("tok"));
}

#[tokio::test]
async fn an_invitation_saves_as_it_goes_and_sends_once() {
    let bd = Bd::start(|call| match call.path.as_str() {
        "quizzes/invitations/t%2F1" => (200, invitation(json!({}))),
        "quizzes/invitations/t%2F1/submit" => (200, graded()),
        _ => (200, json!({})),
    })
    .await;
    let browser = bd.browser();
    let page = browser.get(INVITE).await;
    assert!(page.cookies().is_empty(), "BD keeps an invitation's place");
    let page = browser.fill(INVITE, &page, &[("q.a", "One")]).await;
    let page = browser
        .fill(INVITE, &page, &[("q.a", "Two"), act("next")])
        .await;
    tokio::time::sleep(Duration::from_millis(1000)).await;
    let drafts = bd.calls_to("POST quizzes/invitations/t%2F1/draft");
    assert_eq!(drafts.len(), 1, "once they rest");
    assert_eq!(drafts[0].body, json!({ "answers": { "a": ["Two"] } }));
    let done = browser
        .fill(INVITE, &page, &[("q.b", "x"), act("submit")])
        .await;
    done.has("80%").lacks("Retake");
    tokio::time::sleep(Duration::from_millis(900)).await;
    assert_eq!(bd.calls_to("POST quizzes/invitations/t%2F1/draft").len(), 1);
    assert_eq!(
        bd.calls_to("POST quizzes/invitations/t%2F1/submit").len(),
        1
    );
}

/// The page can be closed: the quiz goes on time anyway.
#[tokio::test]
async fn a_timed_quiz_sends_itself() {
    let bd = Bd::start(|call| match call.path.as_str() {
        "quizzes/invitations/t%2F1" => (
            200,
            invitation(json!({ "timeLimitMinutes": 1, "showTimer": true })),
        ),
        "quizzes/invitations/t%2F1/start" => {
            let now = dates::now_ms();
            (
                200,
                json!({ "startedAt": now, "deadlineAt": now + 600.0, "serverNow": now }),
            )
        }
        "quizzes/invitations/t%2F1/submit" => (200, graded()),
        _ => (200, json!({})),
    })
    .await;
    let mut browser = bd.browser();
    let ready = browser.get(INVITE).await;
    assert_eq!(phase(&ready), "ready");
    let page = browser.fill(INVITE, &ready, &[act("start")]).await;
    let page = browser.fill(INVITE, &page, &[("q.a", "One")]).await;
    let run = page.value("_run").unwrap();
    tokio::time::sleep(Duration::from_millis(900)).await;
    let sent = bd.calls_to("POST quizzes/invitations/t%2F1/submit");
    assert_eq!(sent.len(), 1);
    assert_eq!(sent[0].body, json!({ "answers": { "a": ["One"] } }));
    browser.htmx = true;
    let clock = browser.get(&format!("/quiz-timer/{run}")).await;
    assert_eq!(clock.header("hx-retarget"), format!("#bd-quiz-{run}"));
    clock.has("<form").has("80%");
}

#[tokio::test]
async fn a_failed_submission_can_be_sent_again() {
    let tries = Mutex::new(0);
    let bd = Bd::start(move |call| match call.path.as_str() {
        "quizzes/invitations/t%2F1" => (200, invitation(json!({ "questionFieldIds": ["b"] }))),
        "quizzes/invitations/t%2F1/submit" => {
            let mut tries = tries.lock().unwrap();
            *tries += 1;
            match *tries {
                1 => (503, json!({})),
                2 => (409, json!({ "message": "Closed <now>." })),
                _ => (200, graded()),
            }
        }
        _ => (200, json!({})),
    })
    .await;
    let browser = bd.browser();
    let page = browser.get(INVITE).await;
    let set = [("q.b", "x"), act("submit")];
    let failed = browser.fill(INVITE, &page, &set).await;
    failed.has("Couldn't submit quiz.");
    let failed = browser.fill(INVITE, &failed, &[act("submit")]).await;
    failed.has("Closed &lt;now&gt;.");
    browser
        .fill(INVITE, &failed, &[act("submit")])
        .await
        .has("80%");
}
