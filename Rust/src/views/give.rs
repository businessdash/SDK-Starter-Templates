//! The giving page, its thank-you, and a donor's monthly gifts.

use maud::{Html, html};

use super::layout::{lead, notice, problem};
use crate::bd::client::esc;
use crate::bd::donations::{DonationPage, RecurringGift};
use crate::bd::{money as prices, post_html};
use crate::dates;

pub const STYLES: &[&str] = &["/bd-pages.css", "/give.css"];
pub const TRY_AGAIN: &str = "That didn't go through. Nothing was charged. Try again in a moment.";

#[derive(Default)]
pub struct Typed {
    pub monthly: bool,
    /// In cents, from the typed amount or the chosen button.
    pub amount: Option<i64>,
    pub custom: String,
    pub cover: bool,
    pub name: String,
    pub email: String,
    pub message: String,
    pub updates: bool,
}

pub fn money(page: &DonationPage, cents: i64) -> String {
    prices::cents(Some(cents), Some(&page.currency))
}

/// `25`, or `25.50`: for a box.
fn plain(cents: i64) -> String {
    match cents % 100 {
        0 => (cents / 100).to_string(),
        part => format!("{}.{part:02}", cents / 100),
    }
}

pub fn not_connected() -> Html {
    html! {
        (lead("Give", "Support our work", None))
        (notice("This page shows your giving page from BusinessDash once the site is connected: its amounts, monthly giving and your own wording."))
    }
}

pub fn closed() -> Html {
    html! {
        (lead("Give", "Support our work", None))
        (notice("Online giving opens soon."))
    }
}

pub fn give(page: &DonationPage, typed: &Typed, said: Option<&str>) -> Html {
    let title = if page.title.is_empty() {
        "Give"
    } else {
        &page.title
    };
    let both = page.allow_one_time && page.allow_monthly;
    let groups = [
        (
            false,
            page.allow_one_time,
            "preset",
            &page.preset_amounts_cents,
        ),
        (
            true,
            page.allow_monthly,
            "preset_monthly",
            &page.monthly_preset_amounts_cents,
        ),
    ];
    html! {
        (lead(&page.org_name, title, None))
        @if let Some(appeal) = &page.appeal { p class="give__appeal" { (appeal) } }
        @if !page.is_accepting_gifts() || !(page.allow_one_time || page.allow_monthly) {
            (notice("Online giving opens soon."))
        } @else {
            form class="give" method="post" action="/give" {
                @if let Some(said) = said.filter(|s| !s.is_empty()) { (problem(said)) }
                // Everything the fee depends on. With htmx the cents below
                // follow each change.
                div class="give__gift" hx-post="/give/fee" hx-trigger="change, input delay:300ms"
                    hx-target="#give-fee" hx-swap="outerHTML" hx-include="closest form" hx-sync="this:replace" {
                    @if both {
                        fieldset class="give__choices" {
                            legend { "How often" }
                            @for (id, value, label) in [("give-once", "one_time", "One time"), ("give-monthly", "monthly", "Monthly")] {
                                label { input type="radio" id=(id) name="frequency" value=(value) checked[(value == "monthly") == typed.monthly]; " " (label) }
                            }
                        }
                    }
                    // Both are here and the stylesheet shows the one chosen
                    // above, so it works without JavaScript.
                    @for (monthly, offered, name, amounts) in groups {
                        @if offered && !amounts.is_empty() {
                            fieldset class={ "give__choices give__amounts give__amounts--" @if monthly { "monthly" } @else { "once" } } {
                                legend { @if monthly { "Each month" } @else { "Amount" } }
                                @for (i, cents) in amounts.iter().enumerate() {
                                    @let chosen = match typed.monthly == monthly {
                                        true => typed.custom.is_empty() && typed.amount == Some(*cents),
                                        false => i == 0,
                                    };
                                    label { input type="radio" id={ (name) "-" (i) } name=(name) value=(cents) checked[chosen]; " " (money(page, *cents)) }
                                }
                            }
                        }
                    }
                    p {
                        label for="give-custom" { "Another amount" }
                        input id="give-custom" name="custom" inputmode="decimal" autocomplete="off" maxlength="20" value=(typed.custom) aria-describedby="give-limits";
                        small id="give-limits" class="muted" {
                            "From " (money(page, page.min_amount_cents))
                            @if page.max_amount_cents > 0 { " to " (money(page, page.max_amount_cents)) }
                            ". What you type here counts over the buttons."
                        }
                    }
                    @if page.offer_cover_fees {
                        p {
                            label class="give__check" {
                                input type="checkbox" id="give-cover" name="cover_fees" checked[typed.cover];
                                " Cover the card fee, so the whole gift arrives"
                            }
                            (fee(page, typed.amount))
                        }
                    }
                }
                p { label for="give-name" { "Your name" } input id="give-name" name="name" required maxlength="120" autocomplete="name" value=(typed.name); }
                p { label for="give-email" { "Email, for the receipt" } input id="give-email" name="email" type="email" required maxlength="254" autocomplete="email" value=(typed.email); }
                p { label for="give-message" { "A note (optional)" } textarea id="give-message" name="message" maxlength="500" { (typed.message) } }
                @if page.offer_email_updates {
                    p { label class="give__check" { input type="checkbox" id="give-updates" name="updates" checked[typed.updates]; " Email me updates" } }
                }
                button { "Continue to payment" }
                p class="give__tax" { (page.tax_statement) }
            }
            @if page.allow_monthly { p { a href="/give/manage" { "Change a monthly gift" } } }
        }
    }
}

