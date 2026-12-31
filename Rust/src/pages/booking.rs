//! Booking a time, and moving or cancelling it afterwards.

use axum::extract::{Path, Request, State};
use axum::http::StatusCode;
use axum::response::{IntoResponse, Response};
use base64::Engine as _;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use jiff::Timestamp;
use jiff::civil::Date;
use maud::Html;
use serde_json::Value;

use super::give::is_email;
use super::home::missing;
use super::posted::Posted;
use crate::app::{App, Site};
use crate::bd::client::{BdClient, BdError, esc};
use crate::bd::scheduling::{
    self, BookingAnswer, BookingView, Change, EventDetail, EventType, Invitee, NewBooking,
};
use crate::util::{clip, filled};
use crate::views::booking::{self as view, Chosen, Details, TAKEN, TRY_AGAIN, Week};
use crate::views::layout::Page;
use crate::web::{Visit, no_store, redirect, text};
use crate::zones::{Zone, days_after, instant};

/// The booking's tokens, `manage~reschedule~cancel`. They can move or cancel
/// it, so no script can read them.
const BOOKING_COOKIE: &str = "bd_booking";
const BOOKING_PATH: &str = "/booking";
const ZONE_COOKIE: &str = "bd_tz";
const TAGS: &[&str] = &["bd:scheduling"];
/// How far ahead the weeks go. BD's own limit for each event type is closer.
const DAYS_AHEAD: i64 = 365;

fn page(app: &Site, title: &str, content: Html) -> Response {
    let page = Page::new(title)
        .styles(view::STYLES)
        .script(view::SCRIPT)
        .show(app, content);
    no_store(page.into_response())
}

/// The visitor's zone: what they chose, or UTC until they or their browser
/// say. True when it's only a guess.
fn zone_of(visit: &Visit) -> (Zone, bool) {
    let said = visit.query("tz").or_else(|| visit.cookie(ZONE_COOKIE));
    match said.and_then(Zone::named) {
        Some(zone) => (zone, false),
        None => (Zone::utc(), true),
    }
}

fn remember_zone(visit: &Visit, zone: &Zone, response: &mut Response) {
    if visit.query("tz").is_some() {
        let year = 60 * 60 * 24 * 365;
        visit
            .cookie_for(ZONE_COOKIE, &zone.name, "/", year)
            .set_on(response);
    }
}

/// The free times in the week from `from`, or from today.
async fn week(bd: &BdClient, slug: &str, zone: Zone, guessed: bool, from: Option<&str>) -> Week {
    let now = Timestamp::now();
    let first = zone.day(now);
    let last = days_after(first, DAYS_AHEAD);
    let asked = from.and_then(|d| d.parse::<Date>().ok()).unwrap_or(first);
    let from = asked.clamp(first, last);
    let start = zone.start_of(from).unwrap_or(now).max(now);
    let end = zone.start_of(days_after(from, 7)).unwrap_or(now);
    let read = bd
        .scheduling()
        .available_slots(slug, &start.to_string(), &end.to_string())
        .await;
    let days = match read {
        Ok(slots) => {
            let times = slots.iter().filter_map(|s| instant(&s.start));
            let mut times: Vec<_> = times.filter(|at| *at >= start && *at < end).collect();
            times.sort_unstable();
            times.dedup();
            let mut days: Vec<(Date, Vec<Timestamp>)> = Vec::new();
            for at in times {
                let day = zone.day(at);
                match days.last_mut().filter(|(d, _)| *d == day) {
                    Some((_, all)) => all.push(at),
                    None => days.push((day, vec![at])),
                }
            }
            Some(days)
        }
        Err(error) => {
            eprintln!("booking times: {error}");
            None
        }
    };
    Week {
        zone,
        guessed,
        from,
        first,
        last,
        days,
    }
}

async fn event(app: &Site, slug: &str) -> Result<EventDetail, BdError> {
    let key = format!("scheduling:{slug}");
    let load = async { app.bd()?.scheduling().event_type(slug).await };
    app.cache.try_fetch(&key, TAGS, load).await
}

/// The page when an event type can't be read.
fn no_event(app: &Site, error: &BdError) -> Response {
    if error.status() == Some(404) {
        return missing(app);
    }
    eprintln!("booking: {error}");
    page(app, "Book a time", view::list(None))
}

pub async fn index(State(app): State<App>) -> Response {
    if app.bd.is_none() {
        return page(&app, "Book a time", view::not_connected());
    }
    let load = async { app.bd()?.scheduling().event_types().await };
    let types: Result<Vec<EventType>, _> = app.cache.try_fetch("scheduling", TAGS, load).await;
    match types {
        Ok(types) => page(&app, "Book a time", view::list(Some(&types))),
        Err(error) => no_event(&app, &error),
    }
}

