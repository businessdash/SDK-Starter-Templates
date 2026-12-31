//! Giving, and a donor's monthly gifts.
#![allow(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::panic,
    clippy::indexing_slicing
)]

mod stub;

use serde_json::{Value, json};
use stub::{Bd, Browser, Call, KEY};

const HOSTILE: &str = "<script>alert(1)</script>\"'";
const TAX: &str = "Gerus is not a registered 501(c)(3) charity, so this gift isn't tax-deductible.";

fn page() -> Value {
    json!({
        "orgName": "Gerus", "title": "Give to Gerus", "appeal": "Every bit helps.",
        "presetAmountsCents": [2500, 5000], "monthlyPresetAmountsCents": [1000, 2000],
        "allowOneTime": true, "allowMonthly": true, "defaultFrequency": "one_time",
        "minAmountCents": 500, "maxAmountCents": 1_000_000, "currency": "usd",
        "offerCoverFees": true, "coverFee": { "rateBps": 290, "fixedCents": 30 },
        "thankYouMessage": "You're wonderful", "thankYouHtml": null, "offerEmailUpdates": true,
        "isTaxDeductible": false, "taxStatement": TAX, "unavailable": null, "hostedUrl": null,
    })
}

fn gift(id: &str, status: &str) -> Value {
    json!({
        "id": id, "status": status, "amountCents": 2500, "coveredFeeCents": 106,
        "totalAmountCents": 2606, "currency": "usd", "nextGiftAt": "2027-02-15T10:00:00.000Z",
        "pause": null, "startedAt": "2026-01-15T10:00:00.000Z", "endedAt": null,
    })
}

/// BD with this giving page; `more` answers everything else first.
async fn bd(
    page: Value,
    more: impl Fn(&Call) -> Option<(u16, Value)> + Send + Sync + 'static,
) -> Bd {
    Bd::start(move |call| {
        more(call).unwrap_or_else(|| match call.path.as_str() {
            "donations" => (200, page.clone()),
            "donations/checkout" => (
                200,
                json!({
                    "url": "https://checkout.stripe.example/c/1", "totalAmountCents": 1
                }),
            ),
            _ => (404, json!({ "error": "not_found" })),
        })
    })
    .await
}

const DONOR: [(&str, &str); 2] = [("name", " Ada "), ("email", "ada@example.com")];

#[tokio::test]
async fn the_page_shows_the_dashboards_settings() {
    let bd = bd(page(), |_| None).await;
    let shown = bd.browser().get("/give").await;
    shown
        .has("Give to Gerus")
        .has("Every bit helps.")
        // Escaped, and otherwise word for word.
        .has(TAX)
        .has("$25.00")
        .has("$20.00")
        .has("From $5.00 to $10,000.00")
        // ceil(2530 * 10000 / 9710) - 2500
        .has("Adds $1.06 to $25.00: $26.06 in all.")
        .radios_have_ids()
        .lacks(KEY);
    assert_eq!(shown.value("frequency").as_deref(), Some("one_time"));
    assert_eq!(shown.value("preset").as_deref(), Some("2500"));
    assert_eq!(shown.value("updates"), None, "never ticked for them");
}

