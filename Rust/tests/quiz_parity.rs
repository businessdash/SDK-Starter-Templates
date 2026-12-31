//! Replays `quiz-parity.json`: quizzes run through BD's TypeScript engine,
//! with every screen and state it produced. A taker here must see exactly what
//! BD's own quiz page shows.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod support;

use bd_starter::forms::js::{Json, Object};
use bd_starter::forms::quiz::engine::{self, Config, Initial, Options, State, Step};
use bd_starter::forms::quiz::page::{self, Invitation, QuizInfo};
use bd_starter::forms::quiz::words::Words;
use bd_starter::forms::quiz::{scoring, screen};
use bd_starter::forms::schema::Field;
use serde::de::DeserializeOwned;
use serde_json::{Value, json};
use support::{Tally, diff, fixture};

const QUIZ: &str = "quiz-parity.json";
const TOLERANCE: f64 = 1e-9;

fn read<T: DeserializeOwned>(value: &Value) -> T {
    serde_json::from_value(value.clone()).unwrap()
}

#[test]
fn diff_catches_differences() {
    let differs = |a: Value, b: Value| diff(&a, &b, TOLERANCE, "$").is_some();
    assert!(differs(json!({"a": 1}), json!({"a": 2})));
    assert!(differs(json!({"a": 1}), json!({})));
    assert!(differs(json!([1, 2]), json!([1])));
    assert!(differs(
        json!({"a": {"b": true}}),
        json!({"a": {"b": false}})
    ));
    assert!(!differs(json!({"a": null}), json!({})));
    assert!(!differs(json!(4), json!(4.0)));
}

#[test]
fn words() {
    let mine = serde_json::to_value(Words::default()).unwrap();
    let theirs = &fixture(QUIZ)["words"];
    assert_eq!(&mine, theirs);
    println!(
        "words: {} of {}",
        mine.as_object().unwrap().len(),
        theirs.as_object().unwrap().len()
    );
}

#[test]
fn seed_hash() {
    let mut tally = Tally::new(QUIZ, "seedHash");
    for case in tally.cases() {
        let got = engine::seed_hash(case["text"].as_str().unwrap());
        tally.check(&case, case["hash"].as_f64() == Some(f64::from(got)), &got);
    }
    tally.finish();
}

#[test]
fn seeded_order() {
    let mut tally = Tally::new(QUIZ, "seededOrder");
    for case in tally.cases() {
        let count = case["count"].as_u64().unwrap() as usize;
        let got = engine::seeded_order(count, case["seed"].as_str().unwrap());
        tally.check(&case, json!(got) == case["order"], &got);
    }
    tally.finish();
}

#[test]
fn durations() {
    let mut tally = Tally::new(QUIZ, "durations");
    for case in tally.cases() {
        let got = engine::duration_label(case["seconds"].as_f64().unwrap());
        tally.check(&case, case["label"] == got, &got);
    }
    tally.finish();
}

#[test]
fn answer_text() {
    let mut tally = Tally::new(QUIZ, "answerText");
    for case in tally.cases() {
        let got = engine::answer_text(Some(&Json::from(&case["value"])), &Words::default());
        tally.check(&case, case["text"] == got, &got);
    }
    tally.finish();
}

#[test]
fn scoring() {
    let mut tally = Tally::new(QUIZ, "scoring");
    for case in tally.cases() {
        let answers: Object = read(&case["answers"]);
        let got = scoring::score(
            &Field::list(Some(&case["fields"])),
            &answers,
            case["passingScore"].as_f64().unwrap(),
        );
        let got = serde_json::to_value(got).unwrap();
        let found = diff(&got, &case["score"], TOLERANCE, "$");
        tally.check(&json!(case["name"]), found.is_none(), &found);
    }
    tally.finish();
}

