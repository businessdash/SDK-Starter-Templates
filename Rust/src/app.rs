//! What every request shares, and the routes.

use std::env;
use std::sync::Arc;
use std::time::Duration;

use axum::Router;
use axum::extract::DefaultBodyLimit;
use axum::middleware;
use axum::routing::{get, post};
use tower_http::services::ServeDir;

use crate::bd::cache::BdCache;
use crate::bd::client::{BdClient, BdError};
use crate::bd::sign_in::Provider;
use crate::pages::{
    access, account, blog, booking, cart, chat, forms, give, home, plans, quiz, reviews, seo,
    sign_in, store, updates, webhook,
};
use crate::util::filled;
use crate::web;

/// The settings in `.env` (see `.env.example`).
#[derive(Clone, Default)]
pub struct Config {
    pub host: String,
    pub site_id: Option<String>,
    pub api_key: Option<String>,
    pub revalidation_secret: Option<String>,
    /// This site's own address.
    pub origin: String,
    pub cache_ttl: Duration,
    pub contact_form: Option<String>,
    pub quiz: Option<String>,
    pub oauth_providers: Vec<Provider>,
    /// BD has no switch of its own for the chat on this site.
    pub chat_off: bool,
}

impl Config {
    pub fn from_env() -> Self {
        let read = |name: &str| filled(env::var(name).ok().as_deref());
        let address = |name: &str, default: &str| {
            let value = read(name).unwrap_or_else(|| default.to_owned());
            value.trim_end_matches('/').to_owned()
        };
        let seconds = read("BD_CACHE_TTL").and_then(|v| v.parse().ok());
        Config {
            host: address("BD_HOST", "https://businessdash.us"),
            site_id: read("BD_SITE_ID"),
            api_key: read("BD_API_KEY"),
            revalidation_secret: read("BD_REVALIDATION_SECRET"),
            origin: address("BD_SITE_ORIGIN", "http://localhost:8080"),
            cache_ttl: Duration::from_secs(seconds.unwrap_or(300)),
            contact_form: read("BD_CONTACT_FORM"),
            quiz: read("BD_QUIZ"),
            oauth_providers: Provider::parse(read("BD_OAUTH_PROVIDERS").as_deref()),
            chat_off: read("BD_CHAT").is_some_and(|v| v.eq_ignore_ascii_case("off")),
        }
    }
}

pub struct Site {
    pub config: Config,
    /// Nothing until both BD_SITE_ID and BD_API_KEY are set. That's a state
    /// the site supports: every page then shows its own local content.
    pub bd: Option<BdClient>,
    pub cache: BdCache,
    pub sign_in_options: sign_in::OptionsCache,
    pub forms: forms::FormStore,
    pub quizzes: quiz::QuizStore,
}

pub type App = Arc<Site>;

impl Site {
    pub fn new(config: Config) -> App {
        let bd = match (&config.site_id, &config.api_key) {
            (Some(site), Some(key)) => Some(BdClient::new(&config.host, site, key, &config.origin)),
            _ => None,
        };
        Arc::new(Site {
            bd,
            cache: BdCache::new(config.cache_ttl),
            sign_in_options: sign_in::OptionsCache::default(),
            forms: forms::FormStore::default(),
            quizzes: quiz::QuizStore::default(),
            config,
        })
    }

    /// The client, for calls inside a cached read, where an error means "use
    /// the local content".
    pub fn bd(&self) -> Result<&BdClient, BdError> {
        self.bd.as_ref().ok_or(BdError::NotConfigured)
    }
}

const KB: usize = 1024;
const MB: usize = 1024 * KB;

