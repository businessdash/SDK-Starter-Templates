//! BD's formula language, for `calculation` fields and business functions: a
//! port of forms-core's `formula.ts`.
//!
//! An error is a value with a message, never a crash, and the messages match
//! the TypeScript ones, so a formula reports the same problem everywhere.

use std::collections::{BTreeMap, HashMap};
use std::sync::LazyLock;

use super::data_generated::SLUG_FOLD;
use super::js::{self, Json, Object};
use super::schema::BusinessFunction;
use crate::dates;

pub type Outcome = Result<Json, String>;
pub type Functions = BTreeMap<String, UserFunction>;

/// How deep a formula may nest, so a hostile one can't exhaust the stack.
const MAX_DEPTH: usize = 200;

/// A business function a formula can call by its upper-cased slug.
#[derive(Clone, Debug)]
pub struct UserFunction {
    params: Vec<String>,
    ast: Node,
}

#[derive(Clone, Debug)]
enum Node {
    Lit(Json),
    Var(String),
    Member(Box<Node>, String),
    Unary(&'static str, Box<Node>),
    Binary(&'static str, Box<Node>, Box<Node>),
    Call(String, Vec<Node>),
}

/// Business functions as formula functions. Each gives its first output; one
/// whose formula doesn't parse is left out rather than failing the form.
pub fn user_functions(defs: &[BusinessFunction]) -> Functions {
    defs.iter()
        .filter_map(|def| {
            let ast = parse(&def.outputs.first()?.formula).ok()?;
            let params = def.inputs.iter().map(|i| i.key.clone()).collect();
            Some((def.slug.to_uppercase(), UserFunction { params, ast }))
        })
        .collect()
}

pub fn run(source: &str, vars: &Object, functions: &Functions) -> Outcome {
    let ast = parse(source)?;
    eval(
        &ast,
        &Scope {
            vars,
            functions,
            stack: &[],
        },
    )
}

// Tokens

#[derive(Clone, Debug, PartialEq)]
enum Token {
    Num(f64),
    Str(String),
    Ident(String),
    Op(&'static str),
    LParen,
    RParen,
    Comma,
    Dot,
}

const OPS: [&str; 18] = [
    "<=", ">=", "<>", "==", "!=", "&&", "||", "+", "-", "*", "/", "%", "^", "&", "<", ">", "=", "!",
];

fn tokenize(source: &str) -> Result<Vec<Token>, String> {
    let mut out = Vec::new();
    let chars: Vec<char> = source.chars().collect();
    let at = |i: usize| chars.get(i).copied();
    let digit = |i: usize| at(i).is_some_and(|c| c.is_ascii_digit());
    let word = |i: usize| at(i).is_some_and(|c| c.is_ascii_alphanumeric() || c == '_');
    let text = |from: usize, to: usize| -> String {
        chars.get(from..to).unwrap_or_default().iter().collect()
    };
    let mut i = 0;
    while let Some(c) = at(i) {
        if matches!(c, ' ' | '\t' | '\n' | '\r') {
            i += 1;
        } else if c == '"' {
            let mut value = String::new();
            i += 1;
            loop {
                match at(i) {
                    None => return Err("Unterminated string literal.".to_owned()),
                    Some('"') => break,
                    Some('\\') if at(i + 1).is_some() => {
                        value.extend(at(i + 1));
                        i += 2;
                    }
                    Some(other) => {
                        value.push(other);
                        i += 1;
                    }
                }
            }
            i += 1;
            out.push(Token::Str(value));
        } else if digit(i) || (c == '.' && digit(i + 1)) {
            let mut end = i;
            while digit(end) || at(end) == Some('.') {
                end += 1;
            }
            if matches!(at(end), Some('e' | 'E')) && at(end + 1).is_some() {
                end += 1;
                if matches!(at(end), Some('+' | '-')) {
                    end += 1;
                }
                while digit(end) {
                    end += 1;
                }
            }
            let raw = text(i, end);
            let value = js::parse_number(&raw);
            if value.is_nan() {
                return Err(format!("Invalid number \"{raw}\"."));
            }
            out.push(Token::Num(value));
            i = end;
        } else if c.is_ascii_alphabetic() || c == '_' {
            let mut end = i;
            while word(end) {
                end += 1;
            }
            out.push(Token::Ident(text(i, end)));
            i = end;
        } else {
            let single = match c {
                '(' => Some(Token::LParen),
                ')' => Some(Token::RParen),
                ',' => Some(Token::Comma),
                '.' => Some(Token::Dot),
                _ => None,
            };
            if let Some(token) = single {
                out.push(token);
                i += 1;
                continue;
            }
            // Two-character operators come first in the list.
            let Some(op) = OPS.iter().find(|op| text(i, i + op.len()) == **op) else {
                return Err(format!("Unexpected character \"{c}\"."));
            };
            out.push(Token::Op(op));
            i += op.len();
        }
    }
    Ok(out)
}

// Parser

struct Parser {
    tokens: Vec<Token>,
    pos: usize,
    depth: usize,
}

fn parse(source: &str) -> Result<Node, String> {
    let mut parser = Parser {
        tokens: tokenize(source)?,
        pos: 0,
        depth: 0,
    };
    let node = parser.either()?;
    if parser.pos < parser.tokens.len() {
        return Err("Unexpected trailing input.".to_owned());
    }
    Ok(node)
}

fn binary(op: &'static str, left: Node, right: Node) -> Node {
    Node::Binary(op, Box::new(left), Box::new(right))
}

impl Parser {
    fn peek(&self) -> Option<&Token> {
        self.tokens.get(self.pos)
    }

    /// Step past the next token if it's one of these operators.
    fn take_op(&mut self, wanted: &[&str]) -> Option<&'static str> {
        match self.peek() {
            Some(Token::Op(op)) if wanted.contains(op) => {
                let op = *op;
                self.pos += 1;
                Some(op)
            }
            _ => None,
        }
    }

    fn take_word(&mut self, wanted: &str) -> bool {
        let found = matches!(self.peek(), Some(Token::Ident(w)) if w.eq_ignore_ascii_case(wanted));
        self.pos += usize::from(found);
        found
    }

    fn take(&mut self, token: &Token) -> bool {
        let found = self.peek() == Some(token);
        self.pos += usize::from(found);
        found
    }

    fn descend(&mut self) -> Result<(), String> {
        self.depth += 1;
        if self.depth > MAX_DEPTH {
            return Err("Formula is nested too deeply.".to_owned());
        }
        Ok(())
    }

    fn either(&mut self) -> Result<Node, String> {
        self.descend()?;
        let mut left = self.both()?;
        while self.take_op(&["||"]).is_some() || self.take_word("OR") {
            left = binary("OR", left, self.both()?);
        }
        self.depth -= 1;
        Ok(left)
    }

    fn both(&mut self) -> Result<Node, String> {
        let mut left = self.not()?;
        while self.take_op(&["&&"]).is_some() || self.take_word("AND") {
            left = binary("AND", left, self.not()?);
        }
        Ok(left)
    }

    fn not(&mut self) -> Result<Node, String> {
        if self.take_op(&["!"]).is_some() || self.take_word("NOT") {
            self.descend()?;
            let node = Node::Unary("NOT", Box::new(self.not()?));
            self.depth -= 1;
            return Ok(node);
        }
        self.comparison()
    }

    fn comparison(&mut self) -> Result<Node, String> {
        let mut left = self.concat()?;
        while let Some(op) = self.take_op(&["=", "==", "<>", "!=", "<", ">", "<=", ">="]) {
            left = binary(op, left, self.concat()?);
        }
        Ok(left)
    }

    fn concat(&mut self) -> Result<Node, String> {
        let mut left = self.add()?;
        while self.take_op(&["&"]).is_some() {
            left = binary("&", left, self.add()?);
        }
        Ok(left)
    }

    fn add(&mut self) -> Result<Node, String> {
        let mut left = self.multiply()?;
        while let Some(op) = self.take_op(&["+", "-"]) {
            left = binary(op, left, self.multiply()?);
        }
        Ok(left)
    }

    fn multiply(&mut self) -> Result<Node, String> {
        let mut left = self.unary()?;
        while let Some(op) = self.take_op(&["*", "/", "%"]) {
            left = binary(op, left, self.unary()?);
        }
        Ok(left)
    }

    fn unary(&mut self) -> Result<Node, String> {
        if let Some(op) = self.take_op(&["-", "+"]) {
            self.descend()?;
            let node = Node::Unary(op, Box::new(self.unary()?));
            self.depth -= 1;
            return Ok(node);
        }
        let base = self.member()?;
        if self.take_op(&["^"]).is_some() {
            self.descend()?;
            let node = binary("^", base, self.unary()?);
            self.depth -= 1;
            return Ok(node);
        }
        Ok(base)
    }

    fn member(&mut self) -> Result<Node, String> {
        let mut node = self.atom()?;
        while self.take(&Token::Dot) {
            let Some(Token::Ident(key)) = self.peek().cloned() else {
                return Err("Expected ident.".to_owned());
            };
            self.pos += 1;
            node = Node::Member(Box::new(node), key);
        }
        Ok(node)
    }

    fn close(&mut self) -> Result<(), String> {
        if self.take(&Token::RParen) {
            Ok(())
        } else {
            Err("Expected rparen.".to_owned())
        }
    }

    fn atom(&mut self) -> Result<Node, String> {
        let Some(token) = self.peek().cloned() else {
            return Err("Unexpected end of formula.".to_owned());
        };
        self.pos += 1;
        match token {
            Token::Num(n) => Ok(Node::Lit(Json::Num(n))),
            Token::Str(s) => Ok(Node::Lit(Json::Str(s))),
            Token::LParen => {
                let inner = self.either()?;
                self.close()?;
                Ok(inner)
            }
            Token::Ident(name) => {
                let upper = name.to_ascii_uppercase();
                if upper == "TRUE" || upper == "FALSE" {
                    return Ok(Node::Lit(Json::Bool(upper == "TRUE")));
                }
                if !self.take(&Token::LParen) {
                    return Ok(Node::Var(name));
                }
                let mut args = Vec::new();
                if self.peek() != Some(&Token::RParen) {
                    args.push(self.either()?);
                    while self.take(&Token::Comma) {
                        args.push(self.either()?);
                    }
                }
                self.close()?;
                Ok(Node::Call(upper, args))
            }
            _ => Err("Unexpected token.".to_owned()),
        }
    }
}

// Coercion

fn to_num(value: &Json) -> Result<f64, String> {
    match value {
        Json::Obj(_) | Json::Arr(_) => Err("Cannot use an object as a number.".to_owned()),
        Json::Str(s) => {
            let n = js::parse_number(s);
            if n.is_nan() {
                return Err(format!("\"{s}\" is not a number."));
            }
            Ok(n)
        }
        other => Ok(js::number(Some(other))),
    }
}

fn to_bool(value: &Json) -> Result<bool, String> {
    match value {
        Json::Bool(b) => Ok(*b),
        Json::Num(n) => Ok(*n != 0.0),
        Json::Null => Ok(false),
        Json::Str(s) => Ok(!s.is_empty() && s.to_lowercase() != "false"),
        Json::Obj(_) | Json::Arr(_) => Err("Cannot use an object as a boolean.".to_owned()),
    }
}

fn to_text(value: &Json) -> Result<String, String> {
    match value {
        Json::Obj(_) | Json::Arr(_) => Err("Cannot use an object as text.".to_owned()),
        other => Ok(js::string(Some(other))),
    }
}

/// `**`: like `powf`, except `1 ** NaN` and `(±1) ** ±Infinity` are NaN.
fn pow(base: f64, exponent: f64) -> f64 {
    if exponent.is_nan() || (base.abs() == 1.0 && exponent.is_infinite()) {
        return f64::NAN;
    }
    base.powf(exponent)
}

/// An instant from a form value: epoch ms, or a date as text.
pub fn parse_date(value: &Json) -> Option<f64> {
    match value {
        Json::Num(ms) => ms.is_finite().then_some(*ms),
        other => dates::parse(&js::string(Some(other))),
    }
}

fn months_between(start: f64, end: f64) -> f64 {
    let (a, b) = (dates::utc_parts(start), dates::utc_parts(end));
    let months = (b.0 - a.0) * 12 + (b.1 - a.1) - i64::from(b.2 < a.2);
    months as f64
}

fn years_between(start: f64, end: f64) -> f64 {
    let (a, b) = (dates::utc_parts(start), dates::utc_parts(end));
    let anniversary = dates::from_civil_rolling(b.0, a.1, a.2);
    (b.0 - a.0 - i64::from(end < anniversary)) as f64
}

fn file_type(url: &str) -> &'static str {
    let path = js::trim(url.split(['?', '#']).next().unwrap_or_default());
    let Some((_, extension)) = path.rsplit_once('.') else {
        return "other";
    };
    match extension.to_lowercase().as_str() {
        "png" | "jpg" | "jpeg" | "gif" | "webp" | "svg" | "avif" | "heic" => "image",
        "mp4" | "mov" | "webm" | "mkv" | "avi" => "video",
        "mp3" | "wav" | "m4a" | "flac" | "ogg" | "aac" => "audio",
        "pdf" => "pdf",
        "doc" | "docx" | "txt" | "rtf" | "md" | "pages" => "doc",
        "xls" | "xlsx" | "csv" | "numbers" => "spreadsheet",
        "zip" | "rar" | "7z" | "tar" | "gz" => "archive",
        _ => "other",
    }
}

/// One pass left to right, longest find first, so a replacement is never
/// itself replaced.
fn substitute_all(text: &str, mut pairs: Vec<(String, String)>) -> String {
    pairs.retain(|(find, _)| !find.is_empty());
    pairs.sort_by_key(|(find, _)| std::cmp::Reverse(js::len(find)));
    let mut out = String::with_capacity(text.len());
    let mut rest = text;
    while let Some(c) = rest.chars().next() {
        let hit = pairs
            .iter()
            .find_map(|(find, with)| rest.strip_prefix(find.as_str()).map(|after| (after, with)));
        match hit {
            Some((after, with)) => {
                out.push_str(with);
                rest = after;
            }
            None => {
                out.push(c);
                rest = rest.strip_prefix(c).unwrap_or_default();
            }
        }
    }
    out
}

/// What each accented or compatibility letter folds to in a slug.
static FOLDS: LazyLock<HashMap<u32, &'static str>> = LazyLock::new(|| {
    SLUG_FOLD
        .split(',')
        .filter_map(|entry| {
            let (code, to) = entry.split_once(':')?;
            Some((u32::from_str_radix(code, 16).ok()?, to))
        })
        .collect()
});

