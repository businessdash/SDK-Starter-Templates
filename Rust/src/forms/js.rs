//! Form values, and the JavaScript coercions the form rules are written in.
//!
//! Conditions compare `String(value)`, numeric operators use `Number(x)`, a
//! calculation prints with `toFixed`. Agreeing with the server means agreeing
//! with these exactly, odd corners included (`String([1,2])` is `"1,2"`,
//! `Number("")` is `0`).

use std::collections::BTreeMap;

use serde::{Deserialize, Deserializer, Serialize, Serializer};
use serde_json::Value;

pub type Object = BTreeMap<String, Json>;

/// A form value. Unlike `serde_json::Value`, every number is an `f64`, so a
/// formula can hold the `NaN` JavaScript would.
#[derive(Clone, Debug, Default, PartialEq)]
pub enum Json {
    #[default]
    Null,
    Bool(bool),
    Num(f64),
    Str(String),
    Arr(Vec<Json>),
    Obj(Object),
}

impl Json {
    pub fn as_str(&self) -> Option<&str> {
        match self {
            Json::Str(s) => Some(s),
            _ => None,
        }
    }

    pub fn as_num(&self) -> Option<f64> {
        match self {
            Json::Num(n) => Some(*n),
            _ => None,
        }
    }

    pub fn as_bool(&self) -> Option<bool> {
        match self {
            Json::Bool(b) => Some(*b),
            _ => None,
        }
    }

    pub fn as_arr(&self) -> Option<&[Json]> {
        match self {
            Json::Arr(a) => Some(a),
            _ => None,
        }
    }

    pub fn as_obj(&self) -> Option<&Object> {
        match self {
            Json::Obj(o) => Some(o),
            _ => None,
        }
    }

    pub fn get(&self, key: &str) -> Option<&Json> {
        self.as_obj().and_then(|o| o.get(key))
    }

    pub fn is_null(&self) -> bool {
        matches!(self, Json::Null)
    }

    /// The strings of a list, skipping anything else.
    pub fn strings(&self) -> Vec<String> {
        self.as_arr()
            .unwrap_or_default()
            .iter()
            .filter_map(|v| v.as_str().map(str::to_owned))
            .collect()
    }

    pub fn to_value(&self) -> Value {
        Value::from(self.clone())
    }
}

impl From<&str> for Json {
    fn from(s: &str) -> Self {
        Json::Str(s.to_owned())
    }
}

impl From<String> for Json {
    fn from(s: String) -> Self {
        Json::Str(s)
    }
}

impl From<f64> for Json {
    fn from(n: f64) -> Self {
        Json::Num(n)
    }
}

impl From<bool> for Json {
    fn from(b: bool) -> Self {
        Json::Bool(b)
    }
}

impl From<Value> for Json {
    fn from(value: Value) -> Self {
        match value {
            Value::Null => Json::Null,
            Value::Bool(b) => Json::Bool(b),
            Value::Number(n) => Json::Num(n.as_f64().unwrap_or(f64::NAN)),
            Value::String(s) => Json::Str(s),
            Value::Array(a) => Json::Arr(a.into_iter().map(Json::from).collect()),
            Value::Object(o) => Json::Obj(o.into_iter().map(|(k, v)| (k, v.into())).collect()),
        }
    }
}

impl From<&Value> for Json {
    fn from(value: &Value) -> Self {
        Json::from(value.clone())
    }
}

/// Past this a double no longer names one whole number.
const MAX_SAFE: f64 = 9_007_199_254_740_992.0;

impl From<Json> for Value {
    fn from(value: Json) -> Self {
        match value {
            Json::Null => Value::Null,
            Json::Bool(b) => Value::Bool(b),
            // Whole numbers go out as integers, so a stepper's 3 is `3`.
            Json::Num(n) if n.fract() == 0.0 && n.abs() < MAX_SAFE => Value::from(n as i64),
            // JSON has no NaN; JavaScript writes null too.
            Json::Num(n) => serde_json::Number::from_f64(n).map_or(Value::Null, Value::Number),
            Json::Str(s) => Value::String(s),
            Json::Arr(a) => Value::Array(a.into_iter().map(Value::from).collect()),
            Json::Obj(o) => Value::Object(o.into_iter().map(|(k, v)| (k, v.into())).collect()),
        }
    }
}

