//! BD's quizzes, called with this server's secret key: practice quizzes by
//! their slug, and invited ones by the token in the emailed link. BD keeps the
//! answer keys and does the grading.

use reqwest::Method;
use serde::Deserialize;
use serde::de::DeserializeOwned;
use serde_json::{Value, json};

use super::client::{BdClient, BdError, esc};
use crate::forms::js::{Json, Object};
use crate::forms::quiz::engine::{Completion, StartInfo};
use crate::forms::quiz::page::{Invitation, QuizInfo};
use crate::forms::quiz::scoring::QuestionResult;

/// Quizzes for one visitor: their session goes along when they're signed in,
/// since an invitation can ask for the invited account.
#[derive(Clone)]
pub struct Quizzes {
    bd: BdClient,
    session: Option<String>,
}

fn invited(token: &str, rest: &str) -> String {
    format!("quizzes/invitations/{}{rest}", esc(token))
}

fn practiced(slug: &str, rest: &str) -> String {
    format!("quizzes/{}{rest}", esc(slug))
}

impl BdClient {
    pub fn quizzes(&self, session: Option<&str>) -> Quizzes {
        Quizzes {
            bd: self.clone(),
            session: session.map(str::to_owned),
        }
    }
}

impl Quizzes {
    async fn call<T: DeserializeOwned>(
        &self,
        method: Method,
        path: String,
        body: Option<Value>,
    ) -> Result<T, BdError> {
        let session = self.session.iter();
        let headers: Vec<_> = session
            .map(|s| ("X-BD-Session-Token".to_owned(), s.clone()))
            .collect();
        let answer = self.bd.send(method, &path, &[], body, &headers).await?;
        serde_json::from_value(answer).map_err(|e| BdError::Decoding {
            path,
            problem: e.to_string(),
        })
    }

    async fn send<T: DeserializeOwned>(&self, path: String, body: Value) -> Result<T, BdError> {
        self.call(Method::POST, path, Some(body)).await
    }

    pub async fn practice(&self, slug: &str) -> Result<QuizInfo, BdError> {
        self.call(Method::GET, practiced(slug, ""), None).await
    }

    /// Grade one answer of a practice run. Nothing is recorded.
    pub async fn check(
        &self,
        slug: &str,
        field_id: &str,
        answer: &Json,
    ) -> Result<QuestionResult, BdError> {
        let body = json!({ "fieldId": field_id, "answer": answer });
        self.send(practiced(slug, "/check"), body).await
    }

    /// Grade a practice run, on the questions it asked.
    pub async fn score(
        &self,
        slug: &str,
        answers: &Object,
        questions: &[String],
    ) -> Result<Completion, BdError> {
        let body = json!({ "answers": answers, "questionFieldIds": questions });
        self.send(practiced(slug, "/score"), body).await
    }

    pub async fn invitation(&self, token: &str) -> Result<Invitation, BdError> {
        self.call(Method::GET, invited(token, ""), None).await
    }

    /// Start an invitation's clock, which BD keeps.
    pub async fn start(&self, token: &str) -> Result<StartInfo, BdError> {
        self.send(invited(token, "/start"), json!({})).await
    }

    pub async fn save_draft(&self, token: &str, answers: &Object) -> Result<(), BdError> {
        let body = json!({ "answers": answers });
        let _: Value = self.send(invited(token, "/draft"), body).await?;
        Ok(())
    }

    /// Lock one answer for good, and get its verdict.
    pub async fn lock(
        &self,
        token: &str,
        field_id: &str,
        answer: &Json,
    ) -> Result<QuestionResult, BdError> {
        #[derive(Deserialize)]
        struct Locked {
            result: QuestionResult,
        }
        let body = json!({ "fieldId": field_id, "answer": answer });
        let locked: Locked = self.send(invited(token, "/lock"), body).await?;
        Ok(locked.result)
    }

    pub async fn submit(&self, token: &str, answers: &Object) -> Result<Completion, BdError> {
        let body = json!({ "answers": answers });
        self.send(invited(token, "/submit"), body).await
    }
}