pub async fn pick(State(app): State<App>, visit: Visit, Path(slug): Path<String>) -> Response {
    let Some(bd) = &app.bd else {
        return page(&app, "Book a time", view::not_connected());
    };
    let event = match event(&app, &slug).await {
        Ok(event) => event,
        Err(error) => return no_event(&app, &error),
    };
    let (zone, guessed) = zone_of(&visit);
    let kind = &event.event_type;
    let at = visit.query("at").and_then(instant);
    let content = match at.filter(|at| *at > Timestamp::now()) {
        Some(at) => view::details(&event, &zone, &Chosen::At(at), &Details::default(), None),
        None => {
            let week = week(bd, &slug, zone.clone(), guessed, visit.query("from")).await;
            view::pick(kind, &week)
        }
    };
    let mut response = page(&app, &kind.name, content);
    remember_zone(&visit, &zone, &mut response);
    response
}

pub async fn book(
    State(app): State<App>,
    visit: Visit,
    Path(slug): Path<String>,
    request: Request,
) -> Response {
    let posted = Posted::read(request).await.unwrap_or_default();
    let Some(bd) = &app.bd else {
        return page(&app, "Book a time", view::not_connected());
    };
    let event = match event(&app, &slug).await {
        Ok(event) => event,
        Err(error) => return no_event(&app, &error),
    };
    let zone = Zone::named(posted.text("tz")).unwrap_or_else(Zone::utc);
    let value = |name: &str, max| clip(posted.text(name).trim(), max);
    let answers = event.questions.iter().enumerate();
    let typed = Details {
        name: value("name", 200),
        email: value("email", 255),
        phone: value("phone", 40),
        notes: value("notes", 2000),
        answers: answers
            .map(|(i, asked)| (asked.id.clone(), value(&format!("q{i}"), 2000)))
            .collect(),
    };
    let title = &event.event_type.name;
    let at = instant(posted.text("start_at")).filter(|at| *at > Timestamp::now());
    let Some(at) = at else {
        let back = format!("/book/{}?tz={}", esc(&slug), esc(&zone.name));
        return redirect(&back);
    };
    let again = |status: StatusCode, said: &str| {
        let content = view::details(&event, &zone, &Chosen::At(at), &typed, Some(said));
        (status, page(&app, title, content)).into_response()
    };
    let unanswered = event.questions.iter().find(|asked| {
        let given = typed.answers.iter().find(|(id, _)| *id == asked.id);
        asked.is_required && given.is_none_or(|(_, v)| v.is_empty())
    });
    let problem = if typed.name.is_empty() {
        Some("Add your name.".to_owned())
    } else if !is_email(&typed.email) {
        Some("Add an email address for the confirmation.".to_owned())
    } else {
        // BD keeps a booking without them, so they're checked here.
        unanswered.map(|asked| format!("Answer \"{}\".", asked.label))
    };
    if let Some(problem) = problem {
        return again(StatusCode::UNPROCESSABLE_ENTITY, &problem);
    }
    let given = typed.answers.iter().filter(|(_, v)| !v.is_empty());
    let booking = NewBooking {
        event_type_slug: slug.clone(),
        start_at: at.to_string(),
        invitee: Invitee {
            name: typed.name.clone(),
            email: typed.email.clone(),
            phone: filled(Some(&typed.phone)),
            timezone: zone.name.clone(),
        },
        answers: given
            .map(|(id, v)| BookingAnswer {
                question_id: id.clone(),
                value_text: v.clone(),
            })
            .collect(),
        notes: filled(Some(&typed.notes)),
    };
    match bd.scheduling().book(&booking).await {
        Ok(booked) => {
            let done = if booked.payment.is_some() {
                "pay"
            } else {
                "booked"
            };
            let mut response = redirect(&format!("{BOOKING_PATH}?done={done}"));
            let tokens = Tokens {
                manage: booked.manage_token,
                reschedule: booked.reschedule_token,
                cancel: booked.cancel_token,
            };
            tokens.keep(&visit, &mut response);
            response
        }
        Err(error) if scheduling::is_taken(&error) => {
            // Everything typed stays; only the time is asked again.
            let day = zone.day(at).to_string();
            let week = week(bd, &slug, zone.clone(), false, Some(&day)).await;
            let chosen = Chosen::Again(&week);
            let content = view::details(&event, &zone, &chosen, &typed, Some(TAKEN));
            (StatusCode::CONFLICT, page(&app, title, content)).into_response()
        }
        Err(error) => {
            eprintln!("booking: {error}");
            again(StatusCode::BAD_GATEWAY, TRY_AGAIN)
        }
    }
}

