//! The sign-in screen's words, checks, colors and provider buttons: a port of
//! `@businessdash/sdk/sign-in-core`, so this server shows the same screen as
//! every other starter. Keep it in step with the SDK.

use maud::{Html, html};
use regex::Regex;
use std::sync::LazyLock;

use crate::forms::js;

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Field {
    FirstName,
    LastName,
    Email,
    Password,
    Code,
    NewPassword,
}

impl Field {
    pub const ALL: [Field; 6] = [
        Field::FirstName,
        Field::LastName,
        Field::Email,
        Field::Password,
        Field::Code,
        Field::NewPassword,
    ];

    /// Its name in the form.
    pub fn name(self) -> &'static str {
        match self {
            Field::FirstName => "firstName",
            Field::LastName => "lastName",
            Field::Email => "email",
            Field::Password => "password",
            Field::Code => "code",
            Field::NewPassword => "newPassword",
        }
    }

    pub fn from_name(name: &str) -> Option<Self> {
        Self::ALL.into_iter().find(|f| f.name() == name)
    }

    pub fn label(self) -> &'static str {
        match self {
            Field::FirstName => "First name",
            Field::LastName => "Last name",
            Field::Email => "Email",
            Field::Password => "Password",
            Field::Code => "6-digit code",
            Field::NewPassword => "New password",
        }
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Step {
    #[default]
    SignIn,
    CreateAccount,
    Forgot,
    Code,
}

impl Step {
    const ALL: [Step; 4] = [Step::SignIn, Step::CreateAccount, Step::Forgot, Step::Code];

    pub fn name(self) -> &'static str {
        match self {
            Step::SignIn => "signIn",
            Step::CreateAccount => "createAccount",
            Step::Forgot => "forgot",
            Step::Code => "code",
        }
    }

    pub fn from_name(name: &str) -> Option<Self> {
        Self::ALL.into_iter().find(|s| s.name() == name)
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Provider {
    Apple,
    Google,
    Github,
    Discord,
}

impl Provider {
    /// In the order the screen shows them.
    pub const ALL: [Provider; 4] = [
        Provider::Apple,
        Provider::Google,
        Provider::Github,
        Provider::Discord,
    ];

    pub fn name(self) -> &'static str {
        match self {
            Provider::Apple => "apple",
            Provider::Google => "google",
            Provider::Github => "github",
            Provider::Discord => "discord",
        }
    }

    pub fn from_name(name: &str) -> Option<Self> {
        Self::ALL.into_iter().find(|p| p.name() == name)
    }

    /// The providers a setting names (`BD_OAUTH_PROVIDERS=google,apple`): by
    /// comma or space, in any case. Unset, empty or `none` is none. Unknown
    /// names are dropped.
    pub fn parse(setting: Option<&str>) -> Vec<Self> {
        let named = setting.unwrap_or_default().to_lowercase();
        let named: Vec<_> = named
            .split(|c: char| c == ',' || c.is_whitespace())
            .collect();
        Self::ALL
            .into_iter()
            .filter(|p| named.contains(&p.name()))
            .collect()
    }

    pub fn title(self) -> &'static str {
        match self {
            Provider::Apple => "Continue with Apple",
            Provider::Google => "Continue with Google",
            Provider::Github => "Continue with GitHub",
            Provider::Discord => "Continue with Discord",
        }
    }
}

// Checks

static EMAIL: LazyLock<Option<Regex>> =
    LazyLock::new(|| Regex::new(r"^[^\s@]+@[^\s@]+\.[^\s@]{2,}$").ok());

/// What's wrong with one box, or nothing. Lengths count as JavaScript does.
pub fn problem(field: Field, value: &str, step: Step) -> Option<&'static str> {
    let new_password = || match js::len(value) {
        0..10 => Some("Use at least 10 characters for your password."),
        257.. => Some("Use 256 characters or fewer for your password."),
        _ => None,
    };
    match field {
        Field::FirstName | Field::LastName => {
            (js::len(value.trim()) > 100).then_some("Use 100 characters or fewer.")
        }
        Field::Email => {
            let email = value.trim();
            let good = js::len(email) <= 320 && EMAIL.as_ref().is_some_and(|re| re.is_match(email));
            if email.is_empty() {
                Some("Enter your email.")
            } else {
                (!good).then_some("Enter a full email address, like name@example.com.")
            }
        }
        // An old password is never told it's too short.
        Field::Password if step == Step::SignIn => match js::len(value) {
            0 => Some("Enter your password."),
            257.. => Some("Use 256 characters or fewer for your password."),
            _ => None,
        },
        Field::Password | Field::NewPassword => new_password(),
        Field::Code => (value.len() != 6 || !value.bytes().all(|b| b.is_ascii_digit()))
            .then_some("Enter the 6-digit code from the email."),
    }
}

