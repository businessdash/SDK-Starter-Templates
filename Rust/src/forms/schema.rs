//! A live form as BD publishes it (`GET /forms/{slug}`): the whole builder
//! tree, with layout containers, conditions, repeaters and each field's own
//! configuration.
//!
//! Everything reads leniently: a config of the wrong shape counts as absent,
//! so one bad element never takes the form down.

use std::collections::BTreeMap;
use std::sync::Arc;

use serde::de::DeserializeOwned;
use serde::{Deserialize, Serialize};
use serde_json::Value;

use super::js::Json;
use crate::util::random_hex;

fn opt<T: DeserializeOwned>(value: &Value, key: &str) -> Option<T> {
    let found = value.get(key)?;
    serde_json::from_value::<Option<T>>(found.clone())
        .ok()
        .flatten()
}

#[derive(Clone, Debug, Default)]
pub struct FormSchema {
    pub id: String,
    pub slug: String,
    pub title: Option<String>,
    pub description: Option<String>,
    pub fields: Vec<Arc<Field>>,
    pub settings: FormSettings,
    /// The org's picture, sent only when the form opts into showing it.
    pub org_icon: Option<String>,
    pub actions: Vec<FormAction>,
    /// Functions a `calculation` runs here. Sensitive ones aren't sent: BD
    /// computes those on submit.
    pub functions: Vec<BusinessFunction>,
}

impl FormSchema {
    pub fn from_value(value: &Value) -> Option<Self> {
        value.as_object()?;
        Some(FormSchema {
            id: opt(value, "id").unwrap_or_default(),
            slug: opt(value, "slug").unwrap_or_default(),
            title: opt(value, "name").or_else(|| opt(value, "title")),
            description: opt(value, "description"),
            fields: Field::list(value.get("fields")),
            settings: opt(value, "settings").unwrap_or_default(),
            org_icon: opt(value, "orgIcon"),
            actions: opt(value, "actions").unwrap_or_default(),
            functions: opt(value, "businessFunctions").unwrap_or_default(),
        })
    }
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct FormSettings {
    /// One top-level element per step, with Next and Back.
    pub is_consecutive: Option<bool>,
    pub show_progress: Option<bool>,
    /// `bar` or `steps`.
    pub progress_style: Option<String>,
}

/// What happens after a submission, so a form can say "you'll get coupon X".
#[derive(Clone, Debug, Deserialize)]
pub struct FormAction {
    #[serde(rename = "type")]
    pub kind: String,
    pub coupon: Option<Coupon>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Coupon {
    pub code: Option<String>,
    pub notice: Option<String>,
    pub fine_print: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default)]
pub struct BusinessFunction {
    pub id: String,
    pub slug: String,
    pub inputs: Vec<FunctionInput>,
    pub outputs: Vec<FunctionOutput>,
}

#[derive(Clone, Debug, Deserialize)]
pub struct FunctionInput {
    pub key: String,
    /// `number`, `text`, `boolean`, `date`, `object` or `any`.
    #[serde(rename = "type")]
    pub kind: String,
    pub required: Option<bool>,
    pub default: Option<Json>,
}

#[derive(Clone, Debug, Deserialize)]
pub struct FunctionOutput {
    pub key: String,
    #[serde(rename = "type")]
    pub kind: String,
    pub formula: String,
    pub fallback: Option<Json>,
}

/// When a `condition_block` or an `input_group` shows.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ConditionRule {
    pub field_id: Option<String>,
    /// The older single clause.
    pub operator: Option<String>,
    pub value: Option<String>,
    pub clauses: Option<Vec<Clause>>,
    /// `all` (the default) or `any`.
    #[serde(rename = "match")]
    pub matching: Option<String>,
    /// For a `collection_select`: compare this column of the chosen record
    /// (`__label__` is its label) instead of the record's id.
    pub match_field: Option<String>,
}

#[derive(Clone, Debug, Deserialize)]
pub struct Clause {
    pub operator: String,
    pub value: Option<String>,
}

