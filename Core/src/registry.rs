//! The feature registry: which features exist, read once at startup from
//! `infra/features.toml`, the file beside the Caddyfile. See "The feature
//! registry" in docs/core-architecture.md.

use serde::Deserialize;
use std::ffi::OsString;
use std::path::{Path, PathBuf};

/// Where the registry is read from when `CORE_FEATURE_REGISTRY` is unset,
/// relative to the working directory, since the core runs from `Core/`.
pub const DEFAULT_PATH: &str = "../infra/features.toml";

/// Every feature the platform has, in the order the file lists them.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Registry {
    features: Vec<Feature>,
}

/// One `[[feature]]` table.
#[derive(Debug, Clone, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Feature {
    pub name: String,
    pub prefix: String,
    pub upstream: String,
    pub display: Option<String>,
    /// The name of the icon the nav draws for the feature. The core checks
    /// only its shape: which icons exist is the design's, in design/nav.js.
    pub icon: Option<String>,
    /// The feature's attention endpoint, under its own prefix, which the nav
    /// bar asks whether something there needs the person. The core only
    /// passes it along in `/api/nav` and never calls it.
    pub attention: Option<String>,
    /// The feature's pages, in the order the menu lists them under it, each
    /// at its prefix or under it. Empty for a feature with none.
    #[serde(default)]
    pub sections: Vec<Section>,
    /// Whether the menu lists the feature: true unless the file says false,
    /// as Canary's does, which is reached from the settings page instead.
    #[serde(default = "in_the_menu")]
    pub menu: bool,
}

/// One of a feature's pages, as the menu lists it under the feature.
#[derive(Debug, Clone, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Section {
    pub name: String,
    pub path: String,
}

fn in_the_menu() -> bool {
    true
}

// The file as a whole. Unknown keys are refused here as well as in each
// feature, so `[[features]]` is an error rather than an empty registry.
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct File {
    #[serde(default)]
    feature: Vec<Feature>,
}

impl Registry {
    /// The registry `text` describes, or why it describes none: the TOML
    /// error, or the first feature that breaks a rule, by its place in the
    /// file and its name.
    pub fn parse(text: &str) -> Result<Registry, String> {
        let file: File = toml::from_str(text).map_err(|err| err.to_string())?;

        for (index, feature) in file.feature.iter().enumerate() {
            let at = |reason: String| format!("feature {} ({}): {reason}", index + 1, feature.name);
            feature.check().map_err(at)?;

            let earlier = &file.feature[..index];
            if let Some(other) = earlier.iter().position(|f| f.name == feature.name) {
                return Err(at(format!(
                    "name '{}' is also feature {}'s",
                    feature.name,
                    other + 1
                )));
            }
            if let Some(other) = earlier.iter().position(|f| f.prefix == feature.prefix) {
                return Err(at(format!(
                    "prefix '{}' is also feature {}'s",
                    feature.prefix,
                    other + 1
                )));
            }
        }

        Ok(Registry {
            features: file.feature,
        })
    }

    /// The registry in the file at `path`. Every error starts with the path,
    /// so the core's refusal to start says which file it read.
    pub fn load(path: &Path) -> Result<Registry, String> {
        let shown = path.display();
        let text = std::fs::read_to_string(path).map_err(|err| format!("{shown}: {err}"))?;
        Registry::parse(&text).map_err(|err| format!("{shown}: {err}"))
    }

    pub fn features(&self) -> &[Feature] {
        &self.features
    }

    /// The registry in one line for the startup log, such as
    /// `1 feature (Canary at /canary)`.
    pub fn summary(&self) -> String {
        let count = match self.features.len() {
            1 => "1 feature".to_owned(),
            n => format!("{n} features"),
        };
        if self.features.is_empty() {
            return count;
        }
        let each: Vec<String> = self
            .features
            .iter()
            .map(|f| format!("{} at {}", f.name, f.prefix))
            .collect();
        format!("{count} ({})", each.join(", "))
    }
}