fn slugify(text: &str) -> String {
    let mut out = String::new();
    for c in text.chars() {
        if c.is_ascii_alphanumeric() {
            out.push(c.to_ascii_lowercase());
        } else {
            out.push_str(FOLDS.get(&(c as u32)).copied().unwrap_or("-"));
        }
    }
    out.split('-')
        .filter(|part| !part.is_empty())
        .collect::<Vec<_>>()
        .join("-")
}

fn haversine(lat1: f64, lng1: f64, lat2: f64, lng2: f64, miles: bool) -> f64 {
    let rad = |d: f64| d * std::f64::consts::PI / 180.0;
    let a = (rad(lat2 - lat1) / 2.0).sin().powi(2)
        + rad(lat1).cos() * rad(lat2).cos() * (rad(lng2 - lng1) / 2.0).sin().powi(2);
    let km = 2.0 * 6371.0 * a.sqrt().min(1.0).asin();
    if miles { km * 0.621371 } else { km }
}

// Built-in functions

/// The fewest and most arguments a built-in takes, or nothing when unknown.
fn arity(name: &str) -> Option<(usize, usize)> {
    const ANY: usize = usize::MAX;
    Some(match name {
        "SUM" | "PRODUCT" | "AVERAGE" | "MIN" | "MAX" | "MEDIAN" | "COUNT" | "COUNTA" | "AND"
        | "OR" | "XOR" | "CONCATENATE" => (1, ANY),
        "ABS" | "CEILING" | "FLOOR" | "INT" | "SQRT" | "SIGN" | "EXP" | "LN" | "LOG10" | "NOT"
        | "LEN" | "LOWER" | "UPPER" | "SLUGIFY" | "TRIM" | "FILETYPE" | "YEAR" | "MONTH"
        | "DAY" => (1, 1),
        "ROUND" | "ROUNDUP" | "ROUNDDOWN" | "LEFT" | "RIGHT" => (1, 2),
        "MOD" | "POWER" | "DAYS" | "MINUTES" | "WEEKS" | "MONTHS" | "YEARS" => (2, 2),
        "IF" | "HOURS" => (2, 3),
        "TRUE" | "FALSE" | "TODAY" | "NOW" => (0, 0),
        "IFS" | "CHOOSE" => (2, ANY),
        "SWITCH" | "SUBSTITUTE" => (3, ANY),
        "MID" | "DATEDIFF" => (3, 3),
        "DISTANCE" => (4, 5),
        _ => return None,
    })
}

