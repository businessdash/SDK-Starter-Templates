//! Booking a time, and the page for moving or cancelling one.

use jiff::Timestamp;
use jiff::civil::Date;
use maud::{Html, html};

use super::layout::{lead, notice, problem};
use crate::bd::client::esc;
use crate::bd::scheduling::{BookingView, EventDetail, EventType, Question};
use crate::web::link;
use crate::zones::{ZONES, Zone, day_label, days_after, instant};

pub const STYLES: &[&str] = &["/bd-pages.css", "/booking.css"];
pub const SCRIPT: Option<&str> = Some("/shop/time-zone.js");
pub const TAKEN: &str = "Someone just took that time. Pick another one.";
pub const TRY_AGAIN: &str = "That didn't go through. Try again in a moment.";

/// A week of free times, by the visitor's day.
pub struct Week {
    pub zone: Zone,
    /// The visitor hasn't said where they are; the browser may know.
    pub guessed: bool,
    pub from: Date,
    pub first: Date,
    pub last: Date,
    /// Nothing when BD couldn't say.
    pub days: Option<Vec<(Date, Vec<Timestamp>)>>,
}

pub fn not_connected() -> Html {
    html! {
        (lead("Schedule", "Book a time", None))
        (notice("What people can book shows here once the site is connected to BusinessDash. Add event types under Scheduling."))
    }
}

pub fn list(types: Option<&[EventType]>) -> Html {
    html! {
        (lead("Schedule", "Book a time", None))
        @match types {
            None => { (notice("Online booking isn't open right now.")) },
            Some([]) => { (notice("There's nothing to book yet.")) },
            Some(types) => {
                ul class="grid" {
                    @for kind in types {
                        li class="card" {
                            h2 { a href={ "/book/" (esc(&kind.slug)) } { (kind.name) } }
                            p class="muted" { (facts(kind)) }
                            @if let Some(about) = &kind.description { p class="booking__about" { (about) } }
                        }
                    }
                }
            },
        }
    }
}

fn facts(kind: &EventType) -> String {
    let place = match kind.location_type.as_deref() {
        Some("zoom" | "google_meet" | "teams" | "bd_video") => " · Video call",
        Some("phone") => " · By phone",
        Some("in_person") => " · In person",
        _ => "",
    };
    format!("{} minutes{place}", kind.duration_minutes)
}

fn about(kind: &EventType) -> Html {
    html! {
        (lead("Book a time", &kind.name, Some(&facts(kind))))
        @if let Some(about) = &kind.description { p class="booking__about" { (about) } }
    }
}

pub fn pick(kind: &EventType, week: &Week) -> Html {
    let path = format!("/book/{}", esc(&kind.slug));
    let zone = &week.zone;
    let to = |at: &Timestamp| {
        let at = at.to_string();
        link(&path, &[("tz", Some(&zone.name)), ("at", Some(&at))])
    };
    html! {
        (about(kind))
        div id="times" {
            (week_bar(week, &path, &[]))
            @for (day, all) in week.days.iter().flatten() {
                section class="booking__day" {
                    h2 { (day_label(*day)) }
                    div class="booking__times" {
                        @for at in all { a class="booking__time" href=(to(at)) { (zone.time(*at)) } }
                    }
                }
            }
        }
        p { a href="/book" { "Everything you can book" } }
    }
}

/// The time zone, the week and the ones around it, and what to say when it
/// has no times. `keep` goes along in every link.
fn week_bar(week: &Week, path: &str, keep: &[(&str, &str)]) -> Html {
    let to = |day: Date| {
        let day = day.to_string();
        let mut query = vec![
            ("tz", Some(week.zone.name.as_str())),
            ("from", Some(day.as_str())),
        ];
        query.extend(keep.iter().map(|(k, v)| (*k, Some(*v))));
        link(path, &query)
    };
    let (before, after) = (days_after(week.from, -7), days_after(week.from, 7));
    html! {
        (zone_form(week, path, keep))
        nav class="booking__weeks" aria-label="Weeks" hx-boost="true" hx-target="#times" hx-select="#times" hx-swap="outerHTML show:none" {
            @if week.from > week.first { a href=(to(before.max(week.first))) { "Earlier" } }
            strong { (day_label(week.from)) " to " (day_label(days_after(week.from, 6))) }
            @if after <= week.last { a href=(to(after)) { "Later" } }
        }
        @match &week.days {
            None => { (problem("The free times can't be read right now. Try again in a moment.")) },
            Some(days) if days.is_empty() => { (notice("No free times this week. Try a later one.")) },
            Some(_) => {},
        }
    }
}

