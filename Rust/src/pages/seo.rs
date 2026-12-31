//! `sitemap.xml`, `robots.txt` and `llms.txt`, as BD writes them.
//!
//! The first two are package routes that need the key; `llms.txt` is public.
//! Each has a valid document to fall back on: a crawler can read a failing
//! robots.txt as "stay out". BD's product feed needs no route here. It's at
//! `{host}/api/public/ai-feed/{siteId}/products`.

use axum::extract::State;
use axum::http::header::CONTENT_TYPE;
use axum::response::{IntoResponse, Response};

use crate::app::App;
use crate::bd::client::BdError;

const PLAIN: &str = "text/plain; charset=utf-8";

fn file(kind: &'static str, result: Result<String, BdError>, fallback: String) -> Response {
    let body = result.unwrap_or_else(|error| {
        if error != BdError::NotConfigured {
            eprintln!("{error}");
        }
        fallback
    });
    ([(CONTENT_TYPE, kind)], body).into_response()
}

pub async fn sitemap(State(app): State<App>) -> Response {
    let found = async { app.bd()?.site_file("sitemap.xml").await };
    let empty = concat!(
        r#"<?xml version="1.0" encoding="UTF-8"?>"#,
        "\n",
        r#"<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"></urlset>"#
    );
    file(
        "application/xml; charset=utf-8",
        found.await,
        empty.to_owned(),
    )
}

pub async fn robots(State(app): State<App>) -> Response {
    let found = async { app.bd()?.site_file("robots.txt").await };
    let open = format!(
        "User-agent: *\nAllow: /\nSitemap: {}/sitemap.xml\n",
        app.config.origin
    );
    file(PLAIN, found.await, open)
}

pub async fn llms(State(app): State<App>) -> Response {
    let found = async {
        let bd = app.bd()?;
        let site = bd.site_segment();
        bd.public_text(&format!("/api/public/ai-feed/{site}/llms.txt"))
            .await
    };
    let none = "# llms.txt is not configured for this site.\n".to_owned();
    file(PLAIN, found.await, none)
}
