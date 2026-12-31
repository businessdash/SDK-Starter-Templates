//! BusinessDash forms: the engine every BD form runs on, and the page parts
//! that draw one.
//!
//! `rules`, `formula`, `calculation` and `units` answer exactly what BD's
//! TypeScript engine answers; `tests/forms_parity.rs` replays its answers.

pub mod calculation;
pub mod controller;
#[rustfmt::skip]
pub mod data_generated;
pub mod formula;
pub mod js;
pub mod messages;
pub mod quiz;
pub mod rules;
pub mod schema;
pub mod units;