fn zone_form(week: &Week, path: &str, keep: &[(&str, &str)]) -> Html {
    let listed = ZONES.contains(&week.zone.name.as_str());
    html! {
        bd-time-zone data-guessed[week.guessed] {
            form class="booking__zone" method="get" action=(path) {
                @for (name, value) in keep { input type="hidden" name=(name) value=(value); }
                input type="hidden" name="from" value=(week.from);
                label for="tz" { "Times are in" }
                select id="tz" name="tz" {
                    @if !listed { option value=(week.zone.name) selected { (Zone::label(&week.zone.name)) } }
                    @for name in ZONES { option value=(name) selected[name == week.zone.name] { (Zone::label(name)) } }
                }
                button { "Change" }
            }
        }
    }
}

/// The free times as one choice in a form.
fn choices(week: &Week) -> Html {
    html! {
        @for (day, all) in week.days.iter().flatten() {
            fieldset class="booking__day" {
                legend { (day_label(*day)) }
                div class="booking__times" {
                    @for at in all {
                        label class="booking__time" {
                            input type="radio" id={ "at-" (at.as_second()) } name="start_at" value=(at) required;
                            " " (week.zone.time(*at))
                        }
                    }
                }
            }
        }
    }
}

#[derive(Default)]
pub struct Details {
    pub name: String,
    pub email: String,
    pub phone: String,
    pub notes: String,
    /// By question id.
    pub answers: Vec<(String, String)>,
}

/// The time they picked, or the times still free when someone else took it.
pub enum Chosen<'a> {
    At(Timestamp),
    Again(&'a Week),
}

pub fn details(
    event: &EventDetail,
    zone: &Zone,
    chosen: &Chosen<'_>,
    typed: &Details,
    said: Option<&str>,
) -> Html {
    let kind = &event.event_type;
    let path = format!("/book/{}", esc(&kind.slug));
    html! {
        (about(kind))
        @if let Some(said) = said { (problem(said)) }
        form class="booking" method="post" action=(path) {
            input type="hidden" name="tz" value=(zone.name);
            @match chosen {
                Chosen::At(at) => {
                    p class="booking__chosen" {
                        strong { (zone.full(*at)) } " "
                        a href=(link(&path, &[("tz", Some(&zone.name)), ("from", Some(&zone.day(*at).to_string()))])) { "Pick another" }
                    }
                    input type="hidden" name="start_at" value=(at);
                },
                Chosen::Again(week) => {
                    @if week.days.iter().flatten().next().is_none() { a href=(path) { "See other times" } }
                    (choices(week))
                },
            }
            p { label for="book-name" { "Your name" } input id="book-name" name="name" required maxlength="200" autocomplete="name" value=(typed.name); }
            p { label for="book-email" { "Email" } input id="book-email" name="email" type="email" required maxlength="254" autocomplete="email" value=(typed.email); }
            p { label for="book-phone" { "Phone (optional)" } input id="book-phone" name="phone" type="tel" maxlength="40" autocomplete="tel" value=(typed.phone); }
            @for (i, asked) in event.questions.iter().enumerate() { (question(asked, i, typed)) }
            p { label for="book-notes" { "Anything else (optional)" } textarea id="book-notes" name="notes" maxlength="2000" { (typed.notes) } }
            button { @if kind.requires_approval { "Request this time" } @else { "Book this time" } }
        }
    }
}

