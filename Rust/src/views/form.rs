//! A form's HTML: the SDK's `bd-form__*` markup, with its steps, groups,
//! conditions and repeaters. Each field's own control is in `form_controls`.

use std::collections::HashMap;
use std::sync::Arc;

use maud::{Html, html};

use super::form_controls::control;
use crate::forms::controller::Form;
use crate::forms::js::{self, Json, Object};
use crate::forms::schema::{Field, is_layout_only};
use crate::pages::forms::{action, sorted_errors};

pub struct FormView<'a> {
    pub form: &'a Form,
    pub slug: &'a str,
    /// The submit button's.
    pub label: &'a str,
    /// Lines for the whole form.
    pub notices: &'a [String],
    /// Where BD serves icon pictures.
    pub icons: &'a str,
    pub searches: &'a HashMap<String, String>,
    /// Where the form is drawn, sent with it: `blog:my-post`. Empty for its
    /// own page.
    pub source: &'a str,
}

/// Where in the form a field is: at the top, or in a repeater's row.
#[derive(Clone, Copy)]
pub struct Place<'a> {
    /// Starts its name in the post: `kids.1.`
    key: &'a str,
    /// Starts its error's path: `kids[1].`
    path: &'a str,
    values: &'a Object,
    /// What conditions here read.
    conditions: &'a Object,
    /// Groups draw as cards, except inside a step or a row.
    flat: bool,
}

/// A field's name in the post.
pub fn name(key: &str, part: &str) -> String {
    match part {
        "" => format!("f.{key}"),
        _ => format!("f.{key}.{part}"),
    }
}

/// Letters, digits, `_` and `-`, for an id a selector can name.
pub fn plain(text: &str) -> String {
    let safe = |c: char| c.is_ascii_alphanumeric() || c == '_' || c == '-';
    text.chars()
        .map(|c| if safe(c) { c } else { '-' })
        .collect()
}

pub fn form_id(slug: &str) -> String {
    format!("bd-form-{}", plain(slug))
}

pub fn notice(text: &str) -> Html {
    html! { div class="bd-form__error" role="alert" { (text) } }
}

/// In place of a form that didn't load.
pub fn failed(text: &str) -> Html {
    html! {
        div class="bd-form" data-bd-status="error" { div class="bd-form__error" { (text) } }
    }
}

pub fn sent(view: &FormView<'_>, sample: bool) -> Html {
    html! {
        div class="bd-form" id=(form_id(view.slug)) data-bd-status="submitted" {
            div class="bd-form__success" role="status" {
                p class="bd-form__success-title" { "Thanks, we got it." }
                @if sample {
                    p class="bd-form__success-note" { "This is the bundled sample, so nothing was sent." }
                }
                a class="bd-btn bd-btn--ghost" href=(action(view.slug)) { "Fill it in again" }
            }
        }
    }
}

pub fn form(view: &FormView<'_>) -> Html {
    let form = view.form;
    let schema = &form.schema;
    let steps = form.steps();
    let stepped = form.is_consecutive() && steps.len() > 1;
    let conditions = form.condition_values();
    let top = Place {
        key: "",
        path: "",
        values: &form.values,
        conditions: &conditions,
        flat: stepped,
    };
    let errors = sorted_errors(form);
    let marked: Vec<_> = errors.iter().map(|p| p.as_str()).collect();
    let action = action(view.slug);
    // The form posts its buttons, and the div inside posts each change. Two
    // elements, because htmx remembers the last button clicked on a form and
    // sends it with that form's later posts: a change after "Add a row" would
    // add another. They share one queue, where a newer post replaces an older.
    html! {
        form class="bd-form" id=(form_id(view.slug)) data-bd-status="idle" method="post"
            action=(action) enctype="multipart/form-data" novalidate hx-post=(action)
            hx-encoding="multipart/form-data" hx-trigger="submit" hx-target="this" hx-ext="morph"
            hx-swap="morph:{ignoreActiveValue:true}" hx-sync="this:replace" {
            // The first button is the one Enter presses.
            button class="bd-form__default" type="submit" name="_action" value="default"
                tabindex="-1" aria-hidden="true" { "Continue" }
            input type="hidden" name="_step" value=(form.step());
            input type="hidden" name="_errors" value=(marked.join(","));
            input type="hidden" name="_label" value=(view.label);
            @if !view.source.is_empty() { input type="hidden" name="_source" value=(view.source); }
            div class="bd-form__live" hx-post=(action) hx-trigger="change" hx-target="closest form"
                hx-sync="closest form:replace" {
                @if let Some(icon) = &schema.org_icon { img class="bd-form__org-icon" src=(icon) alt=""; }
                @if schema.title.is_some() || schema.description.is_some() {
                    div class="bd-form__header" {
                        @if let Some(title) = &schema.title { h2 class="bd-form__title" { (title) } }
                        @if let Some(text) = &schema.description { p class="bd-form__description" { (text) } }
                    }
                }
                @if stepped { (progress(form, &steps)) }
                @for text in view.notices { (notice(text)) }
                (summary(form, &marked))
                @if stepped {
                    @for (i, step) in steps.iter().enumerate() {
                        div class="bd-step" data-bd-step=(i) hidden[i != form.step()] { (tree(step, view, top)) }
                    }
                } @else {
                    (tree(&schema.fields, view, top))
                }
                (buttons(view, stepped))
            }
        }
    }
}

