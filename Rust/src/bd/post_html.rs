//! HTML someone wrote in BD's editor, made safe to put on a page.
//!
//! BD returns it as it was saved, so anyone who can write a post could put a
//! script on this site. `safe` reads it and writes out only the tags and
//! attributes listed here, each value escaped again; the rest becomes text.
//! The same rules as `safePostHtml` in the other BD starters, and
//! `tests/post_html_parity.rs` replays that one's answers.

use std::sync::LazyLock;

use regex::{Captures, Regex};

const ALLOWED: [&str; 43] = [
    "a",
    "abbr",
    "b",
    "blockquote",
    "br",
    "caption",
    "code",
    "del",
    "div",
    "em",
    "figcaption",
    "figure",
    "h1",
    "h2",
    "h3",
    "h4",
    "h5",
    "h6",
    "hr",
    "i",
    "img",
    "ins",
    "kbd",
    "li",
    "mark",
    "ol",
    "p",
    "pre",
    "s",
    "small",
    "span",
    "strong",
    "sub",
    "sup",
    "table",
    "tbody",
    "td",
    "tfoot",
    "th",
    "thead",
    "tr",
    "u",
    "ul",
];
const VOID: [&str; 3] = ["br", "hr", "img"];
/// Gone with everything inside them, not only the tag.
const DROPPED: [&str; 9] = [
    "script", "style", "iframe", "object", "embed", "template", "noscript", "textarea", "select",
];

fn allowed_attributes(tag: &str) -> &'static [&'static str] {
    match tag {
        "a" => &["href"],
        "img" => &["src", "alt", "width", "height", "loading"],
        "td" => &["colspan", "rowspan"],
        "th" => &["colspan", "rowspan", "scope"],
        "ol" => &["start"],
        _ => &[],
    }
}

struct Patterns {
    tag: Regex,
    attribute: Regex,
    entity: Regex,
    hex: Regex,
    decimal: Regex,
    named: Regex,
    web: Regex,
    scheme: Regex,
    any_tag: Regex,
}

/// Fixed patterns; `patterns_compile` below checks they read. Without them
/// `safe` returns nothing rather than something unchecked.
static PATTERNS: LazyLock<Option<Patterns>> = LazyLock::new(|| {
    Some(Patterns {
        tag: Regex::new(
            r#"^</?([a-zA-Z][a-zA-Z0-9]*)(?-u:\b)((?:[^>"']|"[^"]*"|'[^']*')*)>"#,
        )
        .ok()?,
        attribute: Regex::new(
            r#"([^\t\n\x0B\f\r "'>/=]+)(?:[\t\n\x0B\f\r ]*=[\t\n\x0B\f\r ]*(?:"([^"]*)"|'([^']*)'|([^\t\n\x0B\f\r "'>]+)))?"#,
        )
        .ok()?,
        entity: Regex::new(r"^&(?:[a-zA-Z][a-zA-Z0-9]{1,31};|#[0-9]{1,7};|#x[0-9a-fA-F]{1,6};)")
            .ok()?,
        hex: Regex::new(r"(?i)&#x([0-9a-f]+);?").ok()?,
        decimal: Regex::new(r"&#([0-9]+);?").ok()?,
        named: Regex::new(r"(?i)&(colon|tab|newline|amp);").ok()?,
        web: Regex::new(r"(?i)^(https?:|mailto:|tel:)").ok()?,
        scheme: Regex::new(r"(?i)^[a-z][a-z0-9+.-]*:").ok()?,
        any_tag: Regex::new(r"<[^>]*>").ok()?,
    })
});

