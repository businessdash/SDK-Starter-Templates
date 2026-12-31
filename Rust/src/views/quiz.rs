//! A quiz's HTML: the engine's screen (`crate::forms::quiz::screen`) with the
//! SDK's `bd-quiz__*` classes. The words, the grading and the clock are the
//! engine's.

use maud::{Html, html};

use crate::forms::js::{self, number_string};
use crate::forms::quiz::page::{Gate, Header};
use crate::forms::quiz::screen::{
    Action, ChoiceState, Done, Message, Note, Phase, Question, Results, Screen, Verdict,
};

pub struct QuizView<'a> {
    pub run: &'a str,
    /// Where it posts.
    pub path: &'a str,
    pub header: Option<&'a Header>,
    pub screen: &'a Screen,
    /// Its clock is running.
    pub running: bool,
}

/// "I don't know" on a single-answer question is a choice in the same group.
pub const DONT_KNOW: &str = "~dont-know";

pub fn quiz_id(run: &str) -> String {
    format!("bd-quiz-{run}")
}

pub fn quiz(view: &QuizView<'_>) -> Html {
    let screen = view.screen;
    let can = |a: &&Action| a.primary && a.enabled && a.href.is_none();
    let primary = screen.actions.iter().find(can);
    // The form posts its buttons and the div inside posts each change, as in
    // `views::form`: a change never carries the last button clicked.
    html! {
        form class="bd-quiz" id=(quiz_id(view.run)) data-phase=(screen.phase.as_str())
            aria-busy=[screen.busy.then_some("true")] method="post" action=(view.path) novalidate
            hx-post=(view.path) hx-trigger="submit" hx-target="this" hx-ext="morph"
            hx-swap="morph:{ignoreActiveValue:true}" hx-sync="this:replace" {
            input type="hidden" name="_run" value=(view.run);
            @if let Some(primary) = primary {
                button class="bd-quiz__default" type="submit" name="_action" value="primary"
                    tabindex="-1" aria-hidden="true" { (primary.label) }
            }
            (header(view.header))
            div class="bd-quiz__live" hx-post=(view.path) hx-trigger="change" hx-target="closest form"
                hx-sync="closest form:replace" { (body(view)) }
        }
    }
}

/// A quiz that can't be taken here and now.
pub fn gate(quiz: Option<&Header>, gate: &Gate) -> Html {
    let action = gate.action.as_ref();
    let action = action.and_then(|a| Some((a.label, a.href.as_ref()?)));
    html! {
        div class="bd-quiz" {
            (header(quiz))
            div class="bd-quiz__gate" data-kind=(gate.kind) {
                @if let Some(title) = gate.title { h3 { (title) } }
                p { (gate.body) }
                @if let Some((label, href)) = action {
                    div class="bd-quiz__actions" {
                        a class="bd-quiz__button bd-quiz__button--primary" href=(href) { (label) }
                    }
                }
            }
        }
    }
}

pub fn failed(path: &str) -> Html {
    html! {
        div class="bd-quiz" {
            div class="bd-quiz__status" {
                p { "We couldn't load this quiz." }
                div class="bd-quiz__actions" { a class="bd-quiz__button" href=(path) { "Try again" } }
            }
        }
    }
}

fn header(header: Option<&Header>) -> Html {
    html! {
        @if let Some(header) = header {
            header class="bd-quiz__header" {
                p class="bd-quiz__eyebrow" { (header.eyebrow) }
                h2 class="bd-quiz__title" { (header.title) }
                @if let Some(text) = &header.description { p class="bd-quiz__description" { (text) } }
                @if !header.facts.is_empty() {
                    ul class="bd-quiz__facts" { @for fact in &header.facts { li { (fact) } } }
                }
            }
        }
    }
}

fn body(view: &QuizView<'_>) -> Html {
    let screen = view.screen;
    let error = html! {
        @if let Some(error) = &screen.error { p class="bd-quiz__error" role="alert" { (error) } }
    };
    match (&screen.ready, &screen.done) {
        _ if screen.phase == Phase::Empty => html! {
            p class="bd-quiz__status" { (screen.empty.unwrap_or_default()) }
        },
        (Some(ready), _) => html! {
            div class="bd-quiz__ready" data-icon=(ready.icon) {
                h3 { (ready.title) }
                p { (ready.body) }
                (actions(screen))
                (error)
            }
        },
        (_, Some(Done::Results(done))) => html! { (results(done)) (actions(screen)) },
        (_, Some(Done::Submitted(m))) => finished("submitted", m, screen),
        (_, Some(Done::Locked(m))) => finished("locked", m, screen),
        _ => html! {
            (timer(view))
            @if let Some(p) = &screen.progress {
                div class="bd-quiz__progress" {
                    div class="bd-quiz__progress-row" {
                        span { (p.position) }
                        @if let Some(note) = p.note { span { (note) } }
                    }
                    div class="bd-quiz__progress-bar" aria-hidden="true" {
                        span style={ "width:" (percent(p.percent)) "%" } {}
                    }
                }
            }
            @if let Some(notice) = screen.notice { p class="bd-quiz__notice" { (notice) } }
            @for item in &screen.questions { (question(item, screen.phase == Phase::All)) }
            @if let Some(feedback) = &screen.feedback { (verdict(feedback)) }
            (error)
            (actions(screen))
        },
    }
}

