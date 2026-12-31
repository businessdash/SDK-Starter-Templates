//! One run of a quiz: the engine's state, BD's side of it, and the clock,
//! which sends a timed quiz at zero even when its page is closed.
//!
//! The state is never locked while BD is being asked. It says what it's
//! waiting for instead (`pending`), so another request can still draw it.

use std::sync::{Arc, Mutex};
use std::time::Duration;

use super::engine::{self, Completion, Config, Feedback, Initial, Options, Pending, State, Step};
use super::scoring::QuestionResult;
use super::screen::{ActionId, Screen, screen};
use crate::bd::client::BdError;
use crate::bd::quizzes::Quizzes;
use crate::dates::now_ms;
use crate::forms::js::{Json, Object};
use crate::util::{lock, random_hex};

/// How long answers rest before they're saved.
const DRAFT_DELAY: Duration = Duration::from_millis(750);

/// Who grades the quiz.
pub enum Backend {
    /// This server: the fields carry their answer keys.
    Local,
    /// BD, without recording anything. Timed here.
    Practice(Quizzes, String),
    /// BD, which keeps the answers and the clock.
    Invitation(Quizzes, String),
}

struct Inner {
    config: Config,
    state: State,
    /// Counts retakes: an answer to an earlier run is dropped.
    run: u64,
    /// Counts changes: only the last one saves a draft.
    change: u64,
    saved: Object,
}

pub struct Controller {
    options: Options,
    backend: Backend,
    inner: Mutex<Inner>,
}

/// BD's own words when it sent some, otherwise the quiz's.
fn problem(error: &BdError, fallback: &str) -> String {
    eprintln!("quiz: {error}");
    error.message().unwrap_or(fallback).to_owned()
}

fn begin(options: &Options, initial: Initial) -> (Config, State) {
    let seed = options.seed.clone().unwrap_or_else(|| random_hex(8));
    let config = Config::new(options, &seed);
    let state = engine::initial_state(&config, initial, now_ms());
    (config, state)
}

impl Controller {
    pub fn new(options: Options, backend: Backend, initial: Initial) -> Arc<Self> {
        let (config, state) = begin(&options, initial);
        let controller = Arc::new(Controller {
            options,
            backend,
            inner: Mutex::new(Inner {
                config,
                saved: state.answers.clone(),
                state,
                run: 0,
                change: 0,
            }),
        });
        controller.watch_clock();
        controller
    }

    /// What the page shows, and whether its clock should be read again.
    pub fn screen(&self) -> (Screen, bool) {
        let inner = lock(&self.inner);
        let state = &inner.state;
        let running = !state.time_up || state.pending.is_some();
        (screen(&inner.config, state, now_ms()), running)
    }

    pub fn time_is_up(&self) -> bool {
        lock(&self.inner).state.time_up
    }

    pub fn answer(&self, id: &str) -> Option<Json> {
        lock(&self.inner).state.answers.get(id).cloned()
    }

    // Answers

    pub fn set_answer(self: &Arc<Self>, id: &str, value: Json) {
        self.change(|config, state| engine::set_answer(config, state, id, value));
    }

    pub fn choose_dont_know(self: &Arc<Self>, id: &str) {
        self.change(|config, state| engine::choose_dont_know(config, state, id));
    }

    fn change(self: &Arc<Self>, make: impl FnOnce(&Config, &State) -> State) {
        let mut inner = lock(&self.inner);
        let next = make(&inner.config, &inner.state);
        if next == inner.state {
            return;
        }
        inner.state = next;
        inner.change += 1;
        let waits = inner.config.timed && inner.state.started_at.is_none();
        if inner.config.feedback == Feedback::End && !waits {
            self.save_soon(inner.run, inner.change);
        }
    }

    /// Save an invitation's answers once they've rested, so a closed page can
    /// be picked up again.
    fn save_soon(self: &Arc<Self>, run: u64, change: u64) {
        if !matches!(self.backend, Backend::Invitation(..)) {
            return;
        }
        let controller = Arc::downgrade(self);
        tokio::spawn(async move {
            tokio::time::sleep(DRAFT_DELAY).await;
            if let Some(controller) = controller.upgrade() {
                controller.save(run, change).await;
            }
        });
    }

