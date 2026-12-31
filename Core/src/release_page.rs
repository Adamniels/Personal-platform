//! Settings › Release, `/settings/release`: what runs on the hosted copy,
//! what is new on `main` since, and how the last release went, from what the
//! release program last wrote in the folder it shares with the core, read
//! when the page is asked for. No button yet. The page takes a `Session`,
//! which only a user's token opens, so an agent token never reaches it. See
//! "The release page" in docs/core-architecture.md, and src/releases.rs for
//! the reading.

use crate::backup_status::LineTime;
use crate::releases::{self, Folder, State};
use crate::session::Session;
use crate::{AppState, pages::Page};
use askama::Template;
use axum::Router;
use axum::extract::State as Shared;
use axum::response::{IntoResponse, Response};
use axum::routing::get;
use time::OffsetDateTime;

/// The page.
pub const PATH: &str = "/settings/release";

pub const NOT_SET_UP: &str = "Releasing from this page is not set up on this copy.";
pub const NOTHING_YET: &str = "The release program has not written anything yet. Is it installed?";
pub const NOT_KNOWN: &str = "not known";
pub const NOTHING_NEW: &str = "Nothing new since the running release";
pub const NO_RELEASE_YET: &str = "No release has run from this page yet.";

pub fn routes() -> Router<AppState> {
    Router::new().route(PATH, get(show))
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
    pub commit: Option<Shown>,
    pub started: Option<LineTime>,
    pub ended: Option<LineTime>,
    pub message: Option<String>,
}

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
/// rolled back as Needs you and failed as Failed, in the design's looks,
/// each with the state's own word.
pub fn label(state: Option<State>) -> (&'static str, &'static str) {
    match state {
        Some(State::Released) => ("done", "Released"),
        Some(State::Running) => ("running", "Running"),
        Some(State::RolledBack) => ("needs-you", "Rolled back"),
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
        // No status, or idle, is no release from the page yet.
        let last = folder
            .status
            .filter(|status| status.state != Some(State::Idle))
            .map(|status| {
                let (look, word) = label(status.state);
                Last {
                    look,
                    word,
                    commit: status.commit.as_ref().map(Shown::of),
                    started: at(status.started),
                    ended: at(status.ended),
                    message: status.message,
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

#[derive(Template)]
#[template(path = "release.html")]
struct ReleasePage {
    /// True when `CORE_RELEASES_DIR` is unset.
    not_set_up: bool,
    /// None when the program has written nothing the core can read.
    view: Option<View>,
}

async fn show(Shared(state): Shared<AppState>, _session: Session) -> Response {
    let page = match state.releases_dir.as_deref() {
        None => ReleasePage {
            not_set_up: true,
            view: None,
        },
        Some(dir) => {
            let folder = releases::read(dir).await;
            ReleasePage {
                not_set_up: false,
                view: View::of(folder, OffsetDateTime::now_utc()),
            }
        }
    };
    Page(page).into_response()
}
