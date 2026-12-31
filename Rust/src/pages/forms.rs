//! `/forms/<slug>`: any form from the dashboard. The GET draws it; the POST is
//! each change and each button.
//!
//! Each request runs the engine in `crate::forms` over what the browser
//! posted, and draws the result. With htmx only the form is swapped, so
//! conditional fields appear, totals update and a fixed box clears as you go.
//! Without JavaScript every button is a plain form post.
//!
//! Every step is in the page (the others hidden), so the values travel with
//! each post and nothing is kept here, except a picked file: it waits in
//! memory until Submit, so an abandoned form leaves no file at BD.
//!
//! Every field posts as `f.<key>`: its id, or `<repeater>.<row>.<id>` in a
//! repeater. A field with parts adds one (`f.<key>.first`). `f.<key>.~` says
//! the field was on the page, so "nothing ticked" isn't "not there".
//!
//! A form in a blog post is drawn here too (`in_post`), and posts to the same
//! place. `_source` travels with it, so the submission says which post it
//! came from.

use std::collections::{BTreeMap, HashMap};
use std::sync::{Arc, LazyLock, Mutex};
use std::time::{Duration, Instant};

use axum::extract::{Path, Request, State};
use axum::http::{HeaderValue, StatusCode};
use axum::response::{IntoResponse, Response};
use maud::{Html, html};
use serde_json::{Value, json};

use super::posted::Posted;
use crate::app::{App, Site};
use crate::bd::cache::BdCache;
use crate::bd::client::{BdError, esc};
use crate::forms::controller::{Form, Offers, PickedFile, in_order, root};
use crate::forms::js::{self, Json, Object};
use crate::forms::schema::{Field, FormSchema, is_layout_only};
use crate::forms::units;
use crate::util::{clip, lock, random_hex};
use crate::views::form as view;
use crate::views::layout::Page;
use crate::web::{Visit, no_store};

/// The bundled sample: `/forms/demo`, and the home page until BD is connected.
const SAMPLE: &str = "demo";
const SAMPLE_JSON: &str = include_str!("../../Resources/Forms/demo-form.json");
const SAMPLE_TEXT: &str = "A sample form bundled with the starter, checked here and never sent. Set BD_CONTACT_FORM and your BD keys to show one of your own.";

static SAMPLE_FORM: LazyLock<Option<Arc<FormSchema>>> = LazyLock::new(|| {
    let value: Value = serde_json::from_str(SAMPLE_JSON).ok()?;
    let mut form = FormSchema::from_value(&value)?;
    form.slug = SAMPLE.to_owned();
    form.description = Some(SAMPLE_TEXT.to_owned());
    Some(Arc::new(form))
});

/// Forms and what they offer, kept for a minute, and the picked files.
pub struct FormStore {
    cache: BdCache,
    held: Held,
}

impl Default for FormStore {
    fn default() -> Self {
        FormStore {
            cache: BdCache::new(Duration::from_secs(60)),
            held: Held::default(),
        }
    }
}

const MAX_HELD_FILES: usize = 200;
const MAX_HELD_BYTES: usize = 256 * 1024 * 1024;
const HELD_FOR: Duration = Duration::from_secs(60 * 60);

/// Picked files by an unguessable token, waiting for Submit.
#[derive(Default)]
struct Held(Mutex<HashMap<String, (Instant, Arc<PickedFile>)>>);

impl Held {
    fn keep(&self, file: PickedFile) -> (String, Arc<PickedFile>) {
        let mut held = lock(&self.0);
        held.retain(|_, (at, _)| at.elapsed() < HELD_FOR);
        loop {
            let bytes: usize = held.values().map(|(_, f)| f.data.len()).sum();
            if held.len() < MAX_HELD_FILES && bytes + file.data.len() <= MAX_HELD_BYTES {
                break;
            }
            let oldest = held.iter().min_by_key(|(_, (at, _))| *at);
            let Some(oldest) = oldest.map(|(token, _)| token.clone()) else {
                break;
            };
            held.remove(&oldest);
        }
        let (token, file) = (random_hex(16), Arc::new(file));
        held.insert(token.clone(), (Instant::now(), file.clone()));
        (token, file)
    }