#[test]
fn pages() {
    let mut tally = Tally::new(QUIZ, "pages");
    let words = Words::default();
    for case in tally.cases() {
        let got = match case.get("practice") {
            Some(practice) => page::practice(&read::<QuizInfo>(practice), &words),
            None => {
                let invited: Option<Invitation> = read(&case["invitation"]);
                page::invitation(
                    invited.as_ref(),
                    &words,
                    case["links"]["signInHref"].as_str(),
                    case["links"]["switchAccountHref"].as_str(),
                )
            }
        };
        let got = serde_json::to_value(got).unwrap();
        let found = diff(&got, &case["page"], TOLERANCE, "$");
        tally.check(&json!(case["name"]), found.is_none(), &found);
    }
    tally.finish();
}

fn step(config: &Config, state: &State, event: &Value, at: f64) -> State {
    let field = event["fieldId"].as_str().unwrap_or_default();
    let submit = |state: &State| {
        let completion = match event.get("completion").filter(|c| c.is_object()) {
            Some(sent) => read(sent),
            None => engine::local_completion(config, state, at),
        };
        engine::completed(state, completion)
    };
    match event["do"].as_str().unwrap() {
        "answer" => engine::set_answer(config, state, field, Json::from(&event["value"])),
        "dontKnow" => engine::choose_dont_know(config, state, field),
        "back" => engine::back(config, state),
        "start" => {
            let info = match event.get("info").filter(|i| i.is_object()) {
                Some(info) => read(info),
                None => engine::local_start(config, at),
            };
            engine::started(state, &info, at)
        }
        "fail" => engine::failed(state, event["message"].as_str().unwrap()),
        "view" => state.clone(),
        "advance" => match engine::advance(config, state, at) {
            (state, Step::None) => state,
            (state, Step::Submit) => submit(&state),
            (state, Step::Lock { field_id, answer }) => {
                let result = match event.get("result").filter(|r| r.is_object()) {
                    Some(sent) => Some(read(sent)),
                    None => engine::local_result(config, &field_id, &answer),
                };
                match result {
                    Some(r) => engine::locked(config, &state, &field_id, answer, r, at),
                    None => engine::failed(&state, config.words.unscorable),
                }
            }
        },
        "tick" if engine::deadline_passed(config, state, at) => submit(&engine::time_up(state)),
        "tick" => state.clone(),
        other => panic!("unknown event {other}"),
    }
}

#[test]
fn runs() {
    let mut tally = Tally::new(QUIZ, "runs");
    let mut screens = 0;
    for run in tally.cases() {
        let options = Options::from_value(&run["options"]);
        let config = Config::new(&options, run["seed"].as_str().unwrap());
        let start = run["start"].as_f64().unwrap();
        let initial: Option<Initial> = read(run.get("initial").unwrap_or(&Value::Null));
        let mut state = engine::initial_state(&config, initial.unwrap_or_default(), start);
        let events = run["events"].as_array().unwrap();
        let views = run["views"].as_array().unwrap();
        let states = run["states"].as_array().unwrap();
        // One view and one state before the first event and after each.
        assert_eq!(
            (views.len(), states.len()),
            (events.len() + 1, events.len() + 1)
        );
        let mut found = None;
        let mut now = start;
        for i in 0..=events.len() {
            if i > 0 {
                now = events[i - 1]["at"].as_f64().unwrap();
                state = step(&config, &state, &events[i - 1], now);
            }
            let view = serde_json::to_value(screen::screen(&config, &state, now)).unwrap();
            let mine = serde_json::to_value(&state).unwrap();
            found = found
                .or_else(|| diff(&view, &views[i], TOLERANCE, &format!("view {i}")))
                .or_else(|| diff(&mine, &states[i], TOLERANCE, &format!("state {i}")));
            screens += 1;
        }
        tally.check(&json!(run["name"]), found.is_none(), &found);
    }
    println!("runs: {screens} screens and states compared");
    tally.finish();
}

/// Every list in the fixture has a test above; a new one must get its own.
#[test]
fn no_section_is_skipped() {
    let sections: Vec<String> = fixture(QUIZ)
        .as_object()
        .unwrap()
        .iter()
        .filter(|(_, v)| v.is_array())
        .map(|(k, _)| k.clone())
        .collect();
    let mut replayed = [
        "seedHash",
        "seededOrder",
        "durations",
        "answerText",
        "scoring",
        "pages",
        "runs",
    ];
    replayed.sort_unstable();
    assert_eq!(sections, replayed);
}
