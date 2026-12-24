//! The token contract: the bytes the core produces for fixed inputs, pinned
//! in contracts/token/ so a verifier in any language can prove it reads them
//! without running the core. See contract fixtures in "One repository" in
//! High-level/docs/platform-architecture.md, and contracts/README.md.
//!
//! The test only compares. To regenerate the files on purpose, and then
//! review their diff, from Core/:
//!   UPDATE_CONTRACTS=1 cargo test --test token_contract

use base64::Engine;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use platform_core::claims::{Claims, Holder, Level};
use platform_core::issuer::Issuer;
use platform_core::jwks::JwkSet;
use platform_core::signing_key::SigningKey;
use platform_core::verifier::{KeySet, Refused, Verifier};
use serde::{Deserialize, Serialize};
use std::fs;
use std::path::PathBuf;
use std::sync::OnceLock;
use time::{Duration, OffsetDateTime};
use uuid::Uuid;

// The fixture's inputs, constants here and never a file. The seed is the
// RFC 8037 Appendix A test seed, a published test vector that signs nothing
// real, as in src/signing_key.rs.
const SEED: &str = "nWGxne_9WmC6hEr0kuwsxERJxWl7MmkZcDusAxyuf2A";
const IAT: i64 = 1_800_000_000;
const LIFETIME: Duration = Duration::minutes(30);
const SUB: &str = "01900000-0000-7000-8000-000000000001";
const SID: &str = "01900000-0000-7000-8000-000000000002";
const JTI: &str = "01900000-0000-7000-8000-000000000003";
// The agent token's: the same account, a key id and a token id of its own,
// the middle level, so a test can show both a level it reaches and one it does
// not, and the five minutes an agent token lives.
const AKID: &str = "01900000-0000-7000-8000-000000000004";
const AGENT_JTI: &str = "01900000-0000-7000-8000-000000000005";
const LVL: Level = Level::Change;
const AGENT_LIFETIME: Duration = Duration::minutes(5);

/// What claims.json holds: the token's claims and its key id, so a
/// verifier's test knows what to expect and which time to verify at.
#[derive(Serialize, Deserialize)]
struct Expected {
    sub: String,
    sid: String,
    jti: String,
    iat: i64,
    exp: i64,
    kid: String,
}

/// What agent-claims.json holds, the same for the agent token: no `sid`, and
/// the key id and the level in its place.
#[derive(Serialize, Deserialize)]
struct AgentExpected {
    sub: String,
    akid: String,
    lvl: Level,
    jti: String,
    iat: i64,
    exp: i64,
    kid: String,
}

fn key() -> SigningKey {
    SigningKey::parse(SEED).unwrap()
}

fn at(seconds: i64) -> OffsetDateTime {
    OffsetDateTime::from_unix_timestamp(seconds).unwrap()
}

// Each file's name and the bytes the core produces for it now.
fn produced() -> [(&'static str, String); 5] {
    let key = key();
    let kid = key.key_id().to_owned();
    let jwks = serde_json::to_string_pretty(&JwkSet::of(&KeySet::of(&key))).unwrap() + "\n";
    let issuer = Issuer::new(key, LIFETIME);
    let agent_token = issuer.sign(&Claims {
        account_id: Uuid::parse_str(SUB).unwrap(),
        token_id: Uuid::parse_str(AGENT_JTI).unwrap(),
        issued_at: IAT,
        expires_at: IAT + AGENT_LIFETIME.whole_seconds(),
        holder: Holder::Agent {
            key_id: Uuid::parse_str(AKID).unwrap(),
            level: LVL,
        },
    });
    let agent_claims = AgentExpected {
        sub: SUB.into(),
        akid: AKID.into(),
        lvl: LVL,
        jti: AGENT_JTI.into(),
        iat: IAT,
        exp: IAT + AGENT_LIFETIME.whole_seconds(),
        kid: kid.clone(),
    };
    let agent_claims = serde_json::to_string_pretty(&agent_claims).unwrap() + "\n";
    let token = issuer.issue(
        Uuid::parse_str(SUB).unwrap(),
        Uuid::parse_str(SID).unwrap(),
        Uuid::parse_str(JTI).unwrap(),
        at(IAT),
    );
    let claims = Expected {
        sub: SUB.into(),
        sid: SID.into(),
        jti: JTI.into(),
        iat: IAT,
        exp: IAT + LIFETIME.whole_seconds(),
        kid,
    };
    let claims = serde_json::to_string_pretty(&claims).unwrap() + "\n";
    [
        ("token.jwt", token),
        ("jwks.json", jwks),
        ("claims.json", claims),
        ("agent-token.jwt", agent_token),
        ("agent-claims.json", agent_claims),
    ]
}

fn dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../contracts/token")
}