fn finished(kind: &str, message: &Message, screen: &Screen) -> Html {
    html! {
        div class="bd-quiz__done" data-kind=(kind) {
            p class="bd-quiz__eyebrow" { (message.eyebrow) }
            h3 { (message.title) }
            p { (message.body) }
            (actions(screen))
        }
    }
}

fn results(done: &Results) -> Html {
    let passed = done.passed == Some(true);
    html! {
        section class="bd-quiz__results" data-passed=[passed.then_some("")] {
            p class="bd-quiz__eyebrow" { (done.eyebrow) }
            p class="bd-quiz__score" { (done.score) }
            @if let Some(tally) = &done.tally { p class="bd-quiz__tally" { (tally) } }
            p class="bd-quiz__summary" { (done.summary) }
            @if let Some(message) = done.message { p class="bd-quiz__message" { (message) } }
            @if let Some(timing) = &done.timing { p class="bd-quiz__timing" { (timing) } }
        }
        ol class="bd-quiz__review" {
            @for item in &done.items {
                li data-tone=(item.tone.as_str()) {
                    details class="bd-quiz__review-item" {
                        summary class="bd-quiz__review-label" {
                            span class="bd-quiz__number" { (item.number) "." }
                            (item.label)
                            (badge(&item.feedback))
                        }
                        (verdict(&item.feedback))
                    }
                }
            }
        }
    }
}

fn percent(value: f64) -> String {
    number_string((value * 10.0).round() / 10.0)
}

/// The clock. While it runs, and after time's up until the quiz has gone,
/// htmx reads it again once a second.
pub fn timer(view: &QuizView<'_>) -> Html {
    let Some(timer) = &view.screen.timer else {
        return Html::default();
    };
    let on = |yes: bool, value: &'static str| yes.then_some(value);
    let poll = |value: &'static str| on(view.running, value);
    let from = view.running.then(|| format!("/quiz-timer/{}", view.run));
    html! {
        div class="bd-quiz__timer" id={ "bd-quiz-timer-" (view.run) } data-warning=[on(timer.warning, "")]
            data-paused=[on(timer.paused, "")] role="timer" hx-get=[from] hx-trigger=[poll("every 1s")]
            hx-target=[poll("this")] hx-swap=[poll("outerHTML")] hx-sync=[poll("this:drop")] {
            span class="bd-quiz__timer-label" {
                (timer.label)
                @if timer.paused { span class="bd-quiz__paused" { (timer.paused_label) } }
            }
            span class="bd-quiz__timer-value" { (timer.value) }
            @if let Some(left) = timer.progress {
                span class="bd-quiz__timer-bar" style={ "width:" (percent(left)) "%" } {}
            }
        }
    }
}

fn actions(screen: &Screen) -> Html {
    html! {
        @if !screen.actions.is_empty() {
            div class="bd-quiz__actions" {
                @for action in &screen.actions {
                    @let class = if action.primary {
                        "bd-quiz__button bd-quiz__button--primary"
                    } else {
                        "bd-quiz__button"
                    };
                    @let id = action.id.as_str();
                    @if let Some(href) = &action.href {
                        a class=(class) href=(href) data-quiz-action=(id) { (action.label) }
                    } @else {
                        button class=(class) type="submit" name="_action" value=(id)
                            disabled[!action.enabled] data-quiz-action=(id) { (action.label) }
                    }
                }
            }
        }
    }
}

struct Picked<'a> {
    /// Its own, or the morph swap would reuse the focused box for the next
    /// question and post the old answer.
    id: String,
    name: &'a str,
    value: &'a str,
    letter: &'a str,
    label: &'a str,
    state: ChoiceState,
    selected: bool,
    dont_know: bool,
}

fn choice(question: &Question, it: &Picked<'_>) -> Html {
    let kind = if question.multiple {
        "checkbox"
    } else {
        "radio"
    };
    html! {
        label class={ "bd-quiz__choice" @if it.dont_know { " bd-quiz__choice--dont-know" } }
            data-state=(it.state.as_str()) data-locked=[question.locked.then_some("")] {
            input class="bd-visually-hidden" id=(it.id) type=(kind) name=(it.name) value=(it.value)
                checked[it.selected] disabled[question.locked];
            span class="bd-quiz__letter" aria-hidden="true" { (it.letter) }
            span class="bd-quiz__choice-label" { (it.label) }
        }
    }
}

