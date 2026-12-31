//! Home, composed on the server from every feature's display data: what
//! needs the person from Dev flow and the review beside it, each in its place
//! or a visible placeholder there for a feature that could not be reached,
//! sent the wrong data or has no card, all within the display deadline. Through the real router, with a registry
//! pointing at stub features. See "What a feature exposes for the front
//! page" in docs/core-architecture.md.

mod common;

use axum::http::{StatusCode, header};
use axum::response::{IntoResponse, Response};
use common::stubs::{hanging_stub, refused_addr, stub};
use platform_core::origin::PublicOrigin;
use platform_core::registry::Registry;
use platform_core::signing_key::SigningKey;
use platform_core::{AppState, DEFAULT_ACCESS_TOKEN_LIFETIME};
use serde_json::{Value, json};
use std::net::SocketAddr;
use std::path::PathBuf;
use std::time::{Duration, Instant};
use time::OffsetDateTime;
use time::format_description::well_known::Rfc3339;
use tokio::net::TcpListener;
use uuid::Uuid;

const DEADLINE: Duration = Duration::from_millis(200);
// What the page may take beyond the deadline: verifying the token and
// rendering, on a loaded CI runner.
const MARGIN: Duration = Duration::from_millis(150);

// Review's data, as contracts/display/review.json has it.
fn review_data() -> Value {
    json!({
        "due_now": 12,
        "due_today": 18,
        "next_due_at": "2026-11-14T07:30:00Z",
        "decks": [{ "name": "Real Time Systems", "due_now": 8 }],
    })
}

// A registry entry, its display endpoint under its own prefix as the
// committed one is.
fn entry(name: &str, prefix: &str, addr: SocketAddr) -> String {
    format!(
        "[[feature]]\nname = \"{name}\"\nprefix = \"{prefix}\"\nupstream = \"http://{addr}\"\n\
         display = \"{prefix}/api/display\"\n\n"
    )
}

// The core's router on a free port, with `registry` and the short deadline.
// Returns its address and a valid access token for a fresh account id.
async fn serve(db: &common::TestDb, registry: &str) -> (SocketAddr, String, Uuid) {
    serve_with(db, registry, None, false).await
}

// The same, reading the backup status from `backup_status_file`, as
// CORE_BACKUP_STATUS_FILE sets it.
async fn serve_with_backup_status(
    db: &common::TestDb,
    registry: &str,
    backup_status_file: Option<PathBuf>,
) -> (SocketAddr, String, Uuid) {
    serve_with(db, registry, backup_status_file, false).await
}

// The same, as a copy filled with made up data when `made_up`, as DEVFLOW=1
// sets it.
async fn serve_with(
    db: &common::TestDb,
    registry: &str,
    backup_status_file: Option<PathBuf>,
    made_up: bool,
) -> (SocketAddr, String, Uuid) {
    let mut state = AppState::new(
        db.pool.clone(),
        SigningKey::generate().0,
        DEFAULT_ACCESS_TOKEN_LIFETIME,
        Registry::parse(registry).unwrap(),
    )
    .await
    .unwrap();
    state.display_deadline = DEADLINE;
    state.backup_status_file = backup_status_file;
    state.made_up = made_up;

    let account_id = Uuid::now_v7();
    let token = state.issuer.issue(
        account_id,
        Uuid::now_v7(),
        Uuid::now_v7(),
        OffsetDateTime::now_utc(),
    );

    let app = platform_core::app(state, PublicOrigin::parse("https://platform.test").unwrap());
    let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
    let addr = listener.local_addr().unwrap();
    tokio::spawn(async move { axum::serve(listener, app).await.unwrap() });
    (addr, token, account_id)
}

// GETs the front page with the access cookie and returns the status, the
// body and how long it took.
async fn front_page(addr: SocketAddr, token: &str) -> (u16, String, Duration) {
    let started = Instant::now();
    let response = reqwest::Client::new()
        .get(format!("http://{addr}/"))
        .header(header::COOKIE.as_str(), format!("__Host-access={token}"))
        .send()
        .await
        .unwrap();
    let status = response.status().as_u16();
    let body = response.text().await.unwrap();
    (status, body, started.elapsed())
}

fn json_response(body: Value) -> Response {
    axum::Json(body).into_response()
}

// Dev flow's data, as contracts/display/devflow.json has it, with `count`
// and the items given.
fn devflow_data(count: u32, first: Value) -> Value {
    json!({
        "needs": { "count": count, "first": first },
        "projects": 1,
        "stale": false,
        "needs_relink": false,
        "claude_login": "ok",
        "workers": [],
        "recent": [],
        "week": [],
    })
}

