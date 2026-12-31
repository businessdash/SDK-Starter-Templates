//! Replays `shop-parity.json`: what `shop.ts` gives for the same products. The
//! page is drawn here and carries on in the browser with the TypeScript, so a
//! difference would make the price or photos jump as it loads.
#![allow(clippy::unwrap_used, clippy::expect_used, clippy::indexing_slicing)]

mod support;

use std::collections::HashMap;

use bd_starter::bd::shop;
use serde::Serialize;
use serde_json::{Value, json};
use support::{Tally, diff};

#[test]
fn agrees_with_typescript() {
    let mut tally = Tally::new("shop-parity.json", "cases");
    let mut prices = 0;
    for case in tally.cases() {
        let view = shop::product_view(&case["input"]);
        let mut found: Vec<String> = Vec::new();
        let mut check = |what: String, got: Value, want: &Value| {
            found.extend(diff(&got, want, 1e-12, &what));
        };
        fn of(value: impl Serialize) -> Value {
            serde_json::to_value(value).unwrap()
        }
        let none = HashMap::new();
        check("view".into(), of(&view), &case["view"]);
        let first = view.default_variant().map(|v| &v.id);
        check("defaultVariant".into(), of(first), &case["defaultVariant"]);
        check(
            "allOptionGroups".into(),
            of(view.all_option_groups()),
            &case["allOptionGroups"],
        );
        check(
            "photoSets".into(),
            of(view.photo_sets()),
            &case["photoSets"],
        );
        let unknown = &case["unknownVariant"];
        check(
            "unknown gallery".into(),
            of(view.gallery_for("nope")),
            &unknown["gallery"],
        );
        check(
            "unknown price".into(),
            of(view.price_for("nope", &none)),
            &unknown["price"],
        );
        for variant in case["variants"].as_array().unwrap() {
            let id = variant["id"].as_str().unwrap();
            check(
                format!("{id} gallery"),
                of(view.gallery_for(id)),
                &variant["gallery"],
            );
            check(
                format!("{id} groups"),
                of(view.option_groups_for(id)),
                &variant["groups"],
            );
            for row in variant["prices"].as_array().unwrap() {
                let chosen: HashMap<String, String> =
                    serde_json::from_value(row["chosen"].clone()).unwrap();
                let at = format!("{id} with {}", row["chosen"]);
                check(
                    format!("{at} price"),
                    of(view.price_for(id, &chosen)),
                    &row["price"],
                );
                check(
                    format!("{at} summary"),
                    of(view.summary(id, &chosen)),
                    &row["summary"],
                );
                prices += 1;
            }
        }
        tally.check(&json!(case["input"]["id"]), found.is_empty(), &found);
    }
    println!("{prices} prices checked");
    tally.finish();
}
