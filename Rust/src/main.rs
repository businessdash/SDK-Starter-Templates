//! Runs the site: `cargo run`, then http://localhost:8080.

#![forbid(unsafe_code)]

use std::error::Error;
use std::net::SocketAddr;

use bd_starter::app::{Config, Site, router};

#[tokio::main]
async fn main() -> Result<(), Box<dyn Error>> {
    // A missing .env is fine: a host sets these itself.
    let _ = dotenvy::dotenv();
    let site = Site::new(Config::from_env());
    if site.bd.is_none() {
        println!("BD isn't connected (BD_SITE_ID and BD_API_KEY): pages show local content.");
    }
    let port = std::env::var("PORT")
        .ok()
        .and_then(|p| p.parse().ok())
        .unwrap_or(8080);
    let address = SocketAddr::from(([0, 0, 0, 0], port));
    let listener = tokio::net::TcpListener::bind(address)
        .await
        .map_err(|e| format!("Port {port} can't be opened: {e}"))?;
    println!("Listening on http://localhost:{port}");
    axum::serve(listener, router(site))
        .with_graceful_shutdown(stopped())
        .await?;
    Ok(())
}

/// Ctrl-C, or the signal a host sends before it stops a container.
async fn stopped() {
    let interrupt = tokio::signal::ctrl_c();
    #[cfg(unix)]
    {
        use tokio::signal::unix::{SignalKind, signal};
        if let Ok(mut terminate) = signal(SignalKind::terminate()) {
            tokio::select! {
                _ = interrupt => {}
                _ = terminate.recv() => {}
            }
            return;
        }
    }
    let _ = interrupt.await;
}
