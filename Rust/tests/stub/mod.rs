//! A stand-in for BD on a local port, and a browser for this site's routes.
//! Nothing here reaches the network.
#![allow(dead_code)]

use std::sync::{Arc, Mutex};
use std::time::Duration;

use axum::Router;
use axum::body::{Body, Bytes, to_bytes};
use axum::extract::State;
use axum::http::{HeaderMap, Method, Request, StatusCode, Uri};
use axum::response::{IntoResponse, Response};
use bd_starter::app::{App, Config, Site, router};
use bd_starter::bd::sign_in::Provider;
use regex::Regex;
use serde_json::Value;
use tower::ServiceExt;

pub const KEY: &str = "bd_secret_do_not_show";
/// The read of the business's logos, for the site `config` names.
pub const BRANDING: &str = "GET sites/site%201/branding";

/// One call BD got.
#[derive(Clone, Debug)]
pub struct Call {
    pub method: String,
    /// After `/api/package/v1/`, with its query.
    pub path: String,
    pub headers: HeaderMap,
    pub raw: Bytes,
    pub body: Value,
}

impl Call {
    pub fn is(&self, line: &str) -> bool {
        line == format!("{} {}", self.method, self.path)
    }

    pub fn header(&self, name: &str) -> Option<&str> {
        self.headers.get(name)?.to_str().ok()
    }
}

type Answer = Arc<dyn Fn(&Call) -> (u16, Value) + Send + Sync>;

#[derive(Clone)]
pub struct Bd {
    pub url: String,
    calls: Arc<Mutex<Vec<Call>>>,
    answer: Answer,
}

impl Bd {
    pub async fn start(answer: impl Fn(&Call) -> (u16, Value) + Send + Sync + 'static) -> Self {
        let port = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let bd = Bd {
            url: format!("http://{}", port.local_addr().unwrap()),
            calls: Arc::default(),
            answer: Arc::new(answer),
        };
        let app = Router::new().fallback(respond).with_state(bd.clone());
        tokio::spawn(async move { axum::serve(port, app).await });
        bd
    }

    pub fn config(&self) -> Config {
        Config {
            host: self.url.clone(),
            site_id: Some("site 1".to_owned()),
            api_key: Some(KEY.to_owned()),
            revalidation_secret: Some("whsec_test".to_owned()),
            origin: "https://shop.example".to_owned(),
            cache_ttl: Duration::from_secs(300),
            contact_form: Some("contact".to_owned()),
            quiz: None,
            chat_off: false,
            oauth_providers: Provider::parse(Some("google")),
        }
    }

    pub fn browser(&self) -> Browser {
        Browser::new(Site::new(self.config()))
    }

    /// The calls the pages made for their own content. Every page also reads
    /// the business's logos first; those reads are in `all_calls`.
    pub fn calls(&self) -> Vec<Call> {
        let all = self.all_calls().into_iter();
        all.filter(|c| !c.is(BRANDING)).collect()
    }

    pub fn all_calls(&self) -> Vec<Call> {
        self.calls.lock().unwrap().clone()
    }

    /// The calls to one place: `POST forms/contact`.
    pub fn calls_to(&self, line: &str) -> Vec<Call> {
        self.all_calls()
            .into_iter()
            .filter(|c| c.is(line))
            .collect()
    }
}

async fn respond(
    State(bd): State<Bd>,
    method: Method,
    uri: Uri,
    headers: HeaderMap,
    raw: Bytes,
) -> Response {
    let path = uri.to_string();
    let call = Call {
        method: method.to_string(),
        path: path.trim_start_matches("/api/package/v1/").to_owned(),
        headers,
        body: serde_json::from_slice(&raw).unwrap_or_default(),
        raw,
    };
    let (status, body) = (bd.answer)(&call);
    bd.calls.lock().unwrap().push(call);
    let status = StatusCode::from_u16(status).unwrap();
    if status.is_redirection() {
        return (status, [("location", "http://127.0.0.1:1/")]).into_response();
    }
    match body {
        Value::Null => status.into_response(),
        // Text, for what isn't JSON.
        Value::String(text) => (status, text).into_response(),
        body => (status, body.to_string()).into_response(),
    }
}

pub struct Page {
    pub status: u16,
    pub headers: HeaderMap,
    pub body: String,
}

impl Page {
    pub fn header(&self, name: &str) -> &str {
        self.headers
            .get(name)
            .map_or("", |v| v.to_str().unwrap_or(""))
    }

    pub fn cookies(&self) -> Vec<&str> {
        let all = self.headers.get_all("set-cookie").iter();
        all.map(|v| v.to_str().unwrap()).collect()
    }

    #[track_caller]
    pub fn has(&self, text: &str) -> &Self {
        assert!(self.body.contains(text), "no {text:?} in:\n{}", self.body);
        self
    }

    #[track_caller]
    pub fn lacks(&self, text: &str) -> &Self {
        assert!(!self.body.contains(text), "{text:?} is in:\n{}", self.body);
        self
    }