    fn find(&self, token: &str) -> Option<Arc<PickedFile>> {
        let held = lock(&self.0);
        let (at, file) = held.get(token)?;
        (at.elapsed() < HELD_FOR).then(|| file.clone())
    }

    fn drop(&self, token: &str) {
        lock(&self.0).remove(token);
    }
}

// Routes

pub async fn page(State(app): State<App>, Path(slug): Path<String>) -> Response {
    let drawn = run(&app, &slug, None, "").await;
    whole_page(&app, &drawn)
}

pub async fn post(State(app): State<App>, Path(slug): Path<String>, request: Request) -> Response {
    let visit = Visit::new(request.method(), request.uri(), request.headers());
    let Some(posted) = Posted::read(request).await else {
        return too_large(&app, &visit, &slug);
    };
    let drawn = run(&app, &slug, Some(&posted), "").await;
    if visit.htmx() {
        return no_store(drawn.form.into_response());
    }
    whole_page(&app, &drawn)
}

/// The home page's form: `BD_CONTACT_FORM`, or the sample until BD is
/// connected.
pub async fn contact_form(app: &Site) -> Html {
    let chosen = app.config.contact_form.as_deref();
    let slug = match app.bd {
        Some(_) => chosen.unwrap_or("general-inquiry"),
        None => SAMPLE,
    };
    run(app, slug, None, "").await.form
}

/// A form in a blog post, drawn where its author put it. What's sent says it
/// came from that post: `blog:<post slug>`. Nothing when BD says the form is
/// off or gone, so the post reads on without it.
pub async fn in_post(app: &Site, slug: &str, post: &str) -> Option<Html> {
    let drawn = run(app, slug, None, &format!("blog:{post}")).await;
    (!drawn.missing).then_some(drawn.form)
}

struct Drawn {
    form: Html,
    missing: bool,
}

fn whole_page(app: &Site, drawn: &Drawn) -> Response {
    let content = html! { div class="form-page" { (drawn.form) } };
    let status = if drawn.missing {
        StatusCode::NOT_FOUND
    } else {
        StatusCode::OK
    };
    let page = Page::new("Form").script(Some("/shop/form-elements.js"));
    no_store((status, page.show(app, content)).into_response())
}

/// Over the size limit. What was typed stays on the page: with htmx only this
/// line is added above it.
fn too_large(app: &Site, visit: &Visit, slug: &str) -> Response {
    let notice = view::notice("That's too large to send. Try a smaller file.");
    if !visit.htmx() {
        let page = Page::new("Form").show(app, notice);
        return (StatusCode::PAYLOAD_TOO_LARGE, page).into_response();
    }
    let mut response = no_store(notice.into_response());
    let target = format!("#{} .bd-form__live", view::form_id(slug));
    let headers = response.headers_mut();
    headers.insert("hx-reswap", HeaderValue::from_static("afterbegin"));
    if let Ok(target) = HeaderValue::from_str(&target) {
        headers.insert("hx-retarget", target);
    }
    response
}

// What a post asks for

#[derive(Clone, Debug, Default, PartialEq)]
enum Action {
    /// A changed field: draw it again.
    #[default]
    Refresh,
    /// Enter in a box: Next, or Submit on the last step.
    Default,
    Next,
    Back,
    Submit,
    Step(usize),
    AddRow(String),
    RemoveRow(String, usize),
    RemoveFile(String, usize),
}

impl Action {
    fn read(text: &str) -> Self {
        // `remove-row:<key>:<index>`. A key may hold a colon itself.
        let place = |rest: &str| {
            let (key, index) = rest.rsplit_once(':')?;
            Some((key.to_owned(), index.parse().ok()?))
        };
        let (word, rest) = text.split_once(':').unwrap_or((text, ""));
        match word {
            "default" => Some(Action::Default),
            "next" => Some(Action::Next),
            "back" => Some(Action::Back),
            "submit" => Some(Action::Submit),
            "step" => rest.parse().ok().map(Action::Step),
            "add-row" => Some(Action::AddRow(rest.to_owned())),
            "remove-row" => place(rest).map(|(key, i)| Action::RemoveRow(key, i)),
            "remove-file" => place(rest).map(|(key, i)| Action::RemoveFile(key, i)),
            _ => None,
        }
        .unwrap_or_default()
    }
}

