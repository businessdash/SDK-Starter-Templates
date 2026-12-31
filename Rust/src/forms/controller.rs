//! One visitor's form: its values, errors and steps, with BD's rules applied
//! as BD applies them. A request builds one from what the browser posted; it
//! isn't kept in between.

use std::collections::{BTreeMap, HashMap};
use std::sync::Arc;

use super::calculation;
use super::formula::{self, Functions};
use super::js::{self, Json, Object};
use super::messages::message;
use super::rules::{self, Scope};
use super::schema::{CollectionOption, ConditionRule, Field, FormSchema, fields_by_id};
use crate::bd::forms::Refusal;

/// A file the visitor picked, held in memory until submit uploads it.
#[derive(Clone, Debug)]
pub struct PickedFile {
    pub name: String,
    pub mime: String,
    pub data: Vec<u8>,
}

/// Records and times BD offers, loaded before the form is drawn. `None` is a
/// load that failed.
#[derive(Clone, Default)]
pub struct Offers {
    pub records: HashMap<String, Option<Vec<CollectionOption>>>,
    pub slots: HashMap<String, Option<Vec<String>>>,
    pub icons: Vec<String>,
}

/// A picked file in the values, still to be uploaded.
#[derive(Clone, Debug, PartialEq)]
pub struct Waiting {
    pub token: String,
    pub field_id: String,
    /// Where its error goes.
    pub path: String,
}

pub struct Form {
    pub schema: Arc<FormSchema>,
    index: BTreeMap<String, Arc<Field>>,
    functions: Functions,
    calculated: Vec<Arc<Field>>,
    pub values: Object,
    /// By path: `email`, or `kids[1].name` in a repeater.
    pub errors: BTreeMap<String, String>,
    step: usize,
    pub offers: Offers,
}

impl Form {
    pub fn new(schema: Arc<FormSchema>, offers: Offers) -> Self {
        let mut form = Form {
            index: fields_by_id(&schema.fields),
            functions: formula::user_functions(&schema.functions),
            calculated: in_order(&schema.fields)
                .into_iter()
                .filter(|f| f.kind == "calculation")
                .collect(),
            values: rules::seed(&schema.fields),
            errors: BTreeMap::new(),
            step: 0,
            offers,
            schema,
        };
        form.calculate();
        form
    }

    pub fn field(&self, id: &str) -> Option<&Arc<Field>> {
        self.index.get(id)
    }

    /// Put the posted values in, then work out what depends on them.
    pub fn fill(&mut self, values: Object) {
        self.values.extend(values);
        self.calculate();
    }

    fn calculate(&mut self) {
        // One that reads another is settled once the other is, so at most as
        // many rounds as there are.
        for _ in 0..self.calculated.len() {
            let before = self.values.clone();
            for field in &self.calculated {
                let Some(config) = &field.calculation else {
                    continue;
                };
                let result = calculation::compute(
                    config,
                    |id| self.values.get(id).cloned(),
                    &self.schema.functions,
                    &self.functions,
                );
                let value = result.value.filter(|_| result.ok).unwrap_or_default();
                self.values.insert(field.id.clone(), value);
            }
            if self.values == before {
                break;
            }
        }
    }

    // Steps

    pub fn is_consecutive(&self) -> bool {
        self.schema.settings.is_consecutive == Some(true)
    }

    /// One holding everything, or one per visible top-level element. An answer
    /// can add or remove a step.
    pub fn steps(&self) -> Vec<Vec<Arc<Field>>> {
        let values = rules::with_derived(&self.schema.fields, &self.values);
        let matcher = |rule: &ConditionRule, raw: Option<&Json>| self.column(rule, raw);
        let scope = Scope {
            values: &values,
            matcher: Some(&matcher),
        };
        rules::steps(&self.schema.fields, self.is_consecutive(), scope)
    }

    pub fn step_count(&self) -> usize {
        self.steps().len().max(1)
    }

    pub fn step(&self) -> usize {
        self.step.min(self.step_count() - 1)
    }

    pub fn go_to(&mut self, step: usize) {
        self.step = step.min(self.step_count() - 1);
    }

    pub fn is_last_step(&self) -> bool {
        self.step() + 1 == self.step_count()
    }

    /// On to the next step when this one is complete; otherwise its errors.
    pub fn next(&mut self) {
        let step = self.step();
        let steps = self.steps();
        if step + 1 >= steps.len() {
            return;
        }
        let fields = steps.get(step).map(Vec::as_slice).unwrap_or_default();
        self.errors = self.problems(fields);
        if self.errors.is_empty() {
            self.step = step + 1;
        }
    }

    pub fn back(&mut self) {
        self.step = self.step().saturating_sub(1);
        self.errors.clear();
    }

