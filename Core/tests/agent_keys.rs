//! The agent keys store, as the app role: a key is made, listed, taken away
//! and found by its hash, stored only as that hash, and every function that
//! names a key by its id is scoped to the account asking. See "Agent keys"
//! in docs/core-architecture.md.

mod common;

use platform_core::agent_keys;
use platform_core::claims::Level;
use sqlx::{Connection, PgPool};
use time::{Duration, OffsetDateTime};
use uuid::Uuid;

async fn account(pool: &PgPool) -> Uuid {
    let id = Uuid::now_v7();
    sqlx::query(
        "INSERT INTO accounts (id, email, password_hash, status, created_at)
         VALUES ($1, $2, '$argon2id$placeholder', 'active', now())",
    )
    .bind(id)
    .bind(format!("{id}@example.com"))
    .execute(pool)
    .await
    .unwrap();
    id
}

fn now() -> OffsetDateTime {
    OffsetDateTime::from_unix_timestamp(1_800_000_000).unwrap()
}

#[tokio::test]
async fn a_key_is_pak_followed_by_a_secret_and_found_by_it() {
    let db = common::TestDb::new().await;
    let owner = account(&db.pool).await;

    let made = agent_keys::create(&db.pool, owner, "Claude", Level::Change, now())
        .await
        .unwrap();

    let secret = made.key.strip_prefix("pak_").expect("the key starts pak_");
    assert_eq!(secret.len(), 43, "{}", made.key);
    let hash = agent_keys::hash(&made.key).expect("the key hashes");
    let row = agent_keys::find(&db.pool, &hash)
        .await
        .unwrap()
        .expect("found by its hash");
    assert_eq!(row.id, made.id);
    assert_eq!(row.account_id, owner);
    assert_eq!(row.level, Level::Change);
    assert_eq!(row.created_at, now());
    assert_eq!(row.last_used_at, None);
    assert_eq!(row.revoked_at, None);
    assert!(row.account_active);

    db.close().await;
}

// The secret without its prefix, or with another, is not a key, so it cannot
// be found by one.
#[test]
fn only_a_pak_key_hashes() {
    let key = format!("pak_{}", platform_core::secret_token::generate().0);
    assert!(agent_keys::hash(&key).is_some());
    for input in [
        "",
        "pak_",
        &key[4..],
        &format!("dfw_{}", &key[4..]),
        &format!("PAK_{}", &key[4..]),
        &format!("pak_{}", &key[5..]),
        &format!(" {key}"),
    ] {
        assert_eq!(agent_keys::hash(input), None, "accepted {input:?}");
    }
}

#[tokio::test]
async fn a_key_has_a_name_and_one_of_the_three_levels() {
    let db = common::TestDb::new().await;
    let owner = account(&db.pool).await;

    for (name, level) in [
        ("Reader", Level::Read),
        ("Changer", Level::Change),
        ("Chat", Level::Everything),
    ] {
        agent_keys::create(&db.pool, owner, name, level, now())
            .await
            .unwrap();
    }
    let listed = agent_keys::list(&db.pool, owner).await.unwrap();
    let mut seen: Vec<_> = listed.iter().map(|k| (k.name.as_str(), k.level)).collect();
    seen.sort();
    assert_eq!(
        seen,
        [
            ("Changer", Level::Change),
            ("Chat", Level::Everything),
            ("Reader", Level::Read)
        ]
    );

    // A level other than the three, written past the store, is refused.
    let err = sqlx::query(
        "INSERT INTO agent_keys (id, account_id, name, level, key_hash, created_at)
         VALUES ($1, $2, 'x', 'admin', sha256('x'::bytea), now())",
    )
    .bind(Uuid::now_v7())
    .bind(owner)
    .execute(&db.pool)
    .await
    .expect_err("stored an unknown level");
    assert_eq!(
        err.as_database_error().and_then(|e| e.code()).as_deref(),
        Some("23514"),
        "{err}"
    );

    db.close().await;
}

#[tokio::test]
async fn taking_a_key_away_marks_it_once_and_keeps_the_row() {
    let db = common::TestDb::new().await;
    let owner = account(&db.pool).await;
    let made = agent_keys::create(&db.pool, owner, "Claude", Level::Read, now())
        .await
        .unwrap();

    let later = now() + Duration::hours(1);
    assert!(
        agent_keys::take_away(&db.pool, owner, made.id, later)
            .await
            .unwrap()
    );
    // Again changes nothing, and keeps the first time.
    assert!(
        !agent_keys::take_away(&db.pool, owner, made.id, later + Duration::hours(1))
            .await
            .unwrap()
    );
    let listed = agent_keys::list(&db.pool, owner).await.unwrap();
    assert_eq!(listed.len(), 1);
    assert_eq!(listed[0].revoked_at, Some(later));

    db.close().await;
}

// The core's other tables are scoped by query discipline, every query naming
// the account: one account cannot see or take away another's key.
#[tokio::test]
async fn the_store_scopes_listing_and_taking_away_by_account() {
    let db = common::TestDb::new().await;
    let (owner, other) = (account(&db.pool).await, account(&db.pool).await);
    let made = agent_keys::create(&db.pool, owner, "Claude", Level::Change, now())
        .await
        .unwrap();

    assert!(agent_keys::list(&db.pool, other).await.unwrap().is_empty());
    assert!(
        !agent_keys::take_away(&db.pool, other, made.id, now())
            .await
            .unwrap()
    );
    let listed = agent_keys::list(&db.pool, owner).await.unwrap();
    assert_eq!(listed.len(), 1);
    assert_eq!(listed[0].revoked_at, None);

    db.close().await;
}

// The key a maker gets back is the only copy: the row holds its hash and
// nothing a key could be rebuilt from.
#[tokio::test]
async fn no_column_of_the_store_holds_the_key() {
    let db = common::TestDb::new().await;
    let owner = account(&db.pool).await;
    let made = agent_keys::create(&db.pool, owner, "Claude", Level::Change, now())
        .await
        .unwrap();

    let mut admin = db.admin().await;
    let row: String = sqlx::query_scalar("SELECT to_jsonb(k)::text FROM agent_keys k")
        .fetch_one(&mut admin)
        .await
        .unwrap();
    admin.close().await.ok();
    assert_no_key_in(&row, &made.key);

    db.close().await;
}

/// Panics if `stored` holds `key`, its secret without the prefix, or the
/// secret's bytes in hex, the form `to_jsonb` gives a bytea.
pub fn assert_no_key_in(stored: &str, key: &str) {
    use base64::Engine;
    let secret = &key[4..];
    let bytes = base64::engine::general_purpose::URL_SAFE_NO_PAD
        .decode(secret)
        .unwrap();
    let hex: String = bytes.iter().map(|b| format!("{b:02x}")).collect();
    for needle in [key, secret, &hex] {
        assert!(!stored.contains(needle), "{stored} holds {needle}");
    }
}
