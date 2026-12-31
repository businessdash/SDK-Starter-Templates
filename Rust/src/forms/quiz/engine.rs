//! Taking a quiz, as plain state in and state out. Times are epoch
//! milliseconds.

use std::collections::{BTreeMap, HashSet};
use std::sync::Arc;

use serde::{Deserialize, Serialize};
use serde_json::Value;

use super::scoring::{self, QuestionResult, Score, option_labels};
use super::words::{Words, fill};
use crate::forms::js::{self, Json, Object};
use crate::forms::rules::{self, strip_tags};
use crate::forms::schema::Field;

#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub enum Feedback {
    /// Each answer locks and its verdict shows before moving on.
    Immediate,
    /// Every verdict shows after the whole quiz is sent.
    #[default]
    End,
}

/// How a quiz is shown and taken.
#[derive(Clone, Debug)]
pub struct Options {
    pub fields: Vec<Arc<Field>>,
    /// Which fields are questions. Nothing: every field with an answer key.
    pub question_ids: Option<Vec<String>>,
    pub feedback: Feedback,
    pub passing_score: Option<f64>,
    pub show_timer: bool,
    /// A countdown; the quiz sends itself at zero.
    pub time_limit_minutes: Option<f64>,
    /// False is interview mode: a thank-you, never a score.
    pub show_score: bool,
    /// Results wait for the invited account.
    pub results_locked: bool,
    pub sign_in_href: Option<String>,
    pub shuffle_choices: bool,
    pub shuffle_questions: bool,
    /// What the shuffle is built from: one taker, one order.
    pub seed: Option<String>,
    /// Local runs: ask only this many.
    pub question_limit: Option<f64>,
    pub allow_dont_know: bool,
    /// End feedback only: every question on one page.
    pub all_on_one_page: bool,
    /// Graded and timed here.
    pub local: bool,
    pub can_restart: bool,
    pub words: Words,
}

impl Default for Options {
    fn default() -> Self {
        Options {
            fields: Vec::new(),
            question_ids: None,
            feedback: Feedback::End,
            passing_score: None,
            show_timer: false,
            time_limit_minutes: None,
            show_score: true,
            results_locked: false,
            sign_in_href: None,
            shuffle_choices: false,
            shuffle_questions: false,
            seed: None,
            question_limit: None,
            allow_dont_know: false,
            all_on_one_page: false,
            local: false,
            can_restart: false,
            words: Words::default(),
        }
    }
}

impl Options {
    /// Reads the TypeScript engine's `QuizOptions`, for the parity test.
    pub fn from_value(v: &Value) -> Self {
        let flag = |key: &str| v.get(key).and_then(Value::as_bool);
        let text = |key: &str| v.get(key).and_then(Value::as_str).map(str::to_owned);
        let number = |key: &str| v.get(key).and_then(Value::as_f64);
        Options {
            fields: Field::list(v.get("fields")),
            question_ids: v
                .get("questionFieldIds")
                .and_then(|ids| serde_json::from_value(ids.clone()).ok()),
            feedback: feedback_mode(text("feedbackMode").as_deref()),
            passing_score: number("passingScore"),
            show_timer: flag("showTimer") == Some(true),
            time_limit_minutes: number("timeLimitMinutes"),
            show_score: flag("showScore") != Some(false),
            results_locked: flag("resultsLocked") == Some(true),
            sign_in_href: text("signInHref"),
            shuffle_choices: flag("shuffleChoices") == Some(true),
            shuffle_questions: flag("shuffleQuestions") == Some(true),
            seed: text("seed"),
            question_limit: number("questionLimit"),
            allow_dont_know: flag("allowDontKnow") == Some(true),
            all_on_one_page: text("layout").as_deref() == Some("all"),
            local: flag("local") == Some(true),
            can_restart: flag("canRestart") == Some(true),
            words: Words::default(),
        }
    }
}

