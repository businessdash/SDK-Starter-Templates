//! The home page, todos, service areas, and "not found".

use maud::{Html, html};
use serde_json::Value;

use crate::bd::models::{Product, Record};
use crate::bd::{client::esc, money, post_html};
use crate::web::text;

pub struct Home<'a> {
    pub headline: &'a str,
    pub subhead: &'a str,
    pub cta_text: &'a str,
    pub cta_link: &'a str,
    pub services_title: &'a str,
    pub about_title: &'a str,
    pub about_body: &'a str,
}

pub fn home(copy: &Home<'_>, products: &[Product], contact_form: &Html) -> Html {
    html! {
        section class="hero" {
            h1 { (copy.headline) }
            p { (copy.subhead) }
            a class="button" href=(copy.cta_link) { (copy.cta_text) }
        }
        section class="about" {
            h2 { (copy.about_title) }
            p { (copy.about_body) }
        }
        @if !products.is_empty() {
            section class="services" {
                h2 { (copy.services_title) }
                ul class="grid" {
                    @for product in products {
                        li class="card" {
                            a href={ "/store/" (esc(&product.id)) } {
                                h3 { (product.name) }
                                p class="muted" { (product.description.as_deref().unwrap_or_default()) }
                                p class="price" { (money::cents(product.cheapest_price_cents, None)) }
                            }
                        }
                    }
                }
            }
        }
        section class="contact" id="contact" {
            h2 { "Get in touch" }
            (contact_form)
        }
    }
}

pub fn todos(todos: &[Record]) -> Html {
    html! {
        h1 { "Todos" }
        p class="muted" {
            "Rows from your own database. They're read with the data-model API and added "
            "with the form BD makes for them, so BD checks every one."
        }
        @if todos.is_empty() {
            p class="muted" {
                "No todos yet. Run " code { "npm run sync-data-model" }
                ", promote the model in the dashboard, then set its \"Todo Form\" Live."
            }
        } @else {
            ul class="todos" {
                @for todo in todos {
                    li {
                        strong { (todo.string("title").unwrap_or_default()) }
                        @if todo.bool("done") == Some(true) { " " span class="done" { "done" } }
                        p class="muted" { (todo.string("notes").unwrap_or_default()) }
                    }
                }
            }
        }
    }
}

/// `areas` are (service, area, label).
pub fn services(areas: &[(String, String, String)]) -> Html {
    html! {
        h1 { "Where we work" }
        @if areas.is_empty() {
            p class="muted" { "No service areas defined yet." }
        } @else {
            ul {
                @for (service, area, label) in areas {
                    li { a href={ "/services/" (esc(service)) "/" (esc(area)) } { (label) } }
                }
            }
        }
    }
}

/// One town and trade. The body is the page's section as it's set up in
/// `bd.config.ts`: a heading and items, or HTML.
pub fn service_area(heading: &str, page: &Value) -> Html {
    let written = text(page, "/html").or_else(|| text(page, "/body"));
    let items = page.pointer("/body/items").and_then(Value::as_array);
    html! {
        article {
            h1 { (heading) }
            @if let Some(written) = written {
                // XSS-SAFETY: rebuilt from an allowlist by `post_html`.
                div { (Html::from_already_escaped(post_html::safe(Some(written)))) }
            }
            @for item in items.into_iter().flatten() {
                section {
                    @if let Some(name) = text(item, "/type").or_else(|| text(item, "/title")) {
                        h2 { (name) }
                    }
                    @if let Some(about) = text(item, "/description") { p { (about) } }
                }
            }
        }
    }
}

pub fn not_found() -> Html {
    html! {
        h1 { "Page not found" }
        p { "There's nothing at this address. " a href="/" { "Go to the home page" } "." }
    }
}
