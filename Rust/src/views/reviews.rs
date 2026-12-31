//! The reviews page: the rating with its bars, a filter by platform, and a
//! card per review.

use maud::{Html, html};
use serde_json::json;

use super::layout::lead;
use crate::bd::models::Review;
use crate::bd::reviews::{self, Summary};
use crate::dates;

pub const STYLES: &[&str] = &["/bd-pages.css", "/bd-reviews.css"];
pub const SCRIPT: &str = "/shop/reviews-elements.js";

pub struct Wall<'a> {
    pub summary: &'a Summary,
    pub signed_in: bool,
    pub sources: &'a [&'static str],
    pub source: Option<&'static str>,
    pub reviews: &'a [Review],
    /// How many "Show more" asks for, when there are more.
    pub more: Option<usize>,
}

pub fn not_connected() -> Html {
    html! {
        (lead("Reviews", "What customers say", None))
        div class="bd-empty" {
            "Reviews aren't connected yet. Set BD_API_KEY and BD_SITE_ID, and your rating and reviews appear here."
        }
    }
}

pub fn wall(wall: &Wall<'_>) -> Html {
    html! {
        (lead("Reviews", "What customers say", None))
        (summary(wall))
        (filter(wall))
        @if wall.reviews.is_empty() {
            p class="reviews-empty" {
                @if let Some(source) = wall.source {
                    "No " (reviews::source_label(source)) " reviews yet."
                } @else {
                    "No reviews yet. Connect Google or Yelp in BusinessDash, or add reviews in the dashboard, and they'll appear here."
                }
            }
        } @else {
            ul class="review-wall" {
                @for (i, review) in wall.reviews.iter().enumerate() { (card(review, i)) }
            }
            @if let Some(more) = wall.more {
                p class="reviews-more" {
                    a class="bd-btn bd-btn--ghost" href=(more_href(wall, more)) { "Show more reviews" }
                }
            }
        }
    }
}

/// Lands on the first review that wasn't showing.
fn more_href(wall: &Wall<'_>, more: usize) -> String {
    let source = wall
        .source
        .map(|s| format!("source={s}&"))
        .unwrap_or_default();
    format!(
        "/reviews?{source}shown={more}#review-{}",
        wall.reviews.len()
    )
}

/// The average, a bar per star, and `<bd-review-writer>`, which posts to
/// `/reviews/write` or, signed out, links to sign-in. Before there are any
/// reviews, just the writer.
fn summary(wall: &Wall<'_>) -> Html {
    let average = wall.summary.average;
    let total = wall.summary.total;
    let label = if average.is_some() {
        "Rating"
    } else {
        "Write a review"
    };
    html! {
        section class="reviews-summary" aria-label=(label) {
            @if let Some(average) = average {
                @let score = format!("{average:.1}");
                div class="reviews-summary__score" {
                    span class="reviews-summary__average" { (score) }
                    span class="review-stars" role="img" aria-label={ (score) " out of 5" } {
                        (reviews::stars(Some(average)))
                    }
                    span class="reviews-summary__count" {
                        (total) @if total == 1 { " review" } @else { " reviews" }
                    }
                }
                ul class="reviews-bars" {
                    @for bar in &wall.summary.bars {
                        @let unit = if bar.stars == 1 { "star" } else { "stars" };
                        li aria-label={ (bar.stars) " " (unit) ": " (bar.count) } {
                            span { (bar.stars) " ★" }
                            span class="reviews-bars__track" {
                                span class="reviews-bars__fill"
                                    style={ "width: " ((bar.share * 100.0).round() as u64) "%" } {}
                            }
                            span { (bar.count) }
                        }
                    }
                }
            }
            div class="reviews-summary__write" {
                bd-review-writer data-write-url="/reviews/write" data-sign-in-href="/my-account?next=%2Freviews" {
                    script type="application/json" { (json!({ "signedIn": wall.signed_in })) }
                }
            }
        }
    }
}

/// A link per platform, when the reviews come from more than one.
fn filter(wall: &Wall<'_>) -> Html {
    html! {
        @if wall.sources.len() > 1 {
            nav aria-label="Platform" {
                ul class="reviews-filter" {
                    li { a href="/reviews" aria-current=(wall.source.is_none()) { "All" } }
                    @for source in wall.sources {
                        li {
                            a href={ "/reviews?source=" (source) } aria-current=(wall.source == Some(source)) {
                                (reviews::source_label(source))
                            }
                        }
                    }
                }
            }
        }
    }
}

fn card(review: &Review, index: usize) -> Html {
    let platform = reviews::platform_name(review.source.as_deref());
    let verified = review.verified == Some(true);
    let photos = review.photos.iter().flatten();
    let photos: Vec<_> = photos.filter_map(|p| reviews::web_url(Some(p))).collect();
    html! {
        li class="review-card" id={ "review-" (index) } {
            div class="review-card__head" {
                @if let Some(photo) = reviews::web_url(review.reviewer_image_url.as_deref()) {
                    img class="review-card__avatar" src=(photo) alt="" loading="lazy" referrerpolicy="no-referrer";
                } @else {
                    span class="review-card__avatar" aria-hidden="true" { (reviews::initial(review)) }
                }
                div {
                    p class="review-card__name" { (reviews::reviewer_name(review)) }
                    p class="review-card__meta" {
                        span class="review-stars" role="img" aria-label={ (review.rating.round()) " out of 5" } {
                            (reviews::stars(Some(review.rating)))
                        }
                        " · " (dates::short(review.time_created.as_deref()))
                    }
                }
            }
            p class="review-card__text" { (review.text.as_deref().unwrap_or_default()) }
            @if !photos.is_empty() {
                ul class="review-card__photos" aria-label="Photos from the reviewer" {
                    @for photo in &photos { li { img src=(photo) alt="" loading="lazy" referrerpolicy="no-referrer"; } }
                }
            }
            @if platform.is_some() || verified {
                p class="review-card__foot" {
                    @if let Some(platform) = platform { span class="review-card__platform" { (platform) } " " }
                    @if verified { span class="review-card__verified" { "✓ Verified" } " " }
                    @if let (Some(platform), Some(url)) = (platform, reviews::link(review)) {
                        a class="review-card__link" href=(url) target="_blank" rel="noopener noreferrer" {
                            "Read on " (platform)
                        }
                    }
                }
            }
        }
    }
}
