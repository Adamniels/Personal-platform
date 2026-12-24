//! Agent keys: what an agent holds to get an access token of its own, with
//! the level the owner gave the key. A key is `pak_` and a secret, handed out
//! once when it is made and stored only as the secret's hash, like the core's
//! other secrets, see src/secret_token.rs. Taking a key away marks its row and
//! deletes nothing. Every function that names a key by its id takes the
//! account too, so one account can never list or take away another's key:
//! query discipline, as everywhere in the core, see "Row level security does
//! not apply here" in docs/core-architecture.md. The exchange is in
//! src/agent_token.rs, and "Agent keys" in docs/core-architecture.md has the
//! whole design.

use crate::claims::Level;
use crate::secret_token;
use sqlx::PgExecutor;
use time::OffsetDateTime;
use uuid::Uuid;

/// What every key starts with, so one is recognised for what it is when it
/// turns up in a log or a paste, as Dev flow's `dfw_` worker keys are.
pub const PREFIX: &str = "pak_";

/// A key just made: its id and the key itself, which exists nowhere else
/// once it is handed to the maker. Not `Debug`, so the key cannot end up in a
/// log by formatting it.
pub struct Made {
    pub id: Uuid,
    pub key: String,
}

/// A key as the owner's page lists it, never with its hash.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Key {
    pub id: Uuid,
    pub name: String,
    pub level: Level,
    pub created_at: OffsetDateTime,
    pub last_used_at: Option<OffsetDateTime>,
    pub revoked_at: Option<OffsetDateTime>,
}

/// A stored key found by its hash, with what an exchange decides on: its
/// own state and whether its account is still active.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Row {
    pub id: Uuid,
    pub account_id: Uuid,
    pub level: Level,
    pub created_at: OffsetDateTime,
    pub last_used_at: Option<OffsetDateTime>,
    pub revoked_at: Option<OffsetDateTime>,
    pub account_active: bool,
}

/// The hash a presented key is found by, or `None` when the text is not a
/// key: no `pak_`, or a secret that does not decode to exactly 32 bytes,
/// which cannot match anything stored.
pub fn hash(text: &str) -> Option<secret_token::TokenHash> {
    secret_token::hash(text.strip_prefix(PREFIX)?)
}

/// Stores a new key for `account_id`, called `name`, at `level`, made at
/// `now`, and returns it with its id. The name is the caller's to check.
pub async fn create(
    executor: impl PgExecutor<'_>,
    account_id: Uuid,
    name: &str,
    level: Level,
    now: OffsetDateTime,
) -> Result<Made, sqlx::Error> {
    let (secret, key_hash) = secret_token::generate();
    let id = Uuid::now_v7();
    sqlx::query!(
        "INSERT INTO agent_keys (id, account_id, name, level, key_hash, created_at)
         VALUES ($1, $2, $3, $4, $5, $6)",
        id,
        account_id,
        name,
        level.as_str(),
        &key_hash[..],
        now,
    )
    .execute(executor)
    .await?;
    Ok(Made {
        id,
        key: format!("{PREFIX}{secret}"),
    })
}

/// Every key of `account_id`, taken away ones included, the newest first.
pub async fn list(
    executor: impl PgExecutor<'_>,
    account_id: Uuid,
) -> Result<Vec<Key>, sqlx::Error> {
    let rows = sqlx::query!(
        "SELECT id, name, level, created_at, last_used_at, revoked_at
         FROM agent_keys WHERE account_id = $1
         ORDER BY created_at DESC, id DESC",
        account_id,
    )
    .fetch_all(executor)
    .await?;
    rows.into_iter()
        .map(|row| {
            Ok(Key {
                id: row.id,
                name: row.name,
                level: level(&row.level)?,
                created_at: row.created_at,
                last_used_at: row.last_used_at,
                revoked_at: row.revoked_at,
            })
        })
        .collect()
}

/// Takes away the key `key_id` of `account_id` at `now`, and says whether it
/// did: `false` when the account has no such key or it was already taken
/// away, which keeps the time it was first taken away. Effective for the
/// exchange at once; a token already exchanged lives out its five minutes.
pub async fn take_away(
    executor: impl PgExecutor<'_>,
    account_id: Uuid,
    key_id: Uuid,
    now: OffsetDateTime,
) -> Result<bool, sqlx::Error> {
    let result = sqlx::query!(
        "UPDATE agent_keys SET revoked_at = $3
         WHERE id = $1 AND account_id = $2 AND revoked_at IS NULL",
        key_id,
        account_id,
        now,
    )
    .execute(executor)
    .await?;
    Ok(result.rows_affected() == 1)
}

/// The stored key whose hash is `key_hash`, with its account's status, or
/// `None` when nothing matches. Found by hash only, so the presented key is
/// never compared in a way that could leak it through timing.
pub async fn find(
    executor: impl PgExecutor<'_>,
    key_hash: &secret_token::TokenHash,
) -> Result<Option<Row>, sqlx::Error> {
    let Some(row) = sqlx::query!(
        r#"SELECT k.id, k.account_id, k.level, k.created_at, k.last_used_at, k.revoked_at,
                  a.status = 'active' AS "account_active!"
           FROM agent_keys k
           JOIN accounts a ON a.id = k.account_id
           WHERE k.key_hash = $1"#,
        &key_hash[..],
    )
    .fetch_optional(executor)
    .await?
    else {
        return Ok(None);
    };
    Ok(Some(Row {
        id: row.id,
        account_id: row.account_id,
        level: level(&row.level)?,
        created_at: row.created_at,
        last_used_at: row.last_used_at,
        revoked_at: row.revoked_at,
        account_active: row.account_active,
    }))
}

// The table's check allows only the three, so anything else is a database
// that is not what the migrations made.
fn level(text: &str) -> Result<Level, sqlx::Error> {
    Level::parse(text)
        .ok_or_else(|| sqlx::Error::Decode(format!("agent key with level {text:?}").into()))
}