pub fn safe(html: Option<&str>) -> String {
    let (Some(patterns), Some(html)) = (PATTERNS.as_ref(), html) else {
        return String::new();
    };
    let mut out = String::new();
    let mut open: Vec<&str> = Vec::new();
    let mut dropping: Option<&str> = None;
    let mut rest = html;
    while let Some(at) = rest.find('<') {
        let (text, from) = rest.split_at(at);
        if dropping.is_none() {
            out.push_str(&patterns.escape(text));
        }
        if let Some(comment) = from.strip_prefix("<!--") {
            rest = comment.split_once("-->").map_or("", |(_, after)| after);
            continue;
        }
        let Some((whole, name, attributes)) = patterns.read_tag(from) else {
            if dropping.is_none() {
                out.push_str("&lt;");
            }
            rest = from.strip_prefix('<').unwrap_or_default();
            continue;
        };
        rest = from.strip_prefix(whole).unwrap_or_default();
        let closing = whole.starts_with("</");
        let known = |list: &[&'static str]| list.iter().copied().find(|t| *t == name);

        if let Some(current) = dropping {
            if closing && name == current {
                dropping = None;
            }
        } else if let Some(tag) = known(&DROPPED) {
            if !closing && !whole.ends_with("/>") {
                dropping = Some(tag);
            }
        } else if let Some(tag) = known(&ALLOWED) {
            if !closing {
                out.push_str(&format!("<{tag}{}>", patterns.attributes(tag, attributes)));
                if !VOID.contains(&tag) {
                    open.push(tag);
                }
            } else if let Some(at) = open.iter().rposition(|t| *t == tag) {
                // Close whatever is still open inside it, so nesting stays whole.
                for tag in open.drain(at..).rev() {
                    out.push_str(&format!("</{tag}>"));
                }
            }
        }
    }
    if dropping.is_none() {
        out.push_str(&patterns.escape(rest));
    }
    for tag in open.iter().rev() {
        out.push_str(&format!("</{tag}>"));
    }
    out
}

/// Minutes to read a post, at 230 words a minute.
pub fn reading_minutes(html: Option<&str>) -> u64 {
    let Some(patterns) = PATTERNS.as_ref() else {
        return 1;
    };
    let text = patterns.any_tag.replace_all(html.unwrap_or_default(), " ");
    let words = text.split_ascii_whitespace().count();
    (words as f64 / 230.0).round().max(1.0) as u64
}

impl Patterns {
    /// The tag at the start of `text`: all of it, its name, its attributes.
    fn read_tag<'t>(&self, text: &'t str) -> Option<(&'t str, String, &'t str)> {
        let found = self.tag.captures(text)?;
        let part = |i| found.get(i).map_or("", |m| m.as_str());
        Some((part(0), part(1).to_ascii_lowercase(), part(2)))
    }

    fn attributes(&self, tag: &str, raw: &str) -> String {
        let mut out = String::new();
        let (mut external, mut lazy) = (false, false);
        for found in self.attribute.captures_iter(raw) {
            let key = found
                .get(1)
                .map(|m| m.as_str().to_lowercase())
                .unwrap_or_default();
            let known = ["title", "id", "class"].contains(&key.as_str())
                || allowed_attributes(tag).contains(&key.as_str());
            if !known {
                continue;
            }
            let mut value = (2..=4)
                .find_map(|i| found.get(i))
                .map_or("", |m| m.as_str());
            if key == "href" || key == "src" {
                let Some(url) = self.safe_url(value) else {
                    continue;
                };
                value = url;
                let lower = url.to_ascii_lowercase();
                external |=
                    key == "href" && (lower.starts_with("http:") || lower.starts_with("https:"));
            }
            lazy |= key == "loading";
            let value = self.escape(value).replace('"', "&quot;");
            out.push_str(&format!(" {key}=\"{value}\""));
        }
        if tag == "a" && external {
            out.push_str(r#" target="_blank" rel="noopener noreferrer nofollow""#);
        }
        if tag == "img" && !lazy {
            out.push_str(r#" loading="lazy""#);
        }
        out
    }

    /// Text for the page. An entity already in it (`&amp;`) stays one.
    fn escape(&self, text: &str) -> String {
        let mut out = String::with_capacity(text.len());
        let mut rest = text;
        while let Some(at) = rest.find(['&', '<', '>']) {
            let (before, from) = rest.split_at(at);
            out.push_str(before);
            let mut chars = from.chars();
            match chars.next() {
                Some('<') => out.push_str("&lt;"),
                Some('>') => out.push_str("&gt;"),
                _ if self.entity.is_match(from) => out.push('&'),
                _ => out.push_str("&amp;"),
            }
            rest = chars.as_str();
        }
        out.push_str(rest);
        out
    }

    /// http(s), mailto, tel, a path on this site, or a `#part`.
    fn safe_url<'t>(&self, raw: &'t str) -> Option<&'t str> {
        // Browsers skip spaces and control characters inside a scheme
        // ("java\nscript:"), so they go before the check.
        let bare: String = self
            .decoded(raw)
            .chars()
            .filter(|c| *c > ' ' && !('\u{7f}'..='\u{9f}').contains(c))
            .collect();
        if !self.web.is_match(&bare) && (self.scheme.is_match(&bare) || bare.starts_with("//")) {
            return None;
        }
        Some(raw.trim_matches([' ', '\t', '\n', '\r', '\0', '\u{b}']))
    }

    fn decoded(&self, text: &str) -> String {
        let character = |radix: u32| {
            move |found: &Captures<'_>| {
                let digits = found.get(1).map_or("", |m| m.as_str());
                u32::from_str_radix(digits, radix)
                    .ok()
                    .filter(|n| *n > 0)
                    .and_then(char::from_u32)
                    .unwrap_or('\u{fffd}')
                    .to_string()
            }
        };
        let text = self.hex.replace_all(text, character(16));
        let text = self.decimal.replace_all(&text, character(10));
        self.named
            .replace_all(&text, |found: &Captures<'_>| {
                let name = found.get(1).map_or("", |m| m.as_str());
                match name.to_ascii_lowercase().as_str() {
                    "colon" => ":",
                    "tab" => "\t",
                    "newline" => "\n",
                    _ => "&",
                }
            })
            .into_owned()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn patterns_compile() {
        assert!(PATTERNS.is_some());
    }

    #[test]
    fn reading_time_counts_words_not_tags() {
        let long = format!("<p>{}</p>", "word ".repeat(700));
        assert_eq!(reading_minutes(Some(&long)), 3);
        assert_eq!(reading_minutes(None), 1);
    }

    #[test]
    fn hostile_html_stays_text() {
        let out = safe(Some(
            r#"<a href="java&#10;script:alert(1)" onclick="x">a</a><img src=x onerror=alert(1)><svg onload=1>é<b"#,
        ));
        assert_eq!(out, r#"<a>a</a><img src="x" loading="lazy">é&lt;b"#);
        assert_eq!(safe(Some("<script>x")), "");
    }
}
