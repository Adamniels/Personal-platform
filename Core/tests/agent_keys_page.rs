//! The agent keys page, `/settings/agents`, over HTTP, through the real
//! router on a real socket and a test database: what a browser gets back.
//! Raw HTTP/1.1, as in change_password_form.rs. See "Agent keys" in
//! docs/core-architecture.md.

mod common;

use platform_core::claims::Level;
use platform_core::origin::PublicOrigin;
use platform_core::registry::Registry;
use platform_core::signing_key::SigningKey;
use platform_core::{
    AppState, DEFAULT_ACCESS_TOKEN_LIFETIME, accounts, agent_keys, password, sessions,
};
use sqlx::PgPool;
use time::{Duration, OffsetDateTime};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use uuid::Uuid;

const PLATFORM: &str = "https://platform.test";
const PATH: &str = "/settings/agents";
// Form encoding needs nothing escaped in these, so they are searched for as
// they are.
const PASSWORD: &str = "the-owners-password-long-enough";
const WRONG: &str = "not-the-password-at-all";
const INCORRECT: &str = "Current password is incorrect.";
const NAME_MISSING: &str = "Give the key a name.";
const EVERYTHING_HINT: &str = "Only for a chat you sit in yourself.";
const TAKEN: &str = "Key taken away. It is no longer exchanged; a token it was already given works at most five more minutes.";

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

// An account with PASSWORD, a session, and an access token for it.
async fn logged_in(pool: &PgPool, state: &AppState) -> (Uuid, String) {
    let id = Uuid::now_v7();
    let hash = password::hash(PASSWORD).await.unwrap();
    let now = OffsetDateTime::now_utc();
    assert!(
        accounts::create(pool, id, &format!("{id}@example.com"), &hash, now)
            .await
            .unwrap()
    );
    let session = sessions::start(pool, id, now).await.unwrap();
    let token = state
        .issuer
        .issue(id, session.family_id, Uuid::now_v7(), now);
    (id, token)
}

// Every column of every key, to compare before and after a request that must
// change nothing.
async fn snapshot(pool: &PgPool) -> Vec<String> {
    sqlx::query_scalar("SELECT k::text FROM agent_keys k ORDER BY 1")
        .fetch_all(pool)
        .await
        .unwrap()
}

struct Response {
    status: u16,
    headers: Vec<(String, String)>,
    body: String,
}

impl Response {
    fn header(&self, name: &str) -> Option<&str> {
        self.headers
            .iter()
            .find(|(n, _)| n == name)
            .map(|(_, v)| v.as_str())
    }
}

async fn send(addr: std::net::SocketAddr, request: String) -> Response {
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
        .map(|line| {
            let (name, value) = line.split_once(": ").unwrap();
            (name.to_lowercase(), value.to_owned())
        })
        .collect();
    Response {
        status,
        headers,
        body: body.to_owned(),
    }
}

fn cookie(token: Option<&str>) -> String {
    token
        .map(|token| format!("Cookie: __Host-access={token}\r\n"))
        .unwrap_or_default()
}

async fn get(addr: std::net::SocketAddr, target: &str, token: Option<&str>) -> Response {
    let cookie = cookie(token);
    send(
        addr,
        format!(
            "GET {target} HTTP/1.1\r\nHost: platform.test\r\nConnection: close\r\n{cookie}\r\n"
        ),
    )
    .await
}

// Sends `method target` with `body` as a form, with the access cookie set to
// `token` and `origin` as the Origin header, each if given.
async fn request(
    addr: std::net::SocketAddr,
    method: &str,
    target: &str,
    token: Option<&str>,
    origin: Option<&str>,
    body: &str,
) -> Response {
    let cookie = cookie(token);
    let origin = origin
        .map(|origin| format!("Origin: {origin}\r\n"))
        .unwrap_or_default();
    send(
        addr,
        format!(
            "{method} {target} HTTP/1.1\r\nHost: platform.test\r\nConnection: close\r\n\
             {cookie}{origin}Content-Type: application/x-www-form-urlencoded\r\n\
             Content-Length: {}\r\n\r\n{body}",
            body.len()
        ),
    )
    .await
}

// Makes a key on the page, as a browser posts the form.
async fn make(
    addr: std::net::SocketAddr,
    token: &str,
    name: &str,
    level: &str,
    password: &str,
) -> Response {
    let body = format!("name={name}&level={level}&current_password={password}");
    request(addr, "POST", PATH, Some(token), Some(PLATFORM), &body).await
}