    /// What a browser would send from the page's form now: every box's name
    /// and value, but not files or buttons.
    pub fn boxes(&self) -> Vec<(String, String)> {
        let attr = |tag: &str, name: &str| {
            let (_, after) = tag.split_once(&format!(" {name}=\""))?;
            Some(plain(after.split_once('"')?.0))
        };
        let on = |tag: &str, name: &str| {
            let mut words = tag.split([' ', '=']);
            words.any(|word| word == name)
        };
        let option = Regex::new(r"(?s)<option([^>]*)>").unwrap();
        let all = Regex::new(
r"(?s)<(input)([^>]*)>|<(select)([^>]*)>(.*?)</select>|<(textarea)([^>]*)>(.*?)</textarea>",
).unwrap();
        let mut out = Vec::new();
        for c in all.captures_iter(&self.body) {
            let group = |i: usize| c.get(i).map_or("", |m| m.as_str());
            let tag = [group(2), group(4), group(7)].concat();
            let Some(name) = attr(&tag, "name").filter(|_| !on(&tag, "disabled")) else {
                continue;
            };
            let value = match [group(1), group(3), group(6)].concat().as_str() {
                "select" => {
                    let options: Vec<_> = option.captures_iter(group(5)).collect();
                    let chosen = options.iter().find(|o| on(&o[1], "selected"));
                    let chosen = chosen.or(options.first()).unwrap();
                    attr(&chosen[1], "value").unwrap()
                }
                "textarea" => plain(group(8)),
                _ => match attr(&tag, "type").as_deref() {
                    Some("file") => continue,
                    Some("checkbox" | "radio") if !on(&tag, "checked") => continue,
                    _ => attr(&tag, "value").unwrap_or_default(),
                },
            };
            out.push((name, value));
        }
        out
    }

    /// htmx's morph swap leaves the focused box's value alone, so a radio with
    /// no id of its own can be reused for another choice and post the old one.
    #[track_caller]
    pub fn radios_have_ids(&self) -> &Self {
        let radios = self
            .body
            .split('<')
            .filter(|t| t.starts_with("input") && t.contains(" type=\"radio\""));
        let mut seen = std::collections::HashSet::new();
        for tag in radios {
            let id = tag.split(" id=\"").nth(1).and_then(|t| t.split('"').next());
            assert!(id.is_some_and(|id| seen.insert(id)), "{tag}");
        }
        assert!(!seen.is_empty());
        self
    }

    pub fn value(&self, name: &str) -> Option<String> {
        let mut boxes = self.boxes().into_iter();
        boxes.find(|(n, _)| n == name).map(|(_, v)| v)
    }

    /// The boxes with some set: each name's old values are replaced.
    pub fn with(&self, set: &[(&str, &str)]) -> Vec<(String, String)> {
        let mut boxes = self.boxes();
        boxes.retain(|(name, _)| !set.iter().any(|(n, _)| n == name));
        let set = set.iter().map(|(n, v)| ((*n).to_owned(), (*v).to_owned()));
        boxes.extend(set);
        boxes
    }
}

fn plain(text: &str) -> String {
    let marks = [
        ("&quot;", "\""),
        ("&lt;", "<"),
        ("&gt;", ">"),
        ("&amp;", "&"),
    ];
    marks
        .iter()
        .fold(text.to_owned(), |v, (from, to)| v.replace(from, to))
}

pub struct Browser {
    pub app: App,
    pub cookie: String,
    pub htmx: bool,
}

impl Browser {
    pub fn new(app: App) -> Self {
        Browser {
            app,
            cookie: String::new(),
            htmx: false,
        }
    }

    pub async fn send(&self, request: axum::http::request::Builder, body: Vec<u8>) -> Page {
        let mut request = request.header("cookie", &self.cookie);
        if self.htmx {
            request = request.header("hx-request", "true");
        }
        let request = request.body(Body::from(body)).unwrap();
        let response = router(self.app.clone()).oneshot(request).await.unwrap();
        let (parts, body) = response.into_parts();
        let body = to_bytes(body, usize::MAX).await.unwrap();
        Page {
            status: parts.status.as_u16(),
            headers: parts.headers,
            body: String::from_utf8_lossy(&body).into_owned(),
        }
    }

    pub async fn get(&self, path: &str) -> Page {
        self.send(Request::get(path), Vec::new()).await
    }

    pub async fn post(&self, path: &str, pairs: &[(&str, &str)]) -> Page {
        let esc = bd_starter::bd::client::esc;
        let body: Vec<_> = pairs
            .iter()
            .map(|(k, v)| format!("{}={}", esc(k), esc(v)))
            .collect();
        let request =
            Request::post(path).header("content-type", "application/x-www-form-urlencoded");
        self.send(request, body.join("&").into_bytes()).await
    }

    /// Fill in the page's form and send it.
    pub async fn fill(&self, path: &str, page: &Page, set: &[(&str, &str)]) -> Page {
        self.post_files(path, &page.with(set), &[]).await
    }

    pub async fn post_json(&self, path: &str, body: &Value) -> Page {
        let request = Request::post(path).header("content-type", "application/json");
        self.send(request, body.to_string().into_bytes()).await
    }

    /// As a browser sends a form with a file: (name, file name, type, data).
    pub async fn post_files(
        &self,
        path: &str,
        pairs: &[(String, String)],
        files: &[(&str, &str, &str, &[u8])],
    ) -> Page {
        let mut body = Vec::new();
        for (name, value) in pairs {
            let part = format!(
                "--xYz\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n"
            );
            body.extend(part.into_bytes());
        }
        for (name, file, kind, data) in files {
            let part = format!(
                "--xYz\r\nContent-Disposition: form-data; name=\"{name}\"; filename=\"{file}\"\r\nContent-Type: {kind}\r\n\r\n"
            );
            body.extend(part.into_bytes());
            body.extend(*data);
            body.extend(b"\r\n");
        }
        body.extend(b"--xYz--\r\n");
        let request =
            Request::post(path).header("content-type", "multipart/form-data; boundary=xYz");
        self.send(request, body).await
    }
}
