//! BD's form rules, ported from the server's validator and the shared
//! condition module.
//!
//! The server runs all of this again on submit and has the last word. Running
//! it here first means a visitor hears "this is required" next to the field,
//! and never hears something the server would contradict. So these follow the
//! server line for line, quirks included.

use std::collections::{BTreeMap, HashSet};
use std::sync::{Arc, LazyLock};

use regex::{Regex, RegexBuilder};

use super::data_generated::CONSUMER_EMAIL_DOMAINS;
use super::js::{self, Json, Object};
use super::schema::{
    Clause, ConditionRule, Field, fields_by_id, is_layout_only, is_static_or_layout,
};
use super::units;

type Fields = [Arc<Field>];

const MAX_STRING: usize = 50_000;
const MAX_TEXTAREA: usize = 200_000;
pub const MAX_ARRAY: usize = 500;
const MAX_PHONE: usize = 64;
const MAX_DATE: usize = 64;
const MAX_ADDRESS_PART: usize = 512;
const MAX_NAME_PART: usize = 128;
const MAX_NAME: usize = 1024;
const MAX_NICKNAMES: usize = 20;
const MAX_FILE_PART: usize = 4096;
const MAX_ICON_NAME: usize = 64;
const MAX_RICH_TEXT: usize = 20_000;
const MAX_KEYS: usize = 500;

/// At most this many files across every file field of one submission.
pub const FORM_MAX_FILES: usize = 5;

macro_rules! patterns {
    ($($name:ident = $source:expr;)*) => {$(
        static $name: LazyLock<Option<Regex>> = LazyLock::new(|| {
            RegexBuilder::new($source).case_insensitive(true).build().ok()
        });
    )*};
}

patterns! {
    EMAIL = r"^[^\s@]+@[^\s@]+\.[^\s@]{2,}$";
    WEB = r"^(https?://)?([a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,}(?::[0-9]{1,5})?(?:[/?#]\S*)?$";
    HEX_COLOR = r"^#(?:[0-9a-f]{3}|[0-9a-f]{6})$";
    MONTH_YEAR = r"^[0-9]{4}-(0[1-9]|1[0-2])$";
    US_ZIP = r"^[0-9]{5}(-[0-9]{4})?$";
    TAGS = r"<[^>]*>";
}

fn is_match(re: &LazyLock<Option<Regex>>, text: &str) -> bool {
    re.as_ref().is_some_and(|re| re.is_match(text))
}

/// The text with its tags replaced.
pub fn strip_tags(text: &str, with: &str) -> String {
    TAGS.as_ref().map_or_else(
        || text.to_owned(),
        |re| re.replace_all(text, with).into_owned(),
    )
}

// The author's own pattern

/// JavaScript's `\d` and `\w` are ASCII and `[` is plain inside a class;
/// Rust's regex reads them differently, so say what JavaScript means.
fn from_js_pattern(source: &str) -> String {
    let mut out = String::with_capacity(source.len() + 8);
    let mut chars = source.chars().peekable();
    let mut in_class = false;
    while let Some(c) = chars.next() {
        match c {
            '\\' => match (chars.next(), in_class) {
                (Some('d'), false) => out.push_str("[0-9]"),
                (Some('d'), true) => out.push_str("0-9"),
                (Some('w'), false) => out.push_str("[A-Za-z0-9_]"),
                (Some('w'), true) => out.push_str("A-Za-z0-9_"),
                (Some('D'), false) => out.push_str("[^0-9]"),
                (Some('W'), false) => out.push_str("[^A-Za-z0-9_]"),
                (Some(other), _) => out.extend(['\\', other]),
                (None, _) => out.push('\\'),
            },
            '[' if in_class => out.push_str("\\["),
            '&' | '~' if in_class => out.extend(['\\', c]),
            '[' => {
                in_class = true;
                out.push('[');
                if chars.next_if_eq(&'^').is_some() {
                    out.push('^');
                }
            }
            ']' => {
                in_class = false;
                out.push(']');
            }
            other => out.push(other),
        }
    }
    out
}

/// A bare pattern, or a `/pattern/flags` literal.
fn author_pattern(raw: &str) -> Option<fancy_regex::Regex> {
    let text = js::trim(raw);
    let (source, flags) = text
        .strip_prefix('/')
        .and_then(|rest| rest.rsplit_once('/'))
        .filter(|(_, flags)| flags.chars().all(|c| "dgimsuvy".contains(c)))
        .unwrap_or((text, ""));
    fancy_regex::RegexBuilder::new(&from_js_pattern(source))
        .case_insensitive(flags.contains('i'))
        .multi_line(flags.contains('m'))
        .dot_matches_new_line(flags.contains('s'))
        // An author's pattern runs on a visitor's text: give up early.
        .backtrack_limit(100_000)
        .build()
        .ok()
}

/// A broken pattern, or one that runs too long, never blocks a submission.
fn matches_pattern(pattern: Option<&str>, text: &str) -> bool {
    pattern
        .filter(|p| !p.is_empty())
        .and_then(author_pattern)
        .is_none_or(|re| re.is_match(text).unwrap_or(true))
}

// Conditions

/// Turns a rule and the raw value it points at into the value compared: a
/// chosen record's column, when the rule names one.
pub type Matcher<'a> = &'a dyn Fn(&ConditionRule, Option<&Json>) -> Option<Json>;

/// The values a rule reads.
#[derive(Clone, Copy)]
pub struct Scope<'a> {
    pub values: &'a Object,
    pub matcher: Option<Matcher<'a>>,
}

impl<'a> Scope<'a> {
    pub fn plain(values: &'a Object) -> Self {
        Scope {
            values,
            matcher: None,
        }
    }

    fn within(self, values: &'a Object) -> Self {
        Scope { values, ..self }
    }

