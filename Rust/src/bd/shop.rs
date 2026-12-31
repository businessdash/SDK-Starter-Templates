//! The product page's rules, the same as `shop.ts` in the other BD starters
//! (`Public/shop/shop.js`, which the browser uses): which photos show for an
//! option, what "from $40" means, and the product as the saved lists keep it.
//!
//! The page is drawn here as it opens, and `<bd-gallery>` and
//! `<bd-product-form>` carry on from there, so the two must agree.
//! `tests/shop_parity.rs` replays the TypeScript's answers.
//!
//! Variants and options carry **dollars**; cards and saved products carry
//! whole **cents**.

use std::collections::{HashMap, HashSet};

use serde::Serialize;
use serde_json::Value;

use crate::forms::js;

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Variant {
    pub id: String,
    pub name: String,
    pub price: Option<f64>,
    pub stock: Option<f64>,
    pub available: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct VariantImage {
    pub variant_id: String,
    pub url: String,
    pub order: f64,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OptionTitle {
    pub id: String,
    pub title: String,
    pub variant_id: Option<String>,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OptionValue {
    pub id: String,
    pub title_id: String,
    pub value: String,
    pub price: f64,
    pub stock: Option<f64>,
    pub available: bool,
}

/// One option group (Size, Color…). `variant_id` is the variant it belongs
/// to, or nothing when it's for all of them.
#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OptionGroup {
    pub id: String,
    pub title: String,
    pub values: Vec<OptionValue>,
    pub variant_id: Option<String>,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct SpecRow {
    pub label: String,
    pub value: String,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct SpecGroup {
    pub name: String,
    pub rows: Vec<SpecRow>,
}

/// One step of a launch price.
#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Tier {
    pub label: String,
    pub price_cents: f64,
    pub quantity: Option<f64>,
    pub remaining: Option<f64>,
    /// `sold`, `open` or `upcoming`.
    pub state: String,
}

/// A running launch price ("first 500 at $29.99, then $34.99"). Checkout
/// charges it for the product, whatever variant and options are chosen.
#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PriceRelease {
    pub name: String,
    pub currency: String,
    pub label: String,
    pub price_cents: f64,
    pub remaining: Option<f64>,
    pub tiers: Vec<Tier>,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ProductView {
    pub id: String,
    pub name: String,
    pub description: String,
    pub category_id: Option<String>,
    pub category_name: Option<String>,
    pub images: Vec<String>,
    pub variants: Vec<Variant>,
    pub variant_images: Vec<VariantImage>,
    pub option_titles: Vec<OptionTitle>,
    pub option_values: Vec<OptionValue>,
    pub features: Vec<String>,
    pub specs: Vec<SpecGroup>,
    pub price_release: Option<PriceRelease>,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PhotoSet {
    pub variant_id: String,
    pub photos: Vec<String>,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Price {
    /// Dollars; nothing when there is nothing to buy.
    pub amount: Option<f64>,
    /// True while options are still being chosen: the lowest it can be.
    pub from: bool,
    pub stock: Option<f64>,
    /// Every group has a choice, and it can be bought.
    pub ready: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SavedProduct {
    pub id: String,
    pub name: String,
    pub image: Option<String>,
    pub price_cents: Option<i64>,
}

fn text(value: Option<&Value>) -> String {
    js::trim(value.and_then(Value::as_str).unwrap_or_default()).to_owned()
}

fn filled(value: Option<&Value>) -> Option<String> {
    Some(text(value)).filter(|t| !t.is_empty())
}

fn number(value: Option<&Value>) -> Option<f64> {
    value.and_then(Value::as_f64)
}

/// The objects in a list; anything else in it is left out.
fn records(value: Option<&Value>) -> impl Iterator<Item = &Value> {
    let list = value.and_then(Value::as_array).into_iter().flatten();
    list.filter(|v| v.is_object())
}

fn texts(value: Option<&Value>) -> Vec<String> {
    let list = value.and_then(Value::as_array).into_iter().flatten();
    list.filter_map(|v| filled(Some(v))).collect()
}

fn can_buy(value: &Value) -> bool {
    value.get("isLive") != Some(&Value::Bool(false)) && number(value.get("stock")) != Some(0.0)
}

/// A product from BD, shaped for its page.
pub fn product_view(product: &Value) -> ProductView {
    let get = |key: &str| product.get(key);
    let mut pictures: Vec<(f64, String)> = records(get("productImages"))
        .filter_map(|image| {
            let order = number(image.get("order")).unwrap_or(0.0);
            Some((order, filled(image.get("url"))?))
        })
        .collect();
    pictures.sort_by(|a, b| a.0.total_cmp(&b.0));
    let mut images = texts(get("images"));
    if images.is_empty() {
        images = pictures.into_iter().map(|(_, url)| url).collect();
    }
    let specs = get("specifications");
    ProductView {
        id: text(get("id")),
        name: filled(get("name")).unwrap_or_else(|| "Untitled".to_owned()),
        description: text(get("description")),
        category_id: filled(get("categoryId")),
        category_name: get("category").and_then(|c| filled(c.get("name"))),
        images,
        variants: records(get("variants"))
            .map(|v| Variant {
                id: text(v.get("id")),
                name: filled(v.get("name")).unwrap_or_else(|| "Default".to_owned()),
                price: number(v.get("price")),
                stock: number(v.get("stock")),
                available: can_buy(v),
            })
            .collect(),
        variant_images: records(get("variantImages"))
            .filter_map(|image| {
                Some(VariantImage {
                    variant_id: text(image.get("variantId")),
                    url: filled(image.get("url"))?,
                    order: number(image.get("order")).unwrap_or(0.0),
                })
            })
            .collect(),
        option_titles: records(get("crossVariantTitles"))
            .map(|title| OptionTitle {
                id: text(title.get("id")),
                title: text(title.get("title")),
                variant_id: filled(title.get("variantId")),
            })
            .collect(),
        option_values: records(get("crossVariants"))
            .map(|option| OptionValue {
                id: text(option.get("id")),
                title_id: text(option.get("crossVariantTitleId")),
                value: text(option.get("value")),
                price: added_price(option),
                stock: number(option.get("stock")),
                available: can_buy(option),
            })
            .collect(),
        features: texts(specs.and_then(|s| s.get("features"))),
        specs: records(specs.and_then(|s| s.get("groups")))
            .filter_map(|group| {
                let rows: Vec<_> = records(group.get("rows"))
                    .filter_map(|row| {
                        Some(SpecRow {
                            label: filled(row.get("label"))?,
                            value: filled(row.get("value"))?,
                        })
                    })
                    .collect();
                let name = filled(group.get("name"))?;
                (!rows.is_empty()).then_some(SpecGroup { name, rows })
            })
            .collect(),
        price_release: get("priceRelease").and_then(price_release),
    }
}

/// What an option adds to the price. A "note" only records the choice.
fn added_price(option: &Value) -> f64 {
    if text(option.get("pricingBehavior")) == "note" {
        return 0.0;
    }
    number(option.get("price")).unwrap_or(0.0)
}

fn price_release(raw: &Value) -> Option<PriceRelease> {
    Some(PriceRelease {
        name: text(raw.get("name")),
        currency: filled(raw.get("currency")).unwrap_or_else(|| "usd".to_owned()),
        label: text(raw.get("label")),
        price_cents: number(raw.get("priceCents"))?,
        remaining: number(raw.get("remaining")),
        tiers: records(raw.get("tiers"))
            .filter_map(|tier| {
                Some(Tier {
                    label: text(tier.get("label")),
                    price_cents: number(tier.get("priceCents"))?,
                    quantity: number(tier.get("quantity")),
                    remaining: number(tier.get("remaining")),
                    state: text(tier.get("state")),
                })
            })
            .collect(),
    })
}

const SIZES: [&str; 14] = [
    "XXS", "2XS", "XS", "S", "SM", "M", "MD", "L", "LG", "XL", "2XL", "XXL", "3XL", "4XL",
];

impl ProductView {
    /// The variant a page opens on: the first that can be bought.
    pub fn default_variant(&self) -> Option<&Variant> {
        let first = self.variants.iter().find(|v| v.available);
        first.or(self.variants.first())
    }

    /// A variant's own photos, or the product's.
    pub fn gallery_for(&self, variant_id: &str) -> Vec<String> {
        let mut own: Vec<_> = self
            .variant_images
            .iter()
            .filter(|image| image.variant_id == variant_id)
            .collect();
        if own.is_empty() {
            return self.images.clone();
        }
        own.sort_by(|a, b| a.order.total_cmp(&b.order));
        own.into_iter().map(|image| image.url.clone()).collect()
    }

    /// The option groups for one variant.
    pub fn option_groups_for(&self, variant_id: &str) -> Vec<OptionGroup> {
        self.option_titles
            .iter()
            .filter(|t| t.variant_id.as_deref().is_none_or(|id| id == variant_id))
            .map(|title| self.group(title, None))
            .filter(|group| !group.values.is_empty())
            .collect()
    }

    /// Every option group with its variant. The page draws them all, and
    /// `<bd-product-form>` shows the chosen variant's.
    pub fn all_option_groups(&self) -> Vec<OptionGroup> {
        self.option_titles
            .iter()
            .map(|title| self.group(title, title.variant_id.clone()))
            .filter(|group| !group.values.is_empty())
            .collect()
    }

    fn group(&self, title: &OptionTitle, variant_id: Option<String>) -> OptionGroup {
        let mut values: Vec<_> = self
            .option_values
            .iter()
            .filter(|value| value.title_id == title.id)
            .cloned()
            .collect();
        if ["size", "sizes"].contains(&title.title.to_lowercase().as_str()) {
            // Small to large; other sizes (42, 10.5) keep their order after.
            values.sort_by_key(|value| {
                let name = value.value.to_uppercase();
                SIZES.iter().position(|s| *s == name).unwrap_or(SIZES.len())
            });
        }
        OptionGroup {
            id: title.id.clone(),
            title: title.title.clone(),
            values,
            variant_id,
        }
    }

    /// The photo sets the page draws: the product's (variant ""), then one per
    /// variant with photos of its own.
    pub fn photo_sets(&self) -> Vec<PhotoSet> {
        let mut seen = HashSet::from([""]);
        let own = self
            .variant_images
            .iter()
            .map(|image| image.variant_id.as_str())
            .filter(|id| seen.insert(id))
            .map(|id| PhotoSet {
                variant_id: id.to_owned(),
                photos: self.gallery_for(id),
            });
        let product = PhotoSet {
            variant_id: String::new(),
            photos: self.images.clone(),
        };
        std::iter::once(product).chain(own).collect()
    }

    /// The price for a variant and the options picked so far (a group's id to
    /// a value's id). A launch price wins over both, as at checkout.
    pub fn price_for(&self, variant_id: &str, chosen: &HashMap<String, String>) -> Price {
        let usual = self.usual_price(variant_id, chosen);
        match &self.price_release {
            Some(release) if usual.amount.is_some() => Price {
                amount: Some(release.price_cents / 100.0),
                from: false,
                ..usual
            },
            _ => usual,
        }
    }

    /// The usual price, as checkout charges it: the variant's plus its options'.
    fn usual_price(&self, variant_id: &str, chosen: &HashMap<String, String>) -> Price {
        let nothing = Price {
            amount: None,
            from: false,
            stock: Some(0.0),
            ready: false,
        };
        let variant = self.variants.iter().find(|v| v.id == variant_id);
        let Some(variant) = variant.filter(|v| v.available) else {
            return nothing;
        };
        let groups = self.option_groups_for(variant_id);
        if groups.is_empty() {
            return Price {
                amount: variant.price,
                from: false,
                stock: variant.stock,
                ready: true,
            };
        }
        let base = variant.price.unwrap_or(0.0);
        let picked: Option<Vec<&OptionValue>> = groups
            .iter()
            .map(|group| {
                let id = chosen.get(&group.id)?;
                group.values.iter().find(|value| value.id == *id)
            })
            .collect();
        let Some(picked) = picked else {
            let lowest = |group: &OptionGroup| {
                let prices = group.values.iter().filter(|v| v.available).map(|v| v.price);
                prices.reduce(f64::min).unwrap_or(0.0)
            };
            return Price {
                amount: Some(base + groups.iter().map(lowest).sum::<f64>()),
                from: true,
                stock: None,
                ready: false,
            };
        };
        if picked.iter().any(|value| !value.available) {
            return nothing;
        }
        Price {
            amount: Some(base + picked.iter().map(|v| v.price).sum::<f64>()),
            from: false,
            stock: picked.iter().filter_map(|v| v.stock).reduce(f64::min),
            ready: true,
        }
    }

    /// The product as the saved lists keep it, priced for what's chosen.
    pub fn summary(&self, variant_id: &str, chosen: &HashMap<String, String>) -> SavedProduct {
        let release = self.price_release.as_ref().map(|r| r.price_cents / 100.0);
        let price = self
            .price_for(variant_id, chosen)
            .amount
            .or(release)
            .or_else(|| self.variants.first()?.price);
        SavedProduct {
            id: self.id.clone(),
            name: self.name.clone(),
            image: self.images.first().cloned(),
            price_cents: price.map(|p| (p * 100.0).round() as i64),
        }
    }
}

/// The variant an add-on is added as: its first.
pub fn addon_variant(addon: &Value) -> Option<&str> {
    let first = addon.get("variants")?.as_array()?.first()?;
    first.get("variantId").or(first.get("id"))?.as_str()
}
