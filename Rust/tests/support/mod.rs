//! Reading the parity fixtures and counting the cases replayed.
#![allow(dead_code)]

use std::collections::BTreeSet;
use std::fmt::Debug;

use serde_json::Value;

pub fn fixture(name: &str) -> Value {
    let path = format!("{}/tests/fixtures/{name}", env!("CARGO_MANIFEST_DIR"));
    let text = std::fs::read_to_string(&path).expect("the fixture is there");
    serde_json::from_str(&text).expect("the fixture is JSON")
}

/// A number, or one the generator had to tag (`{"$number": "NaN"}`).
pub fn number(value: &Value) -> Option<f64> {
    match value.get("$number").and_then(Value::as_str) {
        Some("NaN") => Some(f64::NAN),
        Some("Infinity") => Some(f64::INFINITY),
        Some("-Infinity") => Some(f64::NEG_INFINITY),
        _ => value.as_f64(),
    }
}

/// The path of the first difference. A missing key equals null, and numbers
/// may differ in their last digits.
pub fn diff(got: &Value, want: &Value, tolerance: f64, path: &str) -> Option<String> {
    let ok = match (got, want) {
        (Value::Number(_), Value::Number(_)) => {
            let (a, b) = (got.as_f64()?, want.as_f64()?);
            a == b || (a - b).abs() <= tolerance * a.abs().max(b.abs())
        }
        (Value::Array(a), Value::Array(b)) if a.len() == b.len() => {
            return a
                .iter()
                .zip(b)
                .enumerate()
                .find_map(|(i, (x, y))| diff(x, y, tolerance, &format!("{path}[{i}]")));
        }
        (Value::Object(a), Value::Object(b)) => {
            let keys: BTreeSet<_> = a.keys().chain(b.keys()).collect();
            return keys.into_iter().find_map(|k| {
                let (x, y) = (a.get(k), b.get(k));
                diff(
                    x.unwrap_or(&Value::Null),
                    y.unwrap_or(&Value::Null),
                    tolerance,
                    &format!("{path}.{k}"),
                )
            });
        }
        _ => got == want,
    };
    (!ok).then(|| format!("{path}: gave {got}, want {want}"))
}

pub fn same(got: &Value, want: &Value, tolerance: f64) -> bool {
    diff(got, want, tolerance, "$").is_none()
}

/// One section of a fixture, and proof that every case in it ran.
pub struct Tally {
    section: String,
    cases: Vec<Value>,
    ran: usize,
    failures: Vec<String>,
}

impl Tally {
    pub fn new(file: &str, section: &str) -> Self {
        let cases = fixture(file)[section]
            .as_array()
            .cloned()
            .unwrap_or_default();
        assert!(!cases.is_empty(), "{section} has no cases");
        Tally {
            section: section.to_owned(),
            cases,
            ran: 0,
            failures: Vec::new(),
        }
    }

    pub fn cases(&self) -> Vec<Value> {
        self.cases.clone()
    }

    pub fn check(&mut self, case: &Value, ok: bool, got: &dyn Debug) {
        self.ran += 1;
        if !ok {
            let case: String = case.to_string().chars().take(600).collect();
            self.failures.push(format!("{case}\n   gave {got:?}"));
        }
    }

    pub fn finish(self) {
        assert_eq!(self.ran, self.cases.len(), "{}: cases ran", self.section);
        println!(
            "{}: {} of {} cases",
            self.section,
            self.ran,
            self.cases.len()
        );
        assert!(
            self.failures.is_empty(),
            "{}: {} of {} cases disagree\n{}",
            self.section,
            self.failures.len(),
            self.ran,
            self.failures.join("\n")
        );
    }
}
