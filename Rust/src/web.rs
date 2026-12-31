//! What every route needs: the visitor's cookies and query, checks on who
//! sent a POST, and the answers.

use std::convert::Infallible;

use axum::extract::{FromRequestParts, Query, Request, State};
use axum::http::header::{CACHE_CONTROL, CONTENT_TYPE, COOKIE, HOST, LOCATION, ORIGIN, SET_COOKIE};
use axum::http::request::Parts;
use axum::http::{HeaderMap, HeaderValue, Method, StatusCode, Uri};
use axum::middleware::Next;
use axum::response::{IntoResponse, Response};
use serde_json::{Value, json};

use crate::app::App;
use crate::bd::branding;
use crate::bd::client::esc;
use crate::util::random_hex;

pub const SESSION_COOKIE: &str = "bd_session";
pub const CART_COOKIE: &str = "bd_cart_visitor";

/// Who's asking, and for what.
pub struct Visit {
    pub method: Method,
    headers: HeaderMap,
    query: Vec<(String, String)>,
    secure: bool,
}

impl<S: Send + Sync> FromRequestParts<S> for Visit {
    type Rejection = Infallible;

    async fn from_request_parts(parts: &mut Parts, _: &S) -> Result<Self, Infallible> {
        Ok(Visit::new(&parts.method, &parts.uri, &parts.headers))
    }
}

impl Visit {
    pub fn new(method: &Method, uri: &Uri, headers: &HeaderMap) -> Self {
        // Behind a proxy the request itself is plain http; the proxy says so.
        let forwarded = headers
            .get("x-forwarded-proto")
            .and_then(|v| v.to_str().ok());
        Visit {
            method: method.clone(),
            headers: headers.clone(),
            query: Query::try_from_uri(uri)
                .map(|Query(pairs)| pairs)
                .unwrap_or_default(),
            secure: uri.scheme_str() == Some("https")
                || forwarded.and_then(|v| v.split(',').next()).map(str::trim) == Some("https"),
        }
    }

    pub fn header(&self, name: &str) -> Option<&str> {
        self.headers.get(name)?.to_str().ok()
    }

    /// A query value that isn't blank.
    pub fn query(&self, name: &str) -> Option<&str> {
        let found = self.query.iter().find(|(key, _)| key == name);
        found.map(|(_, v)| v.trim()).filter(|v| !v.is_empty())
    }

    pub fn cookie(&self, name: &str) -> Option<&str> {
        self.headers
            .get_all(COOKIE)
            .iter()
            .filter_map(|v| v.to_str().ok())
            .flat_map(|v| v.split(';'))
            .filter_map(|pair| pair.trim().split_once('='))
            .find(|(key, _)| *key == name)
            .map(|(_, value)| value)
            .filter(|value| !value.is_empty())
    }

    pub fn session(&self) -> Option<&str> {
        self.cookie(SESSION_COOKIE)
    }

    pub fn cart(&self) -> Option<&str> {
        self.cookie(CART_COOKIE)
    }

    /// The cart's token, and the cookie to set when it's a new one. BD makes a
    /// cart for whatever token arrives, so there's nothing to ask for first.
    pub fn cart_or_new(&self) -> (String, Option<Cookie>) {
        if let Some(token) = self.cart() {
            return (token.to_owned(), None);
        }
        let token = random_hex(16);
        let cookie = self.cookie_for(CART_COOKIE, &token, "/", 60 * 60 * 24 * 30);
        (token, Some(cookie))
    }

    /// From htmx rather than a plain page load.
    pub fn htmx(&self) -> bool {
        self.header("hx-request") == Some("true")
    }

    pub fn cookie_for(&self, name: &str, value: &str, path: &str, seconds: i64) -> Cookie {
        Cookie {
            name: name.to_owned(),
            value: value.to_owned(),
            path: path.to_owned(),
            seconds,
            secure: self.secure,
        }
    }

    pub fn clear_cookie(&self, name: &str, path: &str) -> Cookie {
        self.cookie_for(name, "", path, 0)
    }
}

/// An httpOnly, SameSite=Lax cookie; Secure when the visitor is on https.
pub struct Cookie {
    name: String,
    value: String,
    path: String,
    seconds: i64,
    secure: bool,
}

impl Cookie {
    fn header(&self) -> Option<HeaderValue> {
        // A `;` in a value would add settings of its own to the cookie.
        let plain = |b: u8| b.is_ascii_graphic() && !matches!(b, b'"' | b',' | b';' | b'\\');
        if !self.value.bytes().all(plain) {
            return None;
        }
        let secure = if self.secure { "; Secure" } else { "" };
        HeaderValue::from_str(&format!(
            "{}={}; Path={}; Max-Age={}; HttpOnly; SameSite=Lax{secure}",
            self.name, self.value, self.path, self.seconds
        ))
        .ok()
    }

