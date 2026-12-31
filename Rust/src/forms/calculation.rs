//! `calculation` fields and business functions: forms-core's `calculation.ts`
//! and `business-function.ts`.

use std::sync::LazyLock;

use regex::Regex;

use super::formula::{self, Functions};
use super::js::{self, Json, Object};
use super::schema::{BusinessFunction, CalcDisplay, CalculationConfig};

#[derive(Clone, Debug, Default)]
pub struct Calculated {
    pub ok: bool,
    pub value: Option<Json>,
    pub outputs: Option<Object>,
    pub error: Option<String>,
}

#[derive(Clone, Debug)]
pub struct FunctionRun {
    pub ok: bool,
    pub outputs: Object,
    /// `scope/key: reason` for each problem.
    pub issues: Vec<String>,
}

fn failed(error: &str) -> Calculated {
    Calculated {
        error: Some(error.to_owned()),
        ..Calculated::default()
    }
}

pub fn compute(
    config: &CalculationConfig,
    resolve: impl Fn(&str) -> Option<Json>,
    functions: &[BusinessFunction],
    user_functions: &Functions,
) -> Calculated {
    let bindings = config.input_map.as_deref().unwrap_or_default();
    if config.mode.as_deref() == Some("function") {
        let wanted = config.function_id.as_deref();
        let Some(def) = functions.iter().find(|f| Some(f.id.as_str()) == wanted) else {
            return failed("Referenced function not found.");
        };
        let inputs = bindings
            .iter()
            .filter_map(|b| Some((b.variable.clone(), resolve(&b.field_id)?)))
            .collect();
        let run = run_function(def, &inputs, user_functions);
        let key = config
            .output_key
            .as_ref()
            .or_else(|| def.outputs.first().map(|o| &o.key));
        return Calculated {
            ok: run.ok,
            value: key.and_then(|k| run.outputs.get(k).cloned()),
            error: (!run.ok).then(|| run.issues.join("; ")),
            outputs: Some(run.outputs),
        };
    }
    let formula = js::trim(config.formula.as_deref().unwrap_or_default());
    if formula.is_empty() {
        return failed("No formula.");
    }
    let vars = bindings
        .iter()
        .filter_map(|b| {
            let value = resolve(&b.field_id).filter(|v| !js::is_blank(Some(v)))?;
            // A list reads as its joined text.
            let value = match value {
                list @ Json::Arr(_) => Json::Str(js::string(Some(&list))),
                other => other,
            };
            Some((b.variable.clone(), value))
        })
        .collect();
    match formula::run(formula, &vars, user_functions) {
        Ok(value) => Calculated {
            ok: true,
            value: Some(value),
            ..Calculated::default()
        },
        Err(error) => failed(&error),
    }
}

/// Prefix, value and suffix, with fixed decimals for numbers.
pub fn format(value: Option<&Json>, display: Option<&CalcDisplay>) -> String {
    let Some(value) = value.filter(|v| !v.is_null()) else {
        return String::new();
    };
    let decimals = display.and_then(|d| d.decimals);
    let body = match (value, decimals) {
        (Json::Num(n), Some(places)) if n.is_finite() => js::to_fixed(*n, places as i64),
        (Json::Obj(_) | Json::Arr(_), _) => value.to_value().to_string(),
        _ => js::string(Some(value)),
    };
    let part = |pick: fn(&CalcDisplay) -> &Option<String>| {
        display.and_then(|d| pick(d).clone()).unwrap_or_default()
    };
    format!("{}{body}{}", part(|d| &d.prefix), part(|d| &d.suffix))
}

static ISO_DATE: LazyLock<Option<Regex>> =
    LazyLock::new(|| Regex::new(r"^[0-9]{4}-[0-9]{2}-[0-9]{2}([T ].*)?$").ok());

fn looks_like_date(text: &str) -> bool {
    ISO_DATE.as_ref().is_some_and(|re| re.is_match(text))
}

fn coerce(value: &Json, kind: &str) -> Result<Json, &'static str> {
    match kind {
        "any" => Ok(value.clone()),
        "object" if value.as_obj().is_some() => Ok(value.clone()),
        "object" => Err("expected an object"),
        "number" => {
            let n = js::number(Some(value));
            if n.is_nan() {
                return Err("not a number");
            }
            Ok(Json::Num(n))
        }
        "boolean" => match value {
            Json::Bool(_) => Ok(value.clone()),
            Json::Str(s) if s == "true" => Ok(Json::Bool(true)),
            Json::Str(s) if s == "false" => Ok(Json::Bool(false)),
            Json::Num(n) if *n == 1.0 => Ok(Json::Bool(true)),
            Json::Num(n) if *n == 0.0 => Ok(Json::Bool(false)),
            _ => Err("not a boolean"),
        },
        "date" => {
            let text = js::string(Some(value));
            if looks_like_date(&text) && crate::dates::parse(&text).is_some() {
                return Ok(Json::Str(text));
            }
            Err("not a date")
        }
        _ => Ok(Json::Str(js::string(Some(value)))),
    }
}

fn matches_kind(value: &Json, kind: &str) -> bool {
    match kind {
        "any" => true,
        "number" => value.as_num().is_some_and(|n| !n.is_nan()),
        "text" => value.as_str().is_some(),
        "boolean" => value.as_bool().is_some(),
        "object" => value.as_obj().is_some(),
        "date" => value.as_str().is_some_and(looks_like_date),
        _ => false,
    }
}

/// Run a business function: coerce and default its inputs, then evaluate each
/// output in order (a later one can read an earlier one), falling back where
/// one fails or comes out the wrong type.
pub fn run_function(
    def: &BusinessFunction,
    inputs: &Object,
    user_functions: &Functions,
) -> FunctionRun {
    let mut issues = Vec::new();
    let mut vars = Object::new();
    for input in &def.inputs {
        match inputs.get(&input.key).filter(|v| !js::is_blank(Some(v))) {
            None => {
                if let Some(default) = &input.default {
                    vars.insert(input.key.clone(), default.clone());
                } else if input.required == Some(true) {
                    issues.push(format!("input/{}: required value is missing", input.key));
                }
            }
            Some(value) => match coerce(value, &input.kind) {
                Ok(value) => {
                    vars.insert(input.key.clone(), value);
                }
                Err(reason) => issues.push(format!("input/{}: {reason}", input.key)),
            },
        }
    }
    let mut outputs = Object::new();
    for output in &def.outputs {
        let result = formula::run(&output.formula, &vars, user_functions).and_then(|value| {
            if matches_kind(&value, &output.kind) {
                Ok(value)
            } else {
                Err(format!("expected {}", output.kind))
            }
        });
        match result.or_else(|reason| output.fallback.clone().ok_or(reason)) {
            Ok(value) => {
                outputs.insert(output.key.clone(), value.clone());
                vars.insert(output.key.clone(), value);
            }
            Err(reason) => issues.push(format!("output/{}: {reason}", output.key)),
        }
    }
    FunctionRun {
        ok: issues.is_empty(),
        outputs,
        issues,
    }
}