impl Serialize for Json {
    fn serialize<S: Serializer>(&self, serializer: S) -> Result<S::Ok, S::Error> {
        self.to_value().serialize(serializer)
    }
}

impl<'de> Deserialize<'de> for Json {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        Value::deserialize(deserializer).map(Json::from)
    }
}

/// Absent, `null` and `""`: what a JavaScript form calls no answer. An empty
/// list is not blank by this rule; the per-field rules decide that.
pub fn is_blank(value: Option<&Json>) -> bool {
    match value {
        None | Some(Json::Null) => true,
        Some(Json::Str(s)) => s.is_empty(),
        _ => false,
    }
}

/// JavaScript truthiness.
pub fn truthy(value: Option<&Json>) -> bool {
    match value {
        None | Some(Json::Null) => false,
        Some(Json::Bool(b)) => *b,
        Some(Json::Num(n)) => *n != 0.0 && !n.is_nan(),
        Some(Json::Str(s)) => !s.is_empty(),
        Some(_) => true,
    }
}

fn is_space(c: char) -> bool {
    c == '\u{feff}' || (c.is_whitespace() && c != '\u{85}')
}

/// `String.prototype.trim`.
pub fn trim(text: &str) -> &str {
    text.trim_matches(is_space)
}

/// `String.length`: UTF-16 units.
pub fn len(text: &str) -> usize {
    text.encode_utf16().count()
}

/// `String(value)`, with `null` and a missing value as "".
pub fn string(value: Option<&Json>) -> String {
    match value {
        None | Some(Json::Null) => String::new(),
        Some(Json::Bool(b)) => b.to_string(),
        Some(Json::Num(n)) => number_string(*n),
        Some(Json::Str(s)) => s.clone(),
        Some(Json::Arr(a)) => a
            .iter()
            .map(|v| string(Some(v)))
            .collect::<Vec<_>>()
            .join(","),
        Some(Json::Obj(_)) => "[object Object]".to_owned(),
    }
}

/// `Number(value)`.
pub fn number(value: Option<&Json>) -> f64 {
    match value {
        None | Some(Json::Obj(_)) => f64::NAN,
        Some(Json::Null) => 0.0,
        Some(Json::Bool(b)) => f64::from(u8::from(*b)),
        Some(Json::Num(n)) => *n,
        Some(Json::Str(s)) => parse_number(s),
        Some(list @ Json::Arr(_)) => parse_number(&string(Some(list))),
    }
}

/// `Number(string)`: hex, binary and octal, `Infinity`, and `""` as 0.
pub fn parse_number(raw: &str) -> f64 {
    let text = trim(raw);
    match text {
        "" => return 0.0,
        "Infinity" | "+Infinity" => return f64::INFINITY,
        "-Infinity" => return f64::NEG_INFINITY,
        _ => {}
    }
    for (prefix, radix) in [("0x", 16), ("0b", 2), ("0o", 8)] {
        let upper = prefix.to_ascii_uppercase();
        let digits = text
            .strip_prefix(prefix)
            .or_else(|| text.strip_prefix(upper.as_str()));
        if let Some(digits) = digits {
            if digits.is_empty() {
                return f64::NAN;
            }
            return digits.chars().fold(0.0, |total, c| {
                c.to_digit(radix)
                    .map_or(f64::NAN, |d| total * f64::from(radix) + f64::from(d))
            });
        }
    }
    // Rust also reads "inf" and "nan", which JavaScript doesn't.
    let plain = text
        .chars()
        .all(|c| c.is_ascii_digit() || matches!(c, '.' | 'e' | 'E' | '+' | '-'));
    if plain {
        text.parse().unwrap_or(f64::NAN)
    } else {
        f64::NAN
    }
}

