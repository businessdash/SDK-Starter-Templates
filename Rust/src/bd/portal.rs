//! The signed-in customer's side of BD: their records, their settings, and
//! who they are.
//!
//! The key says which business is asking and the session token says which
//! customer. One doesn't stand in for the other: without the token BD answers
//! as if nobody were signed in.

use std::collections::BTreeMap;

use serde_json::{Map, Value, json};

use super::client::{BdClient, BdError, esc};
use super::resources::session_header;
use super::reviews::NewReview;

type Answer = Result<Value, BdError>;

/// One customer's records with one business.
///
/// `organization_id` picks **whose**. A customer can buy from several
/// businesses on BD, and settings are kept per business: muting one company's
/// marketing email must not mute the others. Build one per company from
/// `other_orgs`.
pub struct Portal<'a> {
    client: &'a BdClient,
    headers: Vec<(String, String)>,
}

impl BdClient {
    pub fn portal(&self, session: &str, organization_id: Option<&str>) -> Portal<'_> {
        // `X-BD-Session-Token` here; `auth/me` takes `x-bd-session`. The wrong
        // one reads as signed out rather than as an error.
        let org = organization_id.map(|id| ("X-BD-Customer-Portal-Org".to_owned(), id.to_owned()));
        Portal {
            client: self,
            headers: std::iter::once(session_header(session))
                .chain(org)
                .collect(),
        }
    }

    /// Who this session belongs to: `{ user, organizationId, … }`, or nothing
    /// when it has ended.
    pub async fn customer(&self, session: &str) -> Option<Value> {
        let headers = [("x-bd-session".to_owned(), session.to_owned())];
        let me: Value = self.get("auth/me", &[], &headers).await.ok()?;
        me.get("user").filter(|user| user.is_object())?;
        Some(me)
    }
}

fn flag(on: bool) -> Option<String> {
    on.then(|| "1".to_owned())
}