impl Feature {
    // The rules for one feature on its own; uniqueness is checked across the
    // file in `Registry::parse`.
    fn check(&self) -> Result<(), String> {
        if self.name.trim().is_empty() {
            return Err("name is empty".into());
        }
        if !is_prefix(&self.prefix) {
            return Err(format!(
                "prefix '{}' is not / and one segment of lowercase letters, digits and hyphens",
                self.prefix
            ));
        }
        if !is_upstream(&self.upstream) {
            return Err(format!(
                "upstream '{}' is not http:// or https://, a host and an optional port, with nothing after it",
                self.upstream
            ));
        }
        for (key, endpoint) in [("display", &self.display), ("attention", &self.attention)] {
            if let Some(endpoint) = endpoint
                && !endpoint.starts_with(&format!("{}/", self.prefix))
            {
                return Err(format!(
                    "{key} '{endpoint}' is not under the feature's prefix, {}/",
                    self.prefix
                ));
            }
        }
        if let Some(icon) = &self.icon
            && !is_icon(icon)
        {
            return Err(format!(
                "icon '{icon}' is not a name of lowercase letters, digits and hyphens"
            ));
        }
        for (index, section) in self.sections.iter().enumerate() {
            let at = |reason: String| format!("section {} ({}): {reason}", index + 1, section.name);
            if section.name.trim().is_empty() {
                return Err(at("name is empty".into()));
            }
            if !is_section_path(&section.path, &self.prefix) {
                return Err(at(format!(
                    "path '{}' is not the feature's prefix, {}, or a path under it",
                    section.path, self.prefix
                )));
            }
        }
        Ok(())
    }
}

// An icon's name as Lucide spells it, such as `git-pull-request`: nothing
// that could be read as markup or a path.
fn is_icon(icon: &str) -> bool {
    !icon.is_empty()
        && icon
            .bytes()
            .all(|b| b.is_ascii_lowercase() || b.is_ascii_digit() || b == b'-')
}

// The feature's prefix itself, or a path under it whose segments are not
// empty and hold nothing a link would read as more than a path: no query,
// fragment, escape, space or backslash.
fn is_section_path(path: &str, prefix: &str) -> bool {
    if path == prefix {
        return true;
    }
    path.strip_prefix(prefix)
        .and_then(|rest| rest.strip_prefix('/'))
        .is_some_and(|rest| {
            rest.split('/').all(|segment| {
                !segment.is_empty()
                    && segment
                        .bytes()
                        .all(|b| b.is_ascii_graphic() && !matches!(b, b'?' | b'#' | b'%' | b'\\'))
            })
        })
}

// `/` and one segment, as Caddy matches it: `/canary`, never `/canary/`.
fn is_prefix(prefix: &str) -> bool {
    prefix.strip_prefix('/').is_some_and(|segment| {
        !segment.is_empty()
            && segment
                .bytes()
                .all(|b| b.is_ascii_lowercase() || b.is_ascii_digit() || b == b'-')
    })
}

// A scheme, a host and an optional port, which the core joins a path onto.
// The host is a name or an IPv4 address; nothing registered needs IPv6 yet.
fn is_upstream(upstream: &str) -> bool {
    let Some(authority) = upstream
        .strip_prefix("http://")
        .or_else(|| upstream.strip_prefix("https://"))
    else {
        return false;
    };
    let (host, port) = match authority.split_once(':') {
        Some((host, port)) => (host, Some(port)),
        None => (authority, None),
    };
    let host_ok = !host.is_empty()
        && host
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'.' || b == b'-');
    let port_ok = port.is_none_or(|port| {
        !port.is_empty()
            && port.bytes().all(|b| b.is_ascii_digit())
            && port.parse::<u16>().is_ok_and(|p| p > 0)
    });
    host_ok && port_ok
}

