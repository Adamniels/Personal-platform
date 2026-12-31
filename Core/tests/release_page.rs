//! Settings › Release, `/settings/release`, over HTTP, through the real router
//! on a real socket and a test database: what runs, what is new on `main`
//! and how the last release went, from the folder the release program
//! shares with the core, and the page closed to anyone without a session.
//! See "The release page" in docs/core-architecture.md.

mod common;

use axum::http::header;
use platform_core::claims::Level;
use platform_core::origin::PublicOrigin;
use platform_core::registry::Registry;
use platform_core::signing_key::SigningKey;
use platform_core::{AppState, DEFAULT_ACCESS_TOKEN_LIFETIME, accounts, agent_keys, sessions};
use std::net::SocketAddr;
use std::path::{Path, PathBuf};
use time::format_description::well_known::Rfc3339;
use time::{Duration, OffsetDateTime};
use tokio::net::TcpListener;
use uuid::Uuid;

const PLATFORM: &str = "https://platform.test";
const PATH: &str = "/settings/release";
const NOTHING_YET: &str = "The release program has not written anything yet. Is it installed?";

const RUNNING: &str = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
const PREVIOUS: &str = "0f1e2d3c4b5a69788796a5b4c3d2e1f001234567";
const MAIN: &str = "c0ffee00c0ffee00c0ffee00c0ffee00c0ffee00";
const SECOND: &str = "beef0000beef0000beef0000beef0000beef0000";
const THIRD: &str = "dead0000dead0000dead0000dead0000dead0000";