    /// To the step with the first error, in the form's order.
    fn show_first_error(&mut self) {
        if !self.is_consecutive() {
            return;
        }
        let with_error = |step: &Vec<Arc<Field>>| {
            let fields = fields_by_id(step);
            self.errors
                .keys()
                .any(|path| fields.contains_key(root(path)))
        };
        if let Some(step) = self.steps().iter().position(with_error) {
            self.step = step;
        }
    }

    // Conditions

    /// Whether a block shows. `values` are the form's, or a repeater entry's.
    pub fn is_visible(&self, field: &Field, values: &Object) -> bool {
        let matcher = |rule: &ConditionRule, raw: Option<&Json>| self.column(rule, raw);
        let scope = Scope {
            values,
            matcher: Some(&matcher),
        };
        rules::is_visible(field, scope)
    }

    /// The values conditions at the top of the form read.
    pub fn condition_values(&self) -> Object {
        rules::with_derived(&self.schema.fields, &self.values)
    }

    /// The column of the chosen record that a condition compares.
    fn column(&self, rule: &ConditionRule, raw: Option<&Json>) -> Option<Json> {
        let (Some(column), Some(source)) = (&rule.match_field, &rule.field_id) else {
            return raw.cloned();
        };
        let Some(Some(records)) = self.offers.records.get(source) else {
            return raw.cloned();
        };
        let one = |value: &Json| {
            let id = js::string(Some(value));
            let record = records.iter().find(|r| r.value == id);
            let found = record.and_then(|r| {
                if column == "__label__" {
                    return Some(r.label.clone());
                }
                r.columns.as_ref()?.get(column).cloned()
            });
            found.map_or_else(|| value.clone(), Json::from)
        };
        match raw? {
            Json::Arr(list) => {
                let all: Vec<_> = list.iter().map(|v| js::string(Some(&one(v)))).collect();
                Some(all.join(", ").into())
            }
            value => Some(one(value)),
        }
    }

    // Checks

    fn problems(&self, fields: &[Arc<Field>]) -> BTreeMap<String, String> {
        let matcher = |rule: &ConditionRule, raw: Option<&Json>| self.column(rule, raw);
        let missing = rules::find_missing(fields, &self.values, Some(&matcher));
        let invalid = rules::find_invalid(fields, &self.values, Some(&matcher));
        let mut out = BTreeMap::new();
        for problem in missing.into_iter().chain(invalid) {
            let field = self.field(&problem.id).map(Arc::as_ref);
            // Without a name it's "This field", not the rules' placeholder.
            let label = field.map_or("", |f| f.label.as_str());
            let text = message(&problem.reason, label, field);
            out.entry(problem.path).or_insert(text);
        }
        out
    }

    /// Every problem in the form.
    pub fn check(&mut self) -> bool {
        self.errors = self.problems(&self.schema.fields.clone());
        self.errors.is_empty()
    }

    // Files

    /// Add a picked file to a list of files, or say why not. The list is the
    /// field's value so far.
    pub fn add_file(
        field: &Field,
        list: &mut Vec<Json>,
        token: &str,
        file: &PickedFile,
    ) -> Result<(), String> {
        if list.len() >= field.max_files() {
            return Err(message("max", &field.label, Some(field)));
        }
        let config = field.file.clone().unwrap_or_default();
        let allowed = config.allowed_types.unwrap_or_default();
        let size = file.data.len();
        match rules::file_problem(&file.name, &file.mime, size, &allowed, config.max_size) {
            Some(problem) => Err(problem),
            None => {
                list.push(placeholder(field, token, file));
                Ok(())
            }
        }
    }

    /// A picked picture as an `image_input`'s value, or why not.
    pub fn image(field: &Field, token: &str, file: &PickedFile) -> Result<Json, String> {
        let config = field.image_input.clone().unwrap_or_default();
        let allowed = config.allowed_types;
        let allowed = allowed.unwrap_or_else(|| vec!["image/*".to_owned()]);
        let most = config.max_size.or(Some(5.0));
        match rules::file_problem(&file.name, &file.mime, file.data.len(), &allowed, most) {
            Some(problem) => Err(problem),
            None => Ok(placeholder(field, token, file)),
        }
    }

    /// Every picked file still to be uploaded.
    pub fn waiting(&self) -> Vec<Waiting> {
        let mut out = Vec::new();
        self.find_waiting(&self.values, "", &mut out);
        out
    }

    fn find_waiting(&self, values: &Object, prefix: &str, out: &mut Vec<Waiting>) {
        for (id, value) in values {
            let path = format!("{prefix}{id}");
            let kind = self.field(id).map_or("", |f| f.kind.as_str());
            match (kind, value) {
                ("file_upload", Json::Arr(files)) => {
                    out.extend(files.iter().filter_map(|f| waiting(f, id, &path)));
                }
                ("image_input", file) => out.extend(waiting(file, id, &path)),
                ("multi_populator", Json::Arr(entries)) => {
                    for (i, entry) in entries.iter().enumerate() {
                        if let Json::Obj(entry) = entry {
                            self.find_waiting(entry, &format!("{path}[{i}]."), out);
                        }
                    }
                }
                _ => {}
            }
        }
    }

