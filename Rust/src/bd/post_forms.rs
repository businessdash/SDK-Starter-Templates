//! A post cut at its forms: `splitPostForms` from the JavaScript SDK, for HTML
//! that `post_html::safe` rebuilt (so it's well nested, with double quotes).
//!
//! A form in a post is only a marker, `<div class="bd-form-embed bd-form--SLUG">`
//! with a link in it. The blog page draws the form in its place. One inside a
//! quote or a list stays the link it is there, because cutting the post in the
//! middle of one would break it. `tests/post_forms_parity.rs` replays the
//! SDK's answers.

use std::sync::LazyLock;

use regex::Regex;
use serde::Serialize;

/// The post's HTML between its forms, and the forms, in order.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
#[serde(tag = "kind", rename_all = "lowercase")]
pub enum PostPart {
    Html {
        html: String,
    },
    Form {
        /// What `/forms/<slug>` takes.
        slug: String,
        name: String,
        /// A page where the form can be filled in, when it's on the web.
        url: Option<String>,
    },
}

const VOID: [&str; 6] = ["br", "hr", "img", "input", "source", "wbr"];

struct Patterns {
    tag: Regex,
    link: Regex,
    any_tag: Regex,
    web: Regex,
}

/// Fixed patterns. Without them `split` gives the post back whole.
static PATTERNS: LazyLock<Option<Patterns>> = LazyLock::new(|| {
    Some(Patterns {
        tag: Regex::new(r#"(?i)<(/?)([a-z][a-z0-9]*)(?-u:\b)((?:[^>"']|"[^"]*"|'[^']*')*)>"#)
            .ok()?,
        link: Regex::new(r#"(?i)<a(?-u:\b)((?:[^>"']|"[^"]*"|'[^']*')*)>"#).ok()?,
        any_tag: Regex::new(r"<[^>]*>").ok()?,
        web: Regex::new(r"(?i)^https?://").ok()?,
    })
});

/// The entities `post_html::safe` writes, and the common ones it keeps.
fn decode(value: &str) -> String {
    value
        .replace("&nbsp;", " ")
        .replace("&lt;", "<")
        .replace("&gt;", ">")
        .replace("&quot;", "\"")
        .replace("&#39;", "'")
        .replace("&#039;", "'")
        .replace("&apos;", "'")
        .replace("&amp;", "&")
}

/// One attribute's value, decoded, or "".
fn attribute(attributes: &str, name: &str) -> String {
    let pattern = format!(r#"(?i)(?:^|\s){name}\s*=\s*(?:"([^"]*)"|'([^']*)')"#);
    let Ok(pattern) = Regex::new(&pattern) else {
        return String::new();
    };
    let found = pattern.captures(attributes);
    let value = found.and_then(|c| c.get(1).or_else(|| c.get(2)));
    decode(value.map_or("", |v| v.as_str()))
}

/// `%XX` decoded, as `decodeURIComponent` does. None when it isn't valid.
fn percent_decoded(text: &str) -> Option<String> {
    let mut bytes = Vec::with_capacity(text.len());
    let mut rest = text.as_bytes().iter();
    while let Some(&byte) = rest.next() {
        if byte != b'%' {
            bytes.push(byte);
            continue;
        }
        let high = char::from(*rest.next()?).to_digit(16)?;
        let low = char::from(*rest.next()?).to_digit(16)?;
        bytes.push(u8::try_from(high * 16 + low).ok()?);
    }
    String::from_utf8(bytes).ok()
}

/// The form a `<div>` stands for, from its attributes and what's inside it.
fn read(patterns: &Patterns, attributes: &str, inner: &str) -> Option<PostPart> {
    let classes = attribute(attributes, "class");
    let classes: Vec<&str> = classes.split_whitespace().collect();
    if !classes.contains(&"bd-form-embed") {
        return None;
    }
    let slug = classes
        .iter()
        .find_map(|class| class.strip_prefix("bd-form--"))
        .and_then(percent_decoded)
        .filter(|slug| !slug.is_empty())?;
    let link = patterns.link.captures(inner);
    let href = link.and_then(|l| Some(attribute(l.get(1)?.as_str(), "href")));
    let text = decode(&patterns.any_tag.replace_all(inner, ""));
    Some(PostPart::Form {
        slug,
        name: text.split_whitespace().collect::<Vec<_>>().join(" "),
        url: href.filter(|url| patterns.web.is_match(url)),
    })
}

/// The post as the HTML between its forms, and the forms, in order. Give it
/// HTML that `post_html::safe` made.
pub fn split(html: &str) -> Vec<PostPart> {
    let Some(patterns) = PATTERNS.as_ref() else {
        return vec![PostPart::Html {
            html: html.to_owned(),
        }];
    };
    let mut parts = Vec::new();
    let push = |parts: &mut Vec<PostPart>, piece: &str| {
        if !piece.trim().is_empty() {
            parts.push(PostPart::Html {
                html: piece.to_owned(),
            });
        }
    };
    let piece = |from: usize, to: usize| html.get(from..to).unwrap_or_default();
    let mut from = 0;
    let mut depth: usize = 0;
    // Where the open `<div>` starts, where its inside starts, its attributes.
    let mut open: Option<(usize, usize, &str)> = None;
    for found in patterns.tag.captures_iter(html) {
        let (Some(whole), Some(name)) = (found.get(0), found.get(2)) else {
            continue;
        };
        let name = name.as_str().to_ascii_lowercase();
        if VOID.contains(&name.as_str()) {
            continue;
        }
        let closing = found.get(1).is_some_and(|slash| !slash.is_empty());
        if !closing {
            if depth == 0 && name == "div" {
                let attributes = found.get(3).map_or("", |a| a.as_str());
                open = Some((whole.start(), whole.end(), attributes));
            }
            depth += 1;
            continue;
        }
        depth = depth.saturating_sub(1);
        if depth > 0 {
            continue;
        }
        let Some((start, inner, attributes)) = open.take() else {
            continue;
        };
        if let Some(form) = read(patterns, attributes, piece(inner, whole.start())) {
            push(&mut parts, piece(from, start));
            parts.push(form);
            from = whole.end();
        }
    }
    push(&mut parts, piece(from, html.len()));
    parts
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn patterns_compile() {
        assert!(PATTERNS.is_some());
    }

    #[test]
    fn a_bad_escape_is_no_slug() {
        assert_eq!(percent_decoded("caf%C3%A9").as_deref(), Some("café"));
        assert_eq!(percent_decoded("50%"), None);
        assert_eq!(percent_decoded("%ZZ"), None);
        assert_eq!(percent_decoded("%C3"), None);
        let marker =
            r#"<div class="bd-form-embed bd-form--50%"><a href="https://x.test/f">Go</a></div>"#;
        assert_eq!(
            split(marker),
            vec![PostPart::Html {
                html: marker.to_owned()
            }]
        );
    }
}
