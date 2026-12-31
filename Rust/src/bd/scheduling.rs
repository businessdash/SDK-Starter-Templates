//! Booking a time.
//!
//! A guest acts with a signed token from their confirmation email, staff with
//! this server's key. Either way everyone is told and the old reminders are
//! dropped. A booking has three tokens (`manageToken`, `rescheduleToken`,
//! `cancelToken`), so a cancel link can't also move it. After a move, read the
//! booking again for its `conference_link`: the old room is gone.

use serde::{Deserialize, Serialize};
use serde_json::Value;

use super::client::{BdClient, BdError, body, esc};

type Answer<T> = Result<T, BdError>;

/// Something people can book.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct EventType {
    pub name: String,
    pub slug: String,
    pub description: Option<String>,
    pub duration_minutes: i64,
    pub location_type: Option<String>,
    /// Staff accept each booking before it's set.
    pub requires_approval: bool,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Question {
    pub id: String,
    pub label: String,
    /// `text`, `textarea`, `select`, `checkbox` or `phone`.
    pub field_type: String,
    /// A select's choices, as JSON in a string.
    pub options_json: Option<String>,
    pub is_required: bool,
}

impl Question {
    /// The choices, or none when BD holds something else.
    pub fn options(&self) -> Vec<String> {
        let read = self.options_json.as_deref().map(serde_json::from_str);
        read.and_then(Result::ok).unwrap_or_default()
    }
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct EventDetail {
    pub event_type: EventType,
    pub questions: Vec<Question>,
}

#[derive(Deserialize)]
struct EventTypes {
    items: Vec<EventType>,
}

/// A free time.
#[derive(Clone, Debug, Deserialize)]
#[serde(from = "SlotNames")]
pub struct Slot {
    pub start: String,
}

/// BD sends the start as `startUtc`, as `startAt`, or as both, and an `alias`
/// refuses an answer with both.
#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct SlotNames {
    start_utc: Option<String>,
    start_at: Option<String>,
}

impl From<SlotNames> for Slot {
    fn from(names: SlotNames) -> Self {
        let start = names.start_utc.or(names.start_at).unwrap_or_default();
        Self { start }
    }
}

#[derive(Deserialize)]
struct Slots {
    slots: Vec<Slot>,
}

#[derive(Clone, Debug, Serialize)]
pub struct Invitee {
    pub name: String,
    pub email: String,
    pub phone: Option<String>,
    /// An IANA name, `America/Chicago`. BD writes the emails in it.
    pub timezone: String,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct BookingAnswer {
    pub question_id: String,
    pub value_text: String,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct NewBooking {
    pub event_type_slug: String,
    pub start_at: String,
    pub invitee: Invitee,
    pub answers: Vec<BookingAnswer>,
    pub notes: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Booked {
    pub booking_id: String,
    /// Staff, or a payment, still have to settle it: say "requested".
    pub awaiting_approval: bool,
    pub manage_token: String,
    pub reschedule_token: String,
    pub cancel_token: String,
    /// Set when the time has to be paid for: `{ clientSecret, amountCents,
    /// currency }`, for Stripe's own fields.
    pub payment: Option<Value>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Booking {
    pub start_at: String,
    pub end_at: String,
    /// `pending`, `confirmed` or `canceled`.
    pub status: String,
    pub conference_link: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
pub struct Guest {
    pub name: String,
    pub email: String,
    pub timezone: String,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct BookingView {
    pub booking: Booking,
    pub invitee: Option<Guest>,
    pub event_type: Option<EventType>,
}

/// Whether BD refused because someone else has the time. It answers 400 with
/// no code of its own, so its words are what tells.
pub fn is_taken(error: &BdError) -> bool {
    error.status() == Some(409)
        || error
            .message()
            .is_some_and(|m| m.contains("no longer available"))
}

pub struct Scheduling<'a> {
    client: &'a BdClient,
}

/// What to do with a booking.
pub enum Change<'a> {
    Reschedule { new_start_at: &'a str },
    Cancel,
}

impl Change<'_> {
    fn body(&self, reason: Option<&str>, actor: Option<&str>) -> Value {
        let (action, start) = match self {
            Change::Reschedule { new_start_at } => ("reschedule", Some(*new_start_at)),
            Change::Cancel => ("cancel", None),
        };
        body(&[
            ("action", Some(action)),
            ("newStartAt", start),
            ("reason", reason),
            ("actorUserId", actor),
        ])
    }
}

impl BdClient {
    pub fn scheduling(&self) -> Scheduling<'_> {
        Scheduling { client: self }
    }
}

impl Scheduling<'_> {
    fn path(&self, suffix: &str) -> String {
        self.client.site_path(&format!("scheduling/{suffix}"))
    }

    /// What can be booked.
    pub async fn event_types(&self) -> Answer<Vec<EventType>> {
        let path = self.path("event-types");
        let found: EventTypes = self.client.get(&path, &[], &[]).await?;
        Ok(found.items)
    }

    /// One of them, with the questions asked when booking.
    pub async fn event_type(&self, slug: &str) -> Answer<EventDetail> {
        let path = self.path(&format!("event-types/{}", esc(slug)));
        self.client.get(&path, &[], &[]).await
    }

    /// Free times between two dates. Ask for what you're about to show: BD
    /// checks every host's calendar, so a wide range is slow.
    pub async fn available_slots(&self, slug: &str, from: &str, to: &str) -> Answer<Vec<Slot>> {
        let path = self.path(&format!("event-types/{}/slots", esc(slug)));
        let query = [("from", Some(from.to_owned())), ("to", Some(to.to_owned()))];
        let found: Slots = self.client.get(&path, &query, &[]).await?;
        Ok(found.slots)
    }

    /// Book a time. When it's `awaiting_approval`, say "requested", not
    /// "booked".
    pub async fn book(&self, booking: &NewBooking) -> Answer<Booked> {
        self.client.post(&self.path("bookings"), booking, &[]).await
    }

    /// A booking, read with one of its tokens. `kind` is `manage`,
    /// `reschedule` or `cancel`, as the token is.
    pub async fn booking(&self, token: &str, kind: &str) -> Answer<BookingView> {
        let path = self.path(&format!("bookings/by-token/{}", esc(token)));
        self.client
            .get(&path, &[("type", Some(kind.to_owned()))], &[])
            .await
    }

    /// The guest moves or cancels it, with the token for that: a
    /// `manageToken` is refused here. Their reason reaches the hosts.
    pub async fn change(
        &self,
        token: &str,
        change: Change<'_>,
        reason: Option<&str>,
    ) -> Answer<Value> {
        let path = self.path(&format!("bookings/by-token/{}", esc(token)));
        self.client
            .post(&path, &change.body(reason, None), &[])
            .await
    }

    /// Staff move or cancel it. `actor` records who did.
    pub async fn change_as_staff(
        &self,
        booking_id: &str,
        change: Change<'_>,
        reason: Option<&str>,
        actor: Option<&str>,
    ) -> Answer<Value> {
        let path = self.path(&format!("bookings/{}/manage", esc(booking_id)));
        self.client
            .post(&path, &change.body(reason, actor), &[])
            .await
    }
}