/// The registry's path from the value of `CORE_FEATURE_REGISTRY`: unset is
/// `DEFAULT_PATH`, and anything set is used as given.
pub fn path(setting: Option<OsString>) -> PathBuf {
    setting.map_or_else(|| PathBuf::from(DEFAULT_PATH), PathBuf::from)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_registry_parses_with_and_without_a_display_endpoint() {
        let registry = Registry::parse(
            r#"
            [[feature]]
            name = "Desk"
            prefix = "/desk"
            upstream = "https://desk.internal:9000"
            display = "/desk/api/display"

            [[feature]]
            name = "Canary"
            prefix = "/canary"
            upstream = "http://127.0.0.1:8081"
            "#,
        )
        .unwrap();

        assert_eq!(
            registry.features(),
            [
                Feature {
                    name: "Desk".into(),
                    prefix: "/desk".into(),
                    upstream: "https://desk.internal:9000".into(),
                    display: Some("/desk/api/display".into()),
                    icon: None,
                    attention: None,
                    sections: Vec::new(),
                    menu: true,
                },
                Feature {
                    name: "Canary".into(),
                    prefix: "/canary".into(),
                    upstream: "http://127.0.0.1:8081".into(),
                    display: None,
                    icon: None,
                    attention: None,
                    sections: Vec::new(),
                    menu: true,
                },
            ]
        );
    }

    #[test]
    fn a_registry_parses_with_and_without_an_attention_endpoint() {
        let registry = Registry::parse(
            r#"
            [[feature]]
            name = "Dev flow"
            prefix = "/devflow"
            upstream = "http://127.0.0.1:8084"
            attention = "/devflow/api/attention"

            [[feature]]
            name = "Canary"
            prefix = "/canary"
            upstream = "http://127.0.0.1:8081"
            "#,
        )
        .unwrap();

        assert_eq!(
            registry.features(),
            [
                Feature {
                    name: "Dev flow".into(),
                    prefix: "/devflow".into(),
                    upstream: "http://127.0.0.1:8084".into(),
                    display: None,
                    icon: None,
                    attention: Some("/devflow/api/attention".into()),
                    sections: Vec::new(),
                    menu: true,
                },
                Feature {
                    name: "Canary".into(),
                    prefix: "/canary".into(),
                    upstream: "http://127.0.0.1:8081".into(),
                    display: None,
                    icon: None,
                    attention: None,
                    sections: Vec::new(),
                    menu: true,
                },
            ]
        );
    }

    // One valid feature with the line for `field` dropped, none if it is
    // empty, and `line` added, so each case below breaks one thing and the
    // rest stays right.
    fn canary_with(field: &str, line: &str) -> String {
        let mut lines = vec![
            r#"name = "Canary""#,
            r#"prefix = "/canary""#,
            r#"upstream = "http://127.0.0.1:8081""#,
        ];
        lines.retain(|l| field.is_empty() || !l.starts_with(&format!("{field} ")));
        format!("[[feature]]\n{}\n{line}\n", lines.join("\n"))
    }

    #[test]
    fn a_broken_registry_is_refused_with_the_reason() {
        let two = |second: &str| {
            format!(
                "[[feature]]\nname = \"Canary\"\nprefix = \"/canary\"\nupstream = \"http://127.0.0.1:8081\"\n\n\
                 [[feature]]\n{second}\n"
            )
        };
        let cases = [
            (
                "not TOML",
                "[[feature]\nname = ".to_owned(),
                "TOML parse error",
            ),
            (
                "missing field",
                canary_with("upstream", ""),
                "missing field `upstream`",
            ),
            (
                "unknown key",
                canary_with("", r#"upstrem = "http://127.0.0.1:8082""#),
                "unknown field `upstrem`",
            ),
            (
                "unknown table",
                "[[features]]\nname = \"Canary\"\n".to_owned(),
                "unknown field `features`",
            ),
            (
                "empty name",
                canary_with("name", r#"name = """#),
                "name is empty",
            ),
            (
                "blank name",
                canary_with("name", r#"name = "  ""#),
                "name is empty",
            ),
            (
                "prefix without slash",
                canary_with("prefix", r#"prefix = "canary""#),
                "prefix 'canary'",
            ),
            (
                "prefix alone",
                canary_with("prefix", r#"prefix = "/""#),
                "prefix '/'",
            ),
            (
                "prefix two segments",
                canary_with("prefix", r#"prefix = "/canary/api""#),
                "prefix '/canary/api'",
            ),
            (
                "prefix trailing slash",
                canary_with("prefix", r#"prefix = "/canary/""#),
                "prefix '/canary/'",
            ),
            (
                "prefix uppercase",
                canary_with("prefix", r#"prefix = "/Canary""#),
                "prefix '/Canary'",
            ),
            (
                "upstream with a path",
                canary_with("upstream", r#"upstream = "http://127.0.0.1:8081/canary""#),
                "upstream 'http://127.0.0.1:8081/canary'",
            ),
            (
                "upstream with a trailing slash",
                canary_with("upstream", r#"upstream = "http://127.0.0.1:8081/""#),
                "upstream 'http://127.0.0.1:8081/'",
            ),
            (
                "upstream without a scheme",
                canary_with("upstream", r#"upstream = "127.0.0.1:8081""#),
                "upstream '127.0.0.1:8081'",
            ),
            (
                "upstream with another scheme",
                canary_with("upstream", r#"upstream = "ftp://127.0.0.1:8081""#),
                "upstream 'ftp://127.0.0.1:8081'",
            ),
            (
                "upstream without a host",
                canary_with("upstream", r#"upstream = "http://:8081""#),
                "upstream 'http://:8081'",
            ),
            (
                "upstream with a bad port",
                canary_with("upstream", r#"upstream = "http://127.0.0.1:99999""#),
                "upstream 'http://127.0.0.1:99999'",
            ),
            (
                "upstream with credentials",
                canary_with("upstream", r#"upstream = "http://user@127.0.0.1:8081""#),
                "upstream 'http://user@127.0.0.1:8081'",
            ),
            (
                "upstream with a query",
                canary_with("upstream", r#"upstream = "http://127.0.0.1:8081?x=1""#),
                "upstream 'http://127.0.0.1:8081?x=1'",
            ),
            (
                "display outside the prefix",
                canary_with("", r#"display = "/desk/api/display""#),
                "display '/desk/api/display'",
            ),
            (
                "display sharing the prefix's start",
                canary_with("", r#"display = "/canaryfoo/display""#),
                "display '/canaryfoo/display'",
            ),
            (
                "display the prefix itself",
                canary_with("", r#"display = "/canary""#),
                "display '/canary'",
            ),
            (
                "attention outside the prefix",
                canary_with("", r#"attention = "/desk/api/attention""#),
                "attention '/desk/api/attention'",
            ),
            (
                "attention sharing the prefix's start",
                canary_with("", r#"attention = "/canaryfoo/attention""#),
                "attention '/canaryfoo/attention'",
            ),
            (
                "attention the prefix itself",
                canary_with("", r#"attention = "/canary""#),
                "attention '/canary'",
            ),
            (
                "two features sharing a name",
                two("name = \"Canary\"\nprefix = \"/other\"\nupstream = \"http://127.0.0.1:8082\""),
                "name 'Canary' is also feature 1's",
            ),
            (
                "two features sharing a prefix",
                two("name = \"Other\"\nprefix = \"/canary\"\nupstream = \"http://127.0.0.1:8082\""),
                "prefix '/canary' is also feature 1's",
            ),
        ];

        for (case, text, reason) in cases {
            match Registry::parse(&text) {
                Ok(registry) => panic!("{case}: accepted as {registry:?}"),
                Err(err) => assert!(
                    err.contains(reason),
                    "{case}: refused with {err:?}, which does not name {reason:?}"
                ),
            }
        }
    }

    #[test]
    fn a_feature_may_name_an_icon() {
        let with = Registry::parse(&canary_with("", r#"icon = "layers""#)).unwrap();
        assert_eq!(with.features()[0].icon.as_deref(), Some("layers"));

        let without = Registry::parse(&canary_with("", "")).unwrap();
        assert_eq!(without.features()[0].icon, None);
    }

    #[test]
    fn an_icon_that_is_not_a_name_is_refused() {
        for (case, icon) in [
            ("empty", ""),
            ("a capital", "Layers"),
            ("a space", "git pull"),
            ("a slash", "../box"),
            ("a dot", "box.svg"),
        ] {
            let text = canary_with("", &format!("icon = {icon:?}"));
            match Registry::parse(&text) {
                Ok(registry) => panic!("{case}: accepted as {registry:?}"),
                Err(err) => assert!(
                    err.starts_with("feature 1 (Canary): icon ")
                        && err.contains(&format!("'{icon}'")),
                    "{case}: refused with {err:?}, which does not name the feature, the key and the value"
                ),
            }
        }
    }

    #[test]
    fn sections_are_read_in_order() {
        let registry = Registry::parse(
            r#"
            [[feature]]
            name = "Dev flow"
            prefix = "/devflow"
            upstream = "http://127.0.0.1:8084"
            sections = [
              { name = "Waiting for you", path = "/devflow" },
              { name = "Running now", path = "/devflow/running" },
              { name = "Projects", path = "/devflow/projects" },
            ]

            [[feature]]
            name = "Canary"
            prefix = "/canary"
            upstream = "http://127.0.0.1:8081"
            menu = false
            "#,
        )
        .unwrap();

        let section = |name: &str, path: &str| Section {
            name: name.into(),
            path: path.into(),
        };
        let [devflow, canary] = registry.features() else {
            panic!("{registry:?}");
        };
        assert_eq!(
            devflow.sections,
            [
                section("Waiting for you", "/devflow"),
                section("Running now", "/devflow/running"),
                section("Projects", "/devflow/projects"),
            ]
        );
        // Left out, a feature has no pages and is in the menu.
        assert!(devflow.menu);
        assert_eq!(canary.sections, []);
        assert!(!canary.menu);
    }

    #[test]
    fn a_section_outside_the_features_prefix_is_refused() {
        let with = |sections: &str| canary_with("", &format!("sections = [{sections}]"));
        for (case, sections, reason) in [
            (
                "another feature's path",
                r#"{ name = "Desk", path = "/desk" }"#,
                "feature 1 (Canary): section 1 (Desk): path '/desk'",
            ),
            (
                "a path sharing the prefix's start",
                r#"{ name = "Ok", path = "/canary" }, { name = "Foo", path = "/canaryfoo" }"#,
                "section 2 (Foo): path '/canaryfoo'",
            ),
            (
                "a relative path",
                r#"{ name = "Here", path = "canary/here" }"#,
                "path 'canary/here'",
            ),
            (
                "an empty segment",
                r#"{ name = "Here", path = "/canary//here" }"#,
                "path '/canary//here'",
            ),
            (
                "a trailing slash",
                r#"{ name = "Here", path = "/canary/" }"#,
                "path '/canary/'",
            ),
            (
                "a query",
                r#"{ name = "Here", path = "/canary/x?y=1" }"#,
                "path '/canary/x?y=1'",
            ),
            (
                "an empty name",
                r#"{ name = " ", path = "/canary/here" }"#,
                "section 1 ( ): name is empty",
            ),
            (
                "an unknown key",
                r#"{ name = "Here", path = "/canary/here", icon = "box" }"#,
                "unknown field `icon`",
            ),
        ] {
            match Registry::parse(&with(sections)) {
                Ok(registry) => panic!("{case}: accepted as {registry:?}"),
                Err(err) => assert!(
                    err.contains(reason),
                    "{case}: refused with {err:?}, which does not name {reason:?}"
                ),
            }
        }
    }

    #[test]
    fn a_validation_error_names_the_feature() {
        let err = Registry::parse(&canary_with("prefix", r#"prefix = "canary""#)).unwrap_err();
        assert!(err.starts_with("feature 1 (Canary): "), "{err}");
    }

    #[test]
    fn an_empty_registry_has_no_features() {
        assert_eq!(Registry::parse(""), Ok(Registry::default()));
    }

    #[test]
    fn the_summary_names_each_feature_and_its_prefix() {
        assert_eq!(Registry::default().summary(), "0 features");
        let one = Registry::parse(&canary_with("", "")).unwrap();
        assert_eq!(one.summary(), "1 feature (Canary at /canary)");
        let mut two = one.clone();
        two.features.push(Feature {
            name: "Desk".into(),
            prefix: "/desk".into(),
            upstream: "http://127.0.0.1:8082".into(),
            display: None,
            icon: None,
            attention: None,
            sections: Vec::new(),
            menu: true,
        });
        assert_eq!(
            two.summary(),
            "2 features (Canary at /canary, Desk at /desk)"
        );
    }

    #[test]
    fn an_unset_registry_path_is_the_default_and_a_set_one_is_used() {
        assert_eq!(path(None), PathBuf::from("../infra/features.toml"));
        assert_eq!(
            path(Some("/etc/platform/features.toml".into())),
            PathBuf::from("/etc/platform/features.toml")
        );
        assert_eq!(
            path(Some("features.toml".into())),
            PathBuf::from("features.toml")
        );
    }
}