pub fn feedback_mode(name: Option<&str>) -> Feedback {
    if name == Some("immediate") {
        Feedback::Immediate
    } else {
        Feedback::End
    }
}

/// `Options` with the questions arranged and the defaults filled in.
#[derive(Clone, Debug)]
pub struct Config {
    pub questions: Vec<Arc<Field>>,
    pub feedback: Feedback,
    pub passing_score: f64,
    pub timed: bool,
    pub time_limit_minutes: Option<f64>,
    pub show_score: bool,
    pub results_locked: bool,
    pub sign_in_href: Option<String>,
    pub allow_dont_know: bool,
    pub all_on_one_page: bool,
    pub local: bool,
    pub can_restart: bool,
    pub words: Words,
}

impl Config {
    pub fn new(options: &Options, seed: &str) -> Self {
        let limit = options
            .time_limit_minutes
            .filter(|m| m.is_finite() && *m > 0.0)
            .map(f64::floor);
        Config {
            questions: arrange(options, seed),
            feedback: options.feedback,
            passing_score: options
                .passing_score
                .filter(|p| p.is_finite())
                .unwrap_or(80.0),
            timed: options.show_timer || limit.is_some(),
            time_limit_minutes: limit,
            show_score: options.show_score,
            results_locked: options.results_locked,
            sign_in_href: options.sign_in_href.clone(),
            allow_dont_know: options.allow_dont_know,
            all_on_one_page: options.feedback == Feedback::End && options.all_on_one_page,
            local: options.local,
            can_restart: options.can_restart,
            words: options.words.clone(),
        }
    }

    pub fn question(&self, id: &str) -> Option<&Arc<Field>> {
        self.questions.iter().find(|q| q.id == id)
    }
}

// Questions, choices and order

pub fn is_multiple_choice(field: &Field) -> bool {
    matches!(
        field.kind.as_str(),
        "radio" | "checkbox" | "multi_select" | "choice_cards"
    ) && !option_labels(field).is_empty()
}

/// Several answers may be picked.
pub fn is_multi_select(field: &Field) -> bool {
    matches!(field.kind.as_str(), "checkbox" | "multi_select")
        || (field.kind == "choice_cards" && field.cards_multi())
}

fn question_fields(fields: &[Arc<Field>], ids: Option<&HashSet<&String>>) -> Vec<Arc<Field>> {
    let mut out = Vec::new();
    for field in fields {
        let id = field.raw.get("id").and_then(Value::as_str);
        let asked = match (id, ids) {
            (None | Some(""), _) => false,
            (_, Some(ids)) => ids.contains(&field.id),
            _ => js::truthy(field.raw.get("quizAnswerKey").map(Json::from).as_ref()),
        };
        if asked {
            out.push(field.clone());
        }
        out.extend(question_fields(&field.children, ids));
    }
    out
}

/// FNV-1a over the text's bytes: the shuffle's seed.
pub fn seed_hash(text: &str) -> u32 {
    text.bytes().fold(0x811C_9DC5, |hash: u32, byte| {
        (hash ^ u32::from(byte)).wrapping_mul(0x0100_0193)
    })
}

/// A shuffled `0..count` (Fisher-Yates over mulberry32): the same order for
/// the same seed in every BD SDK.
pub fn seeded_order(count: usize, seed: &str) -> Vec<usize> {
    let mut order: Vec<usize> = (0..count).collect();
    let mut state = seed_hash(seed);
    let mut next = || {
        state = state.wrapping_add(0x6D2B_79F5);
        let mut t = state;
        t = (t ^ (t >> 15)).wrapping_mul(t | 1);
        t ^= t.wrapping_add((t ^ (t >> 7)).wrapping_mul(t | 61));
        t ^ (t >> 14)
    };
    for i in (1..count).rev() {
        let j = (u64::from(next()) * (i as u64 + 1)) >> 32;
        order.swap(i, j as usize);
    }
    order
}

