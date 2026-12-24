//! The exchange: `POST /auth/agent-token` with an agent key in
//! `Authorization: Bearer` answers a five minute access token carrying the
//! key's level, while the key lives, and the same 401 for every refusal. Raw
//! HTTP/1.1 through the real router, as in agent_tokens.rs, so a test can send
//! exactly the headers it means. See "Agent keys" in
//! docs/core-architecture.md.

mod common;

use base64::Engine;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use platform_core::claims::{Claims, Holder, Level};
use platform_core::origin::PublicOrigin;
use platform_core::registry::Registry;
use platform_core::signing_key::SigningKey;
use platform_core::{AppState, DEFAULT_ACCESS_TOKEN_LIFETIME, agent_keys};
use sqlx::{Connection, PgPool};
use time::{Duration, OffsetDateTime};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use uuid::Uuid;

const PLATFORM: &str = "https://platform.test";
const PATH: &str = "/auth/agent-token";

async fn serve(pool: PgPool) -> (std::net::SocketAddr, AppState) {
    let state = AppState::new(
        pool,
        SigningKey::generate().0,
        DEFAULT_ACCESS_TOKEN_LIFETIME,
        Registry::default(),
    )
    .await
    .unwrap();
    let app = platform_core::app(state.clone(), PublicOrigin::parse(PLATFORM).unwrap());
    let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
    let addr = listener.local_addr().unwrap();
    tokio::spawn(async move { axum::serve(listener, app).await.unwrap() });
    (addr, state)
}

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

async fn make(pool: &PgPool, account: Uuid, level: Level) -> agent_keys::Made {
    agent_keys::create(pool, account, "Claude", level, OffsetDateTime::now_utc())
        .await
        .unwrap()
}

#[derive(Debug, PartialEq, Eq)]
struct Answer {
    status: u16,
    headers: Vec<(String, String)>,
    body: String,
}

impl Answer {
    fn header(&self, name: &str) -> Option<&str> {
        self.headers
            .iter()
            .find(|(n, _)| n.eq_ignore_ascii_case(name))
            .map(|(_, v)| v.as_str())
    }
}

// Sends `method target` with `headers`, each a whole line without its end,
// and `body`, and reads the whole answer. The date is left out of the
// headers, so two answers a second apart compare equal.
async fn send_raw(
    addr: std::net::SocketAddr,
    method: &str,
    target: &str,
    headers: &[String],
    body: &str,
) -> Answer {
    let mut head =
        format!("{method} {target} HTTP/1.1\r\nHost: platform.test\r\nConnection: close\r\n");
    for line in headers {
        head.push_str(line);
        head.push_str("\r\n");
    }
    if !body.is_empty() {
        head.push_str(&format!("Content-Length: {}\r\n", body.len()));
    }
    let request = format!("{head}\r\n{body}");
    let mut stream = TcpStream::connect(addr).await.unwrap();
    stream.write_all(request.as_bytes()).await.unwrap();
    let mut raw = String::new();
    stream.read_to_string(&mut raw).await.unwrap();

    let (head, body) = raw.split_once("\r\n\r\n").unwrap();
    let mut lines = head.split("\r\n");
    let status = lines
        .next()
        .unwrap()
        .split(' ')
        .nth(1)
        .unwrap()
        .parse()
        .unwrap();
    let headers = lines
        .filter_map(|line| line.split_once(": "))
        .filter(|(name, _)| !name.eq_ignore_ascii_case("date"))
        .map(|(n, v)| (n.to_ascii_lowercase(), v.to_owned()))
        .collect();
    Answer {
        status,
        headers,
        body: body.to_owned(),
    }
}

// The exchange as an agent sends it: the key in the header, nothing else.
async fn exchange(addr: std::net::SocketAddr, key: &str) -> Answer {
    send_raw(
        addr,
        "POST",
        PATH,
        &[format!("Authorization: Bearer {key}")],
        "",
    )
    .await
}