fn question(q: &Question, numbered: bool) -> Html {
    let field = &q.field;
    let name = format!("q.{}", field.id);
    let base = format!("bd-quiz-{}", field.id);
    let (label_id, error_id) = (format!("{base}-label"), format!("{base}-error"));
    let invalid = q.error.is_some().then_some("true");
    let described = q.error.is_some().then_some(&error_id);
    let value = q.value.as_ref().map(|v| js::string(Some(v)));
    let value = value.unwrap_or_default();
    let hint = field.placeholder.as_deref().filter(|p| !p.is_empty());
    let input = match field.kind.as_str() {
        "email" => "email",
        "url" => "url",
        "phone" | "tel" => "tel",
        "number" => "number",
        "date" => "date",
        "time" => "time",
        _ => "text",
    };
    html! {
        fieldset class="bd-quiz__question" data-field-id=(field.id) data-bd-type=(field.kind) {
            legend class="bd-quiz__label" id=(label_id) {
                @if numbered { span class="bd-quiz__number" { (q.number) "." } }
                (q.label)
            }
            input type="hidden" name={ (name) ".~" } value="1";
            @if let Some(choices) = &q.choices {
                div class="bd-quiz__choices" role=(if q.multiple { "group" } else { "radiogroup" })
                    aria-labelledby=(label_id) aria-invalid=[invalid] aria-describedby=[described] {
                    @for item in choices {
                        (choice(q, &Picked {
                            id: format!("{base}-{}", item.letter), name: &name, value: &item.label, letter: &item.letter, label: &item.label,
                            state: item.state, selected: item.selected, dont_know: false,
                        }))
                    }
                    @if let Some(item) = &q.dont_know {
                        @let several = format!("{name}.dk");
                        (choice(q, &Picked {
                            id: format!("{base}-dk"), name: if q.multiple { &several } else { &name },
                            value: if q.multiple { "1" } else { DONT_KNOW },
                            letter: "?", label: item.label, state: item.state, selected: item.selected,
                            dont_know: true,
                        }))
                    }
                }
            } @else if matches!(field.kind.as_str(), "textarea" | "long_text") {
                textarea class="bd-quiz__input" id=(base) name=(name) placeholder=[hint] aria-labelledby=(label_id)
                    aria-invalid=[invalid] aria-describedby=[described] disabled[q.locked] {
                    // The browser drops a first line break, so it's sent twice.
                    @if value.starts_with('\n') { "\n" }
                    (value)
                }
            } @else if field.kind == "select" {
                select class="bd-quiz__input" id=(base) name=(name) aria-labelledby=(label_id)
                    aria-invalid=[invalid] aria-describedby=[described] disabled[q.locked] {
                    option value="" { (hint.unwrap_or("Choose…")) }
                    @for option in field.options.iter().flatten() {
                        option value=(option) selected[*option == value] { (option) }
                    }
                }
            } @else {
                input class="bd-quiz__input" id=(base) name=(name) type=(input) value=(value) placeholder=[hint]
                    aria-labelledby=(label_id) aria-invalid=[invalid] aria-describedby=[described] disabled[q.locked];
            }
            @if let Some(error) = &q.error {
                p class="bd-quiz__field-error" id=(error_id) role="alert" { (error) }
            }
        }
    }
}

fn badge(verdict: &Verdict) -> Html {
    let badge = &verdict.badge;
    html! { span class="bd-quiz__badge" data-tone=(badge.tone.as_str()) { (badge.label) } }
}

fn explained(items: &[Note]) -> Html {
    html! {
        ul class="bd-quiz__explained" {
            @for item in items { li { strong { (item.option) } span { (item.explanation) } } }
        }
    }
}

fn verdict(f: &Verdict) -> Html {
    html! {
        div class="bd-quiz__feedback" data-field-id=(f.field_id) role="status" {
            div class="bd-quiz__feedback-row" {
                (badge(f))
                @if let Some(accuracy) = &f.accuracy { span class="bd-quiz__accuracy" { (accuracy) } }
            }
            div class="bd-quiz__answers" {
                div class="bd-quiz__answer" {
                    p class="bd-quiz__small" { (f.answer_label) }
                    p { (f.answer) }
                }
                @if let Some(accepted) = &f.accepted {
                    div class="bd-quiz__answer bd-quiz__answer--accepted" {
                        p class="bd-quiz__small" { (f.accepted_label) }
                        p { (accepted) }
                    }
                }
            }
            @if let Some(why) = &f.why {
                div class="bd-quiz__why" {
                    p class="bd-quiz__small" { (f.why_label) }
                    p { (why) }
                }
            }
            @if !f.selected.is_empty() { (explained(&f.selected)) }
            @if let Some(others) = &f.others {
                details class="bd-quiz__others" { summary { (others.label) } (explained(&others.items)) }
            }
        }
    }
}