/// The box one of BD's answers belongs under, among those showing.
pub fn field_for(code: &str, shown: &[Field]) -> Option<Field> {
    let wanted: &[Field] = match code {
        "weak_password" | "password_too_short" => &[Field::NewPassword, Field::Password],
        "invalid_code" | "code_expired" => &[Field::Code],
        "invalid_email" => &[Field::Email],
        _ => &[],
    };
    wanted.iter().copied().find(|f| shown.contains(f))
}

// Colors

type Rgb = [f64; 3];

const WHITE: Rgb = [255.0; 3];
const BLACK: Rgb = [0.0; 3];
const DARK_PAGE: Rgb = [17.0, 24.0, 39.0];

/// `#abc` or `#aabbcc`; anything else is nothing.
fn color(raw: Option<&str>) -> Option<Rgb> {
    let digits: Vec<f64> = raw?
        .trim()
        .strip_prefix('#')?
        .chars()
        .map(|c| c.to_digit(16).map(f64::from))
        .collect::<Option<_>>()?;
    match digits.as_slice() {
        [r, g, b] => Some([r * 17.0, g * 17.0, b * 17.0]),
        [a, b, c, d, e, f] => Some([a * 16.0 + b, c * 16.0 + d, e * 16.0 + f]),
        _ => None,
    }
}

fn hex([r, g, b]: Rgb) -> String {
    format!("#{:02x}{:02x}{:02x}", r as u8, g as u8, b as u8)
}

fn luminance(color: Rgb) -> f64 {
    let [r, g, b] = color.map(|value| {
        let c = value / 255.0;
        if c <= 0.03928 {
            c / 12.92
        } else {
            ((c + 0.055) / 1.055).powf(2.4)
        }
    });
    0.2126 * r + 0.7152 * g + 0.0722 * b
}

/// The WCAG contrast of two colors, 1 to 21.
fn contrast(a: Rgb, b: Rgb) -> f64 {
    let (a, b) = (luminance(a), luminance(b));
    (a.max(b) + 0.05) / (a.min(b) + 0.05)
}

/// Darkened on a light page, or lightened on a dark one, just enough to read.
fn legible(color: Rgb, page: Rgb, wanted: f64) -> Rgb {
    let toward = if luminance(page) > 0.5 { BLACK } else { WHITE };
    let mix = |t: f64, from: f64, to: f64| (from + (to - from) * t).round();
    let [r, g, b] = color;
    let [x, y, z] = toward;
    (0..=40)
        .map(|step| f64::from(step) / 40.0)
        .map(|t| [mix(t, r, x), mix(t, g, y), mix(t, b, z)])
        .find(|c| contrast(*c, page) >= wanted)
        .unwrap_or(toward)
}

/// The business's two colors as the variables the screen's stylesheet reads,
/// or nothing without a primary color. The button keeps the primary with
/// readable text on it; links use the secondary, nudged until they read.
pub fn palette(primary: Option<&str>, secondary: Option<&str>) -> String {
    let Some(accent) = color(primary) else {
        return String::new();
    };
    let on_accent = if contrast(accent, WHITE) >= contrast(accent, DARK_PAGE) {
        WHITE
    } else {
        DARK_PAGE
    };
    let link = color(secondary).unwrap_or(accent);
    [
        ("accent", accent),
        ("on-accent", on_accent),
        ("link", legible(link, WHITE, 4.5)),
        ("link-dark", legible(link, DARK_PAGE, 4.5)),
        ("ring-light", legible(accent, WHITE, 3.0)),
        ("ring-dark", legible(accent, DARK_PAGE, 3.0)),
    ]
    .map(|(name, value)| format!("--bd-sign-in-{name}:{}", hex(value)))
    .join(";")
}

// Provider buttons

/// "Continue with …", drawn to each brand's own rules: its colors, logo and
/// wording never take the business's. The rules and artwork are BD's
/// `sdk/brand-buttons`; the sizes and colors are at the end of
/// `Public/bd-sign-in.css`.
pub fn provider_button(provider: Provider, href: &str) -> Html {
    html! {
        a class={ "bd-sign-in__provider bd-sign-in__provider--" (provider.name()) } href=(href) {
            (provider_logo(provider))
            span class="bd-sign-in__provider-title" { (provider.title()) }
        }
    }
}

