//! Prices as text.
//!
//! Two functions on purpose, since the API isn't uniform and a wrong guess is
//! off by a hundred: products, plans, checkouts and invoices are **whole
//! cents** (`cents`); a cart's `unitPrice` and `subtotal` are already
//! **decimal** (`amount`).

pub fn cents(value: Option<i64>, currency: Option<&str>) -> String {
    value.map_or_else(String::new, |v| print(v, currency))
}

pub fn amount(value: Option<f64>, currency: Option<&str>) -> String {
    value
        .filter(|v| v.is_finite())
        .map_or_else(String::new, |v| print((v * 100.0).round() as i64, currency))
}

fn print(cents: i64, currency: Option<&str>) -> String {
    let code = currency
        .filter(|c| !c.is_empty())
        .unwrap_or("USD")
        .to_uppercase();
    let symbol = match code.as_str() {
        "USD" => "$",
        "EUR" => "€",
        "GBP" => "£",
        "CAD" => "CA$",
        "AUD" => "A$",
        "NZD" => "NZ$",
        "MXN" => "MX$",
        "INR" => "₹",
        "JPY" => "¥",
        // The code itself, as `Intl.NumberFormat` does with a symbol it lacks.
        _ => &format!("{code}\u{a0}"),
    };
    let sign = if cents < 0 { "-" } else { "" };
    let units = cents.unsigned_abs() / 100;
    let digits = units.to_string();
    let mut whole = String::new();
    for (i, digit) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            whole.push(',');
        }
        whole.push(digit);
    }
    // Yen has no smaller coin to print.
    if code == "JPY" {
        return format!("{sign}{symbol}{whole}");
    }
    format!("{sign}{symbol}{whole}.{:02}", cents.unsigned_abs() % 100)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn prints_prices() {
        assert_eq!(cents(Some(123_456_789), None), "$1,234,567.89");
        assert_eq!(cents(Some(-5), Some("usd")), "-$0.05");
        assert_eq!(cents(None, None), "");
        assert_eq!(amount(Some(19.99), Some("EUR")), "€19.99");
        assert_eq!(amount(Some(1000.0), Some("CHF")), "CHF\u{a0}1,000.00");
        assert_eq!(cents(Some(150_000), Some("JPY")), "¥1,500");
        assert_eq!(amount(Some(f64::NAN), None), "");
    }
}
