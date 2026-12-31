//! Small helpers with no better home.

/// Random bytes as lowercase hex.
pub fn random_hex(bytes: usize) -> String {
    random_bytes(bytes)
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect()
}

/// Random bytes from the operating system.
///
/// A server that can't get any must not hand out guessable tokens, so it
/// stops instead.
pub fn random_bytes(count: usize) -> Vec<u8> {
    let mut out = vec![0u8; count];
    if getrandom::fill(&mut out).is_err() {
        eprintln!("The operating system gave no random bytes; stopping.");
        std::process::abort();
    }
    out
}

/// The first `max` characters.
pub fn clip(text: &str, max: usize) -> String {
    text.chars().take(max).collect()
}

/// A trimmed string, or nothing when it's blank.
pub fn filled(text: Option<&str>) -> Option<String> {
    text.map(str::trim)
        .filter(|t| !t.is_empty())
        .map(str::to_owned)
}

/// A lock that keeps working after another thread panicked while holding it:
/// everything these locks guard is a cache or a held run, replaced whole.
pub fn lock<T>(mutex: &std::sync::Mutex<T>) -> std::sync::MutexGuard<'_, T> {
    mutex
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}
