//! What an access token says: whose it is (`sub`), its own id (`jti`), and
//! when it was issued and expires, in seconds since the epoch, and who holds
//! it. A user's token belongs to a browser session family (`sid`). An agent's
//! token instead names the agent key it was exchanged for (`akid`) and the
//! level that key has (`lvl`), and has no `sid`: a token with `lvl` is an
//! agent token, one without it a user's, see "A third way, an agent's token"
//! in High-level/docs/feature-contract.md. `sid` and `jti` are read by nothing
//! yet; they are there so revocation can be added without changing the
//! format, see "The token carries a token id and a session id" in
//! docs/core-architecture.md.

use serde::{Deserialize, Deserializer, Serialize};
use std::fmt;
use uuid::Uuid;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Claims {
    pub account_id: Uuid,
    pub token_id: Uuid,
    pub issued_at: i64,
    pub expires_at: i64,
    pub holder: Holder,
}

impl Claims {
    /// The session family of a user's token; None for an agent's.
    pub fn family_id(&self) -> Option<Uuid> {
        match self.holder {
            Holder::User { family_id } => Some(family_id),
            Holder::Agent { .. } => None,
        }
    }
}

/// Who holds the token: the user in a browser session, or an agent with a key
/// of its own.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Holder {
    User { family_id: Uuid },
    Agent { key_id: Uuid, level: Level },
}

/// What an agent token may do, ordered: each level includes the ones before
/// it, so a route that requires `Change` accepts `Change` and `Everything`.
/// A route that names no level refuses every agent token; none of the core's
/// own routes names one.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Level {
    Read,
    Change,
    Everything,
}

impl Level {
    /// Whether a token with this level may use a route requiring `required`.
    pub fn includes(self, required: Level) -> bool {
        self >= required
    }

    /// The level as the token and the database write it.
    pub fn as_str(self) -> &'static str {
        match self {
            Level::Read => "read",
            Level::Change => "change",
            Level::Everything => "everything",
        }
    }

    /// The level `text` names, or `None` when it is not one of the three.
    pub fn parse(text: &str) -> Option<Level> {
        [Level::Read, Level::Change, Level::Everything]
            .into_iter()
            .find(|level| level.as_str() == text)
    }
}

/// The claims as they are on the wire, every id a UUID string. Every
/// verifier, in any language, reads exactly these names. The fields a token
/// may leave out are read only when present: present with `null`, or with a
/// level that is not one of the three, the token fails to decode and is
/// refused. Their order here is their order in the token, so a user's token
/// has the same bytes as before agent tokens existed.
#[derive(Serialize, Deserialize)]
pub(crate) struct Wire {
    sub: String,
    #[serde(
        default,
        deserialize_with = "present",
        skip_serializing_if = "Option::is_none"
    )]
    sid: Option<String>,
    #[serde(
        default,
        deserialize_with = "present",
        skip_serializing_if = "Option::is_none"
    )]
    akid: Option<String>,
    #[serde(
        default,
        deserialize_with = "present",
        skip_serializing_if = "Option::is_none"
    )]
    lvl: Option<Level>,
    jti: String,
    iat: i64,
    exp: i64,
}

// A field that is there, which `null` is not. Only called when the field is
// present; `default` makes an absent one None.
fn present<'de, D, T>(deserializer: D) -> Result<Option<T>, D::Error>
where
    D: Deserializer<'de>,
    T: Deserialize<'de>,
{
    T::deserialize(deserializer).map(Some)
}

impl From<&Claims> for Wire {
    fn from(claims: &Claims) -> Wire {
        let (sid, akid, lvl) = match claims.holder {
            Holder::User { family_id } => (Some(family_id.to_string()), None, None),
            Holder::Agent { key_id, level } => (None, Some(key_id.to_string()), Some(level)),
        };
        Wire {
            sub: claims.account_id.to_string(),
            sid,
            akid,
            lvl,
            jti: claims.token_id.to_string(),
            iat: claims.issued_at,
            exp: claims.expires_at,
        }
    }
}