/// What covering the fee adds. The hidden box says which cents were shown.
pub fn fee(page: &DonationPage, amount: Option<i64>) -> Html {
    let fee = page.cover_fee_cents(amount.unwrap_or(0));
    html! {
        span id="give-fee" class="give__fee muted" role="status" {
            @if let Some(amount) = amount.filter(|_| fee > 0) {
                "Adds " (money(page, fee)) " to " (money(page, amount)) ": " (money(page, amount.saturating_add(fee))) " in all."
                input type="hidden" name="fee_shown" value=(fee);
            }
        }
    }
}

pub fn thanks(page: &DonationPage, monthly: bool) -> Html {
    let words = page
        .thank_you_html
        .as_deref()
        .filter(|h| !h.trim().is_empty());
    html! {
        (lead(&page.org_name, "Thank you", None))
        @if let Some(words) = words {
            // `safe` keeps only its own list of tags.
            div { (Html::from_already_escaped(post_html::safe(Some(words)))) }
        } @else if let Some(words) = &page.thank_you_message {
            p class="give__appeal" { (words) }
        }
        p { "Your receipt is on its way by email." }
        @if monthly { p { "You can pause, change or end your monthly gift " a href="/give/manage" { "here" } " at any time." } }
    }
}

pub fn ask_for_link(said: &str, wrong: bool) -> Html {
    html! {
        (lead("Give", "Your monthly gift", Some("Pause it, change the amount or end it.")))
        @if !said.is_empty() { @if wrong { (problem(said)) } @else { (notice(said)) } }
        form class="give" method="post" action="/give/manage/link" {
            p {
                label for="manage-email" { "The email you give with" }
                input id="manage-email" name="email" type="email" required maxlength="254" autocomplete="email";
            }
            button { "Email me a link" }
        }
        p { "Have an account here? " a href="/my-account?next=/give/manage" { "Sign in" } " instead." }
    }
}

pub fn manage(page: &DonationPage, gifts: &[RecurringGift], said: &str, wrong: bool) -> Html {
    html! {
        (lead(&page.org_name, "Your monthly gift", None))
        @if !said.is_empty() { @if wrong { (problem(said)) } @else { (notice(said)) } }
        @if gifts.is_empty() { p { "There's no monthly gift under this email." } }
        @for (i, gift) in gifts.iter().enumerate() { (one_gift(page, gift, i)) }
        form method="post" action="/give/manage/forget" { button class="give__quiet" { "Use another email" } }
    }
}

fn one_gift(page: &DonationPage, gift: &RecurringGift, index: usize) -> Html {
    let price = |c| prices::cents(Some(c), Some(&gift.currency));
    let to = |action: &str| format!("/give/manage/{}/{action}", esc(&gift.id));
    let live = gift.status != "ended";
    let restarts = gift.pause.as_ref().and_then(|p| p.resumes_on.as_deref());
    html! {
        section class="card give__card" {
            h2 { (price(gift.total_amount_cents)) " a month" }
            @if gift.covered_fee_cents > 0 {
                p class="muted" { (price(gift.amount_cents)) " and " (price(gift.covered_fee_cents)) " for the card fee" }
            }
            p {
                @match gift.status.as_str() {
                    "active" => { "Next gift: " (dates::long(gift.next_gift_at.as_deref())) },
                    "paused" => {
                        @if restarts.is_some() { "Paused. It restarts on " (dates::long(restarts)) "." }
                        @else { "Paused until you restart it." }
                    },
                    "past_due" => { "The last payment didn't go through. The card will be tried again." },
                    "ended" => { "Ended " (dates::long(gift.ended_at.as_deref())) },
                    other => { (other) },
                }
            }
            @if live {
                @if gift.status == "paused" {
                    form method="post" action=(to("resume")) { button { "Restart it" } }
                }
                @if gift.status != "past_due" {
                    details {
                        summary { @if gift.status == "paused" { "Change how long it's paused" } @else { "Pause it" } }
                        form class="give" method="post" action=(to("pause")) {
                            label for={ "pause-" (index) } { "For how long" }
                            select id={ "pause-" (index) } name="months" {
                                option value="1" { "Skip 1 month" }
                                option value="2" { "Skip 2 months" }
                                option value="3" { "Skip 3 months" }
                                option value="open" { "Until I restart it" }
                            }
                            button { "Pause" }
                        }
                    }
                }
                details {
                    summary { "Change the amount" }
                    form class="give" method="post" action=(to("amount")) {
                        label for={ "amount-" (index) } { "Each month" }
                        input id={ "amount-" (index) } name="amount" required inputmode="decimal" maxlength="20" autocomplete="off" value=(plain(gift.amount_cents));
                        @if page.offer_cover_fees || gift.covered_fee_cents > 0 {
                            label class="give__check" {
                                input type="checkbox" name="cover_fees" checked[gift.covered_fee_cents > 0];
                                " Cover the card fee ("
                                (plain(page.cover_fee.rate_bps)) "% and " (price(page.cover_fee.fixed_cents)) ")"
                            }
                        }
                        p class="muted" { "It starts with the next gift. Nothing is charged now." }
                        button { "Change it" }
                    }
                }
                details {
                    summary { "End it" }
                    form class="give" method="post" action=(to("end")) {
                        p { "No more gifts will be charged." }
                        button { "End my monthly gift" }
                    }
                }
            }
        }
    }
}
