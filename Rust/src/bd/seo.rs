//! A page's SEO settings from BD, as tags for its `<head>`.
//!
//! Three rules, the same as the SDK's `seo-core`: Open Graph falls back to
//! the page's own title and description, a relative canonical is dropped
//! unless there's an address to complete it (a wrong one is worse than none),
//! and `robots` is always written, since leaving it out means "index".

use std::sync::LazyLock;

use maud::{Html, html};
use regex::Regex;
use serde_json::Value;

use crate::util::filled;

static ABSOLUTE: LazyLock<Option<Regex>> =
    LazyLock::new(|| Regex::new(r"(?i)^([a-z][a-z0-9+.-]*:|//)").ok());

fn absolute(url: &str, base: Option<&str>) -> Option<String> {
    if ABSOLUTE.as_ref().is_some_and(|re| re.is_match(url)) {
        return Some(url.to_owned());
    }
    let base = filled(base)?;
    let slash = if url.starts_with('/') { "" } else { "/" };
    Some(format!("{}{slash}{url}", base.trim_end_matches('/')))
}

/// The tags for the bundle's `seo`, `<title>` included. `title` is the page's
/// own, for when none is set; `base` is this site's address.
pub fn head(seo: &Value, title: &str, base: Option<&str>) -> Html {
    let text = |key: &str| filled(seo.get(key).and_then(Value::as_str));
    let url = |key: &str| text(key).and_then(|u| absolute(&u, base));
    let title = text("seoTitle").unwrap_or_else(|| title.to_owned());
    let description = text("seoDescription");
    let canonical = url("canonicalUrl");
    let image = url("ogImageUrl");
    let og_title = text("ogTitle").unwrap_or_else(|| title.clone());
    let og_description = text("ogDescription").or_else(|| description.clone());
    let list = |key: &str| seo.get(key).and_then(Value::as_array).into_iter().flatten();
    let keywords: Vec<_> = list("keywords").filter_map(Value::as_str).collect();
    let hidden = seo.get("noIndex").and_then(Value::as_bool) == Some(true);
    let card = text("twitterCard").unwrap_or_else(|| "summary_large_image".to_owned());
    let languages = seo.get("hreflang").and_then(Value::as_object);
    html! {
        title { (title) }
        @if let Some(text) = &description { meta name="description" content=(text); }
        @if !keywords.is_empty() { meta name="keywords" content=(keywords.join(", ")); }
        meta name="robots" content=(if hidden { "noindex, nofollow" } else { "index, follow" });
        meta property="og:title" content=(og_title);
        @if let Some(text) = &og_description { meta property="og:description" content=(text); }
        @if let Some(url) = &image { meta property="og:image" content=(url); }
        @if let Some(url) = &canonical { meta property="og:url" content=(url); }
        meta property="og:type" content="website";
        meta name="twitter:card" content=(card);
        meta name="twitter:title" content=(og_title);
        @if let Some(text) = &og_description { meta name="twitter:description" content=(text); }
        @if let Some(url) = &image { meta name="twitter:image" content=(url); }
        @if let Some(url) = &canonical { link rel="canonical" href=(url); }
        @for (language, value) in languages.into_iter().flatten() {
            @if let Some(url) = filled(value.as_str()).and_then(|u| absolute(&u, base)) {
                link rel="alternate" hreflang=(language) href=(url);
            }
        }
        @for node in list("jsonldNodes") {
            script type="application/ld+json" { (node) }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn writes_the_tags_and_escapes_them() {
        let seo = json!({
            "seoTitle": "Pipes & \"more\"", "seoDescription": "Fixed <fast>",
            "canonicalUrl": "/home", "noIndex": true, "keywords": ["a", 1, "b"],
            "hreflang": {"es": "https://x.example/es"},
            "jsonldNodes": [{"name": "</script><script>alert(1)"}],
        });
        let out = head(&seo, "Home", Some("https://x.example/")).into_string();
        for part in [
            "<title>Pipes &amp; &quot;more&quot;</title>",
            r#"<meta name="description" content="Fixed &lt;fast&gt;">"#,
            r#"<meta name="keywords" content="a, b">"#,
            r#"<meta name="robots" content="noindex, nofollow">"#,
            r#"<meta property="og:title" content="Pipes &amp; &quot;more&quot;">"#,
            r#"<link rel="canonical" href="https://x.example/home">"#,
            r#"hreflang="es""#,
            r"\u003c/script\u003e\u003cscript\u003ealert(1)",
        ] {
            assert!(out.contains(part), "{part} is missing from {out}");
        }
        assert!(!head(&seo, "Home", None).into_string().contains("canonical"));
        let empty = head(&Value::Null, "Home & more", None).into_string();
        assert!(empty.contains(r#"content="index, follow""#));
        assert!(empty.contains("<title>Home &amp; more</title>"));
    }
}
