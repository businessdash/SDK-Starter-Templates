//! Giving: one gift or a monthly one, and a donor's own monthly gifts.

use axum::extract::{Path, Request, State};
use axum::http::StatusCode;
use axum::response::{IntoResponse, Response};
use maud::Html;

use super::home::missing;
use super::posted::Posted;
use crate::app::{App, Site};
use crate::bd::client::BdError;
use crate::bd::donations::{DonationPage, Donor, DonorAuth, NewGift, RecurringGift};
use crate::util::{clip, filled};
use crate::views::give as view;
use crate::views::layout::Page;
use crate::web::{Visit, no_store, redirect};

/// The token from the link BD emailed, kept out of the address.
const DONOR_COOKIE: &str = "bd_donor";
const MANAGE: &str = "/give/manage";

fn show(app: &Site, title: &str, content: Html) -> Response {
    let page = Page::new(title).styles(view::STYLES).show(app, content);
    no_store(page.into_response())
}

/// Dollars as typed ("25", "$1,000.50") in whole cents.
pub fn cents(typed: &str) -> Option<i64> {
    let plain: String = typed
        .trim()
        .trim_start_matches('$')
        .chars()
        .filter(|c| *c != ',')
        .collect();
    let (whole, part) = plain.split_once('.').unwrap_or((&plain, ""));
    let digits = |t: &str| t.bytes().all(|b| b.is_ascii_digit());
    if (whole.is_empty() && part.is_empty()) || part.len() > 2 || !digits(whole) || !digits(part) {
        return None;
    }
    let whole: i64 = if whole.is_empty() {
        0
    } else {
        whole.parse().ok()?
    };
    let part: i64 = format!("{part:0<2}").parse().ok()?;
    whole.checked_mul(100)?.checked_add(part)
}

/// Enough to catch a slip; BD has the last word.
pub fn is_email(text: &str) -> bool {
    let plain = !text.chars().any(|c| c.is_whitespace() || c.is_control());
    let parts = text.split_once('@');
    plain
        && text.len() <= 254
        && parts.is_some_and(|(name, host)| {
            !name.is_empty() && host.contains('.') && !host.contains('@') && !host.ends_with('.')
        })
}

/// What the donor has filled in so far.
fn typed(page: &DonationPage, posted: &Posted) -> view::Typed {
    let monthly = match (page.allow_one_time, page.allow_monthly) {
        (true, true) => posted.text("frequency") == "monthly",
        (_, monthly) => monthly,
    };
    let custom = clip(posted.text("custom").trim(), 20);
    let preset = posted.text(if monthly { "preset_monthly" } else { "preset" });
    let amount = match custom.is_empty() {
        true => preset.parse().ok(),
        false => cents(&custom),
    };
    view::Typed {
        monthly,
        amount: amount.filter(|a| *a > 0),
        custom,
        cover: page.offer_cover_fees && posted.has("cover_fees"),
        name: posted.text("name").trim().to_owned(),
        email: posted.text("email").trim().to_owned(),
        message: posted.text("message").trim().to_owned(),
        updates: page.offer_email_updates && posted.has("updates"),
    }
}

fn blank(page: &DonationPage) -> view::Typed {
    let monthly =
        page.allow_monthly && (page.default_frequency == "monthly" || !page.allow_one_time);
    let presets = match monthly {
        true => &page.monthly_preset_amounts_cents,
        false => &page.preset_amounts_cents,
    };
    view::Typed {
        monthly,
        amount: presets.first().copied(),
        ..view::Typed::default()
    }
}

/// The amount, when the page takes it, or what to say.
fn accepted(page: &DonationPage, amount: Option<i64>) -> Result<i64, String> {
    let amount = amount.ok_or("Choose an amount, or type one.")?;
    let money = |c| view::money(page, c);
    if amount < page.min_amount_cents {
        return Err(format!(
            "The smallest gift is {}.",
            money(page.min_amount_cents)
        ));
    }
    if page.max_amount_cents > 0 && amount > page.max_amount_cents {
        return Err(format!(
            "The largest gift here is {}.",
            money(page.max_amount_cents)
        ));
    }
    Ok(amount)
}

pub async fn page(State(app): State<App>) -> Response {
    let Some(bd) = &app.bd else {
        return show(&app, "Give", view::not_connected());
    };
    match bd.donation_page().await {
        Ok(page) => show(&app, &page.title, view::give(&page, &blank(&page), None)),
        Err(error) => closed(&app, &error),
    }
}

fn closed(app: &Site, error: &BdError) -> Response {
    eprintln!("give: {error}");
    show(app, "Give", view::closed())
}

