//! `/my-account`, signing in and out, and deleting the account.
//!
//! Signed in, it shows the customer's plan (to cancel or keep), their current
//! and past jobs, and a review form on each.
//!
//! Signed out, the page shows the business's own sign-in screen
//! (`super::sign_in`). The JSON routes under `/api/bd-auth/customer/` are for
//! pages that bring their own:
//!
//! ```text
//! GET  options                       the business's name, colors, providers
//! POST sign-in | verify | id-token   sets the httpOnly bd_session cookie
//! POST sign-up | forgot-password     emails a code: { pendingId, expiresAt }
//! GET  oauth/google?returnTo=/path   on to the provider (PKCE)
//! GET  oauth/callback                back from it, signed in
//! ```
//!
//! Each step runs at BD, on the same accounts as its hosted sign-in. The key
//! stays here, and the session token never reaches a page's scripts.

use axum::Form;
use axum::body::Bytes;
use axum::extract::{Path, State};
use axum::http::{Method, StatusCode};
use axum::response::{IntoResponse, Response};
use base64::Engine;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use serde::Deserialize;
use serde_json::{Value, json};
use sha2::{Digest, Sha256};

use super::sign_in;
use crate::app::{App, Site};
use crate::bd::client::{BdClient, BdError};
use crate::bd::portal::Portal;
use crate::bd::reviews;
use crate::bd::sign_in::Provider;
use crate::dates;
use crate::util::random_bytes;
use crate::views::account::{self as view, Deletion, Draft, PlanChange};
use crate::views::layout::Page;
use crate::web::{
    Cookie, SESSION_COOKIE, Visit, is_json, link, no_store, redirect, reply, safe_path, text,
};

const PKCE_COOKIE: &str = "bd_oauth_pkce";
const OAUTH_PATH: &str = "/api/bd-auth/customer/oauth";
pub const UNAVAILABLE: &str = "Sign-in isn't available just now. Try again in a minute.";
const UNFINISHED: &str = "Sign-in didn't finish. Try again.";

pub async fn page(State(app): State<App>, visit: Visit) -> Response {
    let Some((bd, session, me)) = customer_of(&app, &visit).await else {
        let screen = sign_in::first_screen(&app, &visit).await;
        return signed_out(&app, &screen);
    };
    // Signed in, with somewhere to go back to (a quiz invitation's link).
    if let Some(next) = safe_path(visit.query("next")) {
        return redirect(next);
    }
    let notice = match visit.query("review") {
        Some("sent") => Some(view::REVIEW_SENT),
        _ => None,
    };
    let change = visit.query("plan").and_then(PlanChange::from_query);
    let portal = bd.portal(session, text(&me, "/organizationId"));
    dashboard(&app, &portal, &me, change, notice, None).await
}

/// The signed-in page. A plan or jobs that can't be read leave the rest of it
/// standing.
async fn dashboard(
    app: &Site,
    portal: &Portal<'_>,
    me: &Value,
    change: Option<PlanChange>,
    notice: Option<&str>,
    draft: Option<&Draft>,
) -> Response {
    let (work, plan) = tokio::join!(portal.work(), portal.subscription());
    let heard = |what: &str, answer: Result<Value, BdError>| {
        answer
            .inspect_err(|error| eprintln!("{what}: {error}"))
            .ok()
    };
    let (work, plan) = (heard("jobs", work), heard("plan", plan));
    let content = view::account(&view::Account {
        user: me.get("user").unwrap_or(&Value::Null),
        plans: plan.as_ref(),
        change,
        work: work.as_ref(),
        notice,
        draft,
    });
    no_store(Page::new("My account").show(app, content).into_response())
}