/// A call's arguments, read by position.
struct Args(Vec<Json>);

impl Args {
    fn at(&self, i: usize) -> &Json {
        self.0.get(i).unwrap_or(&Json::Null)
    }

    fn num(&self, i: usize) -> Result<f64, String> {
        to_num(self.at(i))
    }

    fn num_or(&self, i: usize, default: f64) -> Result<f64, String> {
        self.0.get(i).map_or(Ok(default), to_num)
    }

    fn text(&self, i: usize) -> Result<String, String> {
        to_text(self.at(i))
    }

    fn date(&self, i: usize) -> Result<f64, String> {
        parse_date(self.at(i)).ok_or_else(|| "Invalid date.".to_owned())
    }

    fn nums(&self) -> Result<Vec<f64>, String> {
        self.0.iter().map(to_num).collect()
    }

    fn bools(&self) -> Result<Vec<bool>, String> {
        self.0.iter().map(to_bool).collect()
    }
}

/// `Math.min`/`Math.max`: any NaN makes the answer NaN.
fn extreme(values: &[f64], start: f64, pick: fn(f64, f64) -> f64) -> f64 {
    if values.iter().any(|v| v.is_nan()) {
        return f64::NAN;
    }
    values.iter().copied().fold(start, pick)
}

fn call(name: &str, a: &Args) -> Outcome {
    let num = |n: f64| Ok(Json::Num(n));
    let text = |s: String| Ok(Json::Str(s));
    match name {
        "SUM" => num(a.nums()?.iter().sum()),
        "PRODUCT" => num(a.nums()?.iter().product()),
        "ABS" => num(a.num(0)?.abs()),
        "ROUND" | "ROUNDUP" | "ROUNDDOWN" => {
            let scale = pow(10.0, a.num_or(1, 0.0)?);
            let x = a.num(0)? * scale;
            num(match name {
                "ROUND" => js::round(x),
                "ROUNDUP" => x.ceil(),
                _ => x.trunc(),
            } / scale)
        }
        "CEILING" => num(a.num(0)?.ceil()),
        "FLOOR" => num(a.num(0)?.floor()),
        "INT" => num(a.num(0)?.trunc()),
        "MOD" => num(a.num(0)? % a.num(1)?),
        "POWER" => num(pow(a.num(0)?, a.num(1)?)),
        "SQRT" => num(a.num(0)?.sqrt()),
        "SIGN" => {
            let x = a.num(0)?;
            num(if x.is_nan() || x == 0.0 {
                x
            } else {
                x.signum()
            })
        }
        "EXP" => num(a.num(0)?.exp()),
        "LN" => num(a.num(0)?.ln()),
        "LOG10" => num(a.num(0)?.log10()),
        "AVERAGE" => {
            let values = a.nums()?;
            num(values.iter().sum::<f64>() / values.len() as f64)
        }
        "MIN" => num(extreme(&a.nums()?, f64::INFINITY, f64::min)),
        "MAX" => num(extreme(&a.nums()?, f64::NEG_INFINITY, f64::max)),
        "MEDIAN" => {
            let mut values = a.nums()?;
            values.sort_by(f64::total_cmp);
            let middle = values.len() / 2;
            let at = |i: usize| values.get(i).copied().unwrap_or(f64::NAN);
            num(if values.len() % 2 == 1 {
                at(middle)
            } else {
                (at(middle.saturating_sub(1)) + at(middle)) / 2.0
            })
        }
        "COUNT" => {
            let counts = |v: &&Json| match v {
                Json::Num(_) => true,
                Json::Str(s) => !js::trim(s).is_empty() && !js::parse_number(s).is_nan(),
                _ => false,
            };
            num(a.0.iter().filter(counts).count() as f64)
        }
        "COUNTA" => num(a.0.iter().filter(|v| !js::is_blank(Some(v))).count() as f64),
        "IF" => Ok(if to_bool(a.at(0))? {
            a.at(1).clone()
        } else {
            a.0.get(2).cloned().unwrap_or(Json::Bool(false))
        }),
        "AND" => Ok(Json::Bool(a.bools()?.iter().all(|b| *b))),
        "OR" => Ok(Json::Bool(a.bools()?.iter().any(|b| *b))),
        "XOR" => Ok(Json::Bool(
            a.bools()?.iter().filter(|b| **b).count() % 2 == 1,
        )),
        "NOT" => Ok(Json::Bool(!to_bool(a.at(0))?)),
        "TRUE" => Ok(Json::Bool(true)),
        "FALSE" => Ok(Json::Bool(false)),
        "IFS" => {
            for [when, then] in a.0.as_chunks().0 {
                if to_bool(when)? {
                    return Ok(then.clone());
                }
            }
            Err("No IFS condition matched.".to_owned())
        }
        "CHOOSE" => {
            let index = a.num(0)?.trunc();
            if index >= 0.0 && index < a.0.len() as f64 {
                return Ok(a.at(index as usize).clone());
            }
            Err("CHOOSE index out of range.".to_owned())
        }
        "SWITCH" => {
            let cases = a.0.get(1..).unwrap_or_default().chunks(2);
            for case in cases {
                match case {
                    [when, then] if when == a.at(0) => return Ok(then.clone()),
                    [otherwise] => return Ok(otherwise.clone()),
                    _ => {}
                }
            }
            Ok(Json::Bool(false))
        }
        "CONCATENATE" => text(a.0.iter().map(to_text).collect::<Result<String, _>>()?),
        "LEN" => num(js::len(&a.text(0)?) as f64),
        "LOWER" => text(a.text(0)?.to_lowercase()),
        "UPPER" => text(a.text(0)?.to_uppercase()),
        "SUBSTITUTE" => {
            let source = a.text(0)?;
            let rest = a.0.get(1..).unwrap_or_default();
            if rest.len() % 2 != 0 {
                return Err("SUBSTITUTE needs find/replace in pairs — it got an odd number of arguments after the text.".to_owned());
            }
            let mut pairs = Vec::new();
            for [find, with] in rest.as_chunks().0 {
                pairs.push((to_text(find)?, to_text(with)?));
            }
            text(substitute_all(&source, pairs))
        }
        "SLUGIFY" => text(slugify(&a.text(0)?)),
        "TRIM" => text(js::trim(&a.text(0)?).to_owned()),
        "LEFT" => text(js::slice(&a.text(0)?, 0.0, Some(a.num_or(1, 1.0)?))),
        "RIGHT" => text(js::slice(&a.text(0)?, -a.num_or(1, 1.0)?, None)),
        "MID" => {
            let start = a.num(1)? - 1.0;
            text(js::slice(&a.text(0)?, start, Some(start + a.num(2)?)))
        }
        "FILETYPE" => text(file_type(&a.text(0)?).to_owned()),
        "TODAY" => text(dates::ymd(dates::now_ms())),
        "NOW" => text(dates::iso(dates::now_ms())),
        "YEAR" => num(dates::utc_parts(a.date(0)?).0 as f64),
        "MONTH" => num(dates::utc_parts(a.date(0)?).1 as f64),
        "DAY" => num(dates::utc_parts(a.date(0)?).2 as f64),
        "DAYS" => num(js::round((a.date(0)? - a.date(1)?) / dates::DAY_MS)),
        "MINUTES" => num(js::round((a.date(1)? - a.date(0)?) / 60_000.0)),
        "HOURS" => {
            let scale = pow(10.0, a.num_or(2, 2.0)?);
            let hours = (a.date(1)? - a.date(0)?) / 3_600_000.0;
            num(js::round(hours * scale) / scale)
        }
        "WEEKS" => num(((a.date(1)? - a.date(0)?) / (7.0 * dates::DAY_MS)).trunc()),
        "MONTHS" => num(months_between(a.date(0)?, a.date(1)?)),
        "YEARS" => num(years_between(a.date(0)?, a.date(1)?)),
        "DATEDIFF" => {
            let unit = a.text(0)?.to_lowercase();
            let (start, end) = (a.date(1)?, a.date(2)?);
            let gap = end - start;
            num(match unit.as_str() {
                "minutes" => js::round(gap / 60_000.0),
                "hours" => js::round(gap / 3_600_000.0 * 100.0) / 100.0,
                "days" => js::round(gap / dates::DAY_MS),
                "weeks" => (gap / (7.0 * dates::DAY_MS)).trunc(),
                "months" => months_between(start, end),
                "years" => years_between(start, end),
                _ => return Err(format!("Unknown DATEDIFF unit \"{unit}\".")),
            })
        }
        "DISTANCE" => {
            let miles = a.0.len() > 4 && a.text(4)?.to_lowercase() == "mi";
            num(haversine(a.num(0)?, a.num(1)?, a.num(2)?, a.num(3)?, miles))
        }
        _ => Err(format!("Unknown function \"{name}\".")),
    }
}