fn reorder<T: Clone>(items: &[T], order: &[usize]) -> Vec<T> {
    if items.len() != order.len() {
        return items.to_vec();
    }
    order
        .iter()
        .filter_map(|i| items.get(*i).cloned())
        .collect()
}

/// A question with its options shuffled. Labels and grading ids move
/// together, so answers still score the same.
fn shuffled_choices(field: &Arc<Field>, seed: &str) -> Arc<Field> {
    let fixed = field
        .raw
        .get("quizKeepChoiceOrder")
        .and_then(Value::as_bool)
        == Some(true);
    if fixed || !is_multiple_choice(field) {
        return field.clone();
    }
    let order = seeded_order(option_labels(field).len(), &format!("{seed}:{}", field.id));
    let mut raw = field.raw.clone();
    let mut shuffle = |pointer: &str| {
        if let Some(Value::Array(items)) = raw.pointer_mut(pointer) {
            *items = reorder(items, &order);
        }
    };
    if field.kind == "choice_cards" {
        shuffle("/choiceConfig/options");
    } else {
        shuffle("/options");
    }
    shuffle("/quizOptionIds");
    Arc::new(Field::from_value(&raw))
}

fn arrange(options: &Options, seed: &str) -> Vec<Arc<Field>> {
    let ids = options
        .question_ids
        .as_ref()
        .map(|ids| ids.iter().collect());
    let mut questions = question_fields(&options.fields, ids.as_ref());
    if options.shuffle_questions {
        let order = seeded_order(questions.len(), &format!("{seed}:questions"));
        questions = reorder(&questions, &order);
    }
    if options.local
        && let Some(limit) = options.question_limit.filter(|l| *l >= 1.0)
    {
        questions.truncate(limit as usize);
    }
    if options.shuffle_choices {
        questions = questions
            .iter()
            .map(|q| shuffled_choices(q, seed))
            .collect();
    }
    questions
}

// State

#[derive(Clone, Copy, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Pending {
    Start,
    Lock,
    Submit,
}

/// A finished attempt. The numbers are missing when BD keeps them back.
#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Completion {
    pub status: String,
    pub results: Vec<QuestionResult>,
    pub points_earned: Option<f64>,
    pub points_possible: Option<f64>,
    pub score_percent: Option<f64>,
    pub provisional_score_percent: Option<f64>,
    pub passed: Option<bool>,
    pub id: Option<String>,
    pub submitted_at: Option<Json>,
    pub timed_out: Option<bool>,
    pub duration_seconds: Option<f64>,
}

impl Completion {
    fn scored(score: Score, timed_out: bool, duration_seconds: Option<f64>) -> Self {
        Completion {
            status: score.status,
            results: score.results,
            points_earned: Some(score.points_earned),
            points_possible: Some(score.points_possible),
            score_percent: score.score_percent,
            provisional_score_percent: Some(score.provisional_score_percent),
            passed: score.passed,
            timed_out: Some(timed_out),
            duration_seconds,
            ..Completion::default()
        }
    }
}

/// BD's answer to "start the clock". Times are ISO text or epoch ms.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct StartInfo {
    pub started_at: Option<Json>,
    pub deadline_at: Option<Json>,
    pub server_now: f64,
}

/// Where a resumed quiz was left.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Initial {
    pub answers: Option<Object>,
    pub results: Option<Vec<QuestionResult>>,
    pub completion: Option<Completion>,
    pub started_at: Option<Json>,
    pub deadline_at: Option<Json>,
    pub server_now: Option<f64>,
    pub dont_know: Option<Vec<String>>,
}