pub async fn post(State(app): State<App>, request: Request) -> Response {
    let Some(bd) = &app.bd else {
        return show(&app, "Give", view::not_connected());
    };
    let posted = Posted::read(request).await.unwrap_or_default();
    // Asked again rather than kept: giving may have been switched off since.
    let page = match bd.donation_page().await {
        Ok(page) => page,
        Err(error) => return closed(&app, &error),
    };
    let typed = typed(&page, &posted);
    let again = |status: StatusCode, problem: &str| {
        let content = view::give(&page, &typed, Some(problem));
        (status, show(&app, &page.title, content)).into_response()
    };
    if !page.is_accepting_gifts() {
        return again(StatusCode::CONFLICT, "");
    }
    let refused = |problem: &str| again(StatusCode::UNPROCESSABLE_ENTITY, problem);
    let amount = match accepted(&page, typed.amount) {
        Ok(amount) => amount,
        Err(problem) => return refused(&problem),
    };
    if typed.name.is_empty() || typed.name.chars().count() > 120 {
        return refused("Add your name, up to 120 characters.");
    }
    if !is_email(&typed.email) {
        return refused("Add an email address for the receipt.");
    }
    if typed.message.chars().count() > 500 {
        return refused("Keep the note to 500 characters.");
    }
    // Nobody pays a fee they haven't seen in cents. Without JavaScript the
    // page can't follow the amount, so it's shown once more here.
    let fee = page.cover_fee_cents(amount);
    if typed.cover && posted.text("fee_shown") != fee.to_string() {
        let total = view::money(&page, amount + fee);
        return again(
            StatusCode::OK,
            &format!(
                "With the fee covered, your gift comes to {total}. Press the button again to go on."
            ),
        );
    }
    let origin = bd.origin();
    let kind = if typed.monthly { "monthly" } else { "one_time" };
    let gift = NewGift {
        amount_cents: amount,
        frequency: kind.to_owned(),
        cover_fees: typed.cover,
        donor: Donor {
            name: typed.name.clone(),
            email: typed.email.clone(),
        },
        message: filled(Some(&typed.message)),
        email_updates: typed.updates,
        success_url: Some(format!("{origin}/give/thanks?gift={kind}")),
        cancel_url: Some(format!("{origin}/give")),
    };
    match bd.start_donation_checkout(&gift).await {
        Ok(checkout) if checkout.url.starts_with("https://") => redirect(&checkout.url),
        Ok(_) => again(StatusCode::BAD_GATEWAY, view::TRY_AGAIN),
        Err(error) => {
            eprintln!("give: {error}");
            match error.status() {
                Some(400) => refused(error.message().unwrap_or(view::TRY_AGAIN)),
                Some(409) => {
                    (StatusCode::CONFLICT, show(&app, "Give", view::closed())).into_response()
                }
                _ => again(StatusCode::BAD_GATEWAY, view::TRY_AGAIN),
            }
        }
    }
}

/// What covering the fee adds, as the amount changes (htmx).
pub async fn fee(State(app): State<App>, request: Request) -> Response {
    let posted = Posted::read(request).await.unwrap_or_default();
    let page = app
        .cache
        .fetch(
            "donations:page",
            &["bd:donations"],
            DonationPage::default(),
            async { app.bd()?.donation_page().await },
        )
        .await;
    let typed = typed(&page, &posted);
    no_store(view::fee(&page, typed.amount).into_response())
}

pub async fn thanks(State(app): State<App>, visit: Visit) -> Response {
    let page = match &app.bd {
        Some(bd) => bd.donation_page().await.unwrap_or_default(),
        None => DonationPage::default(),
    };
    let monthly = visit.query("gift") == Some("monthly");
    show(&app, "Thank you", view::thanks(&page, monthly))
}

// A donor's monthly gifts

pub async fn manage(State(app): State<App>, visit: Visit) -> Response {
    // The link BD emails opens this page with the token in its address. Moved
    // to a cookie, it's in no history, bookmark or shared address.
    if let Some(token) = visit.query("bd_donor_token") {
        let mut response = redirect(MANAGE);
        let cookie = visit.cookie_for(DONOR_COOKIE, token, MANAGE, 60 * 60 * 24);
        cookie.set_on(&mut response);
        return response;
    }
    let notice = match visit.query("done") {
        Some("pause") => "Your gift is paused. Nothing is charged until it restarts.",
        Some("resume") => "Your gift is on again.",
        Some("amount") => "The new amount starts with your next gift.",
        Some("end") => "Your monthly gift has ended. Thank you for giving.",
        Some("link") => {
            "If that address has a monthly gift here, a private link is on its way. It works for 24 hours."
        }
        _ => "",
    };
    manage_page(&app, &visit, StatusCode::OK, notice, false).await
}

/// Who's asking: the emailed link first, then a signed-in customer.
fn donors(visit: &Visit) -> Vec<DonorAuth<'_>> {
    let token = visit.cookie(DONOR_COOKIE).map(DonorAuth::Token);
    let session = visit.session().map(DonorAuth::Session);
    token.into_iter().chain(session).collect()
}