#[tokio::test]
async fn a_gift_goes_to_stripe() {
    let bd = bd(page(), |_| None).await;
    let browser = bd.browser();
    let shown = browser.get("/give").await;
    let sent = browser.fill("/give", &shown, &DONOR).await;
    assert_eq!(
        (sent.status, sent.header("location")),
        (303, "https://checkout.stripe.example/c/1")
    );
    assert_eq!(
        bd.calls_to("POST donations/checkout")[0].body,
        json!({
            "amountCents": 2500, "frequency": "one_time", "coverFees": false,
            "donor": { "name": "Ada", "email": "ada@example.com" }, "emailUpdates": false,
            "successUrl": "https://shop.example/give/thanks?gift=one_time",
            "cancelUrl": "https://shop.example/give",
        })
    );
    // Monthly, a typed amount over the button, a note and the emails.
    let set = [
        DONOR[0],
        DONOR[1],
        ("frequency", "monthly"),
        ("custom", "$1,000.50"),
        ("message", "Keep it up"),
        ("updates", "on"),
    ];
    browser.fill("/give", &shown, &set).await;
    let body = &bd.calls_to("POST donations/checkout")[1].body;
    assert_eq!(
        (&body["amountCents"], &body["frequency"]),
        (&json!(100_050), &json!("monthly"))
    );
    assert_eq!(
        (&body["message"], &body["emailUpdates"]),
        (&json!("Keep it up"), &json!(true))
    );
    // The monthly button counts only for a monthly gift.
    let set = [
        DONOR[0],
        DONOR[1],
        ("frequency", "monthly"),
        ("preset_monthly", "2000"),
    ];
    browser.fill("/give", &shown, &set).await;
    assert_eq!(
        bd.calls_to("POST donations/checkout")[2].body["amountCents"],
        2000
    );
}

/// The cents a donor pays are always the cents they saw.
#[tokio::test]
async fn a_fee_is_paid_only_after_its_shown() {
    let bd = bd(page(), |_| None).await;
    let browser = bd.browser();
    let shown = browser.get("/give").await;
    let set = [DONOR[0], DONOR[1], ("cover_fees", "on"), ("preset", "5000")];
    // The page still showed the fee on $25: without JavaScript it can't follow.
    let asked = browser.fill("/give", &shown, &set).await;
    asked
        .has("comes to $51.81")
        .has("Adds $1.81 to $50.00: $51.81 in all.");
    assert_eq!(asked.value("fee_shown").as_deref(), Some("181"));
    assert!(bd.calls_to("POST donations/checkout").is_empty());
    let sent = browser.fill("/give", &asked, &[]).await;
    assert_eq!(sent.status, 303, "{}", sent.body);
    let body = &bd.calls_to("POST donations/checkout")[0].body;
    assert_eq!(
        (&body["amountCents"], &body["coverFees"]),
        (&json!(5000), &json!(true))
    );

    // With JavaScript the cents follow.
    let fee = browser
        .post("/give/fee", &[("frequency", "one_time"), ("custom", "100")])
        .await;
    fee.has("Adds $3.30 to $100.00: $103.30 in all.")
        .lacks("<html");
    let none = browser.post("/give/fee", &[("custom", HOSTILE)]).await;
    none.lacks("Adds").lacks("script");
}

#[tokio::test]
async fn what_bd_would_refuse_is_said_here() {
    let bd = bd(page(), |_| None).await;
    let browser = bd.browser();
    let shown = browser.get("/give").await;
    let cases = [
        (("custom", "4.99"), "The smallest gift is $5.00."),
        (
            ("custom", "10000.01"),
            "The largest gift here is $10,000.00.",
        ),
        (("custom", "abc"), "Choose an amount"),
        (("custom", "-20"), "Choose an amount"),
        (("name", "  "), "Add your name"),
        (("email", "nobody"), "Add an email address"),
        (("message", &"x".repeat(501)), "500 characters"),
    ];
    for (change, said) in cases {
        let mut set = vec![DONOR[0], DONOR[1]];
        set.retain(|(name, _)| *name != change.0);
        set.push(change);
        let again = browser.fill("/give", &shown, &set).await;
        assert_eq!(again.status, 422, "{change:?}");
        again.has(said);
    }
    assert!(bd.calls_to("POST donations/checkout").is_empty());
    // What was typed stays, as text.
    let set = [
        ("name", HOSTILE),
        ("email", "x"),
        ("message", HOSTILE),
        ("custom", "\"><script>"),
    ];
    let again = browser.fill("/give", &shown, &set).await;
    again.lacks("<script>alert").lacks("\"><script>");
    assert_eq!(again.value("name").as_deref(), Some(HOSTILE));
}