/// Everything that changes while a quiz is taken.
#[derive(Clone, Debug, Default, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct State {
    pub index: usize,
    pub answers: Object,
    pub dont_know: Vec<String>,
    pub results: Vec<QuestionResult>,
    /// The current question's verdict is on screen.
    pub revealed: bool,
    pub completion: Option<Completion>,
    pub started_at: Option<f64>,
    pub deadline_at: Option<f64>,
    /// BD's clock minus this one's, ms.
    pub clock_offset: f64,
    /// Local runs: time spent looking at verdicts, when the clock stops.
    pub paused_ms: f64,
    pub reveal_started_at: Option<f64>,
    pub pending: Option<Pending>,
    pub error: Option<String>,
    pub field_errors: BTreeMap<String, String>,
    /// Time ran out and the quiz is being (or has been) sent.
    pub time_up: bool,
}

impl State {
    pub fn result(&self, id: &str) -> Option<&QuestionResult> {
        self.results.iter().find(|r| r.field_id == id)
    }

    pub fn busy(&self) -> bool {
        self.pending.is_some() || self.completion.is_some()
    }

    fn settled(mut self) -> Self {
        self.pending = None;
        self.error = None;
        self
    }
}

/// What `advance` asks of its caller besides showing the new state.
#[derive(Clone, Debug)]
pub enum Step {
    None,
    Lock { field_id: String, answer: Json },
    Submit,
}

fn timestamp(value: Option<&Json>) -> Option<f64> {
    match value? {
        Json::Num(n) => n.is_finite().then_some(*n),
        Json::Str(s) => crate::dates::parse(s),
        _ => None,
    }
}

pub fn initial_state(config: &Config, initial: Initial, now: f64) -> State {
    let results = initial.results.unwrap_or_default();
    let first_open = config
        .questions
        .iter()
        .position(|q| !results.iter().any(|r| r.field_id == q.id));
    let all_locked = first_open.is_none() && !config.questions.is_empty();
    State {
        index: first_open.unwrap_or(config.questions.len().saturating_sub(1)),
        answers: initial.answers.unwrap_or_default(),
        dont_know: initial.dont_know.unwrap_or_default(),
        results,
        revealed: config.feedback == Feedback::Immediate && all_locked,
        completion: initial.completion,
        started_at: timestamp(initial.started_at.as_ref()),
        deadline_at: timestamp(initial.deadline_at.as_ref()),
        clock_offset: initial.server_now.map_or(0.0, |server| server - now),
        ..State::default()
    }
}

/// BD's clock now.
pub fn clock(state: &State, now: f64) -> f64 {
    now + state.clock_offset
}

fn is_locked(config: &Config, state: &State, id: &str) -> bool {
    config.feedback == Feedback::Immediate && state.result(id).is_some()
}

fn empty_answer(field: &Field) -> Json {
    if is_multi_select(field) {
        Json::Arr(Vec::new())
    } else {
        "".into()
    }
}

pub fn set_answer(config: &Config, state: &State, id: &str, value: Json) -> State {
    let mut next = state.clone();
    if state.busy() || is_locked(config, state, id) || config.question(id).is_none() {
        return next;
    }
    next.answers.insert(id.to_owned(), value);
    next.dont_know.retain(|other| other != id);
    next.field_errors.remove(id);
    next.error = None;
    next
}

/// Whether "I don't know" is offered on this question.
pub fn offers_dont_know(config: &Config, field: &Field) -> bool {
    config.allow_dont_know && is_multiple_choice(field) && !field.required
}

pub fn choose_dont_know(config: &Config, state: &State, id: &str) -> State {
    let Some(field) = config
        .question(id)
        .filter(|f| offers_dont_know(config, f) && !state.busy() && !is_locked(config, state, id))
    else {
        return state.clone();
    };
    let mut next = set_answer(config, state, id, empty_answer(field));
    next.dont_know.push(id.to_owned());
    next
}

fn missing(config: &Config, state: &State, fields: &[Arc<Field>]) -> BTreeMap<String, String> {
    fields
        .iter()
        .filter(|f| f.required && rules::is_empty(f, state.answers.get(&f.id)))
        .map(|f| {
            let label = if f.label.is_empty() {
                "This question"
            } else {
                &f.label
            };
            let message = fill(config.words.required, &[("label", label)]);
            (f.id.clone(), message)
        })
        .collect()
}

