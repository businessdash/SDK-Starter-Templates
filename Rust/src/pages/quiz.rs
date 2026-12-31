//! Quizzes, drawn here:
//!
//! ```text
//! /quiz               BD_QUIZ (a practice quiz), or the bundled sample
//! /quiz/<slug>        any practice quiz ("Practice on your site" in BD)
//! /quiz/sample        the sample: graded here, never sent anywhere
//! /quiz-invite/<t>    an invitation. BD's emails link here when this site
//!                     is the quiz's invite domain.
//! ```
//!
//! A run stays on this server between requests: its controller holds the
//! answers, the verdicts and the clock, and the page carries its id. Answers
//! post on change, buttons post their action, and a running clock is read once
//! a second. Without JavaScript it's plain form posts.

use std::collections::{HashMap, HashSet};
use std::sync::{Arc, LazyLock, Mutex};
use std::time::{Duration, Instant};

use axum::extract::{Path, Request, State};
use axum::http::{HeaderValue, StatusCode};
use axum::response::{IntoResponse, Response};
use maud::{Html, html};
use serde_json::Value;

use super::posted::Posted;
use crate::app::{App, Site};
use crate::bd::client::{BdError, esc};
use crate::forms::js::{self, Json};
use crate::forms::quiz::controller::{Backend, Controller};
use crate::forms::quiz::engine::{Initial, Options};
use crate::forms::quiz::page::{self as intro, Gate, Header, QuizInfo, Settings, Taking};
use crate::forms::quiz::words::Words;
use crate::util::{lock, random_hex};
use crate::views::layout::Page;
use crate::views::quiz::{self as view, DONT_KNOW, QuizView};
use crate::web::{Visit, link, no_store, refused};

const SAMPLE: &str = "sample";
const SAMPLE_JSON: &str = include_str!("../../Resources/Forms/demo-quiz.json");
const RUN_COOKIE: &str = "bd_quiz_run";
/// A run nobody has touched for this long goes.
const RUN_FOR: Duration = Duration::from_secs(3 * 60 * 60);
const MAX_RUNS: usize = 500;

static SAMPLE_QUIZ: LazyLock<QuizInfo> = LazyLock::new(|| {
    let file: Value = serde_json::from_str(SAMPLE_JSON).unwrap_or_default();
    let fields = file.get("fields").and_then(Value::as_array);
    QuizInfo {
        name: "Sample quiz".to_owned(),
        description: "Bundled with the starter and graded on this server. Set BD_QUIZ and your BD keys to take one of your practice quizzes.".to_owned(),
        estimated_minutes: Some(2.0),
        time_limit_minutes: Some(5.0),
        feedback_mode: "immediate".to_owned(),
        fields: fields.cloned().unwrap_or_default(),
        settings: Settings {
            quiz: Some(Taking {
                allow_dont_know: Some(true),
                ..Taking::default()
            }),
        },
        ..QuizInfo::default()
    }
});

#[derive(Clone, PartialEq)]
enum Source {
    Sample,
    Practice(String),
    Invitation(String),
}

impl Source {
    fn practice(slug: String) -> Self {
        if slug == SAMPLE {
            Source::Sample
        } else {
            Source::Practice(slug)
        }
    }

    /// Where its page and posts live.
    fn path(&self) -> String {
        match self {
            Source::Sample => format!("/quiz/{SAMPLE}"),
            Source::Practice(slug) => format!("/quiz/{}", esc(slug)),
            Source::Invitation(token) => format!("/quiz-invite/{}", esc(token)),
        }
    }
}

struct Run {
    id: String,
    source: Source,
    header: Option<Header>,
    controller: Arc<Controller>,
}

/// Runs in progress, by an unguessable id.
#[derive(Default)]
pub struct QuizStore(Mutex<HashMap<String, (Instant, Arc<Run>)>>);

impl QuizStore {
    fn keep(&self, run: Run) -> Arc<Run> {
        let mut runs = lock(&self.0);
        runs.retain(|_, (touched, _)| touched.elapsed() < RUN_FOR);
        while runs.len() >= MAX_RUNS {
            let oldest = runs.iter().min_by_key(|(_, (touched, _))| *touched);
            let Some(oldest) = oldest.map(|(id, _)| id.clone()) else {
                break;
            };
            runs.remove(&oldest);
        }
        let run = Arc::new(run);
        runs.insert(run.id.clone(), (Instant::now(), run.clone()));
        run
    }

    fn find(&self, id: &str) -> Option<Arc<Run>> {
        let mut runs = lock(&self.0);
        let (touched, run) = runs.get_mut(id)?;
        *touched = Instant::now();
        Some(run.clone())
    }

    fn find_for(&self, id: Option<&str>, source: &Source) -> Option<Arc<Run>> {
        self.find(id?).filter(|run| run.source == *source)
    }
}

// Routes

/// `BD_QUIZ` once BD is connected, else the sample.
pub async fn home(State(app): State<App>, visit: Visit) -> Response {
    let chosen = app.config.quiz.clone().filter(|_| app.bd.is_some());
    let source = chosen.map_or(Source::Sample, Source::practice);
    show(&app, &visit, source).await
}

