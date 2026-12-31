//! Gifts: the giving page, a one-time or monthly gift, and a donor's own
//! monthly gifts. Every amount is in **whole cents**.

use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

use super::client::{BdClient, BdError, body, esc};

type Answer<T> = Result<T, BdError>;

#[derive(Clone, Copy, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct CoverFee {
    /// Stripe's percentage and the platform's, in hundredths of a percent.
    pub rate_bps: i64,
    pub fixed_cents: i64,
}

/// The business's giving page.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct DonationPage {
    pub org_name: String,
    pub avatar_url: Option<String>,
    pub accent_color: Option<String>,
    pub title: String,
    pub appeal: Option<String>,
    pub preset_amounts_cents: Vec<i64>,
    pub monthly_preset_amounts_cents: Vec<i64>,
    pub allow_one_time: bool,
    pub allow_monthly: bool,
    /// `one_time` or `monthly`.
    pub default_frequency: String,
    pub min_amount_cents: i64,
    pub max_amount_cents: i64,
    pub currency: String,
    pub offer_cover_fees: bool,
    pub cover_fee: CoverFee,
    pub thank_you_message: Option<String>,
    /// The same words as HTML. Print it through `post_html::safe`.
    pub thank_you_html: Option<String>,
    /// Offer an unticked "Email me updates" box.
    pub offer_email_updates: bool,
    /// True only for a registered 501(c)(3) that entered its EIN.
    pub is_tax_deductible: bool,
    /// The receipt's tax sentence. Show it as written, near the button.
    pub tax_statement: String,
    /// `disabled` or `payments_not_ready`; nothing when gifts can be taken.
    pub unavailable: Option<String>,
    pub hosted_url: Option<String>,
}

impl DonationPage {
    pub fn is_accepting_gifts(&self) -> bool {
        self.unavailable.is_none()
    }

    /// What covering the fees adds, to the cent the checkout charges.
    pub fn cover_fee_cents(&self, amount_cents: i64) -> i64 {
        let CoverFee {
            rate_bps,
            fixed_cents,
        } = self.cover_fee;
        let left = 10_000 - i128::from(rate_bps);
        if amount_cents <= 0 || left <= 0 {
            return 0;
        }
        let whole = (i128::from(amount_cents) + i128::from(fixed_cents)) * 10_000;
        let gross = whole.div_euclid(left) + i128::from(whole.rem_euclid(left) != 0);
        i64::try_from(gross - i128::from(amount_cents)).unwrap_or(0)
    }
}

#[derive(Clone, Debug, Serialize)]
pub struct Donor {
    pub name: String,
    pub email: String,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct NewGift {
    /// The gift, before any covered fee.
    pub amount_cents: i64,
    /// `one_time` or `monthly`.
    pub frequency: String,
    pub cover_fees: bool,
    pub donor: Donor,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub message: Option<String>,
    /// The donor ticked the box. BD ignores it unless the page offers it.
    pub email_updates: bool,
    /// On one of the business's verified domains. Leave both out to come back
    /// to BD's own giving page.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub success_url: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub cancel_url: Option<String>,
}

/// Where the donor pays.
#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct GiftCheckout {
    pub url: String,
    pub total_amount_cents: i64,
}

/// Who is looking after their gifts: the `bd_donor_token` in the link BD
/// emails them, or a signed-in customer.
pub enum DonorAuth<'a> {
    Token(&'a str),
    Session(&'a str),
}

impl DonorAuth<'_> {
    fn headers(&self) -> [(String, String); 1] {
        let (name, value) = match self {
            DonorAuth::Token(token) => ("x-bd-donor-token", token),
            DonorAuth::Session(token) => ("x-bd-session", token),
        };
        [(name.to_owned(), (*value).to_owned())]
    }
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Pause {
    pub since: String,
    /// The first gift after it; nothing until the donor resumes.
    pub resumes_on: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct RecurringGift {
    pub id: String,
    /// `active`, `paused`, `past_due` or `ended`.
    pub status: String,
    pub amount_cents: i64,
    pub covered_fee_cents: i64,
    pub total_amount_cents: i64,
    pub currency: String,
    pub next_gift_at: Option<String>,
    pub pause: Option<Pause>,
    pub started_at: String,
    pub ended_at: Option<String>,
}

#[derive(Deserialize)]
struct Gifts {
    gifts: Vec<RecurringGift>,
}

fn gift_path(id: &str, action: &str) -> String {
    format!("donations/recurring/{}/{action}", esc(id))
}

impl BdClient {
    /// The giving page. Check `is_accepting_gifts` before showing a button.
    pub async fn donation_page(&self) -> Answer<DonationPage> {
        self.get("donations", &[], &[]).await
    }

    /// Start a gift and send the donor to the `url`. BD records it and emails
    /// the receipt once Stripe confirms.
    pub async fn start_donation_checkout(&self, gift: &NewGift) -> Answer<GiftCheckout> {
        self.post("donations/checkout", gift, &[]).await
    }

    /// The donor's monthly gifts, live ones first.
    pub async fn recurring_gifts(&self, donor: &DonorAuth<'_>) -> Answer<Vec<RecurringGift>> {
        let list: Gifts = self
            .get("donations/recurring", &[], &donor.headers())
            .await?;
        Ok(list.gifts)
    }

    /// Email a private link to manage their gifts. The answer is the same
    /// whether or not the address gives.
    pub async fn request_donor_manage_link(
        &self,
        email: &str,
        manage_url: Option<&str>,
    ) -> Answer<()> {
        let body = body(&[("email", Some(email)), ("manageUrl", manage_url)]);
        let _: Value = self
            .post("donations/recurring/manage-link", &body, &[])
            .await?;
        Ok(())
    }

    /// Skip 1, 2 or 3 gifts, or pause until they resume (`None`).
    pub async fn pause_recurring_gift(
        &self,
        donor: &DonorAuth<'_>,
        id: &str,
        months: Option<u8>,
    ) -> Answer<RecurringGift> {
        // `null` is "until they resume"; leaving it out is refused.
        let body = json!({ "months": months });
        self.post(&gift_path(id, "pause"), &body, &donor.headers())
            .await
    }

    pub async fn resume_recurring_gift(
        &self,
        donor: &DonorAuth<'_>,
        id: &str,
    ) -> Answer<RecurringGift> {
        self.post(&gift_path(id, "resume"), &json!({}), &donor.headers())
            .await
    }

    /// A new amount, from the next gift on. Nothing is charged now.
    pub async fn change_recurring_gift_amount(
        &self,
        donor: &DonorAuth<'_>,
        id: &str,
        amount_cents: i64,
        cover_fees: bool,
    ) -> Answer<RecurringGift> {
        let body = json!({ "amountCents": amount_cents, "coverFees": cover_fees });
        self.post(&gift_path(id, "amount"), &body, &donor.headers())
            .await
    }

    /// End it now: nothing more is charged.
    pub async fn end_recurring_gift(
        &self,
        donor: &DonorAuth<'_>,
        id: &str,
    ) -> Answer<RecurringGift> {
        self.post(&gift_path(id, "end"), &json!({}), &donor.headers())
            .await
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn covering_the_fee_rounds_up() {
        let page = DonationPage {
            cover_fee: CoverFee {
                rate_bps: 290,
                fixed_cents: 30,
            },
            ..DonationPage::default()
        };
        // ceil(10030 * 10000 / 9710) - 10000
        assert_eq!(page.cover_fee_cents(10_000), 330);
        assert_eq!(page.cover_fee_cents(0), 0);
        assert_eq!(page.cover_fee_cents(1), 31);
    }
}
