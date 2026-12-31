//! The chat: a panel on every page, and `/chat` for a browser without
//! JavaScript. BD keeps the conversation, so staff can read it and join.

use axum::extract::{Request, State};
use axum::response::{IntoResponse, Response};
use maud::html;

use super::give::is_email;
use super::posted::Posted;
use crate::app::{App, Site};
use crate::bd::chatbot::{ChatKey, ChatLog, ChatSettings, Turn};
use crate::bd::client::{BdClient, BdError};
use crate::util::{clip, filled, random_hex};
use crate::views::chat as view;
use crate::views::layout::Page;
use crate::web::{Visit, no_store, redirect};

/// `session.visitor`: which chat, and the proof it's this visitor's.
const CHAT_COOKIE: &str = "bd_chat";
/// The most BD's assistant reads at once.
const MOST_TURNS: usize = 40;
const MOST_LETTERS: usize = 16_000;

fn key_of(visit: &Visit) -> Option<ChatKey> {
    let (session, visitor) = visit.cookie(CHAT_COOKIE)?.split_once('.')?;
    let whole = !session.is_empty() && visitor.len() >= 8;
    whole.then(|| ChatKey {
        session_id: session.to_owned(),
        visitor_token: visitor.to_owned(),
    })
}

fn remember(visit: &Visit, key: &ChatKey, response: &mut Response) {
    let value = format!("{}.{}", key.session_id, key.visitor_token);
    let month = 60 * 60 * 24 * 30;
    visit
        .cookie_for(CHAT_COOKIE, &value, "/", month)
        .set_on(response);
}

/// The chat's settings, or nothing when this site has no chat: it isn't
/// connected, `BD_CHAT=off`, or BD says the key or the plan doesn't have it.
async fn settings(app: &Site) -> Option<ChatSettings> {
    if app.config.chat_off {
        return None;
    }
    let load = async {
        match app.bd()?.chatbot().settings().await {
            Ok(settings) => Ok(Some(settings)),
            // An answer, so it's kept. Every page asks this.
            Err(BdError::AccessRejected { .. }) => Ok(None),
            Err(error) if matches!(error.status(), Some(401..=404)) => Ok(None),
            Err(error) => Err(error),
        }
    };
    app.cache
        .fetch("chatbot", &["bd:chatbot"], None, load)
        .await
}

/// What to say, by the word a plain page's address carries.
fn words(code: Option<&str>) -> &'static str {
    match code {
        Some("email") => "Add your email address first, so we can write back.",
        Some("empty") => "Type a message first.",
        Some("quiet") => "Your message is saved, but the assistant can't answer right now.",
        Some("failed") => "That didn't go through. Try again in a moment.",
        Some("nobody") => "Nobody can join the chat right now. Leave your message here instead.",
        _ => "",
    }
}

#[derive(Default)]
struct Typed {
    message: String,
    name: String,
    email: String,
}

/// The chat itself: the whole page's, or the part htmx swaps.
async fn draw(
    app: &Site,
    visit: &Visit,
    settings: &ChatSettings,
    key: Option<&ChatKey>,
    log: Option<ChatLog>,
    code: Option<&str>,
    typed: &Typed,
) -> Response {
    let Some(bd) = &app.bd else {
        return no_chat(app);
    };
    let availability = async { bd.chatbot().availability().await.unwrap_or_default() };
    let log = async {
        match (log, key) {
            (Some(log), _) => Ok(log),
            (None, Some(key)) => bd.chatbot().messages(key).await,
            (None, None) => Ok(ChatLog::default()),
        }
    };
    let (availability, log) = tokio::join!(availability, log);
    let mut code = code;
    // A chat BD no longer has starts again; a blip only says so.
    let lost = log.as_ref().is_err_and(|e| e.status() == Some(404));
    if log.is_err() && !lost {
        code = Some("failed");
    }
    let chat = view::Chat {
        log: &log.unwrap_or_default(),
        availability: &availability,
        started: key.is_some() && !lost,
        ask_email: &settings.email_capture_mode,
        origin: bd.origin(),
        said: words(code),
        message: &typed.message,
        name: &typed.name,
        email: &typed.email,
    };
    let content = view::chat(&chat);
    let mut response = match visit.htmx() {
        true => no_store(content.into_response()),
        false => {
            let page = Page::new("Chat").styles(view::STYLES).chat_page();
            no_store(page.show(app, view::page(&content)).into_response())
        }
    };
    if lost {
        visit.clear_cookie(CHAT_COOKIE, "/").set_on(&mut response);
    } else if let Some(key) = key {
        remember(visit, key, &mut response);
    }
    response
}

