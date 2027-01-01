//! The folder the core shares with the release program, for Settings ›
//! Release: what the program last wrote there, `available`, `status` and
//! `history`, read when the page is asked for. Each file is plain text, one
//! value per line, a key and its value after the first space; a line with a
//! key the core does not know is ignored, a value that is missing or does
//! not read is "not known", and nothing is read past 64 KiB. Reading never
//! fails the page and never waits: a file that is missing, not a regular
//! file, or holds nothing the core knows is "not known". See "The release
//! page" in docs/core-architecture.md, and "Releasing from a page" in
//! infra/hosted/README.md for the files.

use std::ffi::OsString;
use std::io::SeekFrom;
use std::path::{Path, PathBuf};
use time::OffsetDateTime;
use time::format_description::well_known::Rfc3339;
use tokio::io::{AsyncReadExt, AsyncSeekExt};

/// The setting naming the folder, an absolute path: `/releases` in the
/// hosted copy. Unset, as in development, nothing is read and the page says
/// releasing from it is not set up.
pub const SETTING: &str = "CORE_RELEASES_DIR";

/// The most of a file that is read. `available` holds a line per merge since
/// the running release, about a hundred bytes each, so this is several
/// hundred merges.
pub const MAX_BYTES: usize = 64 * 1024;

/// The files' names in the folder.
pub const AVAILABLE: &str = "available";
pub const STATUS: &str = "status";
pub const HISTORY: &str = "history";
/// The release's output, which the page and the status route show.
pub const LOG: &str = "log";
/// The core's one file there, the request it writes for the program.
pub const REQUEST: &str = "request";

/// The path from the setting's value: None when unset, refused when not
/// absolute, so a typo cannot quietly turn the page off.
pub fn setting(value: Option<OsString>) -> Result<Option<PathBuf>, String> {
    let Some(value) = value else {
        return Ok(None);
    };
    let path = PathBuf::from(value);
    if !path.is_absolute() {
        return Err(format!(
            "{SETTING}='{}' is not an absolute path",
            path.display()
        ));
    }
    Ok(Some(path))
}

/// A commit as the program writes it: its 40 lowercase hex characters.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Commit(String);

impl Commit {
    /// The commit `text` names, or None when it is not 40 lowercase hex.
    pub fn parse(text: &str) -> Option<Commit> {
        let hex = |c: char| c.is_ascii_digit() || ('a'..='f').contains(&c);
        (text.len() == 40 && text.chars().all(hex)).then(|| Commit(text.to_owned()))
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }

    /// Its first 12 characters, as the images are tagged and the page shows it.
    pub fn short(&self) -> &str {
        &self.0[..12]
    }
}

/// A merge on `main` since the running release.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Merge {
    pub commit: Commit,
    pub subject: String,
}

/// What `available` says, each value None when it is missing or does not
/// read.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Available {
    pub running: Option<Commit>,
    pub previous: Option<Commit>,
    pub main: Option<Commit>,
    pub checked: Option<OffsetDateTime>,
    /// Newest first, as the program writes them.
    pub merges: Vec<Merge>,
}

/// A release's state, as `status` says it.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum State {
    Idle,
    Running,
    Released,
    RolledBack,
    Failed,
}

impl State {
    fn parse(text: &str) -> Option<State> {
        Some(match text {
            "idle" => State::Idle,
            "running" => State::Running,
            "released" => State::Released,
            "rolled_back" => State::RolledBack,
            "failed" => State::Failed,
            _ => return None,
        })
    }

    /// The state as `status` writes it.
    pub fn as_str(self) -> &'static str {
        match self {
            State::Idle => "idle",
            State::Running => "running",
            State::Released => "released",
            State::RolledBack => "rolled_back",
            State::Failed => "failed",
        }
    }
}

/// What `status` says, each value None when it is missing or does not read.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Status {
    pub state: Option<State>,
    pub commit: Option<Commit>,
    pub step: Option<String>,
    pub started: Option<OffsetDateTime>,
    pub ended: Option<OffsetDateTime>,
    pub exit: Option<i32>,
    pub message: Option<String>,
}

