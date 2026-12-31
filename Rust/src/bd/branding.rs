//! The business's name and logos, as the dashboard has them:
//! `{ orgName, siteName, logoUrl, faviconUrl, orgIcon, companyLogoUrl, … }`.
//!
//! Read through the cache under `bd:marketing`, so a logo changed in the
//! dashboard shows here within BD_CACHE_TTL seconds, with no deploy.
//! `views::layout::logo` draws one.

use serde_json::Value;

use super::endpoints_generated::Customer;
use crate::app::Site;
use crate::web::text;

tokio::task_local! {
    /// The logos `web::with_branding` read before this page was drawn.
    static BRANDING: Value;
}

impl Site {
    /// The logos, or null when BD can't say. Only an answer is kept, so the
    /// next page asks again after a failure.
    pub async fn branding(&self) -> Value {
        let load = async {
            let bd = self.bd()?;
            bd.api(Customer::default()).site().branding().await
        };
        let found = self
            .cache
            .fetch("branding", &["bd:marketing"], Value::Null, load);
        found.await
    }
}

/// Runs `page` with these logos to draw.
pub async fn drawn_with<F: Future>(branding: Value, page: F) -> F::Output {
    BRANDING.scope(branding, page).await
}

/// What `with` makes of the logos read for this page. `None` when none were
/// read, as for a page drawn outside a request.
pub fn current<T>(with: impl FnOnce(&Value) -> Option<T>) -> Option<T> {
    BRANDING.try_with(with).ok().flatten()
}

/// Which logos stand in for one that isn't set, nearest first.
fn order(kind: &str) -> &'static [&'static str] {
    match kind {
        "app" => &["orgIcon", "faviconUrl", "companyLogoUrl", "logoUrl"],
        "website" => &["logoUrl", "companyLogoUrl", "orgIcon"],
        _ => &["companyLogoUrl", "logoUrl", "orgIcon"],
    }
}

/// Where a logo is, or the nearest thing to it when that one isn't set.
///
/// `app` is the square one (Settings → Organization), `company` the company
/// profile's, `website` this site's. Only https: a logo shouldn't be
/// changeable on the way.
pub fn logo_url<'b>(branding: &'b Value, kind: &str) -> Option<&'b str> {
    order(kind)
        .iter()
        .filter_map(|field| branding.get(field)?.as_str())
        .find(|url| is_https(url))
}

fn is_https(url: &str) -> bool {
    let Some((scheme, rest)) = url.split_once("://") else {
        return false;
    };
    let host = rest.split('/').next().unwrap_or_default();
    scheme.eq_ignore_ascii_case("https")
        && !host.is_empty()
        && !url.chars().any(|c| c.is_whitespace() || c.is_control())
}

/// The business's name, for screen readers.
pub fn logo_name(branding: &Value) -> &str {
    let named = ["/orgName", "/siteName"];
    named
        .iter()
        .find_map(|at| text(branding, at))
        .unwrap_or("Logo")
}

#[cfg(test)]
mod tests {
    use serde_json::json;

    use super::*;

    #[test]
    fn a_logo_falls_back_to_the_nearest_one() {
        let branding = json!({
            "orgIcon": "https://f.test/square.png",
            "companyLogoUrl": "https://f.test/wide.png",
            "logoUrl": "http://f.test/plain.png",
        });
        assert_eq!(
            logo_url(&branding, "app"),
            Some("https://f.test/square.png")
        );
        assert_eq!(
            logo_url(&branding, "company"),
            Some("https://f.test/wide.png")
        );
        assert_eq!(
            logo_url(&branding, "website"),
            Some("https://f.test/wide.png")
        );
        assert_eq!(
            logo_url(&branding, "anything"),
            Some("https://f.test/wide.png")
        );
        let site_only = json!({ "logoUrl": "https://f.test/site.png", "companyLogoUrl": 3 });
        assert_eq!(
            logo_url(&site_only, "company"),
            Some("https://f.test/site.png")
        );
        assert_eq!(logo_url(&json!({}), "app"), None);
        assert_eq!(logo_url(&Value::Null, "app"), None);
    }

    #[test]
    fn only_https_counts() {
        for bad in [
            "http://f.test/a.png",
            "javascript:alert(1)",
            "https://",
            "https:///a.png",
            "//f.test/a.png",
            "/a.png",
            "https://f.test/a b.png",
            " https://f.test/a.png",
        ] {
            assert_eq!(logo_url(&json!({ "orgIcon": bad }), "app"), None, "{bad}");
        }
        let upper = json!({ "orgIcon": "HTTPS://F.test/a.png" });
        assert_eq!(logo_url(&upper, "app"), Some("HTTPS://F.test/a.png"));
    }

    #[test]
    fn the_name_is_the_business_then_the_site() {
        assert_eq!(
            logo_name(&json!({ "orgName": "Acme", "siteName": "Shop" })),
            "Acme"
        );
        assert_eq!(
            logo_name(&json!({ "orgName": " ", "siteName": "Shop" })),
            "Shop"
        );
        assert_eq!(logo_name(&Value::Null), "Logo");
    }
}
