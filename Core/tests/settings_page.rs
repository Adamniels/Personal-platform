//! The settings page, `/settings`, over HTTP, through the real router on a
//! real socket and a test database: the account and the platform's own state
//! on one page, and the deciding endpoint without a session, as every core
//! page. See "The settings page" in docs/core-architecture.md.

mod common;

use axum::http::header;
use platform_core::claims::Level;
use platform_core::origin::PublicOrigin;
use platform_core::registry::Registry;
use platform_core::signing_key::SigningKey;
use platform_core::{AppState, DEFAULT_ACCESS_TOKEN_LIFETIME, accounts, agent_keys, sessions};
use serde_json::json;
use std::net::SocketAddr;
use std::path::PathBuf;
use time::OffsetDateTime;
use time::format_description::well_known::Rfc3339;
use tokio::net::TcpListener;
use uuid::Uuid;

const PLATFORM: &str = "https://platform.test";

// The core with the backup status read from `backup_status_file`, as
// CORE_BACKUP_STATUS_FILE sets it, and an account logged in to it.
async fn serve(
    db: &common::TestDb,
    backup_status_file: Option<PathBuf>,
) -> (SocketAddr, AppState, Uuid, String) {
    let mut state = AppState::new(
        db.pool.clone(),
        SigningKey::generate().0,
        DEFAULT_ACCESS_TOKEN_LIFETIME,
        Registry::default(),
    )
    .await
    .unwrap();
    state.backup_status_file = backup_status_file;

    let id = Uuid::now_v7();
    let now = OffsetDateTime::now_utc();
    assert!(
        accounts::create(&db.pool, id, &format!("{id}@example.com"), "x", now)
            .await
            .unwrap()
    );
    let session = sessions::start(&db.pool, id, now).await.unwrap();
    let token = state
        .issuer
        .issue(id, session.family_id, Uuid::now_v7(), now);

    let app = platform_core::app(state.clone(), PublicOrigin::parse(PLATFORM).unwrap());
    let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
    let addr = listener.local_addr().unwrap();
    tokio::spawn(async move { axum::serve(listener, app).await.unwrap() });
    (addr, state, id, token)
}

struct Answer {
    status: u16,
    location: Option<String>,
    body: String,
}

// GETs `path`, with the access cookie and the bearer header each if given,
// following no redirect.
async fn get(addr: SocketAddr, path: &str, cookie: Option<&str>, bearer: Option<&str>) -> Answer {
    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .build()
        .unwrap();
    let mut request = client.get(format!("http://{addr}{path}"));
    if let Some(token) = cookie {
        request = request.header(header::COOKIE.as_str(), format!("__Host-access={token}"));
    }
    if let Some(token) = bearer {
        request = request.header(header::AUTHORIZATION.as_str(), format!("Bearer {token}"));
    }
    let response = request.send().await.unwrap();
    let status = response.status().as_u16();
    let location = response
        .headers()
        .get(header::LOCATION.as_str())
        .map(|value| value.to_str().unwrap().to_owned());
    let body = response.text().await.unwrap();
    Answer {
        status,
        location,
        body,
    }
}

