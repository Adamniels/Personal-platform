//! Settings › Release, `/settings/release`: what runs on the hosted copy,
//! what is new on `main` since, and how the last release went, from what the
//! release program last wrote in the folder it shares with the core, read
//! when the page is asked for; and Release, which asks the program for the
//! newest `main`, or the previous release again, in a dialog that asks for
//! the current password. The answer writes `request` in the folder and the
//! program does the rest. The page and its `POST` take a `Session`, which
//! only a user's token opens, so an agent token never reaches either, and the
//! `POST` is behind the core's Origin check. See "The release page" in
//! docs/core-architecture.md, and src/releases.rs for the folder.

use crate::backup_status::LineTime;
use crate::change_password::INCORRECT_CURRENT;
use crate::pages::{FormError, Page};
use crate::releases::{self, Commit, Folder, State};
use crate::session::Session;
use crate::{AppState, accounts, password};
use askama::Template;
use axum::Json;
use axum::Router;
use axum::extract::{DefaultBodyLimit, Form, Query, State as Shared};
use axum::http::{HeaderValue, StatusCode, header};
use axum::response::{IntoResponse, Redirect, Response};
use axum::routing::get;
use serde::{Deserialize, Serialize};
use std::error::Error;
use time::format_description::well_known::Rfc3339;
use time::{Duration, OffsetDateTime};

/// The page.
pub const PATH: &str = "/settings/release";

/// How the release goes, as JSON, which the page follows a release by.
pub const STATUS_PATH: &str = "/settings/release/status";

pub const NOT_SET_UP: &str = "Releasing from this page is not set up on this copy.";
pub const NOTHING_YET: &str = "The release program has not written anything yet. Is it installed?";
pub const NOT_KNOWN: &str = "not known";
pub const NOTHING_NEW: &str = "Nothing new since the running release";
pub const NO_RELEASE_YET: &str = "No release has run from this page yet.";

/// Where an asking lands, so a reload shows the confirmation rather than
/// posting again.
const ASKED_PATH: &str = "/settings/release?asked=1";

pub const ASKED: &str = "Release asked for. It starts within a minute.";
pub const BUSY: &str = "A release is asked for or running. Another can be asked for when it ends.";
pub const NOT_OFFERED: &str = "Only the newest main or the previous release can be released here.";
pub const NOT_WRITTEN: &str = "The release could not be asked for: the core could not write in the folder it shares with the release program.";

pub fn routes() -> Router<AppState> {
    Router::new().route(STATUS_PATH, get(status)).route(
        PATH,
        get(show)
            .post(submit)
            .layer(DefaultBodyLimit::max(4 * 1024)),
    )
}

/// A commit as the page shows it: its first 12 characters, and the whole
/// one for the element's `title`.
pub struct Shown {
    pub short: String,
    pub full: String,
}

impl Shown {
    fn of(commit: &releases::Commit) -> Shown {
        Shown {
            short: commit.short().to_owned(),
            full: commit.as_str().to_owned(),
        }
    }
}

pub struct MergeRow {
    pub subject: String,
    pub commit: Shown,
}

/// The last release, as its card shows it.
pub struct Last {
    /// The status label's look, a class of `.status`, and its word.
    pub look: &'static str,
    pub word: &'static str,
    /// Whether it runs: then its steps, and the page follows it.
    pub running: bool,
    pub commit: Option<Shown>,
    pub started: Option<LineTime>,
    pub ended: Option<LineTime>,
    /// `status`'s `started` as written, which the follower compares with
    /// what the status route answers, to tell another release from this one.
    pub started_as_written: String,
    pub message: Option<String>,
    /// How it ended, in words, the commit that runs in the middle.
    pub outcome: Option<Outcome>,
    /// Whether to read "Releasing" before releasing again: a failed release
    /// that named a backup, which restoring may be the way back to.
    pub read_releasing: bool,
    /// `release.sh`'s steps, in their order, while it runs.
    pub steps: Vec<String>,
    /// The log's last lines, under "Technical details".
    pub log: Option<String>,
}