/// What the folder says, read at once when the page is asked for.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Folder {
    /// None when the file is missing, cannot be read or holds no line the
    /// core knows.
    pub available: Option<Available>,
    /// The same, for `status`. No `status` is also what the program writes
    /// before its first request.
    pub status: Option<Status>,
    /// When the running release was released, from the newest `released`
    /// line of `history` for it, or `status` when that is the release.
    pub released_at: Option<OffsetDateTime>,
    /// Whether a `request` is there, which the program has not taken yet:
    /// anything at the path counts, since the program takes or refuses it.
    pub requested: bool,
    /// The release's output, None when there is no `log`.
    pub log: Option<Log>,
}

impl Folder {
    /// Whether the program has written anything the core can read.
    pub fn is_empty(&self) -> bool {
        self.available.is_none() && self.status.is_none()
    }
}

// The lines of `content`, at most MAX_BYTES of it: a line cut at the limit is
// left out, so a value is never read half. Bytes that are not UTF-8 are
// replaced, and so fail whatever check their value has.
fn lines(content: &[u8]) -> Vec<String> {
    let content = if content.len() > MAX_BYTES {
        let kept = &content[..MAX_BYTES];
        match kept.iter().rposition(|&b| b == b'\n') {
            Some(end) => &kept[..end],
            None => &[][..],
        }
    } else {
        content
    };
    String::from_utf8_lossy(content)
        .split('\n')
        .map(|line| line.strip_suffix('\r').unwrap_or(line).to_owned())
        .collect()
}

// A line's key and its value: what is before the first space, and what is
// after it, None when there is nothing, as the program writes an empty value.
fn key_value(line: &str) -> (&str, Option<&str>) {
    match line.split_once(' ') {
        Some((key, value)) if !value.trim().is_empty() => (key, Some(value.trim_end())),
        Some((key, _)) => (key, None),
        None => (line, None),
    }
}

fn time_of(text: &str) -> Option<OffsetDateTime> {
    OffsetDateTime::parse(text, &Rfc3339).ok()
}

/// What `available`'s `content` says, or None when no line of it is one the
/// core knows. A key given twice keeps the first value that reads.
pub fn available(content: &[u8]) -> Option<Available> {
    let mut file = Available::default();
    let mut known = false;
    for line in lines(content) {
        let (key, value) = key_value(&line);
        let first = |slot: &mut Option<Commit>| {
            if slot.is_none() {
                *slot = value.and_then(Commit::parse);
            }
        };
        match key {
            "running" => first(&mut file.running),
            "previous" => first(&mut file.previous),
            "main" => first(&mut file.main),
            "checked" => {
                if file.checked.is_none() {
                    file.checked = value.and_then(time_of);
                }
            }
            "merge" => {
                let merge = value.and_then(|value| {
                    let (commit, subject) = value.split_once(' ').unwrap_or((value, ""));
                    Some(Merge {
                        commit: Commit::parse(commit)?,
                        subject: subject.trim().to_owned(),
                    })
                });
                // A merge that does not read is left out, the rest kept.
                file.merges.extend(merge);
            }
            _ => continue,
        }
        known = true;
    }
    known.then_some(file)
}

/// What `status`'s `content` says, or None when no line of it is one the
/// core knows. A key given twice keeps the first value that reads.
pub fn status(content: &[u8]) -> Option<Status> {
    fn first<T>(slot: &mut Option<T>, value: Option<T>) {
        if slot.is_none() {
            *slot = value;
        }
    }
    let mut file = Status::default();
    let mut known = false;
    for line in lines(content) {
        let (key, value) = key_value(&line);
        match key {
            "state" => first(&mut file.state, value.and_then(State::parse)),
            "commit" => first(&mut file.commit, value.and_then(Commit::parse)),
            "step" => first(&mut file.step, value.map(str::to_owned)),
            "started" => first(&mut file.started, value.and_then(time_of)),
            "ended" => first(&mut file.ended, value.and_then(time_of)),
            "exit" => first(&mut file.exit, value.and_then(|v| v.parse().ok())),
            "message" => first(&mut file.message, value.map(str::to_owned)),
            _ => continue,
        }
        known = true;
    }
    known.then_some(file)
}

/// How many of the log's last lines the page and the status route show.
pub const LOG_LINES: usize = 200;

