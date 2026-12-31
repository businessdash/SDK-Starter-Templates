//! `POST /api/bd/revalidate`: BD says content changed, and this drops exactly
//! the cached reads it names, so an edit is live at once.

use axum::body::Bytes;
use axum::extract::State;
use axum::http::{HeaderMap, StatusCode};
use axum::response::Response;
use serde_json::json;

use crate::app::App;
use crate::bd::webhook::verify;
use crate::dates::now_ms;
use crate::web::reply;

/// `body` is the raw bytes, which is what BD signed.
pub async fn handle(State(app): State<App>, headers: HeaderMap, body: Bytes) -> Response {
    let signature = headers.get("x-bd-signature").and_then(|v| v.to_str().ok());
    let secret = app.config.revalidation_secret.as_deref();
    match verify(&body, signature, secret, (now_ms() / 1000.0) as i64) {
        Ok(published) => {
            let purged = app.cache.purge(&published.tags);
            reply(StatusCode::OK, json!({ "ok": true, "purged": purged }))
        }
        // A 400: on a 5xx BD would send again what can never pass.
        Err(refusal) => reply(
            StatusCode::BAD_REQUEST,
            json!({ "ok": false, "error": refusal.code() }),
        ),
    }
}
