//! Talks to BD's Package API with this server's **secret** key.
//!
//! Two things are settled here because getting them wrong fails quietly:
//!
//! 1. A lapsed plan answers a read with HTTP **200** and `available: false` in
//!    the body. A status check alone would draw an empty page.
//! 2. BD checks the `Origin` header, and a server has none of its own.

use std::fmt;
use std::sync::{Arc, LazyLock};
use std::time::Duration;

use reqwest::Method;
use serde::Serialize;
use serde::de::DeserializeOwned;
use serde_json::Value;

use super::endpoints_generated::{BdApi, Customer};
use super::paywall::PaywallMemory;

/// Tells BD this is a Rust server, not an old JavaScript SDK.
pub const CLIENT_NAME: &str = "axum/1";

/// `axum/1 starter-rust/1.2.0`: the version comes from the businessdash.json
/// the installer wrote, so BD can say when this starter needs a security fix.
static CLIENT_HEADER: LazyLock<String> = LazyLock::new(|| {
    let origin = std::fs::read_to_string("businessdash.json").unwrap_or_default();
    client_header(&origin)
});

/// The header for a businessdash.json with this text. Pure, for the tests.
pub fn client_header(origin: &str) -> String {
    let version = serde_json::from_str::<serde_json::Value>(origin)
        .ok()
        .and_then(|value| Some(value.get("version")?.as_str()?.to_owned()))
        .filter(|v| {
            (1..=32).contains(&v.len())
                && v.bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b"._+-".contains(&b))
        });
    match version {
        Some(version) => format!("{CLIENT_NAME} starter-rust/{version}"),
        None => CLIENT_NAME.to_owned(),
    }
}

pub type Query<'a> = &'a [(&'a str, Option<String>)];
pub type Headers<'a> = &'a [(String, String)];

#[derive(Clone)]
pub struct BdClient {
    http: reqwest::Client,
    base_url: String,
    api_key: String,
    site_id: String,
    origin: String,
    paywall: Arc<PaywallMemory>,
}

/// Written by hand so the key can't end up in a log.
impl fmt::Debug for BdClient {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("BdClient")
            .field("base_url", &self.base_url)
            .field("site_id", &self.site_id)
            .finish_non_exhaustive()
    }
}

#[derive(Clone, Debug, PartialEq)]
pub enum BdError {
    /// BD refused, or something on the way did.
    Http {
        status: u16,
        path: String,
        /// BD's word for it, `link_expired`.
        code: Option<String>,
        message: Option<String>,
    },
    /// The site's plan has lapsed, or the site is suspended.
    AccessRejected {
        reason: String,
        message: String,
    },
    /// BD answered with something this code can't read.
    Decoding {
        path: String,
        problem: String,
    },
    /// BD couldn't be reached.
    Unreachable(String),
    NotConfigured,
}

impl BdError {
    /// True when the org's site is lapsed or suspended, rather than a blip.
    pub fn is_unavailable(&self) -> bool {
        matches!(self, BdError::AccessRejected { reason, .. }
            if reason == "payment_required" || reason == "service_suspended")
    }

    pub fn status(&self) -> Option<u16> {
        match self {
            BdError::Http { status, .. } => Some(*status),
            _ => None,
        }
    }

    pub fn code(&self) -> Option<&str> {
        match self {
            BdError::Http { code, .. } => code.as_deref(),
            _ => None,
        }
    }

    /// BD's own words, when it sent some.
    pub fn message(&self) -> Option<&str> {
        match self {
            BdError::Http { message, .. } => message.as_deref(),
            BdError::AccessRejected { message, .. } => Some(message.as_str()),
            _ => None,
        }
        .filter(|m| !m.is_empty())
    }
}

impl fmt::Display for BdError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            BdError::Http {
                status,
                path,
                message,
                ..
            } => {
                let message = message.as_deref().unwrap_or("no message");
                write!(f, "BD answered {status} for {path}: {message}")
            }
            BdError::AccessRejected { reason, message } => {
                write!(f, "BD refused the site ({reason}): {message}")
            }
            BdError::Decoding { path, problem } => {
                write!(f, "BD's answer for {path} can't be read: {problem}")
            }
            BdError::Unreachable(problem) => write!(f, "BD can't be reached: {problem}"),
            BdError::NotConfigured => f.write_str("BD_SITE_ID and BD_API_KEY aren't set"),
        }
    }
}

impl std::error::Error for BdError {}

