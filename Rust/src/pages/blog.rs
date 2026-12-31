//! The blog: the list with its filters, one post, and liking and commenting
//! for signed-in customers.

use axum::body::Bytes;
use axum::extract::{Path, State};
use axum::http::StatusCode;
use axum::response::{IntoResponse, Response};
use maud::Html;
use serde_json::{Value, json};

use crate::app::{App, Site};
use crate::bd::models::{BlogList, PostLikes};
use crate::bd::post_forms::{self, PostPart};
use crate::bd::post_html;
use crate::pages::forms;
use crate::util::filled;
use crate::views::blog::{self as view, Piece};
use crate::views::layout::Page;
use crate::web::{Visit, json_body, refused, reply};

const TAGS: [&str; 1] = ["bd:blog"];

/// BD filters by category only, so a tag is matched here, over the newest 50.
pub async fn index(State(app): State<App>, visit: Visit) -> Html {
    let (category, tag) = (visit.query("category"), visit.query("tag"));
    let cursor = visit
        .query("cursor")
        .filter(|c| c.len() <= 200 && c.chars().all(|c| c.is_ascii_graphic()));
    let limit = if tag.is_some() { 50 } else { 12 };
    let key = json!(["blog:page", limit, cursor, category]).to_string();
    let posts = app.cache.fetch(&key, &TAGS, BlogList::default(), async {
        app.bd()?.posts(limit, cursor, category).await
    });
    let categories = app
        .cache
        .fetch("blog:categories", &TAGS, Vec::new(), async {
            app.bd()?.blog_categories().await
        });
    let tags = app.cache.fetch("blog:tags", &TAGS, Vec::new(), async {
        app.bd()?.blog_tags().await
    });
    let (found, categories, tags) = tokio::join!(posts, categories, tags);

    let older = match &found.next_cursor {
        _ if tag.is_some() => None,
        Some(Value::String(cursor)) => filled(Some(cursor)),
        Some(Value::Number(cursor)) => Some(cursor.to_string()),
        _ => None,
    };
    let mut posts = found.items;
    if let Some(tag) = tag {
        posts.retain(|p| p.tags.iter().flatten().any(|t| t == tag));
    }
    if cursor.is_none() {
        // Pinned first; the rest keep their order.
        posts.sort_by_key(|p| p.is_pinned != Some(true));
    }
    let named = categories
        .iter()
        .find(|c| Some(c.id.as_str()) == category)
        .map(|c| c.name.as_str());
    let list = view::List {
        posts: &posts,
        categories: &categories,
        tags: &tags,
        category,
        tag,
        first_page: cursor.is_none(),
        older: older.as_deref(),
    };
    Page::new(named.map_or("Blog".to_owned(), |name| format!("{name} · Blog")))
        .styles(view::STYLES)
        .wide()
        .show(&app, view::list(app.bd.is_some(), &list))
}

pub async fn show(State(app): State<App>, visit: Visit, Path(slug): Path<String>) -> Response {
    let own_tag = format!("bd:blog:{slug}");
    let detail = app
        .cache
        .fetch(
            &format!("blog:post:{slug}"),
            &["bd:blog", &own_tag],
            None,
            async { app.bd()?.blog_post(&slug).await.map(Some) },
        )
        .await;
    let (Some(bd), Some(detail)) = (&app.bd, detail) else {
        // A 404, so the page isn't indexed; a link back still shows.
        let status = if app.bd.is_some() {
            StatusCode::NOT_FOUND
        } else {
            StatusCode::OK
        };
        let page = Page::new("Post not found").styles(view::STYLES).wide();
        let page = page.show(&app, view::missing(app.bd.is_some()));
        return (status, page).into_response();
    };
    let session = signed_in(&app, &visit).await;
    // A members' post isn't shown, so neither are its forms.
    let body = async {
        if detail.is_paywalled() {
            Vec::new()
        } else {
            body(&app, &detail.post.slug, detail.post.content.as_deref()).await
        }
    };
    let (likes, comments, body) =
        tokio::join!(bd.like_status(&slug, session), comments(&app, &slug), body);
    let likes = likes.unwrap_or(PostLikes {
        liked: false,
        likes_count: detail.post.likes.unwrap_or(0),
    });
    Page::new(format!("{} · Blog", detail.post.title))
        .styles(view::STYLES)
        .script(Some(view::SCRIPT))
        .wide()
        .show(
            &app,
            view::post(&detail, &body, likes, &comments, session.is_some()),
        )
        .into_response()
}

