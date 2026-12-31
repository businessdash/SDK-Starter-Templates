//! Quiz grading: answer keys, accepted answers, thresholds and the reasons
//! shown. Used for the bundled sample, whose fields carry their keys. BD's own
//! quizzes arrive without them, and BD grades every answer.

use std::sync::{Arc, LazyLock};

use regex::Regex;
use serde::{Deserialize, Serialize};

use crate::forms::js::{self, Json, Object};
use crate::forms::rules::{clauses, strip_tags};
use crate::forms::schema::{ConditionRule, Field};

const PASSING_GRADE: f64 = 80.0;
const CORRECT_THRESHOLD: f64 = 85.0;
const PARTIAL_THRESHOLD: f64 = 50.0;

#[derive(Clone, Copy, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Status {
    Correct,
    PartiallyCorrect,
    PendingAi,
    Unscored,
    /// Also what a status this code doesn't know reads as.
    #[default]
    #[serde(other)]
    Incorrect,
}

#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct OptionExplanation {
    pub option_id: String,
    pub option: String,
    pub accepted: bool,
    pub explanation: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Rationale {
    pub outcome: Status,
    pub explanation: Option<String>,
    pub selected_options: Option<Vec<OptionExplanation>>,
    pub option_explanations: Option<Vec<OptionExplanation>>,
}

/// One question's verdict.
#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct QuestionResult {
    pub field_id: String,
    pub label: String,
    pub answer: Option<Json>,
    pub status: Status,
    pub points_possible: f64,
    pub points_earned: f64,
    /// Nothing while a written answer waits for review.
    pub accuracy_percent: Option<f64>,
    pub passing_grade: Option<f64>,
    pub correct_threshold: Option<f64>,
    pub partially_correct_threshold: Option<f64>,
    pub passed: Option<bool>,
    pub correct_answers: Option<Vec<String>>,
    pub rationale: Option<Rationale>,
    pub reason: Option<String>,
    /// How BD judged a written answer, passed through as sent.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub validation: Option<Json>,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Score {
    /// `scored` or `pending_ai_review`.
    pub status: String,
    pub results: Vec<QuestionResult>,
    pub points_earned: f64,
    pub points_possible: f64,
    pub score_percent: Option<f64>,
    pub provisional_score_percent: f64,
    pub passed: Option<bool>,
}

// Answer keys

struct Accepted {
    /// The key had `text` (a written answer), whatever its value.
    has_text: bool,
    text: Option<String>,
    option_id: Option<String>,
    judged_by_ai: bool,
}

impl Accepted {
    fn new(key: &Json) -> Self {
        let text = |name: &str| key.get(name).and_then(Json::as_str).map(str::to_owned);
        Accepted {
            has_text: key.get("text").is_some(),
            text: text("text"),
            option_id: text("option_id"),
            judged_by_ai: key.get("validate_with_ai") == Some(&Json::Bool(true)),
        }
    }
}

struct AnswerKey {
    accepted: Vec<Accepted>,
    no_wrong_answer: bool,
    why_right: Option<String>,
    why_wrong: Option<String>,
    why_wrong_by_option: Object,
    reason: Option<String>,
    raw: Json,
}

impl AnswerKey {
    fn of(field: &Field) -> Option<Self> {
        let raw = Json::from(field.raw.get("quizAnswerKey")?);
        if !js::truthy(Some(&raw)) {
            return None;
        }
        let answer = raw.get("answer").filter(|a| js::truthy(Some(a)));
        let more = raw
            .get("additional_accepted_answers")
            .and_then(Json::as_arr)
            .unwrap_or_default();
        let why = raw.get("rationale");
        let text = |from: Option<&Json>, name: &str| {
            from.and_then(|v| v.get(name))
                .and_then(Json::as_str)
                .map(str::to_owned)
        };
        Some(AnswerKey {
            accepted: answer.into_iter().chain(more).map(Accepted::new).collect(),
            no_wrong_answer: js::truthy(raw.get("no_wrong_answer")),
            why_right: text(why, "why_right"),
            why_wrong: text(why, "why_wrong"),
            why_wrong_by_option: why
                .and_then(|w| w.get("why_wrong_by_option_id"))
                .and_then(Json::as_obj)
                .cloned()
                .unwrap_or_default(),
            reason: text(Some(&raw), "reason"),
            raw,
        })
    }

