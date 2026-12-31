//! The business's own sign-in screen on `/my-account`: email and password, a
//! new account confirmed by an emailed code, a forgotten password reset by
//! one, and "Continue with …".
//!
//! Every step runs at BD (`account::forward`); a sign-in sets the httpOnly
//! session cookie. It works as plain form posts. With htmx, leaving a box
//! checks it, and an answer lands without clearing what was typed.

use std::collections::HashMap;
use std::sync::Mutex;
use std::time::{Duration, Instant};

use aes_gcm::aead::{Aead, KeyInit};
use aes_gcm::{Aes256Gcm, Nonce};
use axum::Form;
use axum::extract::State;
use axum::http::{HeaderName, HeaderValue, StatusCode};
use axum::response::{IntoResponse, Response};
use base64::Engine;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use maud::{Html, html};
use serde::{Deserialize, Serialize};
use serde_json::Value;
use sha2::{Digest, Sha256};

use super::account::{Answer, CustomerStep, UNAVAILABLE, forward, session_cookie, signed_out};
use crate::app::{App, Site};
use crate::bd::client::{BdClient, body};
use crate::bd::sign_in::{Field, Provider, Step, field_for, problem};
use crate::dates;
use crate::util::{filled, lock, random_bytes};
use crate::views::account as view;
use crate::web::{Visit, location, no_store, redirect, safe_path, text};

/// What the emailed code is for.
#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub enum Purpose {
    SignUp,
    /// Signing in, but the email has to be confirmed first.
    Verify,
    Reset,
}

/// What the code step needs, and what it takes to send a new code. It sits in
/// the page sealed (AES-GCM), so nothing is kept on this server.
#[derive(Clone, Serialize, Deserialize)]
pub struct Pending {
    pending_id: String,
    pub purpose: Purpose,
    pub email: String,
    password: Option<String>,
    first_name: Option<String>,
    last_name: Option<String>,
    /// Epoch ms.
    expires: f64,
}

/// What BD says the business offers on its sign-in screen.
#[derive(Clone)]
pub struct Options {
    pub name: Option<String>,
    pub password: bool,
    pub oauth: Vec<Provider>,
    pub primary_color: Option<String>,
    pub secondary_color: Option<String>,
    pub logo_url: Option<String>,
}

impl Default for Options {
    fn default() -> Self {
        Options {
            name: None,
            password: true,
            oauth: Vec::new(),
            primary_color: None,
            secondary_color: None,
            logo_url: None,
        }
    }
}

/// The last options, asked again after a minute.
#[derive(Default)]
pub struct OptionsCache(Mutex<Option<(Instant, Options)>>);

async fn options(app: &Site) -> Options {
    let last = lock(&app.sign_in_options.0).clone();
    if let Some((at, options)) = &last
        && at.elapsed() < Duration::from_secs(60)
    {
        return options.clone();
    }
    let Some(bd) = &app.bd else {
        return Options::default();
    };
    let Answer::Sent(body) = forward(bd, CustomerStep::Options, None).await else {
        return last.map(|(_, options)| options).unwrap_or_default();
    };
    let value = |key: &str| filled(body.get(key).and_then(Value::as_str));
    let offered = body.get("oauth").and_then(Value::as_array);
    let options = Options {
        name: value("name"),
        password: body.get("password") != Some(&Value::Bool(false)),
        // What BD offers, of what BD_OAUTH_PROVIDERS chose.
        oauth: offered
            .into_iter()
            .flatten()
            .filter_map(|p| Provider::from_name(p.as_str()?))
            .filter(|p| app.config.oauth_providers.contains(p))
            .collect(),
        primary_color: value("primaryColor"),
        secondary_color: value("secondaryColor"),
        logo_url: value("logoUrl").filter(|url| url.starts_with("https://")),
    };
    *lock(&app.sign_in_options.0) = Some((Instant::now(), options.clone()));
    options
}

type Values = HashMap<Field, String>;

#[derive(Clone, Default)]
pub struct Screen {
    pub step: Step,
    pub pending: Option<Pending>,
    pub sealed: Option<String>,
    values: Values,
    errors: HashMap<Field, String>,
    pub problem: Option<String>,
    pub notice: Option<&'static str>,
    pub focus: Option<Field>,
    pub options: Options,
    /// Where a finished sign-in goes instead of the account page.
    pub next: Option<String>,
}

