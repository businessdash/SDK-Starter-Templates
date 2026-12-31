//! Replays `post-forms-parity.json`: a post's safe HTML, and where the SDK's
//! `splitPostForms` cuts it. The Laravel, Phoenix, Vapor and Blood starters
//! replay the same file.
#![allow(clippy::unwrap_used, clippy::expect_used, clippy::indexing_slicing)]

mod support;

use bd_starter::bd::post_forms;
use support::Tally;

#[test]
fn cuts_a_post_where_the_sdk_does() {
    let mut tally = Tally::new("post-forms-parity.json", "cases");
    for case in tally.cases() {
        let input = case["input"].as_str().expect("each case has its input");
        let got = serde_json::to_value(post_forms::split(input)).expect("parts are JSON");
        tally.check(&case, got == case["parts"], &got);
    }
    tally.finish();
}