// The answer a key that never existed gets, which every refusal must equal.
async fn refusal(addr: std::net::SocketAddr) -> Answer {
    let unknown = format!("pak_{}", platform_core::secret_token::generate().0);
    let answer = exchange(addr, &unknown).await;
    assert_eq!(answer.status, 401, "{answer:?}");
    answer
}

// The token an exchange answered with, verified by the core's own verifier,
// and its payload as JSON, so a test can see the claims' names on the wire.
fn token_of(state: &AppState, answer: &Answer) -> (Claims, serde_json::Value) {
    assert_eq!(answer.status, 200, "{answer:?}");
    let body: serde_json::Value = serde_json::from_str(&answer.body).unwrap();
    assert_eq!(body["expires_in"], 300, "{body}");
    assert_eq!(body.as_object().unwrap().len(), 2, "{body}");
    let token = body["access_token"].as_str().unwrap();
    let claims = state
        .verifier
        .verify(token, OffsetDateTime::now_utc())
        .expect("the token verifies");
    let payload = token.split('.').nth(1).unwrap();
    let payload = serde_json::from_slice(&URL_SAFE_NO_PAD.decode(payload).unwrap()).unwrap();
    (claims, payload)
}

// Moves the key's times back, past the store, as the passing of days would.
async fn age(db: &common::TestDb, key_id: Uuid, made_ago: Duration, used_ago: Option<Duration>) {
    let now = OffsetDateTime::now_utc();
    let mut admin = db.admin().await;
    sqlx::query("UPDATE agent_keys SET created_at = $2, last_used_at = $3 WHERE id = $1")
        .bind(key_id)
        .bind(now - made_ago)
        .bind(used_ago.map(|ago| now - ago))
        .execute(&mut admin)
        .await
        .unwrap();
    admin.close().await.ok();
}

#[tokio::test]
async fn an_agent_key_is_stored_only_as_a_hash() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let made = make(&db.pool, owner, Level::Read).await;

    let mut admin = db.admin().await;
    let row: String = sqlx::query_scalar("SELECT to_jsonb(k)::text FROM agent_keys k")
        .fetch_one(&mut admin)
        .await
        .unwrap();
    admin.close().await.ok();
    let secret = &made.key[4..];
    let raw = URL_SAFE_NO_PAD.decode(secret).unwrap();
    let hex: String = raw.iter().map(|b| format!("{b:02x}")).collect();
    for needle in [made.key.as_str(), secret, &hex] {
        assert!(!row.contains(needle), "{row} holds {needle}");
    }

    let (claims, _) = token_of(&state, &exchange(addr, &made.key).await);
    assert_eq!(claims.account_id, owner);

    db.close().await;
}

#[tokio::test]
async fn a_valid_key_exchanges_for_a_five_minute_token_with_its_level() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;

    for level in [Level::Read, Level::Change, Level::Everything] {
        let made = make(&db.pool, owner, level).await;
        let answer = exchange(addr, &made.key).await;
        assert_eq!(answer.header("content-type"), Some("application/json"));
        assert_eq!(answer.header("cache-control"), Some("no-store"));
        let (claims, payload) = token_of(&state, &answer);

        assert_eq!(
            claims.holder,
            Holder::Agent {
                key_id: made.id,
                level
            }
        );
        assert_eq!(claims.account_id, owner);
        assert_eq!(claims.expires_at - claims.issued_at, 300);
        let now = OffsetDateTime::now_utc().unix_timestamp();
        assert!((now - 5..=now).contains(&claims.issued_at), "{payload}");
        // On the wire, by the names every verifier reads.
        assert_eq!(payload["lvl"], level.as_str(), "{payload}");
        assert_eq!(payload["akid"], made.id.to_string(), "{payload}");
        assert_eq!(payload["sub"], owner.to_string(), "{payload}");
        assert!(payload.get("sid").is_none(), "{payload}");
        assert_eq!(
            payload["exp"].as_i64().unwrap() - payload["iat"].as_i64().unwrap(),
            300
        );
    }

    db.close().await;
}

