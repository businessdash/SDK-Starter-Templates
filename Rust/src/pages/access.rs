//! Two more of the JS SDK's `createAuthHandler` routes, in Rust, so its
//! `createBetaSignup` and `<bd-logo>` work on this site's pages:
//!
//! ```text
//! GET  /api/bd-auth/access/{program}   a beta or waitlist, and where the customer stands
//! POST /api/bd-auth/access/{program}   { role?, note? } → applies for the signed-in customer
//! GET  /api/bd-auth/branding           the business's logos
//! ```
//!
//! The session comes from the httpOnly cookie. POSTs must be JSON, which a
//! cross-site form can't send without a CORS preflight.

use axum::body::Bytes;
use axum::extract::{Path, State};
use axum::http::header::CACHE_CONTROL;
use axum::http::{HeaderValue, StatusCode};
use axum::response::Response;
use serde_json::Value;

use super::account::problem;
use crate::app::App;
use crate::bd::access::{Answer, UNAVAILABLE};
use crate::web::{Visit, is_json, reply};

pub async fn show(State(app): State<App>, visit: Visit, Path(program): Path<String>) -> Response {
    let Some(bd) = &app.bd else {
        return unavailable();
    };
    answer(bd.access().program(&program, visit.session()).await)
}

pub async fn apply(
    State(app): State<App>,
    visit: Visit,
    Path(program): Path<String>,
    body: Bytes,
) -> Response {
    if !is_json(&visit) {
        return problem(
            StatusCode::UNSUPPORTED_MEDIA_TYPE,
            "unsupported_media_type",
            "Send JSON.",
        );
    }
    let input: Value = serde_json::from_slice(&body).unwrap_or_default();
    if !input.is_object() {
        let message = "Check the form and try again.";
        return problem(StatusCode::BAD_REQUEST, "invalid_json", message);
    }
    let Some(session) = visit.session() else {
        let message = "Sign in before applying.";
        return problem(StatusCode::UNAUTHORIZED, "session_required", message);
    };
    let Some(bd) = &app.bd else {
        return unavailable();
    };
    answer(bd.access().apply(&program, session, &input).await)
}

pub async fn branding(State(app): State<App>) -> Response {
    let branding = app.branding().await;
    if !branding.is_object() {
        return unavailable();
    }
    let mut response = reply(StatusCode::OK, branding);
    let kept = HeaderValue::from_static("private, max-age=60");
    response.headers_mut().insert(CACHE_CONTROL, kept);
    response
}

fn unavailable() -> Response {
    problem(StatusCode::SERVICE_UNAVAILABLE, "unavailable", UNAVAILABLE)
}

fn answer(answer: Answer) -> Response {
    match answer {
        Answer::Answered(body) => reply(StatusCode::OK, body),
        Answer::Refused {
            status,
            code,
            message,
        } => {
            let status = StatusCode::from_u16(status).unwrap_or(StatusCode::BAD_GATEWAY);
            problem(status, &code, &message)
        }
    }
}
