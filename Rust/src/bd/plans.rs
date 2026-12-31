//! What the plans page shows: each plan's price for monthly or yearly, its
//! other ways to pay, what it includes, and made-up plans until the first real
//! one is published.
//!
//! The SDK's `planPage` in Rust, checked against it by `tests/plans.rs`.

use serde::Serialize;

use super::models::{PlanFeature, PlanPrice, SubscriptionPlan};
use super::money;

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum Period {
    #[default]
    Month,
    Year,
}

impl Period {
    /// `?billing=`: anything but `year` is monthly.
    pub fn from_query(value: Option<&str>) -> Self {
        match value {
            Some("year") => Period::Year,
            _ => Period::Month,
        }
    }

    pub fn id(self) -> &'static str {
        match self {
            Period::Month => "month",
            Period::Year => "year",
        }
    }
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PlanPage {
    pub plans: Vec<Plan>,
    /// The made-up plans. The page says so, and can't open checkout.
    pub is_sample: bool,
    pub period: Period,
    /// Empty when there's nothing to switch between.
    pub periods: Vec<PeriodChoice>,
    pub comparison: Vec<Comparison>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Plan {
    pub id: String,
    pub name: String,
    pub tagline: Option<String>,
    pub description: Option<String>,
    pub image_url: Option<String>,
    pub is_featured: bool,
    /// "14-day free trial"
    pub trial: Option<String>,
    /// "plus $5.00 per rep, at least 3"
    pub per_person: Option<String>,
    pub price: Option<Price>,
    /// Ways to pay the monthly / yearly switch doesn't reach (lifetime).
    pub other_prices: Vec<Price>,
    pub features: Vec<PlanFeature>,
}

#[derive(Debug, Serialize)]
pub struct Price {
    pub id: String,
    pub label: String,
    pub amount: String,
    /// "/month", "/3 months", " once". Goes right after the amount.
    pub per: String,
    pub promotion: Option<String>,
}

#[derive(Debug, Serialize)]
pub struct PeriodChoice {
    pub id: Period,
    pub label: &'static str,
    pub selected: bool,
}

/// A row of "compare plans": one answer per plan, in the plans' order.
#[derive(Debug, Serialize)]
pub struct Comparison {
    pub text: String,
    pub included: Vec<bool>,
}

impl PlanPage {
    /// Only pass what Business Dash answered: made-up prices must never stand
    /// in for real ones that couldn't be read.
    pub fn new(published: &[SubscriptionPlan], asked: Period) -> Self {
        let samples = if published.is_empty() {
            samples()
        } else {
            Vec::new()
        };
        let source = if published.is_empty() {
            &samples
        } else {
            published
        };
        let any = |period| {
            let mut prices = source.iter().flat_map(|plan| &plan.prices);
            prices.any(|price| is_every(price, period))
        };
        let switches = any(Period::Month) && any(Period::Year);
        let period = if switches { asked } else { Period::Month };
        let plans: Vec<_> = source
            .iter()
            .map(|plan| show(plan, period, switches))
            .collect();
        let periods = [(Period::Month, "Monthly"), (Period::Year, "Yearly")]
            .into_iter()
            .filter(|_| switches)
            .map(|(id, label)| PeriodChoice {
                id,
                label,
                selected: id == period,
            })
            .collect();
        PlanPage {
            comparison: compare(&plans),
            plans,
            is_sample: published.is_empty(),
            period,
            periods,
        }
    }
}

fn is_every(price: &PlanPrice, period: Period) -> bool {
    price.kind == "recurring"
        && price.interval.as_deref() == Some(period.id())
        && price.interval_count.unwrap_or(1) == 1
}

fn show(plan: &SubscriptionPlan, period: Period, switches: bool) -> Plan {
    let find = |wanted: &dyn Fn(&PlanPrice) -> bool| plan.prices.iter().find(|p| wanted(p));
    let shown = find(&|p| is_every(p, period))
        .or_else(|| find(&|p| p.is_default))
        .or_else(|| plan.prices.first());
    let switched = |p: &PlanPrice| is_every(p, Period::Month) || is_every(p, Period::Year);
    let other_prices = plan
        .prices
        .iter()
        .filter(|p| shown.is_none_or(|s| s.id != p.id) && !(switches && switched(p)))
        .map(price)
        .collect();
    let per_person = plan.per_unit.as_ref().zip(shown).map(|(unit, shown)| {
        let plus = if unit.basis == "added" { "plus " } else { "" };
        let each = money::cents(Some(unit.amount_cents), shown.currency.as_deref());
        let least = match unit.minimum {
            2.. => format!(", at least {}", unit.minimum),
            _ => String::new(),
        };
        format!("{plus}{each} per {}{least}", unit.name)
    });
    let features = if plan.features.is_empty() {
        plan.highlights.iter().map(|text| feature(text)).collect()
    } else {
        plan.features.clone()
    };
    Plan {
        id: plan.id.clone(),
        name: plan.name.clone(),
        tagline: plan.tagline.clone(),
        description: plan.description.clone(),
        image_url: plan.image_url.clone(),
        is_featured: plan.is_featured,
        trial: plan
            .trial_days
            .filter(|days| *days > 0)
            .map(|days| format!("{days}-day free trial")),
        per_person,
        price: shown.map(price),
        other_prices,
        features,
    }
}

fn price(price: &PlanPrice) -> Price {
    let interval = price.interval.as_deref().unwrap_or_default();
    let per = match price.interval_count.unwrap_or(1) {
        _ if price.kind == "one_time" => " once".to_owned(),
        count @ 2.. => format!("/{count} {interval}s"),
        _ => format!("/{interval}"),
    };
    Price {
        id: price.id.clone(),
        label: price.label.clone(),
        amount: money::cents(Some(price.amount_cents), price.currency.as_deref()),
        per,
        promotion: price.promotion.as_ref().and_then(|p| p.description.clone()),
    }
}

fn compare(plans: &[Plan]) -> Vec<Comparison> {
    let mut rows: Vec<Comparison> = Vec::new();
    for feature in plans.iter().flat_map(|plan| &plan.features) {
        if rows.iter().any(|row| row.text == feature.text) {
            continue;
        }
        let has = |plan: &Plan| plan.features.iter().any(|f| f.text == feature.text);
        rows.push(Comparison {
            text: feature.text.clone(),
            included: plans.iter().map(has).collect(),
        });
    }
    rows
}

fn feature(text: &str) -> PlanFeature {
    PlanFeature {
        text: text.to_owned(),
        coming_soon: false,
    }
}

/// Made-up plans, the same in every starter.
fn samples() -> Vec<SubscriptionPlan> {
    let plan = |id: &str, name: &str, tagline: &str, about: &str, features: &[&str], prices| {
        SubscriptionPlan {
            id: format!("sample-{id}"),
            name: name.to_owned(),
            tagline: Some(tagline.to_owned()),
            description: Some(about.to_owned()),
            features: features.iter().map(|text| feature(text)).collect(),
            prices,
            ..SubscriptionPlan::default()
        }
    };
    let price = |id: &str, label: &str, interval: Option<&str>, cents| PlanPrice {
        id: format!("sample-{id}"),
        label: label.to_owned(),
        kind: interval.map_or("one_time", |_| "recurring").to_owned(),
        interval: interval.map(str::to_owned),
        amount_cents: cents,
        is_default: interval != Some("year"),
        ..PlanPrice::default()
    };
    let pro = [
        "10 users",
        "Core features",
        "Advanced reports",
        "Priority support",
    ];
    vec![
        plan(
            "starter",
            "Starter",
            "For trying things out",
            "The essentials for one person getting set up.",
            &["1 user", "Core features", "Email support"],
            vec![
                price("starter-month", "Monthly", Some("month"), 1_900),
                price("starter-year", "Annual", Some("year"), 19_000),
            ],
        ),
        SubscriptionPlan {
            is_featured: true,
            trial_days: Some(14),
            ..plan(
                "pro",
                "Pro",
                "For growing teams",
                "More room, more people and faster help.",
                &pro,
                vec![
                    price("pro-month", "Monthly", Some("month"), 4_900),
                    price("pro-year", "Annual", Some("year"), 49_000),
                ],
            )
        },
        plan(
            "lifetime",
            "Lifetime",
            "Pay once, keep it",
            "Everything in Pro with a single payment.",
            &pro,
            vec![price("lifetime-once", "Lifetime", None, 99_900)],
        ),
    ]
}
