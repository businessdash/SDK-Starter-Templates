//! Reads from BD, kept for a while and dropped by tag.
//!
//! Tags are why this isn't a plain timed cache: publishing a post drops
//! `bd:blog` and leaves the shop alone.

use std::any::Any;
use std::collections::HashMap;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use super::client::BdError;
use crate::util::lock;

/// Filters and page numbers are part of a key, so a crawler can make any
/// number of them. Past this, the ones closest to expiring go.
const MAX_ENTRIES: usize = 1000;

struct Entry {
    value: Arc<dyn Any + Send + Sync>,
    tags: Vec<String>,
    expires: Instant,
}

pub struct BdCache {
    entries: Mutex<HashMap<String, Entry>>,
    ttl: Duration,
}

impl BdCache {
    pub fn new(ttl: Duration) -> Self {
        BdCache {
            entries: Mutex::new(HashMap::new()),
            ttl,
        }
    }

    /// The kept value, or what `load` brings.
    ///
    /// Only a success is kept: a failed read must not stay for the whole time.
    /// The error is the caller's to turn into local content.
    pub async fn try_fetch<T, F>(&self, key: &str, tags: &[&str], load: F) -> Result<T, BdError>
    where
        T: Clone + Send + Sync + 'static,
        F: Future<Output = Result<T, BdError>>,
    {
        if let Some(value) = self.kept(key) {
            return Ok(value);
        }
        let value = load.await?;
        let mut entries = lock(&self.entries);
        if entries.len() >= MAX_ENTRIES {
            let now = Instant::now();
            entries.retain(|_, e| e.expires > now);
        }
        if entries.len() >= MAX_ENTRIES
            && let Some(oldest) = entries
                .iter()
                .min_by_key(|(_, e)| e.expires)
                .map(|(key, _)| key.clone())
        {
            entries.remove(&oldest);
        }
        entries.insert(
            key.to_owned(),
            Entry {
                value: Arc::new(value.clone()),
                tags: tags.iter().map(|t| (*t).to_owned()).collect(),
                expires: Instant::now() + self.ttl,
            },
        );
        Ok(value)
    }

    /// As `try_fetch`, with `fallback` when BD can't answer, so the page still
    /// draws.
    pub async fn fetch<T, F>(&self, key: &str, tags: &[&str], fallback: T, load: F) -> T
    where
        T: Clone + Send + Sync + 'static,
        F: Future<Output = Result<T, BdError>>,
    {
        match self.try_fetch(key, tags, load).await {
            Ok(value) => value,
            Err(BdError::NotConfigured) => fallback,
            Err(error) => {
                eprintln!("{key}: {error}");
                fallback
            }
        }
    }

    fn kept<T: Clone + 'static>(&self, key: &str) -> Option<T> {
        let entries = lock(&self.entries);
        let entry = entries.get(key).filter(|e| e.expires > Instant::now())?;
        entry.value.downcast_ref::<T>().cloned()
    }

    /// Drop everything carrying any of these tags, and say how many went.
    pub fn purge(&self, tags: &[String]) -> usize {
        let mut entries = lock(&self.entries);
        let before = entries.len();
        entries.retain(|_, e| !e.tags.iter().any(|t| tags.contains(t)));
        before - entries.len()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn failed() -> Result<i32, BdError> {
        Err(BdError::Unreachable("down".to_owned()))
    }

    #[tokio::test]
    async fn keeps_successes_and_drops_by_tag() {
        let cache = BdCache::new(Duration::from_secs(60));
        assert_eq!(
            cache.fetch("a", &["bd:blog"], 0, async { failed() }).await,
            0
        );
        assert_eq!(cache.fetch("a", &["bd:blog"], 0, async { Ok(1) }).await, 1);
        assert_eq!(cache.fetch("b", &["bd:shop"], 0, async { Ok(2) }).await, 2);
        assert_eq!(
            cache.fetch("a", &["bd:blog"], 0, async { failed() }).await,
            1
        );
        assert_eq!(cache.purge(&["bd:blog".to_owned()]), 1);
        assert_eq!(
            cache.fetch("a", &["bd:blog"], 0, async { failed() }).await,
            0
        );
        assert_eq!(
            cache.fetch("b", &["bd:shop"], 0, async { failed() }).await,
            2
        );
    }

    #[tokio::test]
    async fn expires_and_stays_bounded() {
        let cache = BdCache::new(Duration::ZERO);
        assert_eq!(cache.fetch("a", &[], 0, async { Ok(1) }).await, 1);
        assert_eq!(cache.fetch("a", &[], 0, async { Ok(2) }).await, 2);
        let cache = BdCache::new(Duration::from_secs(60));
        for i in 0..MAX_ENTRIES + 20 {
            cache.fetch(&i.to_string(), &[], 0, async { Ok(1) }).await;
        }
        assert_eq!(lock(&cache.entries).len(), MAX_ENTRIES);
    }
}