    fn value(&self, rule: &ConditionRule) -> Option<Json> {
        let raw = self
            .values
            .get(rule.field_id.as_deref().unwrap_or_default());
        match self.matcher {
            Some(matcher) if rule.match_field.is_some() => matcher(rule, raw),
            _ => raw.cloned(),
        }
    }
}

fn eval_clause(value: Option<&Json>, operator: &str, target: &str) -> bool {
    let text = || js::string(value);
    match operator {
        "eq" => text() == target,
        "neq" => text() != target,
        "contains" => text().to_lowercase().contains(&target.to_lowercase()),
        "gt" => js::number(value) > js::parse_number(target),
        "lt" => js::number(value) < js::parse_number(target),
        "is_empty" => js::is_blank(value),
        "is_not_empty" => !js::is_blank(value),
        _ => true,
    }
}

pub fn clauses(rule: &ConditionRule) -> Vec<Clause> {
    match (&rule.clauses, &rule.operator) {
        (Some(clauses), _) if !clauses.is_empty() => clauses.clone(),
        (_, Some(operator)) => vec![Clause {
            operator: operator.clone(),
            value: rule.value.clone(),
        }],
        _ => Vec::new(),
    }
}

pub fn condition_holds(rule: Option<&ConditionRule>, scope: Scope<'_>) -> bool {
    let Some(rule) = rule.filter(|r| r.field_id.is_some()) else {
        return true;
    };
    let clauses = clauses(rule);
    if clauses.is_empty() {
        return true;
    }
    let value = scope.value(rule);
    let test = |c: &Clause| {
        eval_clause(
            value.as_ref(),
            &c.operator,
            c.value.as_deref().unwrap_or_default(),
        )
    };
    if rule.matching.as_deref() == Some("any") {
        clauses.iter().any(test)
    } else {
        clauses.iter().all(test)
    }
}

/// Only a `condition_block` or an `input_group` can be hidden by a rule.
pub fn is_visible(field: &Field, scope: Scope<'_>) -> bool {
    !matches!(field.kind.as_str(), "condition_block" | "input_group")
        || condition_holds(field.condition.as_ref(), scope)
}

/// One step holding everything, or one per visible top-level element, so a
/// hidden page is skipped rather than shown blank.
pub fn steps(fields: &Fields, consecutive: bool, scope: Scope<'_>) -> Vec<Vec<Arc<Field>>> {
    if !consecutive {
        return vec![fields.to_vec()];
    }
    fields
        .iter()
        .filter(|f| is_visible(f, scope))
        .map(|f| vec![f.clone()])
        .collect()
}

// Emptiness

fn member<'a>(value: Option<&'a Json>, key: &str) -> Option<&'a Json> {
    value.and_then(|v| v.get(key))
}

pub fn is_empty(field: &Field, value: Option<&Json>) -> bool {
    let no_list = || value.and_then(Json::as_arr).is_none_or(<[Json]>::is_empty);
    let no_text = || value.and_then(Json::as_str).is_none_or(str::is_empty);
    let lacks = |keys: &[&str]| keys.iter().any(|k| !js::truthy(member(value, k)));
    let no_part = |key: &str| {
        member(value, key)
            .and_then(Json::as_str)
            .is_none_or(|s| js::trim(s).is_empty())
    };
    match field.kind.as_str() {
        "checkbox" | "tags" | "file_upload" => no_list(),
        "collection_select" if field.records_multi() => no_list(),
        "choice_cards" if field.cards_multi() => no_list(),
        "collection_select" | "choice_cards" | "month_year" => no_text(),
        "rich_text_input" => value
            .and_then(Json::as_str)
            .is_none_or(|s| js::trim(&strip_tags(s, "")).is_empty()),
        // Consent is empty until it's exactly true. Otherwise any explicit
        // choice, true or false, is an answer.
        "boolean" if field.must_be_true => value != Some(&Json::Bool(true)),
        "boolean" => value.and_then(Json::as_bool).is_none(),
        "schedule" => {
            let slot = member(value, "slotStartAt")
                .and_then(Json::as_str)
                .is_some_and(|s| !s.is_empty());
            let asap = member(value, "asap") == Some(&Json::Bool(true));
            let any = |key| {
                member(value, key)
                    .and_then(Json::as_arr)
                    .is_some_and(|a| !a.is_empty())
            };
            !(slot || asap || any("days") || any("times"))
        }
        "multi_populator" => !value
            .and_then(Json::as_arr)
            .is_some_and(|entries| entries.iter().any(entry_has_value)),
        "date_range" => lacks(&["start", "end"]),
        "address" => lacks(&["line1", "city", "state", "zip"]),
        "name" => no_part("first") || no_part("last"),
        "time_picker" => match field.time_mode() {
            "time_block" => lacks(&["start", "end"]),
            "appointment" => lacks(&["date", "time"]),
            _ => js::is_blank(value),
        },
        "star_rating" => value.and_then(Json::as_num).is_none_or(|n| n <= 0.0),
        // 0 is a real answer here: very unhappy.
        "happiness_rating" => value.and_then(Json::as_num).is_none(),
        "measurement" => member(value, "value").and_then(Json::as_num).is_none(),
        "url" => member(value, "url")
            .and_then(Json::as_str)
            .is_none_or(str::is_empty),
        _ => js::is_blank(value),
    }
}

fn entry_has_value(entry: &Json) -> bool {
    entry.as_obj().is_some_and(|o| {
        o.values().any(|v| match v {
            Json::Null => false,
            Json::Str(s) => !s.is_empty(),
            Json::Arr(a) => !a.is_empty(),
            _ => true,
        })
    })
}

// Value checks

type Checked = Result<(), &'static str>;

fn text_of(value: &Json, max: usize) -> Result<&str, &'static str> {
    let text = value.as_str().ok_or("type")?;
    if js::len(text) > max {
        return Err("max");
    }
    Ok(text)
}