impl Portal<'_> {
    async fn read(&self, path: &str, query: &[(&str, Option<String>)]) -> Answer {
        self.client.get(path, query, &self.headers).await
    }

    /// The business's branding and which parts of the portal are on.
    pub async fn context(&self) -> Answer {
        self.read("customer-portal/context", &[]).await
    }

    /// Jobs, quotes, invoices and orders in one answer.
    pub async fn work(&self) -> Answer {
        self.read("customer-portal/work", &[]).await
    }

    pub async fn profile(&self) -> Answer {
        self.read("customer-portal/profile", &[]).await
    }

    /// The other businesses this customer belongs to.
    pub async fn other_orgs(&self) -> Answer {
        self.read("customer-portal/other-orgs", &[]).await
    }

    pub async fn orders(&self, limit: Option<usize>) -> Answer {
        let query = [("limit", limit.map(|n| n.to_string()))];
        self.read("customer-portal/orders", &query).await
    }

    /// `unpaid` goes by the balance, not the status: a part-paid invoice still
    /// owes money.
    pub async fn invoices(&self, unpaid: bool) -> Answer {
        self.read("customer-portal/invoices", &[("unpaid", flag(unpaid))])
            .await
    }

    pub async fn quotes(&self, status: Option<&str>) -> Answer {
        let query = [("status", status.map(str::to_owned))];
        self.read("customer-portal/quotes", &query).await
    }

    pub async fn contracts(&self, status: Option<&str>) -> Answer {
        let query = [("status", status.map(str::to_owned))];
        self.read("customer-portal/contracts", &query).await
    }

    pub async fn shipments(&self, active: bool) -> Answer {
        self.read("customer-portal/shipments", &[("active", flag(active))])
            .await
    }

    /// A review from this customer. It waits for the business to approve it.
    pub async fn submit_review(&self, review: &NewReview) -> Answer {
        self.client
            .post("customer-portal/reviews", review, &self.headers)
            .await
    }

    /// Where a job of theirs and its technicians are.
    ///
    /// `dispatchStatus` is the job's own: it's `completed` only once the last
    /// technician finishes. Use it for "is anyone on the way", and
    /// `assignments` for each person.
    pub async fn dispatch_status(&self, job_id: &str) -> Answer {
        self.read(&format!("customer-portal/jobs/{}/eta", esc(job_id)), &[])
            .await
    }

    // This business's notification settings

    pub async fn notification_preferences(&self) -> Answer {
        self.client
            .get(
                "customer-portal/notification-preferences",
                &[],
                &self.headers,
            )
            .await
    }

    /// Change some settings: `{"marketing": {"email": false}}` changes only
    /// that. Show what comes back, which is what BD kept.
    pub async fn update_notification_preferences(
        &self,
        preferences: &BTreeMap<String, BTreeMap<String, bool>>,
    ) -> Answer {
        self.client
            .post(
                "customer-portal/notification-preferences",
                &json!({ "preferences": preferences }),
                &self.headers,
            )
            .await
    }

    // Order and shipping updates

    /// Which order and shipping updates (`order.shipped`, `order.delivered`…)
    /// reach them in the app, by email, by text or by webhook, and where they
    /// go. Texts go out only once `phoneVerified` is true.
    pub async fn shipping_notification_preferences(&self) -> Answer {
        self.client
            .get("notifications/preferences", &[], &self.headers)
            .await
    }

    /// Send only what changes. The event maps merge key by key; an address or
    /// number takes a string, or null to clear it.
    pub async fn update_shipping_notification_preferences(
        &self,
        changes: &Map<String, Value>,
    ) -> Answer {
        self.client
            .patch("notifications/preferences", changes, &self.headers)
            .await
    }

    /// Email a link that proves the address is theirs. Nothing is sent to an
    /// address or number until it's confirmed, or a session could point a
    /// business's messages at someone else.
    pub async fn start_email_verification(&self, address: &str) -> Answer {
        self.client
            .post(
                "notifications/preferences/verify",
                &json!({ "kind": "email", "destination": address }),
                &self.headers,
            )
            .await
    }

    /// Text a 6-digit code, good for five minutes.
    pub async fn start_phone_verification(&self, number: &str) -> Answer {
        self.client
            .post(
                "notifications/preferences/verify",
                &json!({ "kind": "phone", "destination": number }),
                &self.headers,
            )
            .await
    }

    /// The token from the email link, or the texted code. BD knows which
    /// address it was for.
    pub async fn confirm_verification(&self, token: &str) -> Answer {
        self.client
            .post(
                "notifications/preferences/verify/confirm",
                &json!({ "token": token }),
                &self.headers,
            )
            .await
    }

    // Subscription

    /// Their subscription and what else is on offer. Decide what to show from
    /// `hasAccess`, not `status`: a canceled plan keeps its access until the
    /// paid time ends.
    pub async fn subscription(&self) -> Answer {
        self.read("customer-portal/subscription", &[]).await
    }

    /// Stop the renewal. They keep everything until `accessUntil`.
    pub async fn cancel_subscription(&self) -> Answer {
        self.client
            .post(
                "customer-portal/subscription/cancel",
                &json!({ "resume": false }),
                &self.headers,
            )
            .await
    }

    /// Take back a cancellation.
    pub async fn resume_subscription(&self) -> Answer {
        self.client
            .post(
                "customer-portal/subscription/cancel",
                &json!({ "resume": true }),
                &self.headers,
            )
            .await
    }

    /// Whether they have a plan or unlock: `{ allowed, reason }`. Use
    /// `BdClient::paywall`, which reads this safely and remembers a yes.
    pub async fn paywall(&self, name: Option<&str>) -> Answer {
        let query = [("name", name.map(str::to_owned))];
        self.read("customer-portal/paywall", &query).await
    }

    /// What the plan opens. While `entitled` is false these are locked
    /// previews to show beside the offer.
    pub async fn subscriber_content(&self, limit: Option<usize>) -> Answer {
        let query = [("limit", limit.map(|n| n.to_string()))];
        self.read("customer-portal/subscription/content", &query)
            .await
    }

    /// Send a portal invitation again. The old link stops working, which is
    /// the fix when it went to the wrong address. One a minute at most.
    pub async fn resend_customer_invite(
        &self,
        invite_id: &str,
        expires_in_days: Option<u32>,
    ) -> Answer {
        let path = format!("customer-invites/{}/resend", esc(invite_id));
        let body = expires_in_days.map_or_else(|| json!({}), |d| json!({ "expiresInDays": d }));
        self.client.post(&path, &body, &self.headers).await
    }
}