fn summary(form: &Form, marked: &[&str]) -> Html {
    let labels: Vec<_> = marked
        .iter()
        .filter_map(|path| form.field(path.rsplit('.').next()?))
        .map(|field| field.label.as_str())
        .filter(|label| !label.is_empty())
        .collect();
    html! {
        @if !labels.is_empty() {
            div class="bd-form__error-summary" role="alert" {
                div class="bd-form__error-summary-title" {
                    "Please complete the highlighted " @if labels.len() == 1 { "field." } @else { "fields." }
                }
                div class="bd-form__error-summary-list" { (labels.join(", ")) }
            }
        }
    }
}

fn step_title(step: &[Arc<Field>], index: usize) -> String {
    let field = step.first();
    let title = field.and_then(|f| f.step_title.clone());
    title
        .or_else(|| Some(field?.label.clone()))
        .filter(|t| !t.is_empty())
        .unwrap_or_else(|| format!("Step {}", index + 1))
}

fn progress(form: &Form, steps: &[Vec<Arc<Field>>]) -> Html {
    let settings = &form.schema.settings;
    let now = form.step();
    html! {
        @if settings.show_progress != Some(true) {
        } @else if settings.progress_style.as_deref() == Some("bar") {
            @let percent = (now + 1) * 100 / steps.len().max(1);
            div class="bd-progress bd-progress--bar" {
                span class="bd-progress__count" { (now + 1) " / " (steps.len()) }
                div class="bd-progress__track" {
                    div class="bd-progress__fill" style={ "width:" (percent) "%" } {}
                }
            }
        } @else {
            div class="bd-progress bd-progress--steps" {
                div class="bd-progress__steps" {
                    @for (i, step) in steps.iter().enumerate() {
                        @let (done, current) = (i < now, i == now);
                        @let state = if current { "current" } else { "done" };
                        @let class = |part: &str| if i > now {
                            format!("bd-progress__{part}")
                        } else {
                            format!("bd-progress__{part} bd-progress__{part}--{state}")
                        };
                        @if i > 0 {
                            div class={ "bd-progress__line" @if i <= now { " bd-progress__line--done" } } {}
                        }
                        button class=(class("step")) type="submit" name="_action" value={ "step:" (i) }
                            disabled[!done] aria-current=[current.then_some("step")] {
                            span class=(class("dot")) { @if done { "✓" } @else { (i + 1) } }
                            span class="bd-progress__title" { (step_title(step, i)) }
                        }
                    }
                }
            }
        }
    }
}

fn buttons(view: &FormView<'_>, stepped: bool) -> Html {
    html! {
        div class="bd-nav" {
            @if stepped {
                button class="bd-btn bd-btn--ghost bd-btn--back" type="submit" name="_action"
                    value="back" disabled[view.form.step() == 0] { "Back" }
            }
            @if stepped && !view.form.is_last_step() {
                button class="bd-btn bd-btn--next" type="submit" name="_action" value="next" { "Next" }
            } @else {
                button class="bd-btn bd-btn--submit" type="submit" name="_action" value="submit" {
                    span class="bd-btn__label" { (view.label) }
                    span class="bd-btn__busy" { "Sending…" }
                }
            }
        }
    }
}

fn tree(fields: &[Arc<Field>], view: &FormView<'_>, at: Place<'_>) -> Html {
    html! { div class="bd-tree" { @for field in fields { (node(field, view, at)) } } }
}

