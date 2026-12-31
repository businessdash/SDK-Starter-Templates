//! BusinessDash, from a server: the client, the cache, and each part of the
//! API as typed calls.
//!
//! `resources` and its neighbours are the calls this site makes, with names
//! and types. `BdClient::api` reaches every other call the JS SDK has, as
//! plain JSON.

pub mod access;
pub mod branding;
pub mod cache;
pub mod chatbot;
pub mod client;
pub mod donations;
#[rustfmt::skip]
pub mod endpoints_generated;
pub mod forms;
pub mod models;
pub mod money;
pub mod paywall;
pub mod plans;
pub mod portal;
pub mod post_forms;
pub mod post_html;
pub mod quizzes;
pub mod resources;
pub mod reviews;
pub mod scheduling;
pub mod seo;
pub mod shop;
pub mod sign_in;
#[rustfmt::skip]
pub mod social_platforms_generated;
pub mod socials;
pub mod updates;
pub mod webhook;