impl Screen {
    /// The boxes this step shows.
    pub fn fields(&self) -> &'static [Field] {
        match self.step {
            Step::SignIn => &[Field::Email, Field::Password],
            Step::CreateAccount => &[
                Field::FirstName,
                Field::LastName,
                Field::Email,
                Field::Password,
            ],
            Step::Forgot => &[Field::Email],
            Step::Code if self.resets_password() => &[Field::Code, Field::NewPassword],
            Step::Code => &[Field::Code],
        }
    }

    pub fn resets_password(&self) -> bool {
        let pending = self.pending.as_ref();
        pending.is_some_and(|p| p.purpose == Purpose::Reset)
    }

    pub fn value(&self, field: Field) -> &str {
        self.values.get(&field).map_or("", String::as_str)
    }

    pub fn error(&self, field: Field) -> Option<&str> {
        self.errors.get(&field).map(String::as_str)
    }
}

/// The screen as `/my-account` opens it when no one's signed in.
pub async fn first_screen(app: &Site, visit: &Visit) -> Screen {
    // Back from a provider that didn't finish.
    let failed = visit.query("bd_oauth_error").map(|_| {
        let message = visit.query("bd_oauth_message");
        message.unwrap_or("Sign-in didn't finish. Try again.")
    });
    Screen {
        step: match visit.query("start") {
            Some("create") => Step::CreateAccount,
            _ => Step::SignIn,
        },
        problem: failed.map(str::to_owned),
        options: options(app).await,
        next: safe_path(visit.query("next")).map(str::to_owned),
        ..Screen::default()
    }
}

type Posted = Vec<(String, String)>;

fn posted<'f>(form: &'f Posted, name: &str) -> Option<&'f str> {
    let found = form.iter().find(|(key, _)| key == name);
    found.map(|(_, value)| value.as_str())
}

fn step_of(form: &Posted) -> Step {
    let step = posted(form, "step").and_then(Step::from_name);
    step.unwrap_or_default()
}

fn values(form: &Posted) -> Values {
    let typed = |field: Field| {
        let value = posted(form, field.name())?;
        Some(match field {
            // Pasted codes come with spaces and dashes.
            Field::Code => value.chars().filter(char::is_ascii_digit).take(6).collect(),
            _ => value.to_owned(),
        })
    };
    Field::ALL
        .into_iter()
        .filter_map(|field| Some((field, typed(field)?)))
        .collect()
}

/// `POST /my-account/sign-in/check`: one box, as the person leaves it.
pub async fn check(visit: Visit, Form(form): Form<Posted>) -> Response {
    let Some(field) = visit.header("hx-trigger-name").and_then(Field::from_name) else {
        return StatusCode::BAD_REQUEST.into_response();
    };
    let typed = values(&form).remove(&field).unwrap_or_default();
    let message = problem(field, &typed, step_of(&form));
    no_store(view::error_slot(field, message, false).into_response())
}

/// `POST /my-account/sign-in`: the button, a link ("Forgot password?", "Send
/// a new code"), or six digits in the code box.
pub async fn submit(State(app): State<App>, visit: Visit, Form(form): Form<Posted>) -> Response {
    let step = step_of(&form);
    let state = posted(&form, "state").filter(|_| step == Step::Code);
    let pending = state.and_then(|sealed| unseal(sealed, &app));
    let mut screen = Screen {
        step,
        sealed: pending.as_ref().and(state).map(str::to_owned),
        pending,
        values: values(&form),
        options: options(&app).await,
        next: safe_path(posted(&form, "next")).map(str::to_owned),
        ..Screen::default()
    };
    let turn = Turn {
        app: &app,
        visit: &visit,
    };
    let Some(bd) = &app.bd else {
        screen.problem = Some("Sign-in isn't set up yet.".to_owned());
        return turn.refuse(&screen);
    };
    if step == Step::Code && screen.pending.is_none() {
        return turn.show(&Screen {
            problem: Some("That code has expired. Start again.".to_owned()),
            focus: Some(Field::Email),
            options: screen.options,
            next: screen.next,
            ..Screen::default()
        });
    }
    let go = posted(&form, "go");
    if let Some(next) = go.and_then(Step::from_name).filter(|s| *s != Step::Code) {
        return turn.show(&turned_to(next, screen));
    }
    if let Some(pending) = screen.pending.clone().filter(|_| go == Some("resend")) {
        let answer = send_code(bd, &pending).await;
        return turn.after_code(answer, pending, screen, true);
    }

    // The button: every box is checked here before anything goes to BD.
    for field in screen.fields() {
        if let Some(message) = problem(*field, screen.value(*field), step) {
            screen.errors.insert(*field, message.to_owned());
        }
    }
    if !screen.errors.is_empty() {
        return turn.refuse(&screen);
    }
    if let Some(pending) = &screen.pending {
        let new_password = screen.value(Field::NewPassword);
        let sent = body(&[
            ("pendingId", Some(pending.pending_id.as_str())),
            ("code", Some(screen.value(Field::Code))),
            (
                "newPassword",
                screen.resets_password().then_some(new_password),
            ),
        ]);
        return match forward(bd, CustomerStep::Verify, Some(sent)).await {
            Answer::SignedIn { token, expires, .. } => turn.signed_in(&screen, &token, expires),
            Answer::Refused { code, message, .. } => turn.failed(screen, &code, message),
            Answer::Sent(_) => turn.failed(screen, "unavailable", UNAVAILABLE.to_owned()),
        };
    }
    let details = Pending {
        pending_id: String::new(),
        purpose: match step {
            Step::CreateAccount => Purpose::SignUp,
            Step::Forgot => Purpose::Reset,
            Step::SignIn | Step::Code => Purpose::Verify,
        },
        email: screen.value(Field::Email).trim().to_owned(),
        password: screen.values.get(&Field::Password).cloned(),
        first_name: filled(Some(screen.value(Field::FirstName))),
        last_name: filled(Some(screen.value(Field::LastName))),
        expires: 0.0,
    };
    let answer = send_code(bd, &details).await;
    turn.after_code(answer, details, screen, false)
}

