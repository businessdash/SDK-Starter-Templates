//! The calls behind the site's pages: shop, cart, checkout, blog, reviews,
//! plans, marketing content and the org's own database.
//!
//! Forms and quizzes are in `crate::forms`, which talks to BD itself.

use serde_json::{Value, json};

use super::client::{BdClient, BdError, body, esc};
use super::models::*;

type Answer<T> = Result<T, BdError>;

/// Headers saying who a call is for.
pub fn session_header(token: &str) -> (String, String) {
    ("X-BD-Session-Token".to_owned(), token.to_owned())
}

fn cart_header(visitor: &str) -> [(String, String); 1] {
    [("X-BD-Cart-Visitor".to_owned(), visitor.to_owned())]
}

/// The shop's filters, already checked.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct StoreFilters {
    pub search: Option<String>,
    pub category_id: Option<String>,
    pub min_price_cents: Option<i64>,
    pub max_price_cents: Option<i64>,
    pub min_rating: Option<i64>,
    /// `featured`, `newest`, `price-asc`, `price-desc` or `rating-desc`.
    pub sort: String,
}

impl StoreFilters {
    fn query(&self, limit: usize) -> [(&'static str, Option<String>); 8] {
        let number = |n: Option<i64>| n.map(|n| n.to_string());
        [
            ("meta", Some("1".to_owned())),
            ("search", self.search.clone()),
            ("categoryId", self.category_id.clone()),
            ("minPriceCents", number(self.min_price_cents)),
            ("maxPriceCents", number(self.max_price_cents)),
            ("minRating", number(self.min_rating)),
            ("sort", Some(self.sort.clone())),
            ("limit", Some(limit.to_string())),
        ]
    }

    /// Every filter spelled out, for the cache.
    pub fn cache_key(&self) -> String {
        self.query(0)
            .iter()
            .map(|(_, value)| esc(value.as_deref().unwrap_or_default()))
            .collect::<Vec<_>>()
            .join("|")
    }
}

impl BdClient {
    // Shop

    pub async fn products(&self, limit: usize) -> Answer<Vec<Product>> {
        let query = [("limit", Some(limit.to_string()))];
        let list: Items<Product> = self.get("storefront/products", &query, &[]).await?;
        Ok(list.items)
    }

    /// The shop's list: cards with their flags, and what the filters need.
    pub async fn product_grid(&self, filters: &StoreFilters, limit: usize) -> Answer<ProductGrid> {
        self.get("storefront/products", &filters.query(limit), &[])
            .await
    }

    pub async fn store_categories(&self) -> Answer<Vec<StoreCategory>> {
        let list: Items<StoreCategory> = self.get("storefront/categories", &[], &[]).await?;
        Ok(list.items)
    }

    // A product page's parts stay as BD sent them: the shop's elements in the
    // browser take the same JSON.

    pub async fn product(&self, id: &str) -> Answer<Value> {
        self.get(&format!("storefront/products/{}", esc(id)), &[], &[])
            .await
    }

    /// `{ items, totalCount, avgRating }`.
    pub async fn product_reviews(&self, id: &str, limit: usize) -> Answer<Value> {
        let path = format!("storefront/products/{}/reviews", esc(id));
        self.get(&path, &[("limit", Some(limit.to_string()))], &[])
            .await
    }

    pub async fn product_addons(&self, id: &str) -> Answer<Value> {
        let path = format!("storefront/products/{}/addons", esc(id));
        self.get(&path, &[], &[]).await
    }

    pub async fn related_products(&self, id: &str, limit: usize) -> Answer<Value> {
        let path = format!("storefront/products/{}/related", esc(id));
        self.get(&path, &[("limit", Some(limit.to_string()))], &[])
            .await
    }

    // Cart and checkout

    pub async fn cart(&self, visitor: &str) -> Answer<Cart> {
        self.get("cart", &[], &cart_header(visitor)).await
    }

    pub async fn cart_add(&self, visitor: &str, item: &CartAdd) -> Answer<Cart> {
        self.post("cart/items", item, &cart_header(visitor)).await
    }

    pub async fn cart_clear(&self, visitor: &str) -> Answer<Cart> {
        self.post("cart/clear", &json!({}), &cart_header(visitor))
            .await
    }

    /// Where to send the shopper to pay. BD calls it `stripeUrl`, not `url`.
    pub async fn start_checkout(
        &self,
        visitor: &str,
        success_url: &str,
        cancel_url: &str,
    ) -> Answer<String> {
        let body = json!({ "successUrl": success_url, "cancelUrl": cancel_url });
        let answer: Value = self
            .post("checkout/start", &body, &cart_header(visitor))
            .await?;
        answer
            .get("stripeUrl")
            .and_then(Value::as_str)
            .map(str::to_owned)
            .ok_or_else(|| BdError::Decoding {
                path: "checkout/start".to_owned(),
                problem: "no stripeUrl".to_owned(),
            })
    }

    pub async fn checkout_status(&self, session: &str) -> Answer<CheckoutStatus> {
        self.get(&format!("checkout/{}", esc(session)), &[], &[])
            .await
    }

    // Blog

    pub async fn posts(
        &self,
        limit: usize,
        cursor: Option<&str>,
        category_id: Option<&str>,
    ) -> Answer<BlogList> {
        let query = [
            ("limit", Some(limit.to_string())),
            ("cursor", cursor.map(str::to_owned)),
            ("categoryId", category_id.map(str::to_owned)),
        ];
        self.get("blog/posts", &query, &[]).await
    }

    pub async fn blog_post(&self, slug: &str) -> Answer<BlogPostDetail> {
        self.get(&format!("blog/posts/{}", esc(slug)), &[], &[])
            .await
    }

