//! Checks BD's "content was published" webhook.
//!
//! BD signs `"{t}.{raw body}"` and sends
//! `X-BD-Signature: t=<unix seconds>,v1=<hex hmac-sha256>`. The body is checked
//! as it arrived: read and written again, its bytes change and the signature
//! fails looking exactly like a wrong secret.

use hmac::{Hmac, KeyInit, Mac};
use serde::Deserialize;
use sha2::Sha256;

const WINDOW_SECONDS: i64 = 300;

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Published {
    pub event: String,
    pub org_id: String,
    pub tags: Vec<String>,
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Refusal {
    NoSecret,
    BadHeader,
    TooOld,
    Mismatch,
    NotJson,
    WrongShape,
}

impl Refusal {
    pub fn code(self) -> &'static str {
        match self {
            Refusal::NoSecret => "no_secret_configured",
            Refusal::BadHeader => "missing_or_malformed_signature",
            Refusal::TooOld => "replay_window_expired",
            Refusal::Mismatch => "signature_mismatch",
            Refusal::NotJson => "body_not_json",
            Refusal::WrongShape => "body_shape_invalid",
        }
    }
}

fn from_hex(text: &str) -> Option<Vec<u8>> {
    let digits: Vec<u32> = text
        .chars()
        .map(|c| c.to_digit(16))
        .collect::<Option<_>>()?;
    if digits.is_empty() || !digits.len().is_multiple_of(2) {
        return None;
    }
    digits
        .as_chunks()
        .0
        .iter()
        .map(|[high, low]| u8::try_from(high * 16 + low).ok())
        .collect()
}

/// `now` is unix seconds.
pub fn verify(
    body: &[u8],
    header: Option<&str>,
    secret: Option<&str>,
    now: i64,
) -> Result<Published, Refusal> {
    let secret = secret.filter(|s| !s.is_empty()).ok_or(Refusal::NoSecret)?;
    let part = |name: &str| {
        header?
            .split(',')
            .filter_map(|pair| pair.trim().split_once('='))
            .find(|(key, _)| *key == name)
            .map(|(_, value)| value)
    };
    let sent = part("t").ok_or(Refusal::BadHeader)?;
    let at: i64 = sent.parse().map_err(|_| Refusal::BadHeader)?;
    let signature = part("v1").and_then(from_hex).ok_or(Refusal::BadHeader)?;
    if now.abs_diff(at) > WINDOW_SECONDS.unsigned_abs() {
        return Err(Refusal::TooOld);
    }
    let mut mac =
        Hmac::<Sha256>::new_from_slice(secret.as_bytes()).map_err(|_| Refusal::NoSecret)?;
    mac.update(sent.as_bytes());
    mac.update(b".");
    mac.update(body);
    // Compares in constant time.
    mac.verify_slice(&signature)
        .map_err(|_| Refusal::Mismatch)?;
    let value: serde_json::Value = serde_json::from_slice(body).map_err(|_| Refusal::NotJson)?;
    serde_json::from_value::<Published>(value)
        .ok()
        .filter(|p| p.event == "content.published")
        .ok_or(Refusal::WrongShape)
}

#[cfg(test)]
mod tests {
    use super::*;

    const SECRET: Option<&str> = Some("whsec_test");
    const BODY: &str = r#"{"event":"content.published","orgId":"o1","tags":["bd:blog"]}"#;

    fn signed(body: &str, at: i64) -> String {
        let mut mac = Hmac::<Sha256>::new_from_slice(b"whsec_test").unwrap_or_else(|_| {
            std::process::abort();
        });
        mac.update(format!("{at}.{body}").as_bytes());
        let hex: String = mac
            .finalize()
            .into_bytes()
            .iter()
            .map(|b| format!("{b:02x}"))
            .collect();
        format!("t={at}, v1={hex}")
    }

    fn check(
        body: &str,
        header: Option<&str>,
        secret: Option<&str>,
    ) -> Result<Vec<String>, &'static str> {
        verify(body.as_bytes(), header, secret, 1000)
            .map(|p| p.tags)
            .map_err(Refusal::code)
    }

    #[test]
    fn a_signed_body_passes() {
        let header = signed(BODY, 900);
        assert_eq!(
            check(BODY, Some(&header), SECRET),
            Ok(vec!["bd:blog".to_owned()])
        );
        assert_eq!(
            check(
                BODY,
                Some(
                    &header
                        .to_uppercase()
                        .replace("T=", "t=")
                        .replace("V1=", "v1=")
                ),
                SECRET
            ),
            Ok(vec!["bd:blog".to_owned()])
        );
    }

    #[test]
    fn everything_else_is_refused_with_its_reason() {
        let header = signed(BODY, 1000);
        assert_eq!(
            check(BODY, Some(&header), None),
            Err("no_secret_configured")
        );
        for bad in [
            None,
            Some(""),
            Some("t=1000"),
            Some("t=x,v1=ab"),
            Some("t=1000,v1=zz"),
        ] {
            assert_eq!(
                check(BODY, bad, SECRET),
                Err("missing_or_malformed_signature")
            );
        }
        assert_eq!(
            check(BODY, Some(&signed(BODY, 600)), SECRET),
            Err("replay_window_expired")
        );
        assert_eq!(
            check(BODY, Some(&signed(BODY, i64::MIN)), SECRET),
            Err("replay_window_expired")
        );
        assert_eq!(
            check(BODY, Some("t=1000,v1=abcd"), SECRET),
            Err("signature_mismatch")
        );
        // The same JSON spaced differently is a different body.
        let spaced = BODY.replace(':', ": ");
        assert_eq!(
            check(&spaced, Some(&header), SECRET),
            Err("signature_mismatch")
        );
        assert_eq!(
            check("nope", Some(&signed("nope", 1000)), SECRET),
            Err("body_not_json")
        );
        let other = r#"{"event":"other","orgId":"o","tags":[]}"#;
        assert_eq!(
            check(other, Some(&signed(other, 1000)), SECRET),
            Err("body_shape_invalid")
        );
    }
}