/// The most of `log` that is read for its steps. A release's whole output,
/// a build's included, is a few MiB; past this the later steps are not
/// known, and its last lines are still read from its end.
pub const MAX_LOG_BYTES: u64 = 64 * 1024 * 1024;

/// The most of a line of `log` that is looked at for its step.
const MAX_LINE: usize = 4 * 1024;

/// The words a `release:` line names the backup with, as `release.sh` says
/// "the backup taken before migrating is …" or "the backup taken at the
/// start is …" when restoring it may be the way back.
const BACKUP_NAMED: &[u8] = b"the backup taken";

/// What `log`, the release's output, says.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Log {
    /// Each step `release.sh` printed, in its order: its `==> ` lines,
    /// without the `==> `.
    pub steps: Vec<String>,
    /// Its last `LOG_LINES` lines, each with its newline, from its last
    /// `MAX_BYTES`.
    pub tail: String,
    /// Whether a `release:` line of it names a backup.
    pub names_backup: bool,
}

// One line of the log, without its newline, put to `log`.
fn scan_line(line: &[u8], log: &mut Log) {
    let line = &line[..line.len().min(MAX_LINE)];
    let line = line.strip_suffix(b"\r").unwrap_or(line);
    if let Some(step) = line.strip_prefix(b"==> ") {
        log.steps
            .push(String::from_utf8_lossy(step).trim_end().to_owned());
    } else if line.starts_with(b"release: ")
        && line
            .windows(BACKUP_NAMED.len())
            .any(|words| words == BACKUP_NAMED)
    {
        log.names_backup = true;
    }
}

// The last LOG_LINES lines of `content`, each with its newline, a last line
// without one counted too.
fn tail_of(content: &[u8]) -> String {
    let text = String::from_utf8_lossy(content);
    let mut ends: Vec<usize> = text.match_indices('\n').map(|(at, _)| at).collect();
    if !text.is_empty() && !text.ends_with('\n') {
        ends.push(text.len());
    }
    if ends.len() <= LOG_LINES {
        return text.into_owned();
    }
    let start = ends[ends.len() - LOG_LINES - 1] + 1;
    text[start..].to_owned()
}

/// What `log` in `dir` says now, or None when it is missing, not a regular
/// file or cannot be read: its steps from its first `MAX_LOG_BYTES`, read in
/// pieces so a long output is never held whole, and its last lines.
pub async fn read_log(dir: &Path) -> Option<Log> {
    let path = dir.join(LOG);
    match read_log_at(&path).await {
        Ok(log) => Some(log),
        Err(err) if err.kind() == std::io::ErrorKind::NotFound => None,
        Err(err) => {
            eprintln!("could not read {}: {err}", path.display());
            None
        }
    }
}

async fn read_log_at(path: &Path) -> std::io::Result<Log> {
    use tokio::io::AsyncBufReadExt;
    let metadata = tokio::fs::metadata(path).await?;
    if !metadata.is_file() {
        return Err(std::io::Error::other("not a regular file"));
    }
    let file = tokio::fs::File::open(path).await?;
    let mut reader = tokio::io::BufReader::new(file.take(MAX_LOG_BYTES));
    let mut log = Log::default();
    // A line is gathered up to MAX_LINE and the rest of it skipped.
    let mut line = Vec::new();
    loop {
        let buffer = reader.fill_buf().await?;
        if buffer.is_empty() {
            break;
        }
        let (taken, ended) = match buffer.iter().position(|&b| b == b'\n') {
            Some(at) => (at + 1, true),
            None => (buffer.len(), false),
        };
        let piece = &buffer[..taken - usize::from(ended)];
        let room = MAX_LINE.saturating_sub(line.len());
        line.extend_from_slice(&piece[..piece.len().min(room)]);
        reader.consume(taken);
        if ended {
            scan_line(&line, &mut log);
            line.clear();
        }
    }
    if !line.is_empty() {
        scan_line(&line, &mut log);
    }
    // The file is renamed into place, never written in place, so the end
    // read now is of the same file, or of a newer one with more steps.
    let content = read_bounded(path, true).await?;
    log.tail = tail_of(&content);
    Ok(log)
}

