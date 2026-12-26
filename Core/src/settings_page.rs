//! The settings page, `/settings`: everything about the account and the
//! platform's own state on one page, in two cards. Account: the email, then
//! rows to change the password, to the agent keys, for the theme and to log
//! out. System: the backup line exactly as the front page says it, and a link
//! to Canary's login check, which the page never calls. The page takes a
//! `Session`, which only a user's token opens, so an agent token never
//! reaches it. See "The settings page" in docs/core-architecture.md.

use crate::pages::Page;
use crate::session::Session;
use crate::{AppState, accounts, backup_status};
use askama::Template;
use axum::Router;
use axum::extract::State;
use axum::http::StatusCode;
use axum::response::{IntoResponse, Response};
use axum::routing::get;
use time::OffsetDateTime;

/// The page.
pub const PATH: &str = "/settings";

pub fn routes() -> Router<AppState> {
    Router::new().route(PATH, get(show))
}

#[derive(Template)]
#[template(path = "settings.html")]
struct SettingsPage {
    email: String,
    /// The backup line, None when `CORE_BACKUP_STATUS_FILE` is unset.
    backup: Option<backup_status::BackupLine>,
}

// A valid token for an account that is gone has nobody to show, and is
// answered 401, as /api/nav answers it.
async fn show(State(state): State<AppState>, session: Session) -> Response {
    let email = match accounts::email_of(&state.pool, session.account_id).await {
        Ok(Some(email)) => email,
        Ok(None) => return StatusCode::UNAUTHORIZED.into_response(),
        Err(err) => {
            eprintln!("could not read the account for the settings page: {err}");
            return (StatusCode::INTERNAL_SERVER_ERROR, "Internal server error\n").into_response();
        }
    };
    let backup = backup_status::line_of(
        state.backup_status_file.as_deref(),
        OffsetDateTime::now_utc(),
    )
    .await;
    Page(SettingsPage { email, backup }).into_response()
}
