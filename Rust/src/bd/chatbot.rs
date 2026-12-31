//! The front desk chatbot, kept at BD so staff can join.
//!
//! A chat is a session id and a visitor token this site makes up; losing
//! either loses the conversation. Two calls make one turn: `append` keeps the
//! visitor's message where staff see it, and `answer` asks the assistant,
//! which only knows the messages it's given. The reply is then appended too.

use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

use super::client::{BdClient, BdError};

type Answer<T> = Result<T, BdError>;

/// The assistant's own call, which `client` waits longer for.
pub(super) const ANSWER: &str = "chatbot/chat";

/// What a visitor's page needs of the chatbot's settings. BD's answer also
/// has the prompt and the knowledge base, which are nobody else's business:
/// they're never read in.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ChatSettings {
    /// `off`, `request` or `require`.
    pub email_capture_mode: String,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Availability {
    /// The plan lets people join a chat.
    pub front_desk_enabled: bool,
    pub staff_available: bool,
    pub offline: bool,
    /// `~1 min`.
    pub estimate_label: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ChatSession {
    pub session_id: String,
    /// `bot`, `awaiting_human`, `assigned` or `closed`.
    pub status: String,
    pub place_in_line: Option<i64>,
    /// They've waited over two minutes.
    pub stalled: bool,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default)]
pub struct ChatMessage {
    pub id: String,
    /// `visitor`, `assistant_bot`, `staff` or `system`.
    pub role: String,
    pub content: String,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(default)]
pub struct ChatLog {
    pub session: ChatSession,
    pub messages: Vec<ChatMessage>,
}

#[derive(Clone, Debug, Serialize)]
pub struct Turn {
    /// `user` or `assistant`.
    pub role: &'static str,
    pub content: String,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Reply {
    pub text: String,
    ui_actions: Vec<UiAction>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
struct UiAction {
    kind: String,
    form_slug: Option<String>,
}

impl Reply {
    /// The form the assistant wants filled in.
    pub fn form(&self) -> Option<&str> {
        let show = self.ui_actions.iter().find(|a| a.kind == "show_form")?;
        show.form_slug.as_deref()
    }
}

/// Which chat, and proof it's this visitor's.
#[derive(Clone, Debug)]
pub struct ChatKey {
    pub session_id: String,
    pub visitor_token: String,
}

pub struct Chatbot<'a> {
    client: &'a BdClient,
}

impl BdClient {
    pub fn chatbot(&self) -> Chatbot<'_> {
        Chatbot { client: self }
    }
}

impl Chatbot<'_> {
    pub async fn settings(&self) -> Answer<ChatSettings> {
        self.client.get("chatbot/config", &[], &[]).await
    }

    /// Whether a person could answer now. Check it before offering one.
    pub async fn availability(&self) -> Answer<Availability> {
        self.client.get("chatbot/availability", &[], &[]).await
    }

    /// The visitor's open chat, or a new one when it was closed.
    pub async fn session(
        &self,
        visitor_token: &str,
        name: Option<&str>,
        email: Option<&str>,
    ) -> Answer<ChatSession> {
        let body = super::client::body(&[
            ("visitorToken", Some(visitor_token)),
            ("visitorName", name),
            ("visitorEmail", email),
        ]);
        self.client
            .post("chatbot/persisted-session", &body, &[])
            .await
    }

    pub async fn messages(&self, chat: &ChatKey) -> Answer<ChatLog> {
        let query = [
            ("sessionId", Some(chat.session_id.clone())),
            ("visitorToken", Some(chat.visitor_token.clone())),
        ];
        self.client.get("chatbot/messages", &query, &[]).await
    }

    /// Keep a message. `role` is `visitor` or `assistant_bot`; the answer is
    /// the whole chat.
    pub async fn append(&self, chat: &ChatKey, role: &str, content: &str) -> Answer<ChatLog> {
        let body = json!({
            "sessionId": chat.session_id,
            "visitorToken": chat.visitor_token,
            "role": role,
            "content": content,
        });
        self.client.post("chatbot/messages", &body, &[]).await
    }

    /// The assistant's answer to these messages, 40 at most. It keeps none.
    pub async fn answer(&self, turns: &[Turn]) -> Answer<Reply> {
        let body = json!({ "messages": turns });
        self.client.post(ANSWER, &body, &[]).await
    }

    /// Ask for a person. The business decides whether one joins.
    pub async fn request_human(&self, chat: &ChatKey) -> Answer<Value> {
        let body = json!({
            "sessionId": chat.session_id,
            "visitorToken": chat.visitor_token,
        });
        self.client.post("chatbot/request-human", &body, &[]).await
    }
}