    fn number(&self, name: &str) -> Option<f64> {
        self.raw
            .get(name)
            .and_then(Json::as_num)
            .filter(|n| n.is_finite())
    }

    fn percent(&self, name: &str, default: f64) -> f64 {
        self.number(name).map_or(default, |n| n.clamp(0.0, 100.0))
    }

    fn accepts(&self, option_id: &str) -> bool {
        self.accepted
            .iter()
            .any(|a| a.option_id.as_deref() == Some(option_id))
    }
}

/// The options' stable ids, in the order shown.
fn option_ids(field: &Field) -> Vec<String> {
    field
        .raw
        .get("quizOptionIds")
        .map(Json::from)
        .as_ref()
        .and_then(Json::as_arr)
        .unwrap_or_default()
        .iter()
        .map(|v| js::string(Some(v)))
        .collect()
}

/// The visible choices of a question, in order.
pub fn option_labels(field: &Field) -> Vec<String> {
    if field.kind == "choice_cards" {
        return field
            .card_options()
            .iter()
            .map(|o| o.label.clone())
            .collect();
    }
    field.options.clone().unwrap_or_default()
}

/// Layout, display and payment elements, never graded.
fn is_question(kind: &str) -> bool {
    !matches!(
        kind,
        "title"
            | "subtitle"
            | "separator"
            | "image"
            | "richtext"
            | "body_text"
            | "bullet_list"
            | "table"
            | "calculation"
            | "credit_card"
    )
}

// Comparing answers

static SPACES: LazyLock<Option<Regex>> = LazyLock::new(|| Regex::new(r"[\s\u{FEFF}]+").ok());

fn is_blank(value: Option<&Json>) -> bool {
    match value {
        None | Some(Json::Null) => true,
        Some(Json::Arr(a)) => a.is_empty(),
        Some(Json::Str(s)) => js::trim(&strip_tags(s, " ")).is_empty(),
        _ => false,
    }
}

/// Tags out, spaces collapsed, lower case: how two answers compare.
fn normalized(value: Option<&Json>) -> String {
    normalized_text(&js::string(value))
}

fn normalized_text(text: &str) -> String {
    let plain = strip_tags(text, " ");
    let plain = js::trim(&plain);
    SPACES
        .as_ref()
        .map_or_else(
            || plain.to_owned(),
            |re| re.replace_all(plain, " ").into_owned(),
        )
        .to_lowercase()
}

/// A reason worth showing: trimmed, bounded, and not blank.
fn clean(text: Option<&str>) -> Option<String> {
    text.map(js::trim)
        .filter(|t| !t.is_empty())
        .map(|t| js::clip(t, 2000))
}

fn accepted_label(field: &Field, accepted: &Accepted) -> Option<String> {
    if accepted.has_text {
        return clean(accepted.text.as_deref());
    }
    let id = accepted.option_id.as_ref()?;
    let labels = option_labels(field);
    let label = option_ids(field)
        .iter()
        .position(|other| other == id)
        .and_then(|i| labels.get(i));
    clean(Some(label.unwrap_or(id)))
}

fn correct_answers(field: &Field, key: &AnswerKey) -> Vec<String> {
    if key.no_wrong_answer {
        return vec!["Any non-empty response".to_owned()];
    }
    key.accepted
        .iter()
        .filter_map(|a| accepted_label(field, a))
        .collect()
}

/// A value as the list of picks it stands for.
fn picks(value: Option<&Json>) -> Vec<Option<&Json>> {
    match value {
        Some(Json::Arr(items)) => items.iter().map(Some).collect(),
        other => vec![other],
    }
}

/// The picked options as (id, label).
fn selected(field: &Field, value: Option<&Json>) -> Vec<(String, String)> {
    let labels = option_labels(field);
    let ids = option_ids(field);
    picks(value)
        .into_iter()
        .filter_map(|pick| {
            let wanted = normalized(pick);
            labels
                .iter()
                .enumerate()
                .map(|(i, label)| (ids.get(i).cloned().unwrap_or_default(), label.clone()))
                .find(|(id, label)| {
                    normalized_text(label) == wanted || normalized_text(id) == wanted
                })
        })
        .filter(|(id, label)| !id.is_empty() && !label.is_empty())
        .collect()
}

