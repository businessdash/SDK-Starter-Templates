//! The cart. The visitor's token is a cookie here and the cart is at BD, so
//! nothing is kept on this server and any number of copies of it can run.

use std::collections::BTreeMap;

use axum::Form;
use axum::body::Bytes;
use axum::extract::State;
use axum::http::StatusCode;
use axum::response::{IntoResponse, Response};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::app::App;
use crate::bd::models::CartAdd;
use crate::views::layout::Page;
use crate::views::store as view;
use crate::web::{Visit, json_body, no_store, redirect, refused, reply, text};

pub async fn show(State(app): State<App>, visit: Visit) -> Response {
    let cart = match (&app.bd, visit.cart()) {
        (Some(bd), Some(token)) => bd.cart(token).await.unwrap_or_default(),
        _ => Default::default(),
    };
    let units = cart.items.iter().map(|i| i.quantity).sum();
    let count = cart.item_count.unwrap_or(units);
    let page = Page::store("Cart", count).show(&app, view::cart(&cart));
    // One visitor's cart must never be shown to the next.
    no_store(page.into_response())
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct AddForm {
    product_id: String,
    quantity: Option<i64>,
}

/// A plain form, for a page of your own.
pub async fn add(State(app): State<App>, visit: Visit, Form(form): Form<AddForm>) -> Response {
    let mut response = redirect("/cart");
    if let Some(bd) = &app.bd {
        let (token, cookie) = visit.cart_or_new();
        let item = CartAdd {
            product_id: form.product_id,
            quantity: form.quantity.unwrap_or(1).clamp(1, 99),
            ..CartAdd::default()
        };
        if let Err(error) = bd.cart_add(&token, &item).await {
            eprintln!("cart add: {error}");
        }
        if let Some(cookie) = cookie {
            cookie.set_on(&mut response);
        }
    }
    response
}

/// Add to cart for `<bd-product-form>` and `<bd-addon>`: `{ productId,
/// quantity, variantId, options }` in, `{ ok, itemCount }` out.
pub async fn add_json(State(app): State<App>, visit: Visit, body: Bytes) -> Response {
    let input = match json_body(&visit, &body) {
        Ok(input) => input,
        Err(refusal) => return *refusal,
    };
    let Some(bd) = &app.bd else {
        return refused(
            StatusCode::SERVICE_UNAVAILABLE,
            "The store isn't connected yet.",
        );
    };
    let Some(product) = text(&input, "/productId") else {
        return refused(StatusCode::BAD_REQUEST, "Choose a product.");
    };
    let options: BTreeMap<String, String> = input
        .get("options")
        .and_then(Value::as_object)
        .into_iter()
        .flatten()
        .filter_map(|(name, value)| Some((name.clone(), value.as_str()?.to_owned())))
        .collect();
    let quantity = input.get("quantity").and_then(Value::as_i64).unwrap_or(1);
    let item = CartAdd {
        product_id: product.to_owned(),
        quantity: quantity.clamp(1, 99),
        variant_id: text(&input, "/variantId").map(str::to_owned),
        options: Some(options).filter(|o| !o.is_empty()),
    };
    let (token, cookie) = visit.cart_or_new();
    let mut response = match bd.cart_add(&token, &item).await {
        Ok(cart) => reply(
            StatusCode::OK,
            json!({ "ok": true, "itemCount": cart.item_count.unwrap_or(0) }),
        ),
        Err(error) => {
            eprintln!("cart add: {error}");
            refused(
                StatusCode::BAD_GATEWAY,
                "Couldn't add that to your cart. Try again.",
            )
        }
    };
    if let Some(cookie) = cookie {
        cookie.set_on(&mut response);
    }
    response
}

pub async fn clear(State(app): State<App>, visit: Visit) -> Response {
    if let (Some(bd), Some(token)) = (&app.bd, visit.cart())
        && let Err(error) = bd.cart_clear(token).await
    {
        eprintln!("cart clear: {error}");
    }
    redirect("/cart")
}

/// On to Stripe. A 303, so the browser asks for that page with a GET.
pub async fn checkout(State(app): State<App>, visit: Visit) -> Response {
    let (Some(bd), Some(token)) = (&app.bd, visit.cart()) else {
        return redirect("/cart");
    };
    let origin = &app.config.origin;
    // Stripe puts the real id where the placeholder is.
    let success = format!("{origin}/store/order?session_id={{CHECKOUT_SESSION_ID}}");
    let cancel = format!("{origin}/cart");
    match bd.start_checkout(token, &success, &cancel).await {
        Ok(url) => redirect(&url),
        Err(error) => {
            eprintln!("checkout: {error}");
            redirect("/cart")
        }
    }
}
