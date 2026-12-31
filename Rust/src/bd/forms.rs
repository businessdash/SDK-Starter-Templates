//! BD's forms, called with this server's secret key: `forms/{slug}` and what
//! hangs off it.

use reqwest::Method;
use serde::Deserialize;
use serde_json::{Value, json};

use super::client::{BdClient, BdError, esc};
use crate::dates;
use crate::forms::controller::PickedFile;
use crate::forms::schema::{CollectionOption, FormSchema};

/// BD's refusal of a submission.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct Refusal {
    pub message: String,
    pub issues: Vec<Issue>,
}

/// One field BD won't take, by its id or its published key.
#[derive(Clone, Debug, Default, PartialEq, Deserialize)]
#[serde(default)]
pub struct Issue {
    #[serde(alias = "fieldId")]
    pub id: String,
    pub label: String,
    pub reason: String,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Presigned {
    upload_url: String,
    storage_id: String,
    public_url: String,
}

fn path(slug: &str, rest: &str) -> String {
    format!("forms/{}{rest}", esc(slug))
}

impl BdClient {
    pub async fn form(&self, slug: &str) -> Result<FormSchema, BdError> {
        let path = path(slug, "");
        let form: Value = self.get(&path, &[], &[]).await?;
        FormSchema::from_value(&form).ok_or(BdError::Decoding {
            path,
            problem: "not a form".to_owned(),
        })
    }

    /// Send a filled-in form. BD checks it all again and names the fields it
    /// won't take.
    pub async fn submit_form(&self, slug: &str, body: Value) -> Result<(), Refusal> {
        let path = path(slug, "");
        let answer = self.once(Method::POST, &path, Some(body), &[]).await;
        let (status, answer) = answer.map_err(|error| {
            eprintln!("form {slug}: {error}");
            Refusal {
                message: "We couldn't send this just now. Please try again.".to_owned(),
                issues: Vec::new(),
            }
        })?;
        let lapsed = answer.get("available") == Some(&Value::Bool(false));
        if (200..300).contains(&status) && !lapsed {
            return Ok(());
        }
        let issues = answer.get("issues").and_then(Value::as_array);
        let message = answer.get("message").and_then(Value::as_str);
        Err(Refusal {
            message: message.filter(|m| !m.is_empty()).map_or_else(
                || format!("This couldn't be sent ({status}). Please try again."),
                str::to_owned,
            ),
            issues: issues
                .into_iter()
                .flatten()
                .filter_map(|issue| serde_json::from_value(issue.clone()).ok())
                .collect(),
        })
    }

    /// Store a file for a field: BD gives an address, and the bytes go there.
    pub async fn upload_form_file(
        &self,
        slug: &str,
        field_id: &str,
        file: &PickedFile,
    ) -> Result<Value, BdError> {
        let body = json!({
            "fieldId": field_id,
            "filename": file.name,
            "contentType": file.mime,
            "sizeBytes": file.data.len(),
        });
        let place: Presigned = self.post(&path(slug, "/upload-url"), &body, &[]).await?;
        self.put_file(&place.upload_url, &file.mime, file.data.clone())
            .await?;
        Ok(json!({
            "storageId": place.storage_id,
            "url": place.public_url,
            "name": file.name,
            "mimeType": file.mime,
            "size": file.data.len(),
        }))
    }

    /// The records a `collection_select` offers.
    pub async fn form_options(
        &self,
        slug: &str,
        field_id: &str,
    ) -> Result<Vec<CollectionOption>, BdError> {
        #[derive(Deserialize)]
        struct Found {
            options: Vec<CollectionOption>,
        }
        let query = [("fieldId", Some(field_id.to_owned()))];
        let path = path(slug, "/collection-options");
        Ok(self.get::<Found>(&path, &query, &[]).await?.options)
    }

    /// Open times for the next three weeks, for a field that books one.
    pub async fn form_slots(&self, slug: &str, field_id: &str) -> Result<Vec<String>, BdError> {
        #[derive(Deserialize)]
        struct Found {
            slots: Vec<Slot>,
        }
        #[derive(Deserialize)]
        #[serde(rename_all = "camelCase")]
        struct Slot {
            start_at: String,
        }
        let now = dates::now_ms();
        let query = [
            ("fieldId", Some(field_id.to_owned())),
            ("from", Some(dates::iso(now))),
            ("to", Some(dates::iso(now + 21.0 * dates::DAY_MS))),
        ];
        let found: Found = self
            .get(&path(slug, "/schedule-slots"), &query, &[])
            .await?;
        Ok(found.slots.into_iter().map(|s| s.start_at).collect())
    }

    /// Every icon name an `icon_select` may offer. A public list: no key.
    pub async fn icon_names(&self) -> Result<Vec<String>, BdError> {
        #[derive(Deserialize)]
        struct Found {
            icons: Vec<String>,
        }
        let found = self.public_text("/api/icons").await?;
        let found: Result<Found, _> = serde_json::from_str(&found);
        found.map(|f| f.icons).map_err(|e| BdError::Decoding {
            path: "/api/icons".to_owned(),
            problem: e.to_string(),
        })
    }
}