/// Cancel at the end of the paid period, or take the cancellation back. The
/// address says what happened, because BD's stored state changes only once
/// the payment provider confirms.
pub async fn plan(State(app): State<App>, visit: Visit, Form(sent): Form<PlanForm>) -> Response {
    let Some((bd, session, me)) = customer_of(&app, &visit).await else {
        return redirect("/my-account");
    };
    let portal = bd.portal(session, text(&me, "/organizationId"));
    let (answer, done) = match sent.intent.as_str() {
        "cancel" => (portal.cancel_subscription().await, "cancelled"),
        "resume" => (portal.resume_subscription().await, "resumed"),
        _ => return redirect("/my-account?plan=error"),
    };
    match answer {
        Ok(_) => redirect(&link("/my-account", &[("plan", Some(done))])),
        Err(error) => {
            eprintln!("plan: {error}");
            redirect("/my-account?plan=error")
        }
    }
}

#[derive(Default, Deserialize)]
#[serde(default)]
pub struct PlanForm {
    intent: String,
}

/// A review of one of the customer's jobs. It shows once the business approves
/// it. One that can't go comes back with what they wrote.
pub async fn review(State(app): State<App>, visit: Visit, Form(sent): Form<Draft>) -> Response {
    let Some((bd, session, me)) = customer_of(&app, &visit).await else {
        return redirect("/my-account");
    };
    let portal = bd.portal(session, text(&me, "/organizationId"));
    let input = json!({
        "rating": sent.rating.parse::<u8>().ok(),
        "title": sent.title,
        "body": sent.body,
        "jobId": sent.job_id,
    });
    let (status, problem) = match reviews::check(&input) {
        Err(problem) => (StatusCode::UNPROCESSABLE_ENTITY, problem),
        Ok(review) => match portal.submit_review(&review).await {
            Ok(_) => return redirect("/my-account?review=sent"),
            Err(error) => {
                eprintln!("review: {error}");
                let problem =
                    "We couldn't submit your review. You may need to be signed in to your account.";
                (StatusCode::BAD_GATEWAY, problem)
            }
        },
    };
    let draft = Draft {
        problem: Some(problem),
        ..sent
    };
    let mut page = dashboard(&app, &portal, &me, None, None, Some(&draft)).await;
    *page.status_mut() = status;
    page
}

pub fn signed_out(app: &Site, screen: &sign_in::Screen) -> Response {
    let page = Page::new("My account").show(app, view::signed_out(screen));
    no_store(page.into_response())
}

/// The client, the session and who it is, while BD still knows it.
async fn customer_of<'a>(
    app: &'a Site,
    visit: &'a Visit,
) -> Option<(&'a BdClient, &'a str, Value)> {
    let (bd, session) = (app.bd.as_ref()?, visit.session()?);
    let me = bd.customer(session).await?;
    Some((bd, session, me))
}

pub async fn sign_out(State(app): State<App>, visit: Visit) -> Response {
    if let (Some(bd), Some(session)) = (&app.bd, visit.session()) {
        // The cookie goes either way.
        let headers = [("x-bd-session".to_owned(), session.to_owned())];
        let ended = bd.once(Method::POST, "auth/sign-out", Some(json!({})), &headers);
        if let Err(error) = ended.await {
            eprintln!("sign out: {error}");
        }
    }
    let mut response = if visit.method == Method::POST {
        reply(StatusCode::OK, json!({ "ok": true }))
    } else {
        redirect("/")
    };
    visit
        .clear_cookie(SESSION_COOKIE, "/")
        .set_on(&mut response);
    response
}

/// `/api/bd-auth/delete-account`: a GET asks them to confirm, a POST deletes
/// their account with this business (orders and invoices stay with it). App
/// stores ask this of every app that makes accounts.
pub async fn delete_account(State(app): State<App>, visit: Visit) -> Response {
    let Some((bd, session, _)) = customer_of(&app, &visit).await else {
        return deletion(&app, StatusCode::OK, Deletion::SignedOut);
    };
    if visit.method != Method::POST {
        return deletion(&app, StatusCode::OK, Deletion::Confirm);
    }
    let headers = [("x-bd-session".to_owned(), session.to_owned())];
    let path = "auth/customer/delete-account";
    let answer = bd.once(Method::POST, path, Some(json!({})), &headers).await;
    let (status, state) = match answer {
        Ok((200..300, _)) => (StatusCode::OK, Deletion::Deleted),
        Ok((401, _)) => (StatusCode::UNAUTHORIZED, Deletion::SignedOut),
        _ => (StatusCode::SERVICE_UNAVAILABLE, Deletion::Failed),
    };
    let mut response = deletion(&app, status, state);
    if state != Deletion::Failed {
        visit
            .clear_cookie(SESSION_COOKIE, "/")
            .set_on(&mut response);
    }
    response
}