// Running the form

async fn schema(app: &Site, slug: &str) -> Result<Arc<FormSchema>, BdError> {
    if slug == SAMPLE {
        return SAMPLE_FORM.clone().ok_or(BdError::NotConfigured);
    }
    let load = async { Ok(Arc::new(app.bd()?.form(slug).await?)) };
    let key = format!("form:{slug}");
    app.forms.cache.try_fetch(&key, &[], load).await
}

/// The records, times and icons this form's fields offer.
async fn offers(app: &Site, slug: &str, schema: &FormSchema) -> Offers {
    let mut offers = Offers::default();
    let Some(bd) = app.bd.as_ref().filter(|_| slug != SAMPLE) else {
        return offers;
    };
    let cache = &app.forms.cache;
    for field in in_order(&schema.fields) {
        let id = &field.id;
        if field.kind == "collection_select" {
            let key = format!("records:{slug}:{id}");
            let load = async { bd.form_options(slug, id).await.map(Some) };
            let found = cache.fetch(&key, &[], None, load).await;
            offers.records.insert(id.clone(), found);
        } else if field.books_a_slot() {
            let key = format!("slots:{slug}:{id}");
            let load = async { bd.form_slots(slug, id).await.map(Some) };
            let found = cache.fetch(&key, &[], None, load).await;
            offers.slots.insert(id.clone(), found);
        } else if field.kind == "icon_select" && offers.icons.is_empty() {
            let load = async { bd.icon_names().await };
            offers.icons = cache.fetch("icons", &[], Vec::new(), load).await;
        }
    }
    offers
}

/// What a submission says it came from, when nothing else is said.
const SOURCE: &str = "rust-starter";

/// The form as it first appears, or with a post put in, done what it asked.
/// `source` is where it's drawn, for what it sends: a post's says it again.
async fn run(app: &Site, slug: &str, posted: Option<&Posted>, source: &str) -> Drawn {
    let schema = match schema(app, slug).await {
        Ok(schema) => schema,
        Err(error) => {
            let missing = error.status() == Some(404);
            if !missing && error != BdError::NotConfigured {
                eprintln!("form {slug}: {error}");
            }
            let text = match error {
                BdError::NotConfigured => "This site isn't connected to BD yet.",
                _ if missing => "This form doesn't exist or isn't open.",
                _ => "We couldn't load this form. Please try again in a minute.",
            };
            return Drawn {
                form: view::failed(text),
                missing,
            };
        }
    };
    let offers = offers(app, slug, &schema).await;
    let mut form = Form::new(schema, offers);
    let mut notices = Vec::new();
    let mut searches = HashMap::new();
    let mut label = String::new();
    let mut source = clip(source, 200);
    let mut sent = false;
    if let Some(posted) = posted {
        let from = posted.text("_source");
        if !from.is_empty() {
            source = clip(from, 200);
        }
        let mut reading = Reading {
            posted,
            action: Action::read(posted.text("_action")),
            held: &app.forms.held,
            notices: Vec::new(),
            errors: BTreeMap::new(),
            searches: HashMap::new(),
        };
        let values = reading.values(&form.schema.fields, "", "");
        form.fill(values);
        form.go_to(posted.text("_step").parse().unwrap_or(0));
        label = clip(posted.text("_label"), 60);
        notices = reading.notices;
        searches = reading.searches;
        match reading.action {
            Action::Back => form.back(),
            // The dots only go back; Next is what checks a step.
            Action::Step(step) if step < form.step() => form.go_to(step),
            Action::Next => form.next(),
            Action::Default if !form.is_last_step() => form.next(),
            Action::Submit | Action::Default => match submit(app, slug, &mut form, &source).await {
                Ok(()) => sent = true,
                Err(notice) => notices.extend(notice),
            },
            _ => {
                // A change checks again only what's already marked, so a fixed
                // box clears and one not reached yet isn't marked.
                let marked: Vec<_> = posted.text("_errors").split(',').collect();
                form.check();
                form.errors
                    .retain(|path, _| marked.contains(&path.as_str()));
            }
        }
        for (path, problem) in reading.errors {
            form.errors.entry(path).or_insert(problem);
        }
    }
    let view = view::FormView {
        form: &form,
        slug,
        label: if label.is_empty() { "Submit" } else { &label },
        notices: &notices,
        icons: &format!("{}/api/icons", app.config.host),
        searches: &searches,
        source: &source,
    };
    Drawn {
        form: if sent {
            view::sent(&view, slug == SAMPLE)
        } else {
            view::form(&view)
        },
        missing: false,
    }
}

