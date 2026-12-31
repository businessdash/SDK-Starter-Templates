//! Dates as epoch milliseconds, the way JavaScript carries them.
//!
//! The site only needs UTC instants, `YYYY-MM-DD` and two printed formats, so
//! this is plain calendar arithmetic rather than a date library.

use std::sync::LazyLock;
use std::time::{SystemTime, UNIX_EPOCH};

use regex::Regex;

pub const DAY_MS: f64 = 86_400_000.0;

const MONTHS: [&str; 12] = [
    "January",
    "February",
    "March",
    "April",
    "May",
    "June",
    "July",
    "August",
    "September",
    "October",
    "November",
    "December",
];

/// Now, in epoch milliseconds.
pub fn now_ms() -> f64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as f64)
        .unwrap_or(0.0)
}

/// Days since 1970-01-01 (Howard Hinnant's `days_from_civil`).
fn days_from_civil(year: i64, month: i64, day: i64) -> i64 {
    let y = if month <= 2 { year - 1 } else { year };
    let era = y.div_euclid(400);
    let yoe = y - era * 400;
    let doy = (153 * (month + if month > 2 { -3 } else { 9 }) + 2) / 5 + day - 1;
    era * 146_097 + yoe * 365 + yoe / 4 - yoe / 100 + doy - 719_468
}

/// The year, month and day of an instant, in UTC.
pub fn utc_parts(ms: f64) -> (i64, i64, i64) {
    let z = (ms / DAY_MS).floor() as i64 + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = doy - (153 * mp + 2) / 5 + 1;
    let month = if mp < 10 { mp + 3 } else { mp - 9 };
    (yoe + era * 400 + i64::from(month <= 2), month, day)
}

fn days_in_month(year: i64, month: i64) -> i64 {
    match month {
        4 | 6 | 9 | 11 => 30,
        2 if year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) => 29,
        2 => 28,
        _ => 31,
    }
}

/// Midnight UTC of a calendar date, or nothing when there is no such day.
pub fn from_civil(year: i64, month: i64, day: i64) -> Option<f64> {
    let real = (1..=12).contains(&month) && day >= 1 && day <= days_in_month(year, month);
    real.then(|| days_from_civil(year, month, day) as f64 * DAY_MS)
}

/// As `from_civil`, but a day past the end of the month rolls into the next.
pub fn from_civil_rolling(year: i64, month: i64, day: i64) -> f64 {
    days_from_civil(year, month, day) as f64 * DAY_MS
}

macro_rules! pattern {
    ($name:ident, $source:expr) => {
        static $name: LazyLock<Option<Regex>> = LazyLock::new(|| Regex::new($source).ok());
    };
}

pattern!(
    ISO,
    r"^([0-9]{4})-([0-9]{2})-([0-9]{2})(?:[Tt ]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:[.,]([0-9]{1,9}))?)?([Zz]|[+-][0-9]{2}:?[0-9]{2})?)?$"
);
pattern!(YEAR_MONTH, r"^([0-9]{4})(?:-([0-9]{2}))?$");
pattern!(LONG, r"^([A-Za-z]{3,9})\.? ([0-9]{1,2}), ([0-9]{4})$");
pattern!(YMD_SLASH, r"^([0-9]{4})/([0-9]{1,2})/([0-9]{1,2})$");
pattern!(MDY_SLASH, r"^([0-9]{1,2})/([0-9]{1,2})/([0-9]{4})$");
pattern!(
    HTTP_DATE,
    r"^[A-Za-z]{3}, ([0-9]{1,2}) ([A-Za-z]{3}) ([0-9]{4}) ([0-9]{2}):([0-9]{2}):([0-9]{2}) (?:GMT|UTC)$"
);

fn month_number(name: &str) -> Option<i64> {
    let wanted = name.to_ascii_lowercase();
    MONTHS
        .iter()
        .position(|m| {
            let full = m.to_ascii_lowercase();
            full == wanted || (wanted.len() == 3 && full.starts_with(&wanted))
        })
        .map(|i| i as i64 + 1)
}

fn captures<'t>(re: &LazyLock<Option<Regex>>, text: &'t str) -> Option<regex::Captures<'t>> {
    re.as_ref().and_then(|re| re.captures(text))
}

fn int(caps: &regex::Captures<'_>, group: usize) -> Option<i64> {
    caps.get(group)?.as_str().parse().ok()
}