fn list_of(value: &Json, max: usize) -> Result<&[Json], &'static str> {
    let list = value.as_arr().ok_or("type")?;
    if list.len() > max {
        return Err("max");
    }
    Ok(list)
}

fn ensure(ok: bool, reason: &'static str) -> Checked {
    if ok { Ok(()) } else { Err(reason) }
}

fn bounded(object: &Object, max: usize) -> bool {
    object.values().all(|v| match v {
        Json::Str(s) => js::len(s) <= max,
        Json::Arr(_) | Json::Obj(_) => false,
        _ => true,
    })
}

/// Why a value doesn't fit its field, or nothing when it does. The reasons
/// are the server's. An empty value always passes: whether an answer is
/// needed is the required check's job.
pub fn validate(field: &Field, value: Option<&Json>) -> Option<String> {
    let value = value.filter(|v| !js::is_blank(Some(v)))?;
    if field.kind == "multi_populator" {
        return validate_entries(field, value).err();
    }
    check(field, value).err().map(str::to_owned)
}

fn validate_entries(field: &Field, value: &Json) -> Result<(), String> {
    let known = entry_fields(&field.children);
    for entry in list_of(value, field.max_entries())? {
        let entry = entry.as_obj().ok_or("type")?;
        if entry.len() > MAX_KEYS {
            return Err("max".to_owned());
        }
        for (key, value) in entry {
            let child = known.get(key).ok_or("options")?;
            if let Some(reason) = validate(child, Some(value)) {
                let label = if child.label.is_empty() {
                    key
                } else {
                    &child.label
                };
                return Err(format!("{label}: {reason}"));
            }
        }
    }
    Ok(())
}

fn check(field: &Field, value: &Json) -> Checked {
    match field.kind.as_str() {
        "email" => {
            let text = text_of(value, MAX_STRING)?;
            ensure(is_match(&EMAIL, text), "format")?;
            let business = field.email.as_ref().and_then(|e| e.business_only) == Some(true);
            ensure(!(business && is_consumer_email(text)), "business_email")
        }
        "url" => {
            let object = value.as_obj().ok_or("type")?;
            let Some(url) = object.get("url").filter(|u| !js::is_blank(Some(u))) else {
                return Ok(());
            };
            ensure(
                is_match(&WEB, js::trim(text_of(url, MAX_STRING)?)),
                "format",
            )?;
            if let Some(verified) = object.get("verified") {
                let known = matches!(verified.as_str(), Some("unverified" | "safe" | "unsafe"));
                ensure(known, "options")?;
            }
            ensure(bounded(object, MAX_STRING), "type")
        }
        "phone" => {
            let text = text_of(value, MAX_PHONE)?;
            check_pattern(field, text)?;
            let digits: String = text.chars().filter(char::is_ascii_digit).collect();
            if field.phone.as_ref().and_then(|p| p.international) == Some(true) {
                return ensure((7..=15).contains(&digits.len()), "format");
            }
            let ten = digits.len() == 10 || (digits.len() == 11 && digits.starts_with('1'));
            ensure(ten, "format")
        }
        "number" | "slider" | "stepper" => check_number(field, value),
        "star_rating" => {
            let n = value.as_num().ok_or("type")?;
            ensure(n >= 0.0 && n <= field.max_stars() + 0.0001, "max")
        }
        // Five faces, 0 to 4; nothing else is a face.
        "happiness_rating" => {
            let n = value.as_num().ok_or("type")?;
            ensure(n.fract() == 0.0 && (0.0..=4.0).contains(&n), "options")
        }
        "boolean" => ensure(value.as_bool().is_some(), "type"),
        "select" | "radio" => {
            let text = text_of(value, MAX_STRING)?;
            ensure(is_option(field, text), "options")
        }
        "checkbox" => {
            for item in list_of(value, MAX_ARRAY)? {
                ensure(is_option(field, item.as_str().ok_or("type")?), "options")?;
            }
            Ok(())
        }
        "tags" => check_texts(value),
        "collection_select" if field.records_multi() => check_texts(value),
        "collection_select" => text_of(value, MAX_STRING).map(drop),
        "rich_text_input" => text_of(value, MAX_RICH_TEXT).map(drop),
        "month_year" => ensure(
            is_match(&MONTH_YEAR, value.as_str().ok_or("type")?),
            "format",
        ),
        "color_picker" => ensure(
            is_match(&HEX_COLOR, value.as_str().ok_or("type")?),
            "format",
        ),
        "icon_select" => {
            let text = text_of(value, MAX_ICON_NAME)?;
            let word = |w: &str| {
                !w.is_empty()
                    && w.chars()
                        .all(|c| c.is_ascii_lowercase() || c.is_ascii_digit())
            };
            ensure(text.split('-').all(word), "format")?;
            let allowed = field.icon.as_ref().and_then(|i| i.allowed_icons.as_ref());
            ensure(
                allowed.is_none_or(|a| a.is_empty() || a.iter().any(|i| i == text)),
                "options",
            )
        }
        "image_input" => {
            let text = text_of(value, MAX_STRING)?;
            ensure(is_match(&WEB, js::trim(text)), "format")
        }
        "service_selector" => {
            let offered = field.service_options();
            for item in list_of(value, MAX_ARRAY)? {
                let id = item.as_str().ok_or("type")?;
                ensure(
                    offered.is_empty() || offered.iter().any(|o| o.id == id),
                    "options",
                )?;
            }
            Ok(())
        }
        "choice_cards" => {
            let cards = field.card_options();
            let offered = |label: &str| cards.is_empty() || cards.iter().any(|c| c.label == label);
            if field.cards_multi() {
                for item in list_of(value, MAX_ARRAY)? {
                    ensure(offered(item.as_str().ok_or("type")?), "options")?;
                }
                return Ok(());
            }
            ensure(offered(text_of(value, MAX_STRING)?), "options")
        }
        "file_upload" => check_files(field, value),
        "currency" => {
            let n = value.as_num().filter(|n| !n.is_nan()).ok_or("type")?;
            let config = field.currency.clone().unwrap_or_default();
            ensure(config.allow_negative == Some(true) || n >= 0.0, "format")?;
            ensure(
                config.allow_decimal != Some(false) || n.fract() == 0.0,
                "format",
            )
        }
        "measurement" => check_measurement(field, value),
        "date_range" => ensure(bounded(value.as_obj().ok_or("type")?, MAX_DATE), "type"),
        "time_picker" if field.time_mode() == "simple" => text_of(value, MAX_DATE).map(drop),
        "time_picker" => ensure(bounded(value.as_obj().ok_or("type")?, MAX_DATE), "type"),
        "address" => {
            let object = value.as_obj().ok_or("type")?;
            ensure(bounded(object, MAX_ADDRESS_PART), "type")?;
            // An address left blank has no ZIP to check.
            let zip = object.get("zip").and_then(Json::as_str).map(js::trim);
            ensure(
                zip.is_none_or(|z| z.is_empty() || is_match(&US_ZIP, z)),
                "format",
            )
        }
        "name" => check_name(value),
        "schedule" => check_schedule(value),
        _ => match value {
            Json::Num(_) | Json::Bool(_) => Ok(()),
            Json::Str(_) => {
                let max = if field.kind == "textarea" {
                    MAX_TEXTAREA
                } else {
                    MAX_STRING
                };
                check_pattern(field, text_of(value, max)?)
            }
            _ => Err("type"),
        },
    }
}

