//! The page where the owner makes and takes away agent keys,
//! `/settings/agents`: the list of the account's keys with each one's level,
//! when it was made and when it was last used, a form to make one, which
//! asks for the current password as changing it does, and a button per key
//! to take it away, which asks for nothing. A made key is shown once, on the
//! answer to the making, with the command that connects Claude Code with it
//! and a Copy button, and is stored nowhere but as its hash, so no later
//! page can show it. The page takes a `Session`, which only a user's token
//! opens, so an agent token never reaches it. See "Agent keys" in
//! docs/core-architecture.md, and src/agent_keys.rs for the store.

use crate::agent_keys::{self, Key, Row};
use crate::change_password::INCORRECT_CURRENT;
use crate::claims::Level;
use crate::origin::PublicOrigin;
use crate::pages::{FormError, Page};
use crate::session::Session;
use crate::{AppState, accounts, password, relative};
use askama::Template;
use axum::Extension;
use axum::Router;
use axum::extract::{DefaultBodyLimit, Form, Path, Query, State};
use axum::http::{HeaderValue, StatusCode, header};
use axum::response::{IntoResponse, Redirect, Response};
use axum::routing::{get, post};
use serde::Deserialize;
use std::error::Error;
use time::OffsetDateTime;
use uuid::Uuid;

/// The page, and the form that makes a key.
pub const PATH: &str = "/settings/agents";

/// Where taking a key away posts, one form per key.
const TAKE_AWAY_PATH: &str = "/settings/agents/{id}/take-away";

/// Where taking a key away lands, so a reload shows the confirmation rather
/// than posting again.
const TAKEN_PATH: &str = "/settings/agents?taken=1";

/// The longest name a key takes, in characters: enough to tell keys apart,
/// short enough for a row on phone.
pub const NAME_MAX: usize = 100;

pub const NAME_MISSING: &str = "Give the key a name.";
pub const NAME_TOO_LONG: &str = "Choose a name of at most 100 characters.";
pub const LEVEL_MISSING: &str = "Choose a level.";

/// What a making came to.
pub enum Outcome {
    Made(agent_keys::Made),
    /// The name, the level or the password was refused, on that field.
    /// Nothing was made.
    Refused(FormError<'static>),
}

/// Makes a key for the account `session` belongs to, called `name`, at
/// `level`, when `current` is its password, at `now`. The name and the level
/// are checked first, since they cost nothing, then the password, as
/// changing a password verifies it: a wrong one, and an account that is not
/// active or is gone, get the same answer after a hash has been verified.
pub async fn make(
    state: &AppState,
    session: &Session,
    name: &str,
    level: &str,
    current: &str,
    now: OffsetDateTime,
) -> Result<Outcome, Box<dyn Error + Send + Sync>> {
    let name = name.trim();
    if name.is_empty() {
        return Ok(Outcome::Refused(FormError::on("name", NAME_MISSING)));
    }
    if name.chars().count() > NAME_MAX {
        return Ok(Outcome::Refused(FormError::on("name", NAME_TOO_LONG)));
    }
    let Some(level) = Level::parse(level) else {
        return Ok(Outcome::Refused(FormError::on("level", LEVEL_MISSING)));
    };
    let incorrect = Outcome::Refused(FormError::on("current_password", INCORRECT_CURRENT));
    let Some(account) = accounts::find_by_id(&state.pool, session.account_id).await? else {
        password::verify(current, &state.dummy_hash).await?;
        return Ok(incorrect);
    };
    if !password::verify(current, &account.password_hash).await? || !account.is_active() {
        return Ok(incorrect);
    }
    let made = agent_keys::create(&state.pool, account.id, name, level, now).await?;
    Ok(Outcome::Made(made))
}

pub fn routes() -> Router<AppState> {
    Router::new()
        .route(
            PATH,
            get(show)
                .post(submit)
                .layer(DefaultBodyLimit::max(16 * 1024)),
        )
        .route(
            TAKE_AWAY_PATH,
            post(take_away).layer(DefaultBodyLimit::max(1024)),
        )
}

/// A key as a row of the list shows it.
struct Listed {
    id: Uuid,
    name: String,
    level: &'static str,
    everything: bool,
    made: String,
    made_at: String,
    /// "never used" or "last used 2 hours ago".
    used: String,
    used_at: Option<String>,
    /// Past its ninety days unused or its year: listed, since it was not
    /// taken away, but it exchanges no more.
    expired: bool,
}

/// The key just made, on the one answer that shows it, and the command that
/// connects Claude Code with it, which holds the key and so is shown only
/// there too.
struct Shown {
    name: String,
    key: String,
    command: String,
}

/// The one line that connects Claude Code to the platform at `origin` with
/// `key`, as a server called `platform` in the user's scope: the remove
/// first, its failure where there is none silenced, and `;` rather than
/// `&&`, so the add runs either way and a new key replaces an older one
/// rather than adding a second server. A key is `pak_` and base64url, so
/// nothing in it needs quoting beyond the double quotes. See "Connecting
/// Claude Code" in agents/README.md.
pub fn connect_command(origin: &PublicOrigin, key: &str) -> String {
    let origin = origin.as_str();
    format!(
        "claude mcp remove platform --scope user 2>/dev/null; \
         claude mcp add --transport http --scope user platform {origin}/mcp \
         --header \"Authorization: Bearer {key}\""
    )
}

#[derive(Template)]
#[template(path = "agent_keys.html")]
struct AgentKeysPage<'a> {
    keys: Vec<Listed>,
    error: Option<FormError<'a>>,
    shown: Option<Shown>,
    taken: bool,
}

