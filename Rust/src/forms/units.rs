//! Measurement conversion: forms-core's `units.ts`, whose table is generated.

use super::data_generated::{UNIT_CATEGORIES, UnitCategory};
use super::js;

pub fn category(key: Option<&str>) -> Option<&'static UnitCategory> {
    let key = key?;
    UNIT_CATEGORIES.iter().find(|c| c.key == key)
}

/// The category a measurement falls back to when its own isn't known.
pub fn category_or_length(key: Option<&str>) -> Option<&'static UnitCategory> {
    category(key).or_else(|| category(Some("length")))
}

fn factor(category: &UnitCategory, unit: &str) -> Option<f64> {
    category
        .units
        .iter()
        .find(|(symbol, _)| *symbol == unit)
        .map(|(_, factor)| *factor)
}

pub fn contains(category: &UnitCategory, unit: &str) -> bool {
    factor(category, unit).is_some()
}

pub fn to_base(value: f64, unit: &str, category: &UnitCategory) -> Option<f64> {
    let factor = factor(category, unit)?;
    if !category.affine {
        return Some(value * factor);
    }
    match unit {
        "°C" => Some(value),
        "°F" => Some((value - 32.0) * (5.0 / 9.0)),
        "K" => Some(value - 273.15),
        _ => None,
    }
}

pub fn from_base(base: f64, unit: &str, category: &UnitCategory) -> Option<f64> {
    let factor = factor(category, unit)?;
    if !category.affine {
        return Some(base / factor);
    }
    match unit {
        "°C" => Some(base),
        "°F" => Some(base * (9.0 / 5.0) + 32.0),
        "K" => Some(base + 273.15),
        _ => None,
    }
}

/// A friendlier restatement: 1500 m is "1.5 km". The largest unit the value
/// reaches, to 4 places.
pub fn format(value: Option<f64>, unit: &str, category: &UnitCategory) -> String {
    let Some(value) = value.filter(|v| !v.is_nan()) else {
        return String::new();
    };
    let tidy = |n: f64| js::number_string(js::parse_number(&js::to_fixed(n, 4)));
    let plain = || format!("{} {unit}", tidy(value));
    if category.affine {
        return plain();
    }
    let Some(base) = to_base(value, unit, category) else {
        return plain();
    };
    let mut ordered: Vec<_> = category.units.iter().collect();
    ordered.sort_by(|a, b| b.1.total_cmp(&a.1));
    ordered
        .iter()
        .find(|(_, factor)| base.abs() >= *factor)
        .or(ordered.last())
        .map_or_else(plain, |(symbol, factor)| {
            format!("{} {symbol}", tidy(base / factor))
        })
}
