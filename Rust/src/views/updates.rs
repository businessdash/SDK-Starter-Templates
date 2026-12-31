//! The updates page: a card per post, with its picture, kind, dates and link.

use maud::{Html, html};

use super::layout::lead;
use crate::bd::updates::{Link, Update};

pub const STYLES: &[&str] = &["/bd-pages.css", "/bd-updates.css"];

fn heading() -> Html {
    lead("Updates", "News, offers and events", None)
}

pub fn not_connected() -> Html {
    html! {
        (heading())
        div class="bd-empty" {
            "Updates aren't connected yet. Set BD_API_KEY and BD_SITE_ID, and your posts appear here."
        }
    }
}

pub fn list(updates: &[Update]) -> Html {
    html! {
        (heading())
        @if updates.is_empty() {
            div class="bd-empty" {
                "No updates posted yet. Post one in Business Dash, or connect your Google Business Profile, and it appears here."
            }
        } @else {
            ul class="update-list" {
                @for update in updates { (card(update)) }
            }
        }
    }
}

fn card(update: &Update) -> Html {
    html! {
        li class="bd-card update-card" {
            @if let Some(image) = &update.image {
                img alt="" class="update-card__img" loading="lazy" referrerpolicy="no-referrer" src=(image);
            }
            div class="update-card__body" {
                @if update.kind.is_some() || update.posted.is_some() {
                    p class="update-card__meta" {
                        @if let Some(kind) = &update.kind { span class="bd-badge" { (kind) } " " }
                        @if let Some(posted) = &update.posted { span { (posted) } }
                    }
                }
                @if let Some(title) = &update.title { h2 class="update-card__title" { (title) } }
                @if let Some(runs) = &update.runs { p class="update-card__runs" { (runs) } }
                p class="update-card__text" { (update.body) }
                @match &update.link {
                    Some(Link::Web(url)) => {
                        a class="update-card__link" href=(url) target="_blank" rel="noopener noreferrer" { "Read more" }
                    }
                    Some(Link::Here(path)) => {
                        a class="update-card__link" href=(path) { "Read more" }
                    }
                    None => {}
                }
            }
        }
    }
}