impl AgentKeysPage<'_> {
    fn error_on(&self, field: &str) -> Option<&str> {
        crate::pages::error_on(&self.error, field)
    }
}

fn iso(at: OffsetDateTime) -> String {
    at.format(&time::format_description::well_known::Rfc3339)
        .unwrap_or_default()
}

// The keys the page lists: those not taken away, as the store orders them.
fn listed(keys: Vec<Key>, account_id: Uuid, now: OffsetDateTime) -> Vec<Listed> {
    keys.into_iter()
        .filter(|key| key.revoked_at.is_none())
        .map(|key| {
            let row = Row {
                id: key.id,
                account_id,
                level: key.level,
                created_at: key.created_at,
                last_used_at: key.last_used_at,
                revoked_at: key.revoked_at,
                account_active: true,
            };
            Listed {
                id: key.id,
                expired: !agent_keys::exchangeable(&row, now),
                level: key.level.as_str(),
                everything: key.level == Level::Everything,
                made: format!("made {}", relative::ago(now - key.created_at)),
                made_at: iso(key.created_at),
                used: match key.last_used_at {
                    None => "never used".into(),
                    Some(at) => format!("last used {}", relative::ago(now - at)),
                },
                used_at: key.last_used_at.map(iso),
                name: key.name,
            }
        })
        .collect()
}

#[derive(Deserialize)]
struct ShownQuery {
    taken: Option<String>,
}

// Every field may be missing, so a form without one is refused on its field
// rather than with axum's bare 422.
#[derive(Deserialize)]
struct MakeForm {
    #[serde(default)]
    name: String,
    #[serde(default)]
    level: String,
    #[serde(default)]
    current_password: String,
}

fn failed(what: &str, err: impl std::fmt::Display) -> Response {
    eprintln!("{what} failed: {err}");
    (StatusCode::INTERNAL_SERVER_ERROR, "Internal server error\n").into_response()
}

async fn page(
    state: &AppState,
    session: &Session,
    error: Option<FormError<'static>>,
    shown: Option<Shown>,
    taken: bool,
) -> Result<AgentKeysPage<'static>, sqlx::Error> {
    let keys = agent_keys::list(&state.pool, session.account_id).await?;
    Ok(AgentKeysPage {
        keys: listed(keys, session.account_id, OffsetDateTime::now_utc()),
        error,
        shown,
        taken,
    })
}

async fn show(
    State(state): State<AppState>,
    session: Session,
    Query(query): Query<ShownQuery>,
) -> Response {
    match page(&state, &session, None, None, query.taken.is_some()).await {
        Ok(page) => Page(page).into_response(),
        Err(err) => failed("listing agent keys", err),
    }
}

// A key made is answered here, with 200 and the key, rather than by a
// redirect, since the key exists nowhere else to redirect to; `no-store`
// keeps it out of the browser's cache and history. A refusal is 422 and the
// form again, never filled in. `Session` comes before the form, so a request
// without one is sent away before its body is read. The origin is the
// core's public one, which `app` hands every route of this page.
async fn submit(
    State(state): State<AppState>,
    Extension(origin): Extension<PublicOrigin>,
    session: Session,
    Form(form): Form<MakeForm>,
) -> Response {
    let made = make(
        &state,
        &session,
        &form.name,
        &form.level,
        &form.current_password,
        OffsetDateTime::now_utc(),
    )
    .await;
    let (status, error, shown) = match made {
        Ok(Outcome::Made(made)) => (
            StatusCode::OK,
            None,
            Some(Shown {
                name: form.name.trim().to_owned(),
                command: connect_command(&origin, &made.key),
                key: made.key,
            }),
        ),
        Ok(Outcome::Refused(error)) => (StatusCode::UNPROCESSABLE_ENTITY, Some(error), None),
        Err(err) => return failed("making an agent key", err),
    };
    match page(&state, &session, error, shown, false).await {
        Ok(page) => (
            status,
            [(header::CACHE_CONTROL, HeaderValue::from_static("no-store"))],
            Page(page),
        )
            .into_response(),
        Err(err) => failed("listing agent keys", err),
    }
}

// No password: taking a key away only ever takes something from an agent.
// Scoped by the account, so another's key, like one already taken away, is
// not taken, and lands on the page without the confirmation. The id is read
// as text and parsed here, since uuid is built without serde; one that is no
// UUID names no key, and is a 404.
async fn take_away(
    State(state): State<AppState>,
    session: Session,
    Path(id): Path<String>,
) -> Response {
    let Ok(id) = Uuid::parse_str(&id) else {
        return (StatusCode::NOT_FOUND, "Not found\n").into_response();
    };
    match agent_keys::take_away(
        &state.pool,
        session.account_id,
        id,
        OffsetDateTime::now_utc(),
    )
    .await
    {
        Ok(true) => Redirect::to(TAKEN_PATH).into_response(),
        Ok(false) => Redirect::to(PATH).into_response(),
        Err(err) => failed("taking an agent key away", err),
    }
}
