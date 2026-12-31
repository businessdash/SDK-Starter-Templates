//! The customer's account, its deletion, and the sign-in screen.

use maud::{Html, html};
use serde::Deserialize;
use serde_json::Value;

use super::layout::notice;
use crate::bd::client::esc;
use crate::bd::sign_in::{Field, Provider, Step, palette, provider_button};
use crate::dates;
use crate::pages::sign_in::Screen;
use crate::web::{link, text};

pub const REVIEW_SENT: &str =
    "Thanks! Your review was submitted and will appear once it's approved.";
const PLAN_FAILED: &str = "We couldn't change your plan. Please try again.";

/// What the signed-in page shows.
pub struct Account<'a> {
    pub user: &'a Value,
    /// `{ subscription, offerings }`, or nothing when BD couldn't be read.
    pub plans: Option<&'a Value>,
    pub change: Option<PlanChange>,
    /// Their jobs, or nothing when BD couldn't be read.
    pub work: Option<&'a Value>,
    pub notice: Option<&'a str>,
    pub draft: Option<&'a Draft>,
}

/// What the last change to the plan did (`?plan=`).
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum PlanChange {
    Cancelled,
    Resumed,
    Failed,
}

impl PlanChange {
    pub fn from_query(value: &str) -> Option<Self> {
        match value {
            "cancelled" => Some(PlanChange::Cancelled),
            "resumed" => Some(PlanChange::Resumed),
            "error" => Some(PlanChange::Failed),
            _ => None,
        }
    }
}

/// A review as it was typed, and what kept it from going.
#[derive(Default, Deserialize)]
#[serde(default)]
pub struct Draft {
    #[serde(rename = "jobId")]
    pub job_id: String,
    pub rating: String,
    pub title: String,
    pub body: String,
    #[serde(skip)]
    pub problem: Option<&'static str>,
}

pub fn account(page: &Account) -> Html {
    let problem = page.draft.and_then(|d| d.problem);
    html! {
        h1 { "My account" }
        p {
            @match text(page.user, "/firstName") {
                Some(name) => { "Welcome back, " (name) "." },
                None => { "Your jobs, quotes, and invoices live here." },
            }
        }
        p class="muted" {
            @if let Some(email) = text(page.user, "/email") { "Signed in as " (email) ". " }
            a href="/api/bd-auth/sign-out" { "Sign out" }
        }
        @if let Some(said) = page.notice { (notice(said)) }
        @if let Some(said) = problem { (super::layout::problem(said)) }
        (plan_section(page.plans, page.change))
        (jobs(page))
        p { a href="/members" { "Members page" } }
        p class="account-delete" { a href="/api/bd-auth/delete-account" { "Delete my account" } }
    }
}

fn yes(value: &Value, path: &str) -> bool {
    value.pointer(path) == Some(&Value::Bool(true))
}

/// Their plan, with Cancel, or Keep my plan while a cancellation is pending.
/// What the last change did wins over the stored state, which lags until the
/// payment provider confirms.
///
/// Left out when there's nothing to say: no plan and none on sale, or BD
/// couldn't be read.
fn plan_section(plans: Option<&Value>, change: Option<PlanChange>) -> Html {
    // `hasAccess`, not `status`: a cancelled plan keeps its access until the
    // paid time ends.
    let held = plans
        .and_then(|p| p.get("subscription"))
        .filter(|p| yes(p, "/hasAccess"));
    let offers = plans.and_then(|p| p.get("offerings")?.as_array());
    let on_sale = offers.is_some_and(|o| !o.is_empty());
    let failed = change == Some(PlanChange::Failed);
    if held.is_none() && !on_sale && !failed {
        return html! {};
    }
    html! {
        section {
            h2 { "Your plan" }
            div class="account-card" {
                @if let Some(plan) = held {
                    (held_plan(plan, change))
                } @else if plans.is_some() {
                    p { "You don't have a plan yet." }
                }
                @if held.is_none() && on_sale {
                    p { a class="button" href="/subscriptions" { "See plans" } }
                }
                @if failed {
                    p class="notice notice-error" role="alert" { (PLAN_FAILED) }
                }
            }
        }
    }
}