pub fn router(app: App) -> Router {
    let limit = DefaultBodyLimit::max;
    let paid = |plan| middleware::from_fn_with_state((app.clone(), plan), plans::paywall);
    Router::new()
        // Pages
        .route("/", get(home::home))
        .route("/subscriptions", get(plans::page))
        .route(
            "/subscriptions/{id}/checkout",
            post(plans::checkout).layer(limit(4 * KB)),
        )
        // For paying customers only. `paid(None)` lets in any plan; name one
        // with `paid(Some("pro"))` (a plan's key or id).
        .route("/members", get(plans::members).layer(paid(None)))
        .route("/todos", get(home::todos))
        // One template, a page per town and trade, written in the dashboard.
        .route("/services", get(home::services))
        .route("/services/{service}/{area}", get(home::service_area))
        .route("/blog", get(blog::index))
        .route("/blog/{slug}", get(blog::show))
        .route("/blog/{slug}/like", post(blog::like).layer(limit(4 * KB)))
        .route(
            "/blog/{slug}/comment",
            post(blog::comment).layer(limit(64 * KB)),
        )
        .route("/reviews", get(reviews::page))
        .route("/reviews/write", post(reviews::write).layer(limit(64 * KB)))
        // Google Business Profile posts, from the home page's bundle.
        .route("/updates", get(updates::page))
        // Store
        .route("/store", get(store::index))
        .route("/store/wishlist", get(store::wishlist))
        .route("/store/compare", get(store::compare))
        .route("/store/order", get(store::order))
        .route("/store/{id}", get(store::show))
        .route(
            "/api/bd/cart/add",
            post(cart::add_json).layer(limit(16 * KB)),
        )
        .route("/cart", get(cart::show))
        .route("/cart/items", post(cart::add).layer(limit(16 * KB)))
        .route("/cart/clear", post(cart::clear))
        .route("/cart/checkout", post(cart::checkout))
        // Customer account
        .route("/my-account", get(account::page))
        .route("/my-account/plan", post(account::plan).layer(limit(4 * KB)))
        .route(
            "/my-account/review",
            post(account::review).layer(limit(64 * KB)),
        )
        .route(
            "/my-account/sign-in",
            post(sign_in::submit).layer(limit(64 * KB)),
        )
        .route(
            "/my-account/sign-in/check",
            post(sign_in::check).layer(limit(64 * KB)),
        )
        .route(
            "/api/bd-auth/customer/{*step}",
            get(account::customer)
                .post(account::customer)
                .layer(limit(64 * KB)),
        )
        .route(
            "/api/bd-auth/sign-out",
            get(account::sign_out).post(account::sign_out),
        )
        .route(
            "/api/bd-auth/delete-account",
            get(account::delete_account).post(account::delete_account),
        )
        // Beta sign-up and the business's logos as JSON, for the SDK's
        // createBetaSignup and <bd-logo>. Pages here use `bd.access()` and
        // `layout::logo`.
        .route(
            "/api/bd-auth/access/{program}",
            get(access::show).post(access::apply).layer(limit(16 * KB)),
        )
        .route("/api/bd-auth/branding", get(access::branding))
        // Forms and quizzes
        .route(
            "/forms/{slug}",
            get(forms::page).post(forms::post).layer(limit(32 * MB)),
        )
        .route("/quiz", get(quiz::home))
        .route(
            "/quiz/{slug}",
            get(quiz::practice)
                .post(quiz::post_practice)
                .layer(limit(MB)),
        )
        .route(
            "/quiz-invite/{token}",
            get(quiz::invitation)
                .post(quiz::post_invitation)
                .layer(limit(MB)),
        )
        .route("/quiz-timer/{run}", get(quiz::timer))
        // Giving
        .route(
            "/give",
            get(give::page).post(give::post).layer(limit(16 * KB)),
        )
        .route("/give/fee", post(give::fee).layer(limit(16 * KB)))
        .route("/give/thanks", get(give::thanks))
        .route("/give/manage", get(give::manage))
        .route(
            "/give/manage/link",
            post(give::send_link).layer(limit(4 * KB)),
        )
        .route("/give/manage/forget", post(give::forget))
        .route(
            "/give/manage/{id}/{action}",
            post(give::change).layer(limit(4 * KB)),
        )
        // Booking
        .route("/book", get(booking::index))
        .route(
            "/book/{slug}",
            get(booking::pick).post(booking::book).layer(limit(64 * KB)),
        )
        .route("/booking", get(booking::show))
        .route(
            "/booking/reschedule",
            post(booking::reschedule).layer(limit(8 * KB)),
        )
        .route(
            "/booking/cancel",
            post(booking::cancel).layer(limit(8 * KB)),
        )
        // The path of the link in BD's booking emails.
        .route("/b/{token}", get(booking::link))
        // Chat
        .route(
            "/chat",
            get(chat::page).post(chat::send).layer(limit(32 * KB)),
        )
        .route("/chat/panel", get(chat::panel))
        .route("/chat/messages", get(chat::messages))
        .route("/chat/human", post(chat::human).layer(limit(4 * KB)))
        .route("/chat/new", post(chat::start_over))
        .route("/sitemap.xml", get(seo::sitemap))
        .route("/robots.txt", get(seo::robots))
        .route("/llms.txt", get(seo::llms))
        // The logos, read before a page is drawn.
        .layer(middleware::from_fn_with_state(
            app.clone(),
            web::with_branding,
        ))
        // Every form post above acts with the visitor's cookies.
        .layer(middleware::from_fn_with_state(app.clone(), web::same_site))
        // Signed by BD instead (HMAC over the raw body), so it's outside.
        .route(
            "/api/bd/revalidate",
            post(webhook::handle).layer(limit(256 * KB)),
        )
        .fallback_service(
            ServeDir::new("Public").fallback(
                get(home::not_found)
                    .layer(middleware::from_fn_with_state(
                        app.clone(),
                        web::with_branding,
                    ))
                    .with_state(app.clone()),
            ),
        )
        .with_state(app)
}