/// `Number.prototype.toString()`: the shortest digits that read back the
/// same, in exponent form from 1e21 and below 1e-6.
pub fn number_string(n: f64) -> String {
    if n.is_nan() {
        return "NaN".to_owned();
    }
    if n.is_infinite() {
        return if n > 0.0 { "Infinity" } else { "-Infinity" }.to_owned();
    }
    if n == 0.0 {
        return "0".to_owned();
    }
    if n < 0.0 {
        return format!("-{}", number_string(-n));
    }
    // Rust's `{:e}` is the shortest form too: "1.2345e2".
    let scientific = format!("{n:e}");
    let (mantissa, exponent) = scientific.split_once('e').unwrap_or((&scientific, "0"));
    let digits = mantissa.replace('.', "");
    let exponent: i32 = exponent.parse().unwrap_or(0);
    let count = digits.len() as i32;
    let point = exponent + 1;
    if count <= point && point <= 21 {
        return format!("{digits}{}", "0".repeat((point - count) as usize));
    }
    if 0 < point && point <= 21 {
        let (whole, rest) = digits
            .split_at_checked(point as usize)
            .unwrap_or((&digits, ""));
        return format!("{whole}.{rest}");
    }
    if -6 < point && point <= 0 {
        return format!("0.{}{digits}", "0".repeat(-point as usize));
    }
    let sign = if exponent < 0 { '-' } else { '+' };
    format!("{mantissa}e{sign}{}", exponent.abs())
}

/// `Number.prototype.toFixed`: rounds the exact binary value, ties away from
/// zero.
pub fn to_fixed(n: f64, decimals: i64) -> String {
    let places = decimals.clamp(0, 100) as usize;
    if n.is_nan() {
        return "NaN".to_owned();
    }
    if n.is_infinite() || n.abs() >= 1e21 {
        return number_string(n);
    }
    let x = n.abs();
    let sign = if n < 0.0 { "-" } else { "" };
    // Rust rounds an exact tie to even and JavaScript rounds it up. Extra
    // digits show a true tie: only an exact halfway value ends in "5000…".
    let wide = format!("{x:.*}", places + 30);
    let kept_len = wide.len() - 30;
    let (kept, tail) = wide.split_at_checked(kept_len).unwrap_or((&wide, ""));
    let tie = tail
        .strip_prefix('5')
        .is_some_and(|rest| rest.chars().all(|c| c == '0'));
    if tie {
        return format!("{sign}{}", next_up(kept.trim_end_matches('.')));
    }
    format!("{sign}{x:.places$}")
}

/// "0.12" to "0.13", "9.99" to "10.00".
fn next_up(text: &str) -> String {
    let mut out: Vec<char> = Vec::with_capacity(text.len() + 1);
    let mut carry = true;
    for c in text.chars().rev() {
        out.push(match (carry, c.to_digit(10)) {
            (true, Some(9)) => '0',
            (true, Some(d)) => {
                carry = false;
                char::from_digit(d + 1, 10).unwrap_or(c)
            }
            _ => c,
        });
    }
    if carry {
        out.push('1');
    }
    out.iter().rev().collect()
}

/// `Math.round`: halves go toward positive infinity.
pub fn round(x: f64) -> f64 {
    if !x.is_finite() {
        return x;
    }
    let floor = x.floor();
    if x - floor >= 0.5 { floor + 1.0 } else { floor }
}

/// `String.prototype.slice`, counting UTF-16 units.
pub fn slice(text: &str, start: f64, end: Option<f64>) -> String {
    let units: Vec<u16> = text.encode_utf16().collect();
    let size = units.len() as f64;
    let clamp = |v: f64| -> usize {
        if v.is_nan() {
            return 0;
        }
        let v = v.trunc();
        let v = if v < 0.0 { size + v } else { v };
        v.clamp(0.0, size) as usize
    };
    let from = clamp(start);
    let to = end.map_or(units.len(), clamp);
    units
        .get(from..to)
        .map(String::from_utf16_lossy)
        .unwrap_or_default()
}

/// `slice(0, max)` of a string: at most this many UTF-16 units.
pub fn clip(text: &str, max: usize) -> String {
    if len(text) <= max {
        return text.to_owned();
    }
    slice(text, 0.0, Some(max as f64))
}