fn rationale(
    field: &Field,
    key: &AnswerKey,
    value: Option<&Json>,
    outcome: Status,
) -> Option<Rationale> {
    let why_right = clean(key.why_right.as_deref().or(key.reason.as_deref()));
    let why_wrong = clean(key.why_wrong.as_deref());
    let explained = |(option_id, option): (String, String)| {
        let accepted = key.accepts(&option_id);
        let own = key.why_wrong_by_option.get(&option_id);
        let explanation = if accepted {
            why_right.clone()
        } else {
            clean(own.and_then(Json::as_str).or(why_wrong.as_deref()))
        };
        OptionExplanation {
            option_id,
            option,
            accepted,
            explanation,
        }
    };
    let picked: Vec<_> = selected(field, value).into_iter().map(explained).collect();
    let all: Vec<_> = option_ids(field)
        .into_iter()
        .zip(option_labels(field))
        .filter(|(id, _)| !id.is_empty())
        .map(explained)
        .filter(|o| o.explanation.is_some())
        .collect();
    let explanation = if is_blank(value) || outcome == Status::Correct {
        why_right.clone()
    } else {
        let only = match picked.as_slice() {
            [one] => one.explanation.clone(),
            _ => None,
        };
        only.or_else(|| why_wrong.clone())
    };
    if explanation.is_none() && all.is_empty() && picked.iter().all(|o| o.explanation.is_none()) {
        return None;
    }
    Some(Rationale {
        outcome,
        explanation,
        selected_options: Some(picked).filter(|p| !p.is_empty()),
        option_explanations: Some(all).filter(|a| !a.is_empty()),
    })
}

fn matches(field: &Field, accepted: &Accepted, value: Option<&Json>) -> bool {
    let Some(id) = accepted.option_id.as_ref().filter(|id| !id.is_empty()) else {
        return normalized(value) == normalized_text(accepted.text.as_deref().unwrap_or_default());
    };
    let labels = option_labels(field);
    let label = option_ids(field)
        .iter()
        .position(|other| other == id)
        .and_then(|i| labels.get(i))
        .map(|l| normalized_text(l))
        .unwrap_or_default();
    let id = normalized_text(id);
    picks(value).into_iter().any(|pick| {
        let got = normalized(pick);
        got == label || got == id
    })
}

/// Whether a result's accepted answers include this choice.
pub fn is_accepted_label(result: &QuestionResult, label: &str) -> bool {
    let wanted = normalized_text(label);
    result
        .correct_answers
        .iter()
        .flatten()
        .any(|a| normalized_text(a) == wanted)
}

/// A quiz's conditions compare as grading does, not as a form's do.
fn condition_holds(rule: Option<&ConditionRule>, data: &Object) -> bool {
    let Some(rule) = rule else { return true };
    let Some(id) = rule.field_id.as_ref().filter(|id| !id.is_empty()) else {
        return true;
    };
    let current = data.get(id);
    let mut clauses = clauses(rule);
    if clauses.is_empty() {
        // An older rule with no operator means "equals".
        clauses.push(crate::forms::schema::Clause {
            operator: "eq".to_owned(),
            value: rule.value.clone(),
        });
    }
    clauses.iter().all(|clause| {
        let target = clause.value.as_deref().unwrap_or_default();
        match clause.operator.as_str() {
            "eq" => js::string(current) == target,
            "neq" => js::string(current) != target,
            "contains" => normalized(current).contains(&normalized_text(target)),
            "gt" => js::number(current) > js::parse_number(target),
            "lt" => js::number(current) < js::parse_number(target),
            "is_empty" => is_blank(current),
            "is_not_empty" => !is_blank(current),
            _ => true,
        }
    })
}