/// When `history`'s `content` last says `commit` was released: its newest
/// `<time> <commit> released` line, the program appending one per release.
pub fn released_at(content: &[u8], commit: &Commit) -> Option<OffsetDateTime> {
    lines(content).iter().rev().find_map(|line| {
        let mut words = line.split(' ');
        let (at, of, state) = (words.next()?, words.next()?, words.next()?);
        (of == commit.as_str() && state == "released")
            .then(|| time_of(at))
            .flatten()
    })
}

/// What the folder at `dir` says now. Each file is read once, at most
/// `MAX_BYTES`, `history` its last; a problem reading one is logged, once a
/// load, and that file is not known.
pub async fn read(dir: &Path) -> Folder {
    let available = read_file(&dir.join(AVAILABLE), false)
        .await
        .and_then(|content| available(&content));
    let status = read_file(&dir.join(STATUS), false)
        .await
        .and_then(|content| status(&content));
    let running = available.as_ref().and_then(|a| a.running.clone());
    let released_at = match &running {
        None => None,
        Some(running) => {
            let from_history = read_file(&dir.join(HISTORY), true)
                .await
                .and_then(|content| released_at(&content, running));
            from_history.or_else(|| {
                let status = status.as_ref()?;
                (status.state == Some(State::Released) && status.commit.as_ref() == Some(running))
                    .then_some(status.ended)
                    .flatten()
            })
        }
    };
    Folder {
        available,
        status,
        released_at,
        requested: requested(dir).await,
        log: read_log(dir).await,
    }
}

// Whether anything is at `request`, a link or a folder included, without
// following it. A problem looking, other than nothing there, counts as a
// request waiting, so nothing more is asked for while it is not known.
async fn requested(dir: &Path) -> bool {
    match tokio::fs::symlink_metadata(dir.join(REQUEST)).await {
        Ok(_) => true,
        Err(err) if err.kind() == std::io::ErrorKind::NotFound => false,
        Err(err) => {
            eprintln!("could not look for {}: {err}", dir.join(REQUEST).display());
            true
        }
    }
}

/// Asks the program for a release of `commit`: `request` in `dir`, as
/// `release <commit>` and a newline, written to a temporary file there,
/// `.tmp.request.<random>`, synced, and hard linked to `request`, so the
/// program never reads half of it, and a request that waits is never
/// replaced: the link fails, as `AlreadyExists`, when anything is at the
/// path. The temporary file is removed whether the link is made or not.
pub async fn write_request(dir: &Path, commit: &Commit) -> std::io::Result<()> {
    use tokio::io::AsyncWriteExt;
    let temporary = dir.join(format!(".tmp.{REQUEST}.{}", uuid::Uuid::now_v7().simple()));
    let written = async {
        let mut file = tokio::fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&temporary)
            .await?;
        file.write_all(format!("release {}\n", commit.as_str()).as_bytes())
            .await?;
        file.sync_all().await?;
        tokio::fs::hard_link(&temporary, dir.join(REQUEST)).await
    }
    .await;
    // Once linked, `request` holds the file and the temporary name is only
    // left over: a failure to remove it is logged, the request still made.
    if let Err(err) = tokio::fs::remove_file(&temporary).await
        && err.kind() != std::io::ErrorKind::NotFound
    {
        eprintln!("could not remove {}: {err}", temporary.display());
    }
    written
}

// The file's bytes, or None. Its first MAX_BYTES and one more, so `lines` can
// tell a file cut at the limit, or with `tail` its last MAX_BYTES, from a
// line's start. A missing file is said nothing about, since `status` is
// missing until the first release; anything else is logged.
async fn read_file(path: &Path, tail: bool) -> Option<Vec<u8>> {
    match read_bounded(path, tail).await {
        Ok(content) => Some(content),
        Err(err) if err.kind() == std::io::ErrorKind::NotFound => None,
        Err(err) => {
            eprintln!("could not read {}: {err}", path.display());
            None
        }
    }
}