// A committed file, written first when UPDATE_CONTRACTS=1. The writing
// happens once per run, before any test reads, so the tests can run in
// parallel.
fn committed(name: &str) -> String {
    static UPDATED: OnceLock<()> = OnceLock::new();
    UPDATED.get_or_init(|| {
        if std::env::var("UPDATE_CONTRACTS").is_ok_and(|value| value == "1") {
            fs::create_dir_all(dir()).unwrap();
            for (name, bytes) in produced() {
                fs::write(dir().join(name), bytes).unwrap();
            }
        }
    });
    let path = dir().join(name);
    fs::read_to_string(&path).unwrap_or_else(|err| {
        panic!(
            "could not read {}: {err}; regenerate with UPDATE_CONTRACTS=1 cargo test --test token_contract",
            path.display()
        )
    })
}

#[test]
fn the_token_equals_the_committed_fixture() {
    for (name, bytes) in produced() {
        assert!(
            committed(name) == bytes,
            "contracts/token/{name} differs from what the core produces:\n{bytes}\n\
             If the change is intended, regenerate with \
             UPDATE_CONTRACTS=1 cargo test --test token_contract and review the diff"
        );
    }
}

#[test]
fn the_committed_token_verifies_until_its_leeway_runs_out() {
    let token = committed("token.jwt");
    let expected: Expected = serde_json::from_str(&committed("claims.json")).unwrap();
    let verifier = Verifier::new(KeySet::of(&key()));

    let claims = verifier.verify(&token, at(expected.iat)).unwrap();
    assert_eq!(
        (
            claims.account_id.to_string(),
            claims.family_id().map(|id| id.to_string()),
            claims.token_id.to_string(),
            claims.issued_at,
            claims.expires_at,
        ),
        (
            expected.sub,
            Some(expected.sid),
            expected.jti,
            expected.iat,
            expected.exp
        )
    );
    assert!(verifier.verify(&token, at(expected.exp + 5)).is_ok());
    assert_eq!(
        verifier.verify(&token, at(expected.exp + 6)),
        Err(Refused::Expired)
    );
}

// The names of the claims in `token`, as its payload carries them.
fn claim_names(token: &str) -> Vec<String> {
    let payload = URL_SAFE_NO_PAD
        .decode(token.split('.').nth(1).unwrap())
        .unwrap();
    let claims: serde_json::Map<String, serde_json::Value> =
        serde_json::from_slice(&payload).unwrap();
    claims.keys().cloned().collect()
}

// Agent tokens leave a user's token as it was: the same five claims, no level
// and no key id, read as a user's in session family `sid`.
#[test]
fn a_user_token_is_unchanged() {
    let token = committed("token.jwt");
    let expected: Expected = serde_json::from_str(&committed("claims.json")).unwrap();
    let mut names = claim_names(&token);
    names.sort();
    assert_eq!(names, ["exp", "iat", "jti", "sid", "sub"]);

    let claims = Verifier::new(KeySet::of(&key()))
        .verify(&token, at(expected.iat))
        .unwrap();
    assert_eq!(
        claims.holder,
        Holder::User {
            family_id: Uuid::parse_str(&expected.sid).unwrap()
        }
    );
}

#[test]
fn agent_token_fixture_carries_level_and_key_id() {
    let token = committed("agent-token.jwt");
    let expected: AgentExpected = serde_json::from_str(&committed("agent-claims.json")).unwrap();
    let mut names = claim_names(&token);
    names.sort();
    assert_eq!(names, ["akid", "exp", "iat", "jti", "lvl", "sub"]);

    let verifier = Verifier::new(KeySet::of(&key()));
    let claims = verifier.verify(&token, at(expected.iat)).unwrap();
    assert_eq!(
        claims,
        Claims {
            account_id: Uuid::parse_str(&expected.sub).unwrap(),
            token_id: Uuid::parse_str(&expected.jti).unwrap(),
            issued_at: expected.iat,
            expires_at: expected.exp,
            holder: Holder::Agent {
                key_id: Uuid::parse_str(&expected.akid).unwrap(),
                level: expected.lvl,
            },
        }
    );
    assert_eq!(claims.family_id(), None);
    assert_eq!(expected.exp - expected.iat, 5 * 60);
    assert_eq!(
        jsonwebtoken::decode_header(&token).unwrap().kid,
        Some(expected.kid)
    );
    assert!(verifier.verify(&token, at(expected.exp + 5)).is_ok());
    assert_eq!(
        verifier.verify(&token, at(expected.exp + 6)),
        Err(Refused::Expired)
    );
}
