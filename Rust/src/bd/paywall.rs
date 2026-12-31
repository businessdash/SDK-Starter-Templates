//! Whether a customer may see something kept for paying ones.
//!
//! BusinessDash decides, and a yes is kept in this process's memory for five
//! minutes so pages don't ask every time. A no never is: someone who has just
//! paid gets in on their next page, without signing out.

use std::collections::HashMap;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use serde_json::Value;
use sha2::{Digest, Sha256};
use tokio::sync::OnceCell;

use super::client::{BdClient, BdError};
use crate::util::lock;

const KEEP: Duration = Duration::from_secs(5 * 60);
const MOST_KEPT: usize = 5_000;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum PaywallAccess {
    /// In, by a plan, something bought once, or working here.
    Plan,
    Unlock,
    Staff,
    /// Nobody is signed in.
    SignIn,
    /// Signed in, without it.
    Upgrade,
    /// BusinessDash couldn't say. Closed.
    Unavailable,
}

impl PaywallAccess {
    pub fn allowed(self) -> bool {
        matches!(
            self,
            PaywallAccess::Plan | PaywallAccess::Unlock | PaywallAccess::Staff
        )
    }

    /// Anything unexpected stays closed.
    fn from_answer(answer: Result<Value, BdError>) -> Self {
        match answer {
            Ok(answer) => match answer.get("allowed").and_then(Value::as_bool) {
                Some(true) => match answer.get("reason").and_then(Value::as_str) {
                    Some("unlock") => PaywallAccess::Unlock,
                    Some("staff") => PaywallAccess::Staff,
                    _ => PaywallAccess::Plan,
                },
                Some(false) => PaywallAccess::Upgrade,
                None => PaywallAccess::Unavailable,
            },
            // A session that has expired is a visitor who has to sign in again.
            Err(error) if error.status() == Some(401) => PaywallAccess::SignIn,
            Err(error) => {
                eprintln!("paywall: {error}");
                PaywallAccess::Unavailable
            }
        }
    }
}

impl BdClient {
    /// Whether the signed-in customer may see what's kept for `name`: a plan's
    /// key or id, or an unlock's name. `None` is any plan.
    ///
    /// ```ignore
    /// if bd.paywall(visit.session(), Some("pro")).await.allowed() { … }
    /// ```
    pub async fn paywall(&self, session: Option<&str>, name: Option<&str>) -> PaywallAccess {
        self.ask_paywall(session, name, false).await
    }

    /// The same, asked again even if the answer was yes a minute ago.
    pub async fn paywall_fresh(&self, session: Option<&str>, name: Option<&str>) -> PaywallAccess {
        self.ask_paywall(session, name, true).await
    }

    async fn ask_paywall(
        &self,
        session: Option<&str>,
        name: Option<&str>,
        fresh: bool,
    ) -> PaywallAccess {
        let Some(session) = session.filter(|s| !s.is_empty()) else {
            return PaywallAccess::SignIn;
        };
        let ask =
            async { PaywallAccess::from_answer(self.portal(session, None).paywall(name).await) };
        // One client is one site, so a session and a name are enough.
        self.paywall_memory()
            .read(key(session, name), fresh, Instant::now, ask)
            .await
    }
}

/// Hashed, so no session token sits in the memory.
fn key(session: &str, name: Option<&str>) -> [u8; 32] {
    let name = name.map_or_else(|| "any".to_owned(), |name| format!("name:{name}"));
    Sha256::digest(format!("{}:{session}{name}", session.len())).into()
}

#[derive(Default)]
pub struct PaywallMemory {
    kept: Mutex<HashMap<[u8; 32], (PaywallAccess, Instant)>>,
    asking: Mutex<HashMap<[u8; 32], Arc<OnceCell<PaywallAccess>>>>,
}

impl PaywallMemory {
    /// The kept yes, or what `ask` says. Asked at the same moment, it's one
    /// call; a visitor who leaves halfway hands it to the next one waiting.
    async fn read(
        &self,
        key: [u8; 32],
        fresh: bool,
        now: impl Fn() -> Instant,
        ask: impl Future<Output = PaywallAccess>,
    ) -> PaywallAccess {
        if !fresh
            && let Some((access, until)) = lock(&self.kept).get(&key)
            && *until > now()
        {
            return *access;
        }
        let cell = {
            let mut asking = lock(&self.asking);
            if asking.len() >= MOST_KEPT {
                // Left by visitors who all went away before the answer.
                asking.retain(|_, cell| Arc::strong_count(cell) > 1);
            }
            asking.entry(key).or_default().clone()
        };
        let first = async {
            let access = ask.await;
            self.keep(key, access, now());
            lock(&self.asking).remove(&key);
            access
        };
        *cell.get_or_init(|| first).await
    }

    fn keep(&self, key: [u8; 32], access: PaywallAccess, now: Instant) {
        let mut kept = lock(&self.kept);
        kept.remove(&key);
        if !access.allowed() {
            return;
        }
        if kept.len() >= MOST_KEPT {
            kept.retain(|_, (_, until)| *until > now);
        }
        if kept.len() >= MOST_KEPT {
            kept.clear();
        }
        kept.insert(key, (access, now + KEEP));
    }
}

#[cfg(test)]
mod tests {
    use std::sync::atomic::{AtomicUsize, Ordering};

    use super::PaywallAccess::{Plan, Staff, Unavailable, Upgrade};
    use super::*;

    #[test]
    fn keys_are_a_customers_own() {
        let keys = [
            key("a", None),
            key("b", None),
            key("a", Some("pro")),
            key("a", Some("any")),
            key("aname:p", None),
        ];
        for (i, a) in keys.iter().enumerate() {
            assert!(keys.iter().skip(i + 1).all(|b| a != b));
        }
    }

    #[tokio::test]
    async fn a_yes_lasts_five_minutes_and_a_no_does_not() {
        let memory = PaywallMemory::default();
        let start = Instant::now();
        let read = |seconds, fresh, answer| {
            let now = move || start + Duration::from_secs(seconds);
            memory.read([0; 32], fresh, now, async move { answer })
        };
        assert_eq!(read(0, false, Upgrade).await, Upgrade);
        assert_eq!(read(0, false, Staff).await, Staff);
        assert_eq!(read(299, false, Upgrade).await, Staff);
        assert_eq!(read(300, false, Plan).await, Plan);
        assert_eq!(read(301, true, Upgrade).await, Upgrade);
        assert_eq!(read(302, false, Unavailable).await, Unavailable);
    }

    #[tokio::test]
    async fn asking_together_is_one_call() {
        let memory = PaywallMemory::default();
        let calls = AtomicUsize::new(0);
        let ask = || {
            memory.read([0; 32], false, Instant::now, async {
                calls.fetch_add(1, Ordering::SeqCst);
                tokio::time::sleep(Duration::from_millis(20)).await;
                Upgrade
            })
        };
        assert_eq!(
            tokio::join!(ask(), ask(), ask()),
            (Upgrade, Upgrade, Upgrade)
        );
        assert_eq!(calls.load(Ordering::SeqCst), 1);

        // Someone who leaves halfway doesn't hold up the next.
        let gone = tokio::time::timeout(Duration::from_millis(1), ask()).await;
        assert!(gone.is_err());
        assert_eq!(ask().await, Upgrade);
        assert_eq!(calls.load(Ordering::SeqCst), 3);
        assert!(lock(&memory.asking).is_empty());
    }
}