fn held_plan(plan: &Value, change: Option<PlanChange>) -> Html {
    let cancelled = match change {
        Some(PlanChange::Cancelled) => true,
        Some(PlanChange::Resumed) => false,
        _ => yes(plan, "/cancelledButActive"),
    };
    let lifetime = text(plan, "/type") == Some("lifetime");
    let until = dates::short(text(plan, "/expiresAt"));
    let (intent, button) = match cancelled {
        true => ("resume", "Keep my plan"),
        false => ("cancel", "Cancel plan"),
    };
    html! {
        div class="account-card__head" {
            h3 { (text(plan, "/plan/name").unwrap_or("Subscription")) }
            span class="badge" { @if cancelled { "Cancelled" } @else { "Active" } }
        }
        @if lifetime {
            p class="muted" { "Yours for good. Nothing renews." }
        } @else {
            p class="muted" {
                @if cancelled {
                    "It won't renew. You keep everything"
                    @if !until.is_empty() { " until " (until) }
                    "."
                } @else if until.is_empty() {
                    "Renews automatically."
                } @else {
                    "Renews " (until) "."
                }
            }
            form method="post" action="/my-account/plan" {
                input type="hidden" name="intent" value=(intent);
                button type="submit" { (button) }
            }
        }
    }
}

fn jobs(page: &Account) -> Html {
    let Some(work) = page.work else {
        return html! {
            p class="notice" { "We couldn't load your jobs just now. Please try again in a minute." }
        };
    };
    if yes(work, "/unlinked") {
        return html! {
            p class="notice" {
                "We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here."
            }
        };
    }
    let all = work.get("jobs").and_then(Value::as_array);
    let all = all.map(Vec::as_slice).unwrap_or_default();
    let (past, current): (Vec<_>, Vec<_>) = all
        .iter()
        .partition(|job| text(job, "/statusCompletedAt").is_some());
    html! {
        @if all.is_empty() { p class="notice" { "You don't have any jobs yet." } }
        (job_list("Current jobs", &current, page.draft))
        (job_list("Past jobs", &past, page.draft))
    }
}

fn job_list(title: &str, jobs: &[&Value], draft: Option<&Draft>) -> Html {
    html! {
        @if !jobs.is_empty() {
            section {
                h2 { (title) }
                ul class="account-jobs" { @for job in jobs { (job_card(job, draft)) } }
            }
        }
    }
}

fn job_card(job: &Value, draft: Option<&Draft>) -> Html {
    let date = |path| Some(dates::short(text(job, path))).filter(|d| !d.is_empty());
    let completed = text(job, "/statusCompletedAt").is_some();
    let id = text(job, "/id").unwrap_or_default();
    let draft = draft.filter(|d| !id.is_empty() && d.job_id == id);
    html! {
        li class="account-card" {
            div class="account-card__head" {
                h3 { (text(job, "/name").map_or("Service job", str::trim)) }
                span class="badge" { @if completed { "Completed" } @else { "In progress" } }
            }
            p class="muted" {
                (pretty_status(text(job, "/status").unwrap_or_default()))
                @if let Some(done) = date("/statusCompletedAt") {
                    " · Completed " (done)
                } @else if let Some(started) = date("/startDate") {
                    " · Started " (started)
                }
                @if !completed { @if let Some(due) = date("/dueDate") { " · Due " (due) } }
            }
            details open[draft.is_some()] {
                summary { "Leave a review" }
                (review_form(id, draft))
            }
        }
    }
}