pub async fn practice(State(app): State<App>, Path(slug): Path<String>, visit: Visit) -> Response {
    show(&app, &visit, Source::practice(slug)).await
}

pub async fn invitation(
    State(app): State<App>,
    Path(token): Path<String>,
    visit: Visit,
) -> Response {
    show(&app, &visit, Source::Invitation(token)).await
}

pub async fn post_practice(
    State(app): State<App>,
    Path(slug): Path<String>,
    request: Request,
) -> Response {
    act(&app, Source::practice(slug), request).await
}

pub async fn post_invitation(
    State(app): State<App>,
    Path(token): Path<String>,
    request: Request,
) -> Response {
    act(&app, Source::Invitation(token), request).await
}

/// The clock, read once a second while it runs. Once the time is up the run
/// sends itself, and this answers with the whole quiz instead: sending, then
/// the results.
pub async fn timer(State(app): State<App>, Path(id): Path<String>) -> Response {
    let Some(run) = app.quizzes.find(&id) else {
        // The run is gone. htmx stops asking on a 286.
        let stop = StatusCode::from_u16(286).unwrap_or(StatusCode::NO_CONTENT);
        return no_store(stop.into_response());
    };
    let (screen, running) = run.controller.screen();
    if screen.timer.is_some() && screen.done.is_none() && !run.controller.time_is_up() {
        let path = run.source.path();
        return no_store(view::timer(&run.view(&path, &screen, running)).into_response());
    }
    let mut response = no_store(run.draw().into_response());
    let headers = response.headers_mut();
    if let Ok(target) = HeaderValue::from_str(&format!("#{}", view::quiz_id(&run.id))) {
        headers.insert("hx-retarget", target);
    }
    let morph = HeaderValue::from_static("morph:{ignoreActiveValue:true}");
    headers.insert("hx-reswap", morph);
    response
}

impl Run {
    fn view<'a>(
        &'a self,
        path: &'a str,
        screen: &'a crate::forms::quiz::screen::Screen,
        running: bool,
    ) -> QuizView<'a> {
        QuizView {
            run: &self.id,
            path,
            header: self.header.as_ref(),
            screen,
            running,
        }
    }

    fn draw(&self) -> Html {
        let (screen, running) = self.controller.screen();
        view::quiz(&self.view(&self.source.path(), &screen, running))
    }

    fn title(&self) -> &str {
        self.header.as_ref().map_or("Quiz", |h| &h.title)
    }
}

struct Drawn {
    quiz: Html,
    title: String,
    missing: bool,
    /// A run to come back to on reload.
    remember: Option<String>,
}

fn drawn(run: &Run) -> Drawn {
    Drawn {
        quiz: run.draw(),
        title: run.title().to_owned(),
        missing: false,
        remember: None,
    }
}

fn whole_page(app: &Site, visit: &Visit, drawn: Drawn) -> Response {
    let status = if drawn.missing {
        StatusCode::NOT_FOUND
    } else {
        StatusCode::OK
    };
    let content = html! { div class="quiz-page" { (drawn.quiz) } };
    let page = Page::new(drawn.title).show(app, content);
    let mut response = no_store((status, page).into_response());
    if let Some(run) = drawn.remember {
        let seconds = RUN_FOR.as_secs().cast_signed();
        let cookie = visit.cookie_for(RUN_COOKIE, &run, "/", seconds);
        cookie.set_on(&mut response);
    }
    response
}

async fn show(app: &Site, visit: &Visit, source: Source) -> Response {
    // A practice run or the sample picks up where this browser left it. BD
    // keeps an invitation's answers and clock, so that's read each time.
    let resumed = match source {
        Source::Invitation(_) => None,
        _ => app.quizzes.find_for(visit.cookie(RUN_COOKIE), &source),
    };
    let drawn = match resumed {
        Some(run) => drawn(&run),
        None => open(app, visit, source).await,
    };
    whole_page(app, visit, drawn)
}

/// A post from the quiz: its answers, and a button's action.
async fn act(app: &Site, source: Source, request: Request) -> Response {
    let visit = Visit::new(request.method(), request.uri(), request.headers());
    let Some(posted) = Posted::read(request).await else {
        return refused(StatusCode::BAD_REQUEST, "That couldn't be read.");
    };
    let drawn = match app.quizzes.find_for(Some(posted.text("_run")), &source) {
        Some(run) => {
            read_answers(&run.controller, &posted);
            press(&run.controller, posted.text("_action")).await;
            drawn(&run)
        }
        // The server restarted, or it sat for hours: start again.
        None => open(app, &visit, source).await,
    };
    if visit.htmx() {
        return no_store(drawn.quiz.into_response());
    }
    whole_page(app, &visit, drawn)
}

// Opening a quiz

struct Opened {
    header: Option<Header>,
    options: Options,
    backend: Backend,
    initial: Initial,
}

/// Why there's nothing to take.
enum Closed {
    Gate(Option<Header>, Box<Gate>),
    /// BD can't say right now.
    Failed(BdError),
}