/// Check it all, upload its files, send it. The error is a line for the whole
/// form, when the fields' own errors don't say enough.
async fn submit(
    app: &Site,
    slug: &str,
    form: &mut Form,
    source: &str,
) -> Result<(), Option<String>> {
    form.ready()?;
    let waiting = form.waiting();
    if slug == SAMPLE {
        for file in waiting {
            app.forms.held.drop(&file.token);
        }
        return Ok(());
    }
    let Some(bd) = &app.bd else {
        return Err(Some("This site isn't connected to BD yet.".to_owned()));
    };
    let mut stored = HashMap::new();
    let mut errors = BTreeMap::new();
    for file in waiting {
        let Some(picked) = app.forms.held.find(&file.token) else {
            errors.insert(
                file.path,
                "This file waited too long; pick it again.".into(),
            );
            continue;
        };
        match bd.upload_form_file(slug, &file.field_id, &picked).await {
            Ok(done) => {
                stored.insert(file.token, Json::from(done));
            }
            Err(error) => {
                eprintln!("form {slug}, upload: {error}");
                let text = error.message().map_or_else(
                    || format!("Couldn't upload {}.", picked.name),
                    str::to_owned,
                );
                errors.insert(file.path, text);
            }
        }
    }
    // What did upload is kept in the form, so trying again won't send it twice.
    form.stored(&stored);
    for token in stored.keys() {
        app.forms.held.drop(token);
    }
    if !errors.is_empty() {
        form.refuse(errors);
        let text = "Some files couldn't be uploaded. Please try again.";
        return Err(Some(text.to_owned()));
    }
    let source = if source.is_empty() { SOURCE } else { source };
    let body = json!({ "data": form.payload(), "source": source });
    let sent = bd.submit_form(slug, body).await;
    sent.map_err(|refusal| form.refused(refusal))
}

// Reading a post

struct Reading<'a> {
    posted: &'a Posted,
    action: Action,
    held: &'a Held,
    notices: Vec<String>,
    /// Files refused, by the field's path.
    errors: BTreeMap<String, String>,
    /// What's typed in each icon search, by the field's key.
    searches: HashMap<String, String>,
}

fn number(text: &str) -> Json {
    match text.trim().parse::<f64>() {
        Ok(n) if n.is_finite() => Json::Num(n),
        _ => Json::Null,
    }
}

fn list<'a>(items: impl Iterator<Item = &'a str>) -> Json {
    Json::Arr(items.map(Json::from).collect())
}