/// The main button. With immediate feedback: lock the answer, then move on or
/// finish. Otherwise: the next question, or send.
pub fn advance(config: &Config, state: &State, now: f64) -> (State, Step) {
    let mut next = state.clone();
    let not_started = config.timed && state.started_at.is_none();
    let Some(question) = config.questions.get(state.index) else {
        return (next, Step::None);
    };
    if state.busy() || not_started {
        return (next, Step::None);
    }
    let last = state.index + 1 >= config.questions.len();
    if config.feedback == Feedback::Immediate && state.revealed {
        next = end_reveal_pause(state, now);
        if last {
            next.pending = Some(Pending::Submit);
            next.error = None;
            return (next, Step::Submit);
        }
        next.index += 1;
        next.revealed = false;
        return (next, Step::None);
    }
    let one = std::slice::from_ref(question);
    let asked = if config.all_on_one_page {
        config.questions.as_slice()
    } else {
        one
    };
    let errors = missing(config, state, asked);
    let complete = errors.is_empty();
    next.field_errors = errors;
    if !complete {
        return (next, Step::None);
    }
    next.error = None;
    if config.feedback == Feedback::Immediate {
        next.pending = Some(Pending::Lock);
        let answer = state.answers.get(&question.id).filter(|a| !a.is_null());
        let step = Step::Lock {
            field_id: question.id.clone(),
            answer: answer.cloned().unwrap_or_else(|| empty_answer(question)),
        };
        return (next, step);
    }
    if !config.all_on_one_page && !last {
        next.index += 1;
        return (next, Step::None);
    }
    next.pending = Some(Pending::Submit);
    (next, Step::Submit)
}

/// End feedback, one at a time: the previous question.
pub fn back(config: &Config, state: &State) -> State {
    let mut next = state.clone();
    let can = !state.busy() && config.feedback == Feedback::End && !config.all_on_one_page;
    if can && state.index > 0 {
        next.index -= 1;
        next.field_errors.clear();
        next.error = None;
    }
    next
}

pub fn started(state: &State, info: &StartInfo, now: f64) -> State {
    let mut next = state.clone().settled();
    next.clock_offset = info.server_now - now;
    next.started_at = timestamp(info.started_at.as_ref());
    next.deadline_at = timestamp(info.deadline_at.as_ref());
    next
}

pub fn local_start(config: &Config, now: f64) -> StartInfo {
    StartInfo {
        started_at: Some(Json::Num(now)),
        deadline_at: config
            .time_limit_minutes
            .map(|minutes| Json::Num(now + minutes * 60_000.0)),
        server_now: now,
    }
}

/// A verdict arrived: show it, and stop a local clock.
pub fn locked(
    config: &Config,
    state: &State,
    field_id: &str,
    answer: Json,
    result: QuestionResult,
    now: f64,
) -> State {
    let mut next = state.clone().settled();
    next.answers.insert(field_id.to_owned(), answer);
    next.results.retain(|r| r.field_id != field_id);
    next.results.push(result);
    next.revealed = true;
    if config.local {
        next.reveal_started_at = Some(clock(state, now));
    }
    next
}

fn end_reveal_pause(state: &State, now: f64) -> State {
    let mut next = state.clone();
    if let Some(since) = next.reveal_started_at.take() {
        next.paused_ms += (clock(state, now) - since).max(0.0);
    }
    next
}

pub fn completed(state: &State, completion: Completion) -> State {
    let mut next = state.clone().settled();
    next.completion = Some(completion);
    next
}

pub fn failed(state: &State, message: &str) -> State {
    let mut next = state.clone();
    next.pending = None;
    next.error = Some(message.to_owned());
    next
}

