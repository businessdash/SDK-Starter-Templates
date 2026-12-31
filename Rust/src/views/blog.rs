//! The blog's list and one post, in parts to move, restyle or drop.

use maud::{Html, html};
use serde_json::{Value, json};

use super::layout::lead;
use crate::bd::client::esc;
use crate::bd::models::{BlogCategory, BlogPost, BlogPostDetail, PostLikes};
use crate::bd::post_html;
use crate::dates;
use crate::web::link;

pub const STYLES: &[&str] = &["/bd-pages.css", "/bd-blog.css"];
pub const SCRIPT: &str = "/shop/blog-elements.js";

/// A piece of a post: its text, or one of its forms drawn where the author put
/// it.
pub enum Piece {
    /// Rebuilt from an allowlist by `post_html`.
    Text(Html),
    Form(Html),
}

/// What the list shows.
pub struct List<'a> {
    pub posts: &'a [BlogPost],
    pub categories: &'a [BlogCategory],
    pub tags: &'a [String],
    pub category: Option<&'a str>,
    pub tag: Option<&'a str>,
    pub first_page: bool,
    /// Where the next page starts.
    pub older: Option<&'a str>,
}

fn filled(text: &Option<String>) -> Option<&str> {
    text.as_deref().filter(|t| !t.trim().is_empty())
}

fn not_connected() -> Html {
    html! {
        div class="bd-empty" {
            "The blog isn't connected yet. Add your BD env, then publish a post in Business Dash."
        }
    }
}

pub fn list(connected: bool, list: &List<'_>) -> Html {
    if !connected {
        return not_connected();
    }
    let named = list
        .categories
        .iter()
        .find(|c| Some(c.id.as_str()) == list.category);
    let heading = named.map_or("From the blog", |c| &c.name);
    let about = named.and_then(|c| filled(&c.description));
    let older = [("category", list.category), ("cursor", list.older)];
    html! {
        (lead("Blog", heading, about))
        (filters(list))
        @if !list.posts.is_empty() {
            ul class="posts" {
                @for (i, post) in list.posts.iter().enumerate() {
                    (card(post, i == 0 && list.first_page))
                }
            }
            @if list.older.is_some() {
                p class="posts__more" {
                    a class="bd-btn bd-btn--ghost" href=(link("/blog", &older)) { "Older posts" }
                }
            }
        } @else if list.category.is_some() || list.tag.is_some() {
            div class="bd-empty" { "No posts here yet." }
        } @else {
            div class="bd-empty" {
                "No posts published yet. Write one in Business Dash and it'll appear here."
            }
        }
    }
}

/// A link per category, then per tag. Either starts again from the newest.
fn filters(list: &List<'_>) -> Html {
    let to = |category, tag| link("/blog", &[("category", category), ("tag", tag)]);
    html! {
        @if !list.categories.is_empty() || !list.tags.is_empty() {
            nav aria-label="Blog topics" class="blog-filters" {
                @if !list.categories.is_empty() {
                    ul {
                        li { a aria-current=[list.category.is_none().then_some("true")] href=(to(None, list.tag)) { "All" } }
                        @for category in list.categories {
                            @let on = list.category == Some(category.id.as_str());
                            li {
                                a aria-current=[on.then_some("true")] href=(to(Some(&category.id), list.tag)) {
                                    (category.name)
                                }
                            }
                        }
                    }
                }
                @if !list.tags.is_empty() {
                    ul class="blog-filters__tags" {
                        @for tag in list.tags {
                            @let on = list.tag == Some(tag.as_str());
                            @let next = (!on).then_some(tag.as_str());
                            li { a aria-current=[on.then_some("true")] href=(to(list.category, next)) { "#" (tag) } }
                        }
                    }
                }
            }
        }
    }
}