fn check_pattern(field: &Field, text: &str) -> Checked {
    ensure(
        matches_pattern(field.regex_pattern.as_deref(), text),
        "regex",
    )
}

fn is_option(field: &Field, text: &str) -> bool {
    field.allow_custom == Some(true)
        || field
            .options
            .as_ref()
            .is_none_or(|options| options.iter().any(|o| o == text))
}

fn check_texts(value: &Json) -> Checked {
    for item in list_of(value, MAX_ARRAY)? {
        text_of(item, MAX_STRING)?;
    }
    Ok(())
}

fn check_number(field: &Field, value: &Json) -> Checked {
    let n = match value {
        Json::Num(n) => *n,
        Json::Str(s) if !js::trim(s).is_empty() => js::parse_number(s),
        _ => f64::NAN,
    };
    if n.is_nan() {
        return Err("type");
    }
    if field.kind == "number" {
        ensure(
            field.allow_decimal != Some(false) || n.fract() == 0.0,
            "format",
        )?;
        ensure(field.allow_negative != Some(false) || n >= 0.0, "min")?;
    }
    let (min, max) = number_limits(field);
    ensure(min.is_none_or(|min| n >= min), "min")?;
    ensure(max.is_none_or(|max| n <= max), "max")
}

/// The least and most a number field takes.
pub fn number_limits(field: &Field) -> (Option<f64>, Option<f64>) {
    let set = field.validation.clone().unwrap_or_default();
    let slider = field.slider.clone().unwrap_or_default();
    (set.min.or(slider.min), set.max.or(slider.max))
}

fn check_files(field: &Field, value: &Json) -> Checked {
    for item in list_of(value, field.max_files().min(MAX_ARRAY))? {
        let file = item.as_obj().ok_or("type")?;
        for key in ["storageId", "url", "name", "mimeType"] {
            if let Some(part) = file.get(key) {
                text_of(part, MAX_FILE_PART)?;
            }
        }
        if let Some(size) = file.get("size") {
            ensure(size.as_num().is_some(), "type")?;
        }
    }
    Ok(())
}

fn check_measurement(field: &Field, value: &Json) -> Checked {
    let object = value.as_obj().ok_or("type")?;
    let Some(amount) = object.get("value").filter(|v| !js::is_blank(Some(v))) else {
        return Ok(());
    };
    let n = amount.as_num().filter(|n| !n.is_nan()).ok_or("type")?;
    let unit = object.get("unit").and_then(Json::as_str).ok_or("type")?;
    let config = field.unit.clone().unwrap_or_default();
    if let Some(category) = units::category(config.category.as_deref()) {
        ensure(units::contains(category, unit), "options")?;
    }
    ensure(
        config.allow_decimal != Some(false) || n.fract() == 0.0,
        "format",
    )?;
    ensure(bounded(object, MAX_DATE), "type")
}

fn check_name(value: &Json) -> Checked {
    for (key, part) in value.as_obj().ok_or("type")? {
        let max = match key.as_str() {
            "full" | "short" => MAX_NAME,
            "prefix" | "first" | "middle" | "last" | "suffix" => MAX_NAME_PART,
            "nicknames" => continue,
            _ => return Err("options"),
        };
        if !part.is_null() {
            text_of(part, max)?;
        }
    }
    match value.get("nicknames") {
        None | Some(Json::Null) => Ok(()),
        Some(text @ Json::Str(_)) => text_of(text, MAX_NAME).map(drop),
        Some(list) => {
            for item in list_of(list, MAX_NICKNAMES)? {
                text_of(item, MAX_NAME_PART)?;
            }
            Ok(())
        }
    }
}

fn check_schedule(value: &Json) -> Checked {
    let object = value.as_obj().ok_or("type")?;
    if let Some(slot) = object.get("slotStartAt") {
        let text = text_of(slot, MAX_DATE)?;
        ensure(crate::dates::parse(text).is_some(), "format")?;
    }
    if let Some(asap) = object.get("asap") {
        ensure(asap.as_bool().is_some(), "type")?;
    }
    for key in ["days", "times"] {
        if let Some(list) = object.get(key) {
            for item in list_of(list, MAX_ARRAY)? {
                text_of(item, MAX_DATE)?;
            }
        }
    }
    if let Some(notes) = object.get("notes") {
        text_of(notes, MAX_STRING)?;
    }
    Ok(())
}