    async fn save(&self, run: u64, change: u64) {
        let answers = {
            let mut inner = lock(&self.inner);
            let stale = (inner.run, inner.change) != (run, change);
            if stale || inner.state.answers == inner.saved {
                return;
            }
            inner.saved = inner.state.answers.clone();
            inner.saved.clone()
        };
        if let Err(error) = self.send_draft(&answers).await {
            self.settle(run, |config, state| {
                let mut next = state.clone();
                next.error = Some(problem(&error, config.words.draft_failed));
                next
            });
        }
    }

    async fn send_draft(&self, answers: &Object) -> Result<(), BdError> {
        match &self.backend {
            Backend::Invitation(bd, token) => bd.save_draft(token, answers).await,
            _ => Ok(()),
        }
    }

    // Buttons

    /// Do what a button of the screen says. It runs to its end even when the
    /// visitor leaves: a dropped request would leave the quiz waiting forever.
    pub async fn perform(self: &Arc<Self>, action: ActionId) {
        let controller = self.clone();
        let work = async move {
            match action {
                ActionId::Start => controller.start().await,
                ActionId::Back => {
                    let mut inner = lock(&controller.inner);
                    inner.state = engine::back(&inner.config, &inner.state);
                }
                ActionId::Retake => controller.retake(),
                ActionId::Lock | ActionId::Next | ActionId::Submit | ActionId::Finish => {
                    controller.advance().await;
                }
                // A link: the sign-in page takes it from there.
                ActionId::SignIn => {}
            }
        };
        if let Err(error) = tokio::spawn(work).await {
            eprintln!("quiz: {error}");
        }
    }

    async fn start(self: &Arc<Self>) {
        let (run, local) = {
            let mut inner = lock(&self.inner);
            if inner.state.started_at.is_some() || inner.state.pending.is_some() {
                return;
            }
            inner.state.pending = Some(Pending::Start);
            inner.state.error = None;
            (inner.run, engine::local_start(&inner.config, now_ms()))
        };
        let info = match &self.backend {
            Backend::Invitation(bd, token) => bd.start(token).await,
            _ => Ok(local),
        };
        self.settle(run, |config, state| match &info {
            Ok(info) => engine::started(state, info, now_ms()),
            Err(e) => engine::failed(state, &problem(e, config.words.start_failed)),
        });
        self.watch_clock();
    }

    /// The main button: check this answer, go on, or send.
    async fn advance(&self) {
        let (step, run) = {
            let mut inner = lock(&self.inner);
            let (next, step) = engine::advance(&inner.config, &inner.state, now_ms());
            inner.state = next;
            (step, inner.run)
        };
        match step {
            Step::None => {}
            Step::Lock { field_id, answer } => self.lock_answer(run, &field_id, answer).await,
            Step::Submit => self.submit(run, false).await,
        }
    }

    async fn lock_answer(&self, run: u64, id: &str, answer: Json) {
        let verdict: Result<Option<QuestionResult>, BdError> = match &self.backend {
            Backend::Local => {
                let inner = lock(&self.inner);
                Ok(engine::local_result(&inner.config, id, &answer))
            }
            Backend::Practice(bd, slug) => bd.check(slug, id, &answer).await.map(Some),
            Backend::Invitation(bd, token) => bd.lock(token, id, &answer).await.map(Some),
        };
        self.settle(run, |config, state| match verdict {
            Ok(Some(result)) => engine::locked(config, state, id, answer, result, now_ms()),
            Ok(None) => engine::failed(state, config.words.unscorable),
            Err(e) => engine::failed(state, &problem(&e, config.words.lock_failed)),
        });
    }