// A booking someone has

#[derive(Default)]
struct Tokens {
    manage: String,
    reschedule: String,
    cancel: String,
}

/// Which booking a token is for and what it may do. It's signed, but its
/// contents can be read; BD checks the signature.
fn claims(token: &str) -> Option<(String, String)> {
    let part = token.split_once('.')?.0;
    let claims: Value = serde_json::from_slice(&URL_SAFE_NO_PAD.decode(part).ok()?).ok()?;
    let read = |path| text(&claims, path).map(str::to_owned);
    Some((read("/bookingId")?, read("/type")?))
}

impl Tokens {
    fn of(visit: &Visit) -> Self {
        let mut parts = visit.cookie(BOOKING_COOKIE).unwrap_or_default().split('~');
        let mut next = || parts.next().unwrap_or_default().to_owned();
        Tokens {
            manage: next(),
            reschedule: next(),
            cancel: next(),
        }
    }

    /// Any one of them, with what it may do: each can read the booking.
    fn reader(&self) -> Option<(&str, &'static str)> {
        let all = [
            (self.manage.as_str(), "manage"),
            (self.reschedule.as_str(), "reschedule"),
            (self.cancel.as_str(), "cancel"),
        ];
        all.into_iter().find(|(token, _)| !token.is_empty())
    }

    fn keep(&self, visit: &Visit, response: &mut Response) {
        let value = format!("{}~{}~{}", self.manage, self.reschedule, self.cancel);
        let days_90 = 60 * 60 * 24 * 90;
        visit
            .cookie_for(BOOKING_COOKIE, &value, BOOKING_PATH, days_90)
            .set_on(response);
    }
}

/// A link with a booking's token opens here, and the token moves to a cookie
/// so it isn't left in the address.
pub async fn link(visit: Visit, Path(token): Path<String>) -> Response {
    open(&visit, &token)
}

fn open(visit: &Visit, token: &str) -> Response {
    let mut response = redirect(BOOKING_PATH);
    let Some((booking, kind)) = claims(token) else {
        return redirect("/booking?done=expired");
    };
    let mut tokens = Tokens::of(visit);
    let same = tokens
        .reader()
        .and_then(|(t, _)| claims(t))
        .is_some_and(|(id, _)| id == booking);
    if !same {
        tokens = Tokens::default();
    }
    match kind.as_str() {
        "manage" => tokens.manage = token.to_owned(),
        "reschedule" => tokens.reschedule = token.to_owned(),
        "cancel" => tokens.cancel = token.to_owned(),
        _ => return redirect("/booking?done=expired"),
    }
    tokens.keep(visit, &mut response);
    response
}

const EXPIRED: &str =
    "This link is invalid or has expired. The latest email about your booking has a new one.";

/// The booking, or the page that says why there isn't one.
async fn mine(app: &Site, visit: &Visit, tokens: &Tokens) -> Result<BookingView, Box<Response>> {
    let none = |said: &str| Box::new(page(app, "Your booking", view::no_booking(said)));
    let Some(bd) = &app.bd else {
        return Err(Box::new(page(app, "Your booking", view::not_connected())));
    };
    let Some((token, kind)) = tokens.reader() else {
        return Err(none(match visit.query("done") {
            Some("booked" | "pay") => "Your booking went through. The details are in your email.",
            Some("expired") => EXPIRED,
            _ => "A booking you make here shows on this page, in the same browser.",
        }));
    };
    bd.scheduling().booking(token, kind).await.map_err(|error| {
        eprintln!("booking: {error}");
        if error.status() != Some(403) {
            return none("Your booking can't be read right now. Try again in a moment.");
        }
        let mut gone = none(EXPIRED);
        visit
            .clear_cookie(BOOKING_COOKIE, BOOKING_PATH)
            .set_on(&mut gone);
        gone
    })
}

/// The zone the page is in: chosen here, or the one it was booked in.
fn booking_zone(visit: &Visit, booking: &BookingView) -> Zone {
    let booked = booking
        .invitee
        .as_ref()
        .and_then(|g| Zone::named(&g.timezone));
    let chosen = visit.query("tz").and_then(Zone::named);
    chosen.or(booked).unwrap_or_else(|| zone_of(visit).0)
}

fn draw(
    app: &Site,
    visit: &Visit,
    tokens: &Tokens,
    booking: &BookingView,
    said: &str,
    wrong: bool,
) -> Html {
    let can = view::Can {
        move_it: !tokens.reschedule.is_empty() && slug_of(booking).is_some(),
        cancel: !tokens.cancel.is_empty(),
        // BD's emails carry the token that only looks here, and does all of
        // it on BD's own page.
        elsewhere: (tokens.reschedule.is_empty() && tokens.cancel.is_empty())
            .then(|| format!("{}/b/{}", app.config.host, esc(&tokens.manage))),
    };
    view::booking(booking, &booking_zone(visit, booking), &can, said, wrong)
}