/// Whether a local run ran out of time, and how many seconds it took.
pub fn local_timing(state: &State, now: f64) -> (bool, Option<f64>) {
    let clock = clock(state, now);
    let timed_out = state
        .deadline_at
        .is_some_and(|deadline| clock >= deadline + state.paused_ms);
    let seconds = state
        .started_at
        .map(|start| js::round((clock - start) / 1000.0).max(0.0));
    (timed_out, seconds)
}

pub fn local_completion(config: &Config, state: &State, now: f64) -> Completion {
    let score = scoring::score(&config.questions, &state.answers, config.passing_score);
    let (timed_out, seconds) = local_timing(state, now);
    Completion::scored(score, timed_out, seconds)
}

/// Grade one question here (a local run with immediate feedback).
pub fn local_result(config: &Config, field_id: &str, answer: &Json) -> Option<QuestionResult> {
    let field = config.question(field_id)?;
    let answers = Object::from([(field_id.to_owned(), answer.clone())]);
    scoring::score(std::slice::from_ref(field), &answers, config.passing_score)
        .results
        .into_iter()
        .next()
}

/// What the clock counts down to. A local run's pauses push it out.
pub fn effective_deadline(config: &Config, state: &State, now: f64) -> Option<f64> {
    let deadline = state.deadline_at?;
    if !config.local {
        return Some(deadline);
    }
    let pausing = state
        .reveal_started_at
        .map_or(0.0, |since| (clock(state, now) - since).max(0.0));
    Some(deadline + state.paused_ms + pausing)
}

/// Time is up and the quiz should be sent. True once: `time_up` records it.
pub fn deadline_passed(config: &Config, state: &State, now: f64) -> bool {
    !state.busy()
        && !state.time_up
        && effective_deadline(config, state, now)
            .is_some_and(|deadline| clock(state, now) >= deadline)
}

pub fn time_up(state: &State) -> State {
    let mut next = state.clone();
    next.time_up = true;
    next.pending = Some(Pending::Submit);
    next.error = None;
    next
}

// Printing

/// `m:ss`, or `h:mm:ss` from an hour.
pub fn duration_label(seconds: f64) -> String {
    let total = seconds.floor().max(0.0) as u64;
    let (hours, minutes, rest) = (total / 3600, total % 3600 / 60, total % 60);
    if hours > 0 {
        format!("{hours}:{minutes:02}:{rest:02}")
    } else {
        format!("{minutes}:{rest:02}")
    }
}

/// The order an answer's parts read in: JavaScript keeps the order they were
/// sent in and a sorted map doesn't.
const PART_ORDER: [&str; 19] = [
    "prefix",
    "first",
    "middle",
    "last",
    "suffix",
    "nicknames",
    "full",
    "short",
    "line1",
    "line2",
    "city",
    "state",
    "zip",
    "country",
    "value",
    "unit",
    "url",
    "start",
    "end",
];

/// An answer as one line of text.
pub fn answer_text(value: Option<&Json>, words: &Words) -> String {
    let or_none = |text: String| {
        if text.is_empty() {
            words.no_answer.to_owned()
        } else {
            text
        }
    };
    match value {
        Some(Json::Arr(items)) => or_none(
            items
                .iter()
                .map(|v| answer_text(Some(v), words))
                .collect::<Vec<_>>()
                .join(", "),
        ),
        Some(Json::Bool(b)) => if *b { words.yes } else { words.no }.to_owned(),
        Some(Json::Obj(o)) => {
            let known = PART_ORDER.iter().filter_map(|part| o.get(*part));
            let rest = o
                .iter()
                .filter(|(key, _)| !PART_ORDER.contains(&key.as_str()))
                .map(|(_, v)| v);
            let parts: Vec<String> = known
                .chain(rest)
                .filter_map(|v| match v {
                    Json::Str(s) if !js::trim(s).is_empty() => Some(s.clone()),
                    Json::Num(n) => Some(js::number_string(*n)),
                    _ => None,
                })
                .collect();
            or_none(parts.join(", "))
        }
        other => or_none(js::trim(&strip_tags(&js::string(other), " ")).to_owned()),
    }
}
