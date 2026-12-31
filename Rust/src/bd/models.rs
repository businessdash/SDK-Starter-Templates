//! What BD sends back. Nearly every field is optional on purpose: the answers
//! gain fields release by release, and a site shouldn't break when one does.

use std::collections::BTreeMap;

use serde::{Deserialize, Serialize};
use serde_json::Value;

/// BD's lists all arrive as `{ items }`.
#[derive(Clone, Debug, Deserialize)]
pub struct Items<T> {
    pub items: Vec<T>,
}

/// A product card. The names are BD's: a product can have variants, so the
/// price is `cheapestPriceCents`, and a card carries no currency.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Product {
    pub id: String,
    pub name: String,
    pub description: Option<String>,
    /// Whole cents.
    pub cheapest_price_cents: Option<i64>,
    pub compare_price_cents: Option<i64>,
    pub cover_image: Option<String>,
    pub avg_rating: Option<f64>,
    pub review_count: Option<i64>,
    pub has_multiple_variants: Option<bool>,
    pub is_on_sale: Option<bool>,
    pub is_new: Option<bool>,
    pub is_best_seller: Option<bool>,
    pub is_low_stock: Option<bool>,
}

/// The shop's list with what its filters need.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ProductGrid {
    pub items: Vec<Product>,
    pub category_counts: Option<Vec<CategoryCount>>,
    pub price_range: Option<PriceRange>,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct CategoryCount {
    pub category_id: String,
    pub count: Option<i64>,
}

/// In **dollars**, unlike the products' own prices.
#[derive(Clone, Copy, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PriceRange {
    pub min_dollars: f64,
    pub max_dollars: f64,
}

#[derive(Clone, Debug, Deserialize)]
pub struct StoreCategory {
    pub id: String,
    pub name: String,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Cart {
    pub items: Vec<CartItem>,
    /// Already decimal, unlike a product's price.
    pub subtotal: Option<f64>,
    pub currency: Option<String>,
    /// Units across every line.
    pub item_count: Option<i64>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct CartItem {
    pub id: String,
    pub product_name: Option<String>,
    /// The chosen size or color.
    pub variant_title: Option<String>,
    pub quantity: i64,
    /// Already decimal.
    pub unit_price: Option<f64>,
}

#[derive(Clone, Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct CartAdd {
    pub product_id: String,
    pub quantity: i64,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub variant_id: Option<String>,
    /// The shopper's picks: `{"Size": "42"}`.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub options: Option<BTreeMap<String, String>>,
}

/// A checkout, read when Stripe sends the shopper back.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct CheckoutStatus {
    pub payment_status: Option<String>,
    pub customer_email: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct BlogPost {
    pub id: String,
    pub slug: String,
    pub title: String,
    pub excerpt: Option<String>,
    /// HTML someone wrote. It only reaches a page through `post_html::safe`.
    pub content: Option<String>,
    pub image_url: Option<String>,
    /// `public`, `followers` or `paid`.
    pub access_level: Option<String>,
    pub published_at: Option<String>,
    pub author_name: Option<String>,
    pub author_avatar_url: Option<String>,
    pub is_pinned: Option<bool>,
    pub tags: Option<Vec<String>>,
    pub likes: Option<i64>,
    pub cta_href: Option<String>,
    pub cta_label: Option<String>,
    pub cta_description: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct BlogList {
    pub items: Vec<BlogPost>,
    /// Where the next page starts: sent back as it came.
    pub next_cursor: Option<Value>,
}

#[derive(Clone, Debug, Deserialize)]
pub struct BlogCategory {
    pub id: String,
    pub name: String,
    pub description: Option<String>,
}

#[derive(Clone, Copy, Debug, Default, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct PostLikes {
    pub liked: bool,
    pub likes_count: i64,
}

/// One post. A paywalled one arrives **cut short**, not missing, so a page
/// that ignores `access` shows a teaser as the article.
#[derive(Clone, Debug, Deserialize)]
pub struct BlogPostDetail {
    pub post: BlogPost,
    #[serde(default)]
    pub access: String,
}

impl BlogPostDetail {
    pub fn is_paywalled(&self) -> bool {
        self.access == "paywall"
    }
}

/// A review of the business. It's `text` and `reviewerName` here, not `body`
/// and `authorName`.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Review {
    pub id: String,
    /// `google`, `yelp`, `housecall_pro` or `other`.
    pub source: Option<String>,
    pub rating: f64,
    pub text: Option<String>,
    pub review_url: Option<String>,
    pub reviewer_name: Option<String>,
    pub reviewer_image_url: Option<String>,
    pub photos: Option<Vec<String>>,
    pub time_created: Option<String>,
    pub verified: Option<bool>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ReviewList {
    pub items: Vec<Review>,
    pub total_count: Option<i64>,
    /// Nothing on the last page.
    pub next_offset: Option<i64>,
}

/// A plan for sale, with every way to pay. All amounts are whole cents.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SubscriptionPlan {
    pub id: String,
    pub name: String,
    pub tagline: Option<String>,
    pub description: Option<String>,
    pub image_url: Option<String>,
    #[serde(default, deserialize_with = "or_default")]
    pub is_featured: bool,
    pub trial_days: Option<i64>,
    #[serde(default, deserialize_with = "or_default")]
    pub features: Vec<PlanFeature>,
    #[serde(default, deserialize_with = "or_default")]
    pub highlights: Vec<String>,
    pub per_unit: Option<PlanUnit>,
    #[serde(default, deserialize_with = "or_default")]
    pub prices: Vec<PlanPrice>,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PlanFeature {
    pub text: String,
    /// Listed on the plan and not available yet.
    #[serde(default, deserialize_with = "or_default")]
    pub coming_soon: bool,
}

/// What a plan charges for each person. `basis` is `each` or `added`.
#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PlanUnit {
    pub name: String,
    pub amount_cents: i64,
    pub minimum: i64,
    pub basis: String,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PlanPrice {
    /// What checkout takes.
    pub id: String,
    pub label: String,
    /// `recurring`, or `one_time` (lifetime).
    pub kind: String,
    pub interval: Option<String>,
    /// 3 with `month` is every 3 months.
    pub interval_count: Option<i64>,
    pub amount_cents: i64,
    pub currency: Option<String>,
    #[serde(default, deserialize_with = "or_default")]
    pub is_default: bool,
    pub promotion: Option<PlanPromotion>,
}

#[derive(Clone, Debug, Deserialize)]
pub struct PlanPromotion {
    pub description: Option<String>,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PlanCheckout {
    pub stripe_url: String,
}

/// Null as nothing: false, or an empty list.
fn or_default<'de, D, T>(from: D) -> Result<T, D::Error>
where
    D: serde::Deserializer<'de>,
    T: Default + Deserialize<'de>,
{
    Ok(Option::deserialize(from)?.unwrap_or_default())
}

/// A row of the org's own database.
#[derive(Clone, Debug, Deserialize)]
pub struct Record {
    pub id: String,
    #[serde(default)]
    pub fields: BTreeMap<String, Value>,
}

impl Record {
    pub fn string(&self, key: &str) -> Option<&str> {
        self.fields.get(key)?.as_str()
    }

    pub fn bool(&self, key: &str) -> Option<bool> {
        self.fields.get(key)?.as_bool()
    }

    /// A link to another record: an object with an `id`, or the id itself.
    pub fn relation_id(&self, key: &str) -> Option<&str> {
        let value = self.fields.get(key)?;
        value.get("id").unwrap_or(value).as_str()
    }
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct RecordList {
    pub records: Vec<Record>,
    pub next_cursor: Option<String>,
}