// Evaluator

struct Scope<'a> {
    vars: &'a Object,
    functions: &'a Functions,
    /// The business functions being run, to stop one calling itself.
    stack: &'a [String],
}

fn eval(node: &Node, scope: &Scope<'_>) -> Outcome {
    match node {
        Node::Lit(value) => Ok(value.clone()),
        Node::Var(name) => scope
            .vars
            .get(name)
            .filter(|v| !v.is_null())
            .cloned()
            .ok_or_else(|| format!("Variable \"{name}\" has no value.")),
        Node::Member(object, key) => match eval(object, scope)? {
            Json::Obj(o) => o
                .get(key)
                .filter(|v| !v.is_null())
                .cloned()
                .ok_or_else(|| format!("Field \"{key}\" has no value.")),
            _ => Err(format!(
                "Cannot read field \"{key}\" of a non-object value."
            )),
        },
        Node::Unary("NOT", inner) => Ok(Json::Bool(!to_bool(&eval(inner, scope)?)?)),
        Node::Unary(op, inner) => {
            let x = to_num(&eval(inner, scope)?)?;
            Ok(Json::Num(if *op == "-" { -x } else { x }))
        }
        Node::Binary(op, left, right) => eval_binary(op, left, right, scope),
        Node::Call(name, nodes) => {
            let evaluate =
                || -> Result<Vec<Json>, String> { nodes.iter().map(|n| eval(n, scope)).collect() };
            if let Some((fewest, most)) = arity(name) {
                let args = evaluate()?;
                if args.len() < fewest || args.len() > most {
                    return Err(format!("{name} got the wrong number of arguments."));
                }
                return call(name, &Args(args));
            }
            let Some(function) = scope.functions.get(name) else {
                return Err(format!("Unknown function \"{name}\"."));
            };
            if scope.stack.contains(name) {
                return Err(format!("Circular function reference: \"{name}\"."));
            }
            if nodes.len() != function.params.len() {
                return Err(format!(
                    "{name} expects {} argument(s).",
                    function.params.len()
                ));
            }
            let vars: Object = function.params.iter().cloned().zip(evaluate()?).collect();
            let mut stack = scope.stack.to_vec();
            stack.push(name.clone());
            eval(
                &function.ast,
                &Scope {
                    vars: &vars,
                    functions: scope.functions,
                    stack: &stack,
                },
            )
        }
    }
}