    pub fn set_on(&self, response: &mut Response) {
        match self.header() {
            Some(header) => {
                response.headers_mut().append(SET_COOKIE, header);
            }
            None => eprintln!("The {} cookie has a value cookies can't hold.", self.name),
        }
    }
}

/// Refuses a POST from another site's page.
///
/// These routes act with the visitor's cookies. The cookies are SameSite=Lax,
/// so another site's form carries none; this check makes it plain. A browser
/// always says where a cross-site POST came from.
pub async fn same_site(State(app): State<App>, request: Request, next: Next) -> Response {
    if request.method() == Method::POST && !from_this_site(request.headers(), &app.config.origin) {
        let body = json!({ "ok": false, "error": "Send this from the site's own pages." });
        return reply(StatusCode::FORBIDDEN, body);
    }
    next.run(request).await
}

/// Reads the business's logos before a page is drawn, for `layout::logo`:
/// drawing can't wait for them. Through the cache, so it's one call every
/// BD_CACHE_TTL seconds, and a new logo shows within that with no deploy.
pub async fn with_branding(State(app): State<App>, request: Request, next: Next) -> Response {
    if request.method() != Method::GET || request.uri().path().starts_with("/api/") {
        return next.run(request).await;
    }
    let branding = app.branding().await;
    branding::drawn_with(branding, next.run(request)).await
}

fn from_this_site(headers: &HeaderMap, site: &str) -> bool {
    let Some(origin) = headers.get(ORIGIN) else {
        return true;
    };
    let authority = |url: &str| Some(url.split_once("://")?.1.to_lowercase());
    let Some(from) = origin.to_str().ok().and_then(authority) else {
        return false;
    };
    let named = |name: &str| {
        let value = headers.get(name).and_then(|v| v.to_str().ok());
        value.is_some_and(|v| v.eq_ignore_ascii_case(&from))
    };
    named(HOST.as_str()) || named("x-forwarded-host") || authority(site) == Some(from)
}

/// Whether the body says it's JSON. A form on another site can't send that
/// without asking first, and this site never says yes.
pub fn is_json(visit: &Visit) -> bool {
    let kind = visit.header("content-type").unwrap_or_default();
    let kind = kind.split(';').next().unwrap_or_default().trim();
    kind.eq_ignore_ascii_case("application/json")
}

/// The body of a page script's POST, or the refusal to send back.
pub fn json_body(visit: &Visit, body: &[u8]) -> Result<Value, Box<Response>> {
    if !is_json(visit) {
        let refusal = refused(StatusCode::UNSUPPORTED_MEDIA_TYPE, "Send JSON.");
        return Err(Box::new(refusal));
    }
    Ok(serde_json::from_slice(body).unwrap_or_default())
}

/// JSON that no one keeps a copy of.
pub fn reply(status: StatusCode, body: Value) -> Response {
    let headers = [
        (CONTENT_TYPE, "application/json; charset=utf-8"),
        (CACHE_CONTROL, "no-store"),
    ];
    (status, headers, body.to_string()).into_response()
}

pub fn refused(status: StatusCode, message: &str) -> Response {
    reply(status, json!({ "ok": false, "error": message }))
}

pub fn no_store(mut response: Response) -> Response {
    response
        .headers_mut()
        .insert(CACHE_CONTROL, HeaderValue::from_static("no-store"));
    response
}

/// A path or address as a header. Anything but plain ASCII is escaped, so it
/// always fits in one.
pub fn location(to: &str) -> HeaderValue {
    let to: String = to
        .chars()
        .map(|c| match c.is_ascii_graphic() {
            true => c.to_string(),
            false => esc(&c.to_string()),
        })
        .collect();
    HeaderValue::from_str(&to).unwrap_or(HeaderValue::from_static("/"))
}

/// On to another page, as a GET.
pub fn redirect(to: &str) -> Response {
    no_store((StatusCode::SEE_OTHER, [(LOCATION, location(to))]).into_response())
}

/// `next` when it's a path on this site, never another site.
pub fn safe_path(value: Option<&str>) -> Option<&str> {
    value.filter(|v| {
        v.len() <= 512
            && v.starts_with('/')
            && !v.starts_with("//")
            && !v.chars().any(|c| c == '\\' || c.is_control())
    })
}

/// A link someone typed in the dashboard: a path, an `#anchor`, or an http,
/// mailto or tel address. Never `javascript:` or the like.
pub fn safe_href(value: &str) -> Option<&str> {
    let value = value.trim();
    // Browsers drop some of these, so `java\nscript:` would read as a scheme.
    let odd = |c: char| c == '\\' || c.is_control();
    if value.is_empty() || value.starts_with("//") || value.chars().any(odd) {
        return None;
    }
    let start = value.split(['/', '?', '#']).next().unwrap_or_default();
    let Some((scheme, _)) = start.split_once(':') else {
        return Some(value);
    };
    let known = ["http", "https", "mailto", "tel"];
    known
        .iter()
        .any(|k| scheme.eq_ignore_ascii_case(k))
        .then_some(value)
}