#[tokio::test]
async fn no_form_when_gifts_cant_be_taken() {
    for why in ["disabled", "payments_not_ready"] {
        let mut closed = page();
        closed["unavailable"] = json!(why);
        let bd = bd(closed, |_| None).await;
        let browser = bd.browser();
        browser.get("/give").await.has("opens soon").lacks("<form");
        let set = [DONOR[0], DONOR[1], ("custom", "25")];
        let sent = browser.post("/give", &set).await;
        assert_eq!(sent.status, 409);
        assert!(bd.calls_to("POST donations/checkout").is_empty());
    }
    // One kind only: no question about it, and a post can't ask for the other.
    let mut monthly = page();
    monthly["allowOneTime"] = json!(false);
    let bd = bd(monthly, |_| None).await;
    let browser = bd.browser();
    browser
        .get("/give")
        .await
        .lacks("How often")
        .has("Each month");
    let set = [
        DONOR[0],
        DONOR[1],
        ("custom", "25"),
        ("frequency", "one_time"),
    ];
    browser.post("/give", &set).await;
    assert_eq!(
        bd.calls_to("POST donations/checkout")[0].body["frequency"],
        "monthly"
    );
}

#[tokio::test]
async fn a_checkout_that_fails_keeps_the_form() {
    let answers = [
        (
            400,
            json!({ "error": "return_url_not_verified", "message": "Not your domain <b>" }),
            422,
            "Not your domain &lt;b&gt;",
        ),
        (
            409,
            json!({ "error": "donations_unavailable", "message": "x" }),
            409,
            "opens soon",
        ),
        (
            502,
            json!({ "error": "checkout_failed", "message": "x" }),
            502,
            "Nothing was charged",
        ),
        (
            403,
            json!({ "message": "missing donations:give" }),
            502,
            "Nothing was charged",
        ),
        // Never somewhere that isn't a secure page.
        (
            200,
            json!({ "url": "javascript:alert(1)", "totalAmountCents": 1 }),
            502,
            "Nothing was charged",
        ),
    ];
    for (status, body, want, said) in answers {
        let bd = bd(page(), move |call| {
            (call.path == "donations/checkout").then(|| (status, body.clone()))
        })
        .await;
        let browser = bd.browser();
        let shown = browser.get("/give").await;
        let sent = browser.fill("/give", &shown, &DONOR).await;
        assert_eq!(sent.status, want, "{status}");
        sent.has(said).lacks("missing donations:give");
        assert_eq!(sent.header("location"), "");
    }
}

#[tokio::test]
async fn words_from_bd_are_text() {
    let mut odd = page();
    for key in [
        "orgName",
        "title",
        "appeal",
        "taxStatement",
        "currency",
        "thankYouMessage",
    ] {
        odd[key] = json!(HOSTILE);
    }
    odd["thankYouHtml"] =
        json!("<b>Thanks</b><img src=x onerror=alert(1)><script>alert(1)</script>");
    let bad = json!({ "id": "a/../b?x\"<script>", "status": HOSTILE, "currency": HOSTILE, "amountCents": 5 });
    let bd = bd(odd, move |call| {
        (call.path == "donations/recurring").then(|| (200, json!({ "gifts": [bad] })))
    })
    .await;
    let mut browser = bd.browser();
    browser.cookie = "bd_donor=tok".to_owned();
    for path in ["/give", "/give/thanks", "/give/manage"] {
        let shown = browser.get(path).await;
        shown
            .lacks("<script>alert")
            .lacks("onerror=")
            .lacks("\"<script>");
        shown.has("&lt;script&gt;");
    }
    browser.get("/give/thanks").await.has("<b>Thanks</b>");
    let manage = browser.get("/give/manage").await;
    manage.has("/give/manage/a%2F..%2Fb%3Fx%22%3Cscript%3E/end");
}