    /// Put the stored files where their placeholders are. An image's value is
    /// its address alone.
    pub fn stored(&mut self, files: &HashMap<String, Json>) {
        fn put(form: &Form, values: &mut Object, files: &HashMap<String, Json>) {
            for (id, value) in values {
                let kind = form.field(id).map_or("", |f| f.kind.as_str());
                let found = |v: &Json| files.get(v.get("localId")?.as_str()?);
                match (kind, value) {
                    ("file_upload", Json::Arr(list)) => {
                        for file in list {
                            if let Some(stored) = found(file) {
                                *file = stored.clone();
                            }
                        }
                    }
                    ("image_input", image) => {
                        if let Some(url) = found(image).and_then(|f| f.get("url")) {
                            *image = url.clone();
                        }
                    }
                    ("multi_populator", Json::Arr(entries)) => {
                        for entry in entries {
                            if let Json::Obj(entry) = entry {
                                put(form, entry, files);
                            }
                        }
                    }
                    _ => {}
                }
            }
        }
        let mut values = std::mem::take(&mut self.values);
        put(self, &mut values, files);
        self.values = values;
    }

    // Submit

    /// Whether it can go: every field, and the most files one form takes.
    /// Otherwise the errors are shown, with a line for the whole form when it
    /// needs one.
    pub fn ready(&mut self) -> Result<(), Option<String>> {
        if !self.check() {
            self.show_first_error();
            return Err(None);
        }
        let most = rules::FORM_MAX_FILES;
        let with_files: Vec<_> = self
            .index
            .values()
            .filter(|f| f.kind == "file_upload")
            .filter_map(|f| Some((f.id.clone(), self.values.get(&f.id)?.as_arr()?.len())))
            .filter(|(_, count)| *count > 0)
            .collect();
        if with_files.iter().map(|(_, count)| count).sum::<usize>() > most {
            let text = format!("At most {most} files in total.");
            self.errors = with_files
                .into_iter()
                .map(|(id, _)| (id, text.clone()))
                .collect();
            self.show_first_error();
            return Err(None);
        }
        Ok(())
    }

    pub fn payload(&self) -> Object {
        rules::payload(&self.schema.fields, &self.values)
    }

    /// Show errors found while sending.
    pub fn refuse(&mut self, errors: BTreeMap<String, String>) {
        self.errors = errors;
        self.show_first_error();
    }

    /// BD's refusal: its words for the fields it names, else for the form.
    pub fn refused(&mut self, refusal: Refusal) -> Option<String> {
        let mut errors = BTreeMap::new();
        for issue in refusal.issues.iter().filter(|i| !i.id.is_empty()) {
            // BD names a field by its id or by its published key.
            let by_key = || {
                let mut fields = self.index.values();
                fields.find(|f| f.key.as_ref() == Some(&issue.id))
            };
            let field = self.field(&issue.id).or_else(by_key);
            let id = field.map_or(&issue.id, |f| &f.id);
            let label = field.map_or(&issue.label, |f| &f.label);
            let text = message(&issue.reason, label, field.map(Arc::as_ref));
            errors.insert(id.clone(), text);
        }
        // An error on a field that isn't drawn would be silent.
        let drawn = errors.keys().any(|id| self.index.contains_key(root(id)));
        self.refuse(errors);
        (!drawn).then_some(refusal.message)
    }
}

/// The top-level part of a path: `kids[1].name` is under `kids`.
pub fn root(path: &str) -> &str {
    path.split('[').next().unwrap_or(path)
}

fn placeholder(field: &Field, token: &str, file: &PickedFile) -> Json {
    Json::Obj(Object::from([
        ("pending".to_owned(), true.into()),
        ("localId".to_owned(), token.into()),
        ("fieldId".to_owned(), field.id.as_str().into()),
        ("name".to_owned(), file.name.as_str().into()),
        ("size".to_owned(), (file.data.len() as f64).into()),
        ("mimeType".to_owned(), file.mime.as_str().into()),
    ]))
}

fn waiting(file: &Json, id: &str, path: &str) -> Option<Waiting> {
    if !rules::is_pending_upload(Some(file)) {
        return None;
    }
    Some(Waiting {
        token: file.get("localId")?.as_str()?.to_owned(),
        field_id: id.to_owned(),
        path: path.to_owned(),
    })
}

/// Every field of the tree, in the order it's drawn.
pub fn in_order(fields: &[Arc<Field>]) -> Vec<Arc<Field>> {
    let mut out = Vec::new();
    for field in fields {
        out.push(field.clone());
        out.extend(in_order(&field.children));
    }
    out
}
