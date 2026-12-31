//! What a form or a quiz posted: every value under each name, in order, and
//! any files. The body is `multipart/form-data`, or urlencoded from a plain
//! page.

use std::collections::HashMap;

use axum::Form;
use axum::extract::{FromRequest, Multipart, Request};
use axum::http::header::CONTENT_TYPE;

use crate::forms::controller::PickedFile;

#[derive(Default)]
pub struct Posted {
    values: HashMap<String, Vec<String>>,
    files: HashMap<String, Vec<PickedFile>>,
}

impl Posted {
    /// The first value under `name`, or "".
    pub fn text(&self, name: &str) -> &str {
        let first = self.values.get(name).and_then(|v| v.first());
        first.map_or("", String::as_str)
    }

    /// Every value under `name` that isn't empty: a checkbox group's.
    pub fn texts(&self, name: &str) -> impl Iterator<Item = &str> {
        let all = self.values.get(name).into_iter().flatten();
        all.map(String::as_str).filter(|v| !v.is_empty())
    }

    pub fn has(&self, name: &str) -> bool {
        self.values.contains_key(name)
    }

    pub fn files(&self, name: &str) -> &[PickedFile] {
        self.files.get(name).map(Vec::as_slice).unwrap_or_default()
    }

    pub fn from_pairs(pairs: impl IntoIterator<Item = (String, String)>) -> Self {
        let mut post = Posted::default();
        for (name, value) in pairs {
            post.values.entry(name).or_default().push(value);
        }
        post
    }

    /// Nothing when the body is too large or can't be read.
    pub async fn read(request: Request) -> Option<Self> {
        let kind = request.headers().get(CONTENT_TYPE);
        let kind = kind.and_then(|v| v.to_str().ok()).unwrap_or_default();
        if !kind.to_lowercase().starts_with("multipart/form-data") {
            let Form(pairs) = Form::<Vec<(String, String)>>::from_request(request, &())
                .await
                .ok()?;
            return Some(Posted::from_pairs(pairs));
        }
        let mut form = Multipart::from_request(request, &()).await.ok()?;
        let mut post = Posted::default();
        while let Some(part) = form.next_field().await.ok()? {
            let name = part.name().unwrap_or_default().to_owned();
            let Some(file) = part.file_name().map(str::to_owned) else {
                let value = part.text().await.ok()?;
                post.values.entry(name).or_default().push(value);
                continue;
            };
            let mime = part.content_type().unwrap_or("application/octet-stream");
            let mime = mime.to_owned();
            let data = part.bytes().await.ok()?.to_vec();
            // An empty picker still sends a part, with no name and no bytes.
            if !file.is_empty() && !data.is_empty() {
                let picked = PickedFile {
                    name: file,
                    mime,
                    data,
                };
                post.files.entry(name).or_default().push(picked);
            }
        }
        Some(post)
    }
}