// The core with the releases folder `releases_dir`, as CORE_RELEASES_DIR
// sets it, and an account logged in to it.
async fn serve(
    db: &common::TestDb,
    releases_dir: Option<PathBuf>,
) -> (SocketAddr, AppState, Uuid, String) {
    let mut state = AppState::new(
        db.pool.clone(),
        SigningKey::generate().0,
        DEFAULT_ACCESS_TOKEN_LIFETIME,
        Registry::default(),
    )
    .await
    .unwrap();
    state.releases_dir = releases_dir;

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

fn scratch() -> PathBuf {
    let dir = std::env::temp_dir().join(format!("release-page-{}", Uuid::now_v7()));
    std::fs::create_dir(&dir).unwrap();
    dir
}

fn rfc(at: OffsetDateTime) -> String {
    at.format(&Rfc3339).unwrap()
}

// The section of the page labelled by the heading with `id`.
fn section<'a>(body: &'a str, id: &str) -> &'a str {
    let start = body
        .find(&format!(r#"aria-labelledby="{id}""#))
        .unwrap_or_else(|| panic!("no section {id}: {body}"));
    let end = start + body[start..].find("</section>").unwrap();
    &body[start..end]
}

// A commit as the page shows it: its first 12 characters in mono, the whole
// one in the title.
fn shown(commit: &str) -> String {
    format!(
        r#"<code class="commit" title="{commit}">{}</code>"#,
        &commit[..12]
    )
}

// The folder as the program leaves it after releasing RUNNING, with three
// merges on main since.
fn released(dir: &Path, now: OffsetDateTime) {
    std::fs::write(
        dir.join("available"),
        format!(
            "running {RUNNING}\nprevious {PREVIOUS}\nmain {MAIN}\nchecked {}\n\
             merge {MAIN} Merge pull request #812 from the release page\n\
             merge {SECOND} Merge pull request #811 from memory search\n\
             merge {THIRD} Merge pull request #810 from habits\n",
            rfc(now - Duration::minutes(2))
        ),
    )
    .unwrap();
    std::fs::write(
        dir.join("status"),
        format!(
            "state released\ncommit {RUNNING}\nstep 9. Record\nstarted {}\nended {}\nexit 0\n\
             message released {RUNNING}\n",
            rfc(now - Duration::hours(3) - Duration::minutes(8)),
            rfc(now - Duration::hours(3)),
        ),
    )
    .unwrap();
    std::fs::write(
        dir.join("history"),
        format!(
            "{} {PREVIOUS} released\n{} {RUNNING} released\n",
            rfc(now - Duration::days(2)),
            rfc(now - Duration::hours(3)),
        ),
    )
    .unwrap();
}

#[tokio::test]
async fn the_release_page_shows_what_runs_and_what_is_new() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    let now = OffsetDateTime::now_utc().replace_nanosecond(0).unwrap();
    released(&dir, now);
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(page.status, 200, "{}", page.body);
    assert!(
        page.body.contains("<title>Release · Platform</title>"),
        "{}",
        page.body
    );
    assert!(page.body.contains("<h1>Release</h1>"), "{}", page.body);
    assert!(
        page.body
            .contains(r#"<platform-nav current="settings"></platform-nav>"#)
    );
    assert!(!page.body.contains(NOTHING_YET));

    // Running: the commit, when it was released, and the previous one.
    let running = section(&page.body, "running-title");
    assert!(running.contains(&shown(RUNNING)), "{running}");
    assert!(running.contains(">3 hours ago</time>"), "{running}");
    assert!(
        running.contains(&format!(r#"datetime="{}""#, rfc(now - Duration::hours(3)))),
        "{running}"
    );
    assert!(running.contains(&shown(PREVIOUS)), "{running}");

    // New on main: the newest, then each merge since, newest first, its
    // subject and its commit.
    let new = section(&page.body, "new-title");
    assert!(new.contains(&shown(MAIN)), "{new}");
    assert!(new.contains("3 merges"), "{new}");
    let at = |what: &str| {
        new.find(what)
            .unwrap_or_else(|| panic!("no {what} in {new}"))
    };
    let merges = [
        (MAIN, "Merge pull request #812 from the release page"),
        (SECOND, "Merge pull request #811 from memory search"),
        (THIRD, "Merge pull request #810 from habits"),
    ];
    for (commit, subject) in merges {
        assert!(
            new.contains(&format!(
                r#"<li class="merge"><span class="subject">{subject}</span>{}</li>"#,
                shown(commit)
            )),
            "{subject}: {new}"
        );
    }
    assert!(at("#812") < at("#811") && at("#811") < at("#810"));
    assert!(!new.contains("Nothing new"), "{new}");

    // Last release: its state as a status label, its commit, when it started
    // and ended, and its message.
    let last = section(&page.body, "last-title");
    assert!(
        last.contains(r#"<span class="status done">Released</span>"#),
        "{last}"
    );
    assert!(last.contains(&shown(RUNNING)), "{last}");
    assert!(last.contains(">3 hours ago</time>"), "{last}");
    assert!(
        last.contains(&format!(
            r#"datetime="{}""#,
            rfc(now - Duration::hours(3) - Duration::minutes(8))
        )),
        "{last}"
    );
    assert!(last.contains(&format!("released {RUNNING}")), "{last}");

    // When available was last checked.
    assert!(
        page.body.contains("Main last checked <time"),
        "{}",
        page.body
    );
    assert!(page.body.contains(">2 minutes ago</time>"), "{}", page.body);

    // Nothing new, and each other state's label.
    std::fs::write(
        dir.join("available"),
        format!("running {RUNNING}\nmain {RUNNING}\n"),
    )
    .unwrap();
    for (state, label) in [
        ("running", r#"<span class="status running">Running</span>"#),
        (
            "rolled_back",
            r#"<span class="status needs-you">Rolled back</span>"#,
        ),
        ("failed", r#"<span class="status failed">Failed</span>"#),
    ] {
        std::fs::write(
            dir.join("status"),
            format!("state {state}\ncommit {MAIN}\n"),
        )
        .unwrap();
        let page = get(addr, PATH, Some(&token), None).await;
        assert_eq!(page.status, 200);
        let new = section(&page.body, "new-title");
        assert!(
            new.contains("Nothing new since the running release"),
            "{new}"
        );
        assert!(!new.contains(r#"class="merges""#), "{new}");
        let last = section(&page.body, "last-title");
        assert!(last.contains(label), "{state}: {last}");
        assert!(last.contains(&shown(MAIN)), "{state}: {last}");
    }

    // Before the first release from the page there is no status.
    std::fs::remove_file(dir.join("status")).unwrap();
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(page.status, 200);
    let last = section(&page.body, "last-title");
    assert!(
        last.contains("No release has run from this page yet."),
        "{last}"
    );

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

#[tokio::test]
async fn the_release_page_says_when_nothing_is_known() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    let missing = dir.join("missing");
    let (addr_missing, _, _, token_missing) = serve(&db, Some(missing)).await;
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    let says_nothing_yet = |page: Answer, case: &str| {
        assert_eq!(page.status, 200, "{case}: {}", page.body);
        assert!(page.body.contains(NOTHING_YET), "{case}: {}", page.body);
        assert!(page.body.contains("<h1>Release</h1>"), "{case}");
        assert!(!page.body.contains("running-title"), "{case}");
    };

    // No folder.
    says_nothing_yet(
        get(addr_missing, PATH, Some(&token_missing), None).await,
        "no folder",
    );
    // A folder with no files.
    says_nothing_yet(get(addr, PATH, Some(&token), None).await, "no files");
    // Files it cannot read: folders where they should be, then files with
    // nothing the core knows, nothing at all, or bytes that are not text.
    std::fs::create_dir(dir.join("available")).unwrap();
    std::fs::create_dir(dir.join("status")).unwrap();
    says_nothing_yet(
        get(addr, PATH, Some(&token), None).await,
        "folders as files",
    );
    std::fs::remove_dir(dir.join("available")).unwrap();
    std::fs::remove_dir(dir.join("status")).unwrap();
    for (case, content) in [
        ("empty", &b""[..]),
        ("unknown lines", b"hello there\nwhat is this\n"),
        ("not text", &[0xff, 0xfe, 0x00, 0x9f, 0x92]),
    ] {
        std::fs::write(dir.join("available"), content).unwrap();
        std::fs::write(dir.join("status"), content).unwrap();
        says_nothing_yet(get(addr, PATH, Some(&token), None).await, case);
    }

    // Without the setting, as in development, it says it is not set up.
    let (addr_unset, _, _, token_unset) = serve(&db, None).await;
    let page = get(addr_unset, PATH, Some(&token_unset), None).await;
    assert_eq!(page.status, 200, "{}", page.body);
    assert!(
        page.body
            .contains("Releasing from this page is not set up on this copy."),
        "{}",
        page.body
    );

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

// Without a session the page goes to the deciding endpoint with the way
// back, as the core's other pages; an agent token, in the cookie or the
// header, is no session, so it is sent the same way, as /settings/agents
// sends it.
#[tokio::test]
async fn the_release_page_needs_a_session() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    released(&dir, OffsetDateTime::now_utc());
    let (addr, state, id, _) = serve(&db, Some(dir.clone())).await;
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
        for path in [PATH, "/settings/agents"] {
            let page = get(addr, path, cookie, bearer).await;
            assert_eq!(page.status, 303, "{path} {cookie:?} {bearer:?}");
            assert_eq!(
                page.location.as_deref(),
                Some(format!("/auth/refresh?return_to={}", path.replace('/', "%2F")).as_str()),
                "{path} {cookie:?} {bearer:?}"
            );
            assert!(!page.body.contains(&RUNNING[..12]), "{path}");
        }
    }

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}