    /// Send the quiz. The state already says it's being sent.
    async fn submit(&self, run: u64, timed_out: bool) {
        let (answers, questions, local) = {
            let mut inner = lock(&self.inner);
            // The submission carries the answers: no draft after this.
            inner.change += 1;
            let ids: Vec<String> = inner
                .config
                .questions
                .iter()
                .map(|q| q.id.clone())
                .collect();
            let local = engine::local_completion(&inner.config, &inner.state, now_ms());
            (inner.state.answers.clone(), ids, local)
        };
        let sent: Result<Completion, BdError> = match &self.backend {
            Backend::Local => Ok(local),
            Backend::Practice(bd, slug) => {
                let scored = bd.score(slug, &answers, &questions).await;
                // BD grades a practice run, but it was timed here.
                scored.map(|done| Completion {
                    timed_out: done.timed_out.or(local.timed_out),
                    duration_seconds: done.duration_seconds.or(local.duration_seconds),
                    ..done
                })
            }
            Backend::Invitation(bd, token) => bd.submit(token, &answers).await,
        };
        self.settle(run, |config, state| match sent {
            Ok(done) => engine::completed(state, done),
            Err(e) => {
                let words = &config.words;
                let fallback = if timed_out {
                    words.timed_submit_failed
                } else {
                    words.submit_failed
                };
                engine::failed(state, &problem(&e, fallback))
            }
        });
    }

    /// A fresh run, in a new order when anything is shuffled.
    fn retake(&self) {
        if !self.options.can_restart {
            return;
        }
        let (config, state) = begin(&self.options, Initial::default());
        let mut inner = lock(&self.inner);
        inner.run += 1;
        inner.change += 1;
        inner.saved = state.answers.clone();
        inner.config = config;
        inner.state = state;
    }

    /// Put BD's answer in, unless the run it was for is over.
    fn settle(&self, run: u64, make: impl FnOnce(&Config, &State) -> State) {
        let mut inner = lock(&self.inner);
        if inner.run == run {
            let next = make(&inner.config, &inner.state);
            inner.state = next;
        }
    }

    // The clock

    /// Send the quiz when its time is up. The watch ends with the quiz, or
    /// when nobody holds the run any more.
    fn watch_clock(self: &Arc<Self>) {
        let run = lock(&self.inner).run;
        let controller = Arc::downgrade(self);
        if self.time_left(run).is_none() {
            return;
        }
        tokio::spawn(async move {
            loop {
                let Some(controller) = controller.upgrade() else {
                    return;
                };
                let Some(left) = controller.time_left(run) else {
                    return;
                };
                if controller.end_time(run) {
                    return controller.send_on_time(run).await;
                }
                drop(controller);
                // A pause moves the deadline, so it's looked at again. An
                // answer being checked holds it up a little.
                let wait = left.clamp(100.0, 60_000.0);
                tokio::time::sleep(Duration::from_millis(wait as u64)).await;
            }
        });
    }

    /// Milliseconds until this run must be sent, while it has a clock.
    fn time_left(&self, run: u64) -> Option<f64> {
        let inner = lock(&self.inner);
        let (config, state) = (&inner.config, &inner.state);
        if inner.run != run || state.completion.is_some() || state.time_up {
            return None;
        }
        let now = now_ms();
        let deadline = engine::effective_deadline(config, state, now)?;
        Some(deadline - engine::clock(state, now))
    }

    /// Whether the time just ran out; the state then says it's being sent.
    fn end_time(&self, run: u64) -> bool {
        let mut inner = lock(&self.inner);
        let over = engine::deadline_passed(&inner.config, &inner.state, now_ms());
        if inner.run != run || !over {
            return false;
        }
        inner.state = engine::time_up(&inner.state);
        true
    }

    async fn send_on_time(&self, run: u64) {
        let (answers, end) = {
            let inner = lock(&self.inner);
            let end = inner.config.feedback == Feedback::End;
            (inner.state.answers.clone(), end)
        };
        // In case the submission fails: BD then still has the answers.
        if end && let Err(error) = self.send_draft(&answers).await {
            eprintln!("quiz draft: {error}");
        }
        self.submit(run, true).await;
    }
}
