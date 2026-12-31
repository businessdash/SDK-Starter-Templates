//! Beta sign-up: a beta, early access list or waitlist the business runs from
//! its dashboard (Support → Betas & waitlists).
//!
//! ```ignore
//! let answer = bd.access().program("my-beta", visit.session()).await;
//! let input = json!({ "role": "tester", "note": "Hello" });
//! bd.access().apply("my-beta", session, &input).await;
//! ```
//!
//! An answer's body has `program` and `standing`: null when nobody is signed
//! in, else its `status` is `none` until they apply, then `pending`,
//! `approved` or `declined`. Once they're approved, `standing.links` has the
//! TestFlight, Google Play, web and Discord links the program gives out, and
//! `googleGroup` when Google Play lets testers in through a group: they join
//! it first, then opt in. `/api/bd-auth/access/{program}` (`pages::access`) is
//! the same for pages and apps that ask as JSON.

use serde_json::{Map, Value};

use super::client::{BdClient, BdError};
use super::endpoints_generated::Customer;

pub const UNAVAILABLE: &str = "This isn't available just now. Try again in a minute.";
const BUSY: &str = "That's a lot of tries. Wait a few minutes, then try again.";

/// What an application may carry; anything else is left out.
const FIELDS: [&str; 5] = ["role", "note", "source", "device", "locale"];

/// What BD said.
#[derive(Clone, Debug, PartialEq)]
pub enum Answer {
    /// `{ program, standing }`.
    Answered(Value),
    /// BD's own refusal (no such program, closed, signed out), or no answer.
    Refused {
        status: u16,
        code: String,
        message: String,
    },
}

impl Answer {
    pub fn refused(status: u16, code: &str, message: &str) -> Self {
        Answer::Refused {
            status,
            code: code.to_owned(),
            message: message.to_owned(),
        }
    }
}

pub struct Access<'a> {
    bd: &'a BdClient,
}

impl BdClient {
    pub fn access(&self) -> Access<'_> {
        Access { bd: self }
    }
}

impl Access<'_> {
    /// The program, and where the customer stands. An expired session reads
    /// as signed out.
    pub async fn program(&self, key: &str, session: Option<&str>) -> Answer {
        match self.read(key, session).await {
            Answer::Refused { status: 401, .. } if session.is_some() => self.read(key, None).await,
            answer => answer,
        }
    }

    /// Apply for the signed-in customer. Asking twice is harmless: it answers
    /// with the first request.
    pub async fn apply(&self, key: &str, session: &str, input: &Value) -> Answer {
        let fields = FIELDS.iter().filter_map(|field| {
            let value = input.get(field)?.as_str().filter(|v| !v.is_empty())?;
            Some(((*field).to_owned(), Value::from(value)))
        });
        let body = Value::Object(fields.collect::<Map<_, _>>());
        let api = self.bd.api(signed_in(Some(session)));
        answer(api.auth().apply_for_access(key, body).await)
    }

    async fn read(&self, key: &str, session: Option<&str>) -> Answer {
        let api = self.bd.api(signed_in(session));
        answer(api.auth().access(key).await)
    }
}

/// `x-bd-session`, BD's header for a customer's session.
fn signed_in(session: Option<&str>) -> Customer {
    Customer {
        auth_session: session.map(str::to_owned),
        ..Customer::default()
    }
}

fn answer(sent: Result<Value, BdError>) -> Answer {
    match sent {
        Ok(body) if body.get("program").is_some_and(Value::is_object) => Answer::Answered(body),
        Ok(_) => Answer::refused(502, "unavailable", UNAVAILABLE),
        Err(error) => {
            if !matches!(error, BdError::Http { .. }) {
                eprintln!("access: {error}");
            }
            refusal(error.status(), error.code(), error.message())
        }
    }
}

/// BD's own refusal, passed on, or a plain one when it gave no reason.
fn refusal(status: Option<u16>, code: Option<&str>, message: Option<&str>) -> Answer {
    let busy = status == Some(429);
    let fallback = if busy { BUSY } else { UNAVAILABLE };
    let message = message.filter(|m| !m.trim().is_empty()).unwrap_or(fallback);
    let code = code.unwrap_or(if busy {
        "too_many_tries"
    } else {
        "unavailable"
    });
    let status = status.filter(|s| (400..600).contains(s)).unwrap_or(502);
    Answer::refused(status, code, message)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_refusal_keeps_bds_words_or_says_it_plainly() {
        let said = refusal(Some(404), Some("not_found"), Some("No program."));
        assert_eq!(said, Answer::refused(404, "not_found", "No program."));
        let busy = refusal(Some(429), None, Some(" "));
        assert_eq!(busy, Answer::refused(429, "too_many_tries", BUSY));
        let gone = refusal(None, None, None);
        assert_eq!(gone, Answer::refused(502, "unavailable", UNAVAILABLE));
        let odd = refusal(Some(302), None, None);
        assert_eq!(odd, Answer::refused(502, "unavailable", UNAVAILABLE));
    }
}