fn slug_of(booking: &BookingView) -> Option<&str> {
    let slug = booking.event_type.as_ref()?.slug.as_str();
    Some(slug).filter(|s| !s.is_empty())
}

pub async fn show(State(app): State<App>, visit: Visit) -> Response {
    if let Some(token) = visit.query("token") {
        return open(&visit, token);
    }
    let tokens = Tokens::of(&visit);
    let booking = match mine(&app, &visit, &tokens).await {
        Ok(booking) => booking,
        Err(response) => return *response,
    };
    let live = booking.booking.status != "canceled";
    if visit.query("move").is_some()
        && live
        && !tokens.reschedule.is_empty()
        && let (Some(bd), Some(slug)) = (&app.bd, slug_of(&booking))
    {
        let zone = booking_zone(&visit, &booking);
        let week = week(bd, slug, zone, false, visit.query("from")).await;
        return page(
            &app,
            "Pick a new time",
            view::reschedule(&booking, &week, ""),
        );
    }
    let said = match visit.query("done") {
        Some("pay") if live => {
            "This time has to be paid for before it's confirmed, and this page can't take the payment. We'll be in touch about it."
        }
        Some("booked") if live => "We've emailed you the details.",
        Some("moved") if live => "Your booking has moved. We've emailed you the new time.",
        _ => "",
    };
    page(
        &app,
        "Your booking",
        draw(&app, &visit, &tokens, &booking, said, false),
    )
}

/// The answer to a change BD refused.
fn refused(
    app: &Site,
    visit: &Visit,
    tokens: &Tokens,
    booking: &BookingView,
    error: &BdError,
) -> Response {
    eprintln!("booking: {error}");
    let (status, said) = match error.status() {
        Some(403) => (StatusCode::FORBIDDEN, EXPIRED),
        Some(400) => (StatusCode::CONFLICT, error.message().unwrap_or(TRY_AGAIN)),
        _ => (StatusCode::BAD_GATEWAY, TRY_AGAIN),
    };
    let content = draw(app, visit, tokens, booking, said, true);
    (status, page(app, "Your booking", content)).into_response()
}

pub async fn reschedule(State(app): State<App>, visit: Visit, request: Request) -> Response {
    let posted = Posted::read(request).await.unwrap_or_default();
    let tokens = Tokens::of(&visit);
    let booking = match mine(&app, &visit, &tokens).await {
        Ok(booking) => booking,
        Err(response) => return *response,
    };
    let (Some(bd), Some(slug)) = (&app.bd, slug_of(&booking)) else {
        return redirect(BOOKING_PATH);
    };
    let at = instant(posted.text("start_at")).filter(|at| *at > Timestamp::now());
    let Some(at) = at else {
        return redirect("/booking?move=1");
    };
    let (start, reason) = (at.to_string(), clip(posted.text("reason").trim(), 500));
    let change = Change::Reschedule {
        new_start_at: &start,
    };
    let reason = filled(Some(&reason));
    match bd
        .scheduling()
        .change(&tokens.reschedule, change, reason.as_deref())
        .await
    {
        Ok(_) => redirect("/booking?done=moved"),
        Err(error) if scheduling::is_taken(&error) => {
            let zone = Zone::named(posted.text("tz"));
            let zone = zone.unwrap_or_else(|| booking_zone(&visit, &booking));
            let week = week(bd, slug, zone, false, Some(posted.text("from"))).await;
            let content = view::reschedule(&booking, &week, TAKEN);
            (StatusCode::CONFLICT, page(&app, "Pick a new time", content)).into_response()
        }
        Err(error) => refused(&app, &visit, &tokens, &booking, &error),
    }
}

pub async fn cancel(State(app): State<App>, visit: Visit, request: Request) -> Response {
    let posted = Posted::read(request).await.unwrap_or_default();
    let tokens = Tokens::of(&visit);
    let booking = match mine(&app, &visit, &tokens).await {
        Ok(booking) => booking,
        Err(response) => return *response,
    };
    let Some(bd) = &app.bd else {
        return redirect(BOOKING_PATH);
    };
    let reason = filled(Some(&clip(posted.text("reason").trim(), 500)));
    match bd
        .scheduling()
        .change(&tokens.cancel, Change::Cancel, reason.as_deref())
        .await
    {
        Ok(_) => redirect(BOOKING_PATH),
        Err(error) => refused(&app, &visit, &tokens, &booking, &error),
    }
}