/// Another step, with the email and name already typed.
fn turned_to(step: Step, screen: Screen) -> Screen {
    let mut values = screen.values;
    values.retain(|field, _| matches!(field, Field::Email | Field::FirstName | Field::LastName));
    if let Some(pending) = screen.pending {
        values.entry(Field::Email).or_insert(pending.email);
    }
    Screen {
        step,
        values,
        focus: Some(match step {
            Step::CreateAccount => Field::FirstName,
            _ => Field::Email,
        }),
        options: screen.options,
        next: screen.next,
        ..Screen::default()
    }
}

/// The call that signs in, signs up or resets: each one emails a code when it
/// needs one, so it's also how a new code is sent.
async fn send_code(bd: &BdClient, details: &Pending) -> Answer {
    let email = ("email", Some(details.email.as_str()));
    let password = ("password", details.password.as_deref());
    let (step, sent) = match details.purpose {
        Purpose::Verify => (CustomerStep::SignIn, body(&[email, password])),
        Purpose::Reset => (CustomerStep::ForgotPassword, body(&[email])),
        Purpose::SignUp => (
            CustomerStep::SignUp,
            body(&[
                email,
                password,
                ("firstName", details.first_name.as_deref()),
                ("lastName", details.last_name.as_deref()),
            ]),
        ),
    };
    forward(bd, step, Some(sent)).await
}

/// One POST's answers.
struct Turn<'a> {
    app: &'a Site,
    visit: &'a Visit,
}

impl Turn<'_> {
    /// The whole screen: a new step, or the page without htmx.
    fn show(&self, screen: &Screen) -> Response {
        if !self.visit.htmx() {
            return signed_out(self.app, screen);
        }
        let mut response = no_store(view::sign_in(screen).into_response());
        focus(&mut response, "hx-trigger-after-settle", screen.focus);
        response
    }

    /// What's wrong, under the boxes. htmx leaves what was typed in place.
    fn refuse(&self, screen: &Screen) -> Response {
        if !self.visit.htmx() {
            return self.show(screen);
        }
        let slots: Html = html! {
            @for field in screen.fields() { (view::error_slot(*field, screen.error(*field), true)) }
            (view::problem_slot(screen.problem.as_deref(), true))
            (view::notice_slot(None, true))
        };
        let mut response = no_store(slots.into_response());
        let headers = response.headers_mut();
        headers.insert("hx-reswap", HeaderValue::from_static("none"));
        let wrong = screen.fields().iter().find(|f| screen.error(**f).is_some());
        focus(&mut response, "hx-trigger", wrong.copied());
        response
    }

    /// BD said no: under the box it's about, or above the button.
    fn failed(&self, mut screen: Screen, code: &str, message: String) -> Response {
        match field_for(code, screen.fields()) {
            Some(field) => {
                screen.errors.insert(field, message);
            }
            None => screen.problem = Some(message),
        }
        self.refuse(&screen)
    }

    fn signed_in(&self, screen: &Screen, token: &str, expires: f64) -> Response {
        let to = screen.next.as_deref().unwrap_or("/my-account");
        let mut response = if self.visit.htmx() {
            no_store([("hx-redirect", location(to))].into_response())
        } else {
            redirect(to)
        };
        session_cookie(self.visit, token, expires).set_on(&mut response);
        response
    }

    /// Signed in, on to the code step, or refused.
    fn after_code(
        &self,
        answer: Answer,
        details: Pending,
        mut screen: Screen,
        again: bool,
    ) -> Response {
        let sent = match answer {
            Answer::SignedIn { token, expires, .. } => {
                return self.signed_in(&screen, &token, expires);
            }
            Answer::Refused { code, message, .. } => {
                // About the code being sent, so never under the code's box.
                let code = if again { "" } else { &code };
                return self.failed(screen, code, message);
            }
            Answer::Sent(sent) => sent,
        };
        let Some(id) = text(&sent, "/pendingId") else {
            return self.failed(screen, "unavailable", UNAVAILABLE.to_owned());
        };
        let expires = text(&sent, "/expiresAt").and_then(dates::parse);
        let pending = Pending {
            pending_id: id.to_owned(),
            expires: expires.unwrap_or_else(|| dates::now_ms() + 15.0 * 60_000.0),
            ..details
        };
        screen.values.remove(&Field::Code);
        self.show(&Screen {
            step: Step::Code,
            sealed: seal(&pending, self.app),
            pending: Some(pending),
            errors: HashMap::new(),
            problem: None,
            notice: again.then_some("A new code is on its way."),
            focus: Some(Field::Code),
            ..screen
        })
    }
}