/// A sentence that names a commit: what is before it, the commit, and what
/// is after; without a commit, `without` in its place.
pub struct Outcome {
    pub before: &'static str,
    pub commit: Option<Shown>,
    pub without: &'static str,
    pub after: &'static str,
}

pub const RESTARTING: &str = "The platform is restarting…";
pub const READ_RELEASING: &str =
    "Read 'Releasing' in infra/hosted/README.md before releasing again.";

/// What the folder says, as the page shows it.
pub struct View {
    pub running: Option<Shown>,
    pub released: Option<LineTime>,
    pub previous: Option<Shown>,
    pub main: Option<Shown>,
    pub merges: Vec<MergeRow>,
    /// Whether what runs is known, without which nothing can be said new.
    pub running_known: bool,
    /// None before the first release from the page.
    pub last: Option<Last>,
    pub checked: Option<LineTime>,
}

/// The status label for a state: released as Done, running as Running,
/// rolled back as Needs you and failed as Failed, the design's five
/// statuses, each in its look and with its word.
pub fn label(state: Option<State>) -> (&'static str, &'static str) {
    match state {
        Some(State::Released) => ("done", "Done"),
        Some(State::Running) => ("running", "Running"),
        Some(State::RolledBack) => ("needs-you", "Needs you"),
        Some(State::Failed) => ("failed", "Failed"),
        Some(State::Idle) => ("idle", "Idle"),
        None => ("idle", "Not known"),
    }
}

impl View {
    /// The view of `folder` at `now`; None when it says nothing.
    pub fn of(folder: Folder, now: OffsetDateTime) -> Option<View> {
        if folder.is_empty() {
            return None;
        }
        let at = |at: Option<OffsetDateTime>| at.map(|at| LineTime::of(at, now));
        let available = folder.available.unwrap_or_default();
        let log = folder.log;
        // No status, or idle, is no release from the page yet.
        let last = folder
            .status
            .filter(|status| status.state != Some(State::Idle))
            .map(|status| {
                let (look, word) = label(status.state);
                let running = status.state == Some(State::Running);
                let outcome = match status.state {
                    Some(State::Released) => Some(Outcome {
                        before: "",
                        commit: status.commit.as_ref().map(Shown::of),
                        without: "The new version",
                        after: " is running.",
                    }),
                    // What runs after a rollback is the release before.
                    Some(State::RolledBack) => Some(Outcome {
                        before: "The new version did not answer, so ",
                        commit: available.running.as_ref().map(Shown::of),
                        without: "the previous version",
                        after: " is running again.",
                    }),
                    _ => None,
                };
                let log = log.as_ref();
                // A failed release that named the backup it took, in its
                // log or its message.
                let read_releasing = status.state == Some(State::Failed)
                    && (log.is_some_and(|log| log.names_backup)
                        || status
                            .message
                            .as_deref()
                            .is_some_and(|message| message.contains("the backup taken")));
                Last {
                    look,
                    word,
                    running,
                    commit: status.commit.as_ref().map(Shown::of),
                    started: at(status.started),
                    ended: at(status.ended),
                    started_as_written: written(status.started).unwrap_or_default(),
                    // Released says what runs, which is all its message says.
                    message: status
                        .message
                        .filter(|_| status.state != Some(State::Released)),
                    outcome,
                    read_releasing,
                    steps: if running {
                        log.map(|log| log.steps.clone()).unwrap_or_default()
                    } else {
                        Vec::new()
                    },
                    log: log.map(|log| log.tail.clone()).filter(|t| !t.is_empty()),
                }
            });
        Some(View {
            running_known: available.running.is_some(),
            running: available.running.as_ref().map(Shown::of),
            released: at(folder.released_at),
            previous: available.previous.as_ref().map(Shown::of),
            main: available.main.as_ref().map(Shown::of),
            merges: available
                .merges
                .iter()
                .map(|merge| MergeRow {
                    subject: merge.subject.clone(),
                    commit: Shown::of(&merge.commit),
                })
                .collect(),
            last,
            checked: at(available.checked),
        })
    }
}

