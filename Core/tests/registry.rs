//! The registry as the core loads it from disk: the committed file, and a
//! path that is not there. Parsing and validation are unit tested in
//! src/registry.rs.

use platform_core::registry::{Feature, Registry, Section};
use std::path::Path;

fn sections(pages: &[(&str, &str)]) -> Vec<Section> {
    pages
        .iter()
        .map(|(name, path)| Section {
            name: (*name).into(),
            path: (*path).into(),
        })
        .collect()
}

// In the menu's order, Dev flow, Review and Canary, with the pages of each
// that has them, and Canary out of the menu.
#[test]
fn the_committed_registry_holds_devflow_review_and_canary() {
    // Through the manifest directory, so the test does not depend on where
    // cargo test runs from.
    let path = Path::new(env!("CARGO_MANIFEST_DIR")).join("../infra/features.toml");
    let registry = Registry::load(&path).unwrap();

    assert_eq!(
        registry.features(),
        [
            Feature {
                name: "Dev flow".into(),
                prefix: "/devflow".into(),
                upstream: "http://127.0.0.1:8084".into(),
                display: Some("/devflow/api/display".into()),
                icon: Some("git-pull-request".into()),
                attention: Some("/devflow/api/attention".into()),
                sections: sections(&[
                    ("Waiting for you", "/devflow"),
                    ("Running now", "/devflow/running"),
                    ("Projects", "/devflow/projects"),
                    ("Usage and history", "/devflow/usage"),
                    ("Machines", "/devflow/machines"),
                ]),
                menu: true,
            },
            Feature {
                name: "Review".into(),
                prefix: "/review".into(),
                upstream: "http://127.0.0.1:8083".into(),
                display: Some("/review/api/display".into()),
                icon: Some("layers".into()),
                attention: None,
                sections: sections(&[
                    ("Study", "/review"),
                    ("Cards", "/review/cards"),
                    ("Decks", "/review/decks"),
                ]),
                menu: true,
            },
            Feature {
                name: "Canary".into(),
                prefix: "/canary".into(),
                upstream: "http://127.0.0.1:8081".into(),
                display: Some("/canary/api/display".into()),
                icon: Some("bird".into()),
                attention: None,
                sections: Vec::new(),
                menu: false,
            },
        ]
    );
}

#[test]
fn a_missing_registry_file_is_an_error_naming_the_path() {
    let path = Path::new(env!("CARGO_MANIFEST_DIR")).join("no-such-dir/features.toml");
    let err = Registry::load(&path).unwrap_err();

    assert!(
        err.contains(&path.display().to_string()),
        "{err:?} does not name {}",
        path.display()
    );
}