/// Epoch ms of a date as text: a bare date is midnight UTC, an ISO time is
/// that instant. A time without a zone reads as UTC, which is what a server
/// should run in.
pub fn parse(raw: &str) -> Option<f64> {
    let text = raw.trim();
    if let Some(c) = captures(&ISO, text) {
        let day = from_civil(int(&c, 1)?, int(&c, 2)?, int(&c, 3)?)?;
        let (hour, minute, second) = (
            int(&c, 4).unwrap_or(0),
            int(&c, 5).unwrap_or(0),
            int(&c, 6).unwrap_or(0),
        );
        if hour > 23 || minute > 59 || second > 60 {
            return None;
        }
        let fraction = c
            .get(7)
            .and_then(|m| format!("0.{}", m.as_str()).parse::<f64>().ok())
            .map_or(0.0, |f| (f * 1000.0).floor());
        let offset = c.get(8).map_or(0, |zone| offset_minutes(zone.as_str()));
        let seconds = hour * 3600 + minute * 60 + second - offset * 60;
        return Some(day + seconds as f64 * 1000.0 + fraction);
    }
    if let Some(c) = captures(&YEAR_MONTH, text) {
        return from_civil(int(&c, 1)?, int(&c, 2).unwrap_or(1), 1);
    }
    if let Some(c) = captures(&LONG, text) {
        return from_civil(int(&c, 3)?, month_number(c.get(1)?.as_str())?, int(&c, 2)?);
    }
    if let Some(c) = captures(&YMD_SLASH, text) {
        return from_civil(int(&c, 1)?, int(&c, 2)?, int(&c, 3)?);
    }
    if let Some(c) = captures(&MDY_SLASH, text) {
        return from_civil(int(&c, 3)?, int(&c, 1)?, int(&c, 2)?);
    }
    if let Some(c) = captures(&HTTP_DATE, text) {
        let day = from_civil(int(&c, 3)?, month_number(c.get(2)?.as_str())?, int(&c, 1)?)?;
        let seconds = int(&c, 4)? * 3600 + int(&c, 5)? * 60 + int(&c, 6)?;
        return Some(day + seconds as f64 * 1000.0);
    }
    None
}

fn offset_minutes(zone: &str) -> i64 {
    let digits: String = zone.chars().filter(char::is_ascii_digit).collect();
    let Ok(value) = digits.parse::<i64>() else {
        return 0;
    };
    let minutes = value / 100 * 60 + value % 100;
    if zone.starts_with('-') {
        -minutes
    } else {
        minutes
    }
}

/// `YYYY-MM-DD`, in UTC.
pub fn ymd(ms: f64) -> String {
    let (y, m, d) = utc_parts(ms);
    format!("{y:04}-{m:02}-{d:02}")
}

/// `Date.toISOString()`: `2024-03-15T10:00:00.000Z`.
pub fn iso(ms: f64) -> String {
    let rest = ms.rem_euclid(DAY_MS) as i64;
    format!(
        "{}T{:02}:{:02}:{:02}.{:03}Z",
        ymd(ms),
        rest / 3_600_000,
        rest / 60_000 % 60,
        rest / 1000 % 60,
        rest % 1000
    )
}

/// `Mar 4, 2026`, or nothing for what isn't a date.
pub fn short(raw: Option<&str>) -> String {
    printed(raw, 3)
}

/// `March 4, 2026`, or nothing for what isn't a date.
pub fn long(raw: Option<&str>) -> String {
    printed(raw, 9)
}

fn printed(raw: Option<&str>, letters: usize) -> String {
    let Some(ms) = raw.and_then(parse) else {
        return String::new();
    };
    let (y, m, d) = utc_parts(ms);
    let name: String = MONTHS
        .get((m - 1) as usize)
        .map(|n| n.chars().take(letters).collect())
        .unwrap_or_default();
    format!("{name} {d}, {y}")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn round_trips() {
        assert_eq!(parse("1970-01-01"), Some(0.0));
        assert_eq!(
            parse("2024-03-15T10:00:00+02:00").map(iso).as_deref(),
            Some("2024-03-15T08:00:00.000Z")
        );
        assert_eq!(parse("2024-02-29").map(ymd).as_deref(), Some("2024-02-29"));
        assert_eq!(parse("2023-02-29"), None);
        assert_eq!(parse("not a date"), None);
        assert_eq!(
            parse("1969-12-31T23:59:59.500Z").map(iso).as_deref(),
            Some("1969-12-31T23:59:59.500Z")
        );
        assert_eq!(short(Some("2026-03-04T12:00:00.000Z")), "Mar 4, 2026");
        assert_eq!(long(Some("March 4, 2026")), "March 4, 2026");
        assert_eq!(short(None), "");
    }
}