fn question(asked: &Question, index: usize, typed: &Details) -> Html {
    let (id, name) = (format!("book-q{index}"), format!("q{index}"));
    let given = typed.answers.iter().find(|(id, _)| *id == asked.id);
    let given = given.map_or("", |(_, v)| v.as_str());
    let options = asked.options();
    let must = asked.is_required;
    let label = html! { (asked.label) @if !must { " (optional)" } };
    html! {
        p {
            @match asked.field_type.as_str() {
                "checkbox" => {
                    label class="booking__check" { input type="checkbox" id=(id) name=(name) value="Yes" required[must] checked[given == "Yes"]; " " (label) }
                },
                "textarea" => {
                    label for=(id) { (label) }
                    textarea id=(id) name=(name) required[must] maxlength="2000" { (given) }
                },
                "select" if !options.is_empty() => {
                    label for=(id) { (label) }
                    select id=(id) name=(name) required[must] {
                        option value="" { "Choose one" }
                        @for option in &options { option value=(option) selected[option == given] { (option) } }
                    }
                },
                other => {
                    label for=(id) { (label) }
                    input id=(id) name=(name) type=(if other == "phone" { "tel" } else { "text" }) required[must] maxlength="2000" value=(given);
                },
            }
        }
    }
}

pub struct Can {
    pub move_it: bool,
    pub cancel: bool,
    /// BD's own page for the booking, for a link that can only look.
    pub elsewhere: Option<String>,
}

pub fn booking(view: &BookingView, zone: &Zone, can: &Can, said: &str, wrong: bool) -> Html {
    let booking = &view.booking;
    let title = match booking.status.as_str() {
        "canceled" => "Your booking is canceled",
        "pending" => "You've requested a time",
        _ => "You're booked",
    };
    let at = instant(&booking.start_at);
    let kind = view.event_type.as_ref();
    let live = booking.status != "canceled";
    html! {
        (lead("Your booking", title, None))
        @if !said.is_empty() { @if wrong { (problem(said)) } @else { (notice(said)) } }
        div class="card" {
            @if let Some(kind) = kind { h2 { (kind.name) } }
            p { strong { (at.map(|at| zone.full(at)).unwrap_or_default()) } }
            @if let Some(guest) = &view.invitee { p class="muted" { (guest.name) ", " (guest.email) } }
            @if booking.status == "pending" { p { "It isn't set yet. You'll get an email when it's confirmed." } }
            @if let Some(room) = booking.conference_link.as_deref().filter(|u| live && u.starts_with("https://")) {
                p { a href=(room) rel="noopener noreferrer" { "Join the call" } }
            }
        }
        @if live {
            @if can.move_it { p { a class="button" href="/booking?move=1" { "Move it" } } }
            @if can.cancel {
                details {
                    summary { "Cancel it" }
                    form class="booking" method="post" action="/booking/cancel" {
                        p { label for="cancel-reason" { "Why? (optional)" } textarea id="cancel-reason" name="reason" maxlength="500" {} }
                        button { "Cancel my booking" }
                    }
                }
            }
            @if let Some(url) = &can.elsewhere { p { a href=(url) { "Move or cancel it" } } }
        }
        @if !live { p { a href="/book" { "Book another time" } } }
    }
}

/// Picking the new time.
pub fn reschedule(view: &BookingView, week: &Week, said: &str) -> Html {
    let at = instant(&view.booking.start_at);
    html! {
        (lead("Your booking", "Pick a new time", None))
        @if let Some(at) = at { p { "Now: " strong { (week.zone.full(at)) } } }
        @if !said.is_empty() { (problem(said)) }
        div id="times" {
            (week_bar(week, "/booking", &[("move", "1")]))
            form class="booking" method="post" action="/booking/reschedule" {
                input type="hidden" name="tz" value=(week.zone.name);
                input type="hidden" name="from" value=(week.from);
                (choices(week))
                p { label for="move-reason" { "Why? (optional)" } textarea id="move-reason" name="reason" maxlength="500" {} }
                button { "Move my booking" }
            }
        }
        p { a href="/booking" { "Keep it as it is" } }
    }
}

pub fn no_booking(said: &str) -> Html {
    html! {
        (lead("Your booking", "Nothing to show here", None))
        (notice(said))
        p { a href="/book" { "Book a time" } }
    }
}
