//! The business's updates: its Google Business Profile posts and any written
//! in the dashboard. They come with the home page's bundle, so this page makes
//! no call of its own.

use axum::extract::State;
use maud::Html;

use super::home::home_bundle;
use crate::app::App;
use crate::bd::updates;
use crate::views::layout::Page;
use crate::views::updates as view;

pub async fn page(State(app): State<App>) -> Html {
    let page = Page::new("Updates").styles(view::STYLES).wide();
    if app.bd.is_none() {
        return page.show(&app, view::not_connected());
    }
    // Null when BD can't be reached, which reads as no updates.
    let bundle = home_bundle(&app).await;
    page.show(&app, view::list(&updates::list(&bundle)))
}