#[tokio::test]
async fn thanks() {
    let bd = bd(page(), |_| None).await;
    let browser = bd.browser();
    let once = browser.get("/give/thanks?gift=one_time").await;
    once.has("You're wonderful").lacks("/give/manage");
    browser
        .get("/give/thanks?gift=monthly")
        .await
        .has("/give/manage");
}

fn donor_of(call: &Call) -> (Option<&str>, Option<&str>) {
    (call.header("x-bd-donor-token"), call.header("x-bd-session"))
}

/// The emailed link's token leaves the address at once.
#[tokio::test]
async fn the_emailed_link_becomes_a_cookie() {
    let bd = bd(page(), |call| {
        (call.path == "donations/recurring")
            .then(|| (200, json!({ "gifts": [gift("g1", "active")] })))
    })
    .await;
    let mut browser = bd.browser();
    let opened = browser.get("/give/manage?bd_donor_token=abc.def").await;
    assert_eq!(
        (opened.status, opened.header("location")),
        (303, "/give/manage")
    );
    let cookie = opened.cookies()[0];
    assert!(
        cookie.starts_with("bd_donor=abc.def; Path=/give/manage; "),
        "{cookie}"
    );
    assert!(cookie.contains("HttpOnly; SameSite=Lax"));
    browser.cookie = "bd_donor=abc.def".to_owned();
    let shown = browser.get("/give/manage").await;
    shown
        .has("$26.06 a month")
        .has("Next gift: February 15, 2027")
        .has("/give/manage/g1/pause")
        .lacks("abc.def");
    let list = bd.calls_to("GET donations/recurring");
    assert_eq!(donor_of(&list[0]), (Some("abc.def"), None));
    let gone = browser.post("/give/manage/forget", &[]).await;
    assert!(gone.cookies()[0].starts_with("bd_donor=; Path=/give/manage; Max-Age=0"));
    // One a cookie can't hold is no cookie, and no header of its own.
    let odd = browser
        .get("/give/manage?bd_donor_token=a%3B%20Path%3D/%0D%0Ax")
        .await;
    assert!(odd.cookies().is_empty());
}

#[tokio::test]
async fn a_monthly_gift_changes() {
    let bd = bd(page(), |call| {
        let answer = match call.path.as_str() {
            "donations/recurring" => json!({ "gifts": [gift("g1", "active")] }),
            path if path.starts_with("donations/recurring/g1/") => gift("g1", "active"),
            _ => return None,
        };
        Some((200, answer))
    })
    .await;
    let mut browser = bd.browser();
    browser.cookie = "bd_donor=tok".to_owned();
    let cases = [
        ("pause", vec![("months", "2")], json!({ "months": 2 })),
        // The null has to be sent: BD refuses a pause that leaves it out.
        ("pause", vec![("months", "open")], json!({ "months": null })),
        ("resume", vec![], json!({})),
        (
            "amount",
            vec![("amount", "50.50"), ("cover_fees", "on")],
            json!({ "amountCents": 5050, "coverFees": true }),
        ),
        ("end", vec![], json!({})),
    ];
    for (action, form, sent) in cases {
        let done = browser
            .post(&format!("/give/manage/g1/{action}"), &form)
            .await;
        assert_eq!(
            done.header("location"),
            format!("/give/manage?done={action}")
        );
        let call = bd.calls().pop().unwrap();
        assert!(
            call.is(&format!("POST donations/recurring/g1/{action}")),
            "{call:?}"
        );
        assert_eq!(
            (call.body.clone(), donor_of(&call)),
            (sent, (Some("tok"), None))
        );
        browser
            .get(done.header("location"))
            .await
            .has("role=\"status\"");
    }
    let before = bd.calls().iter().filter(|c| c.method == "POST").count();
    for (path, form, status) in [
        ("/give/manage/g1/pause", ("months", "12"), 422),
        ("/give/manage/g1/amount", ("amount", "lots"), 422),
        ("/give/manage/g1/refund", ("a", "b"), 404),
    ] {
        assert_eq!(browser.post(path, &[form]).await.status, status, "{path}");
    }
    assert_eq!(
        bd.calls().iter().filter(|c| c.method == "POST").count(),
        before
    );
}