fn node(field: &Arc<Field>, view: &FormView<'_>, at: Place<'_>) -> Html {
    let kids = field.children.as_slice();
    let visible = || view.form.is_visible(field, at.conditions);
    match field.kind.as_str() {
        "input_group" => {
            // One question at a time: the rest wait for the one before.
            let shown = if field.concurrent_reveal {
                crate::forms::rules::reveal_count(kids, at.values)
            } else {
                kids.len()
            };
            let (now, later) = kids.split_at_checked(shown).unwrap_or((kids, &[]));
            html! {
                div class={ "bd-group bd-group--" @if at.flat { "flat" } @else { "card" } }
                    data-bd-group=(css_key(field)) hidden[!visible()] {
                    @if field.show_group_label == Some(true) && !field.label.is_empty() {
                        div class="bd-group__label" { (field.label) }
                    }
                    (tree(now, view, at))
                    @if !later.is_empty() { div hidden { (tree(later, view, at)) } }
                }
            }
        }
        // Hidden, not left out: what's typed comes back if the condition does.
        "condition_block" => html! {
            div class="bd-condition" hidden[!visible()] { (tree(kids, view, at)) }
        },
        "or_condition" => either(field, view, at),
        "flex_row" => html! {
            div class="bd-flex-row" {
                @for kid in kids {
                    div class="bd-flex-row__cell" { (tree(std::slice::from_ref(kid), view, at)) }
                }
            }
        },
        "reference_value" => Html::default(),
        _ => row(field, view, at),
    }
}

fn either(field: &Field, view: &FormView<'_>, at: Place<'_>) -> Html {
    let labels = field.either.clone().unwrap_or_default();
    let error = view.form.errors.get(&format!("{}{}", at.path, field.id));
    let side = |index: usize, label: Option<String>, other: &str| {
        html! {
            div class="bd-or__side" {
                div class="bd-or__side-label" { (label.as_deref().unwrap_or(other)) }
                @if let Some(kid) = field.children.get(index) { (tree(std::slice::from_ref(kid), view, at)) }
            }
        }
    };
    html! {
        div class={ "bd-or" @if error.is_some() { " bd-or--error" } } {
            @if !field.label.is_empty() {
                div class="bd-or__label" { (field.label) span class="bd-or__hint" { " Fill at least one side" } }
            }
            div class="bd-or__grid" {
                (side(0, labels.left_label, "Option A"))
                div class="bd-or__divider" { span class="bd-or__badge" { "OR" } }
                (side(1, labels.right_label, "Option B"))
            }
            @if let Some(error) = error { p class="bd-or__error" { (error) } }
        }
    }
}

/// The name a stylesheet can pick this element out by.
fn css_key(field: &Field) -> &str {
    let named = field.output_key.as_deref().or(field.key.as_deref());
    named
        .map(str::trim)
        .filter(|k| !k.is_empty())
        .unwrap_or(&field.id)
}

/// Everything a control needs to draw itself.
pub struct Control<'a> {
    pub view: &'a FormView<'a>,
    pub field: &'a Field,
    pub key: &'a str,
    /// What its picture of the world is: the value, or nothing.
    pub value: Option<&'a Json>,
    pub id: &'a str,
    /// The help and the error, for screen readers.
    pub described: Option<&'a str>,
    pub invalid: Option<&'static str>,
    /// The label, for a control that's a group of boxes.
    pub labelled: Option<&'a str>,
    path: &'a str,
}

impl Control<'_> {
    pub fn name(&self, part: &str) -> String {
        name(self.key, part)
    }

    /// The value as text, or "".
    pub fn text(&self) -> String {
        shown(self.value)
    }

    /// One part of the value as text.
    pub fn part(&self, part: &str) -> String {
        shown(self.value.and_then(|v| v.get(part)))
    }

    /// The chosen values, of one or of several.
    pub fn picked(&self) -> Vec<String> {
        match self.value {
            Some(list @ Json::Arr(_)) => list.strings(),
            value => Some(shown(value))
                .into_iter()
                .filter(|v| !v.is_empty())
                .collect(),
        }
    }
}

fn shown(value: Option<&Json>) -> String {
    match value {
        Some(Json::Str(_) | Json::Num(_)) => js::string(value),
        _ => String::new(),
    }
}

/// Types whose control says its own label, or has none.
fn has_label(field: &Field) -> bool {
    !is_layout_only(&field.kind) && field.kind != "boolean" && !field.label.is_empty()
}

