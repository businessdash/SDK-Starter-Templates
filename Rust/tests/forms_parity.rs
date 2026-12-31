//! Replays `forms-parity.json`: inputs run through BD's TypeScript forms
//! engine, with the answers it gave. Every case must agree, or this site
//! would tell a visitor something BD doesn't.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod support;

use bd_starter::forms::js::{self, Json, Object};
use bd_starter::forms::schema::{BusinessFunction, CalculationConfig, ConditionRule, Field};
use bd_starter::forms::{calculation, formula, rules, units};
use serde_json::{Value, json};
use support::{Tally, fixture, number, same};

const FORMS: &str = "forms-parity.json";
const TOLERANCE: f64 = 1e-12;

fn object(value: &Value) -> Object {
    match Json::from(value) {
        Json::Obj(o) => o,
        _ => Object::new(),
    }
}

/// How a result compares: a number the fixture may have tagged, or JSON.
fn agrees(got: Option<&Json>, want: &Value) -> bool {
    if let (Some(Json::Num(n)), Some(want)) = (got, number(want)) {
        return (n.is_nan() && want.is_nan())
            || *n == want
            || (n - want).abs() <= TOLERANCE * n.abs().max(want.abs());
    }
    same(&got.map_or(Value::Null, Json::to_value), want, TOLERANCE)
}

#[test]
fn numbers_as_text() {
    let mut tally = Tally::new(FORMS, "numberStrings");
    for case in tally.cases() {
        let got = js::number_string(number(&case["input"]).unwrap());
        tally.check(&case, got == case["output"], &got);
    }
    tally.finish();
}

#[test]
fn text_as_numbers() {
    let mut tally = Tally::new(FORMS, "numberParses");
    for case in tally.cases() {
        let got = js::parse_number(case["input"].as_str().unwrap());
        let ok = agrees(Some(&Json::Num(got)), &case["output"]);
        tally.check(&case, ok, &got);
    }
    tally.finish();
}

#[test]
fn to_fixed() {
    let mut tally = Tally::new(FORMS, "toFixed");
    for case in tally.cases() {
        let places = case["decimals"].as_f64().unwrap() as i64;
        let got = js::to_fixed(number(&case["input"]).unwrap(), places);
        tally.check(&case, got == case["output"], &got);
    }
    tally.finish();
}

#[test]
fn formulas() {
    let mut tally = Tally::new(FORMS, "formula");
    for case in tally.cases() {
        let defs: Vec<BusinessFunction> = case["functions"]
            .as_object()
            .into_iter()
            .flatten()
            .map(|(name, def)| {
                let mut def: BusinessFunction = serde_json::from_value(def.clone()).unwrap();
                def.slug = name.clone();
                def
            })
            .collect();
        let functions = formula::user_functions(&defs);
        let source = case["src"].as_str().unwrap();
        let got = formula::run(source, &object(&case["vars"]), &functions);
        let want = &case["result"];
        let ok = match &got {
            Ok(value) => want["ok"] == true && agrees(Some(value), &want["value"]),
            Err(error) => want["ok"] == false && want["error"] == *error,
        };
        tally.check(&case, ok, &got);
    }
    tally.finish();
}

#[test]
fn conditions() {
    let mut tally = Tally::new(FORMS, "conditions");
    for case in tally.cases() {
        // A rule of the wrong shape counts as no rule.
        let rule: Option<ConditionRule> = serde_json::from_value(case["rule"].clone()).ok();
        let data: Object = case
            .get("value")
            .map(|v| ("a".to_owned(), Json::from(v)))
            .into_iter()
            .collect();
        let got = rules::condition_holds(rule.as_ref(), rules::Scope::plain(&data));
        tally.check(&case, case["result"] == got, &got);
    }
    tally.finish();
}

#[test]
fn validation() {
    let mut tally = Tally::new(FORMS, "validation");
    for case in tally.cases() {
        let field = Field::from_value(&case["field"]);
        let value = case.get("value").map(Json::from);
        let empty = rules::is_empty(&field, value.as_ref());
        let reason = rules::validate(&field, value.as_ref());
        let ok = case["empty"] == empty && case["reason"] == json!(reason);
        tally.check(&case, ok, &(empty, reason));
    }
    tally.finish();
}