fn no_chat(app: &Site) -> Response {
    let page = Page::new("Chat").styles(view::STYLES).chat_page();
    let content = view::none(app.bd.is_some());
    no_store(page.show(app, content).into_response())
}

pub async fn page(State(app): State<App>, visit: Visit) -> Response {
    let Some(settings) = settings(&app).await else {
        return no_chat(&app);
    };
    let key = key_of(&visit);
    let typed = Typed::default();
    draw(
        &app,
        &visit,
        &settings,
        key.as_ref(),
        None,
        visit.query("e"),
        &typed,
    )
    .await
}

/// The corner of every page. Empty when there's no chat, which removes it.
pub async fn panel(State(app): State<App>) -> Response {
    let content = match settings(&app).await {
        Some(_) => view::panel(),
        None => html! {},
    };
    no_store(content.into_response())
}

/// The messages alone, while someone waits for an answer (htmx).
pub async fn messages(State(app): State<App>, visit: Visit) -> Response {
    let (Some(bd), Some(key)) = (&app.bd, key_of(&visit)) else {
        return no_store(view::thread(&ChatLog::default(), "").into_response());
    };
    match bd.chatbot().messages(&key).await {
        Ok(log) => no_store(view::thread(&log, bd.origin()).into_response()),
        Err(error) => {
            // An error swaps nothing, so what's on the page stays.
            eprintln!("chat: {error}");
            no_store(axum::http::StatusCode::BAD_GATEWAY.into_response())
        }
    }
}

/// This visitor's open chat, or a new one.
async fn open(bd: &BdClient, visit: &Visit, typed: &Typed) -> Result<(ChatKey, String), BdError> {
    let visitor = key_of(visit).map_or_else(|| random_hex(24), |k| k.visitor_token);
    let name = filled(Some(&typed.name));
    let email = Some(typed.email.as_str()).filter(|e| is_email(e));
    let session = bd
        .chatbot()
        .session(&visitor, name.as_deref(), email)
        .await?;
    let key = ChatKey {
        session_id: session.session_id,
        visitor_token: visitor,
    };
    Ok((key, session.status))
}

/// The conversation as the assistant reads it, newest last.
fn turns(log: &ChatLog) -> Vec<Turn> {
    let all = log.messages.iter().filter_map(|m| {
        let role = match m.role.as_str() {
            "visitor" => "user",
            "assistant_bot" | "staff" => "assistant",
            _ => return None,
        };
        let content = clip(&m.content, MOST_LETTERS);
        Some(Turn { role, content })
    });
    let all: Vec<_> = all.collect();
    let skip = all.len().saturating_sub(MOST_TURNS);
    all.into_iter().skip(skip).collect()
}

/// Ask the assistant and keep its answer.
async fn reply(bd: &BdClient, key: &ChatKey, log: &ChatLog) -> Result<ChatLog, BdError> {
    let answer = bd.chatbot().answer(&turns(log)).await?;
    let mut words = answer.text.trim().to_owned();
    if let Some(form) = answer.form() {
        // Kept with the words, so the link is still there on the next page.
        let form = crate::bd::client::esc(form);
        words.push_str(&format!(
            "\n\nYou can fill it in here: {}/forms/{form}",
            bd.origin()
        ));
    }
    let words = clip(words.trim(), MOST_LETTERS);
    if words.is_empty() {
        return Ok(log.clone());
    }
    bd.chatbot().append(key, "assistant_bot", &words).await
}