/// How long a request this core wrote counts as waiting while the program
/// has not answered it: the program takes a request within a minute.
pub const ANSWERED_WITHIN: Duration = Duration::minutes(2);

/// A request this core wrote, remembered in memory: when it was written,
/// and the `started` that `status` had then. The program removes `request`
/// when it takes it and writes `status` a moment later, so in between the
/// folder says that nothing waits and nothing runs; the request counts as
/// waiting until `status` has another `started`, the program's answer,
/// whether it runs it or refuses it, or `ANSWERED_WITHIN` has passed.
/// `started` is compared for being another, never for being later, since
/// the program's clock is not the core's. Only one core runs, and one that
/// restarted meanwhile did so because the release runs, which `status` then
/// says.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Asked {
    at: OffsetDateTime,
    started: Option<OffsetDateTime>,
}

impl Asked {
    /// A request written at `now`, when the folder said `folder`.
    pub fn of(folder: &Folder, now: OffsetDateTime) -> Asked {
        Asked {
            at: now,
            started: started_of(folder),
        }
    }

    /// Whether, with the folder saying `folder` at `now`, the program has
    /// not answered it yet.
    pub fn waits(&self, folder: &Folder, now: OffsetDateTime) -> bool {
        now - self.at < ANSWERED_WITHIN && started_of(folder) == self.started
    }
}

fn started_of(folder: &Folder) -> Option<OffsetDateTime> {
    folder.status.as_ref().and_then(|status| status.started)
}

/// Whether a request waits: a `request` in the folder, or the one this core
/// wrote last, `asked`, which the program has not answered yet at `now`.
fn waiting(folder: &Folder, asked: Option<Asked>, now: OffsetDateTime) -> bool {
    folder.requested || asked.is_some_and(|asked| asked.waits(folder, now))
}

/// What can be asked for now: the newest `main` when it is not what runs,
/// and the previous release when there is one; neither while a release runs
/// or a request waits. The page offers these and the `POST` takes only them,
/// each from the folder as it is read then.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Offers {
    /// A release runs, by `status`, or a request waits for the program.
    pub busy: bool,
    pub release: Option<Commit>,
    pub again: Option<Commit>,
}

impl Offers {
    pub fn of(folder: &Folder, asked: Option<Asked>, now: OffsetDateTime) -> Offers {
        let busy = waiting(folder, asked, now)
            || folder
                .status
                .as_ref()
                .is_some_and(|status| status.state == Some(State::Running));
        let available = folder.available.as_ref();
        let running = available.and_then(|a| a.running.as_ref());
        let offered = |commit: Option<&Commit>| {
            commit
                .filter(|commit| !busy && Some(*commit) != running)
                .cloned()
        };
        Offers {
            busy,
            release: offered(available.and_then(|a| a.main.as_ref())),
            again: offered(available.and_then(|a| a.previous.as_ref())),
        }
    }

    /// Which of the two `commit` is, the newest `main` first.
    fn which(&self, commit: &Commit) -> Option<Which> {
        if self.release.as_ref() == Some(commit) {
            Some(Which::Release)
        } else if self.again.as_ref() == Some(commit) {
            Some(Which::Again)
        } else {
            None
        }
    }
}

/// The two dialogs.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Which {
    Release,
    Again,
}

impl Which {
    /// The dialog's name in the page, its id `<name>-dialog`.
    pub fn id(self) -> &'static str {
        match self {
            Which::Release => "release",
            Which::Again => "again",
        }
    }
}

#[derive(Template)]
#[template(path = "release.html")]
struct ReleasePage {
    /// True when `CORE_RELEASES_DIR` is unset.
    not_set_up: bool,
    /// None when the program has written nothing the core can read.
    view: Option<View>,
    /// The newest `main` and the previous release, when each is offered.
    release: Option<Shown>,
    again: Option<Shown>,
    busy: bool,
    /// The dialog a refused password opens again, with its error.
    open: Option<Which>,
    error: Option<FormError<'static>>,
    /// Why an asking was refused, above the cards.
    refused: Option<&'static str>,
    asked: bool,
}

