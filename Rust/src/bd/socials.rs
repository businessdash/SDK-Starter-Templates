//! Social links from what an org typed: `https://instagram.com/acme`, `acme`,
//! `@acme` and `instagram.com/acme` are all the same profile.

use serde_json::Value;

use super::social_platforms_generated::{SOCIAL_PLATFORMS, SocialPlatform};

#[derive(Clone, Debug, PartialEq)]
pub struct SocialProfile {
    pub key: &'static str,
    pub label: &'static str,
    /// A simple-icons name, for platforms that have one.
    pub icon_slug: Option<&'static str>,
    pub url: String,
}

/// One stored value as a link: anything already absolute stays as it is, a
/// known platform prefixes the handle, and the rest is a bare domain.
pub fn href(value: &str, platform: &SocialPlatform) -> String {
    let value = value.trim();
    let lower = value.to_lowercase();
    let absolute = ["http://", "https://", "mailto:", "tel:"]
        .iter()
        .any(|scheme| lower.starts_with(scheme));
    if absolute {
        return value.to_owned();
    }
    match platform.href_prefix {
        Some(prefix) => format!("{prefix}{}", value.strip_prefix('@').unwrap_or(value)),
        None => format!("https://{}", value.trim_start_matches('/')),
    }
}

/// A company profile's `socials` as links, in the platform table's order so
/// the row doesn't shuffle. Blank values and unknown platforms are dropped.
pub fn resolve(socials: Option<&Value>) -> Vec<SocialProfile> {
    let Some(socials) = socials.and_then(Value::as_object) else {
        return Vec::new();
    };
    SOCIAL_PLATFORMS
        .iter()
        .filter_map(|platform| {
            // Stored keys come as `twitterX`, `twitterx` or `TWITTERX`.
            let value = socials
                .iter()
                .filter(|(key, _)| key.eq_ignore_ascii_case(platform.key))
                .filter_map(|(_, value)| value.as_str())
                .find(|value| !value.trim().is_empty())?;
            Some(SocialProfile {
                key: platform.key,
                label: platform.label,
                icon_slug: platform.icon_slug,
                url: href(value, platform),
            })
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn handles_become_links_in_the_tables_order() {
        let found = resolve(Some(&json!({
            "TWITTERX": "@acme", "meta": "https://facebook.com/acme",
            "instagram": " acme ", "myspace": "acme", "youtube": "",
        })));
        let urls: Vec<_> = found.iter().map(|p| p.url.as_str()).collect();
        assert_eq!(
            urls,
            [
                "https://facebook.com/acme",
                "https://instagram.com/acme",
                "https://x.com/acme"
            ]
        );
        assert!(resolve(None).is_empty());
        assert!(resolve(Some(&json!(["acme"]))).is_empty());
    }
}