#[tokio::test]
async fn exchange_marks_the_key_last_used() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let made = make(&db.pool, owner, Level::Change).await;
    age(&db, made.id, Duration::days(10), Some(Duration::days(3))).await;

    let before = OffsetDateTime::now_utc();
    token_of(&state, &exchange(addr, &made.key).await);
    let after = OffsetDateTime::now_utc();

    let listed = agent_keys::list(&db.pool, owner).await.unwrap();
    let used = listed[0].last_used_at.expect("marked used");
    assert!(
        before <= used && used <= after,
        "{used} not in {before}..{after}"
    );

    db.close().await;
}

#[tokio::test]
async fn a_taken_away_key_does_not_exchange() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let made = make(&db.pool, owner, Level::Everything).await;
    // The control: it exchanges until it is taken away.
    token_of(&state, &exchange(addr, &made.key).await);

    assert!(
        agent_keys::take_away(&db.pool, owner, made.id, OffsetDateTime::now_utc())
            .await
            .unwrap()
    );

    let answer = exchange(addr, &made.key).await;
    assert_eq!(answer.status, 401, "{answer:?}");
    assert_eq!(answer, refusal(addr).await);

    db.close().await;
}

#[tokio::test]
async fn a_key_unused_for_ninety_days_does_not_exchange() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let refused = refusal(addr).await;

    // Used 89 days ago lives, 91 days ago does not.
    let live = make(&db.pool, owner, Level::Read).await;
    age(&db, live.id, Duration::days(200), Some(Duration::days(89))).await;
    token_of(&state, &exchange(addr, &live.key).await);

    let idle = make(&db.pool, owner, Level::Read).await;
    age(&db, idle.id, Duration::days(200), Some(Duration::days(91))).await;
    assert_eq!(exchange(addr, &idle.key).await, refused, "used 91 days ago");

    // Never used counts from when it was made.
    let young = make(&db.pool, owner, Level::Read).await;
    age(&db, young.id, Duration::days(89), None).await;
    token_of(&state, &exchange(addr, &young.key).await);

    let never = make(&db.pool, owner, Level::Read).await;
    age(&db, never.id, Duration::days(91), None).await;
    assert_eq!(
        exchange(addr, &never.key).await,
        refused,
        "made 91 days ago"
    );

    db.close().await;
}

#[tokio::test]
async fn a_key_older_than_a_year_does_not_exchange() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let refused = refusal(addr).await;

    let almost = make(&db.pool, owner, Level::Change).await;
    age(&db, almost.id, Duration::days(364), Some(Duration::days(1))).await;
    token_of(&state, &exchange(addr, &almost.key).await);

    let old = make(&db.pool, owner, Level::Change).await;
    age(&db, old.id, Duration::days(366), Some(Duration::days(1))).await;
    assert_eq!(exchange(addr, &old.key).await, refused, "used yesterday");

    db.close().await;
}

#[tokio::test]
async fn an_unknown_or_malformed_key_does_not_exchange() {
    let db = common::TestDb::new().await;
    let (addr, _) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let made = make(&db.pool, owner, Level::Read).await;
    // The answer a taken away key gets, which every other refusal equals.
    agent_keys::take_away(&db.pool, owner, made.id, OffsetDateTime::now_utc())
        .await
        .unwrap();
    let taken_away = exchange(addr, &made.key).await;
    assert_eq!(taken_away.status, 401, "{taken_away:?}");
    assert_eq!(
        taken_away.header("www-authenticate"),
        Some("Bearer"),
        "{taken_away:?}"
    );

    let secret = &made.key[4..];
    let unknown = format!("pak_{}", platform_core::secret_token::generate().0);
    for headers in [
        vec![format!("Authorization: Bearer {unknown}")],
        vec![format!("Authorization: Bearer {secret}")],
        vec![format!("Authorization: Bearer dfw_{secret}")],
        vec![format!("Authorization: Bearer {}", &made.key[..40])],
        vec![format!("Authorization: Bearer {}A", made.key)],
        vec!["Authorization: Bearer ".to_owned()],
        vec!["Authorization: Bearer".to_owned()],
        vec!["Authorization: Bearer not a key".to_owned()],
        vec![format!("Authorization: Basic {unknown}")],
        vec![format!("Authorization: {unknown}")],
        vec![],
        // Two headers, one of them a live key's, are not a key.
        vec![
            format!("Authorization: Bearer {unknown}"),
            format!("Authorization: Bearer {unknown}"),
        ],
    ] {
        let answer = send_raw(addr, "POST", PATH, &headers, "").await;
        assert_eq!(answer, taken_away, "{headers:?}");
    }

    db.close().await;
}