fn deletion(app: &Site, status: StatusCode, state: Deletion) -> Response {
    let page = Page::new("Delete your account").show(app, view::delete_account(state));
    no_store((status, page).into_response())
}

// The JSON routes

pub fn problem(status: StatusCode, code: &str, message: &str) -> Response {
    reply(status, json!({ "error": code, "message": message }))
}

pub async fn customer(
    State(app): State<App>,
    visit: Visit,
    Path(step): Path<String>,
    body: Bytes,
) -> Response {
    let Some(bd) = &app.bd else {
        let message = "Sign-in isn't set up yet.";
        return problem(StatusCode::SERVICE_UNAVAILABLE, "unavailable", message);
    };
    let is_get = visit.method == Method::GET;
    let not_found = || problem(StatusCode::NOT_FOUND, "not_found", "Not found.");
    let wrong_method = |method: &str| {
        let message = format!("Use {method} for customer/{step}.");
        problem(
            StatusCode::METHOD_NOT_ALLOWED,
            "method_not_allowed",
            &message,
        )
    };
    if let Some(provider) = step.strip_prefix("oauth/") {
        return match Provider::from_name(provider) {
            _ if !is_get => wrong_method("GET"),
            _ if provider == "callback" => oauth_callback(bd, &visit).await,
            // Only the providers BD_OAUTH_PROVIDERS names.
            Some(p) if app.config.oauth_providers.contains(&p) => oauth_start(bd, &visit, p).await,
            _ => not_found(),
        };
    }
    let Some(step) = CustomerStep::from_path(&step) else {
        return not_found();
    };
    if step == CustomerStep::Options {
        if !is_get {
            return wrong_method("GET");
        }
        return match forward(bd, step, None).await {
            Answer::Refused {
                status,
                code,
                message,
            } => problem(status, &code, &message),
            Answer::Sent(body) | Answer::SignedIn { body, .. } => {
                let offered = chosen_options(body, &app.config.oauth_providers);
                reply(StatusCode::OK, offered)
            }
        };
    }
    if is_get {
        return wrong_method("POST");
    }
    if !is_json(&visit) {
        return problem(
            StatusCode::UNSUPPORTED_MEDIA_TYPE,
            "unsupported_media_type",
            "Send JSON (Content-Type: application/json).",
        );
    }
    let sent: Value = serde_json::from_slice(&body).unwrap_or_default();
    if !sent.is_object() {
        let message = "Check the form and try again.";
        return problem(StatusCode::BAD_REQUEST, "invalid_json", message);
    }
    if step == CustomerStep::IdToken {
        let provider = text(&sent, "/provider").and_then(Provider::from_name);
        if !provider.is_some_and(|p| app.config.oauth_providers.contains(&p)) {
            return problem(
                StatusCode::BAD_REQUEST,
                "provider_off",
                "That sign-in isn't offered here. Use your email instead.",
            );
        }
    }
    match forward(bd, step, Some(sent)).await {
        Answer::Sent(body) => reply(StatusCode::OK, body),
        Answer::Refused {
            status,
            code,
            message,
        } => problem(status, &code, &message),
        Answer::SignedIn {
            token,
            expires,
            body,
        } => {
            // The token goes in the cookie, never to the page.
            let part = |key: &str| body.get(key).cloned().unwrap_or_default();
            let mut response = reply(
                StatusCode::OK,
                json!({
                    "user": part("user"),
                    "organizationId": part("organizationId"),
                    "role": part("role"),
                    "expiresAt": part("expiresAt"),
                }),
            );
            session_cookie(&visit, &token, expires).set_on(&mut response);
            response
        }
    }
}