/// One path segment or query value: everything but letters, digits and
/// `-._~` is encoded, `/` included, so an id can't reach another path.
pub fn esc(value: &str) -> String {
    let mut out = String::with_capacity(value.len());
    for byte in value.bytes() {
        if byte.is_ascii_alphanumeric() || matches!(byte, b'-' | b'.' | b'_' | b'~') {
            out.push(char::from(byte));
        } else {
            out.push_str(&format!("%{byte:02X}"));
        }
    }
    // A segment of dots alone climbs the path, and URLs read `%2E` as a dot
    // too. Escaped twice it's only an id nothing has.
    if out == "." || out == ".." {
        return out.replace('.', "%252E");
    }
    out
}

/// A body with only the parts that have a value: BD refuses some fields sent
/// as null.
pub fn body(parts: &[(&str, Option<&str>)]) -> Value {
    parts
        .iter()
        .filter_map(|(key, value)| Some(((*key).to_owned(), Value::from((*value)?))))
        .collect()
}

fn unreachable(error: reqwest::Error) -> BdError {
    // Without the URL: it can carry a visitor's token.
    BdError::Unreachable(error.without_url().to_string())
}

impl BdClient {
    pub fn new(host: &str, site_id: &str, api_key: &str, origin: &str) -> Self {
        // A redirect to another host would drop the key and look like a wrong
        // one, so a redirect is an error instead.
        let http = reqwest::Client::builder()
            .timeout(Duration::from_secs(20))
            .connect_timeout(Duration::from_secs(5))
            .redirect(reqwest::redirect::Policy::none())
            .build()
            .unwrap_or_default();
        BdClient {
            http,
            base_url: format!("{}/api/package/v1", host.trim_end_matches('/')),
            api_key: api_key.to_owned(),
            site_id: site_id.to_owned(),
            origin: origin.trim_end_matches('/').to_owned(),
            paywall: Arc::default(),
        }
    }

    pub(super) fn paywall_memory(&self) -> &PaywallMemory {
        &self.paywall
    }

    /// This site's own address, as BD knows it.
    pub fn origin(&self) -> &str {
        &self.origin
    }

    /// The site's id as a path segment.
    pub fn site_segment(&self) -> String {
        esc(&self.site_id)
    }

    /// A path under this site: `sites/<id>/<suffix>`.
    pub fn site_path(&self, suffix: &str) -> String {
        format!("sites/{}/{suffix}", self.site_segment())
    }