/// Tells the page's script which box to focus: `autofocus` alone isn't
/// followed in content htmx swaps in.
fn focus(response: &mut Response, header: &'static str, field: Option<Field>) {
    let Some(field) = field else { return };
    let event = format!(r#"{{"bd-sign-in-focus":"{}"}}"#, field.name());
    if let Ok(value) = HeaderValue::from_str(&event) {
        let name = HeaderName::from_static(header);
        response.headers_mut().insert(name, value);
    }
}

// The code step's details, sealed

fn cipher(app: &Site) -> Option<Aes256Gcm> {
    let key = app.config.api_key.as_deref()?;
    let key = Sha256::digest(format!("bd-sign-in-state:{key}"));
    Aes256Gcm::new_from_slice(&key).ok()
}

fn seal(pending: &Pending, app: &Site) -> Option<String> {
    let data = serde_json::to_vec(pending).ok()?;
    let mut sealed = random_bytes(12);
    let nonce = Nonce::try_from(sealed.as_slice()).ok()?;
    sealed.extend(cipher(app)?.encrypt(&nonce, data.as_slice()).ok()?);
    Some(URL_SAFE_NO_PAD.encode(sealed))
}

fn unseal(text: &str, app: &Site) -> Option<Pending> {
    let sealed = URL_SAFE_NO_PAD.decode(text).ok()?;
    let (nonce, data) = sealed.split_at_checked(12)?;
    let nonce = Nonce::try_from(nonce).ok()?;
    let data = cipher(app)?.decrypt(&nonce, data).ok()?;
    let pending: Pending = serde_json::from_slice(&data).ok()?;
    (pending.expires > dates::now_ms()).then_some(pending)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::app::Config;

    fn site(key: &str) -> App {
        Site::new(Config {
            site_id: Some("s".to_owned()),
            api_key: Some(key.to_owned()),
            ..Config::default()
        })
    }

    #[test]
    fn sealed_details_open_only_here_and_in_time() {
        let mut pending = Pending {
            pending_id: "p1".to_owned(),
            purpose: Purpose::SignUp,
            email: "a@example.com".to_owned(),
            password: Some("correct horse".to_owned()),
            first_name: None,
            last_name: None,
            expires: dates::now_ms() + 60_000.0,
        };
        let app = site("one");
        let sealed = seal(&pending, &app).unwrap_or_default();
        assert!(!sealed.is_empty() && !sealed.contains("horse"));
        let opened = unseal(&sealed, &app).map(|p| (p.pending_id, p.email));
        assert_eq!(opened, Some(("p1".to_owned(), "a@example.com".to_owned())));
        assert!(unseal(&sealed, &site("two")).is_none());
        assert!(unseal(&format!("A{sealed}"), &app).is_none());
        assert!(unseal("", &app).is_none());
        pending.expires = dates::now_ms() - 1.0;
        assert!(unseal(&seal(&pending, &app).unwrap_or_default(), &app).is_none());
    }

    #[test]
    fn a_pasted_code_keeps_its_digits() {
        let form = vec![("code".to_owned(), "12 34-567".to_owned())];
        assert_eq!(
            values(&form).get(&Field::Code).map(String::as_str),
            Some("123456")
        );
    }
}
