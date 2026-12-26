//! `GET /api/nav`, what `<platform-nav>` renders: the registered features in
//! the menu, in registry order, with the pages and the attention address of
//! each that has them. Who is logged in is read on Settings, which the core
//! renders, so the nav is not told. The nav renders and links and does
//! nothing else, so this is all it asks for. See "Navigation" in
//! High-level/docs/platform-architecture.md.

use crate::session::ApiSession;
use crate::{AppState, accounts};
use axum::extract::State;
use axum::http::{HeaderValue, StatusCode, header};
use axum::response::{IntoResponse, Response};
use axum::routing::get;
use axum::{Json, Router};
use serde::Serialize;

/// Where the nav script fetches its contents.
pub const PATH: &str = "/api/nav";

pub fn routes() -> Router<AppState> {
    Router::new().route(PATH, get(serve))
}

/// The body of the endpoint. Nothing about the account is in it: the nav
/// shows no account, and Settings says who is logged in.
#[derive(Debug, Serialize)]
pub struct Nav {
    features: Vec<NavFeature>,
}

#[derive(Debug, Serialize)]
struct NavFeature {
    name: String,
    path: String,
    // Left out for a feature that names none, so the nav draws its fallback.
    #[serde(skip_serializing_if = "Option::is_none")]
    icon: Option<String>,
    // The feature's attention endpoint, which the nav bar asks itself, after
    // it has drawn. Left out for a feature that names none. The core passes
    // the path along and calls nothing, so no page waits on a feature.
    #[serde(skip_serializing_if = "Option::is_none")]
    attention_url: Option<String>,
    // The feature's pages, in the registry's order, which the menu lists
    // under it. Left out for a feature that has none.
    #[serde(skip_serializing_if = "Vec::is_empty")]
    sections: Vec<NavSection>,
}

#[derive(Debug, Serialize)]
struct NavSection {
    name: String,
    path: String,
}

// A valid token for an account that is gone answers like no token at all:
// there is nobody to show a menu to.
async fn serve(session: ApiSession, State(state): State<AppState>) -> Response {
    match accounts::email_of(&state.pool, session.account_id).await {
        Ok(Some(_)) => {}
        Ok(None) => return StatusCode::UNAUTHORIZED.into_response(),
        Err(err) => {
            eprintln!("could not read the account for the nav: {err}");
            return StatusCode::INTERNAL_SERVER_ERROR.into_response();
        }
    }

    let nav = Nav {
        features: state
            .registry
            .features()
            .iter()
            // A feature the registry keeps out of the menu, as Canary, is
            // reached another way, so the nav never hears of it.
            .filter(|feature| feature.menu)
            .map(|feature| NavFeature {
                name: feature.name.clone(),
                path: feature.prefix.clone(),
                icon: feature.icon.clone(),
                attention_url: feature.attention.clone(),
                sections: feature
                    .sections
                    .iter()
                    .map(|section| NavSection {
                        name: section.name.clone(),
                        path: section.path.clone(),
                    })
                    .collect(),
            })
            .collect(),
    };
    // Whose nav it is depends on the cookie, so no cache may keep it.
    (
        [(header::CACHE_CONTROL, HeaderValue::from_static("no-store"))],
        Json(nav),
    )
        .into_response()
}