/// The post's text, with each of its forms drawn where the author put it. A
/// form BD no longer shows is left out, and the text either side of it joins
/// up again.
async fn body(app: &Site, post: &str, content: Option<&str>) -> Vec<Piece> {
    let mut pieces: Vec<Piece> = Vec::new();
    let mut text = String::new();
    for part in post_forms::split(&post_html::safe(content)) {
        match part {
            PostPart::Html { html } => text.push_str(&html),
            PostPart::Form { slug, .. } => {
                let Some(form) = forms::in_post(app, &slug, post).await else {
                    continue;
                };
                if !text.is_empty() {
                    // XSS-SAFETY: rebuilt from an allowlist by `post_html`.
                    pieces.push(Piece::Text(Html::from_already_escaped(std::mem::take(
                        &mut text,
                    ))));
                }
                pieces.push(Piece::Form(form));
            }
        }
    }
    if !text.trim().is_empty() {
        // XSS-SAFETY: rebuilt from an allowlist by `post_html`.
        pieces.push(Piece::Text(Html::from_already_escaped(text)));
    }
    pieces
}

/// The session cookie, when BD says it still belongs to a customer.
async fn signed_in<'v>(app: &Site, visit: &'v Visit) -> Option<&'v str> {
    let session = visit.session()?;
    app.bd.as_ref()?.customer(session).await?;
    Some(session)
}

async fn comments(app: &Site, slug: &str) -> Value {
    let found = match &app.bd {
        Some(bd) => bd.comments(slug, 50).await.unwrap_or_default(),
        None => Value::Null,
    };
    found.get("items").cloned().unwrap_or_else(|| json!([]))
}

/// Like or unlike: `{ liked, likesCount }` or `{ error }`.
pub async fn like(
    State(app): State<App>,
    visit: Visit,
    Path(slug): Path<String>,
    body: Bytes,
) -> Response {
    if let Err(refusal) = json_body(&visit, &body) {
        return *refusal;
    }
    let Some(bd) = &app.bd else {
        return refused(
            StatusCode::SERVICE_UNAVAILABLE,
            "The blog isn't connected yet.",
        );
    };
    let Some(session) = visit.session() else {
        return refused(StatusCode::UNAUTHORIZED, "Sign in to like posts.");
    };
    match bd.toggle_like(&slug, session).await {
        Ok(likes) => reply(StatusCode::OK, json!(likes)),
        Err(error) if error.status() == Some(401) => {
            refused(StatusCode::UNAUTHORIZED, "Sign in to like posts.")
        }
        Err(error) => {
            eprintln!("like: {error}");
            refused(
                StatusCode::BAD_GATEWAY,
                "Couldn't save your like. Try again.",
            )
        }
    }
}

/// `{ content }` in; out, whether it shows now or waits for approval, and the
/// comments as they are now.
pub async fn comment(
    State(app): State<App>,
    visit: Visit,
    Path(slug): Path<String>,
    body: Bytes,
) -> Response {
    let input = match json_body(&visit, &body) {
        Ok(input) => input,
        Err(refusal) => return *refusal,
    };
    let Some(bd) = &app.bd else {
        return refused(
            StatusCode::SERVICE_UNAVAILABLE,
            "The blog isn't connected yet.",
        );
    };
    let Some(session) = visit.session() else {
        return refused(StatusCode::UNAUTHORIZED, "Sign in to comment.");
    };
    let Some(content) = filled(input.get("content").and_then(Value::as_str)) else {
        return refused(StatusCode::BAD_REQUEST, "Write something first.");
    };
    if content.chars().count() > 5000 {
        return refused(
            StatusCode::BAD_REQUEST,
            "Comments are up to 5,000 characters.",
        );
    }
    match bd.post_comment(&slug, &content, session).await {
        Ok(posted) => {
            let approved = posted.pointer("/moderation/isApproved") == Some(&Value::Bool(true));
            let comments = comments(&app, &slug).await;
            reply(
                StatusCode::OK,
                json!({ "ok": true, "approved": approved, "comments": comments }),
            )
        }
        Err(error) if error.status() == Some(401) => {
            refused(StatusCode::UNAUTHORIZED, "Sign in to comment.")
        }
        Err(error) => {
            eprintln!("comment: {error}");
            refused(
                StatusCode::BAD_GATEWAY,
                "Couldn't post your comment. Try again.",
            )
        }
    }
}