/// The fields a repeater's entry may carry, by id and by output key.
fn entry_fields(children: &Fields) -> BTreeMap<String, Arc<Field>> {
    fn walk(nodes: &Fields, out: &mut BTreeMap<String, Arc<Field>>) {
        for field in nodes {
            if !is_layout_only(&field.kind) {
                out.insert(field.id.clone(), field.clone());
                if let Some(key) = &field.key {
                    out.insert(key.clone(), field.clone());
                }
            }
            if field.kind != "multi_populator" {
                walk(&field.children, out);
            }
        }
    }
    let mut out = BTreeMap::new();
    walk(children, &mut out);
    out
}

fn is_consumer_email(email: &str) -> bool {
    let host = email
        .rsplit_once('@')
        .map(|(_, host)| js::trim(host).to_lowercase())
        .unwrap_or_default();
    CONSUMER_EMAIL_DOMAINS.contains(&host.as_str())
        || host.ends_with(".gmail.com")
        || host.ends_with(".googlemail.com")
}

// Walking the whole form

/// A field with a problem.
#[derive(Clone, Debug, PartialEq)]
pub struct Problem {
    pub id: String,
    pub label: String,
    /// Unique per entry: the id, or `repeater[2].child` inside a repeater.
    /// Errors are kept under this.
    pub path: String,
    pub reason: String,
}

fn problem(field: &Field, prefix: &str, reason: &str, fallback: &str) -> Problem {
    let label = if field.label.is_empty() {
        fallback
    } else {
        &field.label
    };
    Problem {
        id: field.id.clone(),
        label: label.to_owned(),
        path: format!("{prefix}{}", field.id),
        reason: reason.to_owned(),
    }
}

/// Every required field with no answer under the current conditions: hidden
/// blocks ask nothing, an either/or needs one side, and a required repeater
/// needs an entry with its own required fields filled.
pub fn find_missing(fields: &Fields, data: &Object, matcher: Option<Matcher<'_>>) -> Vec<Problem> {
    let values = with_derived(fields, data);
    let mut out = Vec::new();
    let scope = Scope {
        values: &values,
        matcher,
    };
    walk_required(fields, scope, "", &mut out);
    out
}

fn walk_required(nodes: &Fields, scope: Scope<'_>, prefix: &str, out: &mut Vec<Problem>) {
    for field in nodes {
        match field.kind.as_str() {
            "condition_block" | "input_group" | "flex_row" => {
                if is_visible(field, scope) {
                    walk_required(&field.children, scope, prefix, out);
                }
            }
            "or_condition" => {
                let answered: Vec<_> = field
                    .children
                    .iter()
                    .filter(|child| has_value(std::slice::from_ref(child), scope))
                    .cloned()
                    .collect();
                if answered.is_empty() && !field.children.is_empty() {
                    out.push(problem(field, prefix, "required", "Either side required"));
                }
                walk_required(&answered, scope, prefix, out);
            }
            "multi_populator" => {
                let filled: Vec<_> = entries(scope, field)
                    .iter()
                    .enumerate()
                    .filter(|(_, entry)| entry_has_value(entry))
                    .filter_map(|(i, entry)| Some((i, entry.as_obj()?)))
                    .collect();
                if field.required && filled.is_empty() {
                    let fallback = "At least one entry required";
                    out.push(problem(field, prefix, "required", fallback));
                }
                for (index, entry) in filled {
                    let prefix = format!("{prefix}{}[{index}].", field.id);
                    walk_required(&field.children, scope.within(entry), &prefix, out);
                }
            }
            kind if is_static_or_layout(kind) => {}
            _ => {
                let needed = field.required || field.must_be_true;
                if needed && is_empty(field, scope.values.get(&field.id)) {
                    out.push(problem(field, prefix, "required", "Untitled"));
                }
            }
        }
    }
}

fn entries<'a>(scope: Scope<'a>, field: &Field) -> &'a [Json] {
    scope
        .values
        .get(&field.id)
        .and_then(Json::as_arr)
        .unwrap_or_default()
}

/// Whether anything under these nodes is answered: which side of an
/// either/or the visitor chose.
fn has_value(nodes: &Fields, scope: Scope<'_>) -> bool {
    nodes.iter().any(|field| match field.kind.as_str() {
        "condition_block" | "input_group" | "flex_row" | "or_condition" => {
            is_visible(field, scope) && has_value(&field.children, scope)
        }
        kind if is_static_or_layout(kind) => false,
        _ => !is_empty(field, scope.values.get(&field.id)),
    })
}

/// Every visible answer that doesn't fit its field. Each entry of a repeater
/// is checked field by field, so the message lands on the entry's own field.
pub fn find_invalid(fields: &Fields, data: &Object, matcher: Option<Matcher<'_>>) -> Vec<Problem> {
    let values = with_derived(fields, data);
    let mut out = Vec::new();
    let scope = Scope {
        values: &values,
        matcher,
    };
    walk_values(fields, scope, "", &mut out);
    out
}