#[tokio::test]
async fn exchange_takes_the_key_from_the_header_only() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let made = make(&db.pool, owner, Level::Change).await;
    let refused = refusal(addr).await;
    let key = &made.key;

    let form = "Content-Type: application/x-www-form-urlencoded".to_owned();
    let json = "Content-Type: application/json".to_owned();
    for (target, headers, body) in [
        (PATH.to_owned(), vec![form.clone()], format!("key={key}")),
        (PATH.to_owned(), vec![form], format!("access_token={key}")),
        (PATH.to_owned(), vec![json], format!(r#"{{"key":"{key}"}}"#)),
        (format!("{PATH}?key={key}"), vec![], String::new()),
        (format!("{PATH}?access_token={key}"), vec![], String::new()),
        (
            PATH.to_owned(),
            vec![format!("Cookie: __Host-access={key}")],
            String::new(),
        ),
    ] {
        let answer = send_raw(addr, "POST", &target, &headers, &body).await;
        assert_eq!(answer, refused, "{target} {headers:?} {body}");
    }

    // The control: the same key in the header exchanges, and the exchange is
    // outside the Origin check, sent with none and with another's.
    token_of(&state, &exchange(addr, key).await);
    let foreign = send_raw(
        addr,
        "POST",
        PATH,
        &[
            format!("Authorization: Bearer {key}"),
            "Origin: https://evil.test".to_owned(),
        ],
        "",
    )
    .await;
    token_of(&state, &foreign);

    // Only a POST exchanges.
    let get = send_raw(
        addr,
        "GET",
        PATH,
        &[format!("Authorization: Bearer {key}")],
        "",
    )
    .await;
    assert_eq!(get.status, 405, "{get:?}");

    db.close().await;
}

#[tokio::test]
async fn keys_are_isolated_by_account() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (owner, other) = (account(&db.pool).await, account(&db.pool).await);
    let mine = make(&db.pool, owner, Level::Everything).await;
    let theirs = make(&db.pool, other, Level::Read).await;

    // Listing shows an account its own keys and no other's.
    let listed = agent_keys::list(&db.pool, other).await.unwrap();
    assert_eq!(listed.iter().map(|k| k.id).collect::<Vec<_>>(), [theirs.id]);

    // Taking away another's key changes nothing, and it still exchanges.
    assert!(
        !agent_keys::take_away(&db.pool, other, mine.id, OffsetDateTime::now_utc())
            .await
            .unwrap()
    );

    // A key exchanges only for its own account, at its own level.
    let (claims, _) = token_of(&state, &exchange(addr, &mine.key).await);
    assert_eq!(claims.account_id, owner);
    assert_eq!(
        claims.holder,
        Holder::Agent {
            key_id: mine.id,
            level: Level::Everything
        }
    );
    let (claims, _) = token_of(&state, &exchange(addr, &theirs.key).await);
    assert_eq!(claims.account_id, other);
    assert_eq!(
        claims.holder,
        Holder::Agent {
            key_id: theirs.id,
            level: Level::Read
        }
    );

    db.close().await;
}

// A disabled account's keys stop with it, as its sessions do at their next
// refresh.
#[tokio::test]
async fn a_disabled_accounts_key_does_not_exchange() {
    let db = common::TestDb::new().await;
    let (addr, _) = serve(db.pool.clone()).await;
    let owner = account(&db.pool).await;
    let made = make(&db.pool, owner, Level::Read).await;
    let refused = refusal(addr).await;

    sqlx::query("UPDATE accounts SET status = 'disabled' WHERE id = $1")
        .bind(owner)
        .execute(&db.pool)
        .await
        .unwrap();
    assert_eq!(exchange(addr, &made.key).await, refused);

    db.close().await;
}