impl ReleasePage {
    /// The page for `folder` at `now`, `asked` the request this core wrote
    /// last, if any.
    fn of(folder: Option<Folder>, asked: Option<Asked>, now: OffsetDateTime) -> ReleasePage {
        let mut page = ReleasePage {
            not_set_up: folder.is_none(),
            view: None,
            release: None,
            again: None,
            busy: false,
            open: None,
            error: None,
            refused: None,
            asked: false,
        };
        if let Some(folder) = folder {
            let offers = Offers::of(&folder, asked, now);
            page.release = offers.release.as_ref().map(Shown::of);
            page.again = offers.again.as_ref().map(Shown::of);
            page.busy = offers.busy;
            page.view = View::of(folder, now);
        }
        page
    }

    // Whether the dialog `id`, `release` or `again`, opens with the page.
    fn is_open(&self, id: &str) -> bool {
        self.open.map(Which::id) == Some(id)
    }

    // The password's error, in the dialog it came from only.
    fn error_in(&self, id: &str) -> Option<&'static str> {
        if self.is_open(id) {
            crate::pages::error_on(&self.error, "current_password")
        } else {
            None
        }
    }
}

#[derive(Deserialize)]
struct ShownQuery {
    asked: Option<String>,
}

// Every field may be missing, so a form without one is refused rather than
// answered with axum's bare 422.
#[derive(Deserialize)]
struct ReleaseForm {
    #[serde(default)]
    commit: String,
    #[serde(default)]
    current_password: String,
}

async fn folder(state: &AppState) -> Option<Folder> {
    match state.releases_dir.as_deref() {
        None => None,
        Some(dir) => Some(releases::read(dir).await),
    }
}

async fn show(
    Shared(state): Shared<AppState>,
    _session: Session,
    Query(query): Query<ShownQuery>,
) -> Response {
    let asked = *state.release_asked.lock().await;
    let mut page = ReleasePage::of(folder(&state).await, asked, OffsetDateTime::now_utc());
    page.asked = query.asked.is_some() && !page.not_set_up;
    Page(page).into_response()
}

/// Whether `current` is the password of the account `session` belongs to,
/// as the agent keys page checks it: an account that is gone or not active
/// gets the same answer as a wrong password, after a hash has been verified.
async fn password_matches(
    state: &AppState,
    session: &Session,
    current: &str,
) -> Result<bool, Box<dyn Error + Send + Sync>> {
    let Some(account) = accounts::find_by_id(&state.pool, session.account_id).await? else {
        password::verify(current, &state.dummy_hash).await?;
        return Ok(false);
    };
    Ok(password::verify(current, &account.password_hash).await? && account.is_active())
}