fn take_away_path(id: Uuid) -> String {
    format!("{PATH}/{id}/take-away")
}

async fn take_away(addr: std::net::SocketAddr, token: &str, id: Uuid) -> Response {
    request(
        addr,
        "POST",
        &take_away_path(id),
        Some(token),
        Some(PLATFORM),
        "",
    )
    .await
}

// The one key a page shows, `pak_` and its secret, or None. The answer to
// the making shows it twice, alone and in the command that connects Claude
// Code, and never another key.
fn shown_key(body: &str) -> Option<String> {
    let keys: Vec<String> = body
        .match_indices(agent_keys::PREFIX)
        .map(|(at, _)| {
            body[at..]
                .chars()
                .take_while(|c| c.is_ascii_alphanumeric() || *c == '_' || *c == '-')
                .collect()
        })
        .collect();
    let key = keys.first()?.clone();
    assert!(
        keys.len() <= 2 && keys.iter().all(|k| *k == key),
        "more than one key on the page: {body}"
    );
    Some(key)
}

// The command that connects Claude Code with `key`, as the page shows it,
// HTML escaped.
fn connect_command(key: &str) -> String {
    format!(
        "claude mcp remove platform --scope user 2&#62;/dev/null; \
         claude mcp add --transport http --scope user platform {PLATFORM}/mcp \
         --header &#34;Authorization: Bearer {key}&#34;"
    )
}

async fn exchange(addr: std::net::SocketAddr, key: &str) -> u16 {
    send(
        addr,
        format!(
            "POST /auth/agent-token HTTP/1.1\r\nHost: platform.test\r\nConnection: close\r\n\
             Authorization: Bearer {key}\r\nContent-Length: 0\r\n\r\n"
        ),
    )
    .await
    .status
}

