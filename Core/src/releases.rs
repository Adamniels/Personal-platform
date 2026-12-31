//! The folder the core shares with the release program, for Settings ›
//! Release: what the program writes there, read when the page is asked for.
//! See "The release page" in docs/core-architecture.md, and "Releasing from
//! a page" in infra/hosted/README.md for the files.

use std::ffi::OsString;
use std::path::PathBuf;

/// The setting naming the folder, an absolute path: `/releases` in the
/// hosted copy. Unset, as in development, nothing is read and the page says
/// releasing from it is not set up.
pub const SETTING: &str = "CORE_RELEASES_DIR";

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
}