    /// Every call the JS SDK makes, as plain JSON. Say who it's for:
    ///
    /// ```ignore
    /// let me = Customer { session: Some(token), ..Customer::default() };
    /// let work = bd.api(me).customer_portal().get_work().await?;
    /// ```
    pub fn api(&self, customer: Customer) -> BdApi<'_> {
        BdApi {
            client: self,
            customer,
        }
    }

    pub async fn get<T: DeserializeOwned>(
        &self,
        path: &str,
        query: Query<'_>,
        headers: Headers<'_>,
    ) -> Result<T, BdError> {
        let body = self.send(Method::GET, path, query, None, headers).await?;
        read(path, body)
    }

    pub async fn post<T: DeserializeOwned>(
        &self,
        path: &str,
        body: &impl Serialize,
        headers: Headers<'_>,
    ) -> Result<T, BdError> {
        let body = written(path, body)?;
        let answer = self
            .send(Method::POST, path, &[], Some(body), headers)
            .await?;
        read(path, answer)
    }

    pub async fn patch<T: DeserializeOwned>(
        &self,
        path: &str,
        body: &impl Serialize,
        headers: Headers<'_>,
    ) -> Result<T, BdError> {
        let body = written(path, body)?;
        let answer = self
            .send(Method::PATCH, path, &[], Some(body), headers)
            .await?;
        read(path, answer)
    }

    /// Any call, as JSON, with the gate and the status checked.
    pub async fn send(
        &self,
        method: Method,
        path: &str,
        query: &[(&str, Option<String>)],
        body: Option<Value>,
        headers: &[(String, String)],
    ) -> Result<Value, BdError> {
        let (status, body) = self.raw(method, path, query, body, headers).await?;
        let text = |key: &str| body.as_ref().and_then(|b| b.get(key)?.as_str());
        // The gate comes before the status, on purpose: it answers 200.
        if body.as_ref().and_then(|b| b.get("available")) == Some(&Value::Bool(false)) {
            return Err(BdError::AccessRejected {
                reason: text("reason").unwrap_or("unknown").to_owned(),
                message: text("message").unwrap_or_default().to_owned(),
            });
        }
        if !(200..300).contains(&status) {
            return Err(BdError::Http {
                status,
                path: path.to_owned(),
                code: text("error").map(str::to_owned),
                message: text("message").map(str::to_owned),
            });
        }
        body.ok_or_else(|| BdError::Decoding {
            path: path.to_owned(),
            problem: "not JSON".to_owned(),
        })
    }

    /// One call with BD's answer as sent, for the sign-in routes, where its
    /// refusal (a wrong password, an expired code) goes on to the screen. An
    /// error only when BD can't be reached.
    pub async fn once(
        &self,
        method: Method,
        path: &str,
        body: Option<Value>,
        headers: Headers<'_>,
    ) -> Result<(u16, Value), BdError> {
        let (status, body) = self.raw(method, path, &[], body, headers).await?;
        Ok((status, body.unwrap_or_default()))
    }

    async fn raw(
        &self,
        method: Method,
        path: &str,
        query: Query<'_>,
        body: Option<Value>,
        headers: Headers<'_>,
    ) -> Result<(u16, Option<Value>), BdError> {
        let query: Vec<String> = query
            .iter()
            .filter_map(|(key, value)| Some(format!("{}={}", esc(key), esc(value.as_ref()?))))
            .collect();
        let mut url = format!("{}/{path}", self.base_url);
        if !query.is_empty() {
            url.push('?');
            url.push_str(&query.join("&"));
        }
        let mut request = self
            .http
            .request(method, url)
            .bearer_auth(&self.api_key)
            .header("Accept", "application/json")
            .header("Origin", &self.origin)
            .header("X-BD-Client", CLIENT_HEADER.as_str());
        if path == super::chatbot::ANSWER {
            // The assistant thinks for longer than a read takes.
            request = request.timeout(Duration::from_secs(90));
        }
        for (name, value) in headers {
            request = request.header(name, value);
        }
        if let Some(body) = &body {
            request = request.json(body);
        }
        let response = request.send().await.map_err(unreachable)?;
        let status = response.status().as_u16();
        let bytes = response.bytes().await.map_err(unreachable)?;
        if bytes.is_empty() {
            // A 204 is an answer: nothing to say.
            return Ok((status, Some(Value::Null)));
        }
        Ok((status, serde_json::from_slice(&bytes).ok()))
    }

    /// One of the site's own files (`sitemap.xml`, `robots.txt`), as text.
    pub async fn site_file(&self, name: &str) -> Result<String, BdError> {
        let url = format!("{}/{}", self.base_url, self.site_path(name));
        let request = self
            .http
            .get(url)
            .bearer_auth(&self.api_key)
            .header("Origin", &self.origin)
            .header("X-BD-Client", CLIENT_HEADER.as_str());
        file_text(name, request).await
    }

    /// Something BD shows anyone, by its path. No key goes along.
    pub async fn public_text(&self, path: &str) -> Result<String, BdError> {
        let host = self.base_url.trim_end_matches("/api/package/v1");
        file_text(path, self.http.get(format!("{host}{path}"))).await
    }

    /// Put a file where BD said to (a presigned address): no key goes along.
    pub async fn put_file(&self, url: &str, mime: &str, data: Vec<u8>) -> Result<(), BdError> {
        let response = self
            .http
            .put(url)
            .header("Content-Type", mime)
            .body(data)
            .send()
            .await
            .map_err(unreachable)?;
        let status = response.status();
        if status.is_success() {
            return Ok(());
        }
        Err(BdError::Http {
            status: status.as_u16(),
            path: "the file store".to_owned(),
            code: None,
            message: None,
        })
    }
}

async fn file_text(name: &str, request: reqwest::RequestBuilder) -> Result<String, BdError> {
    let response = request.send().await.map_err(unreachable)?;
    let status = response.status();
    if !status.is_success() {
        return Err(BdError::Http {
            status: status.as_u16(),
            path: name.to_owned(),
            code: None,
            message: None,
        });
    }
    response.text().await.map_err(unreachable)
}

fn read<T: DeserializeOwned>(path: &str, body: Value) -> Result<T, BdError> {
    serde_json::from_value(body).map_err(|e| BdError::Decoding {
        path: path.to_owned(),
        problem: e.to_string(),
    })
}

fn written(path: &str, body: &impl Serialize) -> Result<Value, BdError> {
    serde_json::to_value(body).map_err(|e| BdError::Decoding {
        path: path.to_owned(),
        problem: e.to_string(),
    })
}