fn item(kind: &str, title: &str, feature: Option<&str>, path: &str) -> Value {
    json!({
        "kind": kind,
        "title": title,
        "project": "platform",
        "feature": feature,
        "path": path,
    })
}

// Review and Dev flow both on Home, each answering with its data.
async fn home(db: &common::TestDb, devflow: Value, review: Value) -> String {
    let (devflow, _) = stub(move || json_response(devflow.clone())).await;
    let (review, _) = stub(move || json_response(review.clone())).await;
    let registry = entry("Dev flow", "/devflow", devflow) + &entry("Review", "/review", review);
    let (addr, token, _) = serve(db, &registry).await;
    let (status, body, _) = front_page(addr, &token).await;
    assert_eq!(status, 200, "{body}");
    body
}

// One element of the page, from its opening tag to its end, which must not
// nest another of its kind.
fn piece<'a>(body: &'a str, start: &str, end: &str) -> &'a str {
    let at = body
        .find(start)
        .unwrap_or_else(|| panic!("no {start}: {body}"));
    let to = at + body[at..].find(end).unwrap() + end.len();
    &body[at..to]
}

fn needs_card(body: &str) -> &str {
    piece(body, r#"<article class="card needs"#, "</article>")
}

fn review_card(body: &str) -> &str {
    piece(body, r#"<article class="card review"#, "</article>")
}

const DEVFLOW_PLACEHOLDER: &str = r#"<article class="card unavailable"><h2>Dev flow</h2><p>Dev flow could not be reached.</p></article>"#;
const REVIEW_PLACEHOLDER: &str = r#"<article class="card unavailable"><h2>Review</h2><p>Review could not be reached.</p></article>"#;

#[tokio::test]
async fn home_lists_what_needs_the_person_and_links_to_each() {
    let db = common::TestDb::new().await;
    let first = json!([
        item(
            "merge",
            "Show the habits list",
            None,
            "/devflow?item=card/p/42"
        ),
        item(
            "decision",
            "Should the count be shown in words?",
            Some("Find your way around"),
            "/devflow?item=decision/p/717/r/0"
        ),
        item("step", "Rotate the keys", None, "/devflow?item=step/p/11"),
        item(
            "stopped",
            "A fourth, never shown",
            None,
            "/devflow?item=card/p/9"
        ),
    ]);

    let body = home(&db, devflow_data(5, first), review_data()).await;

    // The title, and the one line under it, the count of all.
    assert!(
        body.contains("<h1>Home</h1>\n<p class=\"lede\">5 things need you.</p>"),
        "{body}"
    );
    // Needs you, wide, in the outline, then Review, narrow, in one row.
    let row = body.find(r#"<div class="home-row">"#).expect(&body);
    let needs = body
        .find(r#"<article class="card needs needs-you""#)
        .expect(&body);
    let review = body.find(r#"<article class="card review"#).expect(&body);
    assert!(row < needs && needs < review, "{body}");
    let card = needs_card(&body);
    assert!(
        card.contains(r#"<h2 id="needs-title">Needs you</h2>"#),
        "{card}"
    );
    // At most three rows, in the order sent, each its title, what and where,
    // and the one word on the right, a link to its page.
    assert_eq!(card.matches("<li>").count(), 3, "{card}");
    for (href, title, what, word) in [
        (
            "/devflow?item=card/p/42",
            "Show the habits list",
            "Ready to merge · platform",
            "Merge",
        ),
        (
            "/devflow?item=decision/p/717/r/0",
            "Should the count be shown in words?",
            "Decision · Find your way around · platform",
            "Decide",
        ),
        (
            "/devflow?item=step/p/11",
            "Rotate the keys",
            "Your step · platform",
            "Do",
        ),
    ] {
        let row = format!(
            r#"<a class="need" href="{href}"><span class="title">{title}</span><span class="what">{what}</span><span class="word">{word}</span></a>"#
        );
        assert!(card.contains(&row), "{row} missing from {card}");
    }
    let order: Vec<usize> = ["habits", "count be shown", "Rotate"]
        .iter()
        .map(|title| card.find(title).unwrap())
        .collect();
    assert!(order.is_sorted(), "{card}");
    assert!(!card.contains("A fourth"), "{card}");
    // Then the whole list.
    assert!(
        card.contains(r#"<a class="action" href="/devflow">Open the whole list</a>"#),
        "{card}"
    );
    assert!(!card.contains("Everything is done"), "{card}");
    // The review beside it, its count and Start review; no list of decks.
    let review = review_card(&body);
    assert!(
        review.contains(r#"<span class="count">12</span> <span class="words">due now</span>"#),
        "{review}"
    );
    assert!(review.contains("Start review"), "{review}");
    assert!(!body.contains("Real Time Systems"), "{body}");

    // One thing is said in the singular.
    let body = home(
        &db,
        devflow_data(
            1,
            json!([item("step", "Rotate the keys", None, "/devflow")]),
        ),
        review_data(),
    )
    .await;
    assert!(
        body.contains("<p class=\"lede\">1 thing needs you.</p>"),
        "{body}"
    );

    db.close().await;
}

#[tokio::test]
async fn home_says_so_when_nothing_needs_the_person() {
    let db = common::TestDb::new().await;

    let body = home(&db, devflow_data(0, json!([])), review_data()).await;

    assert!(
        body.contains("<p class=\"lede\">Nothing needs you right now.</p>"),
        "{body}"
    );
    let card = needs_card(&body);
    // No outline, no rows, and the words for it.
    assert!(card.starts_with(r#"<article class="card needs""#), "{card}");
    assert!(!card.contains("needs-you"), "{card}");
    assert!(!card.contains("<li>"), "{card}");
    assert!(
        card.contains(
            r#"<p class="muted">Everything is done. New things show up here and as a number in the menu.</p>"#
        ),
        "{card}"
    );
    assert!(!card.contains("Open the whole list"), "{card}");
    // Review still beside it.
    assert!(review_card(&body).contains("due now"), "{body}");

    // No project connected yet: where to connect one, in place of done.
    let mut data = devflow_data(0, json!([]));
    data["projects"] = json!(0);
    let card = needs_card(&home(&db, data, review_data()).await).to_string();
    assert!(card.contains("No project connected yet"), "{card}");
    assert!(
        card.contains(r#"<a class="action" href="/devflow/projects">Connect a repository</a>"#),
        "{card}"
    );
    assert!(!card.contains("Everything is done"), "{card}");

    db.close().await;
}

// The lines that stay under Needs you: a stale picture, an expired GitHub
// link and a Claude login that is due, each taking the outline but the
// stale picture.
#[tokio::test]
async fn needs_you_keeps_the_lines_of_the_picture_the_link_and_the_login() {
    let db = common::TestDb::new().await;

    let mut data = devflow_data(0, json!([]));
    data["stale"] = json!(true);
    let card = needs_card(&home(&db, data, review_data()).await).to_string();
    assert!(
        card.contains(r#"<p class="muted">Not updated for a while</p>"#),
        "{card}"
    );
    assert!(!card.contains("needs-you"), "{card}");

    // A needed relink is counted among what needs him, as the menu counts it.
    let mut data = devflow_data(1, json!([]));
    data["needs_relink"] = json!(true);
    let body = home(&db, data, review_data()).await;
    let card = needs_card(&body);
    assert!(card.contains("needs-you"), "{card}");
    assert!(
        card.contains(
            r#"<p class="relink"><a href="/devflow/projects">Your GitHub link has expired</a></p>"#
        ),
        "{card}"
    );
    assert!(card.contains("Open the whole list"), "{card}");
    assert!(!card.contains("Everything is done"), "{card}");

    for (state, line) in [
        ("due_soon", "Your Claude login is due for renewal"),
        ("expired", "Your Claude login has expired"),
    ] {
        let mut data = devflow_data(0, json!([]));
        data["claude_login"] = json!(state);
        let card = needs_card(&home(&db, data, review_data()).await).to_string();
        assert!(card.contains("needs-you"), "{state}: {card}");
        assert!(
            card.contains(&format!(
                r#"<p class="relink"><a href="/devflow/projects">{line}</a></p>"#
            )),
            "{state}: {card}"
        );
    }
    for state in ["none", "ok"] {
        let mut data = devflow_data(0, json!([]));
        data["claude_login"] = json!(state);
        let card = needs_card(&home(&db, data, review_data()).await).to_string();
        assert!(!card.contains("Claude login"), "{state}: {card}");
        assert!(!card.contains("needs-you"), "{state}: {card}");
    }

    db.close().await;
}

#[tokio::test]
async fn home_still_shows_the_rest_when_dev_flow_is_down() {
    let db = common::TestDb::new().await;
    let (review, _) = stub(|| json_response(review_data())).await;
    let (failing, _) = stub(|| StatusCode::INTERNAL_SERVER_ERROR.into_response()).await;

    for (case, devflow) in [
        ("refused", refused_addr().await),
        ("a 500", failing),
        ("a hang", hanging_stub().await),
    ] {
        let registry = entry("Dev flow", "/devflow", devflow) + &entry("Review", "/review", review);
        let (addr, token, _) = serve(&db, &registry).await;

        let (status, body, elapsed) = front_page(addr, &token).await;

        assert_eq!(status, 200, "{case}: {body}");
        // The placeholder in Needs you's place, first in the row, alone.
        let row = piece(&body, r#"<div class="home-row">"#, "</div>");
        assert!(
            row.starts_with(&format!(
                "<div class=\"home-row\">\n  {DEVFLOW_PLACEHOLDER}"
            )),
            "{case}: {body}"
        );
        assert_eq!(body.matches("could not be reached").count(), 1, "{case}");
        assert!(!body.contains("Needs you"), "{case}: {body}");
        // Nobody can say how many things need him, so the line is left out.
        assert!(!body.contains(r#"class="lede""#), "{case}: {body}");
        // Review is still there, beside it.
        assert!(
            review_card(&body).contains(r#"<span class="count">12</span>"#),
            "{case}: {body}"
        );
        assert!(
            elapsed < DEADLINE + MARGIN,
            "{case}: took {elapsed:?} for a deadline of {DEADLINE:?}"
        );
    }

    db.close().await;
}

#[tokio::test]
async fn home_still_shows_the_rest_when_review_is_down() {
    let db = common::TestDb::new().await;
    let first = json!([item(
        "step",
        "Rotate the keys",
        None,
        "/devflow?item=step/p/11"
    )]);
    let data = devflow_data(1, first);
    let (devflow, _) = stub(move || json_response(data.clone())).await;
    let (failing, _) = stub(|| StatusCode::INTERNAL_SERVER_ERROR.into_response()).await;

    for (case, review) in [
        ("refused", refused_addr().await),
        ("a 500", failing),
        ("a hang", hanging_stub().await),
    ] {
        let registry = entry("Dev flow", "/devflow", devflow) + &entry("Review", "/review", review);
        let (addr, token, _) = serve(&db, &registry).await;

        let (status, body, elapsed) = front_page(addr, &token).await;

        assert_eq!(status, 200, "{case}: {body}");
        // Needs you first, then the placeholder in Review's place, alone.
        let card = needs_card(&body);
        assert!(card.contains("Rotate the keys"), "{case}: {card}");
        let after = &body[body.find(card).unwrap() + card.len()..];
        assert!(
            after.starts_with(&format!("\n  {REVIEW_PLACEHOLDER}\n</div>")),
            "{case}: {body}"
        );
        assert_eq!(body.matches("could not be reached").count(), 1, "{case}");
        assert!(!body.contains("Start review"), "{case}: {body}");
        assert!(body.contains("1 thing needs you."), "{case}: {body}");
        assert!(
            elapsed < DEADLINE + MARGIN,
            "{case}: took {elapsed:?} for a deadline of {DEADLINE:?}"
        );
    }

    db.close().await;
}

#[tokio::test]
async fn a_title_is_escaped_and_a_link_must_be_dev_flows_own() {
    let db = common::TestDb::new().await;
    let first = json!([
        item(
            "decision",
            r#"<script>"x"&</script>"#,
            Some("<b>bold</b>"),
            "/devflow?item=a&b=\"c\""
        ),
        item("step", "Elsewhere", None, "https://evil.test/devflow"),
        item("merge", "Climbs", None, "/devflow/../auth/logout"),
    ]);
    let mut data = devflow_data(3, first);
    data["needs"]["first"][0]["project"] = json!("<i>repo</i>");

    let body = home(&db, data, review_data()).await;
    let card = needs_card(&body);

    for raw in ["<script>", "<b>", "<i>"] {
        assert!(!card.contains(raw), "{raw} came out as markup: {card}");
    }
    assert!(
        card.contains(
            r#"<span class="title">&#60;script&#62;&#34;x&#34;&#38;&#60;/script&#62;</span>"#
        ),
        "{card}"
    );
    assert!(
        card.contains("Decision · &#60;b&#62;bold&#60;/b&#62; · &#60;i&#62;repo&#60;/i&#62;"),
        "{card}"
    );
    // Dev flow's own path is a link, its value escaped in the attribute.
    assert!(
        card.contains(r#"<a class="need" href="/devflow?item=a&#38;b=&#34;c&#34;">"#),
        "{card}"
    );
    // A path elsewhere, or one that climbs out, is drawn without a link.
    assert!(!card.contains("evil.test"), "{card}");
    assert!(!card.contains("logout"), "{card}");
    for title in ["Elsewhere", "Climbs"] {
        assert!(
            card.contains(&format!(
                r#"<div class="need"><span class="title">{title}</span>"#
            )),
            "{title}: {card}"
        );
    }
    assert_eq!(card.matches(r#"<a class="need""#).count(), 1, "{card}");

    db.close().await;
}

// Data a type does not read is the placeholder, in that feature's place.
#[tokio::test]
async fn data_of_the_wrong_shape_gets_a_placeholder() {
    let db = common::TestDb::new().await;
    let mut unknown_kind = devflow_data(0, json!([]));
    unknown_kind["needs"]["first"] = json!([item("Merge now", "A", None, "/devflow")]);
    let mut old = devflow_data(0, json!([]));
    old["waiting"] = json!(2);
    for (case, devflow, review) in [
        (
            "another feature's data",
            json!({ "active": 4 }),
            review_data(),
        ),
        ("an unknown kind", unknown_kind, review_data()),
        ("the old shape", old, review_data()),
        (
            "review's values as a list",
            devflow_data(0, json!([])),
            json!([12, 18, null, []]),
        ),
    ] {
        let expected = if case == "review's values as a list" {
            REVIEW_PLACEHOLDER
        } else {
            DEVFLOW_PLACEHOLDER
        };

        let body = home(&db, devflow, review).await;

        assert!(body.contains(expected), "{case}: {body}");
        assert_eq!(body.matches("could not be reached").count(), 1, "{case}");
    }

    db.close().await;
}

#[tokio::test]
async fn a_feature_the_core_has_no_card_for_gets_a_placeholder() {
    let db = common::TestDb::new().await;
    // Review's own data, so only the prefix decides.
    let (desk, seen) = stub(|| json_response(review_data())).await;
    let (addr, token, _) = serve(&db, &entry("Desk", "/desk", desk)).await;

    let (status, body, _) = front_page(addr, &token).await;

    assert_eq!(status, 200, "{body}");
    // In a row of its own; Home has no first row without its features.
    assert!(
        body.contains(&format!(
            "<div class=\"cards\">\n  {}",
            r#"<article class="card unavailable"><h2>Desk</h2><p>Desk could not be reached.</p></article>"#
        )),
        "{body}"
    );
    assert!(!body.contains("home-row"), "{body}");
    assert!(!body.contains("due now"), "{body}");
    assert_eq!(seen.lock().unwrap().len(), 1, "desk was asked");

    db.close().await;
}

#[tokio::test]
async fn home_asks_each_feature_with_the_persons_token() {
    let db = common::TestDb::new().await;
    let (review, seen) = stub(|| json_response(review_data())).await;
    let (addr, token, _) = serve(&db, &entry("Review", "/review", review)).await;

    let (status, body, _) = front_page(addr, &token).await;

    assert_eq!(status, 200, "{body}");
    let seen = seen.lock().unwrap().clone();
    assert_eq!(seen.len(), 1, "review was called once");
    assert_eq!(
        seen[0].get(header::AUTHORIZATION).unwrap(),
        &format!("Bearer {token}")
    );

    db.close().await;
}

#[tokio::test]
async fn the_front_page_without_display_features_still_renders() {
    let db = common::TestDb::new().await;
    let (addr, token, _) = serve(&db, "").await;

    let (status, body, _) = front_page(addr, &token).await;

    assert_eq!(status, 200, "{body}");
    assert!(body.contains("<h1>Home</h1>"), "{body}");
    assert!(!body.contains("could not be reached"), "{body}");
    assert!(!body.contains(r#"class="lede""#), "{body}");
    // Home's one script, which reads it again when the person comes back.
    assert!(
        body.contains(r#"<script src="/assets/home.js" defer></script>"#),
        "{body}"
    );

    db.close().await;
}

// The backup line, last in the page's content, only while it needs the owner:
// each such state with its dot and its words, and nothing when the last
// backup succeeded within a day or so, which Settings says. Times are whole seconds before the real now,
// since the handler reads the clock.
#[tokio::test]
async fn the_backup_line_renders_each_state() {
    let db = common::TestDb::new().await;
    let dir = std::env::temp_dir().join(format!("front-backup-{}", Uuid::now_v7()));
    std::fs::create_dir(&dir).unwrap();
    let file = dir.join("backup.json");

    let now = OffsetDateTime::now_utc().replace_nanosecond(0).unwrap();
    let rfc = |at: OffsetDateTime| at.format(&Rfc3339).unwrap();
    let five_hours_ago = now - time::Duration::hours(5);
    let two_days_ago = now - time::Duration::days(2);
    // The exact time, in UTC, as the element's datetime and title carry it.
    let time_of = |at: OffsetDateTime, ago: &str| {
        let date = at.date();
        let clock = format!("{:02}:{:02}:{:02}", at.hour(), at.minute(), at.second());
        format!(r#"<time datetime="{date}T{clock}Z" title="{date} {clock} UTC">{ago}</time>"#)
    };
    // A last_error the job never writes, to show nothing from the file is
    // rendered as it stands.
    let status = |ok: bool, success: Option<OffsetDateTime>, error: &str| {
        json!({
            "last_attempt_at": rfc(now - time::Duration::minutes(1)),
            "last_attempt_ok": ok,
            "last_success_at": success.map(rfc),
            "last_error": if ok { Value::Null } else { json!(error) },
        })
        .to_string()
    };

    let cases: Vec<(&str, Option<String>, String)> = vec![
        (
            "stale",
            Some(status(true, Some(two_days_ago), "")),
            format!(
                r#"<p class="backup attention">Last backup {}, none since</p>"#,
                time_of(two_days_ago, "2 days ago")
            ),
        ),
        (
            "failed",
            Some(status(
                false,
                Some(five_hours_ago),
                "<script>upload</script>",
            )),
            format!(
                r#"<p class="backup attention">Last backup {}, the latest attempt failed</p>"#,
                time_of(five_hours_ago, "5 hours ago")
            ),
        ),
        (
            "no success yet",
            Some(status(false, None, "<b>dump</b>")),
            r#"<p class="backup attention">No backup has succeeded yet</p>"#.into(),
        ),
        (
            "missing",
            None,
            r#"<p class="backup attention">Backup status cannot be read</p>"#.into(),
        ),
        (
            "malformed",
            Some(r#"{"last_attempt_ok": "<i>yes</i>"}"#.into()),
            r#"<p class="backup attention">Backup status cannot be read</p>"#.into(),
        ),
    ];

    for (case, content, line) in cases {
        match &content {
            Some(content) => std::fs::write(&file, content).unwrap(),
            None => {
                let _ = std::fs::remove_file(&file);
            }
        }
        let (addr, token, _) = serve_with_backup_status(&db, "", Some(file.clone())).await;

        let (status, body, _) = front_page(addr, &token).await;

        assert_eq!(status, 200, "{case}: {body}");
        assert!(body.contains(&line), "{case}: {line} missing from {body}");
        assert_eq!(
            body.matches(r#"class="backup"#).count(),
            1,
            "{case}: {body}"
        );
        // The last thing in the page's content, after the cards.
        let after = &body[body.find(&line).unwrap() + line.len()..];
        assert!(after.trim_start().starts_with("</main>"), "{case}: {body}");
        // Nothing the file holds besides its times reaches the page.
        for raw in ["<script>", "<b>", "<i>", "upload", "dump", "yes"] {
            assert!(!body.contains(raw), "{case}: {raw} in {body}");
        }
    }

    // A backup that is fine is not said on Home.
    std::fs::write(&file, status(true, Some(five_hours_ago), "")).unwrap();
    let (addr, token, _) = serve_with_backup_status(&db, "", Some(file.clone())).await;
    let (status_code, body, _) = front_page(addr, &token).await;
    assert_eq!(status_code, 200, "{body}");
    assert!(!body.contains("backup"), "{body}");
    assert!(!body.contains("Backup"), "{body}");

    // Without the setting, no line at all, whatever the file says.
    std::fs::write(&file, status(false, None, "dump")).unwrap();
    let (addr, token, _) = serve(&db, "").await;
    let (status, body, _) = front_page(addr, &token).await;
    assert_eq!(status, 200, "{body}");
    assert!(!body.contains("backup"), "{body}");
    assert!(!body.contains("Backup"), "{body}");

    std::fs::remove_dir_all(&dir).unwrap();
    db.close().await;
}

fn workers_card(body: &str) -> &str {
    let at = body
        .find(r#"<article class="card workers""#)
        .unwrap_or_else(|| panic!("no workers card: {body}"));
    let to = at + body[at..].find("</article>").unwrap() + "</article>".len();
    &body[at..to]
}

// A worker row as the fixture's are, with its state and where it leads.
fn worker(state: &str, reason: Option<&str>, path: &str) -> Value {
    json!({
        "state": state, "count": 1, "reason": reason, "doing": null, "title": null,
        "feature": null, "since": null, "until": null, "path": path,
    })
}

#[tokio::test]
async fn home_draws_each_projects_workers() {
    let db = common::TestDb::new().await;
    let fixture: Value =
        serde_json::from_str(include_str!("../../contracts/display/devflow.json")).unwrap();
    let mut data = devflow_data(0, json!([]));
    data["workers"] = fixture["workers"].clone();
    let body = home(&db, data, review_data()).await;
    let card = workers_card(&body);

    // The sum in the header, then each project by its name, its board and
    // its cards next, a problem's project first.
    assert!(card.contains(r#"<h2 id="workers-title">Workers</h2><span class="sum">1 working, 2 free, 1 on hold, 1 with a problem</span>"#), "{card}");
    assert!(
        card.contains(
            r#"<a href="/devflow/projects/01900000-0000-7000-8000-000000000010">habits</a></h3>"#
        ),
        "{card}"
    );
    assert!(
        card.contains(r#"<p class="next">4 cards next</p>"#),
        "{card}"
    );
    assert!(card.find(">habits<").unwrap() < card.find(">platform<").unwrap());
    // Each row leads where it is acted on, its state in its colours.
    assert!(card.contains(r#"<a class="worker-row" href="/devflow/running"><span class="title">Show the habits list</span><span class="line">Building for "#), "{card}");
    assert!(
        card.contains(r#"<span class="status running">Working</span>"#),
        "{card}"
    );
    assert!(card.contains(r#"<span class="title">Not heard from yet</span><span class="status failed">Problem</span>"#), "{card}");
    assert!(card.contains(r#"<span class="title">No cards to take</span><span class="line">Rotate the keys waits for you</span><span class="count">2 workers</span><span class="status idle">Free</span>"#), "{card}");
    assert!(card.contains(r#"href="/devflow/projects/01900000-0000-7000-8000-000000000011/settings#settings-schedules"><span class="title">Outside its schedule</span><span class="line">Starts by itself "#), "{card}");
    assert!(card.contains(r#"<a class="action" href="/devflow/projects">All projects</a>"#));
    // No amber: a worker never needs the person.
    assert!(!card.contains("needs-you"), "{card}");

    // A row whose path is not Dev flow's own is drawn without a link.
    let mut data = devflow_data(0, json!([]));
    data["workers"] = json!([{ "project": "<b>habits</b>", "path": "https://evil.test", "next": 0,
        "rows": [worker("free", None, "/review")] }]);
    let body = home(&db, data, review_data()).await;
    let card = workers_card(&body);
    assert!(
        card.contains("&#60;b&#62;habits&#60;/b&#62;</h3>"),
        "{card}"
    );
    assert!(card.contains(r#"<div class="worker-row"><span class="title">No cards to take</span><span class="status idle">Free</span></div>"#), "{card}");
    assert!(
        card.contains("<p class=\"next\">No cards next</p>"),
        "{card}"
    );

    // With no project the card is left out.
    let mut data = devflow_data(0, json!([]));
    data["projects"] = json!(0);
    let body = home(&db, data, review_data()).await;
    assert!(!body.contains("card workers"), "{body}");
}

fn history_row(body: &str) -> &str {
    let at = body
        .find(r#"<div class="home-row history">"#)
        .unwrap_or_else(|| panic!("no history row: {body}"));
    let to = at + body[at..].find("</div>\n").unwrap() + "</div>".len();
    &body[at..to]
}

// Dev flow's data with the fixture's lines of what happened and its week.
fn with_history() -> Value {
    let fixture: Value =
        serde_json::from_str(include_str!("../../contracts/display/devflow.json")).unwrap();
    let mut data = devflow_data(0, json!([]));
    data["recent"] = fixture["recent"].clone();
    data["week"] = fixture["week"].clone();
    data
}

#[tokio::test]
async fn home_says_what_happened_since_yesterday() {
    let db = common::TestDb::new().await;
    let body = home(&db, with_history(), review_data()).await;
    let row = history_row(&body);

    // Each line its time and what happened, the whole line a link to its
    // page, newest first; the cards merged on their own lead to the board.
    let card = &row[row.find(r#"<article class="card recent""#).unwrap()..];
    assert!(
        card.contains(r#"<h2 id="recent-title">Since yesterday</h2>"#),
        "{card}"
    );
    assert!(card.contains(r#"<a class="happened" href="/devflow/projects/01900000-0000-7000-8000-000000000011/features/701"><time datetime="2026-12-27T07:40:00+01:00">"#), "{card}");
    assert!(
        card.contains(
            r#"<span class="line">7 cards were merged in Find your way around</span></a>"#
        ),
        "{card}"
    );
    for line in [
        "Show the habits list stopped",
        "Usage in plain words was approved",
        "Settings is a page is in main",
        "2 cards were merged in habits",
    ] {
        assert!(
            card.contains(&format!(r#"<span class="line">{line}</span>"#)),
            "{card}"
        );
    }
    assert!(card.find("Find your way around").unwrap() < card.find("2 cards were").unwrap());
    // Before today a line has its date, as "26 Dec".
    assert!(
        card.contains(r#"<time datetime="2026-12-26T09:10:00+01:00">26 Dec</time>"#),
        "{card}"
    );
}

#[tokio::test]
async fn the_week_can_be_read_without_seeing_it() {
    let db = common::TestDb::new().await;
    let body = home(&db, with_history(), review_data()).await;
    let row = history_row(&body);
    let card = &row[row.find(r#"<article class="card week""#).unwrap()..];

    // The heading is the finding.
    assert!(
        card.contains(r#"<h2 id="week-title">13 cards done in 7 days</h2>"#),
        "{card}"
    );
    // Seven bars, today last, each its number and its day as text, and both
    // in words for a screen reader.
    assert_eq!(card.matches("<li>").count(), 7, "{card}");
    assert!(card.contains(r#"<li><span class="number" aria-hidden="true">2</span><span class="bar" style="--share: 28"></span><span class="day" aria-hidden="true">Mo</span><span class="said">Monday 21 Dec, 2 cards</span></li>"#), "{card}");
    assert!(
        card.contains(r#"<span class="said">Tuesday 22 Dec, 0 cards</span>"#),
        "{card}"
    );
    assert!(
        card.contains(r#"<span class="said">Wednesday 23 Dec, 1 card</span>"#),
        "{card}"
    );
    assert!(card.contains(r#"<li><span class="number" aria-hidden="true">7</span><span class="bar" style="--share: 100"></span><span class="day" aria-hidden="true">Su</span><span class="said">Sunday 27 Dec, 7 cards</span></li>"#), "{card}");
    assert!(card.find("Monday").unwrap() < card.find("Sunday").unwrap());
    // No amber: nothing here needs the person.
    assert!(!row.contains("needs-you"), "{row}");
}

#[tokio::test]
async fn home_leaves_out_both_when_there_is_nothing() {
    let db = common::TestDb::new().await;

    // Nothing since yesterday and no card in seven days: no row at all.
    let mut data = devflow_data(0, json!([]));
    data["week"] = json!(
        (21..=27)
            .map(|day| json!({ "day": format!("2026-12-{day}"), "cards": 0 }))
            .collect::<Vec<_>>()
    );
    let body = home(&db, data, review_data()).await;
    assert!(!body.contains("history"), "{body}");
    assert!(!body.contains("Since yesterday"), "{body}");
    assert!(!body.contains("cards done in"), "{body}");

    // Cards done this week but nothing since yesterday: the week alone,
    // taking the row.
    let mut data = with_history();
    data["recent"] = json!([]);
    let body = home(&db, data, review_data()).await;
    let row = history_row(&body);
    assert!(!row.contains("Since yesterday"), "{row}");
    assert!(row.contains("13 cards done in 7 days"), "{row}");

    // Something since yesterday and no card done: the list alone.
    let mut data = with_history();
    data["recent"] = json!([with_history()["recent"][1].clone()]);
    data["week"] = json!([]);
    let body = home(&db, data, review_data()).await;
    let row = history_row(&body);
    assert!(row.contains("Show the habits list stopped"), "{row}");
    assert!(!row.contains("cards done in"), "{row}");
    db.close().await;
}

// A copy filled with made up data says so on Home, in one line under the
// title's; the platform otherwise never does.
#[tokio::test]
async fn home_says_made_up_data_only_in_a_copy() {
    let db = common::TestDb::new().await;

    let (addr, token, _) = serve_with(&db, "", None, true).await;
    let (status, body, _) = front_page(addr, &token).await;
    assert_eq!(status, 200, "{body}");
    assert_eq!(
        body.matches(r#"<p class="made-up">Made up data</p>"#)
            .count(),
        1,
        "{body}"
    );
    let title = body.find("<h1>Home</h1>").unwrap();
    assert!(body.find("Made up data").unwrap() > title, "{body}");

    let (addr, token, _) = serve(&db, "").await;
    let (_, body, _) = front_page(addr, &token).await;
    assert!(!body.contains("Made up data"), "{body}");

    db.close().await;
}