/// A path with a query, leaving out blank values.
pub fn link(path: &str, pairs: &[(&str, Option<&str>)]) -> String {
    let query: Vec<_> = pairs
        .iter()
        .filter_map(|(key, value)| Some((key, value.filter(|v| !v.is_empty())?)))
        .map(|(key, value)| format!("{}={}", esc(key), esc(value)))
        .collect();
    match query.as_slice() {
        [] => path.to_owned(),
        _ if path.contains('?') => format!("{path}&{}", query.join("&")),
        _ => format!("{path}?{}", query.join("&")),
    }
}

/// Text in BD's JSON that isn't blank, by its path (`/user/email`).
pub fn text<'v>(value: &'v Value, path: &str) -> Option<&'v str> {
    value
        .pointer(path)?
        .as_str()
        .filter(|t| !t.trim().is_empty())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn headers(pairs: &[(&'static str, &'static str)]) -> HeaderMap {
        pairs
            .iter()
            .filter_map(|(k, v)| Some((k.parse().ok()?, HeaderValue::from_static(v))))
            .collect::<HeaderMap<_>>()
    }

    #[test]
    fn next_stays_on_this_site() {
        for good in ["/", "/quiz-invite/a?b=c#d", "/é"] {
            assert_eq!(safe_path(Some(good)), Some(good));
        }
        for bad in [
            "",
            "a",
            "//evil.example",
            "/\\evil.example",
            "https://e.example",
            "/a\nb",
        ] {
            assert_eq!(safe_path(Some(bad)), None, "{bad}");
        }
        assert_eq!(safe_path(Some(&format!("/{}", "a".repeat(512)))), None);
    }

    #[test]
    fn typed_links_are_only_links() {
        for good in [
            "/store",
            "#contact",
            "services?a=b:c",
            "https://a.example/x",
            "HTTP://a.example",
            "mailto:a@b.example",
            "tel:+15555550100",
        ] {
            assert_eq!(safe_href(good), Some(good));
        }
        for bad in [
            "",
            "  ",
            "javascript:alert(1)",
            " JavaScript:alert(1)",
            "java\nscript:alert(1)",
            "data:text/html,x",
            "//evil.example",
            "/\\evil.example",
        ] {
            assert_eq!(safe_href(bad), None, "{bad}");
        }
    }

    #[test]
    fn another_sites_post_is_refused() {
        let site = "https://shop.example";
        let ok = |pairs| from_this_site(&headers(pairs), site);
        assert!(ok(&[]));
        assert!(ok(&[
            ("origin", "http://localhost:8080"),
            ("host", "localhost:8080")
        ]));
        assert!(ok(&[
            ("origin", "https://SHOP.example"),
            ("host", "10.0.0.1:8080")
        ]));
        assert!(ok(&[
            ("origin", "https://a.example"),
            ("x-forwarded-host", "a.example")
        ]));
        assert!(!ok(&[
            ("origin", "https://evil.example"),
            ("host", "shop.example")
        ]));
        assert!(!ok(&[("origin", "null"), ("host", "null")]));
        assert!(!ok(&[
            ("origin", "http://localhost:80"),
            ("host", "localhost:8080")
        ]));
    }

    #[test]
    fn cookies_read_and_write() {
        let uri = Uri::from_static("/?a=1&b=%20&c=x%26y");
        let sent = headers(&[
            ("cookie", "a=1; bd_session=tok=en; bd_cart_visitor="),
            ("x-forwarded-proto", "https, http"),
        ]);
        let visit = Visit::new(&Method::GET, &uri, &sent);
        assert_eq!(visit.session(), Some("tok=en"));
        assert_eq!(visit.cart(), None);
        assert_eq!((visit.query("b"), visit.query("c")), (None, Some("x&y")));
        let cookie = visit.cookie_for("bd_session", "t", "/", 60).header();
        assert_eq!(
            cookie.as_ref().and_then(|h| h.to_str().ok()),
            Some("bd_session=t; Path=/; Max-Age=60; HttpOnly; SameSite=Lax; Secure")
        );
        assert!(
            visit
                .cookie_for("a", "t; Path=/x", "/", 60)
                .header()
                .is_none()
        );
    }

    #[test]
    fn links_escape_and_leave_out_blanks() {
        let pairs = [("a", Some("x & y")), ("b", None), ("c", Some(""))];
        assert_eq!(link("/store", &pairs), "/store?a=x%20%26%20y");
        assert_eq!(link("/store?z=1", &pairs), "/store?z=1&a=x%20%26%20y");
        assert_eq!(link("/store", &[]), "/store");
    }
}