// The checks in the order of what they cost: the folder, read again now,
// says whether anything can be asked for and whether the commit is one of
// the two offered; then the password. Only then is `request` written, and the
// answer is a redirect to the confirmation, so a reload does not post again.
// A refusal is the page again, never with the password in it, and nothing of
// the password is logged. `Session` comes before the form, so a request
// without one is sent away before its body is read. What the core remembers
// of the request it wrote last is held from the check to the write, so two
// presses at once are taken one after the other and the second finds the
// first waiting; the link in `write_request` refuses one the folder has
// whatever writes it.
async fn submit(
    Shared(state): Shared<AppState>,
    session: Session,
    Form(form): Form<ReleaseForm>,
) -> Response {
    let Some(dir) = state.releases_dir.clone() else {
        let page = ReleasePage::of(None, None, OffsetDateTime::now_utc());
        return (StatusCode::NOT_FOUND, Page(page)).into_response();
    };
    let mut asked = state.release_asked.lock().await;
    let now = OffsetDateTime::now_utc();
    let folder = releases::read(&dir).await;
    let offers = Offers::of(&folder, *asked, now);
    let remembered = *asked;
    let refused = |status: StatusCode, message: &'static str, folder: Folder| {
        let mut page = ReleasePage::of(Some(folder), remembered, OffsetDateTime::now_utc());
        page.refused = Some(message);
        (status, Page(page)).into_response()
    };
    if offers.busy {
        return refused(StatusCode::CONFLICT, BUSY, folder);
    }
    let commit = Commit::parse(&form.commit);
    let Some((commit, which)) = commit.and_then(|c| offers.which(&c).map(|which| (c, which)))
    else {
        return refused(StatusCode::UNPROCESSABLE_ENTITY, NOT_OFFERED, folder);
    };
    match password_matches(&state, &session, &form.current_password).await {
        Ok(true) => {}
        Ok(false) => {
            let mut page = ReleasePage::of(Some(folder), remembered, OffsetDateTime::now_utc());
            page.open = Some(which);
            page.error = Some(FormError::on("current_password", INCORRECT_CURRENT));
            return (StatusCode::UNPROCESSABLE_ENTITY, Page(page)).into_response();
        }
        Err(err) => {
            eprintln!("checking the password for a release failed: {err}");
            return (StatusCode::INTERNAL_SERVER_ERROR, "Internal server error\n").into_response();
        }
    }
    match releases::write_request(&dir, &commit).await {
        Ok(()) => {
            // As the folder was before the write, so the program's first
            // `status` after it is its answer.
            *asked = Some(Asked::of(&folder, OffsetDateTime::now_utc()));
            println!("release of {} asked for", commit.as_str());
            Redirect::to(ASKED_PATH).into_response()
        }
        // Another request was written since the folder was read: it waits,
        // and this one is answered as while a release runs.
        Err(err) if err.kind() == std::io::ErrorKind::AlreadyExists => {
            let folder = releases::read(&dir).await;
            refused(StatusCode::CONFLICT, BUSY, folder)
        }
        Err(err) => {
            eprintln!(
                "could not write the release request in {}: {err}",
                dir.display()
            );
            let folder = releases::read(&dir).await;
            refused(StatusCode::INTERNAL_SERVER_ERROR, NOT_WRITTEN, folder)
        }
    }
}

/// What the status route answers: `status` as the program wrote it, each
/// value null when it is not known, the last lines of `log`, its steps, and
/// whether a request waits, which the page's follower keeps asking through.
#[derive(Serialize)]
struct StatusAnswer {
    state: Option<&'static str>,
    commit: Option<String>,
    step: Option<String>,
    started: Option<String>,
    ended: Option<String>,
    exit: Option<i32>,
    message: Option<String>,
    log: String,
    steps: Vec<String>,
    requested: bool,
}

impl StatusAnswer {
    /// The answer for `folder` at `now`: a request waits as the page counts
    /// it, the one this core wrote, `asked`, included while unanswered.
    fn of(folder: Folder, asked: Option<Asked>, now: OffsetDateTime) -> StatusAnswer {
        let requested = waiting(&folder, asked, now);
        let status = folder.status.unwrap_or_default();
        let log = folder.log.unwrap_or_default();
        StatusAnswer {
            state: status.state.map(State::as_str),
            commit: status.commit.map(|commit| commit.as_str().to_owned()),
            step: status.step,
            started: written(status.started),
            ended: written(status.ended),
            exit: status.exit,
            message: status.message,
            log: log.tail,
            steps: log.steps,
            requested,
        }
    }
}

/// `GET /settings/release/status`: how the release goes, for the page's
/// follower, read anew on every ask and never kept by the browser. It takes
/// a `Session`, as the page does, so an agent token never reaches it.
async fn status(Shared(state): Shared<AppState>, _session: Session) -> Response {
    let Some(dir) = state.releases_dir.as_deref() else {
        return (StatusCode::NOT_FOUND, "Not found\n").into_response();
    };
    let asked = *state.release_asked.lock().await;
    let answer = StatusAnswer::of(releases::read(dir).await, asked, OffsetDateTime::now_utc());
    (
        [(header::CACHE_CONTROL, HeaderValue::from_static("no-store"))],
        Json(answer),
    )
        .into_response()
}

// A time as `status` writes it and the status route answers it, RFC 3339.
fn written(at: Option<OffsetDateTime>) -> Option<String> {
    at.and_then(|at| at.format(&Rfc3339).ok())
}