/// Claims that are neither a user's token nor an agent's: an id that is not a
/// UUID, a user's token without `sid`, or an agent's without `akid` or with a
/// `sid`.
#[derive(Debug, PartialEq, Eq)]
pub struct Malformed;

impl fmt::Display for Malformed {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str("malformed claims")
    }
}

impl TryFrom<Wire> for Claims {
    type Error = Malformed;

    fn try_from(wire: Wire) -> Result<Claims, Malformed> {
        let uuid = |text: &str| Uuid::parse_str(text).map_err(|_| Malformed);
        let holder = match (wire.sid, wire.akid, wire.lvl) {
            (Some(sid), None, None) => Holder::User {
                family_id: uuid(&sid)?,
            },
            (None, Some(akid), Some(level)) => Holder::Agent {
                key_id: uuid(&akid)?,
                level,
            },
            _ => return Err(Malformed),
        };
        Ok(Claims {
            account_id: uuid(&wire.sub)?,
            token_id: uuid(&wire.jti)?,
            issued_at: wire.iat,
            expires_at: wire.exp,
            holder,
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn read(json: &str) -> Result<Claims, Malformed> {
        Claims::try_from(serde_json::from_str::<Wire>(json).map_err(|_| Malformed)?)
    }

    const SUB: &str = "01900000-0000-7000-8000-000000000001";
    const ID: &str = "01900000-0000-7000-8000-000000000002";
    const JTI: &str = "01900000-0000-7000-8000-000000000003";

    #[test]
    fn the_levels_are_ordered_and_each_includes_the_ones_before() {
        use Level::*;
        assert!(Read < Change && Change < Everything);
        assert!(Everything.includes(Read) && Everything.includes(Change));
        assert!(Change.includes(Read) && Change.includes(Change));
        assert!(!Read.includes(Change) && !Change.includes(Everything));
    }

    // The names the database stores are the names the token carries.
    #[test]
    fn a_level_reads_back_from_its_name_as_the_token_writes_it() {
        for level in [Level::Read, Level::Change, Level::Everything] {
            assert_eq!(Level::parse(level.as_str()), Some(level));
            assert_eq!(
                serde_json::to_string(&level).unwrap(),
                format!("\"{}\"", level.as_str())
            );
        }
        assert_eq!(Level::parse("Read"), None);
        assert_eq!(Level::parse("admin"), None);
    }

    #[test]
    fn a_users_token_and_an_agents_are_told_apart_by_lvl() {
        let user = read(&format!(
            r#"{{"sub":"{SUB}","sid":"{ID}","jti":"{JTI}","iat":1,"exp":2}}"#
        ))
        .unwrap();
        assert_eq!(
            user.holder,
            Holder::User {
                family_id: Uuid::parse_str(ID).unwrap()
            }
        );
        let agent = read(&format!(
            r#"{{"sub":"{SUB}","akid":"{ID}","lvl":"change","jti":"{JTI}","iat":1,"exp":2}}"#
        ))
        .unwrap();
        assert_eq!(
            agent.holder,
            Holder::Agent {
                key_id: Uuid::parse_str(ID).unwrap(),
                level: Level::Change
            }
        );
    }

    #[test]
    fn claims_mixing_the_two_or_missing_their_ids_are_malformed() {
        for body in [
            // A user's token without sid.
            String::new(),
            // An agent's token with a sid, or without its key id.
            format!(r#""sid":"{ID}","akid":"{ID}","lvl":"read","#),
            r#""lvl":"read","#.to_owned(),
            // A key id without a level.
            format!(r#""akid":"{ID}","#),
            // Present but null.
            format!(r#""sid":"{ID}","lvl":null,"#),
            format!(r#""sid":null,"akid":"{ID}","lvl":"read","#),
            // A key id that is not a UUID.
            r#""akid":"key","lvl":"read","#.to_owned(),
        ] {
            let json = format!(r#"{{"sub":"{SUB}",{body}"jti":"{JTI}","iat":1,"exp":2}}"#);
            assert_eq!(read(&json), Err(Malformed), "{json}");
        }
    }
}
