//! Reading the folder the release program shares with the core: `available`,
//! `status` and `history`, line by line, as the program writes them. See
//! "The release page" in docs/core-architecture.md, and "Releasing from a
//! page" in infra/hosted/README.md for the files.

use platform_core::releases::{self, Commit, MAX_BYTES, Merge, State};
use std::path::PathBuf;
use time::OffsetDateTime;
use time::format_description::well_known::Rfc3339;
use uuid::Uuid;

const RUNNING: &str = "1111111111111111111111111111111111111111";
const PREVIOUS: &str = "2222222222222222222222222222222222222222";
const MAIN: &str = "3333333333333333333333333333333333333333";
const MERGE: &str = "4444444444444444444444444444444444444444";

fn commit(text: &str) -> Option<Commit> {
    Commit::parse(text)
}

fn at(text: &str) -> Option<OffsetDateTime> {
    Some(OffsetDateTime::parse(text, &Rfc3339).unwrap())
}

fn scratch() -> PathBuf {
    let dir = std::env::temp_dir().join(format!("releases-{}", Uuid::now_v7()));
    std::fs::create_dir(&dir).unwrap();
    dir
}

#[tokio::test]
async fn the_files_are_read_line_by_line() {
    // `available` as the program writes it, with lines the core does not
    // know among them, which are ignored.
    let content = format!(
        "running {RUNNING}\n\
         previous {PREVIOUS}\n\
         main {MAIN}\n\
         checked 2026-12-31T10:00:00Z\n\
         flavour vanilla\n\
         \n\
         merge {MAIN} Merge pull request #807 from the release page\n\
         merge {MERGE} Merge pull request #806\n\
         merge nothex A merge whose commit does not read\n"
    );
    let available = releases::available(content.as_bytes()).unwrap();
    assert_eq!(available.running, commit(RUNNING));
    assert_eq!(available.previous, commit(PREVIOUS));
    assert_eq!(available.main, commit(MAIN));
    assert_eq!(available.checked, at("2026-12-31T10:00:00Z"));
    assert_eq!(
        available.merges,
        vec![
            Merge {
                commit: commit(MAIN).unwrap(),
                subject: "Merge pull request #807 from the release page".into(),
            },
            Merge {
                commit: commit(MERGE).unwrap(),
                subject: "Merge pull request #806".into(),
            },
        ]
    );

    // A missing value, the key alone as the program writes an empty one, a
    // value that does not read and a missing line are each not known; the
    // rest of the file still reads.
    let content = format!("running\nmain {MAIN}\nchecked yesterday\nprevious NOT-A-COMMIT\n");
    let available = releases::available(content.as_bytes()).unwrap();
    assert_eq!(available.running, None);
    assert_eq!(available.previous, None);
    assert_eq!(available.main, commit(MAIN));
    assert_eq!(available.checked, None);
    assert!(available.merges.is_empty());

    // `status`, every key in its order, an empty one as the key alone.
    let content = format!(
        "state released\n\
         commit {MAIN}\n\
         step 9. Record\n\
         started 2026-12-31T09:50:00Z\n\
         ended 2026-12-31T09:58:00Z\n\
         exit 0\n\
         message released {MAIN}\n\
         colour blue\n"
    );
    let status = releases::status(content.as_bytes()).unwrap();
    assert_eq!(status.state, Some(State::Released));
    assert_eq!(status.commit, commit(MAIN));
    assert_eq!(status.step.as_deref(), Some("9. Record"));
    assert_eq!(status.started, at("2026-12-31T09:50:00Z"));
    assert_eq!(status.ended, at("2026-12-31T09:58:00Z"));
    assert_eq!(status.exit, Some(0));
    assert_eq!(status.message, Some(format!("released {MAIN}")));

    let status =
        releases::status(b"state rolled_back\ncommit\nstep\nstarted\nended\nexit\nmessage\n")
            .unwrap();
    assert_eq!(status.state, Some(State::RolledBack));
    assert_eq!(
        (
            status.commit,
            status.step,
            status.started,
            status.ended,
            status.exit,
            status.message
        ),
        (None, None, None, None, None, None)
    );
    for (word, state) in [
        ("idle", State::Idle),
        ("running", State::Running),
        ("failed", State::Failed),
    ] {
        let status = releases::status(format!("state {word}\n").as_bytes()).unwrap();
        assert_eq!(status.state, Some(state), "{word}");
    }
    let status = releases::status(b"state exploded\nexit two\n").unwrap();
    assert_eq!((status.state, status.exit), (None, None));

    // A file with no line the core knows, empty or not text at all, is not
    // known as a whole.
    for content in [
        &b""[..],
        b"\n\n",
        b"hello world\n",
        &[0xff, 0xfe, 0x00, 0x01],
    ] {
        assert_eq!(releases::available(content), None, "{content:?}");
        assert_eq!(releases::status(content), None, "{content:?}");
    }

    // Nothing is read past 64 KiB: a line after it is not seen, and nor is
    // the line the limit cuts; what is before it still reads.
    let mut big = format!("main {MAIN}\n").into_bytes();
    while big.len() < MAX_BYTES - 10 {
        big.extend_from_slice(b"padding line the core does not know\n");
    }
    let cut = big.len();
    big.extend_from_slice(format!("running {RUNNING}\n").as_bytes());
    assert!(cut < MAX_BYTES && big.len() > MAX_BYTES);
    let available = releases::available(&big).unwrap();
    assert_eq!(available.main, commit(MAIN));
    assert_eq!(available.running, None);
    // Whole within the limit, it reads.
    let mut within = format!("running {RUNNING}\n").into_bytes();
    within.resize(MAX_BYTES - 1, b'x');
    within.push(b'\n');
    assert_eq!(within.len(), MAX_BYTES);
    assert_eq!(
        releases::available(&within).unwrap().running,
        commit(RUNNING)
    );

    // The same through the folder, as the page reads it.
    let dir = scratch();
    std::fs::write(dir.join("available"), &big).unwrap();
    let folder = releases::read(&dir).await;
    assert_eq!(folder.available.as_ref().unwrap().main, commit(MAIN));
    assert_eq!(folder.available.as_ref().unwrap().running, None);
    assert_eq!(folder.status, None);

    // History is read from its end, its last 64 KiB, so the newest release
    // of what runs says when it was released however long it grows.
    std::fs::write(
        dir.join("available"),
        format!("running {RUNNING}\nmain {MAIN}\n"),
    )
    .unwrap();
    let mut history = Vec::new();
    while history.len() < 2 * MAX_BYTES {
        history.extend_from_slice(format!("2026-01-01T00:00:00Z {PREVIOUS} released\n").as_bytes());
    }
    history.extend_from_slice(format!("2026-12-30T08:00:00Z {RUNNING} released\n").as_bytes());
    history.extend_from_slice(format!("2026-12-30T09:00:00Z {MAIN} failed\n").as_bytes());
    std::fs::write(dir.join("history"), &history).unwrap();
    let folder = releases::read(&dir).await;
    assert_eq!(folder.released_at, at("2026-12-30T08:00:00Z"));

    // Without history, a status that released what runs says when.
    std::fs::remove_file(dir.join("history")).unwrap();
    std::fs::write(
        dir.join("status"),
        format!("state released\ncommit {RUNNING}\nended 2026-12-30T08:05:00Z\n"),
    )
    .unwrap();
    let folder = releases::read(&dir).await;
    assert_eq!(folder.released_at, at("2026-12-30T08:05:00Z"));

    // A folder where a file should be is not known, and is not waited on.
    std::fs::remove_file(dir.join("status")).unwrap();
    std::fs::create_dir(dir.join("status")).unwrap();
    let folder = releases::read(&dir).await;
    assert_eq!(folder.status, None);
    assert!(folder.available.is_some());

    std::fs::remove_dir_all(&dir).unwrap();
}

// Two writes, as two presses at once would make: the first is written, the
// second refused because it is there, never replacing it, and neither leaves
// its temporary file behind.
#[tokio::test]
async fn a_request_never_replaces_one_that_waits() {
    let dir = scratch();
    let first = commit(MAIN).unwrap();
    let second = commit(PREVIOUS).unwrap();

    releases::write_request(&dir, &first).await.unwrap();
    let refused = releases::write_request(&dir, &second).await.unwrap_err();
    assert_eq!(
        refused.kind(),
        std::io::ErrorKind::AlreadyExists,
        "{refused}"
    );

    let names: Vec<String> = std::fs::read_dir(&dir)
        .unwrap()
        .map(|entry| entry.unwrap().file_name().into_string().unwrap())
        .collect();
    assert_eq!(names, vec![releases::REQUEST.to_owned()]);
    assert_eq!(
        std::fs::read_to_string(dir.join(releases::REQUEST)).unwrap(),
        format!("release {MAIN}\n")
    );
    std::fs::remove_dir_all(&dir).unwrap();
}
