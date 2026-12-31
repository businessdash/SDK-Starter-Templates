//! What a visitor reads under a field: one function, so the same problem
//! reads the same everywhere. Reword or translate it here.

use super::js;
use super::schema::Field;

pub fn message(reason: &str, label: &str, field: Option<&Field>) -> String {
    let name = if label.is_empty() {
        "This field"
    } else {
        label
    };
    let kind = field.map_or("", |f| f.kind.as_str());
    let fixed = match reason {
        "required" => match kind {
            "boolean" if field.is_some_and(|f| f.must_be_true) => "Please confirm to continue.",
            "or_condition" => "Fill in at least one side to continue.",
            "multi_populator" => "Add at least one entry.",
            _ => return format!("{name} is required."),
        },
        "business_email" => "Please use your work email address.",
        "regex" => return format!("{name} isn't in the expected format."),
        "options" => "Choose one of the listed options.",
        "unknown_field" => return format!("{name} isn't part of this form."),
        "range_order" => "The end must come after the start.",
        "range_same_day" => "Choose an end date after the start date.",
        "format" => match kind {
            "email" => "Enter a valid email address.",
            "phone" => "Enter a valid phone number.",
            "url" | "image_input" => "Enter a valid web address, like example.com.",
            "address" => "Enter a 5-digit ZIP code.",
            "month_year" => "Choose a month and a year.",
            "color_picker" => "Enter a hex color, like #3366FF.",
            "schedule" => "Choose a valid time.",
            "number" | "measurement" => "Enter a whole number.",
            "currency" => {
                let currency = field.and_then(|f| f.currency.as_ref());
                if currency.and_then(|c| c.allow_decimal) == Some(false) {
                    "Enter a whole amount."
                } else {
                    "Enter an amount of 0 or more."
                }
            }
            _ => return format!("{name} isn't valid."),
        },
        "min" => {
            let least = field.and_then(|f| super::rules::number_limits(f).0);
            let least = js::number_string(least.unwrap_or(0.0));
            return format!("Enter {least} or more.");
        }
        "max" => return too_much(name, field),
        "type" => return format!("{name} has an invalid value."),
        _ => {
            // A repeater reports its child: "Age: max".
            let Some((child, reason)) = reason.split_once(':') else {
                return format!("{name} isn't valid.");
            };
            let inner = message(reason.trim(), "", None).to_lowercase();
            return format!("{child}: {inner}");
        }
    };
    fixed.to_owned()
}

fn too_much(name: &str, field: Option<&Field>) -> String {
    let Some(field) = field else {
        return format!("{name} is too long.");
    };
    if let (_, Some(most)) = super::rules::number_limits(field) {
        return format!("Enter {} or less.", js::number_string(most));
    }
    match field.kind.as_str() {
        "file_upload" => match field.max_files() {
            1 => "Attach at most 1 file.".to_owned(),
            n => format!("Attach at most {n} files."),
        },
        "star_rating" => format!(
            "Choose up to {} stars.",
            js::number_string(field.max_stars())
        ),
        _ => format!("{name} is too long."),
    }
}
