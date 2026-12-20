//! Agent tokens on the core's own routes: closed by default. No route of the
//! core names a level, so an agent token, valid and of any level, is answered
//! exactly as no token, whether it comes in `Authorization: Bearer`, where an
//! agent sends it, or in the access cookie, where only a browser session's
//! belongs. A user's token is accepted as before. Raw HTTP/1.1 through the
//! real router, as in nav.rs. See "A third way, an agent's token" in
//! High-level/docs/feature-contract.md.

mod common;

use platform_core::claims::{Claims, Holder, Level};
use platform_core::origin::PublicOrigin;
use platform_core::registry::Registry;
use platform_core::signing_key::SigningKey;
use platform_core::{AppState, DEFAULT_ACCESS_TOKEN_LIFETIME, accounts, password, sessions};
use sqlx::PgPool;
use time::{Duration, OffsetDateTime};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use uuid::Uuid;

const PLATFORM: &str = "https://platform.test";
const PASSWORD: &str = "the-password-long-enough";
const LEVELS: [Level; 3] = [Level::Read, Level::Change, Level::Everything];

async fn serve(pool: PgPool) -> (std::net::SocketAddr, AppState) {
    let state = AppState::new(
        pool,
        SigningKey::generate().0,
        DEFAULT_ACCESS_TOKEN_LIFETIME,
        Registry::default(),
    )
    .await
    .unwrap();
    let app = platform_core::app(state.clone(), PublicOrigin::parse(PLATFORM).unwrap());
    let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
    let addr = listener.local_addr().unwrap();
    tokio::spawn(async move { axum::serve(listener, app).await.unwrap() });
    (addr, state)
}

/// Every route of the core that takes an access token, and what a request
/// to it sends besides the token: the front page, the nav's endpoint, and
/// the password page shown and submitted.
struct Route {
    method: &'static str,
    target: &'static str,
    body: &'static str,
}

const ROUTES: [Route; 4] = [
    Route {
        method: "GET",
        target: "/",
        body: "",
    },
    Route {
        method: "GET",
        target: "/api/nav",
        body: "",
    },
    Route {
        method: "GET",
        target: "/settings/password",
        body: "",
    },
    // A change that would succeed, so only the token decides it.
    Route {
        method: "POST",
        target: "/settings/password",
        body: "current_password=the-password-long-enough&new_password=a-new-password-long-enough",
    },
];

/// How a request carries its token, if it has one.
#[derive(Clone, Copy)]
enum Carried<'a> {
    Nothing,
    Cookie(&'a str),
    Bearer(&'a str),
}

#[derive(Debug, PartialEq, Eq)]
struct Answer {
    status: u16,
    location: Option<String>,
    body: String,
}

async fn send(addr: std::net::SocketAddr, route: &Route, token: Carried<'_>) -> Answer {
    let token = match token {
        Carried::Nothing => String::new(),
        Carried::Cookie(token) => format!("Cookie: __Host-access={token}\r\n"),
        Carried::Bearer(token) => format!("Authorization: Bearer {token}\r\n"),
    };
    let form = if route.method == "POST" {
        format!(
            "Origin: {PLATFORM}\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: {}\r\n",
            route.body.len()
        )
    } else {
        String::new()
    };
    let request = format!(
        "{} {} HTTP/1.1\r\nHost: platform.test\r\nConnection: close\r\n{token}{form}\r\n{}",
        route.method, route.target, route.body
    );
    let mut stream = TcpStream::connect(addr).await.unwrap();
    stream.write_all(request.as_bytes()).await.unwrap();
    let mut raw = String::new();
    stream.read_to_string(&mut raw).await.unwrap();

    let (head, body) = raw.split_once("\r\n\r\n").unwrap();
    let mut lines = head.split("\r\n");
    let status = lines
        .next()
        .unwrap()
        .split(' ')
        .nth(1)
        .unwrap()
        .parse()
        .unwrap();
    let location = lines
        .filter_map(|line| line.split_once(": "))
        .find(|(name, _)| name.eq_ignore_ascii_case("location"))
        .map(|(_, value)| value.to_owned());
    Answer {
        status,
        location,
        body: body.to_owned(),
    }
}

// An active account with PASSWORD, logged in: its id and a user's access
// token for its session.
async fn logged_in(pool: &PgPool, state: &AppState) -> (Uuid, String) {
    let id = Uuid::now_v7();
    let hash = password::hash(PASSWORD).await.unwrap();
    let now = OffsetDateTime::now_utc();
    assert!(
        accounts::create(pool, id, &format!("{id}@example.com"), &hash, now)
            .await
            .unwrap()
    );
    let session = sessions::start(pool, id, now).await.unwrap();
    let token = state
        .issuer
        .issue(id, session.family_id, Uuid::now_v7(), now);
    (id, token)
}

// A valid agent token for `account` at `level`, signed by the core's own
// key, living the five minutes an agent token lives.
fn agent_token(state: &AppState, account: Uuid, level: Level) -> String {
    let now = OffsetDateTime::now_utc().unix_timestamp();
    let token = state.issuer.sign(&Claims {
        account_id: account,
        token_id: Uuid::now_v7(),
        issued_at: now,
        expires_at: now + Duration::minutes(5).whole_seconds(),
        holder: Holder::Agent {
            key_id: Uuid::now_v7(),
            level,
        },
    });
    // The control: the token itself is valid, so only being an agent's
    // refuses it.
    assert!(
        state
            .verifier
            .verify(&token, OffsetDateTime::now_utc())
            .is_ok()
    );
    token
}

#[tokio::test]
async fn the_core_refuses_an_agent_token_on_its_pages_and_apis() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (account, _) = logged_in(&db.pool, &state).await;

    for route in &ROUTES {
        let none = send(addr, route, Carried::Nothing).await;
        assert!(
            matches!(none.status, 303 | 401),
            "{} {} without a token: {none:?}",
            route.method,
            route.target
        );
        for level in LEVELS {
            let token = agent_token(&state, account, level);
            assert_eq!(
                send(addr, route, Carried::Bearer(&token)).await,
                none,
                "{} {} with a {level:?} agent token in the header",
                route.method,
                route.target
            );
        }
    }

    db.close().await;
}

#[tokio::test]
async fn an_agent_token_in_a_cookie_is_refused() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;
    let (account, _) = logged_in(&db.pool, &state).await;

    for route in &ROUTES {
        let none = send(addr, route, Carried::Nothing).await;
        for level in LEVELS {
            let token = agent_token(&state, account, level);
            assert_eq!(
                send(addr, route, Carried::Cookie(&token)).await,
                none,
                "{} {} with a {level:?} agent token in the cookie",
                route.method,
                route.target
            );
        }
    }

    db.close().await;
}

// The control for both: the same routes, sent the same way, accept a user's
// token in the cookie as before.
#[tokio::test]
async fn a_users_token_is_still_accepted_on_the_same_routes() {
    let db = common::TestDb::new().await;
    let (addr, state) = serve(db.pool.clone()).await;

    for route in &ROUTES {
        // A fresh login each time, since the password change revokes the
        // account's other sessions and changes the password.
        let (_, token) = logged_in(&db.pool, &state).await;
        let answer = send(addr, route, Carried::Cookie(&token)).await;
        let accepted = match route.method {
            "GET" => answer.status == 200,
            // A change that succeeds goes back to the page saying so.
            _ => answer.location.as_deref() == Some("/settings/password?changed=1"),
        };
        assert!(
            accepted,
            "{} {} with a user's token: {answer:?}",
            route.method, route.target
        );
    }

    db.close().await;
}