fn walk_values(nodes: &Fields, scope: Scope<'_>, prefix: &str, out: &mut Vec<Problem>) {
    for field in nodes {
        match field.kind.as_str() {
            "condition_block" | "input_group" | "flex_row" | "or_condition" => {
                if is_visible(field, scope) {
                    walk_values(&field.children, scope, prefix, out);
                }
            }
            "multi_populator" => {
                let entries = entries(scope, field);
                if entries.len() > field.max_entries() {
                    out.push(problem(field, prefix, "max", ""));
                }
                for (index, entry) in entries.iter().enumerate() {
                    if let Some(entry) = entry.as_obj() {
                        let prefix = format!("{prefix}{}[{index}].", field.id);
                        walk_values(&field.children, scope.within(entry), &prefix, out);
                    }
                }
            }
            kind if is_layout_only(kind) || kind == "calculation" => {}
            _ => {
                let value = scope.values.get(&field.id);
                if !is_pending_upload(value)
                    && let Some(reason) = value_problem(field, value)
                {
                    out.push(problem(field, prefix, &reason, ""));
                }
            }
        }
    }
}

/// `validate`, plus what the server doesn't check but a visitor should hear:
/// a range that ends before it starts.
pub fn value_problem(field: &Field, value: Option<&Json>) -> Option<String> {
    validate(field, value).or_else(|| range_problem(field, value).map(str::to_owned))
}

fn range_problem(field: &Field, value: Option<&Json>) -> Option<&'static str> {
    let part = |key| {
        member(value, key)
            .and_then(Json::as_str)
            .filter(|s| !s.is_empty())
    };
    let (start, end) = (part("start")?, part("end")?);
    match field.kind.as_str() {
        "date_range" if end < start => Some("range_order"),
        "date_range"
            if end == start
                && field.date_range.as_ref().and_then(|d| d.allow_same_day) == Some(false) =>
        {
            Some("range_same_day")
        }
        "time_picker" if field.time_mode() == "time_block" && end <= start => Some("range_order"),
        _ => None,
    }
}

/// Concurrent reveal: the children up to and including the first that still
/// has a required answer missing.
pub fn reveal_count(children: &Fields, data: &Object) -> usize {
    children
        .iter()
        .position(|child| !find_missing(std::slice::from_ref(child), data, None).is_empty())
        .map_or(children.len(), |i| i + 1)
}

// Derived values

/// The answers plus every value a condition can point at besides them: hidden
/// references (which mirror their source once it's complete), each exploded
/// checkbox option, and the parts of a month/year and of a name.
pub fn with_derived(fields: &Fields, data: &Object) -> Object {
    let by_id = fields_by_id(fields);
    let mut out = data.clone();
    for field in by_id.values().filter(|f| f.kind == "reference_value") {
        let source = field
            .reference_field_id
            .as_ref()
            .and_then(|id| by_id.get(id));
        let mirrored = source.and_then(|source| {
            let value = data.get(&source.id);
            let complete = !is_empty(source, value)
                && matches_pattern(source.regex_pattern.as_deref(), &js::string(value));
            value.filter(|_| complete).cloned()
        });
        out.insert(field.id.clone(), mirrored.unwrap_or_default());
    }
    let answers = out.clone();
    for field in by_id.values() {
        let value = answers.get(&field.id);
        let mut put = |part: &str, value: Option<Json>| {
            out.insert(format!("{}::{part}", field.id), value.unwrap_or_default());
        };
        match field.kind.as_str() {
            "checkbox" if field.explode_options => {
                let picked = value.map(Json::strings).unwrap_or_default();
                let options = field.options.as_deref().unwrap_or_default();
                for (key, option) in option_keys(&key_base(field), options) {
                    put(&key, Some(Json::Bool(picked.contains(option))));
                }
            }
            "month_year" if field.explode_month_year => {
                let parts = month_year_parts(value);
                put("year", parts.map(|p| Json::Num(p.0)));
                put("month", parts.map(|p| Json::Num(p.1)));
            }
            "name" => {
                let config = field.name.clone().unwrap_or_default();
                for (part, shown) in [
                    ("first", None),
                    ("last", None),
                    ("full", None),
                    ("short", None),
                    ("prefix", Some(config.prefix)),
                    ("middle", Some(config.middle)),
                    ("suffix", Some(config.suffix)),
                    ("nicknames", Some(config.nicknames)),
                ] {
                    if shown.is_none_or(|on| on == Some(true)) {
                        put(part, name_part(value, part).map(Json::Str));
                    }
                }
            }
            _ => {}
        }
    }
    out
}

fn key_base(field: &Field) -> String {
    field
        .output_key
        .clone()
        .unwrap_or_else(|| to_output_key(&field.label))
}

fn month_year_parts(value: Option<&Json>) -> Option<(f64, f64)> {
    let (year, month) = js::trim(value?.as_str()?).split_once('-')?;
    let digits = |s: &str, sizes: &[usize]| {
        (sizes.contains(&s.len()) && s.chars().all(|c| c.is_ascii_digit()))
            .then(|| s.parse::<f64>().ok())
            .flatten()
    };
    Some((digits(year, &[4])?, digits(month, &[1, 2])?))
}

fn name_part(value: Option<&Json>, part: &str) -> Option<String> {
    let name = value?.as_obj()?;
    let own = name.get(part).and_then(Json::as_str).map(str::to_owned);
    let own = own.filter(|s| !s.is_empty());
    match part {
        "full" => own.or_else(|| Some(full_name(name))),
        "short" => own.or_else(|| Some(short_name(name))),
        "nicknames" => {
            let list = name.get("nicknames")?.as_arr()?;
            Some(
                list.iter()
                    .map(|v| js::string(Some(v)))
                    .collect::<Vec<_>>()
                    .join(", "),
            )
        }
        _ => own,
    }
    .filter(|s| !s.is_empty())
}

/// "Best time to reach:" to `bestTimeToReach`; "" when nothing is usable.
pub fn to_output_key(raw: &str) -> String {
    let mut key = String::new();
    for word in raw
        .split(|c: char| !c.is_ascii_alphanumeric())
        .filter(|w| !w.is_empty())
    {
        let word = word.to_ascii_lowercase();
        key.push_str(&if key.is_empty() { word } else { capital(&word) });
    }
    if key.starts_with(|c: char| c.is_ascii_digit()) {
        key.insert(0, '_');
    }
    key
}

