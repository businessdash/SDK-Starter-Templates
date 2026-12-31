//! Replays `post-html-parity.json`: what the TypeScript starters'
//! `safePostHtml` gives for the same HTML.
#![allow(clippy::unwrap_used, clippy::expect_used, clippy::indexing_slicing)]

mod support;

use bd_starter::bd::post_html;
use support::Tally;

#[test]
fn agrees_with_typescript() {
    let mut tally = Tally::new("post-html-parity.json", "cases");
    for case in tally.cases() {
        let got = post_html::safe(case["input"].as_str());
        tally.check(&case, case["output"] == got, &got);
    }
    tally.finish();
}