/// BD's options with only the providers this site chose.
pub fn chosen_options(mut options: Value, chosen: &[Provider]) -> Value {
    let named = |name: &str| chosen.iter().any(|p| p.name() == name);
    if let Some(fields) = options.as_object_mut() {
        let offered = fields.get("oauth").and_then(Value::as_array);
        let offered: Vec<Value> = offered
            .into_iter()
            .flatten()
            .filter(|p| p.as_str().is_some_and(named))
            .cloned()
            .collect();
        fields.insert("oauth".to_owned(), offered.into());
        for name in ["apple", "google"] {
            let on = fields.get(name) == Some(&Value::Bool(true)) && named(name);
            fields.insert(name.to_owned(), on.into());
        }
    }
    options
}

/// BD's `auth/customer/*` steps.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum CustomerStep {
    Options,
    SignIn,
    SignUp,
    ForgotPassword,
    Verify,
    IdToken,
}

impl CustomerStep {
    const ALL: [CustomerStep; 6] = [
        CustomerStep::Options,
        CustomerStep::SignIn,
        CustomerStep::SignUp,
        CustomerStep::ForgotPassword,
        CustomerStep::Verify,
        CustomerStep::IdToken,
    ];

    fn path(self) -> &'static str {
        match self {
            CustomerStep::Options => "options",
            CustomerStep::SignIn => "sign-in",
            CustomerStep::SignUp => "sign-up",
            CustomerStep::ForgotPassword => "forgot-password",
            CustomerStep::Verify => "verify",
            CustomerStep::IdToken => "id-token",
        }
    }

    fn from_path(path: &str) -> Option<Self> {
        Self::ALL.into_iter().find(|step| step.path() == path)
    }

    fn signs_in(self) -> bool {
        matches!(
            self,
            CustomerStep::SignIn | CustomerStep::Verify | CustomerStep::IdToken
        )
    }
}

/// What BD said to one step.
pub enum Answer {
    /// The options, or a code on its way (`pendingId`). A sign-in answers so
    /// too, when the email has to be confirmed first.
    Sent(Value),
    /// The token for the cookie, and when it ends (epoch ms).
    SignedIn {
        token: String,
        expires: f64,
        body: Value,
    },
    /// BD's own refusal (a wrong password, an expired code), or no answer.
    Refused {
        status: StatusCode,
        code: String,
        message: String,
    },
}

/// One step at BD. The routes above and the drawn screen both use it.
pub async fn forward(bd: &BdClient, step: CustomerStep, body: Option<Value>) -> Answer {
    let method = if step == CustomerStep::Options {
        Method::GET
    } else {
        Method::POST
    };
    let path = format!("auth/customer/{}", step.path());
    let (status, body) = match bd.once(method, &path, body, &[]).await {
        Ok(answer) => answer,
        Err(error) => {
            eprintln!("{path}: {error}");
            return refused(502, &Value::Null);
        }
    };
    if !(200..300).contains(&status) || body.get("available") == Some(&Value::Bool(false)) {
        return refused(status, &body);
    }
    if !step.signs_in() {
        return Answer::Sent(body);
    }
    match session_in(&body) {
        Some((token, expires)) => Answer::SignedIn {
            token,
            expires,
            body,
        },
        None if text(&body, "/pendingId").is_some() => Answer::Sent(body),
        None => refused(502, &Value::Null),
    }
}

fn refused(status: u16, body: &Value) -> Answer {
    let (code, message) = if status == 429 {
        let wait = "That's a lot of tries. Wait a few minutes, then try again.";
        ("too_many_tries", wait)
    } else {
        ("unavailable", UNAVAILABLE)
    };
    Answer::Refused {
        status: StatusCode::from_u16(status)
            .ok()
            .filter(|s| s.is_client_error() || s.is_server_error())
            .unwrap_or(StatusCode::BAD_GATEWAY),
        code: text(body, "/error").unwrap_or(code).to_owned(),
        message: text(body, "/message").unwrap_or(message).to_owned(),
    }
}

fn session_in(body: &Value) -> Option<(String, f64)> {
    let token = text(body, "/sessionToken")?.to_owned();
    let expires = dates::parse(text(body, "/expiresAt")?)?;
    Some((token, expires))
}