impl Reading<'_> {
    /// The posted values of these fields. `key` and `path` start each name:
    /// `kids.1.` in the post is `kids[1].` in the errors.
    fn values(&mut self, fields: &[Arc<Field>], key: &str, path: &str) -> Object {
        let mut out = Object::new();
        for field in fields {
            if is_layout_only(&field.kind) {
                out.extend(self.values(&field.children, key, path));
                continue;
            }
            let (key, path) = (format!("{key}{}", field.id), format!("{path}{}", field.id));
            if self.posted.has(&view::name(&key, "~"))
                && let Some(value) = self.value(field, &key, &path)
            {
                out.insert(field.id.clone(), value);
            }
        }
        out
    }

    fn value(&mut self, field: &Field, key: &str, path: &str) -> Option<Json> {
        let post = self.posted;
        let name = view::name(key, "");
        let part = |part: &str| post.text(&view::name(key, part));
        let parts = |names: &[&str]| {
            let named = names.iter().map(|n| ((*n).to_owned(), part(n).into()));
            Some(Json::Obj(named.collect()))
        };
        let many = || list(post.texts(&name));
        let text = post.text(&name);
        Some(match field.kind.as_str() {
            "checkbox" | "service_selector" => many(),
            "choice_cards" if field.cards_multi() => many(),
            "collection_select" if field.records_multi() => many(),
            "boolean" => post.texts(&name).any(|v| v == "true").into(),
            "number" | "currency" | "stepper" => number(text),
            // Unanswered stays unset: 0 is an answer to some of these.
            "slider" | "star_rating" | "happiness_rating" => {
                Some(number(text)).filter(|n| !n.is_null())?
            }
            "tags" => list(text.split(',').map(str::trim).filter(|t| !t.is_empty())),
            "url" => Json::Obj(Object::from([("url".to_owned(), text.into())])),
            "measurement" => measurement(field, part("value"), part("unit"))?,
            "name" => {
                let names = ["prefix", "first", "middle", "last", "suffix", "nicknames"];
                let shown = names.map(|n| (n, post.has(&view::name(key, n))));
                let shown = shown.iter().filter(|(_, on)| *on).map(|(n, _)| *n);
                parts(&shown.collect::<Vec<_>>())?
            }
            "address" => parts(&["line1", "line2", "city", "state", "zip"])?,
            "date_range" => parts(&["start", "end"])?,
            "time_picker" if field.time_mode() == "time_block" => parts(&["start", "end"])?,
            "time_picker" if field.time_mode() == "appointment" => parts(&["date", "time"])?,
            "month_year" => match (part("year"), part("month")) {
                ("", "") => "".into(),
                // One alone fails the check, and stays chosen meanwhile.
                (year, month) => format!("{year}-{month}").into(),
            },
            "schedule" if field.books_a_slot() => self.slot(text),
            "schedule" => {
                let days = list(post.texts(&view::name(key, "days")));
                let times = list(post.texts(&view::name(key, "times")));
                Json::Obj(Object::from([
                    ("asap".to_owned(), (part("asap") == "true").into()),
                    ("days".to_owned(), days),
                    ("times".to_owned(), times),
                    ("notes".to_owned(), part("notes").into()),
                ]))
            }
            "icon_select" => {
                let search = part("search");
                if !search.is_empty() {
                    self.searches.insert(key.to_owned(), search.to_owned());
                }
                text.into()
            }
            "image_input" => self.image(field, key, path),
            "file_upload" => self.files(field, key, path),
            "multi_populator" => self.rows(field, key, path),
            _ => text.into(),
        })
    }

    /// The chosen time, with the visitor's time zone for the messages BD sends.
    fn slot(&self, start: &str) -> Json {
        let mut slot = Object::new();
        if !start.is_empty() {
            slot.insert("slotStartAt".to_owned(), start.into());
            let zone = self.posted.text("_tz");
            let plain = |c: char| c.is_ascii_alphanumeric() || "/_+-".contains(c);
            if !zone.is_empty() && zone.len() <= 64 && zone.chars().all(plain) {
                slot.insert("timezone".to_owned(), zone.into());
            }
        }
        Json::Obj(slot)
    }

    fn rows(&mut self, field: &Field, key: &str, path: &str) -> Json {
        let most = field.max_entries();
        let count = self.posted.text(&view::name(key, "rows"));
        let count = count.parse().unwrap_or(0).min(most);
        let mut rows = Vec::new();
        for i in 0..count {
            let row = self.values(
                &field.children,
                &format!("{key}.{i}."),
                &format!("{path}[{i}]."),
            );
            rows.push(Json::Obj(row));
        }
        match &self.action {
            Action::AddRow(to) if to == key && rows.len() < most => {
                rows.push(Json::Obj(Object::new()));
            }
            Action::RemoveRow(from, i) if from == key && *i < rows.len() && rows.len() > 1 => {
                rows.remove(*i);
                // They're by row number, and those just moved.
                let within = format!("{path}[");
                self.errors.retain(|path, _| !path.starts_with(&within));
            }
            _ => {}
        }
        Json::Arr(rows)
    }

    /// The files the page says it has: ones already stored, and ones held here
    /// by their token.
    fn kept(&mut self, key: &str) -> (Vec<Json>, Vec<(String, Arc<PickedFile>)>) {
        let kept = self.posted.text(&view::name(key, "kept"));
        let mut kept: Vec<Json> = serde_json::from_str(kept).unwrap_or_default();
        if let Action::RemoveFile(from, i) = &self.action
            && from == key
            && *i < kept.len()
        {
            kept.remove(*i);
        }
        let mut stored = Vec::new();
        let mut held = Vec::new();
        for file in kept {
            if file.get("pending") != Some(&Json::Bool(true)) {
                stored.push(file);
                continue;
            }
            let token = file.get("localId").and_then(Json::as_str);
            match token.and_then(|t| Some((t.to_owned(), self.held.find(t)?))) {
                Some(found) => held.push(found),
                None => {
                    let name = file.get("name").and_then(Json::as_str);
                    let name = name.unwrap_or("A file");
                    let text = format!("{name} waited too long; pick it again.");
                    self.notices.push(text);
                }
            }
        }
        (stored, held)
    }

    fn picked(&self, key: &str) -> Vec<(String, Arc<PickedFile>)> {
        let picked = self.posted.files(&view::name(key, "add")).iter();
        picked.map(|file| self.held.keep(file.clone())).collect()
    }

    fn files(&mut self, field: &Field, key: &str, path: &str) -> Json {
        let (mut files, held) = self.kept(key);
        for (token, file) in held.into_iter().chain(self.picked(key)) {
            if let Err(problem) = Form::add_file(field, &mut files, &token, &file) {
                self.errors.insert(path.to_owned(), problem);
                self.held.drop(&token);
            }
        }
        Json::Arr(files)
    }

    /// A picture picked now, one held from before, or an address.
    fn image(&mut self, field: &Field, key: &str, path: &str) -> Json {
        let (_, held) = self.kept(key);
        let newest = self.picked(key).pop().or(held.into_iter().next());
        let Some((token, file)) = newest else {
            return self.posted.text(&view::name(key, "")).into();
        };
        Form::image(field, &token, &file).unwrap_or_else(|problem| {
            self.errors.insert(path.to_owned(), problem);
            self.held.drop(&token);
            "".into()
        })
    }
}

fn measurement(field: &Field, amount: &str, unit: &str) -> Option<Json> {
    let config = field.unit.as_ref().and_then(|u| u.category.as_deref());
    let category = units::category_or_length(config)?;
    let mut out = Object::from([
        // Without an amount the unit still counts: it may be picked first.
        ("value".to_owned(), "".into()),
        ("unit".to_owned(), unit.into()),
        ("baseUnit".to_owned(), category.base_unit.into()),
    ]);
    if let Json::Num(amount) = number(amount) {
        out.insert("value".to_owned(), amount.into());
        if let Some(base) = units::to_base(amount, unit, category) {
            out.insert("base".to_owned(), base.into());
        }
    }
    Some(Json::Obj(out))
}

/// Where a form posts.
pub fn action(slug: &str) -> String {
    format!("/forms/{}", esc(slug))
}

/// Error paths in the order their fields are drawn.
pub fn sorted_errors(form: &Form) -> Vec<&String> {
    let order = in_order(&form.schema.fields);
    let place = |path: &str| order.iter().position(|f| f.id == root(path));
    let mut paths: Vec<_> = form.errors.keys().collect();
    paths.sort_by_key(|path| (place(path).unwrap_or(usize::MAX), js::len(path)));
    paths
}