async fn manage_page(
    app: &Site,
    visit: &Visit,
    status: StatusCode,
    notice: &str,
    problem: bool,
) -> Response {
    let Some(bd) = &app.bd else {
        return show(app, "Your monthly gift", view::not_connected());
    };
    let mut gifts: Option<Vec<RecurringGift>> = None;
    let (mut why, mut expired) = (String::new(), false);
    for donor in donors(visit) {
        match bd.recurring_gifts(&donor).await {
            Ok(found) => {
                gifts = Some(found);
                break;
            }
            Err(error) => {
                expired |= matches!(donor, DonorAuth::Token(_)) && error.status() == Some(401);
                why = match error.code() {
                    Some("link_expired" | "signed_out" | "email_unverified") => {
                        error.message().unwrap_or_default().to_owned()
                    }
                    _ => {
                        eprintln!("give/manage: {error}");
                        view::TRY_AGAIN.to_owned()
                    }
                };
            }
        }
    }
    let content = match &gifts {
        Some(gifts) => {
            let page = bd.donation_page().await.unwrap_or_default();
            view::manage(&page, gifts, notice, problem)
        }
        None if notice.is_empty() => view::ask_for_link(&why, !why.is_empty()),
        None => view::ask_for_link(notice, problem),
    };
    let mut response = (status, show(app, "Your monthly gift", content)).into_response();
    if expired {
        visit
            .clear_cookie(DONOR_COOKIE, MANAGE)
            .set_on(&mut response);
    }
    response
}

pub async fn send_link(State(app): State<App>, visit: Visit, request: Request) -> Response {
    let posted = Posted::read(request).await.unwrap_or_default();
    let email = posted.text("email").trim();
    let Some(bd) = &app.bd else {
        return show(&app, "Your monthly gift", view::not_connected());
    };
    if !is_email(email) {
        let status = StatusCode::UNPROCESSABLE_ENTITY;
        return manage_page(&app, &visit, status, "Add your email address.", true).await;
    }
    let back = format!("{}{MANAGE}", bd.origin());
    match bd.request_donor_manage_link(email, Some(&back)).await {
        Ok(()) => redirect("/give/manage?done=link"),
        Err(error) => {
            eprintln!("give/manage: {error}");
            manage_page(&app, &visit, StatusCode::BAD_GATEWAY, view::TRY_AGAIN, true).await
        }
    }
}

/// Forget the emailed link on this browser.
pub async fn forget(visit: Visit) -> Response {
    let mut response = redirect(MANAGE);
    visit
        .clear_cookie(DONOR_COOKIE, MANAGE)
        .set_on(&mut response);
    response
}

pub async fn change(
    State(app): State<App>,
    visit: Visit,
    Path((id, action)): Path<(String, String)>,
    request: Request,
) -> Response {
    let posted = Posted::read(request).await.unwrap_or_default();
    let Some(bd) = &app.bd else {
        return show(&app, "Your monthly gift", view::not_connected());
    };
    let refuse = |problem: &'static str| {
        let status = StatusCode::UNPROCESSABLE_ENTITY;
        manage_page(&app, &visit, status, problem, true)
    };
    let mut last = None;
    for donor in donors(&visit) {
        let done = match action.as_str() {
            "pause" => {
                let months = match posted.text("months") {
                    "1" => Some(1),
                    "2" => Some(2),
                    "3" => Some(3),
                    "open" => None,
                    _ => return refuse("Choose how long to pause.").await,
                };
                bd.pause_recurring_gift(&donor, &id, months).await
            }
            "resume" => bd.resume_recurring_gift(&donor, &id).await,
            "end" => bd.end_recurring_gift(&donor, &id).await,
            "amount" => {
                let Some(amount) = cents(posted.text("amount")).filter(|a| *a > 0) else {
                    return refuse("Type the new amount, like 25 or 25.50.").await;
                };
                let cover = posted.has("cover_fees");
                bd.change_recurring_gift_amount(&donor, &id, amount, cover)
                    .await
            }
            _ => return missing(&app),
        };
        match done {
            Ok(_) => return redirect(&format!("{MANAGE}?done={action}")),
            // The link has run out; the sign-in may still do.
            Err(error) if error.status() == Some(401) => last = Some(error),
            Err(error) => {
                last = Some(error);
                break;
            }
        }
    }
    let Some(error) = last else {
        return redirect(MANAGE);
    };
    eprintln!("give/manage: {error}");
    let (status, words) = match error.status() {
        Some(status @ 400..=409) => (
            StatusCode::from_u16(status).unwrap_or(StatusCode::BAD_REQUEST),
            error.message().unwrap_or(view::TRY_AGAIN),
        ),
        _ => (StatusCode::BAD_GATEWAY, view::TRY_AGAIN),
    };
    manage_page(&app, &visit, status, words, true).await
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn dollars_become_whole_cents() {
        let good = [
            ("25", 2500),
            ("$1,000.50", 100_050),
            (" 0.5 ", 50),
            (".99", 99),
            ("19.99", 1999),
            ("5.", 500),
        ];
        for (typed, want) in good {
            assert_eq!(cents(typed), Some(want), "{typed}");
        }
        for bad in [
            "",
            ".",
            "-5",
            "1e3",
            "2.505",
            "five",
            "99999999999999999999",
            "٣",
        ] {
            assert_eq!(cents(bad), None, "{bad}");
        }
    }

    #[test]
    fn emails() {
        assert!(is_email("ada@example.com"));
        for bad in [
            "",
            "ada",
            "@example.com",
            "a b@example.com",
            "a@b",
            "a@b@c.d",
            "a@b.",
        ] {
            assert!(!is_email(bad), "{bad}");
        }
    }
}
