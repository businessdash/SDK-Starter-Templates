//! Times in the visitor's own time zone.

use jiff::civil::Date;
use jiff::tz::TimeZone;
use jiff::{Timestamp, ToSpan, ZonedDateTime};

/// What the page offers. A browser's own zone works too, listed or not.
pub const ZONES: [&str; 36] = [
    "UTC",
    "Pacific/Honolulu",
    "America/Anchorage",
    "America/Los_Angeles",
    "America/Phoenix",
    "America/Denver",
    "America/Chicago",
    "America/New_York",
    "America/Halifax",
    "America/St_Johns",
    "America/Mexico_City",
    "America/Bogota",
    "America/Sao_Paulo",
    "America/Argentina/Buenos_Aires",
    "Atlantic/Azores",
    "Europe/London",
    "Europe/Paris",
    "Europe/Berlin",
    "Europe/Athens",
    "Europe/Istanbul",
    "Africa/Lagos",
    "Africa/Cairo",
    "Africa/Johannesburg",
    "Africa/Nairobi",
    "Asia/Dubai",
    "Asia/Karachi",
    "Asia/Kolkata",
    "Asia/Dhaka",
    "Asia/Bangkok",
    "Asia/Singapore",
    "Asia/Shanghai",
    "Asia/Tokyo",
    "Asia/Seoul",
    "Australia/Perth",
    "Australia/Sydney",
    "Pacific/Auckland",
];

/// The visitor's time zone, by its IANA name.
#[derive(Clone)]
pub struct Zone {
    pub name: String,
    rules: TimeZone,
}

impl Zone {
    pub fn named(name: &str) -> Option<Self> {
        let rules = TimeZone::get(name).ok()?;
        // As the database spells it, which is what BD's emails can read.
        let name = rules.iana_name()?.to_owned();
        Some(Zone { name, rules })
    }

    pub fn utc() -> Self {
        Zone {
            name: "UTC".to_owned(),
            rules: TimeZone::UTC,
        }
    }

    fn at(&self, instant: Timestamp) -> ZonedDateTime {
        instant.to_zoned_datetime(self.rules.clone())
    }

    /// The day an instant falls on here.
    pub fn day(&self, instant: Timestamp) -> Date {
        self.at(instant).date()
    }

    /// Midnight here, or the first moment of a day that has none.
    pub fn start_of(&self, day: Date) -> Option<Timestamp> {
        let start = day.to_zoned_datetime(self.rules.clone()).ok()?;
        Some(start.timestamp())
    }

    /// `3:30 PM`
    pub fn time(&self, instant: Timestamp) -> String {
        self.at(instant).strftime("%-I:%M %p").to_string()
    }

    /// `Monday, March 4, 2026 at 3:30 PM CST`
    pub fn full(&self, instant: Timestamp) -> String {
        let format = "%A, %B %-d, %Y at %-I:%M %p %Z";
        self.at(instant).strftime(format).to_string()
    }

    /// `America/New_York` as `America/New York`.
    pub fn label(name: &str) -> String {
        name.replace('_', " ")
    }
}

/// `Monday, March 4`
pub fn day_label(day: Date) -> String {
    day.strftime("%A, %B %-d").to_string()
}

pub fn days_after(day: Date, days: i64) -> Date {
    day.saturating_add(days.days())
}

pub fn instant(text: &str) -> Option<Timestamp> {
    text.trim().parse().ok()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_zone_offered_is_real() {
        for name in ZONES {
            assert_eq!(Zone::named(name).map(|z| z.name).as_deref(), Some(name));
        }
        for name in ["", "Mars/Base", "../../etc/passwd", "<script>"] {
            assert!(Zone::named(name).is_none(), "{name}");
        }
    }

    #[test]
    fn a_time_lands_on_the_visitors_day() {
        let at = instant("2026-03-08T04:30:00.000Z").unwrap_or_default();
        let on = |name: &str| Zone::named(name).map(|z| (z.day(at).to_string(), z.full(at)));
        let said = |day: &str, text: &str| Some((day.to_owned(), text.to_owned()));
        assert_eq!(
            on("America/Chicago"),
            said("2026-03-07", "Saturday, March 7, 2026 at 10:30 PM CST")
        );
        assert_eq!(
            on("Asia/Tokyo"),
            said("2026-03-08", "Sunday, March 8, 2026 at 1:30 PM JST")
        );
    }

    #[test]
    fn a_day_the_clocks_change_is_23_hours() {
        let zone = Zone::named("America/Chicago").unwrap_or_else(Zone::utc);
        let day = jiff::civil::date(2026, 3, 8);
        let (start, end) = (zone.start_of(day), zone.start_of(days_after(day, 1)));
        let hours = start
            .zip(end)
            .map(|(a, b)| (b.as_second() - a.as_second()) / 3600);
        assert_eq!(hours, Some(23));
    }
}