/// Drawn as one box, which a `<label for>` can name. The rest are groups.
fn is_one_box(field: &Field) -> bool {
    match field.kind.as_str() {
        "time_picker" => field.time_mode() == "simple",
        "radio" | "checkbox" | "star_rating" | "happiness_rating" | "color_picker"
        | "choice_cards" | "date_range" | "month_year" | "name" | "address" | "calculation"
        | "collection_select" | "service_selector" | "icon_select" | "image_input" | "schedule"
        | "credit_card" | "multi_populator" | "file_upload" => false,
        _ => true,
    }
}

fn row(field: &Field, view: &FormView<'_>, at: Place<'_>) -> Html {
    let key = format!("{}{}", at.key, field.id);
    let path = format!("{}{}", at.path, field.id);
    let error = view.form.errors.get(&path);
    let id = plain(&format!("bd-{}-{key}", view.slug));
    let (label_id, error_id, help_id) = (
        format!("{id}-label"),
        format!("{id}-error"),
        format!("{id}-help"),
    );
    let help = field.help_text.as_deref().filter(|h| !h.is_empty());
    let described: Vec<_> = [error.map(|_| &error_id), help.map(|_| &help_id)]
        .into_iter()
        .flatten()
        .map(String::as_str)
        .collect();
    let described = described.join(" ");
    let one_box = is_one_box(field);
    let posts = !is_layout_only(&field.kind) && field.kind != "calculation";
    let drawn = Control {
        view,
        field,
        key: &key,
        value: at.values.get(&field.id),
        id: &id,
        described: Some(described.as_str()).filter(|d| !d.is_empty()),
        invalid: error.map(|_| "true"),
        labelled: (has_label(field) && !one_box).then_some(&label_id),
        path: &path,
    };
    let label = html! {
        (field.label)
        @if field.required { span class="bd-field__required" aria-hidden="true" { " *" } }
    };
    html! {
        div class={
            "bd-field bd-field--" (field.kind)
            @if field.required { " bd-field--required" }
            @if error.is_some() { " bd-field--error" }
        } data-field-id=(field.id) data-bd-field=(css_key(field)) data-bd-type=(field.kind) {
            @if !has_label(field) {
            } @else if one_box {
                label class="bd-field__label" id=(label_id) for=(id) { (label) }
            } @else {
                span class="bd-field__label" id=(label_id) { (label) }
            }
            @if posts { input type="hidden" name=(name(&key, "~")) value="1"; }
            @if field.kind == "multi_populator" { (repeater(&drawn)) } @else { (control(&drawn)) }
            @if let Some(error) = error { p class="bd-field__error" id=(error_id) { (error) } }
            @if let Some(help) = help { p class="bd-field__help" id=(help_id) { (help) } }
        }
    }
}

fn repeater(c: &Control<'_>) -> Html {
    let config = c.field.populator.clone().unwrap_or_default();
    let most = c.field.max_entries();
    let least = config.min_instances.unwrap_or(1.0).clamp(1.0, 50.0) as usize;
    let rows = c.value.and_then(Json::as_arr).unwrap_or_default();
    let count = rows.len().max(least);
    let item = config.item_label.as_deref().unwrap_or("Item");
    let small = item.to_lowercase();
    let empty = Object::new();
    html! {
        div role="group" aria-labelledby=[c.labelled] {
            div class="bd-repeater" {
                input type="hidden" name=(c.name("rows")) value=(count);
                @for i in 0..count {
                    @let values = rows.get(i).and_then(Json::as_obj).unwrap_or(&empty);
                    @let (key, path) = (format!("{}.{i}.", c.key), format!("{}[{i}].", c.path));
                    fieldset class="bd-repeater__row" {
                        legend class="bd-repeater__legend" { (item) " " (i + 1) }
                        (tree(&c.field.children, c.view, Place {
                            key: &key, path: &path, values, conditions: values, flat: true,
                        }))
                        @if count > least {
                            button class="bd-btn bd-btn--ghost bd-btn--sm bd-repeater__remove" type="submit"
                                name="_action" value={ "remove-row:" (c.key) ":" (i) } {
                                "Remove " (small) " " (i + 1)
                            }
                        }
                    }
                }
                @if count < most {
                    button class="bd-btn bd-btn--ghost bd-repeater__add" type="submit" name="_action"
                        value={ "add-row:" (c.key) } {
                        @if let Some(label) = &config.add_button_label { (label) } @else { "Add " (small) }
                    }
                }
            }
        }
    }
}