fn review_form(job_id: &str, draft: Option<&Draft>) -> Html {
    let typed = |pick: fn(&Draft) -> &str| draft.map_or("", pick);
    let rating = Some(typed(|d| &d.rating)).filter(|r| !r.is_empty());
    let rating = rating.unwrap_or("5");
    html! {
        form class="account-review" method="post" action="/my-account/review" {
            input type="hidden" name="jobId" value=(job_id);
            label {
                "Rating"
                select name="rating" {
                    @for n in ["5", "4", "3", "2", "1"] {
                        option value=(n) selected[n == rating] {
                            ("★".repeat(n.parse().unwrap_or(0))) " (" (n) ")"
                        }
                    }
                }
            }
            label {
                "Title (optional)"
                input name="title" maxlength="200" placeholder="Great service" value=(typed(|d| &d.title));
            }
            label {
                "Your review"
                textarea name="body" maxlength="5000" required placeholder="Tell us how it went…" {
                    (typed(|d| &d.body))
                }
            }
            button type="submit" { "Submit review" }
        }
    }
}

/// `in_progress` as `In Progress`.
fn pretty_status(status: &str) -> String {
    let words = status.split(|c: char| c == '_' || c == '-' || c.is_whitespace());
    let words: Vec<String> = words
        .filter(|word| !word.is_empty())
        .map(|word| {
            let mut letters = word.chars();
            let first = letters.next().map(|c| c.to_uppercase().to_string());
            first.unwrap_or_default() + letters.as_str()
        })
        .collect();
    words.join(" ")
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Deletion {
    Confirm,
    Deleted,
    Failed,
    SignedOut,
}

pub fn delete_account(state: Deletion) -> Html {
    match state {
        Deletion::Confirm => html! {
            h1 { "Delete your account?" }
            p { "This deletes your account with us: your profile, saved settings and anything waiting in your cart. You'll be signed out." }
            p class="muted" { "Records of past orders and invoices stay with us, as the law asks. This can't be undone." }
            form method="post" action="/api/bd-auth/delete-account" {
                label {
                    input type="checkbox" name="confirm" value="yes" required;
                    " I understand my account is deleted for good."
                }
                p { button type="submit" { "Delete my account" } " " a href="/my-account" { "Cancel" } }
            }
        },
        Deletion::Deleted => html! {
            h1 { "Your account is deleted" }
            p { "You're signed out. Thank you for being with us." }
            p { a href="/" { "Done" } }
        },
        Deletion::Failed => html! {
            h1 { "Something went wrong" }
            p { "Your account couldn't be deleted just now. Please try again in a minute." }
            p { a href="/api/bd-auth/delete-account" { "Try again" } }
        },
        Deletion::SignedOut => html! {
            h1 { "Sign in first" }
            p { "Sign in with the account you want to delete, then come back to this page." }
            p { a href="/my-account" { "Sign in" } }
        },
    }
}

// The sign-in screen: the markup of the SDK's `<BdSignIn>`, styled by its
// stylesheet (`Public/bd-sign-in.css`).

const ID: &str = "bd-sign-in";
const POST: &str = "/my-account/sign-in";

/// The signed-out account page.
pub fn signed_out(screen: &Screen) -> Html {
    html! {
        h1 { "My account" }
        link rel="stylesheet" href="/bd-sign-in.css";
        div class="signin-card" { (sign_in(screen)) }
        // `autofocus` isn't followed in content htmx swaps in.
        script {
            (Html::from_already_escaped_const(r#"document.body.addEventListener("bd-sign-in-focus",function(e){var el=document.getElementById("bd-sign-in-"+e.detail.value);if(el)el.focus();});"#))
        }
    }
}

struct Texts {
    title: String,
    subtitle: String,
    button: &'static str,
    hint: Option<&'static str>,
    links: &'static [(&'static str, &'static str)],
}

fn texts(screen: &Screen) -> Texts {
    const RULE: Option<&str> = Some("At least 10 characters.");
    let name = screen.options.name.as_deref();
    let email = screen.pending.as_ref().map_or("", |p| p.email.as_str());
    match screen.step {
        Step::SignIn => Texts {
            title: name.map_or("Sign in".to_owned(), |n| format!("Sign in to {n}")),
            subtitle: "Sign in to see your jobs and invoices.".to_owned(),
            button: "Sign in",
            hint: None,
            links: if screen.options.password {
                &[
                    ("forgot", "Forgot password?"),
                    ("createAccount", "New here? Create an account"),
                ]
            } else {
                &[]
            },
        },
        Step::CreateAccount => {
            let code = "We'll email you a code to confirm it.";
            Texts {
                title: name.map_or("Create your account".to_owned(), |n| {
                    format!("Create your {n} account")
                }),
                subtitle: name.map_or(code.to_owned(), |n| {
                    format!("Your account with {n}. {code}")
                }),
                button: "Create account",
                hint: RULE,
                links: &[("signIn", "Already have an account? Sign in")],
            }
        }
        Step::Forgot => Texts {
            title: "Reset your password".to_owned(),
            subtitle: "Enter your email and we'll send you a code.".to_owned(),
            button: "Send code",
            hint: None,
            links: &[("signIn", "Back to sign in")],
        },
        Step::Code => {
            let sent = format!("We sent a 6-digit code to {email}.");
            let reset = screen.resets_password();
            Texts {
                title: "Check your email".to_owned(),
                subtitle: if reset {
                    format!("{sent} Enter it with your new password.")
                } else {
                    sent
                },
                button: "Continue",
                hint: RULE.filter(|_| reset),
                links: &[("resend", "Send a new code"), ("signIn", "Back to sign in")],
            }
        }
    }
}

/// The whole screen: what htmx swaps on each step.
pub fn sign_in(screen: &Screen) -> Html {
    let texts = texts(screen);
    let options = &screen.options;
    let style = palette(
        options.primary_color.as_deref(),
        options.secondary_color.as_deref(),
    );
    let names = [Field::FirstName, Field::LastName];
    let fields = screen.fields();
    html! {
        div class="bd-sign-in" id=(ID) style=(style) {
            form class="bd-sign-in__form" method="post" action=(POST) novalidate
                hx-post=(POST) hx-target={ "#" (ID) } hx-swap="outerHTML" hx-indicator={ "#" (ID) }
                hx-disabled-elt="find .bd-sign-in__primary" {
                input type="hidden" name="step" value=(screen.step.name());
                @if let Some(sealed) = &screen.sealed { input type="hidden" name="state" value=(sealed); }
                @if let Some(next) = &screen.next { input type="hidden" name="next" value=(next); }
                fieldset class="bd-sign-in__fieldset" {
                    div class="bd-sign-in__header" {
                        @if let Some(logo) = &options.logo_url {
                            img class="bd-sign-in__logo" src=(logo) alt="" onerror="this.hidden=true";
                        }
                        h2 class="bd-sign-in__title" { (texts.title) }
                        p class="bd-sign-in__subtitle" { (texts.subtitle) }
                    }
                    div class="bd-sign-in__body" {
                        div class="bd-sign-in__body" {
                            @if fields.contains(&Field::FirstName) {
                                div class="bd-sign-in__row" { @for name in names { (input(name, screen)) } }
                            }
                            @for field in fields.iter().filter(|f| !names.contains(f)) { (input(*field, screen)) }
                            @if let Some(hint) = texts.hint { p class="bd-sign-in__hint" { (hint) } }
                        }
                        (problem_slot(screen.problem.as_deref(), false))
                        (notice_slot(screen.notice, false))
                        button type="submit" class="bd-sign-in__primary" {
                            span class="bd-sign-in__label" { (texts.button) }
                            span class="bd-sign-in__spinner" aria-hidden="true" {}
                        }
                    }
                    @if !texts.links.is_empty() {
                        div class="bd-sign-in__links" {
                            @for (go, label) in texts.links {
                                button type="submit" name="go" value=(go) class="bd-sign-in__link" { (label) }
                            }
                        }
                    }
                    (providers(screen))
                }
            }
        }
    }
}

fn providers(screen: &Screen) -> Html {
    let offered: Vec<_> = Provider::ALL
        .into_iter()
        .filter(|p| screen.options.oauth.contains(p))
        .collect();
    let back = link("/my-account", &[("next", screen.next.as_deref())]);
    html! {
        @if matches!(screen.step, Step::SignIn | Step::CreateAccount) && !offered.is_empty() {
            div class="bd-sign-in__providers" {
                div class="bd-sign-in__divider" { "or" }
                @for provider in offered {
                    @let start = format!("/api/bd-auth/customer/oauth/{}", provider.name());
                    (provider_button(provider, &format!("{start}?returnTo={}", esc(&back))))
                }
            }
        }
    }
}

fn error_id(field: Field) -> String {
    format!("{ID}-{}-error", field.name())
}

/// A line under a box. `oob` replaces the one already on the page.
pub fn error_slot(field: Field, message: Option<&str>, oob: bool) -> Html {
    html! {
        p class="bd-sign-in__error" id=(error_id(field)) aria-live="polite"
            hx-swap-oob=[oob.then_some("true")] hidden[message.is_none()] {
            (message.unwrap_or_default())
        }
    }
}

pub fn problem_slot(message: Option<&str>, oob: bool) -> Html {
    html! {
        p class="bd-sign-in__problem" id={ (ID) "-problem" } role="alert"
            hx-swap-oob=[oob.then_some("true")] hidden[message.is_none()] {
            (message.unwrap_or_default())
        }
    }
}

pub fn notice_slot(message: Option<&str>, oob: bool) -> Html {
    html! {
        p class="bd-sign-in__notice" id={ (ID) "-notice" } role="status"
            hx-swap-oob=[oob.then_some("true")] hidden[message.is_none()] {
            (message.unwrap_or_default())
        }
    }
}

fn input(field: Field, screen: &Screen) -> Html {
    let error = screen.error(field);
    let name = field.name();
    let (kind, autocomplete) = match field {
        Field::FirstName => ("text", "given-name"),
        Field::LastName => ("text", "family-name"),
        Field::Email => ("email", "email"),
        Field::Password if screen.step == Step::SignIn => ("password", "current-password"),
        Field::Password | Field::NewPassword => ("password", "new-password"),
        Field::Code => ("text", "one-time-code"),
    };
    let is_code = field == Field::Code;
    let inputmode = match field {
        Field::Email => Some("email"),
        Field::Code => Some("numeric"),
        _ => None,
    };
    // A password never goes back into the page.
    let value = if kind == "password" {
        ""
    } else {
        screen.value(field)
    };
    let slot = error_id(field);
    // Six digits send the code, as the button would. (htmx can't read a
    // regular expression inside a trigger's filter.) Any other box is checked
    // on leaving it, and one marked wrong again as it's typed in.
    let sends = is_code && !screen.resets_password();
    let (post, trigger, target, params) = if sends {
        (
            POST,
            "input[this.value.length===6&&!isNaN(this.value)] changed".to_owned(),
            format!("#{ID}"),
            None,
        )
    } else {
        (
            "/my-account/sign-in/check",
            format!("change, input[!document.getElementById('{slot}').hidden] changed delay:300ms"),
            format!("#{slot}"),
            Some(format!("step,state,{name}")),
        )
    };
    html! {
        div class={ "bd-sign-in__field" @if error.is_some() { " bd-sign-in__field--error" } } {
            input class={ "bd-sign-in__input" @if is_code { " bd-sign-in__input--code" } }
                id={ (ID) "-" (name) } name=(name) type=(kind) autocomplete=(autocomplete)
                inputmode=[inputmode] maxlength=[is_code.then_some("6")]
                placeholder=(field.label()) aria-label=(field.label()) aria-describedby=(slot)
                value=(value) aria-invalid=[error.map(|_| "true")] autofocus[screen.focus == Some(field)]
                hx-post=(post) hx-params=[params] hx-trigger=(trigger) hx-target=(target)
                hx-swap="outerHTML" hx-indicator=(target);
            (error_slot(field, error, false))
        }
    }
}