/// The text with its first letter upper-cased.
fn capital(text: &str) -> String {
    let mut chars = text.chars();
    chars
        .next()
        .map(|first| first.to_uppercase().chain(chars).collect())
        .unwrap_or_default()
}

fn option_keys<'a>(base: &str, options: &'a [String]) -> Vec<(String, &'a String)> {
    let mut used = HashSet::new();
    options
        .iter()
        .map(|option| {
            let own = Some(to_output_key(option)).filter(|k| !k.is_empty());
            let plain = format!("{base}{}", capital(own.as_deref().unwrap_or("option")));
            let mut key = plain.clone();
            let mut n = 2;
            while !used.insert(key.clone()) {
                key = format!("{plain}{n}");
                n += 1;
            }
            (key, option)
        })
        .collect()
}

// Names

const NAME_PARTS: [&str; 5] = ["prefix", "first", "middle", "last", "suffix"];

fn joined_name(name: &Object, parts: &[&str]) -> String {
    parts
        .iter()
        .filter_map(|part| name.get(*part)?.as_str())
        .map(js::trim)
        .filter(|s| !s.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
}

fn full_name(name: &Object) -> String {
    joined_name(name, &NAME_PARTS)
}

fn short_name(name: &Object) -> String {
    joined_name(name, &["first", "last"])
}

/// Trimmed parts, nicknames as a list, `full` and `short` worked out again.
fn normalize_name(name: &Object) -> Json {
    let mut out = Object::new();
    for part in NAME_PARTS {
        let text = name.get(part).and_then(Json::as_str).map(js::trim);
        if let Some(text) = text.filter(|t| !t.is_empty()) {
            out.insert(part.to_owned(), text.into());
        }
    }
    let nicknames: Vec<Json> = match name.get("nicknames") {
        Some(Json::Str(s)) => s.split(',').map(str::to_owned).collect(),
        Some(list) => list.strings(),
        None => Vec::new(),
    }
    .iter()
    .map(|n| js::trim(n))
    .filter(|n| !n.is_empty())
    .map(Json::from)
    .collect();
    if !nicknames.is_empty() {
        out.insert("nicknames".to_owned(), Json::Arr(nicknames));
    }
    let (full, short) = (full_name(&out), short_name(&out));
    out.insert("full".to_owned(), full.into());
    out.insert("short".to_owned(), short.into());
    Json::Obj(out)
}

// Starting values and the payload

/// What each field holds before the visitor touches it.
pub fn seed(fields: &Fields) -> Object {
    fn walk(nodes: &Fields, out: &mut Object) {
        for field in nodes {
            let holds = !is_layout_only(&field.kind) && field.kind != "calculation";
            if holds && let Some(value) = default_value(field) {
                out.insert(field.id.clone(), value);
            }
            if field.kind != "multi_populator" {
                walk(&field.children, out);
            }
        }
    }
    let mut out = Object::new();
    walk(fields, &mut out);
    out
}

fn blanks(keys: &[&str]) -> Json {
    Json::Obj(keys.iter().map(|k| ((*k).to_owned(), "".into())).collect())
}

/// A field's starting value, or nothing for one that starts unanswered.
pub fn default_value(field: &Field) -> Option<Json> {
    let empty_list = || Json::Arr(Vec::new());
    Some(match field.kind.as_str() {
        "checkbox" | "tags" => empty_list(),
        "choice_cards" if field.cards_multi() => empty_list(),
        "choice_cards" => "".into(),
        "collection_select" if field.records_multi() => empty_list(),
        "multi_populator" => Json::Arr(vec![Json::Obj(Object::new())]),
        "measurement" => {
            let config = field.unit.clone().unwrap_or_default();
            let category = units::category_or_length(config.category.as_deref())?;
            let unit = config
                .default_unit
                .or_else(|| category.units.first().map(|(unit, _)| (*unit).to_owned()))
                .unwrap_or_default();
            Json::Obj(Object::from([
                ("value".to_owned(), "".into()),
                ("unit".to_owned(), unit.into()),
                ("baseUnit".to_owned(), category.base_unit.into()),
            ]))
        }
        "boolean" => Json::Bool(field.default_value == Some(Json::Bool(true))),
        "number" | "stepper" | "star_rating" => Json::Num(0.0),
        // Where the thumb is drawn: 0 under a higher minimum would submit a
        // value the visitor never chose.
        "slider" => Json::Num(field.slider.as_ref().and_then(|s| s.min).unwrap_or(0.0)),
        // 0 is a real answer here, so an unanswered rating stays unset.
        "happiness_rating" => return None,
        "date_range" => blanks(&["start", "end"]),
        "time_picker" => match field.time_mode() {
            "time_block" => blanks(&["start", "end"]),
            "appointment" => blanks(&["date", "time"]),
            _ => "".into(),
        },
        _ => match &field.default_value {
            Some(text @ Json::Str(_)) => text.clone(),
            _ => "".into(),
        },
    })
}

/// What travels: values under their published keys, each repeater entry the
/// same way, names normalized. Hidden references stay behind, since the
/// server would refuse them as unknown.
pub fn payload(fields: &Fields, data: &Object) -> Object {
    fn values_of(nodes: &Fields, out: &mut BTreeMap<String, Arc<Field>>) {
        for field in nodes {
            let holds = !is_static_or_layout(&field.kind) || field.kind == "stepper";
            if holds {
                out.insert(field.id.clone(), field.clone());
            }
            if field.kind != "multi_populator" {
                values_of(&field.children, out);
            }
        }
    }
    fn remap(all: &BTreeMap<String, Arc<Field>>, nodes: &Fields, data: &Object) -> Object {
        let mut known = BTreeMap::new();
        values_of(nodes, &mut known);
        let mut out = Object::new();
        for (id, value) in data {
            if all.get(id).is_some_and(|f| is_layout_only(&f.kind)) {
                continue;
            }
            let Some(field) = known.get(id) else {
                out.insert(id.clone(), value.clone());
                continue;
            };
            let value = match (field.kind.as_str(), value) {
                ("multi_populator", Json::Arr(entries)) => Json::Arr(
                    entries
                        .iter()
                        .map(|entry| match entry {
                            Json::Obj(o) => Json::Obj(remap(all, &field.children, o)),
                            other => other.clone(),
                        })
                        .collect(),
                ),
                ("name", Json::Obj(name)) => normalize_name(name),
                _ => value.clone(),
            };
            out.insert(field.key.clone().unwrap_or_else(|| id.clone()), value);
        }
        out
    }
    remap(&fields_by_id(fields), fields, data)
}

// Uploads

/// A picked file waiting for submit: a placeholder in the values, so the
/// required check and the file count see it.
pub fn is_pending_upload(value: Option<&Json>) -> bool {
    member(value, "pending") == Some(&Json::Bool(true))
        && member(value, "localId").and_then(Json::as_str).is_some()
}

fn type_allowed(name: &str, mime: &str, allowed: &[String]) -> bool {
    if allowed.is_empty() {
        return true;
    }
    let mime = mime.to_lowercase();
    let extension = name
        .rsplit_once('.')
        .map(|(_, e)| format!(".{}", e.to_lowercase()))
        .unwrap_or_default();
    // A photo straight off an iPhone is HEIC and its video is QuickTime, so
    // "images" and "videos" take those too.
    let images = allowed
        .iter()
        .any(|a| a.starts_with("image/") && !a.contains("heic"));
    let videos = allowed.iter().any(|a| a.starts_with("video/"));
    let from_phone = (images
        && (["image/heic", "image/heif"].contains(&mime.as_str())
            || [".heic", ".heif"].contains(&extension.as_str())))
        || (videos && (mime == "video/quicktime" || extension == ".mov"));
    from_phone
        || allowed.iter().any(|raw| {
            let rule = raw.trim().to_lowercase();
            if rule.starts_with('.') {
                return extension == rule;
            }
            match rule.strip_suffix('*') {
                Some(prefix) if prefix.ends_with('/') => mime.starts_with(prefix),
                _ => !rule.is_empty() && mime == rule,
            }
        })
}

/// Why a picked file is refused, in the web renderer's words.
pub fn file_problem(
    name: &str,
    mime: &str,
    size: usize,
    allowed: &[String],
    max_mb: Option<f64>,
) -> Option<String> {
    if !type_allowed(name, mime, allowed) {
        let what = if mime.is_empty() { name } else { mime };
        return Some(format!("File type not allowed: {what}"));
    }
    let max = max_mb.filter(|max| *max > 0.0 && size as f64 > max * 1024.0 * 1024.0)?;
    Some(format!(
        "\"{name}\" exceeds the {} MB limit.",
        js::number_string(max)
    ))
}

// Hints for the browser

macro_rules! autofill {
    ($($source:expr => $token:expr,)*) => {
        static AUTOFILL: LazyLock<Vec<(Regex, &'static str)>> = LazyLock::new(|| {
            [$(($source, $token),)*]
                .into_iter()
                .filter_map(|(source, token)| {
                    let re = RegexBuilder::new(source).case_insensitive(true).build().ok()?;
                    Some((re, token))
                })
                .collect()
        });
    };
}

