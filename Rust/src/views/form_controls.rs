//! One field's control, by its type. A type newer than this list draws as a
//! text box, so its answer still gets through.

use maud::{Html, html};

use super::form::{Control, plain};
use crate::bd::post_html;
use crate::dates;
use crate::forms::js::{self, Json};
use crate::forms::rules::{self, number_limits, table_check};
use crate::forms::schema::{Field, ListConfig, TableConfig};
use crate::forms::{calculation, units};
use crate::util::random_hex;

pub fn control(c: &Control<'_>) -> Html {
    let field = c.field;
    match field.kind.as_str() {
        "title" => html! { h2 class="bd-field__title" { (field.label) } },
        "subtitle" => html! { h3 class="bd-field__subtitle" { (field.label) } },
        "separator" => html! { hr class="bd-field__separator"; },
        "richtext" => html! {
            // XSS-SAFETY: rebuilt from an allowlist by `post_html`.
            div class="bd-field__richtext bd-prose" {
                (Html::from_already_escaped(post_html::safe(field.content.as_deref())))
            }
        },
        "body_text" => html! {
            @if let Some(text) = &field.content { p class="bd-field__body" { (text) } }
        },
        "image" => image(field),
        "bullet_list" => bullets(&field.list.clone().unwrap_or_default(), c.view.icons),
        "table" => table(&field.table.clone().unwrap_or_default()),
        "textarea" | "rich_text_input" => textarea(c),
        "select" => {
            let options = field.options.iter().flatten();
            let options = options.map(|o| (o.clone(), o.clone())).collect::<Vec<_>>();
            select(c, "Select…", &options, "")
        }
        "radio" => choices(c, false),
        "checkbox" => choices(c, true),
        "boolean" => boolean(c),
        "phone" => phone(c),
        "number" | "stepper" => number(c),
        "currency" => currency(c),
        "slider" => slider(c),
        "star_rating" => stars(c),
        "happiness_rating" => happiness(c),
        "color_picker" => colors(c),
        "choice_cards" => cards(c),
        "service_selector" => services(c),
        "collection_select" => records(c),
        "icon_select" => icons(c),
        "date_range" => pair(c, "date", [("start", "Start"), ("end", "End")]),
        "month_year" => month_year(c),
        "time_picker" => time(c),
        "schedule" if field.books_a_slot() => slots(c),
        "schedule" => availability(c),
        "name" => person_name(c),
        "address" => address(c),
        "url" => text_box(c, "url", &c.part("url"), "https://"),
        "tags" => text_box(c, "text", &c.picked().join(", "), "Separate with commas"),
        "email" => text_box(c, "email", &c.text(), "you@example.com"),
        "date" => text_box(c, "date", &c.text(), ""),
        "measurement" => measurement(c),
        "calculation" => calculated(c),
        "file_upload" => files(c),
        "image_input" => image_input(c),
        "credit_card" => card(field),
        _ => text_box(c, "text", &c.text(), ""),
    }
}

// Shown, not asked

fn image(field: &Field) -> Html {
    let config = field.image.clone().unwrap_or_default();
    html! {
        @if let Some(src) = config.src.filter(|s| !s.is_empty()) {
            img class="bd-field__image" src=(src) alt=(config.alt.unwrap_or_default())
                width=[config.width.map(js::number_string)] height=[config.height.map(js::number_string)];
        }
    }
}

fn icon(base: &str, name: &str, size: u32) -> Html {
    html! {
        img src={ (base) "/" (crate::bd::client::esc(name)) ".svg" } alt="" loading="lazy"
            width=(size) height=(size);
    }
}

fn bullets(config: &ListConfig, icons: &str) -> Html {
    let items = config.items.iter().flatten();
    html! {
        @if config.variant.as_deref() == Some("details") {
            div class="bd-field__points" {
                @for item in items {
                    div class="bd-field__point" {
                        @if let Some(name) = item.icon.as_deref().filter(|i| !i.is_empty()) {
                            span class="bd-field__point-icon" aria-hidden="true" { (icon(icons, name, 20)) }
                        }
                        span class="bd-field__point-body" {
                            span class="bd-field__point-title" { (item.text) }
                            @if let Some(about) = &item.description {
                                span class="bd-field__point-desc" { (about) }
                            }
                        }
                    }
                }
            }
        } @else {
            div class="bd-field__bullets" {
                @if let Some(title) = &config.title { div class="bd-field__bullets-title" { (title) } }
                ul { @for item in items { li { (item.text) } } }
            }
        }
    }
}