#[tokio::test]
async fn each_state_of_a_gift() {
    let mut paused = gift("p", "paused");
    paused["pause"] =
        json!({ "since": "2026-11-24T08:00:00.000Z", "resumesOn": "2027-03-01T10:00:00.000Z" });
    let mut open = gift("o", "paused");
    open["pause"] = json!({ "since": "2026-11-24T08:00:00.000Z", "resumesOn": null });
    let mut ended = gift("e", "ended");
    ended["endedAt"] = json!("2026-12-01T10:00:00.000Z");
    let gifts = json!({ "gifts": [paused, open, gift("d", "past_due"), ended] });
    let bd = bd(page(), move |call| {
        (call.path == "donations/recurring").then(|| (200, gifts.clone()))
    })
    .await;
    let mut browser = bd.browser();
    browser.cookie = "bd_donor=tok".to_owned();
    browser
        .get("/give/manage")
        .await
        .has("It restarts on March 1, 2027.")
        .has("Paused until you restart it.")
        .has("/give/manage/p/resume")
        .has("didn't go through")
        .lacks("/give/manage/d/pause")
        .has("/give/manage/d/end")
        .has("Ended December 1, 2026")
        .lacks("/give/manage/e/");
}

#[tokio::test]
async fn an_expired_link_asks_for_a_new_one() {
    let bd = bd(page(), |call| {
        if call.path == "donations/recurring/manage-link" {
            return Some((200, json!({ "sent": true })));
        }
        let expired = json!({ "error": "link_expired", "message": "This link has expired. Ask for a new one." });
        let unproven = json!({ "error": "email_unverified", "message": "Confirm your email address first." });
        call.path.starts_with("donations/recurring").then(|| match call.header("x-bd-session") {
            Some("good") => (200, json!({ "gifts": [] })),
            Some(_) => (403, unproven),
            None => (401, expired),
        })
    })
    .await;
    let mut browser = bd.browser();
    browser.get("/give/manage").await.has("Email me a link");
    assert!(bd.calls().is_empty(), "nobody to ask about");
    browser.cookie = "bd_donor=old".to_owned();
    let expired = browser.get("/give/manage").await;
    expired.has("This link has expired").has("Email me a link");
    assert!(expired.cookies()[0].starts_with("bd_donor=; "));
    let late = browser.post("/give/manage/g1/end", &[]).await;
    assert_eq!(late.status, 401);
    late.has("This link has expired");
    // A sign-in still does when the link has run out.
    browser.cookie = "bd_donor=old; bd_session=good".to_owned();
    browser
        .get("/give/manage")
        .await
        .has("no monthly gift under this email");
    browser.cookie = "bd_session=new".to_owned();
    browser
        .get("/give/manage")
        .await
        .has("Confirm your email address first");

    browser.cookie.clear();
    let sent = browser
        .post("/give/manage/link", &[("email", " ada@example.com ")])
        .await;
    assert_eq!(sent.header("location"), "/give/manage?done=link");
    browser
        .get("/give/manage?done=link")
        .await
        .has("If that address has a monthly gift");
    assert_eq!(
        bd.calls_to("POST donations/recurring/manage-link")[0].body,
        json!({ "email": "ada@example.com", "manageUrl": "https://shop.example/give/manage" })
    );
    assert_eq!(
        browser
            .post("/give/manage/link", &[("email", "x")])
            .await
            .status,
        422
    );
}

#[tokio::test]
async fn too_much_is_not_read() {
    let bd = bd(page(), |_| None).await;
    let browser: Browser = bd.browser();
    let sent = browser
        .post("/give", &[("name", &"x".repeat(20_000)), ("custom", "25")])
        .await;
    assert_eq!(sent.status, 422);
    assert!(bd.calls_to("POST donations/checkout").is_empty());
}
