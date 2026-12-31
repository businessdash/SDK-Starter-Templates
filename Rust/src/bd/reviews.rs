//! The business's reviews: the rating with its bars, what each platform is
//! called, which links are safe to open, and what a written review must be.
//! The same rules as `reviews.ts` in the other BD starters.

use serde::Serialize;
use serde_json::Value;

use super::models::Review;
use crate::util::filled;

pub const PAGE_SIZE: usize = 10;

#[derive(Clone, Debug, PartialEq)]
pub struct Bar {
    pub stars: usize,
    pub count: u64,
    /// This star's part of all the reviews counted, 0 to 1.
    pub share: f64,
}

#[derive(Clone, Debug, PartialEq)]
pub struct Summary {
    pub average: Option<f64>,
    pub total: u64,
    /// Five stars down to one.
    pub bars: Vec<Bar>,
}

/// The average, the count and the bars, from the marketing bundle's `reviews`.
pub fn summarize(totals: Option<&Value>, fallback_total: u64) -> Summary {
    let number = |v: &Value, key: &str| v.get(key).and_then(Value::as_f64);
    let mut by_stars = [0u64; 5];
    let counts = totals.and_then(|t| t.get("counts")?.as_array());
    for row in counts.into_iter().flatten() {
        let (Some(stars), Some(count)) = (number(row, "rating"), number(row, "count")) else {
            continue;
        };
        if stars.fract() == 0.0
            && (1.0..=5.0).contains(&stars)
            && count > 0.0
            && let Some(slot) = by_stars.get_mut(stars as usize - 1)
        {
            *slot = slot.saturating_add(count as u64);
        }
    }
    let counted: u64 = by_stars.iter().sum();
    Summary {
        average: totals.and_then(|t| number(t, "rating")),
        total: totals
            .and_then(|t| number(t, "totalCount"))
            .map_or(if counted > 0 { counted } else { fallback_total }, |n| {
                n as u64
            }),
        bars: by_stars
            .iter()
            .enumerate()
            .rev()
            .map(|(i, count)| Bar {
                stars: i + 1,
                count: *count,
                share: if counted > 0 {
                    *count as f64 / counted as f64
                } else {
                    0.0
                },
            })
            .collect(),
    }
}

/// "Google", "Yelp"; nothing for a review added in the dashboard.
pub fn platform_name(source: Option<&str>) -> Option<&'static str> {
    match source? {
        "google" => Some("Google"),
        "yelp" => Some("Yelp"),
        "housecall_pro" => Some("Housecall Pro"),
        _ => None,
    }
}

/// A filter's name: the platform, or "Other".
pub fn source_label(source: &str) -> &'static str {
    platform_name(Some(source)).unwrap_or("Other")
}

/// A `source` BD accepts, or nothing.
pub fn source_param(value: Option<&str>) -> Option<&'static str> {
    ["google", "yelp", "housecall_pro", "other"]
        .into_iter()
        .find(|known| Some(*known) == value)
}

/// The platforms among some reviews, in the order first seen.
pub fn sources_in(reviews: &[Review]) -> Vec<&'static str> {
    let mut seen = Vec::new();
    for review in reviews {
        if let Some(source) = source_param(review.source.as_deref())
            && !seen.contains(&source)
        {
            seen.push(source);
        }
    }
    seen
}

/// The review on its own site: a web address, on a platform we name.
pub fn link(review: &Review) -> Option<&str> {
    platform_name(review.source.as_deref())?;
    web_url(review.review_url.as_deref())
}

/// An http(s) address, or nothing.
pub fn web_url(url: Option<&str>) -> Option<&str> {
    let parsed = reqwest::Url::parse(url?).ok()?;
    let web = matches!(parsed.scheme(), "http" | "https") && parsed.has_host();
    url.filter(|_| web)
}

pub fn reviewer_name(review: &Review) -> String {
    filled(review.reviewer_name.as_deref()).unwrap_or_else(|| "Anonymous".to_owned())
}

/// The first letter of the name, for a review with no photo.
pub fn initial(review: &Review) -> String {
    reviewer_name(review)
        .chars()
        .take(1)
        .flat_map(char::to_uppercase)
        .collect()
}

/// "★★★★☆", to whole stars.
pub fn stars(rating: Option<f64>) -> String {
    // A number that isn't one saturates to 0.
    let full = rating.unwrap_or(0.0).round().clamp(0.0, 5.0) as usize;
    "★".repeat(full) + &"☆".repeat(5 - full)
}

/// What a customer wrote, as BD takes it.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct NewReview {
    pub rating: u8,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub title: Option<String>,
    pub body: String,
    /// The job it's about, one of the customer's own.
    #[serde(rename = "jobId", skip_serializing_if = "Option::is_none")]
    pub job_id: Option<String>,
}