pub async fn send(State(app): State<App>, visit: Visit, request: Request) -> Response {
    let posted = Posted::read(request).await.unwrap_or_default();
    let (Some(settings), Some(bd)) = (settings(&app).await, &app.bd) else {
        return no_chat(&app);
    };
    let typed = Typed {
        message: clip(posted.text("message").trim(), 4000),
        name: clip(posted.text("name").trim(), 200),
        email: clip(posted.text("email").trim(), 255),
    };
    let key = key_of(&visit);
    let new = key.is_none();
    let needs_email = new && settings.email_capture_mode == "require" && !is_email(&typed.email);
    let early = match () {
        () if typed.message.is_empty() => Some("empty"),
        () if needs_email => Some("email"),
        () => None,
    };
    if let Some(code) = early {
        return draw(
            &app,
            &visit,
            &settings,
            key.as_ref(),
            None,
            Some(code),
            &typed,
        )
        .await;
    }
    let kept = async {
        let (key, status) = open(bd, &visit, &typed).await?;
        let log = bd.chatbot().append(&key, "visitor", &typed.message).await?;
        Ok::<_, BdError>((key, status, log))
    };
    let (key, status, log) = match kept.await {
        Ok(kept) => kept,
        Err(error) => {
            eprintln!("chat: {error}");
            let failed = Some("failed");
            return draw(&app, &visit, &settings, key.as_ref(), None, failed, &typed).await;
        }
    };
    let mut code = None;
    let mut log = log;
    // Once a person is asked for, the assistant stays out of it.
    if status == "bot" {
        match reply(bd, &key, &log).await {
            Ok(answered) => log = answered,
            Err(error) => {
                eprintln!("chat: {error}");
                code = Some("quiet");
            }
        }
    }
    answer(&app, &visit, &settings, &key, Some(log), code).await
}

/// After a message: the chat for htmx, or a page that's safe to reload.
async fn answer(
    app: &Site,
    visit: &Visit,
    settings: &ChatSettings,
    key: &ChatKey,
    log: Option<ChatLog>,
    code: Option<&str>,
) -> Response {
    if visit.htmx() {
        let typed = Typed::default();
        return draw(app, visit, settings, Some(key), log, code, &typed).await;
    }
    let to = code.map_or("/chat".to_owned(), |c| format!("/chat?e={c}"));
    let mut response = redirect(&to);
    remember(visit, key, &mut response);
    response
}

/// "Talk to a person."
pub async fn human(State(app): State<App>, visit: Visit) -> Response {
    let (Some(settings), Some(bd)) = (settings(&app).await, &app.bd) else {
        return no_chat(&app);
    };
    let asked = async {
        let (key, _) = open(bd, &visit, &Typed::default()).await?;
        let code = bd.chatbot().request_human(&key).await.err().map(|error| {
            eprintln!("chat: {error}");
            "nobody"
        });
        Ok::<_, BdError>((key, code))
    };
    match asked.await {
        Ok((key, code)) => answer(&app, &visit, &settings, &key, None, code).await,
        Err(error) => {
            eprintln!("chat: {error}");
            let (key, typed) = (key_of(&visit), Typed::default());
            draw(
                &app,
                &visit,
                &settings,
                key.as_ref(),
                None,
                Some("failed"),
                &typed,
            )
            .await
        }
    }
}

/// Leave this chat and begin another.
pub async fn start_over(State(app): State<App>, visit: Visit) -> Response {
    let mut response = match (visit.htmx(), settings(&app).await) {
        (true, Some(settings)) => {
            draw(&app, &visit, &settings, None, None, None, &Typed::default()).await
        }
        _ => redirect("/chat"),
    };
    visit.clear_cookie(CHAT_COOKIE, "/").set_on(&mut response);
    response
}