pub fn provider_logo(provider: Provider) -> Html {
    match provider {
        // Both are in the page; the stylesheet shows the one that fits.
        Provider::Apple => html! {
            span class="bd-sign-in__apple-logo bd-sign-in__apple-logo--white" aria-hidden="true" {
                (apple_logo("#fff"))
            }
            span class="bd-sign-in__apple-logo bd-sign-in__apple-logo--black" aria-hidden="true" {
                (apple_logo("#000"))
            }
        },
        // Google's own pictures, never recolored or redrawn.
        Provider::Google => html! {
            picture class="bd-sign-in__google-g" {
                source media="(prefers-color-scheme:dark)" srcset="/brand/google-g-dark.png 1x,/brand/google-g-dark-2x.png 2x,/brand/google-g-dark-3x.png 3x";
                img src="/brand/google-g-light.png" srcset="/brand/google-g-light.png 1x,/brand/google-g-light-2x.png 2x,/brand/google-g-light-3x.png 3x" width="20" height="20" alt="";
            }
        },
        Provider::Github => Html::from_already_escaped_const(GITHUB_MARK),
        Provider::Discord => Html::from_already_escaped_const(DISCORD_SYMBOL),
    }
}

/// THE ONE PLACE THE APPLE LOGO COMES FROM. REPLACE BEFORE SHIPPING.
///
/// Apple allows only its own artwork on "Continue with Apple" (Apple Design
/// Resources, the "logo for a button with text" files), and downloading it
/// means accepting Apple's license, so it isn't here. `APPLE_PLACEHOLDER` is a
/// stand-in, NOT Apple's artwork. To swap it in, return the whole `<svg>` of
/// Apple's white logo for `#fff` and of its black one for `#000`. Nothing else
/// changes: the stylesheet already shows them as tall as the button.
fn apple_logo(fill: &str) -> Html {
    html! {
        svg xmlns="http://www.w3.org/2000/svg" viewBox="-2.7 -7.45 28 39.6" width="31.11" height="44" {
            path fill=(fill) d=(APPLE_PLACEHOLDER) {}
        }
    }
}

const APPLE_PLACEHOLDER: &str = "M16.37 12.6c-.02-2.2 1.8-3.26 1.88-3.31-1.03-1.5-2.62-1.7-3.18-1.73-1.35-.14-2.64.8-3.33.8-.69 0-1.74-.78-2.87-.76-1.47.02-2.83.86-3.59 2.18-1.53 2.66-.39 6.6 1.1 8.75.73 1.05 1.6 2.24 2.73 2.2 1.1-.05 1.51-.71 2.84-.71 1.32 0 1.7.71 2.86.69 1.18-.02 1.93-1.07 2.65-2.13.84-1.22 1.18-2.4 1.2-2.46-.03-.01-2.3-.88-2.32-3.5zM14.2 6.13c.6-.73 1.01-1.75.9-2.76-.87.04-1.92.58-2.54 1.3-.56.64-1.05 1.67-.92 2.66.97.08 1.96-.49 2.56-1.2z";

/// GitHub sets no rules for a button: the neutral one's mark.
const GITHUB_MARK: &str = r##"<svg viewBox="0 0 24 24" aria-hidden="true" fill="currentColor"><path d="M12 .5a11.5 11.5 0 0 0-3.64 22.41c.58.1.79-.25.79-.56v-2c-3.2.7-3.88-1.37-3.88-1.37-.52-1.33-1.28-1.69-1.28-1.69-1.05-.71.08-.7.08-.7 1.16.08 1.77 1.19 1.77 1.19 1.03 1.77 2.7 1.26 3.36.96.1-.75.4-1.26.73-1.55-2.55-.29-5.24-1.28-5.24-5.68 0-1.26.45-2.28 1.19-3.09-.12-.29-.52-1.46.11-3.04 0 0 .97-.31 3.17 1.18a10.9 10.9 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.63 1.58.23 2.75.11 3.04.74.81 1.19 1.83 1.19 3.09 0 4.41-2.69 5.38-5.26 5.67.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 12 .5z"/></svg>"##;