    pub async fn blog_categories(&self) -> Answer<Vec<BlogCategory>> {
        let list: Items<BlogCategory> = self.get("blog/categories", &[], &[]).await?;
        Ok(list.items)
    }

    pub async fn blog_tags(&self) -> Answer<Vec<String>> {
        let list: Items<String> = self.get("blog/tags", &[], &[]).await?;
        Ok(list.items)
    }

    /// A post's comments, for `<bd-post-comments>`, which knows their shape.
    pub async fn comments(&self, slug: &str, limit: usize) -> Answer<Value> {
        let path = format!("blog/posts/{}/comments", esc(slug));
        self.get(&path, &[("limit", Some(limit.to_string()))], &[])
            .await
    }

    // Liking and commenting are done as the signed-in customer.

    pub async fn like_status(&self, slug: &str, session: Option<&str>) -> Answer<PostLikes> {
        let path = format!("blog/posts/{}/like", esc(slug));
        let headers: Vec<_> = session.map(session_header).into_iter().collect();
        self.get(&path, &[], &headers).await
    }

    pub async fn toggle_like(&self, slug: &str, session: &str) -> Answer<PostLikes> {
        let path = format!("blog/posts/{}/like", esc(slug));
        self.post(&path, &json!({}), &[session_header(session)])
            .await
    }

    /// The comment and the verdict on it: `moderation.isApproved` is false
    /// while it waits for the business.
    pub async fn post_comment(&self, slug: &str, content: &str, session: &str) -> Answer<Value> {
        let path = format!("blog/posts/{}/comments", esc(slug));
        let body = json!({ "content": content });
        self.post(&path, &body, &[session_header(session)]).await
    }

    // Reviews and plans

    /// Reviews of the business, newest first. The average and the stars
    /// breakdown come with the page's marketing bundle.
    pub async fn reviews(
        &self,
        limit: usize,
        offset: usize,
        source: Option<&str>,
    ) -> Answer<ReviewList> {
        let query = [
            ("limit", Some(limit.to_string())),
            ("offset", Some(offset.to_string())),
            ("source", source.map(str::to_owned)),
        ];
        self.get("reviews", &query, &[]).await
    }

    /// Every plan for sale, with all its ways to pay.
    pub async fn subscriptions(&self) -> Answer<Vec<SubscriptionPlan>> {
        let query = [("include", Some("prices".to_owned()))];
        let list: Items<SubscriptionPlan> = self.get("subscriptions", &query, &[]).await?;
        Ok(list.items)
    }

    /// Where the signed-in customer pays for a plan. A plan belongs to a
    /// person, so BD refuses one without their session (401).
    pub async fn start_plan_checkout(
        &self,
        session: &str,
        plan_id: &str,
        price_id: Option<&str>,
        success_url: &str,
        cancel_url: &str,
    ) -> Answer<String> {
        let path = format!("subscriptions/{}/checkout", esc(plan_id));
        let body = body(&[
            ("priceId", price_id),
            ("successUrl", Some(success_url)),
            ("cancelUrl", Some(cancel_url)),
        ]);
        let started: PlanCheckout = self.post(&path, &body, &[session_header(session)]).await?;
        Ok(started.stripe_url)
    }

    /// Add someone to the business's followers.
    pub async fn follow(&self, email: &str, name: Option<&str>) -> Answer<Value> {
        let path = self.site_path("actions/followers.join");
        let payload = body(&[("email", Some(email)), ("name", name)]);
        self.post(&path, &json!({ "payload": payload }), &[]).await
    }

    /// Whether an address follows the business.
    pub async fn follower(&self, email: &str) -> Answer<Value> {
        let path = self.site_path("actions/followers.me");
        self.post(&path, &json!({ "payload": { "email": email } }), &[])
            .await
    }

    // Marketing content

    pub async fn page_bundle(&self, page_key: &str) -> Answer<Value> {
        let path = self.site_path("marketing/bundle");
        self.get(&path, &[("pageKey", Some(page_key.to_owned()))], &[])
            .await
    }

    /// The pages a template makes, one per town or trade.
    pub async fn parallel_variants(&self, key: &str) -> Answer<Value> {
        let path = self.site_path(&format!("parallel-pages/{}/variants", esc(key)));
        self.get(&path, &[], &[]).await
    }

    pub async fn render_parallel_page(&self, key: &str, params: &[(&str, &str)]) -> Answer<Value> {
        let path = self.site_path(&format!("parallel-pages/{}/render", esc(key)));
        let query: Vec<_> = params
            .iter()
            .map(|(name, value)| (*name, Some((*value).to_owned())))
            .collect();
        self.get(&path, &query, &[]).await
    }

    // The org's own database

    pub async fn records(
        &self,
        object: &str,
        limit: usize,
        cursor: Option<&str>,
    ) -> Answer<RecordList> {
        let query = [
            ("object", Some(object.to_owned())),
            ("limit", Some(limit.to_string())),
            ("cursor", cursor.map(str::to_owned)),
        ];
        self.get(&self.site_path("data-model/records"), &query, &[])
            .await
    }

    /// Every record, page by page. Bounded, so a bad cursor can't go round
    /// forever.
    pub async fn all_records(&self, object: &str) -> Answer<Vec<Record>> {
        let mut all = Vec::new();
        let mut cursor: Option<String> = None;
        for _ in 0..50 {
            let page = self.records(object, 200, cursor.as_deref()).await?;
            all.extend(page.records);
            cursor = page.next_cursor;
            if cursor.is_none() {
                break;
            }
        }
        Ok(all)
    }
}