autofill! {
    r"first[\s_-]?name|given[\s_-]?name" => "given-name",
    r"last[\s_-]?name|family[\s_-]?name|surname" => "family-name",
    r"full[\s_-]?name|your[\s_-]?name|^name$|contact[\s_-]?name" => "name",
    r"company|organi[sz]ation|business[\s_-]?name|employer" => "organization",
    r"job[\s_-]?title|position|occupation" => "organization-title",
    r"web[\s_-]?site|homepage|\burl\b" => "url",
    r"address[\s_-]?line[\s_-]?2|apartment|\bapt\b|\bsuite\b|\bunit\b" => "address-line2",
    r"street|address[\s_-]?line[\s_-]?1|^address1?$|street[\s_-]?address" => "street-address",
    r"\bcity\b|\btown\b" => "address-level2",
    r"\bstate\b|province|region" => "address-level1",
    r"\bzip\b|postal|post[\s_-]?code" => "postal-code",
    r"\bcountry\b" => "country-name",
    r"birth|\bdob\b" => "bday",
    r"work[\s_-]?phone|office[\s_-]?phone|company[\s_-]?phone|mobile|cell" => "tel",
}

/// The `autocomplete` token for a field: the author's own, or one worked out
/// from its type, key and label.
pub fn autocomplete(field: &Field) -> Option<String> {
    if let Some(own) = field.autocomplete.as_ref().filter(|a| !a.is_empty()) {
        return Some(own.clone());
    }
    let known = match field.kind.as_str() {
        "email" => "email",
        "phone" => "tel",
        "url" => "url",
        _ => {
            let words = format!(
                "{} {}",
                field.key.as_deref().unwrap_or_default(),
                field.label
            );
            AUTOFILL.iter().find(|(re, _)| re.is_match(&words))?.1
        }
    };
    Some(known.to_owned())
}

/// A cell of a `check` column: yes, no, or its own text.
pub fn table_check(cell: &str) -> Option<bool> {
    match cell.trim().to_lowercase().as_str() {
        "yes" | "y" | "true" | "1" | "x" | "✓" | "✔" | "check" => Some(true),
        "no" | "n" | "false" | "0" | "-" | "–" | "—" | "" => Some(false),
        _ => None,
    }
}