#[test]
fn whole_forms() {
    let mut tally = Tally::new(FORMS, "trees");
    for case in tally.cases() {
        let fields = Field::list(Some(&case["fields"]));
        let data = object(&case["data"]);
        let missing: Vec<String> = rules::find_missing(&fields, &data, None)
            .into_iter()
            .map(|m| m.id)
            .collect();
        let seed = Json::Obj(rules::seed(&fields));
        let payload = Json::Obj(rules::payload(&fields, &data));
        let ok = json!(missing) == case["missing"]
            && agrees(Some(&seed), &case["seed"])
            && agrees(Some(&payload), &case["payload"]);
        tally.check(&case, ok, &(missing, seed, payload));
    }
    tally.finish();
}

#[test]
fn unit_conversion() {
    let mut tally = Tally::new(FORMS, "units");
    for case in tally.cases() {
        let category = units::category(case["category"].as_str()).unwrap();
        let unit = case["unit"].as_str().unwrap();
        let value = case["value"].as_f64().unwrap();
        let base = units::to_base(value, unit, category);
        let back = base.and_then(|b| units::from_base(b, unit, category));
        let formatted = units::format(Some(value), unit, category);
        let ok = agrees(base.map(Json::Num).as_ref(), &case["base"])
            && agrees(back.map(Json::Num).as_ref(), &case["back"])
            && case["formatted"] == formatted;
        tally.check(&case, ok, &(base, back, formatted));
    }
    tally.finish();
}

fn quote_function() -> BusinessFunction {
    let mut def = fixture(FORMS)["fnDef"].clone();
    def["id"] = json!("fn1");
    def["slug"] = json!("quote");
    serde_json::from_value(def).unwrap()
}

#[test]
fn calculations() {
    let mut tally = Tally::new(FORMS, "calculations");
    let functions = [quote_function()];
    for case in tally.cases() {
        let config: CalculationConfig =
            serde_json::from_value(case["config"].clone()).unwrap_or_default();
        let values = object(&case["values"]);
        let got = calculation::compute(
            &config,
            |id| values.get(id).cloned(),
            &functions,
            &formula::Functions::new(),
        );
        let want = &case["result"];
        let outputs = got.outputs.clone().map(Json::Obj);
        let ok = want["ok"] == got.ok
            && agrees(got.value.as_ref(), &want["value"])
            && want["error"] == json!(got.error)
            && (want.get("outputs").is_none() || agrees(outputs.as_ref(), &want["outputs"]));
        tally.check(&case, ok, &got);
    }
    tally.finish();
}

#[test]
fn business_functions() {
    let mut tally = Tally::new(FORMS, "businessFunctions");
    for case in tally.cases() {
        let got = calculation::run_function(
            &quote_function(),
            &object(&case["inputs"]),
            &formula::Functions::new(),
        );
        let want = &case["result"];
        let issues: Vec<String> = want["issues"]
            .as_array()
            .unwrap()
            .iter()
            .map(|i| {
                let part = |key: &str| i[key].as_str().unwrap().to_owned();
                format!("{}/{}: {}", part("scope"), part("key"), part("reason"))
            })
            .collect();
        let ok = want["ok"] == got.ok
            && agrees(Some(&Json::Obj(got.outputs.clone())), &want["outputs"])
            && issues == got.issues;
        tally.check(&case, ok, &got);
    }
    tally.finish();
}

#[test]
fn printed_calculations() {
    let mut tally = Tally::new(FORMS, "calcFormat");
    for case in tally.cases() {
        let display = serde_json::from_value(case["display"].clone()).ok();
        let got = calculation::format(Some(&Json::from(&case["value"])), display.as_ref());
        tally.check(&case, case["output"] == got, &got);
    }
    tally.finish();
}

/// Every list in the fixture has a test above; a new one must get its own.
#[test]
fn no_section_is_skipped() {
    let sections: Vec<String> = fixture(FORMS)
        .as_object()
        .unwrap()
        .iter()
        .filter(|(_, v)| v.is_array())
        .map(|(k, _)| k.clone())
        .collect();
    let mut replayed = [
        "numberStrings",
        "numberParses",
        "toFixed",
        "formula",
        "conditions",
        "validation",
        "trees",
        "units",
        "calculations",
        "businessFunctions",
        "calcFormat",
    ];
    replayed.sort_unstable();
    assert_eq!(sections, replayed);
}
