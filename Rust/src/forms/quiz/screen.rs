//! Exactly what a quiz screen shows, words included. `quiz_view` draws it.

use std::sync::Arc;

use serde::{Serialize, Serializer};

use super::engine::{
    self, Completion, Config, Feedback, Pending, State, answer_text, duration_label,
};
use super::scoring::{QuestionResult, Status, is_accepted_label, option_labels};
use super::words::{Words, fill};
use crate::forms::js::{self, Json};
use crate::forms::rules;
use crate::forms::schema::Field;

/// Enums the page also writes as `data-*` values.
macro_rules! names {
    ($name:ident { $($variant:ident = $text:expr),* $(,)? }) => {
        #[derive(Clone, Copy, Debug, PartialEq)]
        pub enum $name { $($variant),* }

        impl $name {
            pub fn as_str(self) -> &'static str {
                match self { $($name::$variant => $text),* }
            }
        }

        impl Serialize for $name {
            fn serialize<S: Serializer>(&self, serializer: S) -> Result<S::Ok, S::Error> {
                serializer.serialize_str(self.as_str())
            }
        }
    };
}

names!(Tone {
    Correct = "correct",
    Partial = "partial",
    Incorrect = "incorrect",
    Pending = "pending",
    Unscored = "unscored",
    Unsure = "unsure",
});
names!(ChoiceState {
    Idle = "idle",
    Selected = "selected",
    Correct = "correct",
    Incorrect = "incorrect",
    Dimmed = "dimmed",
});
names!(ActionId {
    Start = "start",
    Lock = "lock",
    Next = "next",
    Back = "back",
    Submit = "submit",
    Finish = "finish",
    Retake = "retake",
    SignIn = "signIn",
});
names!(Phase {
    Empty = "empty",
    Ready = "ready",
    Question = "question",
    All = "all",
    Feedback = "feedback",
    Done = "done",
});

#[derive(Clone, Debug, Serialize)]
pub struct Choice {
    pub letter: String,
    pub label: String,
    pub selected: bool,
    pub state: ChoiceState,
}

#[derive(Clone, Debug, Serialize)]
pub struct DontKnow {
    pub label: &'static str,
    pub selected: bool,
    pub state: ChoiceState,
}

