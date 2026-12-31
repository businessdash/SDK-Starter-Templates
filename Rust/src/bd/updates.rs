//! The business's updates: the posts on its Google Business Profile and any
//! written in the dashboard. They come with the home page's bundle, as
//! `updates.items`, newest first:
//! `{ id, kind, title, body, link, imageUrl, images, postedAt, startsAt, endsAt }`.
//! `kind` is `update`, `offer` or `event`.
//!
//! Everything in one was typed by someone, so the page prints it as text and
//! only keeps a link or picture that can't run script.

use serde_json::Value;

use super::reviews::web_url;
use crate::dates;
use crate::web::{safe_path, text};

/// One update, worked out for the page.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct Update {
    pub title: Option<String>,
    /// "Offer" or "Event". A plain update has none.
    pub kind: Option<String>,
    /// When it was posted: "Dec 1, 2026".
    pub posted: Option<String>,
    /// The days an offer or event runs.
    pub runs: Option<String>,
    pub body: String,
    /// An http(s) address.
    pub image: Option<String>,
    pub link: Option<Link>,
}

#[derive(Clone, Debug, PartialEq)]
pub enum Link {
    /// Another site, opened in a new tab.
    Web(String),
    /// A page on this site.
    Here(String),
}

/// The bundle's updates, in BD's order. One with no words is left out.
pub fn list(bundle: &Value) -> Vec<Update> {
    let items = bundle.pointer("/updates/items").and_then(Value::as_array);
    items.into_iter().flatten().filter_map(update).collect()
}

fn update(item: &Value) -> Option<Update> {
    let body = text(item, "/body")?;
    let images = item.get("images").and_then(Value::as_array);
    let pictures = images.into_iter().flatten().filter_map(Value::as_str);
    let image = text(item, "/imageUrl")
        .into_iter()
        .chain(pictures)
        .find_map(|url| web_url(Some(url.trim())));
    Some(Update {
        title: text(item, "/title").map(str::to_owned),
        kind: kind(text(item, "/kind")),
        posted: date(text(item, "/postedAt")),
        runs: runs(text(item, "/startsAt"), text(item, "/endsAt")),
        body: body.to_owned(),
        image: image.map(str::to_owned),
        link: text(item, "/link").and_then(link),
    })
}

/// "offer" as "Offer". A plain update needs no label on a page of updates.
pub fn kind(kind: Option<&str>) -> Option<String> {
    let kind = kind?.trim();
    if kind.is_empty() || kind.eq_ignore_ascii_case("update") {
        return None;
    }
    let mut letters = kind.chars();
    let first = letters.next()?.to_uppercase();
    Some(first.chain(letters.flat_map(char::to_lowercase)).collect())
}

fn date(raw: Option<&str>) -> Option<String> {
    Some(dates::short(raw)).filter(|d| !d.is_empty())
}

/// "Dec 1, 2026 to Dec 24, 2026", "From Dec 1, 2026" or "Until Dec 24, 2026".
pub fn runs(starts: Option<&str>, ends: Option<&str>) -> Option<String> {
    match (date(starts), date(ends)) {
        (Some(start), Some(end)) if start == end => Some(start),
        (Some(start), Some(end)) => Some(format!("{start} to {end}")),
        (Some(start), None) => Some(format!("From {start}")),
        (None, Some(end)) => Some(format!("Until {end}")),
        (None, None) => None,
    }
}

/// An http(s) address or a path on this site. Never `javascript:` or the like.
pub fn link(raw: &str) -> Option<Link> {
    let raw = raw.trim();
    if let Some(url) = web_url(Some(raw)) {
        return Some(Link::Web(url.to_owned()));
    }
    safe_path(Some(raw)).map(|path| Link::Here(path.to_owned()))
}

#[cfg(test)]
mod tests {
    use serde_json::json;

    use super::*;

    #[test]
    fn reads_the_bundle() {
        let bundle = json!({ "updates": { "items": [
            {
                "id": "1", "kind": "offer", "title": "Half off", "body": "This week.",
                "link": "https://g.page/x", "imageUrl": null,
                "images": ["javascript:alert(1)", "https://img.example/a.jpg"],
                "postedAt": "2026-12-01T10:00:00.000Z",
                "startsAt": "2026-12-01T00:00:00.000Z", "endsAt": "2026-12-24T00:00:00.000Z",
            },
            { "id": "2", "kind": "update", "title": null, "body": "Open late.", "link": "/store" },
            { "id": "3", "kind": "event", "body": "   " },
        ] } });
        let updates = list(&bundle);
        assert_eq!(updates.len(), 2);
        let offer = updates.first().cloned().unwrap_or_default();
        assert_eq!(offer.kind.as_deref(), Some("Offer"));
        assert_eq!(offer.posted.as_deref(), Some("Dec 1, 2026"));
        assert_eq!(offer.runs.as_deref(), Some("Dec 1, 2026 to Dec 24, 2026"));
        assert_eq!(offer.image.as_deref(), Some("https://img.example/a.jpg"));
        assert_eq!(offer.link, Some(Link::Web("https://g.page/x".to_owned())));
        let plain = updates.get(1).cloned().unwrap_or_default();
        assert_eq!((plain.title, plain.kind), (None, None));
        assert_eq!(plain.link, Some(Link::Here("/store".to_owned())));
        assert!(list(&json!(null)).is_empty());
        assert!(list(&json!({ "updates": null })).is_empty());
    }

    #[test]
    fn keeps_only_safe_links_and_real_dates() {
        for bad in [
            "javascript:alert(1)",
            "//evil.example",
            "data:text/html,x",
            " ",
        ] {
            assert_eq!(link(bad), None, "{bad}");
        }
        assert_eq!(kind(Some("EVENT")).as_deref(), Some("Event"));
        assert_eq!(kind(Some(" Update ")), None);
        assert_eq!(
            runs(Some("2026-12-05"), None).as_deref(),
            Some("From Dec 5, 2026")
        );
        assert_eq!(
            runs(None, Some("2026-12-05")).as_deref(),
            Some("Until Dec 5, 2026")
        );
        assert_eq!(
            runs(Some("2026-12-05T09:00:00Z"), Some("2026-12-05T17:00:00Z")).as_deref(),
            Some("Dec 5, 2026")
        );
        assert_eq!(runs(Some("soon"), None), None);
    }
}
