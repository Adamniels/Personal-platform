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
use platform_core::{
    AppState, DEFAULT_ACCESS_TOKEN_LIFETIME, accounts, agent_keys, password, sessions,
};
use std::net::SocketAddr;
use std::path::{Path, PathBuf};
use time::format_description::well_known::Rfc3339;
use time::{Duration, OffsetDateTime};
use tokio::net::TcpListener;
use uuid::Uuid;

const PLATFORM: &str = "https://platform.test";
const PATH: &str = "/settings/release";
const NOTHING_YET: &str = "The release program has not written anything yet. Is it installed?";
// Form encoding needs nothing escaped in these, so they are sent as they are.
const PASSWORD: &str = "the-owners-password-long-enough";
const WRONG: &str = "not-the-password-at-all";
const INCORRECT: &str = "Current password is incorrect.";
const ASKED: &str = "Release asked for. It starts within a minute.";

const RUNNING: &str = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
const PREVIOUS: &str = "0f1e2d3c4b5a69788796a5b4c3d2e1f001234567";
const MAIN: &str = "c0ffee00c0ffee00c0ffee00c0ffee00c0ffee00";
const SECOND: &str = "beef0000beef0000beef0000beef0000beef0000";
const THIRD: &str = "dead0000dead0000dead0000dead0000dead0000";