fn as_id<S: Serializer>(field: &Arc<Field>, serializer: S) -> Result<S::Ok, S::Error> {
    serializer.serialize_str(&field.id)
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Question {
    #[serde(serialize_with = "as_id")]
    pub field: Arc<Field>,
    /// From 1, in the order asked.
    pub number: usize,
    pub label: String,
    pub value: Option<Json>,
    pub error: Option<String>,
    pub locked: bool,
    /// Lettered choices; nothing when the field is drawn as itself.
    pub choices: Option<Vec<Choice>>,
    pub multiple: bool,
    pub dont_know: Option<DontKnow>,
}

#[derive(Clone, Debug, Serialize)]
pub struct Note {
    pub option: String,
    pub explanation: String,
}

#[derive(Clone, Debug, Serialize)]
pub struct Badge {
    pub label: &'static str,
    pub tone: Tone,
}

#[derive(Clone, Debug, Serialize)]
pub struct Others {
    pub label: &'static str,
    pub items: Vec<Note>,
}

/// One verdict, as a card.
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Verdict {
    pub field_id: String,
    pub label: String,
    pub badge: Badge,
    pub accuracy: Option<String>,
    pub answer_label: &'static str,
    pub answer: String,
    pub accepted_label: &'static str,
    pub accepted: Option<String>,
    pub why_label: &'static str,
    pub why: Option<String>,
    /// Why, for each pick, when several were made.
    pub selected: Vec<Note>,
    pub others: Option<Others>,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Timer {
    pub label: &'static str,
    pub value: String,
    pub seconds: f64,
    pub countdown: bool,
    /// A minute or less left.
    pub warning: bool,
    pub paused: bool,
    pub paused_label: &'static str,
    /// Percent of the time left, for the bar.
    pub progress: Option<f64>,
}

#[derive(Clone, Debug, Serialize)]
pub struct Action {
    pub id: ActionId,
    pub label: &'static str,
    pub enabled: bool,
    pub primary: bool,
    pub href: Option<String>,
}

fn action(id: ActionId, label: &'static str, enabled: bool, primary: bool) -> Action {
    Action {
        id,
        label,
        enabled,
        primary,
        href: None,
    }
}

#[derive(Clone, Debug, Serialize)]
pub struct ReviewItem {
    pub number: usize,
    pub label: String,
    pub tone: Tone,
    pub feedback: Verdict,
}

#[derive(Clone, Debug, Serialize)]
pub struct Message {
    pub eyebrow: &'static str,
    pub title: &'static str,
    pub body: &'static str,
}

#[derive(Clone, Debug, Serialize)]
pub struct Results {
    pub eyebrow: &'static str,
    pub score: String,
    pub tally: Option<String>,
    pub summary: &'static str,
    pub message: Option<&'static str>,
    pub timing: Option<String>,
    pub passed: Option<bool>,
    pub items: Vec<ReviewItem>,
}

#[derive(Clone, Debug, Serialize)]
#[serde(tag = "kind", rename_all = "camelCase")]
pub enum Done {
    Results(Results),
    /// Interview mode: a thank-you, never a score.
    Submitted(Message),
    /// Results wait for the invited account.
    Locked(Message),
}

#[derive(Clone, Debug, Serialize)]
pub struct Ready {
    /// `hourglass` for a countdown, `clock` for elapsed time.
    pub icon: &'static str,
    pub title: &'static str,
    pub body: String,
}

#[derive(Clone, Debug, Serialize)]
pub struct Progress {
    pub position: String,
    pub note: Option<&'static str>,
    pub percent: f64,
}

#[derive(Clone, Debug, Serialize)]
pub struct Screen {
    pub phase: Phase,
    pub empty: Option<&'static str>,
    pub ready: Option<Ready>,
    pub timer: Option<Timer>,
    pub progress: Option<Progress>,
    pub notice: Option<&'static str>,
    pub questions: Vec<Question>,
    pub feedback: Option<Verdict>,
    pub done: Option<Done>,
    pub actions: Vec<Action>,
    pub error: Option<String>,
    pub busy: bool,
}

fn badge(w: &Words, status: Status, dont_know: bool) -> Badge {
    let (label, tone) = match status {
        Status::Correct => (w.correct, Tone::Correct),
        _ if dont_know => (w.dont_know, Tone::Unsure),
        Status::PartiallyCorrect => (w.partially_correct, Tone::Partial),
        Status::PendingAi => (w.pending_ai, Tone::Pending),
        Status::Unscored => (w.unscored, Tone::Unscored),
        Status::Incorrect => (w.incorrect, Tone::Incorrect),
    };
    Badge { label, tone }
}

fn verdict(w: &Words, result: &QuestionResult, dont_know: bool) -> Verdict {
    let unanswered = match &result.answer {
        None | Some(Json::Null) => true,
        Some(Json::Str(s)) => s.is_empty(),
        Some(Json::Arr(a)) => a.is_empty(),
        _ => false,
    };
    let why = result.rationale.as_ref();
    let notes = |list: Option<&Vec<super::scoring::OptionExplanation>>, wrong_only: bool| {
        list.into_iter()
            .flatten()
            .filter(|o| !(wrong_only && o.accepted))
            .filter_map(|o| {
                Some(Note {
                    option: o.option.clone(),
                    explanation: o.explanation.clone()?,
                })
            })
            .collect::<Vec<_>>()
    };
    let picked = notes(why.and_then(|r| r.selected_options.as_ref()), false);
    let others = notes(why.and_then(|r| r.option_explanations.as_ref()), true);
    Verdict {
        field_id: result.field_id.clone(),
        label: result.label.clone(),
        badge: badge(w, result.status, dont_know),
        accuracy: result
            .accuracy_percent
            .map(|p| fill(w.accurate, &[("percent", &js::number_string(js::round(p)))])),
        answer_label: w.your_answer,
        answer: if dont_know && unanswered {
            w.dont_know.to_owned()
        } else {
            answer_text(result.answer.as_ref(), w)
        },
        accepted_label: w.accepted_answer,
        accepted: result
            .correct_answers
            .as_ref()
            .filter(|a| !a.is_empty())
            .map(|a| a.join(" · ")),
        why_label: if unanswered { w.why_accepted } else { w.why },
        why: why.and_then(|r| r.explanation.clone()),
        selected: if picked.len() > 1 { picked } else { Vec::new() },
        others: (!others.is_empty()).then_some(Others {
            label: w.why_others,
            items: others,
        }),
    }
}

/// The clock as shown; nothing when there is none or it hasn't started.
fn timer(config: &Config, state: &State, now: f64) -> Option<Timer> {
    let started = state.started_at.filter(|_| config.timed)?;
    let clock = engine::clock(state, now);
    let deadline = engine::effective_deadline(config, state, now);
    let seconds = match deadline {
        Some(deadline) => ((deadline - clock) / 1000.0).ceil(),
        None => ((clock - started) / 1000.0).floor(),
    }
    .max(0.0);
    // Against the time allowed rather than the pushed-out deadline, so the
    // bar holds still through a pause.
    let progress = deadline.map(|deadline| {
        let allowed = state.deadline_at.unwrap_or(started) - started;
        if allowed > 0.0 {
            ((deadline - clock) / allowed * 100.0).clamp(0.0, 100.0)
        } else {
            0.0
        }
    });
    let countdown = deadline.is_some();
    Some(Timer {
        label: if countdown {
            config.words.time_remaining
        } else {
            config.words.elapsed_time
        },
        value: duration_label(seconds),
        seconds,
        countdown,
        warning: countdown && seconds <= 60.0,
        paused: config.local && countdown && state.revealed,
        paused_label: config.words.paused,
        progress,
    })
}

/// A to Z, then 27, 28 and so on.
fn choice_letter(index: usize) -> String {
    u8::try_from(index).ok().filter(|i| *i < 26).map_or_else(
        || (index + 1).to_string(),
        |i| char::from(b'A' + i).to_string(),
    )
}

fn choices(field: &Field, value: Option<&Json>, result: Option<&QuestionResult>) -> Vec<Choice> {
    let picked: Vec<String> = match value {
        Some(Json::Arr(items)) => items.iter().map(|v| js::string(Some(v))).collect(),
        other => vec![js::string(other)],
    };
    let scored = result
        .and_then(|r| r.correct_answers.as_ref())
        .is_some_and(|a| !a.is_empty());
    option_labels(field)
        .into_iter()
        .enumerate()
        .map(|(index, label)| {
            let selected = picked.contains(&label);
            let state = match (result, selected) {
                (Some(r), _) if scored && is_accepted_label(r, &label) => ChoiceState::Correct,
                (Some(_), true) if scored => ChoiceState::Incorrect,
                (_, true) => ChoiceState::Selected,
                (Some(_), false) => ChoiceState::Dimmed,
                (None, false) => ChoiceState::Idle,
            };
            Choice {
                letter: choice_letter(index),
                label,
                selected,
                state,
            }
        })
        .collect()
}

fn question(config: &Config, state: &State, field: &Arc<Field>, index: usize) -> Question {
    let value = state.answers.get(&field.id);
    let result = state
        .result(&field.id)
        .filter(|_| config.feedback == Feedback::Immediate);
    let chosen = state.dont_know.contains(&field.id);
    Question {
        field: field.clone(),
        number: index + 1,
        label: field.label.clone(),
        value: value.cloned(),
        error: state.field_errors.get(&field.id).cloned(),
        locked: result.is_some() || state.busy(),
        choices: engine::is_multiple_choice(field).then(|| choices(field, value, result)),
        multiple: engine::is_multi_select(field),
        dont_know: engine::offers_dont_know(config, field).then_some(DontKnow {
            label: config.words.dont_know,
            selected: chosen,
            state: match (result.is_some(), chosen) {
                (true, true) => ChoiceState::Incorrect,
                (true, false) => ChoiceState::Dimmed,
                (false, true) => ChoiceState::Selected,
                (false, false) => ChoiceState::Idle,
            },
        }),
    }
}

fn done(config: &Config, state: &State, completion: &Completion) -> Done {
    let w = &config.words;
    if !config.show_score {
        return Done::Submitted(Message {
            eyebrow: w.submitted_eyebrow,
            title: w.submitted_title,
            body: w.submitted_body,
        });
    }
    if config.results_locked {
        return Done::Locked(Message {
            eyebrow: w.locked_eyebrow,
            title: w.locked_title,
            body: w.locked_body,
        });
    }
    let percent = completion
        .score_percent
        .or(completion.provisional_score_percent)
        .unwrap_or(0.0);
    let percent = js::round(percent);
    let scorable = completion
        .results
        .iter()
        .filter(|r| r.points_possible > 0.0);
    let total = scorable.clone().count();
    let correct = scorable.filter(|r| r.status == Status::Correct).count();
    let waits = completion.status == "pending_ai_review";
    let timed_out = completion.timed_out == Some(true);
    let timing = (timed_out || completion.duration_seconds.is_some()).then(|| {
        let label = if timed_out {
            w.time_limit_reached
        } else {
            w.completed
        };
        completion.duration_seconds.map_or_else(
            || label.to_owned(),
            |s| {
                fill(
                    w.in_duration,
                    &[("label", label), ("duration", &duration_label(s))],
                )
            },
        )
    });
    Done::Results(Results {
        eyebrow: w.results_eyebrow,
        score: format!("{}%", js::number_string(percent)),
        tally: (total > 0).then(|| {
            fill(
                w.tally,
                &[
                    ("correct", &correct.to_string()),
                    ("total", &total.to_string()),
                ],
            )
        }),
        summary: match completion.passed {
            _ if waits => w.provisional,
            Some(true) => w.passed,
            _ => w.not_passed,
        },
        message: (!waits).then_some(match percent {
            p if p >= 90.0 => w.message_excellent,
            p if p >= 75.0 => w.message_solid,
            p if p >= 50.0 => w.message_getting_there,
            _ => w.message_keep_going,
        }),
        timing,
        passed: completion.passed,
        items: completion
            .results
            .iter()
            .enumerate()
            .map(|(index, result)| {
                let feedback = verdict(w, result, state.dont_know.contains(&result.field_id));
                ReviewItem {
                    number: index + 1,
                    label: result.label.clone(),
                    tone: feedback.badge.tone,
                    feedback,
                }
            })
            .collect(),
    })
}

/// Exactly what the screen shows now.
pub fn screen(config: &Config, state: &State, now: f64) -> Screen {
    let w = &config.words;
    let mut view = Screen {
        phase: Phase::Empty,
        empty: None,
        ready: None,
        timer: None,
        progress: None,
        notice: None,
        questions: Vec::new(),
        feedback: None,
        done: None,
        actions: Vec::new(),
        error: state.error.clone(),
        busy: state.pending.is_some(),
    };
    let count = config.questions.len();

    if let Some(completion) = &state.completion {
        let done = done(config, state, completion);
        let locked = matches!(done, Done::Locked(_));
        if let Some(href) = config.sign_in_href.as_ref().filter(|_| locked) {
            view.actions.push(Action {
                href: Some(href.clone()),
                ..action(ActionId::SignIn, w.locked_action, true, true)
            });
        }
        if config.can_restart {
            view.actions
                .push(action(ActionId::Retake, w.retake, true, !locked));
        }
        view.phase = Phase::Done;
        view.done = Some(done);
        return view;
    }

    let index = state.index.min(count.saturating_sub(1));
    let Some(field) = config.questions.get(index) else {
        view.empty = Some(w.empty);
        return view;
    };
    let idle = state.pending.is_none();

    if config.timed && state.started_at.is_none() {
        view.phase = Phase::Ready;
        view.ready = Some(Ready {
            icon: if config.time_limit_minutes.is_some() {
                "hourglass"
            } else {
                "clock"
            },
            title: w.ready_title,
            body: match config.time_limit_minutes {
                None => w.ready_elapsed.to_owned(),
                Some(1.0) => w.ready_limit_one.to_owned(),
                Some(minutes) => fill(
                    w.ready_limit_many,
                    &[("minutes", &js::number_string(minutes))],
                ),
            },
        });
        let label = if state.pending == Some(Pending::Start) {
            w.starting
        } else {
            w.start
        };
        view.actions = vec![action(ActionId::Start, label, idle, true)];
        return view;
    }

    view.timer = timer(config, state, now);
    let submitting = state.pending == Some(Pending::Submit);
    let submit = action(
        ActionId::Submit,
        if submitting { w.submitting } else { w.submit },
        idle,
        true,
    );
    let notice = if config.show_score {
        w.end_notice
    } else {
        w.end_notice_hidden
    };
    let share = |part: usize| part as f64 / count as f64 * 100.0;

    if config.all_on_one_page {
        let answered = config
            .questions
            .iter()
            .filter(|q| {
                !rules::is_empty(q, state.answers.get(&q.id)) || state.dont_know.contains(&q.id)
            })
            .count();
        view.phase = Phase::All;
        view.progress = Some(Progress {
            position: fill(
                w.answered_of,
                &[
                    ("answered", &answered.to_string()),
                    ("total", &count.to_string()),
                ],
            ),
            note: None,
            percent: share(answered),
        });
        view.notice = Some(notice);
        view.questions = config
            .questions
            .iter()
            .enumerate()
            .map(|(i, q)| question(config, state, q, i))
            .collect();
        view.actions = vec![submit];
        return view;
    }

    let last = index + 1 >= count;
    let position = fill(
        w.question_of,
        &[
            ("number", &(index + 1).to_string()),
            ("total", &count.to_string()),
        ],
    );
    view.questions = vec![question(config, state, field, index)];

    if config.feedback == Feedback::Immediate {
        let done = if state.revealed {
            state.results.len()
        } else {
            index
        };
        view.progress = Some(Progress {
            position,
            note: Some(w.locks_when_checked),
            percent: share(done).max(4.0),
        });
        let dont_know = state.dont_know.contains(&field.id);
        view.feedback = state
            .result(&field.id)
            .filter(|_| state.revealed)
            .map(|r| verdict(w, r, dont_know));
        view.phase = if view.feedback.is_some() {
            Phase::Feedback
        } else {
            Phase::Question
        };
        view.actions = vec![if view.feedback.is_none() {
            let label = match state.pending {
                Some(Pending::Lock) => w.checking,
                _ if config.local => w.check_answer,
                _ => w.lock_answer,
            };
            action(ActionId::Lock, label, idle, true)
        } else if last {
            let label = if submitting {
                w.submitting
            } else if config.show_score && !config.results_locked {
                w.see_results
            } else {
                w.finish
            };
            action(ActionId::Finish, label, idle, true)
        } else {
            let label = if submitting {
                w.submitting
            } else {
                w.next_question
            };
            action(ActionId::Next, label, idle, true)
        }];
        return view;
    }

    if index > 0 {
        view.actions
            .push(action(ActionId::Back, w.back, idle, false));
    }
    view.actions.push(if last {
        submit
    } else {
        action(ActionId::Next, w.next, idle, true)
    });
    view.phase = Phase::Question;
    view.progress = Some(Progress {
        position,
        note: None,
        percent: share(index).max(4.0),
    });
    view.notice = Some(notice);
    view
}