macro_rules! configs {
    ($($name:ident { $($field:ident : $kind:ty),* $(,)? })*) => {$(
        #[derive(Clone, Debug, Default, Deserialize)]
        #[serde(rename_all = "camelCase", default)]
        pub struct $name { $(pub $field: Option<$kind>,)* }
    )*};
}

// Whole numbers read as f64 too: BD may write 5 as 5.0.
configs! {
    Validation { min: f64, max: f64 }
    EmailConfig { business_only: bool }
    NameConfig { prefix: bool, middle: bool, suffix: bool, nicknames: bool }
    PhoneConfig { international: bool, show_flags: bool }
    TextareaConfig { rows: f64 }
    SliderConfig { min: f64, max: f64, step: f64, unit: String }
    ImageConfig { src: String, alt: String, width: f64, height: f64 }
    FileConfig { allowed_types: Vec<String>, max_files: f64, max_size: f64 }
    IconConfig { allowed_icons: Vec<String> }
    ImageInputConfig { allowed_types: Vec<String>, max_size: f64, show_preview: bool, sources: String }
    MonthYearConfig { min_year: f64, max_year: f64 }
    ScheduleConfig {
        mode: String, allow_asap: bool, days: Vec<String>, time_windows: Vec<String>,
        granular_times: bool, allow_notes: bool,
    }
    PaymentConfig { mode: String, amount_cents: f64, currency: String, description: String }
    FlexConfig { justify: String, align: String, gap: f64 }
    StarRatingConfig { max_stars: f64 }
    DateRangeConfig { allow_same_day: bool }
    OrConditionConfig { left_label: String, right_label: String }
    TimeConfig { mode: String, format: String, step_minutes: f64 }
    ChoiceConfig { mode: String, options: Vec<ChoiceOption> }
    ListConfig { variant: String, title: String, items: Vec<ListItem> }
    PopulatorConfig { max_instances: f64, min_instances: f64, add_button_label: String, item_label: String }
    UnitConfig { category: String, units: Vec<String>, mode: String, default_unit: String, allow_decimal: bool }
    CurrencyConfig { currency: String, symbol: String, allow_negative: bool, allow_decimal: bool }
    TableConfig { columns: Vec<TableColumn>, rows: Vec<TableRow>, highlight_column: f64 }
    TableRow { cells: Vec<String> }
    CalculationConfig {
        mode: String, formula: String, function_id: String, output_key: String,
        input_map: Vec<Binding>, display: CalcDisplay, sensitive: bool,
    }
    CalcDisplay { show: bool, prefix: String, suffix: String, decimals: f64 }
    ServiceConfig { options: Vec<ServiceOption>, multi: bool }
    CollectionSelectConfig { multi: bool }
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ChoiceOption {
    pub label: String,
    pub image_url: Option<String>,
    pub price: Option<String>,
    pub description: Option<String>,
}

#[derive(Clone, Debug, Deserialize)]
pub struct ListItem {
    pub text: String,
    pub description: Option<String>,
    pub icon: Option<String>,
}

#[derive(Clone, Debug, Deserialize)]
pub struct TableColumn {
    pub header: String,
    /// `text` or `check`.
    #[serde(rename = "type")]
    pub kind: Option<String>,
    pub align: Option<String>,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Binding {
    pub variable: String,
    pub field_id: String,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ServiceOption {
    pub id: String,
    pub title: String,
    pub estimated_hours: Option<f64>,
}

/// One node of the form: an input, a static block or a container. `kind`
/// stays text, so an element newer than this code still shows as a plain
/// input and keeps its value.
#[derive(Clone, Debug, Default)]
pub struct Field {
    pub id: String,
    pub kind: String,
    pub label: String,
    pub required: bool,
    /// The name the submission sends this value under.
    pub key: Option<String>,
    pub output_key: Option<String>,
    pub content: Option<String>,
    pub more_content: Option<String>,
    pub placeholder: Option<String>,
    pub help_text: Option<String>,
    pub step_title: Option<String>,
    pub regex_pattern: Option<String>,
    pub options: Option<Vec<String>>,
    pub default_value: Option<Json>,
    /// How it's drawn; never changes the value's shape.
    pub display: Option<String>,
    pub allow_custom: Option<bool>,
    pub allow_decimal: Option<bool>,
    pub allow_negative: Option<bool>,
    /// Consent: only `true` can be submitted.
    pub must_be_true: bool,
    pub autocomplete: Option<String>,
    pub concurrent_reveal: bool,
    pub show_group_label: Option<bool>,
    pub explode_options: bool,
    pub explode_month_year: bool,
    pub reference_field_id: Option<String>,
    pub condition: Option<ConditionRule>,
    pub validation: Option<Validation>,
    pub children: Vec<Arc<Field>>,
    pub email: Option<EmailConfig>,
    pub name: Option<NameConfig>,
    pub phone: Option<PhoneConfig>,
    pub textarea: Option<TextareaConfig>,
    pub slider: Option<SliderConfig>,
    pub image: Option<ImageConfig>,
    pub file: Option<FileConfig>,
    pub icon: Option<IconConfig>,
    pub image_input: Option<ImageInputConfig>,
    pub month_year: Option<MonthYearConfig>,
    pub schedule: Option<ScheduleConfig>,
    pub payment: Option<PaymentConfig>,
    pub flex: Option<FlexConfig>,
    pub stars: Option<StarRatingConfig>,
    pub date_range: Option<DateRangeConfig>,
    pub either: Option<OrConditionConfig>,
    pub time: Option<TimeConfig>,
    pub choice: Option<ChoiceConfig>,
    pub list: Option<ListConfig>,
    pub populator: Option<PopulatorConfig>,
    pub unit: Option<UnitConfig>,
    pub currency: Option<CurrencyConfig>,
    pub table: Option<TableConfig>,
    pub calculation: Option<CalculationConfig>,
    pub service: Option<ServiceConfig>,
    pub collection: Option<CollectionSelectConfig>,
    /// The element as received: a quiz reads its answer key from here.
    pub raw: Value,
}

impl Field {
    pub fn list(value: Option<&Value>) -> Vec<Arc<Field>> {
        value
            .and_then(Value::as_array)
            .map(|items| {
                items
                    .iter()
                    .filter(|item| item.is_object())
                    .map(|item| Arc::new(Field::from_value(item)))
                    .collect()
            })
            .unwrap_or_default()
    }

    pub fn from_value(v: &Value) -> Field {
        let flag = |key: &str| opt::<bool>(v, key).unwrap_or(false);
        Field {
            id: opt(v, "id").unwrap_or_else(|| format!("field-{}", random_hex(4))),
            kind: opt(v, "type").unwrap_or_else(|| "text".to_owned()),
            label: opt(v, "label").unwrap_or_default(),
            required: flag("required"),
            key: opt(v, "key"),
            output_key: opt(v, "outputKey"),
            content: opt(v, "content"),
            more_content: opt(v, "moreContent"),
            placeholder: opt(v, "placeholder"),
            help_text: opt(v, "helpText"),
            step_title: opt(v, "stepTitle"),
            regex_pattern: opt(v, "regexPattern"),
            options: opt::<Vec<Json>>(v, "options").map(|list| Json::Arr(list).strings()),
            default_value: opt(v, "defaultValue"),
            display: opt(v, "display"),
            allow_custom: opt(v, "allowCustom"),
            allow_decimal: opt(v, "allowDecimal"),
            allow_negative: opt(v, "allowNegative"),
            must_be_true: flag("mustBeTrue"),
            autocomplete: opt(v, "autocomplete"),
            concurrent_reveal: flag("concurrentReveal"),
            show_group_label: opt(v, "showGroupLabel"),
            explode_options: flag("explodeOptions"),
            explode_month_year: flag("explodeMonthYear"),
            reference_field_id: opt(v, "referenceFieldId"),
            condition: opt(v, "conditionRule"),
            validation: opt(v, "validation"),
            children: Field::list(v.get("children")),
            email: opt(v, "emailConfig"),
            name: opt(v, "nameConfig"),
            phone: opt(v, "phoneConfig"),
            textarea: opt(v, "textareaConfig"),
            slider: opt(v, "sliderConfig"),
            image: opt(v, "imageConfig"),
            file: opt(v, "fileConfig"),
            icon: opt(v, "iconConfig"),
            image_input: opt(v, "imageInputConfig"),
            month_year: opt(v, "monthYearConfig"),
            schedule: opt(v, "scheduleConfig"),
            payment: opt(v, "paymentConfig"),
            flex: opt(v, "flexConfig"),
            stars: opt(v, "starRatingConfig"),
            date_range: opt(v, "dateRangeConfig"),
            either: opt(v, "orConditionConfig"),
            time: opt(v, "timeConfig"),
            choice: opt(v, "choiceConfig"),
            list: opt(v, "listConfig"),
            populator: opt(v, "populatorConfig"),
            unit: opt(v, "unitConfig"),
            currency: opt(v, "currencyConfig"),
            table: opt(v, "tableConfig"),
            calculation: opt(v, "calculationConfig"),
            service: opt(v, "serviceConfig"),
            collection: opt(v, "collectionSelectConfig"),
            raw: v.clone(),
        }
    }

    pub fn time_mode(&self) -> &str {
        self.time
            .as_ref()
            .and_then(|t| t.mode.as_deref())
            .unwrap_or("simple")
    }

    /// Several cards may be picked.
    pub fn cards_multi(&self) -> bool {
        self.choice.as_ref().and_then(|c| c.mode.as_deref()) == Some("multi")
    }

    /// Several records may be picked.
    pub fn records_multi(&self) -> bool {
        self.collection.as_ref().and_then(|c| c.multi) == Some(true)
    }

    pub fn card_options(&self) -> &[ChoiceOption] {
        self.choice
            .as_ref()
            .and_then(|c| c.options.as_deref())
            .unwrap_or_default()
    }

    /// Instant booking: the visitor picks an open time.
    pub fn books_a_slot(&self) -> bool {
        self.kind == "schedule"
            && self.schedule.as_ref().and_then(|s| s.mode.as_deref()) == Some("auto")
    }

    pub fn service_options(&self) -> &[ServiceOption] {
        self.service
            .as_ref()
            .and_then(|s| s.options.as_deref())
            .unwrap_or_default()
    }

    pub fn max_stars(&self) -> f64 {
        self.stars.as_ref().and_then(|s| s.max_stars).unwrap_or(5.0)
    }

    pub fn max_files(&self) -> usize {
        self.file
            .as_ref()
            .and_then(|f| f.max_files)
            .map_or(1, |n| n.max(0.0) as usize)
    }

    pub fn max_entries(&self) -> usize {
        self.populator
            .as_ref()
            .and_then(|p| p.max_instances)
            .map_or(10, |n| {
                n.clamp(0.0, super::rules::MAX_ARRAY as f64) as usize
            })
    }
}

/// Never required-checked: layout, fixed copy, and values nobody types.
pub fn is_static_or_layout(kind: &str) -> bool {
    is_layout_only(kind) || matches!(kind, "stepper" | "calculation")
}

/// Carries no submitted value at all.
pub fn is_layout_only(kind: &str) -> bool {
    matches!(
        kind,
        "title"
            | "subtitle"
            | "separator"
            | "flex_row"
            | "input_group"
            | "condition_block"
            | "or_condition"
            | "image"
            | "richtext"
            | "body_text"
            | "bullet_list"
            | "table"
            | "reference_value"
    )
}

/// Every field of the tree by id.
pub fn fields_by_id(fields: &[Arc<Field>]) -> BTreeMap<String, Arc<Field>> {
    fn walk(nodes: &[Arc<Field>], out: &mut BTreeMap<String, Arc<Field>>) {
        for field in nodes {
            out.insert(field.id.clone(), field.clone());
            walk(&field.children, out);
        }
    }
    let mut out = BTreeMap::new();
    walk(fields, &mut out);
    out
}

/// A record offered by a `collection_select`.
#[derive(Clone, Debug, Deserialize, Serialize)]
pub struct CollectionOption {
    pub value: String,
    pub label: String,
    pub image: Option<String>,
    /// The columns a condition may compare.
    #[serde(rename = "match")]
    pub columns: Option<BTreeMap<String, String>>,
}