// The list item of the key called `name`, from its start to its end.
fn row<'a>(body: &'a str, name: &str) -> &'a str {
    let at = body
        .find(&format!(r#"<p class="key-name">{name}"#))
        .unwrap_or_else(|| panic!("no key {name} listed: {body}"));
    let start = body[..at].rfind("<li").unwrap();
    let end = at + body[at..].find("</li>").unwrap();
    &body[start..end]
}

#[tokio::test]
async fn the_agents_page_lists_keys_with_level_and_last_used() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (id, token) = logged_in(&db.pool, &state).await;
    let (other, _) = logged_in(&db.pool, &state).await;
    let now = OffsetDateTime::now_utc();
    let made = now - Duration::days(3);

    agent_keys::create(&db.pool, id, "Reader", Level::Read, made)
        .await
        .unwrap();
    let changer = agent_keys::create(&db.pool, id, "Changer", Level::Change, made)
        .await
        .unwrap();
    agent_keys::create(&db.pool, id, "Chat", Level::Everything, made)
        .await
        .unwrap();
    let gone = agent_keys::create(&db.pool, id, "Gone", Level::Read, made)
        .await
        .unwrap();
    agent_keys::create(&db.pool, other, "Someone else's", Level::Read, made)
        .await
        .unwrap();
    assert!(
        agent_keys::mark_used(&db.pool, changer.id, now - Duration::hours(2))
            .await
            .unwrap()
    );
    assert!(
        agent_keys::take_away(&db.pool, id, gone.id, now)
            .await
            .unwrap()
    );

    let page = get(addr, PATH, Some(&token)).await;
    assert_eq!(page.status, 200, "{}", page.body);
    let body = &page.body;
    assert!(
        body.contains(r#"<platform-nav current="settings"></platform-nav>"#),
        "{body}"
    );

    let reader = row(body, "Reader");
    assert!(
        reader.contains(r#"<span class="badge">read</span>"#),
        "{reader}"
    );
    assert!(reader.contains("made 3 days ago"), "{reader}");
    assert!(reader.contains("never used"), "{reader}");
    assert!(!reader.contains(EVERYTHING_HINT), "{reader}");
    assert!(
        reader.contains(r#"aria-label="Take away Reader""#),
        "{reader}"
    );

    let changer = row(body, "Changer");
    assert!(
        changer.contains(r#"<span class="badge">change</span>"#),
        "{changer}"
    );
    assert!(changer.contains("last used 2 hours ago"), "{changer}");
    assert!(!changer.contains("never used"), "{changer}");

    let chat = row(body, "Chat");
    assert!(
        chat.contains(r#"<span class="badge">everything</span>"#),
        "{chat}"
    );
    // The whole hint, ending where its span does: it says what `everything` is
    // for and nothing about agents the owner does not sit with.
    assert!(
        chat.contains(&format!("{EVERYTHING_HINT}</span>")),
        "{chat}"
    );

    // Taken away keys and another account's are not listed.
    assert!(!body.contains("Gone"), "{body}");
    assert!(!body.contains("Someone else"), "{body}");
    assert_eq!(body.matches(r#"<p class="key-name">"#).count(), 3, "{body}");
    // The newest first, as the store lists them, all made at once here, so
    // only their presence is pinned; and the page says what a key does not
    // protect against, and how long a taken away key's token lives.
    assert!(
        body.contains(
            "Someone who copies a key from a computer can use it until you take it away."
        ),
        "{body}"
    );
    assert!(body.contains("at most five more minutes"), "{body}");

    // With no key, the list says so.
    let (_, empty) = logged_in(&db.pool, &state).await;
    let page = get(addr, PATH, Some(&empty)).await;
    assert_eq!(page.status, 200, "{}", page.body);
    assert!(page.body.contains("No agent keys yet."), "{}", page.body);

    db.close().await;
}

#[tokio::test]
async fn making_a_key_asks_for_the_password() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (_, token) = logged_in(&db.pool, &state).await;
    let before = snapshot(&db.pool).await;

    for (case, body) in [
        (
            "wrong",
            format!("name=Claude&level=read&current_password={WRONG}"),
        ),
        ("empty", "name=Claude&level=read&current_password=".into()),
        ("missing", "name=Claude&level=read".into()),
    ] {
        let response = request(addr, "POST", PATH, Some(&token), Some(PLATFORM), &body).await;
        assert_eq!(response.status, 422, "{case}: {}", response.body);
        common::forms::assert_refused_on(&response.body, "current_password", INCORRECT);
        assert_eq!(shown_key(&response.body), None, "{case}");
        // Never filled in again: neither the name nor the password.
        assert!(!response.body.contains("value=\"Claude"), "{case}");
        assert!(!response.body.contains(WRONG), "{case}");
        assert!(!response.body.contains(" checked"), "{case}: a level kept");
    }
    // A name or level the page refuses is told on its own field, and makes
    // nothing either, even with the right password.
    let response = make(addr, &token, "+++", "read", PASSWORD).await;
    assert_eq!(response.status, 422, "{}", response.body);
    common::forms::assert_refused_on(&response.body, "name", NAME_MISSING);
    let long = "x".repeat(101);
    let response = make(addr, &token, &long, "read", PASSWORD).await;
    assert_eq!(response.status, 422, "{}", response.body);
    common::forms::assert_refused_on(
        &response.body,
        "name",
        "Choose a name of at most 100 characters.",
    );
    let response = make(addr, &token, "Claude", "owner", PASSWORD).await;
    assert_eq!(response.status, 422, "{}", response.body);
    assert!(
        response.body.contains(
            r#"<p class="error" id="level-error" role="alert">Error: Choose a level.</p>"#
        ),
        "{}",
        response.body
    );

    assert_eq!(
        snapshot(&db.pool).await,
        before,
        "a refused making made a key"
    );

    db.close().await;
}

#[tokio::test]
async fn a_made_key_is_shown_once() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (id, token) = logged_in(&db.pool, &state).await;

    let response = make(addr, &token, "Claude+on+the+laptop", "change", PASSWORD).await;
    assert_eq!(response.status, 200, "{}", response.body);
    assert_eq!(response.header("cache-control"), Some("no-store"));
    let key = shown_key(&response.body).expect("the made key on the answer");
    assert!(key.starts_with(agent_keys::PREFIX), "{key}");
    assert!(
        response
            .body
            .contains("It is not shown again. If you lose it, take it away and make a new one."),
        "{}",
        response.body
    );
    // It is the key the store holds, for this account, at the level asked.
    let stored = agent_keys::find(&db.pool, &agent_keys::hash(&key).unwrap())
        .await
        .unwrap()
        .expect("the shown key is stored");
    assert_eq!(stored.account_id, id);
    assert_eq!(stored.level, Level::Change);
    // The answer lists it with the others, and the form is empty again.
    assert!(row(&response.body, "Claude on the laptop").contains("never used"));
    assert!(
        !response.body.contains("value=\"Claude"),
        "{}",
        response.body
    );

    // Never again, on the page, on the answer to the next making, or on the
    // one to taking a key away.
    let page = get(addr, PATH, Some(&token)).await;
    assert_eq!(page.status, 200);
    assert_eq!(shown_key(&page.body), None, "{}", page.body);
    let second = make(addr, &token, "Second", "read", PASSWORD).await;
    assert_eq!(second.status, 200);
    let second_key = shown_key(&second.body).unwrap();
    assert_ne!(second_key, key);
    assert!(!second.body.contains(&key));
    let taken = take_away(addr, &token, stored.id).await;
    let landed = get(addr, taken.header("location").unwrap(), Some(&token)).await;
    assert_eq!(landed.status, 200);
    assert_eq!(shown_key(&landed.body), None, "{}", landed.body);

    db.close().await;
}

#[tokio::test]
async fn the_made_key_comes_with_the_command_that_connects_claude_code() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (_, token) = logged_in(&db.pool, &state).await;

    let response = make(addr, &token, "Claude", "change", PASSWORD).await;
    assert_eq!(response.status, 200, "{}", response.body);
    assert_eq!(response.header("cache-control"), Some("no-store"));
    let key = shown_key(&response.body).expect("the made key on the answer");
    let command = connect_command(&key);
    assert_eq!(
        response.body.matches(&command).count(),
        1,
        "{command} not once in {}",
        response.body
    );
    // The key alone still comes first, for any other client, then the
    // command, with what to do with it, and the script of its Copy button.
    let alone = response
        .body
        .find(&format!(r#"<code class="key">{key}</code>"#))
        .expect("the key alone");
    assert!(alone < response.body.find(&command).unwrap());
    assert!(
        response.body.contains(
            "Paste it in a terminal on the computer where Claude Code runs, then start Claude Code again."
        ),
        "{}",
        response.body
    );
    assert!(
        response
            .body
            .contains(r#"<script src="/assets/copy.js" defer></script>"#),
        "{}",
        response.body
    );

    // The list, read again, holds neither the key nor the command.
    let page = get(addr, PATH, Some(&token)).await;
    assert_eq!(page.status, 200);
    assert!(!page.body.contains(&key), "{}", page.body);
    assert!(!page.body.contains("claude mcp"), "{}", page.body);
    assert!(!page.body.contains("/assets/copy.js"), "{}", page.body);

    db.close().await;
}

#[tokio::test]
async fn the_copy_script_is_served_with_a_validator() {
    let db = common::TestDb::new().await;
    let (addr, _) = serve(db.pool.clone()).await;
    let script = get(addr, "/assets/copy.js", None).await;
    assert_eq!(script.status, 200, "{}", script.body);
    assert_eq!(
        script.header("content-type"),
        Some("text/javascript; charset=utf-8")
    );
    assert_eq!(script.header("cache-control"), Some("no-cache"));
    assert!(script.header("etag").is_some());
    assert!(
        script.body.contains("navigator.clipboard.writeText"),
        "{}",
        script.body
    );
    assert!(
        script.body.contains("Select and copy it"),
        "{}",
        script.body
    );
    db.close().await;
}

#[tokio::test]
async fn taking_a_key_away_stops_its_exchange() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (id, token) = logged_in(&db.pool, &state).await;
    let (other, other_token) = logged_in(&db.pool, &state).await;

    let made = make(addr, &token, "Claude", "read", PASSWORD).await;
    let key = shown_key(&made.body).unwrap();
    assert_eq!(exchange(addr, &key).await, 200);
    let key_id = agent_keys::list(&db.pool, id).await.unwrap()[0].id;
    let theirs = agent_keys::create(
        &db.pool,
        other,
        "Theirs",
        Level::Read,
        OffsetDateTime::now_utc(),
    )
    .await
    .unwrap();

    // No password, and at once.
    let response = take_away(addr, &token, key_id).await;
    assert_eq!(response.status, 303, "{}", response.body);
    assert_eq!(
        response.header("location"),
        Some("/settings/agents?taken=1")
    );
    assert_eq!(exchange(addr, &key).await, 401);

    let page = get(addr, "/settings/agents?taken=1", Some(&token)).await;
    assert_eq!(page.status, 200);
    assert!(page.body.contains(TAKEN), "{}", page.body);
    assert!(
        !page.body.contains(r#"<p class="key-name">"#),
        "{}",
        page.body
    );
    let page = get(addr, PATH, Some(&token)).await;
    assert!(!page.body.contains(TAKEN), "{}", page.body);

    // Another account's key is not this one's to take away, and one already
    // taken away is not taken again: both land on the page without saying so.
    for id in [theirs.id, key_id] {
        let response = take_away(addr, &token, id).await;
        assert_eq!(response.status, 303);
        assert_eq!(response.header("location"), Some(PATH));
    }
    let listed = agent_keys::list(&db.pool, other).await.unwrap();
    assert_eq!(listed[0].revoked_at, None);
    let theirs_page = get(addr, PATH, Some(&other_token)).await;
    assert!(theirs_page.body.contains("Theirs"));

    db.close().await;
}

#[tokio::test]
async fn the_agents_page_changes_state_only_by_post_with_the_platform_origin() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (id, token) = logged_in(&db.pool, &state).await;
    let key = agent_keys::create(
        &db.pool,
        id,
        "Claude",
        Level::Read,
        OffsetDateTime::now_utc(),
    )
    .await
    .unwrap();
    let before = snapshot(&db.pool).await;
    let making = format!("name=Other&level=read&current_password={PASSWORD}");
    let taking = take_away_path(key.id);

    for origin in [
        None,
        Some("https://evil.test"),
        Some("https://platform.test.evil.test"),
    ] {
        for (target, body) in [(PATH, making.as_str()), (taking.as_str(), "")] {
            for method in ["POST", "PUT", "PATCH", "DELETE"] {
                let response = request(addr, method, target, Some(&token), origin, body).await;
                assert_eq!(response.status, 403, "{method} {target} from {origin:?}");
            }
        }
    }
    // With the platform's origin, only POST does anything: every other
    // method is not allowed, and a GET of the taking away changes nothing.
    for (target, body) in [(PATH, making.as_str()), (taking.as_str(), "")] {
        for method in ["PUT", "PATCH", "DELETE"] {
            let response = request(addr, method, target, Some(&token), Some(PLATFORM), body).await;
            assert_eq!(response.status, 405, "{method} {target}");
        }
    }
    let response = get(addr, &taking, Some(&token)).await;
    assert_eq!(response.status, 405);
    let response = get(addr, &format!("{PATH}?{making}"), Some(&token)).await;
    assert_eq!(response.status, 200);
    assert_eq!(shown_key(&response.body), None);

    // Without a session, a post goes to the deciding endpoint, as any core
    // page's.
    for (target, body) in [(PATH, making.as_str()), (taking.as_str(), "")] {
        let response = request(addr, "POST", target, None, Some(PLATFORM), body).await;
        assert_eq!(response.status, 303, "{target}");
        assert!(
            response
                .header("location")
                .unwrap()
                .starts_with("/auth/refresh?return_to="),
            "{target}"
        );
    }

    assert_eq!(
        snapshot(&db.pool).await,
        before,
        "a refused request changed a key"
    );

    db.close().await;
}

// An agent token never opens the page, in the cookie or the header: the page
// names no level, so it is closed to agents by the first card's rule.
#[tokio::test]
async fn an_agent_token_never_opens_the_agents_page() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (id, _) = logged_in(&db.pool, &state).await;
    let key = agent_keys::create(
        &db.pool,
        id,
        "Claude",
        Level::Everything,
        OffsetDateTime::now_utc(),
    )
    .await
    .unwrap();
    let agent = state.issuer.issue_agent(
        id,
        key.id,
        Level::Everything,
        Uuid::now_v7(),
        OffsetDateTime::now_utc(),
    );
    let before = snapshot(&db.pool).await;

    let page = get(addr, PATH, Some(&agent)).await;
    assert_eq!(page.status, 303);
    let page = send(
        addr,
        format!(
            "GET {PATH} HTTP/1.1\r\nHost: platform.test\r\nConnection: close\r\n\
             Authorization: Bearer {agent}\r\n\r\n"
        ),
    )
    .await;
    assert_eq!(page.status, 303);
    let response = request(
        addr,
        "POST",
        &take_away_path(key.id),
        Some(&agent),
        Some(PLATFORM),
        "",
    )
    .await;
    assert_eq!(response.status, 303);
    assert_eq!(snapshot(&db.pool).await, before);

    db.close().await;
}