/// Grade one question.
pub fn grade(field: &Field, value: Option<&Json>, result_id: &str) -> QuestionResult {
    let label = if field.label.is_empty() {
        "Untitled question"
    } else {
        &field.label
    };
    let base = QuestionResult {
        field_id: result_id.to_owned(),
        label: label.to_owned(),
        answer: value.cloned(),
        ..QuestionResult::default()
    };
    let Some(key) = AnswerKey::of(field) else {
        return QuestionResult {
            status: Status::Unscored,
            ..base
        };
    };
    let points = key.number("points").map_or(1.0, |p| p.clamp(0.0, 1000.0));
    let correct_at = key.percent("correct_threshold", CORRECT_THRESHOLD);
    let passing = key.percent("passing_grade", PASSING_GRADE);
    let partial_at = key
        .percent("partially_correct_threshold", PARTIAL_THRESHOLD)
        .min(correct_at);
    let answered = !is_blank(value);
    let correct = if key.no_wrong_answer {
        answered
    } else {
        key.accepted.iter().any(|a| matches(field, a, value))
    };
    let waits = !correct && answered && key.accepted.iter().any(|a| a.has_text && a.judged_by_ai);
    let accuracy = (!waits).then_some(if correct { 100.0 } else { 0.0 });
    let status = match accuracy {
        None => Status::PendingAi,
        Some(a) if a >= correct_at => Status::Correct,
        Some(a) if a >= partial_at => Status::PartiallyCorrect,
        Some(_) => Status::Incorrect,
    };
    QuestionResult {
        status,
        points_possible: points,
        points_earned: accuracy.map_or(0.0, |a| points * (a / 100.0)),
        accuracy_percent: accuracy,
        passing_grade: Some(passing),
        correct_threshold: Some(correct_at),
        partially_correct_threshold: Some(partial_at),
        passed: accuracy.map(|a| a >= passing),
        correct_answers: Some(correct_answers(field, &key)).filter(|a| !a.is_empty()),
        rationale: if waits {
            None
        } else {
            rationale(field, &key, value, status)
        },
        reason: key
            .reason
            .as_deref()
            .map(js::trim)
            .filter(|r| !r.is_empty())
            .map(str::to_owned),
        ..base
    }
}

/// Score a whole submission.
pub fn score(fields: &[Arc<Field>], answers: &Object, passing_score: f64) -> Score {
    fn walk(nodes: &[Arc<Field>], scope: &Object, prefix: &str, out: &mut Vec<QuestionResult>) {
        for field in nodes {
            match field.kind.as_str() {
                "condition_block" => {
                    if condition_holds(field.condition.as_ref(), scope) {
                        walk(&field.children, scope, prefix, out);
                    }
                }
                "input_group" | "flex_row" | "or_condition" => {
                    walk(&field.children, scope, prefix, out);
                }
                "multi_populator" => {
                    let entries = scope.get(&field.id).and_then(Json::as_arr);
                    for (i, entry) in entries.unwrap_or_default().iter().enumerate() {
                        if let Some(entry) = entry.as_obj() {
                            let prefix = format!("{prefix}{}[{i}].", field.id);
                            walk(&field.children, entry, &prefix, out);
                        }
                    }
                }
                kind if is_question(kind) => {
                    let id = format!("{prefix}{}", field.id);
                    out.push(grade(field, scope.get(&field.id), &id));
                }
                _ => {}
            }
        }
    }
    let mut results = Vec::new();
    walk(fields, answers, "", &mut results);
    let scorable: Vec<_> = results.iter().filter(|r| r.points_possible > 0.0).collect();
    let possible: f64 = scorable.iter().map(|r| r.points_possible).sum();
    let earned: f64 = scorable.iter().map(|r| r.points_earned).sum();
    let provisional = if possible == 0.0 {
        0.0
    } else {
        earned / possible * 100.0
    };
    let waits = scorable.iter().any(|r| r.status == Status::PendingAi);
    let percent = (!waits).then_some(provisional);
    Score {
        status: if waits { "pending_ai_review" } else { "scored" }.to_owned(),
        points_earned: earned,
        points_possible: possible,
        score_percent: percent,
        provisional_score_percent: provisional,
        passed: percent.map(|p| p >= passing_score),
        results,
    }
}
