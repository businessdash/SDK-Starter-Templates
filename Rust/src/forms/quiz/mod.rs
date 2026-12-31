//! Quizzes: the forms engine taking a graded assessment.
//!
//! A BD quiz is a form whose questions carry an answer key. This adds how it's
//! taken: feedback after each answer or at the end, a clock, shuffled choices,
//! "I don't know", and the results. `engine` is plain state in and state out,
//! `screen` turns a state into exactly what the page shows, and `controller`
//! adds BD and the clock. `tests/quiz_parity.rs` replays the TypeScript
//! engine's screens and states.

pub mod controller;
pub mod engine;
pub mod page;
pub mod scoring;
pub mod screen;
pub mod words;