/// Discord's white symbol, as it ships it (`Discord-Symbol-White.svg`).
const DISCORD_SYMBOL: &str = r##"<svg class="bd-sign-in__discord-symbol" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 126.644 96" width="23.75" height="18" aria-hidden="true"><path fill="#fff" d="M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z"/></svg>"##;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn reads_the_setting_in_the_screens_order() {
        let all = Provider::parse(Some("google, apple,DISCORD"));
        assert_eq!(all, [Provider::Apple, Provider::Google, Provider::Discord]);
        assert_eq!(Provider::parse(Some("github myspace")), [Provider::Github]);
        for off in [
            None,
            Some(""),
            Some("none"),
            Some(" , "),
            Some("vercel,slack"),
        ] {
            assert!(Provider::parse(off).is_empty());
        }
    }

    #[test]
    fn checks_each_box() {
        let ok = |field, value: &str| problem(field, value, Step::CreateAccount).is_none();
        assert!(ok(Field::Email, " a@b.co "));
        assert!(!ok(Field::Email, "a@b") && !ok(Field::Email, "") && !ok(Field::Email, "a b@c.co"));
        assert!(ok(Field::Password, "0123456789") && !ok(Field::Password, "012345678"));
        assert!(!ok(Field::NewPassword, &"x".repeat(257)));
        assert!(problem(Field::Password, "short", Step::SignIn).is_none());
        assert!(
            ok(Field::Code, "123456")
                && !ok(Field::Code, "12345a")
                && !ok(Field::Code, "１２３４５６")
        );
        assert!(!ok(Field::FirstName, &"x".repeat(101)));
        let shown = [Field::Email, Field::Password];
        assert_eq!(field_for("weak_password", &shown), Some(Field::Password));
        assert_eq!(field_for("invalid_code", &shown), None);
    }

    #[test]
    fn colors_stay_readable() {
        assert_eq!(palette(None, Some("#123456")), "");
        assert_eq!(palette(Some("red;x:y"), None), "");
        let style = palette(Some("#FC0"), None);
        assert!(style.contains("--bd-sign-in-accent:#ffcc00;--bd-sign-in-on-accent:#111827"));
        let read = |name: &str| {
            let start = format!("--bd-sign-in-{name}:");
            let value = style.split(';').find_map(|v| v.strip_prefix(&start));
            color(value).unwrap_or(WHITE)
        };
        assert!(contrast(read("link"), WHITE) >= 4.5);
        assert!(contrast(read("link-dark"), DARK_PAGE) >= 4.5);
        assert!(contrast(read("ring-light"), WHITE) >= 3.0);
    }

    fn css() -> String {
        std::fs::read_to_string("Public/bd-sign-in.css").unwrap_or_default()
    }

    /// Each brand has rules for its button. These pin the parts that are easy
    /// to break by hand.
    #[test]
    fn provider_buttons_follow_each_brand() {
        for provider in Provider::ALL {
            let button = provider_button(provider, "/go?a=1&b=2").into_string();
            let name = provider.name();
            assert!(button.starts_with(&format!(
                r#"<a class="bd-sign-in__provider bd-sign-in__provider--{name}" href="/go?a=1&amp;b=2">"#
            )));
            let title = format!(r#"title">{}</span></a>"#, provider.title());
            assert!(button.ends_with(&title));
        }
        let google = provider_logo(Provider::Google).into_string();
        assert!(!google.contains("<svg"));
        for name in ["light", "dark"] {
            for scale in ["", "-2x", "-3x"] {
                let file = format!("/brand/google-g-{name}{scale}.png");
                assert!(google.contains(&file));
                assert!(std::path::Path::new(&format!("Public{file}")).exists());
            }
        }
        let discord = provider_logo(Provider::Discord).into_string();
        assert!(discord.contains(r#"viewBox="0 0 126.644 96""#));
        assert!(discord.contains(r#"d="M81.15,0c-1.2376,2.1973"#));
        let apple = provider_logo(Provider::Apple).into_string();
        assert!(apple.contains(r##"fill="#fff""##) && apple.contains(r##"fill="#000""##));
        let css = css();
        for rule in [
            "--bd-sign-in-provider-height:44px",
            "border:1px solid #747775;color:#1f1f1f;font:500 14px/20px \"Google Sans\",Roboto,",
            "background:#131314",
            "border-color:#8e918f;color:#e3e3e3",
            ".bd-sign-in__provider--google{gap:10px;padding:0 12px;",
            "calc(var(--bd-sign-in-provider-height)*.43)",
            ".bd-sign-in__provider--discord,.bd-sign-in__provider--discord:hover{background:#5865f2}",
            "width:auto;height:18px",
        ] {
            assert!(css.contains(rule), "bd-sign-in.css has no {rule}");
        }
    }
}