// The core with the releases folder `releases_dir`, as CORE_RELEASES_DIR
// sets it, and an account with PASSWORD logged in to it.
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
    let hash = password::hash(PASSWORD).await.unwrap();
    assert!(
        accounts::create(&db.pool, id, &format!("{id}@example.com"), &hash, now)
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
    // and ended, and how it ended.
    let last = section(&page.body, "last-title");
    assert!(
        last.contains(r#"<span class="status done">Done</span>"#),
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
    // Released says what runs, the commit in mono, rather than its message.
    assert!(
        last.contains(&format!(
            r#"<p class="release-outcome">{} is running.</p>"#,
            shown(RUNNING)
        )),
        "{last}"
    );
    assert!(!last.contains(&format!("released {RUNNING}")), "{last}");
    assert!(!last.contains("data-follow"), "{last}");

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
            r#"<span class="status needs-you">Needs you</span>"#,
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

// POSTs the release form, `commit` and `current_password`, from the
// platform's origin, with the access cookie and the bearer header each if
// given, following no redirect.
async fn post(
    addr: SocketAddr,
    cookie: Option<&str>,
    bearer: Option<&str>,
    origin: Option<&str>,
    body: &str,
) -> Answer {
    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .build()
        .unwrap();
    let mut request = client
        .post(format!("http://{addr}{PATH}"))
        .header(
            header::CONTENT_TYPE.as_str(),
            "application/x-www-form-urlencoded",
        )
        .body(body.to_owned());
    if let Some(origin) = origin {
        request = request.header(header::ORIGIN.as_str(), origin);
    }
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

// Asks for `commit` as the owner's dialog does.
async fn release(addr: SocketAddr, token: &str, commit: &str, password: &str) -> Answer {
    post(
        addr,
        Some(token),
        None,
        Some(PLATFORM),
        &format!("commit={commit}&current_password={password}"),
    )
    .await
}

// What the folder holds but the program's own files: the request, and
// anything left behind writing it.
fn written(dir: &Path) -> Vec<(String, String)> {
    let mut found: Vec<(String, String)> = std::fs::read_dir(dir)
        .unwrap()
        .map(|entry| entry.unwrap())
        .map(|entry| entry.file_name().into_string().unwrap())
        .filter(|name| !["available", "status", "history"].contains(&name.as_str()))
        .map(|name| {
            let content = std::fs::read_to_string(dir.join(&name)).unwrap_or_default();
            (name, content)
        })
        .collect();
    found.sort();
    found
}

// The opening buttons the page offers, by what they say.
fn offered(body: &str) -> (bool, bool) {
    (
        body.contains(r#"data-dialog="release-dialog""#),
        body.contains(r#"data-dialog="again-dialog""#),
    )
}

#[tokio::test]
async fn releasing_writes_the_request() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    released(&dir, OffsetDateTime::now_utc());
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    // The page offers Release, the one primary button, with its dialog: the
    // commit, the merges it brings, the backup, the password, Cancel first.
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(page.status, 200, "{}", page.body);
    assert_eq!(offered(&page.body), (true, true), "{}", page.body);
    assert!(
        page.body.contains(
            r#"<button type="button" class="primary" data-dialog="release-dialog">Release</button>"#
        ),
        "{}",
        page.body
    );
    let start = page.body.find(r#"id="release-dialog""#).unwrap();
    let dialog = &page.body[start..start + page.body[start..].find("</dialog>").unwrap()];
    assert!(
        dialog.contains(&format!(
            r#"<h2 id="release-dialog-title">Release <code class="commit">{}</code>?</h2>"#,
            &MAIN[..12]
        )),
        "{dialog}"
    );
    assert!(dialog.contains("Merge pull request #811 from memory search"));
    assert!(dialog.contains("A backup is taken before anything changes."));
    assert!(dialog.contains("Current password"));
    assert!(dialog.contains(&format!(r#"name="commit" value="{MAIN}""#)));
    let cancel = dialog.find(">Cancel</button>").unwrap();
    let confirm = dialog
        .find(r#"<button type="submit">Release</button>"#)
        .unwrap();
    assert!(cancel < confirm, "{dialog}");

    let answer = release(addr, &token, MAIN, PASSWORD).await;
    assert_eq!(answer.status, 303, "{}", answer.body);
    assert_eq!(
        answer.location.as_deref(),
        Some("/settings/release?asked=1")
    );
    assert_eq!(
        written(&dir),
        vec![("request".to_owned(), format!("release {MAIN}\n"))]
    );

    let page = get(addr, "/settings/release?asked=1", Some(&token), None).await;
    assert_eq!(page.status, 200);
    assert!(page.body.contains(ASKED), "{}", page.body);
    assert!(!page.body.contains(PASSWORD));
    // A request waits, so nothing more is offered.
    assert_eq!(offered(&page.body), (false, false), "{}", page.body);

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

#[tokio::test]
async fn the_previous_release_can_be_asked_for() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    released(&dir, OffsetDateTime::now_utc());
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    let page = get(addr, PATH, Some(&token), None).await;
    assert!(
        page.body.contains(&format!(
            r#"<button type="button" data-dialog="again-dialog">Release {} again</button>"#,
            &PREVIOUS[..12]
        )),
        "{}",
        page.body
    );
    let start = page.body.find(r#"id="again-dialog""#).unwrap();
    let dialog = &page.body[start..start + page.body[start..].find("</dialog>").unwrap()];
    assert!(
        dialog.contains(&format!(
            r#"<h2 id="again-dialog-title">Release <code class="commit">{}</code> again?</h2>"#,
            &PREVIOUS[..12]
        )),
        "{dialog}"
    );
    assert!(dialog.contains(
        "This puts the previous version back. A migration since it is not undone, so the release may refuse."
    ));
    assert!(dialog.contains(r#"<button type="submit">Release again</button>"#));

    let answer = release(addr, &token, PREVIOUS, PASSWORD).await;
    assert_eq!(answer.status, 303, "{}", answer.body);
    assert_eq!(
        answer.location.as_deref(),
        Some("/settings/release?asked=1")
    );
    assert_eq!(
        written(&dir),
        vec![("request".to_owned(), format!("release {PREVIOUS}\n"))]
    );

    // Without a previous release, the button is not offered. The program
    // has taken the request and answered it, with a `status` of its own.
    std::fs::remove_file(dir.join("request")).unwrap();
    std::fs::write(
        dir.join("status"),
        format!(
            "state released\ncommit {PREVIOUS}\nstarted {}\nended {}\nexit 0\n",
            rfc(OffsetDateTime::now_utc()),
            rfc(OffsetDateTime::now_utc()),
        ),
    )
    .unwrap();
    std::fs::write(
        dir.join("available"),
        format!("running {RUNNING}\nmain {MAIN}\n"),
    )
    .unwrap();
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(offered(&page.body), (true, false), "{}", page.body);

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

#[tokio::test]
async fn a_wrong_password_writes_nothing() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    released(&dir, OffsetDateTime::now_utc());
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    for (case, body) in [
        ("wrong", format!("commit={MAIN}&current_password={WRONG}")),
        ("empty", format!("commit={MAIN}&current_password=")),
        ("missing", format!("commit={MAIN}")),
    ] {
        let answer = post(addr, Some(&token), None, Some(PLATFORM), &body).await;
        assert_eq!(answer.status, 422, "{case}: {}", answer.body);
        common::forms::assert_refused_on(&answer.body, "current_password", INCORRECT);
        // The dialog it came from opens again, its form empty.
        assert!(
            answer.body.contains(r#"id="release-dialog" data-open"#),
            "{case}: {}",
            answer.body
        );
        assert!(!answer.body.contains(WRONG), "{case}");
        assert!(!answer.body.contains(ASKED), "{case}");
        assert_eq!(written(&dir), vec![], "{case}");
    }

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

#[tokio::test]
async fn another_commit_is_refused() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    released(&dir, OffsetDateTime::now_utc());
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    for commit in [
        // A merge on main that is not the newest, what runs, and one unknown.
        SECOND,
        RUNNING,
        "1111111111111111111111111111111111111111",
        // Not 40 lowercase hex.
        "",
        &MAIN[..12],
        &MAIN.to_uppercase(),
        &format!("{MAIN}0"),
        "release",
    ] {
        let answer = release(addr, &token, commit, PASSWORD).await;
        assert_eq!(answer.status, 422, "{commit}: {}", answer.body);
        assert!(
            answer
                .body
                .contains("Only the newest main or the previous release can be released here."),
            "{commit}: {}",
            answer.body
        );
        assert!(!answer.body.contains(ASKED), "{commit}");
        assert_eq!(written(&dir), vec![], "{commit}");
    }

    // The commit is checked against `available` as it is then: once main
    // has moved on, the one the page offered is refused.
    std::fs::write(
        dir.join("available"),
        format!("running {RUNNING}\nprevious {PREVIOUS}\nmain {SECOND}\n"),
    )
    .unwrap();
    let answer = release(addr, &token, MAIN, PASSWORD).await;
    assert_eq!(answer.status, 422, "{}", answer.body);
    assert_eq!(written(&dir), vec![]);

    // Without the setting nothing can be asked for.
    let (addr_unset, _, _, token_unset) = serve(&db, None).await;
    let answer = release(addr_unset, &token_unset, MAIN, PASSWORD).await;
    assert_eq!(answer.status, 404, "{}", answer.body);

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

#[tokio::test]
async fn nothing_is_asked_while_a_release_runs() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    let now = OffsetDateTime::now_utc();
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;
    const BUSY: &str = "A release is asked for or running. Another can be asked for when it ends.";

    // A release running.
    released(&dir, now);
    std::fs::write(
        dir.join("status"),
        format!(
            "state running\ncommit {MAIN}\nstep 3. Build\nstarted {}\n",
            rfc(now)
        ),
    )
    .unwrap();
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(page.status, 200);
    assert_eq!(offered(&page.body), (false, false), "{}", page.body);
    assert!(page.body.contains(BUSY), "{}", page.body);
    for commit in [MAIN, PREVIOUS] {
        let answer = release(addr, &token, commit, PASSWORD).await;
        assert_eq!(answer.status, 409, "{commit}: {}", answer.body);
        assert!(answer.body.contains(BUSY), "{commit}");
        assert_eq!(written(&dir), vec![], "{commit}");
    }

    // A request already there, which the program has not taken yet.
    released(&dir, now);
    std::fs::write(dir.join("request"), format!("release {PREVIOUS}\n")).unwrap();
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(offered(&page.body), (false, false), "{}", page.body);
    assert!(page.body.contains(BUSY), "{}", page.body);
    for commit in [MAIN, PREVIOUS] {
        let answer = release(addr, &token, commit, PASSWORD).await;
        assert_eq!(answer.status, 409, "{commit}: {}", answer.body);
        assert_eq!(
            written(&dir),
            vec![("request".to_owned(), format!("release {PREVIOUS}\n"))],
            "{commit}"
        );
    }

    // When main is what runs, Release is not offered, nor asked for.
    std::fs::remove_file(dir.join("request")).unwrap();
    std::fs::write(
        dir.join("available"),
        format!("running {MAIN}\nprevious {RUNNING}\nmain {MAIN}\n"),
    )
    .unwrap();
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(offered(&page.body), (false, true), "{}", page.body);
    let answer = release(addr, &token, MAIN, PASSWORD).await;
    assert_eq!(answer.status, 422, "{}", answer.body);
    assert_eq!(written(&dir), vec![]);

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

#[tokio::test]
async fn an_agent_token_never_releases() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    released(&dir, OffsetDateTime::now_utc());
    let (addr, state, id, token) = serve(&db, Some(dir.clone())).await;
    let body = format!("commit={MAIN}&current_password={PASSWORD}");

    for level in [Level::Read, Level::Change, Level::Everything] {
        let key = agent_keys::create(&db.pool, id, "Claude", level, OffsetDateTime::now_utc())
            .await
            .unwrap();
        let agent =
            state
                .issuer
                .issue_agent(id, key.id, level, Uuid::now_v7(), OffsetDateTime::now_utc());
        for (cookie, bearer) in [(Some(agent.as_str()), None), (None, Some(agent.as_str()))] {
            let answer = post(addr, cookie, bearer, Some(PLATFORM), &body).await;
            assert_eq!(answer.status, 303, "{level:?} {cookie:?} {bearer:?}");
            assert!(
                answer
                    .location
                    .as_deref()
                    .unwrap()
                    .starts_with("/auth/refresh?return_to="),
                "{level:?}"
            );
            assert_eq!(written(&dir), vec![], "{level:?}");
        }
    }

    // Nor does a post without a session, or from another origin with one.
    let answer = post(addr, None, None, Some(PLATFORM), &body).await;
    assert_eq!(answer.status, 303);
    for origin in [None, Some("https://evil.test")] {
        let answer = post(addr, Some(&token), None, origin, &body).await;
        assert_eq!(answer.status, 403, "{origin:?}");
    }
    assert_eq!(written(&dir), vec![]);

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

const STATUS_PATH: &str = "/settings/release/status";

// GETs the status route with the access cookie, and its Cache-Control.
async fn status_of(
    addr: SocketAddr,
    cookie: Option<&str>,
    bearer: Option<&str>,
) -> (Answer, String) {
    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .build()
        .unwrap();
    let mut request = client.get(format!("http://{addr}{STATUS_PATH}"));
    if let Some(token) = cookie {
        request = request.header(header::COOKIE.as_str(), format!("__Host-access={token}"));
    }
    if let Some(token) = bearer {
        request = request.header(header::AUTHORIZATION.as_str(), format!("Bearer {token}"));
    }
    let response = request.send().await.unwrap();
    let cache = response
        .headers()
        .get(header::CACHE_CONTROL.as_str())
        .map(|value| value.to_str().unwrap().to_owned())
        .unwrap_or_default();
    let status = response.status().as_u16();
    let location = response
        .headers()
        .get(header::LOCATION.as_str())
        .map(|value| value.to_str().unwrap().to_owned());
    let body = response.text().await.unwrap();
    (
        Answer {
            status,
            location,
            body,
        },
        cache,
    )
}

// The status route answers `status` as JSON, each key, and the last 200
// lines of `log`, never cached, and the steps of the whole log, so a long
// build's output never hides the first steps; it needs a session, and an
// agent token, in the cookie or the header, is sent away as from the page.
#[tokio::test]
async fn the_status_route_answers_the_file() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    let (addr, state, id, token) = serve(&db, Some(dir.clone())).await;

    // Nothing written yet: every value is null, and no request waits.
    let (answer, cache) = status_of(addr, Some(&token), None).await;
    assert_eq!(answer.status, 200, "{}", answer.body);
    assert_eq!(cache, "no-store");
    let json: serde_json::Value = serde_json::from_str(&answer.body).unwrap();
    for key in [
        "state", "commit", "step", "started", "ended", "exit", "message",
    ] {
        assert_eq!(json[key], serde_json::Value::Null, "{key}: {json}");
    }
    assert_eq!(json["log"], "");
    assert_eq!(json["steps"], serde_json::json!([]));
    assert_eq!(json["requested"], false);

    // A release running, its log longer than 200 lines.
    let started = "2026-12-31T10:00:00Z";
    std::fs::write(
        dir.join("status"),
        format!(
            "state running\ncommit {MAIN}\nstep 3. Build, as platform-hosted/<service>:{}\n\
             started {started}\nended\nexit\nmessage releasing {MAIN}, after {RUNNING}\n",
            &MAIN[..12]
        ),
    )
    .unwrap();
    let mut log = String::from("==> 1. Preflight\n==> 2. Fetch and choose\n");
    log.push_str(&format!("release: releasing {MAIN}, after {RUNNING}\n"));
    log.push_str(&format!(
        "==> 3. Build, as platform-hosted/<service>:{}\n",
        &MAIN[..12]
    ));
    for n in 0..300 {
        log.push_str(&format!("#{n} building layer {n}\n"));
    }
    std::fs::write(dir.join("log"), &log).unwrap();
    std::fs::write(dir.join("request"), format!("release {MAIN}\n")).unwrap();

    let (answer, cache) = status_of(addr, Some(&token), None).await;
    assert_eq!(answer.status, 200, "{}", answer.body);
    assert_eq!(cache, "no-store");
    let json: serde_json::Value = serde_json::from_str(&answer.body).unwrap();
    assert_eq!(json["state"], "running");
    assert_eq!(json["commit"], MAIN);
    assert_eq!(
        json["step"],
        format!("3. Build, as platform-hosted/<service>:{}", &MAIN[..12])
    );
    assert_eq!(json["started"], started);
    assert_eq!(json["ended"], serde_json::Value::Null);
    assert_eq!(json["exit"], serde_json::Value::Null);
    assert_eq!(
        json["message"],
        format!("releasing {MAIN}, after {RUNNING}")
    );
    assert_eq!(json["requested"], true);
    let tail = json["log"].as_str().unwrap();
    let lines: Vec<&str> = tail.lines().collect();
    assert_eq!(lines.len(), 200, "{tail}");
    assert_eq!(lines[0], "#100 building layer 100");
    assert_eq!(lines[199], "#299 building layer 299");
    assert_eq!(
        json["steps"],
        serde_json::json!([
            "1. Preflight",
            "2. Fetch and choose",
            format!("3. Build, as platform-hosted/<service>:{}", &MAIN[..12]),
        ])
    );

    // An ended release: its end and its exit code.
    std::fs::remove_file(dir.join("request")).unwrap();
    std::fs::write(
        dir.join("status"),
        format!(
            "state rolled_back\ncommit {MAIN}\nstep 8. Health\nstarted {started}\n\
             ended 2026-12-31T10:09:00Z\nexit 1\n\
             message rolled back: {RUNNING} is serving again, and {MAIN} is not recorded as released\n"
        ),
    )
    .unwrap();
    std::fs::write(dir.join("log"), "==> 1. Preflight\nrelease: rolled back\n").unwrap();
    let (answer, _) = status_of(addr, Some(&token), None).await;
    let json: serde_json::Value = serde_json::from_str(&answer.body).unwrap();
    assert_eq!(json["state"], "rolled_back");
    assert_eq!(json["ended"], "2026-12-31T10:09:00Z");
    assert_eq!(json["exit"], 1);
    assert_eq!(json["log"], "==> 1. Preflight\nrelease: rolled back\n");
    assert_eq!(json["requested"], false);

    // No session, or an agent token of any kind, is sent to the deciding
    // endpoint, never answered with the file.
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
        let (answer, _) = status_of(addr, cookie, bearer).await;
        assert_eq!(answer.status, 303, "{cookie:?} {bearer:?}");
        assert_eq!(
            answer.location.as_deref(),
            Some("/auth/refresh?return_to=%2Fsettings%2Frelease%2Fstatus")
        );
        assert!(!answer.body.contains("rolled_back"), "{}", answer.body);
    }

    // Without the setting there is nothing to answer.
    let (addr_unset, _, _, token_unset) = serve(&db, None).await;
    let (answer, _) = status_of(addr_unset, Some(&token_unset), None).await;
    assert_eq!(answer.status, 404, "{}", answer.body);

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

const FOLLOW_SCRIPT: &str = r#"<script src="/assets/release-follow.js" defer></script>"#;
const READ_RELEASING: &str =
    "Read &#39;Releasing&#39; in infra/hosted/README.md before releasing again.";

// A release of MAIN in `state`, after RUNNING, its log `log`.
fn release_of_main(dir: &Path, state: &str, message: &str, log: &str) {
    std::fs::write(
        dir.join("available"),
        format!(
            "running {RUNNING}\nprevious {PREVIOUS}\nmain {MAIN}\nmerge {MAIN} The release page\n"
        ),
    )
    .unwrap();
    let ended = if state == "running" {
        String::new()
    } else {
        " 2026-12-31T10:09:00Z".to_owned()
    };
    std::fs::write(
        dir.join("status"),
        format!(
            "state {state}\ncommit {MAIN}\nstep 8. Health\nstarted 2026-12-31T10:00:00Z\n\
             ended{ended}\nexit\nmessage {message}\n"
        ),
    )
    .unwrap();
    std::fs::write(dir.join("log"), log).unwrap();
}

// While a release runs the page shows its steps, the newest last and marked
// Running, its log under "Technical details", and loads the follower, which
// it gives the release's start; without JavaScript a Reload link stays. Each
// ending says how it ended and what to do, and loads no follower.
#[tokio::test]
async fn the_release_page_follows_a_release_and_shows_how_it_ended() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;
    let steps = "==> 1. Preflight\n==> 2. Fetch and choose\nrelease: releasing it\n\
                 ==> 3. Build, as platform-hosted/<service>:c0ffee00c0ff\n#1 building\n";

    release_of_main(&dir, "running", "releasing it", steps);
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(page.status, 200, "{}", page.body);
    assert!(page.body.contains(FOLLOW_SCRIPT), "{}", page.body);
    let last = section(&page.body, "last-title");
    assert!(
        last.contains(r#"data-follow data-started="2026-12-31T10:00:00Z""#),
        "{last}"
    );
    assert!(
        last.contains(r#"<span class="status running">Running</span>"#),
        "{last}"
    );
    assert!(
        last.contains(
            r#"<li class="release-step"><span class="step-title">1. Preflight</span></li>"#
        ),
        "{last}"
    );
    assert!(
        last.contains(
            r#"<li class="release-step current" aria-current="step"><span class="step-title">3. Build, as platform-hosted/&#60;service&#62;:c0ffee00c0ff</span><span class="status running">Running</span></li>"#
        ),
        "{last}"
    );
    assert!(
        last.find("1. Preflight").unwrap() < last.find("2. Fetch").unwrap()
            && last.find("2. Fetch").unwrap() < last.find("3. Build").unwrap()
    );
    assert!(
        last.contains(
            r#"<p class="release-restarting" role="status" hidden>The platform is restarting…</p>"#
        ),
        "{last}"
    );
    assert!(
        last.contains(r#"<a href="/settings/release">Reload</a>"#),
        "{last}"
    );
    assert!(
        last.contains("<summary>Technical details</summary>"),
        "{last}"
    );
    assert!(last.contains("#1 building"), "{last}");
    assert!(!last.contains(">Ended<"), "{last}");

    // A request waiting, with the last release ended, is followed too.
    release_of_main(&dir, "released", "released it", steps);
    std::fs::write(dir.join("request"), format!("release {PREVIOUS}\n")).unwrap();
    let page = get(addr, PATH, Some(&token), None).await;
    assert!(page.body.contains(FOLLOW_SCRIPT), "{}", page.body);
    assert!(section(&page.body, "last-title").contains("data-follow"));
    std::fs::remove_file(dir.join("request")).unwrap();

    // Rolled back: what runs again, and the message.
    let rolled =
        format!("rolled back: {RUNNING} is serving again, and {MAIN} is not recorded as released");
    release_of_main(
        &dir,
        "rolled_back",
        &rolled,
        &format!("{steps}release: {rolled}\n"),
    );
    let page = get(addr, PATH, Some(&token), None).await;
    assert!(!page.body.contains(FOLLOW_SCRIPT), "{}", page.body);
    let last = section(&page.body, "last-title");
    assert!(!last.contains("data-follow"), "{last}");
    assert!(!last.contains("Reload"), "{last}");
    assert!(!last.contains("release-steps"), "{last}");
    assert!(
        last.contains(r#"<span class="status needs-you">Needs you</span>"#),
        "{last}"
    );
    assert!(
        last.contains(&format!(
            r#"<p class="release-outcome">The new version did not answer, so {} is running again.</p>"#,
            shown(RUNNING)
        )),
        "{last}"
    );
    assert!(
        last.contains(&format!(r#"<p class="release-message">{rolled}</p>"#)),
        "{last}"
    );
    assert!(
        last.contains("<summary>Technical details</summary>"),
        "{last}"
    );
    assert!(!last.contains(READ_RELEASING), "{last}");

    // Failed after a backup: the message, and to read "Releasing" first.
    let failed = "nothing was started or stopped: the containers that were serving still are";
    release_of_main(
        &dir,
        "failed",
        failed,
        &format!(
            "{steps}release: the backup taken before migrating is 20261231T100300Z\nrelease: {failed}\n"
        ),
    );
    let page = get(addr, PATH, Some(&token), None).await;
    let last = section(&page.body, "last-title");
    assert!(
        last.contains(r#"<span class="status failed">Failed</span>"#),
        "{last}"
    );
    assert!(
        last.contains(&format!(r#"<p class="release-message">{failed}</p>"#)),
        "{last}"
    );
    assert!(last.contains(READ_RELEASING), "{last}");
    assert!(!last.contains("release-outcome"), "{last}");

    // Failed before any backup: the message alone.
    let refused = "Docker does not answer; start Docker Desktop and run this again";
    release_of_main(
        &dir,
        "failed",
        refused,
        &format!("==> 1. Preflight\nrelease: {refused}\n"),
    );
    let page = get(addr, PATH, Some(&token), None).await;
    let last = section(&page.body, "last-title");
    assert!(last.contains(refused), "{last}");
    assert!(!last.contains(READ_RELEASING), "{last}");

    // The follower is served as the core's other scripts.
    let script = get(addr, "/assets/release-follow.js", None, None).await;
    assert_eq!(script.status, 200);
    assert!(
        script.body.contains("/settings/release/status"),
        "{}",
        script.body
    );

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

const BUSY: &str = "A release is asked for or running. Another can be asked for when it ends.";

// Two presses at the same moment, each for a commit the page offers: one is
// taken and written, the other answered as while a release runs, and the
// request is the taken one's, never replaced.
#[tokio::test]
async fn of_two_presses_at_once_one_is_taken() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    released(&dir, OffsetDateTime::now_utc());
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    let (main, previous) = tokio::join!(
        release(addr, &token, MAIN, PASSWORD),
        release(addr, &token, PREVIOUS, PASSWORD),
    );
    let (taken, refused, commit) = match (main.status, previous.status) {
        (303, 409) => (main, previous, MAIN),
        (409, 303) => (previous, main, PREVIOUS),
        other => panic!("{other:?}: {} {}", main.body, previous.body),
    };
    assert_eq!(taken.location.as_deref(), Some("/settings/release?asked=1"));
    assert!(refused.body.contains(BUSY), "{}", refused.body);
    assert_eq!(
        written(&dir),
        vec![("request".to_owned(), format!("release {commit}\n"))]
    );

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

// The program removes `request` when it takes it and writes `status` a
// moment later: between the two, the folder says nothing waits and nothing
// runs, and the core still counts the request it wrote as waiting.
#[tokio::test]
async fn a_request_just_taken_still_counts_as_busy() {
    let db = common::TestDb::new().await;
    let dir = scratch();
    let now = OffsetDateTime::now_utc().replace_nanosecond(0).unwrap();
    released(&dir, now);
    let (addr, _, _, token) = serve(&db, Some(dir.clone())).await;

    let answer = release(addr, &token, MAIN, PASSWORD).await;
    assert_eq!(answer.status, 303, "{}", answer.body);
    std::fs::remove_file(dir.join("request")).unwrap();

    // The page offers nothing and follows the request.
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(page.status, 200);
    assert_eq!(offered(&page.body), (false, false), "{}", page.body);
    assert!(page.body.contains(BUSY), "{}", page.body);
    assert!(page.body.contains(FOLLOW_SCRIPT), "{}", page.body);
    assert!(
        section(&page.body, "last-title").contains(&format!(
            r#"data-follow data-started="{}""#,
            rfc(now - Duration::hours(3) - Duration::minutes(8))
        )),
        "{}",
        page.body
    );

    // A press is refused, and writes nothing.
    for commit in [MAIN, PREVIOUS] {
        let answer = release(addr, &token, commit, PASSWORD).await;
        assert_eq!(answer.status, 409, "{commit}: {}", answer.body);
        assert!(answer.body.contains(BUSY), "{commit}");
        assert_eq!(written(&dir), vec![], "{commit}");
    }

    // The status route says a request waits, `status` as it was.
    let (answer, _) = status_of(addr, Some(&token), None).await;
    let json: serde_json::Value = serde_json::from_str(&answer.body).unwrap();
    assert_eq!(json["requested"], true, "{json}");
    assert_eq!(json["state"], "released", "{json}");
    assert_eq!(
        json["started"],
        rfc(now - Duration::hours(3) - Duration::minutes(8))
    );

    // The program answers, here refusing it: nothing waits any more.
    std::fs::write(
        dir.join("status"),
        format!(
            "state failed\ncommit {MAIN}\nstep 1. Preflight\nstarted {}\nended {}\nexit 1\n\
             message refused\n",
            rfc(now + Duration::seconds(5)),
            rfc(now + Duration::seconds(5)),
        ),
    )
    .unwrap();
    let (answer, _) = status_of(addr, Some(&token), None).await;
    let json: serde_json::Value = serde_json::from_str(&answer.body).unwrap();
    assert_eq!(json["requested"], false, "{json}");
    let page = get(addr, PATH, Some(&token), None).await;
    assert_eq!(offered(&page.body), (true, true), "{}", page.body);

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

// What the core remembers of a request it wrote counts until `status` has
// another `started`, later or not, the program's answer, or two minutes after
// the press, whatever the folder says.
#[test]
fn it_stops_counting_when_the_program_answers_or_after_two_minutes() {
    use platform_core::release_page::Asked;
    use platform_core::releases::{Folder, State, Status};
    let pressed = OffsetDateTime::parse("2026-12-31T12:00:00Z", &Rfc3339).unwrap();
    let with = |state: State, started: &str| Folder {
        status: Some(Status {
            state: Some(state),
            started: Some(OffsetDateTime::parse(started, &Rfc3339).unwrap()),
            ..Status::default()
        }),
        ..Folder::default()
    };
    let before = with(State::Released, "2026-12-31T09:00:00Z");
    let asked = Asked::of(&before, pressed);

    // Without an answer: until two minutes after the press.
    assert!(asked.waits(&before, pressed));
    assert!(asked.waits(&before, pressed + Duration::seconds(119)));
    assert!(!asked.waits(&before, pressed + Duration::minutes(2)));
    assert!(!asked.waits(&before, pressed + Duration::hours(1)));

    // The program's answer: it runs, or it refused, each with another
    // `started`, even one earlier than before, since its clock is not ours.
    for answered in [
        with(State::Running, "2026-12-31T12:00:20Z"),
        with(State::Failed, "2026-12-31T12:00:20Z"),
        with(State::Running, "2026-12-31T08:00:00Z"),
    ] {
        assert!(!asked.waits(&answered, pressed + Duration::seconds(20)));
    }

    // Before the first release there is no `status`: the first the program
    // writes is its answer.
    let asked = Asked::of(&Folder::default(), pressed);
    assert!(asked.waits(&Folder::default(), pressed + Duration::seconds(30)));
    assert!(!asked.waits(
        &with(State::Failed, "2026-12-31T12:00:20Z"),
        pressed + Duration::seconds(30)
    ));
}
