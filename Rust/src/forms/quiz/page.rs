//! What surrounds a quiz: a header and, when it can't be taken here and now,
//! a gate in its place. Worded exactly as BD's own `/quiz-invite` page.

use std::sync::Arc;

use serde::{Deserialize, Serialize};
use serde_json::Value;

use super::engine::{Completion, Initial, Options, feedback_mode};
use super::scoring::QuestionResult;
use super::words::{Words, fill};
use crate::forms::js::{self, Json, Object};
use crate::forms::schema::Field;

#[derive(Clone, Debug, Serialize)]
pub struct Header {
    pub eyebrow: &'static str,
    pub title: String,
    pub description: Option<String>,
    pub facts: Vec<String>,
}

#[derive(Clone, Debug, Serialize)]
pub struct GateAction {
    pub id: &'static str,
    pub label: &'static str,
    pub href: Option<String>,
}

#[derive(Clone, Debug, Serialize)]
pub struct Gate {
    /// `invalid`, `expired`, `closed`, `signIn` or `switchAccount`.
    pub kind: &'static str,
    pub title: Option<&'static str>,
    pub body: String,
    pub action: Option<GateAction>,
}

#[derive(Clone, Debug, Default, Serialize)]
pub struct Page {
    pub header: Option<Header>,
    /// Shown in place of the quiz.
    pub gate: Option<Gate>,
}

/// The parts of a quiz every page reads.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct QuizInfo {
    pub name: String,
    pub description: String,
    pub estimated_minutes: Option<f64>,
    pub time_limit_minutes: Option<f64>,
    pub passing_score: Option<f64>,
    pub feedback_mode: String,
    pub show_timer: bool,
    pub question_field_ids: Option<Vec<String>>,
    pub fields: Vec<Value>,
    pub settings: Settings,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default)]
pub struct Settings {
    pub quiz: Option<Taking>,
}

/// The builder's quiz switches.
#[derive(Clone, Copy, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Taking {
    pub shuffle_choices: Option<bool>,
    pub shuffle_questions: Option<bool>,
    pub allow_dont_know: Option<bool>,
}

/// An invited quiz, as its taker's page shows it.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Invitation {
    #[serde(flatten)]
    pub quiz: QuizInfo,
    pub id: String,
    pub show_score: Option<bool>,
    pub results_require_account: bool,
    pub results_unlocked: bool,
    pub require_authentication: bool,
    /// `required` or `mismatch`: a sign-in prompt instead of the quiz.
    pub authentication_status: String,
    pub recipient_email_hint: String,
    pub recipient_name: Option<String>,
    pub started_at: Option<Json>,
    pub deadline_at: Option<Json>,
    pub server_now: Option<f64>,
    pub status: String,
    pub expired: bool,
    pub active: bool,
    pub locked_answers: Option<Object>,
    pub locked_results: Option<Vec<QuestionResult>>,
    pub attempt: Option<Completion>,
}

impl QuizInfo {
    fn options(&self) -> Options {
        let taking = self.settings.quiz.unwrap_or_default();
        Options {
            fields: self
                .fields
                .iter()
                .map(|f| Arc::new(Field::from_value(f)))
                .collect(),
            question_ids: self.question_field_ids.clone(),
            feedback: feedback_mode(Some(&self.feedback_mode)),
            passing_score: self.passing_score,
            show_timer: self.show_timer,
            time_limit_minutes: self.time_limit_minutes,
            shuffle_choices: taking.shuffle_choices == Some(true),
            shuffle_questions: taking.shuffle_questions == Some(true),
            allow_dont_know: taking.allow_dont_know == Some(true),
            ..Options::default()
        }
    }

    /// A practice run: graded by BD, but timed here and open to a retake.
    pub fn practice_options(&self) -> Options {
        Options {
            local: true,
            can_restart: true,
            ..self.options()
        }
    }

    fn facts(&self, w: &Words) -> Vec<String> {
        [
            (w.about_minutes, self.estimated_minutes),
            (w.minute_limit, self.time_limit_minutes),
        ]
        .into_iter()
        .filter_map(|(words, minutes)| {
            let minutes = js::number_string(minutes.filter(|m| *m != 0.0)?);
            Some(fill(words, &[("minutes", &minutes)]))
        })
        .collect()
    }

    fn header(&self, eyebrow: &'static str, facts: Vec<String>) -> Header {
        Header {
            eyebrow,
            title: self.name.clone(),
            description: Some(self.description.clone()).filter(|d| !d.is_empty()),
            facts,
        }
    }
}

impl Invitation {
    /// The invitation seeds the shuffle, so a taker sees one order.
    pub fn options(&self, sign_in_href: &str) -> Options {
        Options {
            show_score: self.show_score != Some(false),
            results_locked: self.results_require_account && !self.results_unlocked,
            sign_in_href: Some(sign_in_href.to_owned()),
            seed: Some(self.id.clone()),
            ..self.quiz.options()
        }
    }

    /// Where the taker left it: BD keeps the answers and the clock.
    pub fn initial(self) -> Initial {
        Initial {
            answers: self.locked_answers,
            results: self.locked_results,
            completion: self.attempt,
            started_at: self.started_at,
            deadline_at: self.deadline_at,
            server_now: self.server_now,
            dont_know: None,
        }
    }
}

/// An invitation's page. Nothing is an invitation that doesn't exist.
pub fn invitation(
    invitation: Option<&Invitation>,
    w: &Words,
    sign_in_href: Option<&str>,
    switch_account_href: Option<&str>,
) -> Page {
    let gate = |kind, body: &str| Page {
        header: None,
        gate: Some(Gate {
            kind,
            title: None,
            body: body.to_owned(),
            action: None,
        }),
    };
    let Some(invited) = invitation else {
        return gate("invalid", w.invalid);
    };
    if invited.expired {
        return gate("expired", w.expired);
    }
    if !invited.active && invited.status != "completed" {
        return gate("closed", w.closed);
    }
    let name = invited.recipient_name.as_deref().filter(|n| !n.is_empty());
    let mut facts: Vec<String> = name
        .map(|name| fill(w.for_recipient, &[("name", name)]))
        .into_iter()
        .chain(invited.quiz.facts(w))
        .collect();
    let answers = if invited.require_authentication {
        w.authenticated_response
    } else {
        w.one_response
    };
    facts.push(answers.to_owned());
    let header = Some(invited.quiz.header(w.eyebrow, facts));
    let (kind, title, label, href) = match invited.authentication_status.as_str() {
        "required" => ("signIn", w.sign_in_title, w.sign_in_action, sign_in_href),
        "mismatch" => (
            "switchAccount",
            w.switch_account_title,
            w.switch_account_action,
            switch_account_href,
        ),
        _ => return Page { header, gate: None },
    };
    let gate = Gate {
        kind,
        title: Some(title),
        body: fill(w.account_body, &[("email", &invited.recipient_email_hint)]),
        action: Some(GateAction {
            id: kind,
            label,
            href: href.map(str::to_owned),
        }),
    };
    Page {
        header,
        gate: Some(gate),
    }
}

/// A practice quiz's page.
pub fn practice(quiz: &QuizInfo, w: &Words) -> Page {
    let mut facts = quiz.facts(w);
    facts.push(w.practice_note.to_owned());
    Page {
        header: Some(quiz.header(w.practice_eyebrow, facts)),
        gate: None,
    }
}