// The backup line in a page, from its <p> to its </p>.
fn backup_line(body: &str) -> Option<&str> {
    let start = body.find(r#"<p class="backup"#)?;
    let end = start + body[start..].find("</p>").unwrap() + "</p>".len();
    Some(&body[start..end])
}

// The section of the page labelled by the heading with `id`.
fn section<'a>(body: &'a str, id: &str) -> &'a str {
    let start = body
        .find(&format!(r#"aria-labelledby="{id}""#))
        .unwrap_or_else(|| panic!("no section {id}: {body}"));
    let end = start + body[start..].find("</section>").unwrap();
    &body[start..end]
}

#[tokio::test]
async fn the_settings_page_shows_the_account_and_the_system() {
    let db = common::TestDb::new().await;
    let dir = std::env::temp_dir().join(format!("settings-backup-{}", Uuid::now_v7()));
    std::fs::create_dir(&dir).unwrap();
    let file = dir.join("backup.json");
    let now = OffsetDateTime::now_utc().replace_nanosecond(0).unwrap();
    std::fs::write(
        &file,
        json!({
            "last_attempt_at": (now - time::Duration::hours(5)).format(&Rfc3339).unwrap(),
            "last_attempt_ok": true,
            "last_success_at": (now - time::Duration::hours(5)).format(&Rfc3339).unwrap(),
            "last_error": null,
        })
        .to_string(),
    )
    .unwrap();
    let (addr, _, id, token) = serve(&db, Some(file)).await;

    let page = get(addr, "/settings", Some(&token), None).await;
    assert_eq!(page.status, 200, "{}", page.body);
    assert!(
        page.body.contains("<title>Settings · Platform</title>"),
        "{}",
        page.body
    );
    assert!(page.body.contains("<h1>Settings</h1>"), "{}", page.body);

    // First a card of one row, to the list of notifications, with the number
    // the menu asked for: the page never calls the notification service.
    let told_at = page
        .body
        .find(r#"<section class="card settings-told" aria-label="Notifications">"#)
        .unwrap_or_else(|| panic!("no card Notifications: {}", page.body));
    let told = &page.body[told_at..told_at + page.body[told_at..].find("</section>").unwrap()];
    assert!(
        told.contains(concat!(
            r#"<a href="/notifications"><span class="row-words">"#,
            r#"<span class="row-name">Notifications</span>"#,
            r#"<span class="hint">What the platform has told you</span></span>"#,
            "<platform-unread></platform-unread>"
        )),
        "{told}"
    );
    assert_eq!(told.matches("<li>").count(), 1, "{told}");
    assert!(told_at < page.body.find("account-title").unwrap());

    let account = section(&page.body, "account-title");
    assert!(account.contains(&format!("{id}@example.com")), "{account}");
    for (href, name) in [
        ("/settings/password", "Change password"),
        ("/settings/agents", "Agent keys"),
        ("/auth/logout", "Log out"),
    ] {
        assert!(
            account.contains(&format!(r#"<a href="{href}">{name}"#)),
            "no {name} to {href}: {account}"
        );
    }
    assert!(
        account.contains("<platform-theme></platform-theme>"),
        "{account}"
    );
    // In the card's order: the password, the keys, notification settings, the theme, then
    // logging out.
    let at = |what: &str| account.find(what).unwrap();
    assert!(at("/settings/password") < at("/settings/agents"));
    assert!(
        account.contains(concat!(
            r#"<a href="/notifications/settings"><span class="row-words">"#,
            r#"<span class="row-name">Notification settings</span>"#,
            r#"<span class="hint">Choose what the platform tells you about</span>"#
        )),
        "no Notification settings row: {account}"
    );
    assert!(at("/settings/agents") < at("/notifications/settings"));
    assert!(at("/notifications/settings") < at("<platform-theme>"));
    assert!(at("<platform-theme>") < at("/auth/logout"));

    let system = section(&page.body, "system-title");
    let line = backup_line(system).unwrap_or_else(|| panic!("no backup line: {system}"));
    assert!(
        line.starts_with(r#"<p class="backup">Last backup <time"#),
        "{line}"
    );
    // Home leaves a backup that is fine to Settings, and says it only while
    // it needs the owner, see tests/front_page.rs.
    let home = get(addr, "/", Some(&token), None).await;
    assert_eq!(home.status, 200);
    assert_eq!(backup_line(&home.body), None, "{}", home.body);
    // The release page, with what it is for, above the login check.
    let release = r#"<a href="/settings/release"><span class="row-words"><span class="row-name">Release</span><span class="hint">Put a new version of the platform into use</span></span>"#;
    assert!(system.contains(release), "{system}");
    assert!(system.find(release).unwrap() < system.find("/canary").unwrap());
    assert!(
        system.contains(r#"<a href="/canary">Login check (Canary)"#),
        "{system}"
    );

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

// Without a session the page goes to the deciding endpoint with the way
// back, as the core's other pages; an agent token, in the cookie or the
// header, is no session, since the page names no level.
#[tokio::test]
async fn the_settings_page_needs_a_session() {
    let db = common::TestDb::new().await;
    let (addr, state, id, _) = serve(&db, None).await;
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

    for (cookie, bearer) in [
        (None, None),
        (Some(agent.as_str()), None),
        (None, Some(agent.as_str())),
    ] {
        let page = get(addr, "/settings", cookie, bearer).await;
        assert_eq!(page.status, 303, "{cookie:?} {bearer:?}");
        assert_eq!(
            page.location.as_deref(),
            Some("/auth/refresh?return_to=%2Fsettings"),
            "{cookie:?} {bearer:?}"
        );
        assert!(!page.body.contains(&id.to_string()));
    }

    db.close().await;
}

#[tokio::test]
async fn the_settings_page_leaves_out_a_backup_line_that_is_not_set_up() {
    let db = common::TestDb::new().await;
    let (addr, _, _, token) = serve(&db, None).await;

    let page = get(addr, "/settings", Some(&token), None).await;
    assert_eq!(page.status, 200, "{}", page.body);
    let system = section(&page.body, "system-title");
    assert!(!system.contains("backup"), "{system}");
    assert!(!page.body.contains(r#"class="backup"#), "{}", page.body);
    // The rest of the card stands.
    assert!(
        system.contains(r#"<a href="/canary">Login check (Canary)"#),
        "{system}"
    );

    db.close().await;
}

// The page's path, from its <nav> to its </nav>, or None.
fn page_path(body: &str) -> Option<&str> {
    let start = body.find(r#"<nav class="page-path""#)?;
    let end = start + body[start..].find("</nav>").unwrap() + "</nav>".len();
    Some(&body[start..end])
}

// The pages under Settings start with the path PageHeader draws, "Settings /
// Agent keys" or "Settings / Release", its first step a link back, above
// their title, and mark Settings in the menu. Settings itself, a page of the
// menu, has none. No page names a crumb for the menu, which draws no top bar.
#[tokio::test]
async fn the_pages_under_settings_have_a_path_back_to_it() {
    let db = common::TestDb::new().await;
    let (addr, _, _, token) = serve(&db, None).await;

    for (address, here) in [
        ("/settings/agents", "Agent keys"),
        ("/settings/release", "Release"),
        ("/settings/password", "Change password"),
    ] {
        let page = get(addr, address, Some(&token), None).await;
        assert_eq!(page.status, 200, "{address}: {}", page.body);
        assert!(
            page.body
                .contains(r#"<platform-nav current="settings"></platform-nav>"#),
            "{address}: {}",
            page.body
        );
        let path = page_path(&page.body).unwrap_or_else(|| panic!("no path on {address}"));
        assert_eq!(
            path,
            format!(
                r#"<nav class="page-path" aria-label="Where you are"><ol><li><a href="/settings">Settings</a></li><li aria-current="page"><span class="slash" aria-hidden="true">/</span>{here}</li></ol></nav>"#
            ),
            "{address}"
        );
        assert!(
            page.body.find(path).unwrap() < page.body.find("<h1").unwrap(),
            "{address}: the path is above the title"
        );
        assert!(!page.body.contains("crumb"), "{address}: {}", page.body);
    }

    let settings = get(addr, "/settings", Some(&token), None).await;
    assert_eq!(settings.status, 200);
    assert_eq!(page_path(&settings.body), None);
    assert!(!settings.body.contains("crumb"), "{}", settings.body);

    db.close().await;
}