/// The first post on the first page is drawn larger.
fn card(post: &BlogPost, large: bool) -> Html {
    let words = post.content.as_deref().or(post.excerpt.as_deref());
    html! {
        li class={ "bd-card post-card" @if large { " post-card--lead" } } {
            a class="post-card__link" href={ "/blog/" (esc(&post.slug)) } {
                @if let Some(image) = filled(&post.image_url) {
                    img alt="" class="post-card__img" loading="lazy" referrerpolicy="no-referrer" src=(image);
                }
                div class="post-card__body" {
                    p class="post-card__meta" {
                        @if post.is_pinned == Some(true) { span class="bd-badge" { "Pinned" } " " }
                        span { (dates::long(post.published_at.as_deref())) } " "
                        span { "· " (post_html::reading_minutes(words)) " min read" }
                    }
                    h2 { (post.title) }
                    @if let Some(excerpt) = filled(&post.excerpt) { p class="post-card__excerpt" { (excerpt) } }
                    @if let Some(author) = filled(&post.author_name) { p class="post-card__author" { (author) } }
                }
            }
        }
    }
}

pub fn missing(connected: bool) -> Html {
    if !connected {
        return not_connected();
    }
    html! {
        div class="bd-empty" { "That post isn't available. " a href="/blog" { "See all posts" } }
    }
}

/// One post, its text and forms in `body`. The like button and comments are
/// `<bd-post-like>` and `<bd-post-comments>`; signed out, they lead to sign-in
/// and back.
pub fn post(
    detail: &BlogPostDetail,
    body: &[Piece],
    likes: PostLikes,
    comments: &Value,
    signed_in: bool,
) -> Html {
    let post = &detail.post;
    let path = format!("/blog/{}", esc(&post.slug));
    let sign_in = link("/my-account", &[("next", Some(&path))]);
    html! {
        article class="post" {
            a class="post__back" href="/blog" { "← All posts" }
            header class="post__head" {
                h1 { (post.title) }
                (meta(post))
            }
            @if let Some(image) = filled(&post.image_url) {
                img alt="" class="post__cover" referrerpolicy="no-referrer" src=(image);
            }
            @if detail.is_paywalled() {
                div class="bd-empty" {
                    "This post is for members."
                    p { a class="bd-btn" href=(sign_in) { "Sign in to read it" } }
                }
            } @else {
                @for piece in body {
                    @match piece {
                        Piece::Text(text) => div class="post__body" { (text) },
                        Piece::Form(form) => div class="post__form" { (form) },
                    }
                }
                @if body.iter().any(|piece| matches!(piece, Piece::Form(_))) {
                    script type="module" src="/shop/form-elements.js" {}
                }
            }
            (call_to_action(post))
            (tags(post))
            bd-post-like data-like-url={ (path) "/like" } data-sign-in-href=(sign_in) {
                script type="application/json" { (json!({ "likes": likes, "signedIn": signed_in })) }
            }
        }
        bd-post-comments data-comment-url={ (path) "/comment" } data-sign-in-href=(sign_in) {
            script type="application/json" { (json!({ "comments": comments, "signedIn": signed_in })) }
        }
    }
}

fn meta(post: &BlogPost) -> Html {
    html! {
        p class="post__meta" {
            @if let Some(photo) = filled(&post.author_avatar_url) {
                img alt="" referrerpolicy="no-referrer" src=(photo);
            }
            @if let Some(author) = filled(&post.author_name) { span { (author) } " " }
            span { (dates::long(post.published_at.as_deref())) } " "
            span { "· " (post_html::reading_minutes(post.content.as_deref())) " min read" }
        }
    }
}

fn call_to_action(post: &BlogPost) -> Html {
    html! {
        @if let (Some(href), Some(label)) = (filled(&post.cta_href), filled(&post.cta_label)) {
            aside class="bd-card post__cta" {
                @if let Some(about) = filled(&post.cta_description) { p { (about) } }
                a class="bd-btn" href=(safe_href(href)) { (label) }
            }
        }
    }
}

/// Web, mail, this site and this page; anything else goes nowhere.
fn safe_href(href: &str) -> &str {
    let href = href.trim();
    let lower = href.to_lowercase();
    let known = ["http:", "https:", "mailto:", "/", "#"];
    if known.iter().any(|start| lower.starts_with(start)) {
        href
    } else {
        "#"
    }
}

fn tags(post: &BlogPost) -> Html {
    html! {
        @if let Some(tags) = post.tags.as_ref().filter(|t| !t.is_empty()) {
            ul class="post__tags" {
                @for tag in tags { li { a href=(link("/blog", &[("tag", Some(tag))])) { "#" (tag) } } }
            }
        }
    }
}