pub fn session_cookie(visit: &Visit, token: &str, expires: f64) -> Cookie {
    let left = ((expires - dates::now_ms()) / 1000.0).max(60.0) as i64;
    visit.cookie_for(SESSION_COOKIE, token, "/", left)
}

// "Continue with …"

/// Back to the page they came from, saying why they aren't signed in.
fn back(to: &str, code: &str, message: &str) -> Response {
    let why = [
        ("bd_oauth_error", Some(code)),
        ("bd_oauth_message", Some(message)),
    ];
    redirect(&link(to, &why))
}

async fn oauth_start(bd: &BdClient, visit: &Visit, provider: Provider) -> Response {
    let return_to = safe_path(visit.query("returnTo")).unwrap_or("/my-account");
    // PKCE: the verifier stays in a cookie here and its hash goes to BD. Only
    // the two together get the session.
    let verifier = URL_SAFE_NO_PAD.encode(random_bytes(32));
    let challenge = URL_SAFE_NO_PAD.encode(Sha256::digest(&verifier));
    let body = json!({
        "provider": provider.name(),
        "redirectUri": format!("{}{OAUTH_PATH}/callback", bd.origin()),
        "returnTo": return_to,
        "codeChallenge": challenge,
    });
    let path = "auth/customer/oauth/start";
    let answer = bd.once(Method::POST, path, Some(body), &[]).await;
    let (status, answer) = answer.unwrap_or_default();
    let url = text(&answer, "/url").filter(|_| (200..300).contains(&status));
    let Some(url) = url else {
        let message = "That sign-in isn't available just now. Try again, or use your email.";
        let message = text(&answer, "/message").unwrap_or(message);
        return back(return_to, "failed", message);
    };
    let mut response = redirect(url);
    visit
        .cookie_for(PKCE_COOKIE, &verifier, OAUTH_PATH, 600)
        .set_on(&mut response);
    response
}

async fn oauth_callback(bd: &BdClient, visit: &Visit) -> Response {
    let return_to = safe_path(visit.query("bd_return_to")).unwrap_or("/my-account");
    let verifier = visit.cookie(PKCE_COOKIE);
    let mut response = match (
        visit.query("bd_oauth_error"),
        visit.query("bd_oauth_code"),
        verifier,
    ) {
        (Some(error), _, _) => {
            let code = if error == "cancelled" {
                "cancelled"
            } else {
                "failed"
            };
            let message = visit.query("bd_oauth_message").unwrap_or(UNFINISHED);
            back(return_to, code, message)
        }
        (None, Some(code), Some(verifier)) => {
            let body = json!({ "code": code, "codeVerifier": verifier });
            let path = "auth/customer/oauth/exchange";
            let answer = bd.once(Method::POST, path, Some(body), &[]).await;
            let (status, answer) = answer.unwrap_or_default();
            let session = session_in(&answer).filter(|_| (200..300).contains(&status));
            match session {
                Some((token, expires)) => {
                    let mut response = redirect(return_to);
                    session_cookie(visit, &token, expires).set_on(&mut response);
                    response
                }
                None => {
                    let message = text(&answer, "/message").unwrap_or(UNFINISHED);
                    back(return_to, "failed", message)
                }
            }
        }
        _ => back(
            return_to,
            "failed",
            "That sign-in took too long, or started in another browser. Try again.",
        ),
    };
    visit
        .clear_cookie(PKCE_COOKIE, OAUTH_PATH)
        .set_on(&mut response);
    response
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn only_the_providers_this_site_chose() {
        let offered = json!({
            "name": "Gerus", "apple": true, "google": true,
            "oauth": ["apple", "google", "github", "discord", 1],
        });
        let chosen = chosen_options(offered.clone(), &[Provider::Google, Provider::Discord]);
        assert_eq!(
            chosen,
            json!({ "name": "Gerus", "apple": false, "google": true, "oauth": ["google", "discord"] })
        );
        let none = chosen_options(offered, &[]);
        assert_eq!(none.get("oauth"), Some(&json!([])));
    }
}