/// A written review, checked, or why it can't go.
pub fn check(input: &Value) -> Result<NewReview, &'static str> {
    let text = |key: &str| filled(input.get(key).and_then(Value::as_str));
    let rating = input
        .get("rating")
        .and_then(Value::as_f64)
        .filter(|r| r.fract() == 0.0 && (1.0..=5.0).contains(r))
        .ok_or("Choose a rating from 1 to 5 stars.")?;
    let body = text("body").ok_or("Write a few words about your experience.")?;
    if body.chars().count() > 5000 {
        return Err("Reviews are up to 5,000 characters.");
    }
    Ok(NewReview {
        rating: rating as u8,
        title: text("title").map(|t| crate::util::clip(&t, 200)),
        body,
        job_id: text("jobId"),
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::dates;
    use serde_json::json;

    #[test]
    fn the_rating_breaks_down_by_stars() {
        let totals = json!({"rating": 4.1, "totalCount": 14, "counts": [
            {"rating": 5, "count": 8}, {"rating": 4, "count": 3}, {"rating": 2, "count": 1},
            {"rating": 1, "count": 2}, {"rating": 9, "count": 5}, {"rating": 1.5, "count": 5},
        ]});
        let summary = summarize(Some(&totals), 0);
        assert_eq!((summary.average, summary.total), (Some(4.1), 14));
        let bars: Vec<_> = summary.bars.iter().map(|b| (b.stars, b.count)).collect();
        assert_eq!(bars, [(5, 8), (4, 3), (3, 0), (2, 1), (1, 2)]);
        let share = summary.bars.first().map(|b| b.share).unwrap_or_default();
        assert!((share - 8.0 / 14.0).abs() < 1e-9);
        let none = summarize(None, 3);
        assert_eq!((none.average, none.total), (None, 3));
        assert!(none.bars.iter().all(|b| b.share == 0.0));
    }

    fn review(source: &str, url: &str, name: &str) -> Review {
        Review {
            source: Some(source.to_owned()),
            review_url: Some(url.to_owned()),
            reviewer_name: Some(name.to_owned()),
            ..Review::default()
        }
    }

    #[test]
    fn links_open_only_on_named_platforms_and_the_web() {
        let google = review("google", "https://maps.google.com/?r=1", "  ");
        assert_eq!(link(&google), Some("https://maps.google.com/?r=1"));
        assert_eq!(link(&review("yelp", "javascript:alert(1)", "")), None);
        assert_eq!(link(&review("yelp", "java\nscript:alert(1)", "")), None);
        assert_eq!(link(&review("other", "https://example.com/r", "")), None);
        assert_eq!(web_url(Some("//example.com/x.jpg")), None);
        assert_eq!(source_label("other"), "Other");
        assert_eq!(source_param(Some("tripadvisor")), None);
        let other = review("other", "", "élodie");
        assert_eq!(
            sources_in(&[google.clone(), other.clone(), google.clone()]),
            ["google", "other"]
        );
        assert_eq!(reviewer_name(&google), "Anonymous");
        assert_eq!(initial(&other), "É");
        assert_eq!(stars(Some(4.1)), "★★★★☆");
        assert_eq!(stars(Some(f64::NAN)), "☆☆☆☆☆");
        assert_eq!(stars(None), "☆☆☆☆☆");
        assert_eq!(dates::short(Some("2026-11-20T15:00:00Z")), "Nov 20, 2026");
        assert_eq!(dates::short(Some("not a date")), "");
    }

    #[test]
    fn a_written_review_is_checked() {
        let refused = |v: Value| check(&v).err().unwrap_or_default();
        let rating = "Choose a rating from 1 to 5 stars.";
        assert_eq!(refused(json!({"rating": 6, "body": "Good"})), rating);
        assert_eq!(refused(json!({"rating": 4.5, "body": "Good"})), rating);
        assert_eq!(refused(json!("no")), rating);
        assert_eq!(
            refused(json!({"rating": 4, "body": "  "})),
            "Write a few words about your experience."
        );
        assert_eq!(
            refused(json!({"rating": 4, "body": "a".repeat(5001)})),
            "Reviews are up to 5,000 characters."
        );
        let good = json!({"rating": 4, "title": " ", "body": " Good fitting. "});
        assert_eq!(
            check(&good),
            Ok(NewReview {
                rating: 4,
                title: None,
                body: "Good fitting.".to_owned(),
                job_id: None,
            })
        );
        let long = json!({"rating": 5, "title": "t".repeat(300), "body": "x"});
        let title = check(&long).ok().and_then(|r| r.title).unwrap_or_default();
        assert_eq!(title.len(), 200);
    }
}