fn missing(words: &Words, source: &Source) -> Closed {
    let page = intro::invitation(None, words, None, None);
    let body = match (source, page.gate) {
        (Source::Invitation(_), Some(gate)) => gate.body,
        _ => "This quiz doesn't exist or isn't open.".to_owned(),
    };
    let gate = Gate {
        kind: "invalid",
        title: None,
        body,
        action: None,
    };
    Closed::Gate(None, Box::new(gate))
}

async fn load(app: &Site, visit: &Visit, source: &Source) -> Result<Opened, Closed> {
    let words = Words::default();
    let practice = |quiz: &QuizInfo, backend| Opened {
        header: intro::practice(quiz, &words).header,
        options: quiz.practice_options(),
        backend,
        initial: Initial::default(),
    };
    if *source == Source::Sample {
        return Ok(practice(&SAMPLE_QUIZ, Backend::Local));
    }
    let Some(bd) = &app.bd else {
        return Err(missing(&words, source));
    };
    let bd = bd.quizzes(visit.session());
    let problem = |error: BdError| match error.status() {
        Some(404) => missing(&words, source),
        _ => Closed::Failed(error),
    };
    match source {
        Source::Sample => Err(missing(&words, source)),
        Source::Practice(slug) => {
            let quiz = bd.practice(slug).await.map_err(problem)?;
            Ok(practice(&quiz, Backend::Practice(bd, slug.clone())))
        }
        Source::Invitation(token) => {
            let quiz = bd.invitation(token).await.map_err(problem)?;
            let sign_in = link("/my-account", &[("next", Some(&source.path()))]);
            let switch = Some("/api/bd-auth/sign-out");
            let page = intro::invitation(Some(&quiz), &words, Some(&sign_in), switch);
            if let Some(gate) = page.gate {
                return Err(Closed::Gate(page.header, Box::new(gate)));
            }
            Ok(Opened {
                header: page.header,
                options: quiz.options(&sign_in),
                backend: Backend::Invitation(bd, token.clone()),
                initial: quiz.initial(),
            })
        }
    }
}

async fn open(app: &Site, visit: &Visit, source: Source) -> Drawn {
    let opened = match load(app, visit, &source).await {
        Ok(opened) => opened,
        Err(Closed::Gate(header, gate)) => {
            let title = header.as_ref().map_or("Quiz", |h| h.title.as_str());
            return Drawn {
                quiz: view::gate(header.as_ref(), &gate),
                title: title.to_owned(),
                missing: gate.kind == "invalid",
                remember: None,
            };
        }
        Err(Closed::Failed(error)) => {
            eprintln!("quiz: {error}");
            return Drawn {
                quiz: view::failed(&source.path()),
                title: "Quiz".to_owned(),
                missing: false,
                remember: None,
            };
        }
    };
    let invited = matches!(source, Source::Invitation(_));
    let run = app.quizzes.keep(Run {
        id: random_hex(16),
        source,
        header: opened.header,
        controller: Controller::new(opened.options, opened.backend, opened.initial),
    });
    Drawn {
        remember: (!invited).then(|| run.id.clone()),
        ..drawn(&run)
    }
}

// Reading a post

/// Each answer the page showed and didn't lock, when it changed.
fn read_answers(controller: &Arc<Controller>, posted: &Posted) {
    let (screen, _) = controller.screen();
    for question in screen.questions.iter().filter(|q| !q.locked) {
        let id = question.field.id.as_str();
        let name = format!("q.{id}");
        if !posted.has(&format!("{name}.~")) {
            continue;
        }
        let unsure = question.dont_know.as_ref().is_some_and(|d| d.selected);
        let before = controller.answer(id);
        let text = posted.text(&name);
        if question.choices.is_none() {
            if text != js::string(before.as_ref()) {
                controller.set_answer(id, text.into());
            }
        } else if question.multiple {
            let picked: Vec<&str> = posted.texts(&name).collect();
            let says_unsure = posted.has(&format!("{name}.dk"));
            let before = before.map(|b| b.strings()).unwrap_or_default();
            let was: HashSet<&str> = before.iter().map(String::as_str).collect();
            let changed = was != picked.iter().copied().collect();
            if says_unsure && !unsure {
                controller.choose_dont_know(id);
            } else if (unsure && !(says_unsure && picked.is_empty())) || (!unsure && changed) {
                let picked = picked.into_iter().map(Json::from).collect();
                controller.set_answer(id, Json::Arr(picked));
            }
        } else if text == DONT_KNOW {
            if !unsure {
                controller.choose_dont_know(id);
            }
        } else if !text.is_empty() && (unsure || before != Some(text.into())) {
            controller.set_answer(id, text.into());
        }
    }
}

/// One of the screen's buttons, or "primary" (Enter in a box).
async fn press(controller: &Arc<Controller>, button: &str) {
    let (screen, _) = controller.screen();
    let mut offered = screen
        .actions
        .iter()
        .filter(|a| a.enabled && a.href.is_none());
    let chosen = match button {
        "primary" => offered.find(|a| a.primary),
        _ => offered.find(|a| a.id.as_str() == button),
    };
    if let Some(chosen) = chosen {
        controller.perform(chosen.id).await;
    }
}
