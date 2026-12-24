//! The exchange: an agent sends its key in `Authorization: Bearer` to
//! `POST /auth/agent-token` and gets back an access token that lives five
//! minutes and carries the key's level, signed like any other. The key is
//! read from that header and nowhere else, never from the body, the query or
//! a cookie, and every refusal is the same 401, so an agent, or whoever holds
//! a guess, cannot tell a key taken away from one that never existed. See
//! "Agent keys" in docs/core-architecture.md, and src/agent_keys.rs for the
//! store and the limits.
//!
//! The route is outside the `Origin` check, see `app` in src/lib.rs: it takes
//! a key from a header no browser sends by itself, and never a cookie, so a
//! page on another origin cannot make a browser exchange anything, the same
//! reasoning as Dev flow's worker routes.

use crate::issuer::AGENT_TOKEN_LIFETIME;
use crate::{AppState, agent_keys};
use axum::Router;
use axum::extract::State;
use axum::http::{HeaderMap, HeaderValue, StatusCode, header};
use axum::response::{IntoResponse, Json, Response};
use axum::routing::post;
use serde_json::json;
use std::error::Error;
use time::OffsetDateTime;
use uuid::Uuid;

pub const PATH: &str = "/auth/agent-token";

pub fn routes() -> Router<AppState> {
    Router::new().route(PATH, post(exchange))
}

/// What an exchange came to: a token, or the one refusal.
pub enum Outcome {
    Token(String),
    Refused,
}

/// Exchanges `presented`, the request's `Authorization` headers, at `now`:
/// one header, `Bearer` and a key that is live, or a refusal. The key is
/// marked used before the token is issued, by an update that changes nothing
/// once it has been taken away, so taking a key away is never raced past.
pub async fn exchange_key(
    state: &AppState,
    presented: &HeaderMap,
    now: OffsetDateTime,
) -> Result<Outcome, Box<dyn Error + Send + Sync>> {
    let Some(hash) = bearer(presented).and_then(agent_keys::hash) else {
        return Ok(Outcome::Refused);
    };
    let Some(row) = agent_keys::find(&state.pool, &hash).await? else {
        return Ok(Outcome::Refused);
    };
    if !agent_keys::exchangeable(&row, now)
        || !agent_keys::mark_used(&state.pool, row.id, now).await?
    {
        return Ok(Outcome::Refused);
    }
    Ok(Outcome::Token(state.issuer.issue_agent(
        row.account_id,
        row.id,
        row.level,
        Uuid::now_v7(),
        now,
    )))
}

// The credentials of the one `Authorization` header, when it is `Bearer`,
// the scheme in any case, as RFC 9110 has it. Two headers are no key.
fn bearer(headers: &HeaderMap) -> Option<&str> {
    let mut all = headers.get_all(header::AUTHORIZATION).iter();
    let (Some(value), None) = (all.next(), all.next()) else {
        return None;
    };
    let (scheme, credentials) = value.to_str().ok()?.split_once(' ')?;
    scheme.eq_ignore_ascii_case("bearer").then_some(credentials)
}

// 200 with the token as JSON, or 401 with nothing but the challenge, the
// same bytes for every refusal. Neither is stored by anything between. A
// server error is 500, since an outage is not a dead key.
async fn exchange(State(state): State<AppState>, headers: HeaderMap) -> Response {
    let no_store = (header::CACHE_CONTROL, HeaderValue::from_static("no-store"));
    match exchange_key(&state, &headers, OffsetDateTime::now_utc()).await {
        Ok(Outcome::Token(access_token)) => (
            [no_store],
            Json(json!({
                "access_token": access_token,
                "expires_in": AGENT_TOKEN_LIFETIME.whole_seconds(),
            })),
        )
            .into_response(),
        Ok(Outcome::Refused) => (
            StatusCode::UNAUTHORIZED,
            [
                no_store,
                (header::WWW_AUTHENTICATE, HeaderValue::from_static("Bearer")),
            ],
        )
            .into_response(),
        Err(err) => {
            eprintln!("agent token exchange failed: {err}");
            (StatusCode::INTERNAL_SERVER_ERROR, "Internal server error\n").into_response()
        }
    }
}