fn eval_binary(op: &str, left: &Node, right: &Node, scope: &Scope<'_>) -> Outcome {
    if op == "AND" || op == "OR" {
        let first = to_bool(&eval(left, scope)?)?;
        if first == (op == "OR") {
            return Ok(Json::Bool(first));
        }
        return Ok(Json::Bool(to_bool(&eval(right, scope)?)?));
    }
    let l = eval(left, scope)?;
    let r = eval(right, scope)?;
    Ok(match op {
        "+" => Json::Num(to_num(&l)? + to_num(&r)?),
        "-" => Json::Num(to_num(&l)? - to_num(&r)?),
        "*" => Json::Num(to_num(&l)? * to_num(&r)?),
        "/" | "%" => {
            let by = to_num(&r)?;
            if by == 0.0 {
                return Err("Division by zero.".to_owned());
            }
            let x = to_num(&l)?;
            Json::Num(if op == "/" { x / by } else { x % by })
        }
        "^" => Json::Num(pow(to_num(&l)?, to_num(&r)?)),
        "&" => Json::Str(to_text(&l)? + &to_text(&r)?),
        "=" | "==" => Json::Bool(loose_eq(&l, &r)?),
        "<>" | "!=" => Json::Bool(!loose_eq(&l, &r)?),
        _ => {
            let order = compare(&l, &r)?;
            Json::Bool(match op {
                "<" => order < 0.0,
                ">" => order > 0.0,
                "<=" => order <= 0.0,
                _ => order >= 0.0,
            })
        }
    })
}

fn loose_eq(l: &Json, r: &Json) -> Result<bool, String> {
    if l.as_num().is_some() || r.as_num().is_some() {
        let (a, b) = (js::number(Some(l)), js::number(Some(r)));
        if !a.is_nan() && !b.is_nan() {
            return Ok(a == b);
        }
    }
    Ok(to_text(l)? == to_text(r)?)
}

fn compare(l: &Json, r: &Json) -> Result<f64, String> {
    if l.as_num().is_some() || r.as_num().is_some() {
        return Ok(to_num(l)? - to_num(r)?);
    }
    let (a, b) = (to_text(l)?, to_text(r)?);
    // JavaScript compares UTF-16 units, not characters.
    Ok(f64::from(a.encode_utf16().cmp(b.encode_utf16()) as i8))
}
