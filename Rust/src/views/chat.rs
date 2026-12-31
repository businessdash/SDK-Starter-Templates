//! The chat's HTML: the same on `/chat` and in the corner of a page.

use maud::{Html, html};

use super::layout::{lead, notice};
use crate::bd::chatbot::{Availability, ChatLog, ChatSession};

pub const STYLES: &[&str] = &["/bd-pages.css"];

pub struct Chat<'a> {
    pub log: &'a ChatLog,
    pub availability: &'a Availability,
    pub started: bool,
    /// `off`, `request` or `require`.
    pub ask_email: &'a str,
    /// This site's address: links to it open in the same tab.
    pub origin: &'a str,
    pub said: &'a str,
    pub message: &'a str,
    pub name: &'a str,
    pub email: &'a str,
}

pub fn page(chat: &Html) -> Html {
    html! { (lead("Chat", "Ask us anything", None)) (chat) }
}

pub fn none(connected: bool) -> Html {
    html! {
        (lead("Chat", "Ask us anything", None))
        @if connected { (notice("Chat isn't open right now.")) }
        @else { (notice("Your BusinessDash assistant answers here once the site is connected, and staff can join in.")) }
    }
}

/// The corner. The chat itself is read when it's first opened.
pub fn panel() -> Html {
    html! {
        details class="chat-panel" {
            summary { "Chat with us" }
            div class="chat-panel__body" {
                div hx-get="/chat" hx-trigger="toggle from:closest details once" hx-swap="outerHTML" { "One moment…" }
            }
        }
    }
}

pub fn chat(chat: &Chat<'_>) -> Html {
    let status = chat.log.session.status.as_str();
    let closed = status == "closed";
    let waiting = matches!(status, "awaiting_human" | "assigned");
    let ask = !chat.started && matches!(chat.ask_email, "request" | "require");
    let must = chat.ask_email == "require";
    html! {
        div id="chat" class="chat" {
            @if let Some(line) = presence(chat.availability) { p class="chat__presence muted" { (line) } }
            // The box keeps its end in view: see chat.css.
            div class="chat__log" role="log" aria-label="Messages" tabindex="0" { (thread(chat.log, chat.origin)) }
            @if !chat.said.is_empty() { p class="notice notice-error" role="alert" { (chat.said) } }
            form class="chat__form" method="post" action="/chat" hx-post="/chat" hx-target="#chat" hx-swap="outerHTML" hx-disabled-elt="find button" {
                @if ask {
                    p { label for="chat-name" { "Your name (optional)" } input id="chat-name" name="name" maxlength="200" autocomplete="name" value=(chat.name); }
                    p {
                        label for="chat-email" { "Email" @if !must { " (optional)" } }
                        input id="chat-email" name="email" type="email" required[must] maxlength="254" autocomplete="email" value=(chat.email);
                    }
                }
                label for="chat-message" { "Your message" }
                textarea id="chat-message" name="message" rows="2" required maxlength="4000" { (chat.message) }
                p class="chat__typing muted" role="status" { "Writing an answer…" }
                button { "Send" }
            }
            div class="chat__more" {
                @if chat.availability.front_desk_enabled && !waiting {
                    form method="post" action="/chat/human" hx-post="/chat/human" hx-target="#chat" hx-swap="outerHTML" hx-disabled-elt="find button" {
                        button class="chat__quiet" { "Talk to a person" }
                    }
                }
                @if chat.started && !closed {
                    form method="post" action="/chat/new" hx-post="/chat/new" hx-target="#chat" hx-swap="outerHTML" {
                        button class="chat__quiet" { "Start over" }
                    }
                }
            }
        }
    }
}

fn presence(now: &Availability) -> Option<String> {
    let wait = now.estimate_label.as_deref();
    match now {
        _ if !now.front_desk_enabled => None,
        _ if now.staff_available => Some(format!(
            "Someone from the team is here{}.",
            wait.map(|w| format!(", {w} to join")).unwrap_or_default()
        )),
        _ if now.offline => Some(
            "The team is away. The assistant answers now, and they read what you leave.".to_owned(),
        ),
        _ => wait.map(|w| format!("The team is nearby, {w} to join.")),
    }
}

/// The messages, asking again for more while the chat is open. The swap is a
/// morph, so a screen reader hears only what's new.
pub fn thread(log: &ChatLog, origin: &str) -> Html {
    let every = match log.session.status.as_str() {
        "awaiting_human" | "assigned" => Some("every 5s [document.visibilityState=='visible']"),
        "bot" => Some("every 20s [document.visibilityState=='visible']"),
        _ => None,
    };
    html! {
        div id="chat-thread" class="chat__thread" hx-get=[every.map(|_| "/chat/messages")] hx-trigger=[every] hx-ext="morph" hx-swap="morph:outerHTML" {
            @if log.messages.is_empty() { p class="muted" { "Hello! What can we help with?" } }
            @for message in &log.messages {
                @let (kind, who) = match message.role.as_str() {
                    "visitor" => ("visitor", "You"),
                    "assistant_bot" => ("team", "Assistant"),
                    "staff" => ("team", "Our team"),
                    // BD leaves staff's private notes out. So does this.
                    "system" => ("system", ""),
                    _ => ("", ""),
                };
                @if !kind.is_empty() {
                    div class={ "chat__message chat__message--" (kind) } id={ "chat-" (message.id) } {
                        @if !who.is_empty() { span class="chat__who" { (who) } }
                        p { (linked(&message.content, origin)) }
                    }
                }
            }
            @if let Some(line) = place(&log.session) { p class="chat__message chat__message--system" id="chat-place" { (line) } }
        }
    }
}

fn place(session: &ChatSession) -> Option<String> {
    match session.status.as_str() {
        "awaiting_human" if session.stalled => {
            Some("Everyone is busy. Leave your message and we'll write back.".to_owned())
        }
        "awaiting_human" => Some(match session.place_in_line {
            Some(n) if n > 1 => format!("We've asked someone to join. You're number {n} in line."),
            _ => "We've asked someone to join. You're next.".to_owned(),
        }),
        "assigned" => Some("You're talking to our team.".to_owned()),
        "closed" => Some("This chat has ended. A new message starts another.".to_owned()),
        _ => None,
    }
}

/// Text with its https addresses as links.
fn linked(text: &str, origin: &str) -> Html {
    html! {
        @for part in text.split_inclusive(char::is_whitespace) {
            @let word = part.trim_end_matches(|c: char| c.is_whitespace() || ".,;:!?)".contains(c));
            @let rest = part.strip_prefix(word).unwrap_or_default();
            @let here = !origin.is_empty() && word.strip_prefix(origin).is_some_and(|p| p.starts_with('/'));
            @if here { a href=(word) { (word) } (rest) }
            @else if word.len() > 8 && word.starts_with("https://") {
                a href=(word) target="_blank" rel="noopener noreferrer nofollow" { (word) } (rest)
            }
            @else { (part) }
        }
    }
}