fn table(config: &TableConfig) -> Html {
    let columns = config.columns.as_deref().unwrap_or_default();
    let marked = |i: usize| (config.highlight_column == Some(i as f64)).then_some("");
    html! {
        @if !columns.is_empty() {
            div class="bd-field__table" {
                table {
                    thead {
                        tr {
                            @for (i, column) in columns.iter().enumerate() {
                                th scope="col" data-align=(column.align.as_deref().unwrap_or("left"))
                                    data-highlight=[marked(i)] { (column.header) }
                            }
                        }
                    }
                    tbody {
                        @for row in config.rows.iter().flatten() {
                            tr {
                                @for (i, column) in columns.iter().enumerate() {
                                    @let cell = row.cells.as_ref().and_then(|c| c.get(i)).map_or("", String::as_str);
                                    @let check = table_check(cell).filter(|_| column.kind.as_deref() == Some("check"));
                                    td data-align=(column.align.as_deref().unwrap_or("left"))
                                        data-check=[check.map(|yes| if yes { "yes" } else { "no" })]
                                        data-highlight=[marked(i)] {
                                        @match check {
                                            Some(true) => { span aria-label="Yes" role="img" { "✓" } }
                                            Some(false) => { span aria-label="No" role="img" { "–" } }
                                            None => { (cell) }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

fn calculated(c: &Control<'_>) -> Html {
    let config = c.field.calculation.clone().unwrap_or_default();
    let display = config.display.as_ref();
    let shown = calculation::format(c.value, display);
    html! {
        @if display.and_then(|d| d.show) != Some(false) {
            output class="bd-calc" id=(c.id) aria-live="polite" aria-labelledby=[c.labelled] {
                @if !shown.is_empty() { (shown) }
                // Its function stays at BD, which works it out on submit.
                @else if config.sensitive == Some(true) { "Worked out when you submit" }
                @else { "–" }
            }
        }
    }
}

// Boxes

fn placeholder<'a>(c: &'a Control<'_>, other: &'a str) -> &'a str {
    c.field.placeholder.as_deref().unwrap_or(other)
}

fn text_box(c: &Control<'_>, kind: &str, value: &str, hint: &str) -> Html {
    let hint = Some(placeholder(c, hint)).filter(|h| !h.is_empty() && kind != "date");
    html! {
        input class="bd-input" type=(kind) id=(c.id) name=(c.name("")) value=(value) placeholder=[hint]
            autocomplete=[rules::autocomplete(c.field)] aria-describedby=[c.described] aria-invalid=[c.invalid];
    }
}

fn textarea(c: &Control<'_>) -> Html {
    let rows = c.field.textarea.as_ref().and_then(|t| t.rows);
    html! {
        textarea class="bd-textarea" id=(c.id) name=(c.name("")) placeholder=(placeholder(c, ""))
            rows=(rows.unwrap_or(4.0).clamp(1.0, 60.0) as u32)
            autocomplete=[rules::autocomplete(c.field)] aria-describedby=[c.described] aria-invalid=[c.invalid] {
            // The browser drops a first line break, so it's sent twice.
            @if c.text().starts_with('\n') { "\n" }
            (c.text())
        }
    }
}

/// A dropdown of (value, label), starting with an empty choice.
fn select(c: &Control<'_>, hint: &str, options: &[(String, String)], class: &str) -> Html {
    let value = c.text();
    html! {
        select class={ "bd-select" (class) } id=(c.id) name=(c.name("")) aria-describedby=[c.described]
            aria-invalid=[c.invalid] {
            option value="" { (placeholder(c, hint)) }
            @for (option, label) in options {
                option value=(option) selected[*option == value] { (label) }
            }
        }
    }
}

fn phone(c: &Control<'_>) -> Html {
    let config = c.field.phone.clone().unwrap_or_default();
    let hint = if config.international == Some(true) {
        "+1 (555) 000-0000"
    } else {
        "(555) 000-0000"
    };
    html! {
        div class="bd-phone" {
            @if config.show_flags == Some(true) { span class="bd-phone__flag" aria-hidden="true" { "🇺🇸" } }
            (text_box(c, "tel", &c.text(), hint))
        }
    }
}

fn number_box(c: &Control<'_>, hint: &str, least: Option<f64>, decimals: bool) -> Html {
    let (min, max) = number_limits(c.field);
    let min = min.or(least).map(js::number_string);
    html! {
        input class="bd-input" type="number" id=(c.id) name=(c.name("")) value=(c.text())
            placeholder=(placeholder(c, hint)) min=[min] max=[max.map(js::number_string)]
            step=(if decimals { "any" } else { "1" })
            inputmode=(if decimals { "decimal" } else { "numeric" })
            aria-describedby=[c.described] aria-invalid=[c.invalid];
    }
}

fn number(c: &Control<'_>) -> Html {
    let field = c.field;
    let least = (field.allow_negative == Some(false)).then_some(0.0);
    let decimals = field.allow_decimal != Some(false) && field.kind != "stepper";
    number_box(c, "", least, decimals)
}

fn currency(c: &Control<'_>) -> Html {
    let config = c.field.currency.clone().unwrap_or_default();
    let symbol = config.symbol.filter(|s| !s.is_empty());
    let least = (config.allow_negative != Some(true)).then_some(0.0);
    html! {
        div class="bd-field__currency" {
            span class="bd-field__currency-symbol" aria-hidden="true" { (symbol.as_deref().unwrap_or("$")) }
            (number_box(c, "0.00", least, config.allow_decimal != Some(false)))
        }
    }
}

fn slider(c: &Control<'_>) -> Html {
    let config = c.field.slider.clone().unwrap_or_default();
    let (least, most) = (config.min.unwrap_or(0.0), config.max.unwrap_or(100.0));
    let now = c.value.and_then(Json::as_num).unwrap_or(least);
    let shown = |n: f64| match config.unit.as_deref() {
        Some("currency") => format!("${}", js::number_string(n)),
        Some("percent") => format!("{}%", js::number_string(n)),
        _ => js::number_string(n),
    };
    html! {
        div class="bd-slider-wrap" {
            div class="bd-slider__scale" {
                span { (shown(least)) }
                output class="bd-slider__value" for=(c.id) { (shown(now)) }
                span { (shown(most)) }
            }
            input class="bd-slider" type="range" id=(c.id) name=(c.name("")) min=(js::number_string(least))
                max=(js::number_string(most)) step=(js::number_string(config.step.unwrap_or(1.0)))
                value=(js::number_string(now)) aria-describedby=[c.described] aria-invalid=[c.invalid];
        }
    }
}

fn measurement(c: &Control<'_>) -> Html {
    let config = c.field.unit.clone().unwrap_or_default();
    let Some(category) = units::category_or_length(config.category.as_deref()) else {
        return Html::default();
    };
    let every = || category.units.iter().map(|(unit, _)| (*unit).to_owned());
    let options = config.units.filter(|u| !u.is_empty());
    let options = options.unwrap_or_else(|| every().collect());
    let unit = Some(c.part("unit"))
        .filter(|u| !u.is_empty())
        .or(config.default_unit)
        .or_else(|| options.first().cloned())
        .unwrap_or_else(|| category.base_unit.to_owned());
    let amount = c.value.and_then(|v| v.get("value")?.as_num());
    let decimals = config.allow_decimal != Some(false);
    let hint = units::format(amount, &unit, category);
    html! {
        div class="bd-measurement" {
            input class="bd-input" type="number" step=(if decimals { "any" } else { "1" }) id=(c.id)
                name=(c.name("value")) value=(c.part("value")) placeholder=(placeholder(c, "0"))
                aria-describedby=[c.described] aria-invalid=[c.invalid];
            @if config.mode.as_deref() == Some("fixed") || options.len() <= 1 {
                input type="hidden" name=(c.name("unit")) value=(unit);
                span class="bd-measurement__unit" { (unit) }
            } @else {
                select class="bd-select" name=(c.name("unit")) aria-label="Unit" {
                    @for option in &options { option value=(option) selected[*option == unit] { (option) } }
                }
            }
            @if !hint.is_empty() && hint != format!("{} {unit}", c.part("value")) {
                span class="bd-field__measurement-hint" { "≈ " (hint) }
            }
        }
    }
}

// Choices

fn choices(c: &Control<'_>, many: bool) -> Html {
    let kind = if many { "checkbox" } else { "radio" };
    let picked = c.picked();
    html! {
        div class={ "bd-" (kind) "-group" } role=(if many { "group" } else { "radiogroup" }) id=(c.id)
            aria-labelledby=[c.labelled] aria-describedby=[c.described] {
            @for (i, option) in c.field.options.iter().flatten().enumerate() {
                label class={ "bd-" (kind) "-option" } for={ (c.id) "-" (i) } {
                    input class={ "bd-" (kind) } type=(kind) id={ (c.id) "-" (i) } name=(c.name(""))
                        value=(option) checked[picked.contains(option)];
                    span { (option) }
                }
            }
        }
    }
}

fn boolean(c: &Control<'_>) -> Html {
    let field = c.field;
    let label = Some(field.label.as_str()).filter(|l| !l.is_empty());
    let label = field.placeholder.as_deref().or(label).unwrap_or("Yes");
    html! {
        label class="bd-boolean" for=(c.id) {
            input type="hidden" name=(c.name("")) value="false";
            input class="bd-switch" type="checkbox" id=(c.id) name=(c.name("")) value="true"
                checked[c.value == Some(&Json::Bool(true))] aria-describedby=[c.described] aria-invalid=[c.invalid];
            span class="bd-boolean__label" {
                (label)
                @if field.required || field.must_be_true {
                    span class="bd-field__required" aria-hidden="true" { " *" }
                }
            }
        }
    }
}

/// A row of radio buttons drawn as something else: a star, a face, a color.
fn radios(c: &Control<'_>, class: &str, items: Html) -> Html {
    html! {
        div class=(class) role="radiogroup" id=(c.id) aria-labelledby=[c.labelled]
            aria-describedby=[c.described] { (items) }
    }
}

/// Its input, out of sight but still reached by the keyboard. The id is its
/// own: the morph swap leaves the focused box's value alone, so a box reused
/// for another choice would post the old one.
fn hidden_box(c: &Control<'_>, part: &str, many: bool, value: &str, on: bool) -> Html {
    html! {
        input class="bd-visually-hidden" id=(plain(&format!("{}-{part}-{value}", c.id))) type=(if many { "checkbox" } else { "radio" }) name=(c.name(part))
            value=(value) checked[on];
    }
}

fn stars(c: &Control<'_>) -> Html {
    let most = c.field.max_stars().clamp(1.0, 20.0) as u32;
    let now = c.value.and_then(Json::as_num).unwrap_or(0.0) as u32;
    let items = html! {
        @for star in 1..=most {
            label class={ "bd-star" @if star <= now { " bd-star--filled" } } {
                (hidden_box(c, "", false, &star.to_string(), star == now))
                span aria-hidden="true" { "★" }
                span class="bd-visually-hidden" { (star) @if star == 1 { " star" } @else { " stars" } }
            }
        }
    };
    radios(c, "bd-stars", items)
}

fn happiness(c: &Control<'_>) -> Html {
    let faces = [
        ("😞", "Very unhappy"),
        ("😕", "Unhappy"),
        ("😐", "Neutral"),
        ("🙂", "Happy"),
        ("😄", "Very happy"),
    ];
    let now = c.value.and_then(Json::as_num);
    let items = html! {
        @for (i, (face, label)) in faces.iter().enumerate() {
            @let on = now == Some(i as f64);
            label class={ "bd-happiness__face" @if on { " bd-happiness__face--active" } } title=(label) {
                (hidden_box(c, "", false, &i.to_string(), on))
                span aria-hidden="true" { (face) }
                span class="bd-visually-hidden" { (label) }
            }
        }
    };
    radios(c, "bd-happiness", items)
}

fn colors(c: &Control<'_>) -> Html {
    let now = c.text();
    // Only a hex color goes in the style: anything else could add to it.
    let is_hex = |v: &str| {
        let digits = v.strip_prefix('#').unwrap_or_default();
        matches!(digits.len(), 3 | 4 | 6 | 8) && digits.chars().all(|c| c.is_ascii_hexdigit())
    };
    let items = html! {
        @for color in c.field.options.iter().flatten() {
            label class={ "bd-color" @if *color == now { " bd-color--selected" } } title=(color)
                style=[is_hex(color).then(|| format!("background-color:{color}"))] {
                (hidden_box(c, "", false, color, *color == now))
                span class="bd-visually-hidden" { (color) }
            }
        }
    };
    radios(c, "bd-colors", items)
}

fn cards(c: &Control<'_>) -> Html {
    let many = c.field.cards_multi();
    let picked = c.picked();
    html! {
        div class="bd-cards" role=(if many { "group" } else { "radiogroup" }) id=(c.id)
            aria-labelledby=[c.labelled] aria-describedby=[c.described] {
            @for (i, option) in c.field.card_options().iter().enumerate() {
                @let on = picked.contains(&option.label);
                label class={ "bd-card-choice" @if on { " bd-card-choice--on" } } for={ (c.id) "-" (i) } {
                    input class="bd-card-choice__input" type=(if many { "checkbox" } else { "radio" })
                        id={ (c.id) "-" (i) } name=(c.name("")) value=(option.label) checked[on];
                    @if let Some(image) = option.image_url.as_deref().filter(|i| !i.is_empty()) {
                        img class="bd-card-choice__image" src=(image) alt="";
                    }
                    span class="bd-card-choice__label" { (option.label) }
                    @if let Some(about) = &option.description {
                        span class="bd-card-choice__description" { (about) }
                    }
                    @if let Some(price) = &option.price { span class="bd-card-choice__price" { (price) } }
                }
            }
        }
    }
}

fn services(c: &Control<'_>) -> Html {
    let many = c.field.service.as_ref().and_then(|s| s.multi) != Some(false);
    let kind = if many { "checkbox" } else { "radio" };
    let picked = c.picked();
    html! {
        div class={ "bd-" (kind) "-group" } role=(if many { "group" } else { "radiogroup" }) id=(c.id)
            aria-labelledby=[c.labelled] aria-describedby=[c.described] {
            @for (i, service) in c.field.service_options().iter().enumerate() {
                label class={ "bd-" (kind) "-option" } for={ (c.id) "-" (i) } {
                    input class={ "bd-" (kind) } type=(kind) id={ (c.id) "-" (i) } name=(c.name(""))
                        value=(service.id) checked[picked.contains(&service.id)];
                    span {
                        (service.title)
                        @if let Some(hours) = service.estimated_hours.filter(|h| *h > 0.0) {
                            " " small class="bd-field__service-time" {
                                (js::number_string(hours)) @if hours == 1.0 { " hour" } @else { " hours" }
                            }
                        }
                    }
                }
            }
        }
    }
}

/// Records from the org's own data: a dropdown, or a list of boxes when there
/// are many, several may be picked, or they have pictures.
fn records(c: &Control<'_>) -> Html {
    let records = match c.view.form.offers.records.get(&c.field.id) {
        Some(Some(records)) if !records.is_empty() => records,
        found => {
            let empty = matches!(found, Some(Some(_)));
            return html! {
                div class="bd-field__collection" data-status=(if empty { "empty" } else { "error" }) {
                    p class="bd-field__collection-status" role=(if empty { "status" } else { "alert" }) {
                        @if empty { "Nothing to choose from yet." } @else { "Couldn't load the options." }
                    }
                }
            };
        }
    };
    let many = c.field.records_multi();
    let image = |image: &Option<String>| image.clone().filter(|i| !i.trim().is_empty());
    let pictures = records.iter().any(|r| image(&r.image).is_some());
    let long = c.field.display.as_deref() == Some("combobox") || records.len() > 10;
    if !many && !long && !pictures {
        let options = records.iter().map(|r| (r.value.clone(), r.label.clone()));
        let options: Vec<_> = options.collect();
        return html! {
            div class="bd-field__collection" data-status="ready" {
                (select(c, "Choose…", &options, " bd-field__collection-select"))
            }
        };
    }
    let picked = c.picked();
    html! {
        div class="bd-field__collection" data-status="ready" {
            div class="bd-field__collection-options" role=(if many { "group" } else { "radiogroup" }) id=(c.id)
                aria-labelledby=[c.labelled] aria-describedby=[c.described] {
                @for (i, record) in records.iter().enumerate() {
                    @let on = picked.contains(&record.value);
                    label class="bd-field__collection-option" data-selected=[on.then_some("true")]
                        for={ (c.id) "-" (i) } {
                        input type=(if many { "checkbox" } else { "radio" }) id={ (c.id) "-" (i) }
                            name=(c.name("")) value=(record.value) checked[on];
                        @if let Some(src) = image(&record.image) {
                            img class="bd-field__collection-image" src=(src) alt="" loading="lazy";
                        }
                        span class="bd-field__collection-label" { (record.label) }
                    }
                }
            }
        }
    }
}

/// An icon by name: the author's picks, or a search of every icon.
fn icons(c: &Control<'_>) -> Html {
    let base = c.view.icons;
    let now = c.text();
    let chosen = c.field.icon.as_ref().and_then(|i| i.allowed_icons.as_ref());
    let chosen = chosen.filter(|i| !i.is_empty());
    let search = c.view.searches.get(c.key).map_or("", String::as_str);
    let wanted = search.to_lowercase();
    let offered = chosen.unwrap_or(&c.view.form.offers.icons);
    let mut shown: Vec<_> = offered
        .iter()
        .filter(|name| name.contains(&wanted))
        .take(120)
        .collect();
    // The chosen one stays in the page, or the next post would lose it.
    if !now.is_empty() && !shown.contains(&&now) {
        shown.insert(0, &now);
    }
    html! {
        div class="bd-iconselect" role="group" aria-labelledby=[c.labelled] {
            @if chosen.is_none() {
                input class="bd-input bd-iconselect__search" type="search" name=(c.name("search")) value=(search)
                    placeholder=(placeholder(c, "Search icons…")) aria-label="Search icons";
            }
            @if shown.is_empty() { p class="bd-field__help" { "No icons found." } }
            div class="bd-iconselect__grid" role="radiogroup" id=(c.id) aria-describedby=[c.described] {
                @for name in shown {
                    label class={ "bd-iconselect__item" @if *name == now { " is-selected" } } title=(name) {
                        (hidden_box(c, "", false, name, *name == now))
                        (icon(base, name, 20))
                        span class="bd-visually-hidden" { (name.replace('-', " ")) }
                    }
                }
            }
        }
    }
}

// Dates and times

fn pair(c: &Control<'_>, kind: &str, parts: [(&str, &str); 2]) -> Html {
    html! {
        div class="bd-grid bd-grid--2" role="group" id=(c.id) aria-labelledby=[c.labelled]
            aria-describedby=[c.described] {
            @for (part, label) in parts {
                label class="bd-grid__cell" {
                    span class="bd-grid__label" { (label) }
                    input class="bd-input" type=(if part == "date" { "date" } else { kind })
                        id={ (c.id) "-" (part) } name=(c.name(part)) value=(c.part(part))
                        aria-invalid=[c.invalid];
                }
            }
        }
    }
}

fn time(c: &Control<'_>) -> Html {
    match c.field.time_mode() {
        "time_block" => pair(c, "time", [("start", "Start"), ("end", "End")]),
        "appointment" => pair(c, "time", [("date", "Date"), ("time", "Time")]),
        _ => {
            let config = c.field.time.clone().unwrap_or_default();
            let every = config.step_minutes.unwrap_or(30.0).clamp(1.0, 720.0) as usize;
            let whole_day = config.format.as_deref() == Some("24h");
            let options: Vec<_> = (0..24 * 60)
                .step_by(every)
                .map(|minutes| {
                    let (hour, minute) = (minutes / 60, minutes % 60);
                    let value = format!("{hour:02}:{minute:02}");
                    let label = if whole_day {
                        value.clone()
                    } else {
                        let half = if hour < 12 { "AM" } else { "PM" };
                        format!("{}:{minute:02} {half}", (hour + 11) % 12 + 1)
                    };
                    (value, label)
                })
                .collect();
            select(c, "Select time", &options, "")
        }
    }
}

const MONTHS: [&str; 12] = [
    "January",
    "February",
    "March",
    "April",
    "May",
    "June",
    "July",
    "August",
    "September",
    "October",
    "November",
    "December",
];

fn month_year(c: &Control<'_>) -> Html {
    let config = c.field.month_year.clone().unwrap_or_default();
    let (now, _, _) = dates::utc_parts(dates::now_ms());
    let year = |set: Option<f64>, other: i64| set.map_or(other, |y| y.clamp(1.0, 9999.0) as i64);
    let first = year(config.min_year, now - 100);
    // A slip in the setting shouldn't list ten thousand years.
    let last = year(config.max_year, now + 10).clamp(first, first + 400);
    let value = c.text();
    let (chosen_year, chosen_month) = value.split_once('-').unwrap_or_default();
    html! {
        div class="bd-grid bd-grid--2" role="group" id=(c.id) aria-labelledby=[c.labelled]
            aria-describedby=[c.described] {
            select class="bd-select" name=(c.name("month")) aria-label="Month" aria-invalid=[c.invalid] {
                option value="" { "Month" }
                @for (i, month) in MONTHS.iter().enumerate() {
                    @let value = format!("{:02}", i + 1);
                    option value=(value) selected[value == chosen_month] { (month) }
                }
            }
            select class="bd-select" name=(c.name("year")) aria-label="Year" aria-invalid=[c.invalid] {
                option value="" { "Year" }
                @for year in (first..=last).rev() {
                    @let value = format!("{year:04}");
                    option value=(value) selected[value == chosen_year] { (year) }
                }
            }
        }
    }
}

/// When they're free: days, times, "as soon as possible" and a note.
fn availability(c: &Control<'_>) -> Html {
    let config = c.field.schedule.clone().unwrap_or_default();
    let own = |list: Option<Vec<String>>, other: &[&str]| {
        list.filter(|l| !l.is_empty())
            .unwrap_or_else(|| other.iter().map(|v| (*v).to_owned()).collect())
    };
    let days = own(
        config.days,
        &["mon", "tue", "wed", "thu", "fri", "sat", "sun"],
    );
    let windows: &[&str] = if config.granular_times == Some(true) {
        &[
            "morning_8_10",
            "morning_10_12",
            "afternoon_12_2",
            "afternoon_2_4",
            "evening_4_6",
            "evening_6_8",
        ]
    } else {
        &["morning", "afternoon", "evening"]
    };
    let chips = |part: &str, title: &str, options: Vec<String>| {
        let picked = c.value.and_then(|v| v.get(part)).map(Json::strings);
        let picked = picked.unwrap_or_default();
        html! {
            div class="bd-field__schedule-group" role="group" aria-label=(title) {
                span class="bd-field__schedule-label" { (title) }
                div class="bd-field__schedule-chips" {
                    @for option in &options {
                        @let on = picked.contains(option);
                        label class={ "bd-field__chip" @if on { " bd-field__chip--on" } } {
                            (hidden_box(c, part, true, option, on))
                            (window_name(option))
                        }
                    }
                }
            }
        }
    };
    html! {
        div class="bd-field__schedule" role="group" id=(c.id) aria-labelledby=[c.labelled]
            aria-describedby=[c.described] {
            @if config.allow_asap != Some(false) {
                label class="bd-field__schedule-asap" {
                    input type="checkbox" name=(c.name("asap")) value="true"
                        checked[c.value.and_then(|v| v.get("asap")) == Some(&Json::Bool(true))];
                    " As soon as possible"
                }
            }
            (chips("days", "Preferred days", days))
            (chips("times", "Preferred times", own(config.time_windows, windows)))
            @if config.allow_notes != Some(false) {
                textarea class="bd-input bd-field__schedule-notes" name=(c.name("notes"))
                    placeholder="Anything we should know about timing?" aria-label="Notes about timing" {
                    (c.part("notes"))
                }
            }
        }
    }
}

fn window_name(key: &str) -> &str {
    match key {
        "mon" => "Mon",
        "tue" => "Tue",
        "wed" => "Wed",
        "thu" => "Thu",
        "fri" => "Fri",
        "sat" => "Sat",
        "sun" => "Sun",
        "morning" => "Morning",
        "afternoon" => "Afternoon",
        "evening" => "Evening",
        "morning_8_10" => "8–10 AM",
        "morning_10_12" => "10 AM–12 PM",
        "afternoon_12_2" => "12–2 PM",
        "afternoon_2_4" => "2–4 PM",
        "evening_4_6" => "4–6 PM",
        "evening_6_8" => "6–8 PM",
        other => other,
    }
}

/// An open time to book. `<bd-local-time>` (`Public/shop/form-elements.js`)
/// shows it in the visitor's own time zone, which this server can't know.
fn slots(c: &Control<'_>) -> Html {
    let hint = |text: &str| html! { p class="bd-field__schedule-hint" { (text) } };
    let times = match c.view.form.offers.slots.get(&c.field.id) {
        Some(Some(times)) if !times.is_empty() => times,
        Some(Some(_)) => return hint("No open times in the next few weeks."),
        _ => return hint("Couldn't load times right now."),
    };
    let now = c.part("slotStartAt");
    html! {
        div class="bd-field__schedule-auto" role="radiogroup" id=(c.id) aria-labelledby=[c.labelled]
            aria-describedby=[c.described] {
            div class="bd-field__schedule-times" {
                @for start in times {
                    @let on = *start == now;
                    label class="bd-field__schedule-slot" data-selected=[on.then_some("true")] {
                        (hidden_box(c, "", false, start, on))
                        bd-local-time data-at=(start) { (utc_time(start)) }
                    }
                }
            }
        }
    }
}

fn utc_time(start: &str) -> String {
    let Some(at) = dates::parse(start) else {
        return start.to_owned();
    };
    let iso = dates::iso(at);
    let time = iso.get(11..16).unwrap_or_default();
    format!("{} {time} UTC", dates::short(Some(start)))
}

// Several boxes

fn sub_box(c: &Control<'_>, class: &str, part: (&str, &str, &str), hint: &str, full: bool) -> Html {
    let (part, label, token) = part;
    html! {
        label class={ "bd-" (class) "__field" @if full { " bd-" (class) "__field--full" } } {
            span class={ "bd-" (class) "__label" } { (label) }
            input class="bd-input" id={ (c.id) "-" (part) } name=(c.name(part)) value=(c.part(part))
                placeholder=[Some(hint).filter(|h| !h.is_empty())]
                autocomplete=[Some(token).filter(|t| !t.is_empty())]
                aria-describedby=[c.described] aria-invalid=[c.invalid];
        }
    }
}

fn person_name(c: &Control<'_>) -> Html {
    let config = c.field.name.clone().unwrap_or_default();
    let on = |flag: Option<bool>| flag == Some(true);
    let (middle, suffix) = (on(config.middle), on(config.suffix));
    let part = |part, hint, full| sub_box(c, "name", part, hint, full);
    html! {
        div class="bd-name" role="group" id=(c.id) aria-labelledby=[c.labelled] {
            @if on(config.prefix) { (part(("prefix", "Title", "honorific-prefix"), "Dr.", true)) }
            (part(("first", "First name", "given-name"), "Jane", false))
            @if middle { (part(("middle", "Middle name", "additional-name"), "Quinn", false)) }
            (part(("last", "Last name", "family-name"), "Doe", middle && !suffix))
            @if suffix { (part(("suffix", "Suffix", "honorific-suffix"), "Jr.", !middle)) }
            @if on(config.nicknames) {
                (part(("nicknames", "Nicknames", ""), "Johnny, JM (separate with commas)", true))
            }
        }
    }
}

fn address(c: &Control<'_>) -> Html {
    let part = |part, full| sub_box(c, "address", part, "", full);
    html! {
        div class="bd-address" role="group" id=(c.id) aria-labelledby=[c.labelled] {
            (part(("line1", "Address line 1", "address-line1"), true))
            (part(("line2", "Address line 2", "address-line2"), true))
            (part(("city", "City", "address-level2"), false))
            (part(("state", "State", "address-level1"), false))
            (part(("zip", "ZIP", "postal-code"), true))
        }
    }
}

// Files

fn is_waiting(file: &Json) -> bool {
    file.get("pending") == Some(&Json::Bool(true))
}

/// What the next post sends back: stored files as they are, held ones by
/// their token.
fn kept(c: &Control<'_>, files: &[Json]) -> Html {
    let files = Json::Arr(files.to_vec()).to_value().to_string();
    html! { input type="hidden" name=(c.name("kept")) value=(files); }
}

fn file_item(c: &Control<'_>, index: usize, file: &Json) -> Html {
    let name = file.get("name").and_then(Json::as_str).unwrap_or("file");
    let bytes = file.get("size").and_then(Json::as_num).unwrap_or(0.0);
    let kb = (bytes / 1024.0).round().max(1.0);
    html! {
        li class="bd-file__item" {
            span class="bd-file__name" { (name) }
            span class="bd-file__size" {
                (js::number_string(kb)) " KB" @if is_waiting(file) { " · sends with the form" }
            }
            button class="bd-file__remove" type="submit" name="_action"
                value={ "remove-file:" (c.key) ":" (index) } aria-label={ "Remove " (name) } { "✕" }
        }
    }
}

fn picker(c: &Control<'_>, label: &str, allowed: &[String], many: bool) -> Html {
    // A new id on every render: once posted a file is held here, and the morph
    // swap would keep it in the old picker and send it again.
    let id = format!("{}-{}", c.id, random_hex(4));
    let labelled = c.labelled.map(|label| format!("{label} {id}-text"));
    html! {
        label class="bd-file__trigger" for=(id) {
            span id={ (id) "-text" } { (label) }
            input class="bd-file__input" type="file" id=(id) name=(c.name("add")) multiple[many]
                accept=[(!allowed.is_empty()).then(|| allowed.join(","))] aria-labelledby=[labelled]
                aria-describedby=[c.described] aria-invalid=[c.invalid];
        }
    }
}

fn files(c: &Control<'_>) -> Html {
    let files = c.value.and_then(Json::as_arr).unwrap_or_default();
    let most = c.field.max_files();
    let left = most.saturating_sub(files.len());
    let config = c.field.file.clone().unwrap_or_default();
    let allowed = config.allowed_types.unwrap_or_default();
    let mut label = if files.is_empty() {
        "Choose a file".to_owned()
    } else {
        "Add another".to_owned()
    };
    if most > 1 {
        label.push_str(&format!(" (up to {left} more)"));
    }
    html! {
        div class="bd-file" role="group" id=(c.id) aria-labelledby=[c.labelled] {
            (kept(c, files))
            @if left > 0 {
                (picker(c, &label, &allowed, left > 1))
            } @else {
                p class="bd-field__help" { "That's the most files this takes (" (most) ")." }
            }
            @if !files.is_empty() {
                ul class="bd-file__list" { @for (i, file) in files.iter().enumerate() { (file_item(c, i, file)) } }
            }
        }
    }
}

/// One picture: picked here, or by its address.
fn image_input(c: &Control<'_>) -> Html {
    let config = c.field.image_input.clone().unwrap_or_default();
    let sources = config.sources.as_deref().unwrap_or("both");
    let allowed = config
        .allowed_types
        .unwrap_or_else(|| vec!["image/*".to_owned()]);
    let waiting = c.value.filter(|v| is_waiting(v));
    let url = c.text();
    let preview = config.show_preview != Some(false)
        && ["https://", "http://"].iter().any(|s| url.starts_with(s));
    html! {
        div class="bd-imageinput" role="group" id=(c.id) aria-labelledby=[c.labelled] {
            @if let Some(file) = waiting {
                (kept(c, std::slice::from_ref(file)))
                ul class="bd-file__list" { (file_item(c, 0, file)) }
            } @else {
                @if sources != "url" { (picker(c, "Choose a picture", &allowed, false)) }
                @if sources != "upload" || !url.is_empty() {
                    input class="bd-input bd-imageinput__url" type="url" name=(c.name("")) value=(url)
                        placeholder=(placeholder(c, "https://example.com/image.png")) aria-label="Picture address"
                        aria-describedby=[c.described] aria-invalid=[c.invalid];
                }
                @if preview { img class="bd-imageinput__preview" src=(url) alt="" referrerpolicy="no-referrer"; }
            }
        }
    }
}

/// A card needs Stripe's own fields in the page. This shows what the form
/// asks for, as the SDK's `<BdForm>` does; README says how to add them.
fn card(field: &Field) -> Html {
    let config = field.payment.clone().unwrap_or_default();
    let amount = config.amount_cents.filter(|a| *a > 0.0).map(|cents| {
        let currency = config.currency.as_deref().unwrap_or("usd").to_uppercase();
        format!(" · {} {currency}", js::to_fixed(cents / 100.0, 2))
    });
    html! {
        div class="bd-field__card" {
            div class="bd-field__card-row" {
                span class="bd-field__card-brand" { "CARD" }
                span class="bd-field__card-mode" {
                    @if config.mode.as_deref() == Some("deposit") {
                        "Deposit" (amount.unwrap_or_default())
                    } @else {
                        "Card on file"
                    }
                }
            }
            @if let Some(about) = &config.description { p class="bd-field__card-desc" { (about) } }
            p class="bd-field__card-note" { "Card entry isn't set up on this site yet." }
        }
    }
}