// Only a regular file is opened, so a directory or a pipe at the path is
// refused rather than read or waited on.
async fn read_bounded(path: &Path, tail: bool) -> std::io::Result<Vec<u8>> {
    let metadata = tokio::fs::metadata(path).await?;
    if !metadata.is_file() {
        return Err(std::io::Error::other("not a regular file"));
    }
    let mut file = tokio::fs::File::open(path).await?;
    let mut content = Vec::with_capacity(MAX_BYTES + 1);
    if tail && metadata.len() > MAX_BYTES as u64 {
        file.seek(SeekFrom::Start(metadata.len() - MAX_BYTES as u64))
            .await?;
        file.take(MAX_BYTES as u64)
            .read_to_end(&mut content)
            .await?;
        // The first line is likely cut; the rest are whole.
        let start = content
            .iter()
            .position(|&b| b == b'\n')
            .map_or(content.len(), |at| at + 1);
        content.drain(..start);
        return Ok(content);
    }
    file.take(MAX_BYTES as u64 + 1)
        .read_to_end(&mut content)
        .await?;
    Ok(content)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn without_the_setting_there_is_no_folder() {
        assert_eq!(setting(None), Ok(None));
        assert_eq!(
            setting(Some("/releases".into())),
            Ok(Some(PathBuf::from("/releases")))
        );
        for relative in ["", "releases", "./releases"] {
            let refused = setting(Some(relative.into())).unwrap_err();
            assert!(refused.contains(SETTING), "{refused}");
        }
    }

    #[test]
    fn a_commit_is_40_lowercase_hex() {
        let commit = "0123456789abcdef0123456789abcdef01234567";
        assert_eq!(Commit::parse(commit).unwrap().short(), "0123456789ab");
        for not in [
            "",
            "0123456789abcdef",
            "0123456789ABCDEF0123456789ABCDEF01234567",
            "0123456789abcdef0123456789abcdef0123456g",
            "0123456789abcdef0123456789abcdef012345678",
        ] {
            assert_eq!(Commit::parse(not), None, "{not}");
        }
    }

    #[tokio::test]
    async fn the_log_says_its_steps_and_its_last_lines() {
        let dir = std::env::temp_dir().join(format!("releases-log-{}", uuid::Uuid::now_v7()));
        std::fs::create_dir(&dir).unwrap();
        assert_eq!(read_log(&dir).await, None);

        // A long build between the steps, one line longer than is looked at,
        // and a last line without its newline.
        let mut content = String::from("==> 1. Preflight\r\n==> 2. Fetch and choose\n");
        content.push_str(&"x".repeat(3 * MAX_LINE));
        content.push('\n');
        for n in 0..400 {
            content.push_str(&format!("#{n} layer\n"));
        }
        content.push_str("release: the backup taken before migrating is 20261231T100000Z\n");
        content.push_str("==> 6. Migrate");
        std::fs::write(dir.join(LOG), &content).unwrap();
        let log = read_log(&dir).await.unwrap();
        assert_eq!(
            log.steps,
            ["1. Preflight", "2. Fetch and choose", "6. Migrate"]
        );
        assert!(log.names_backup);
        let lines: Vec<&str> = log.tail.lines().collect();
        assert_eq!(lines.len(), LOG_LINES);
        assert_eq!(lines[0], "#202 layer");
        assert_eq!(lines[LOG_LINES - 1], "==> 6. Migrate");

        // A short log is all of it; a backup named outside a `release:`
        // line is not one the release named.
        std::fs::write(dir.join(LOG), "==> 1. Preflight\nthe backup taken\n").unwrap();
        let log = read_log(&dir).await.unwrap();
        assert_eq!(log.tail, "==> 1. Preflight\nthe backup taken\n");
        assert!(!log.names_backup);

        // A folder at the path is not read.
        std::fs::remove_file(dir.join(LOG)).unwrap();
        std::fs::create_dir(dir.join(LOG)).unwrap();
        assert_eq!(read_log(&dir).await, None);
        std::fs::remove_dir_all(&dir).unwrap();
    }

    #[test]
    fn the_newest_release_of_the_commit_is_when_it_was_released() {
        let a = Commit::parse(&"a".repeat(40)).unwrap();
        let b = "b".repeat(40);
        let history = format!(
            "2026-12-01T10:00:00Z {a} released\n\
             2026-12-02T10:00:00Z {b} released\n\
             2026-12-03T10:00:00Z {a} released\n\
             2026-12-04T10:00:00Z {a} failed\n\
             nonsense\n",
            a = a.as_str()
        );
        assert_eq!(
            released_at(history.as_bytes(), &a),
            time_of("2026-12-03T10:00:00Z")
        );
        assert_eq!(released_at(b"", &a), None);
    }
}
