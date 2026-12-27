//! Home's pieces: one type per feature the core renders, for that feature's
//! own display data, and where each goes on the page. There is no shared
//! display shape, so putting a feature on Home means a type here and its
//! piece of templates/front.html. A feature the core cannot show gets the
//! placeholder in its place rather than vanishing. See "What a feature
//! exposes for the front page" in docs/core-architecture.md.

use crate::display::Fetched;
use crate::relative;
use serde::de::DeserializeOwned;
use serde::{Deserialize, Deserializer};
use serde_json::Value;
use time::OffsetDateTime;
use time::format_description::well_known::Rfc3339;

/// One feature's piece of Home.
#[derive(Debug, PartialEq, Eq)]
pub enum Card {
    /// Canary's data, for the feature at `/canary`.
    Canary(CanaryCard),
    /// Review's data, for the feature at `/review`.
    Review(ReviewCard),
    /// Dev flow's data, for the feature at `/devflow`.
    DevFlow(DevFlowCard),
    /// A feature whose data could not be shown: it could not be reached,
    /// its data did not fit its type, or the core has no card for it. The
    /// page says so with the registry's name for it; the log says why.
    Unavailable { name: String },
}

/// The prefix whose display data reads into `CanaryCard`.
const CANARY_PREFIX: &str = "/canary";

/// The prefix whose display data reads into `ReviewCard`.
const REVIEW_PREFIX: &str = "/review";

/// The prefix whose display data reads into `DevFlowCard`.
const DEVFLOW_PREFIX: &str = "/devflow";

impl Card {
    /// The card for what one feature gave. The feature is told apart by its
    /// registry prefix, which is unique, rather than its display name. A
    /// failed fetch was logged by `fetch_all`; the two failures found here
    /// are logged here, once each, with the feature's name.
    pub fn from_fetched(fetched: Fetched) -> Card {
        let Fetched { feature, data } = fetched;
        let Ok(data) = data else {
            return Card::Unavailable { name: feature.name };
        };
        let card = match feature.prefix.as_str() {
            CANARY_PREFIX => read(data).map(Card::Canary),
            REVIEW_PREFIX => read(data).map(Card::Review),
            DEVFLOW_PREFIX => read(data).map(Card::DevFlow),
            _ => {
                eprintln!("the core has no card for {}", feature.name);
                return Card::Unavailable { name: feature.name };
            }
        };
        card.unwrap_or_else(|err| {
            eprintln!(
                "display data from {} does not fit its card: {err}",
                feature.name
            );
            Card::Unavailable { name: feature.name }
        })
    }
}

/// Home's places, each filled by its feature's card or its placeholder:
/// "Needs you", wide, from Dev flow, and "Review", narrow, beside it, in one
/// row; any other feature with display data, which the core has no card
/// for, in a row of placeholders under it. A feature the registry does not
/// have, or that has no display endpoint, leaves its place out.
#[derive(Debug, PartialEq, Eq, Default)]
pub struct Home {
    pub needs: Option<Card>,
    pub review: Option<Card>,
    pub others: Vec<Card>,
}

impl Home {
    /// Home from what every feature with a display endpoint gave, each put
    /// in its place by its registry prefix.
    pub fn of(fetched: Vec<Fetched>) -> Home {
        let mut home = Home::default();
        for each in fetched {
            let prefix = each.feature.prefix.clone();
            let card = Card::from_fetched(each);
            match prefix.as_str() {
                DEVFLOW_PREFIX => home.needs = Some(card),
                REVIEW_PREFIX => home.review = Some(card),
                _ => home.others.push(card),
            }
        }
        home
    }

    /// The one line under the title: how many things need the person, as
    /// Dev flow counts them and the menu says it. None when Dev flow is not
    /// on Home or could not be read, since the page cannot know.
    pub fn line(&self) -> Option<String> {
        match &self.needs {
            Some(Card::DevFlow(devflow)) => Some(devflow.needs.line()),
            _ => None,
        }
    }

    /// Whether Home has nothing at all to show.
    pub fn is_empty(&self) -> bool {
        self.needs.is_none() && self.review.is_none() && self.others.is_empty()
    }
}

// A feature's data as its card type. Only a JSON object reads: serde would
// also fill a struct from an array by position, which is not a shape any
// feature sends.
fn read<T: DeserializeOwned>(data: Value) -> Result<T, String> {
    if !data.is_object() {
        return Err("not a JSON object".into());
    }
    serde_json::from_value(data).map_err(|err| err.to_string())
}

/// What review sends, pinned by `contracts/display/review.json`. Any other
/// shape fails to deserialise, an unknown field included, in a deck as well,
/// and `next_due_at` must be there, null when no card is scheduled. Home
/// shows the counts; the decks are read, since review sends them, and not
/// shown.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct ReviewCard {
    /// Cards due at or before now.
    pub due_now: u32,
    /// Cards due before review's day ends, those due now included.
    pub due_today: u32,
    /// The earliest due after now, sent as RFC 3339, or null.
    #[serde(deserialize_with = "rfc3339_or_null")]
    pub next_due_at: Option<OffsetDateTime>,
    /// The decks with cards due now, at most twenty.
    pub decks: Vec<ReviewDeck>,
}

/// How many decks the card lists.
const REVIEW_DECKS_SHOWN: usize = 3;

/// A deck with cards due now: its name and how many.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct ReviewDeck {
    pub name: String,
    pub due_now: u32,
}

impl ReviewCard {
    /// How many more come due before the day ends, when any do. The two
    /// counts are read a moment apart, so today never counts as less.
    pub fn later_today(&self) -> Option<u32> {
        self.due_today
            .checked_sub(self.due_now)
            .filter(|later| *later > 0)
    }

    /// The three decks with the most due now, ties by name without letter
    /// case, then as written, whatever order review sent them in.
    pub fn top_decks(&self) -> Vec<&ReviewDeck> {
        let mut decks: Vec<&ReviewDeck> = self.decks.iter().collect();
        decks.sort_by(|a, b| {
            b.due_now
                .cmp(&a.due_now)
                .then_with(|| a.name.to_lowercase().cmp(&b.name.to_lowercase()))
                .then_with(|| a.name.cmp(&b.name))
        });
        decks.truncate(REVIEW_DECKS_SHOWN);
        decks
    }

    /// When the next card comes due, from `now`, such as "in 3 hours", or
    /// None when no card is scheduled.
    pub fn next_due_in(&self, now: OffsetDateTime) -> Option<String> {
        self.next_due_at.map(|at| relative::ahead(at - now))
    }
}

/// What Dev flow sends, pinned by `contracts/display/devflow.json`. Like the
/// others, any other shape fails to deserialise, an unknown field included,
/// and every field must be there. Dev flow sends counts, flags, names of
/// kinds and the titles it was given; the words, the outline and the links
/// are decided here.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct DevFlowCard {
    /// What needs the person.
    pub needs: Needs,
    /// How many projects the user has connected.
    pub projects: u32,
    /// Whether any project is stale or its last read failed.
    pub stale: bool,
    /// Whether the user's GitHub link has expired.
    pub needs_relink: bool,
    /// Where the user's Claude login stands.
    pub claude_login: ClaudeLogin,
}

/// What needs the person, as Dev flow counts it: the number the menu says,
/// and the first items of its list, in its order.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Needs {
    pub count: u32,
    pub first: Vec<Need>,
}

/// How many items Home lists, whatever Dev flow sent.
const NEEDS_SHOWN: usize = 3;

impl Needs {
    /// The items Home lists: at most three, in the order Dev flow sent.
    pub fn shown(&self) -> &[Need] {
        &self.first[..self.first.len().min(NEEDS_SHOWN)]
    }

    /// The line under Home's title.
    pub fn line(&self) -> String {
        match self.count {
            0 => "Nothing needs you right now.".into(),
            1 => "1 thing needs you.".into(),
            count => format!("{count} things need you."),
        }
    }
}

/// One item that needs the person: its kind, its title as Dev flow was
/// given it, its project and feature, and the path of its page.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Need {
    pub kind: NeedKind,
    pub title: String,
    pub project: String,
    /// The feature's title, null for an item of no feature. Null is an
    /// answer and absent is not.
    #[serde(deserialize_with = "present_or_null")]
    pub feature: Option<String>,
    pub path: String,
}

/// The prefix of every page a row may link to: Dev flow's own.
const DEVFLOW_PAGES: &str = "/devflow";

impl Need {
    /// The row's link: the path Dev flow sent, when it is one of Dev flow's
    /// own pages, `/devflow` or under it, and nothing else; None otherwise,
    /// and the row is drawn without one. No scheme, no other host, no
    /// backslash, no `..`, nothing but printable ASCII.
    pub fn href(&self) -> Option<&str> {
        let path = self.path.as_str();
        let rest = path.strip_prefix(DEVFLOW_PAGES)?;
        let under = rest.is_empty() || rest.starts_with('/') || rest.starts_with('?');
        let plain = path.bytes().all(|byte| byte.is_ascii_graphic()) && !path.contains('\\');
        let climbs = path
            .split(['/', '?', '#', '&', '='])
            .any(|segment| segment == "..");
        (under && plain && !climbs && !path.starts_with("//")).then_some(path)
    }

    /// The line under the title: what it is, then where, its feature and its
    /// project. An item of a whole project has the project as its title, so
    /// says what it is alone.
    pub fn line(&self) -> String {
        let mut line = self.kind.what().to_string();
        if self.kind.of_a_project() {
            return line;
        }
        if let Some(feature) = &self.feature {
            line.push_str(" · ");
            line.push_str(feature);
        }
        line.push_str(" · ");
        line.push_str(&self.project);
        line
    }
}

/// The kinds Dev flow names, a fixed list: each is a name, never words to
/// show, and the core writes its words. A kind not on the list does not
/// read, so Dev flow's data is the placeholder until the core learns it,
/// and the fixture's tests on both sides fail first.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum NeedKind {
    Merge,
    Waits,
    Questions,
    Decision,
    Step,
    Stopped,
    ProjectStopped,
    ProjectFailing,
    Budget,
    Refused,
    Setup,
    SetupStopped,
    SetupFailed,
    MergedDecision,
}

impl NeedKind {
    /// What the item is, first on the line under its title.
    pub fn what(self) -> &'static str {
        match self {
            NeedKind::Merge => "Ready to merge",
            NeedKind::Waits => "Waits for you",
            NeedKind::Questions => "Questions before it starts",
            NeedKind::Decision => "Decision",
            NeedKind::Step => "Your step",
            NeedKind::Stopped => "Stopped",
            NeedKind::ProjectStopped => "Something landed that Dev flow did not put there",
            NeedKind::ProjectFailing => "Cannot run its cards",
            NeedKind::Budget => "Reached its daily budget",
            NeedKind::Refused => "Too thin to build",
            NeedKind::Setup => "Setup waits for you",
            NeedKind::SetupStopped => "Setup stopped",
            NeedKind::SetupFailed => "Setup failed its check",
            NeedKind::MergedDecision => "Decision of a merged card",
        }
    }

    /// The one word on the right of the row, what the person does with it,
    /// the same word Dev flow's list says.
    pub fn word(self) -> &'static str {
        match self {
            NeedKind::Merge => "Merge",
            NeedKind::Questions => "Answer",
            NeedKind::Decision => "Decide",
            NeedKind::Step => "Do",
            NeedKind::Stopped
            | NeedKind::ProjectStopped
            | NeedKind::ProjectFailing
            | NeedKind::SetupStopped => "Stopped",
            NeedKind::Waits
            | NeedKind::Budget
            | NeedKind::Refused
            | NeedKind::Setup
            | NeedKind::SetupFailed
            | NeedKind::MergedDecision => "Look",
        }
    }

    /// Whether the item is about a whole project, whose title is the
    /// project's name.
    fn of_a_project(self) -> bool {
        matches!(
            self,
            NeedKind::ProjectStopped
                | NeedKind::ProjectFailing
                | NeedKind::Budget
                | NeedKind::Setup
                | NeedKind::SetupStopped
                | NeedKind::SetupFailed
        )
    }
}

/// Where the user's Claude login stands, as Dev flow says it: none given,
/// fine, due for renewal within a month, or past its renewal.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum ClaudeLogin {
    None,
    Ok,
    DueSoon,
    Expired,
}

impl DevFlowCard {
    /// Whether "Needs you" takes the outline of content that needs the
    /// person: something needs them, the link must be renewed, or the
    /// Claude login is due.
    pub fn needs_you(&self) -> bool {
        self.needs.count > 0 || self.needs_relink || self.claude_login_line().is_some()
    }

    /// The line said of the Claude login, from a month before it is due;
    /// None while it is fine or there is none. Said apart, like the link,
    /// rather than counted among what needs the person.
    pub fn claude_login_line(&self) -> Option<&'static str> {
        match self.claude_login {
            ClaudeLogin::DueSoon => Some("Your Claude login is due for renewal"),
            ClaudeLogin::Expired => Some("Your Claude login has expired"),
            ClaudeLogin::None | ClaudeLogin::Ok => None,
        }
    }
}

/// What canary sends, pinned by `contracts/display/canary.json`. Anything
/// else fails to deserialise, an unknown field included, so a change to
/// canary's data shows as a placeholder and fails the fixture test rather
/// than rendering half a card.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct CanaryCard {
    pub account_id: String,
    /// When the token canary verified expires, sent as Unix seconds.
    #[serde(deserialize_with = "unix_seconds")]
    pub token_expires_at: OffsetDateTime,
    pub key_id: String,
    pub python_version: String,
}

impl CanaryCard {
    /// The token's expiry as `HH:MM`, in UTC.
    pub fn valid_until(&self) -> String {
        let at = self.token_expires_at;
        format!("{:02}:{:02}", at.hour(), at.minute())
    }

    /// The key id's first eight characters, enough to tell keys apart.
    pub fn key_id_prefix(&self) -> &str {
        match self.key_id.char_indices().nth(8) {
            Some((end, _)) => &self.key_id[..end],
            None => &self.key_id,
        }
    }
}

fn rfc3339_or_null<'de, D: Deserializer<'de>>(
    deserializer: D,
) -> Result<Option<OffsetDateTime>, D::Error> {
    let text = Option::<String>::deserialize(deserializer)?;
    text.map(|text| OffsetDateTime::parse(&text, &Rfc3339).map_err(serde::de::Error::custom))
        .transpose()
}

// A value or null, which with `deserialize_with` must be there: serde lets
// a plain Option be left out.
fn present_or_null<'de, D: Deserializer<'de>, T: Deserialize<'de>>(
    deserializer: D,
) -> Result<Option<T>, D::Error> {
    Option::<T>::deserialize(deserializer)
}

// Unix seconds as a time in UTC, refusing seconds outside the range `time`
// represents, so the card never has to.
fn unix_seconds<'de, D: Deserializer<'de>>(deserializer: D) -> Result<OffsetDateTime, D::Error> {
    let seconds = i64::deserialize(deserializer)?;
    OffsetDateTime::from_unix_timestamp(seconds).map_err(serde::de::Error::custom)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::display::Unavailable;
    use crate::registry::Feature;
    use serde_json::{Value, json};
    use std::path::Path;

    // A committed display fixture, through the manifest directory, so the
    // test does not depend on where cargo test runs from.
    fn committed(name: &str) -> Value {
        let path = Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../contracts/display")
            .join(name);
        serde_json::from_str(&std::fs::read_to_string(&path).unwrap()).unwrap()
    }

    fn review_fixture() -> Value {
        committed("review.json")
    }

    fn devflow_fixture() -> Value {
        committed("devflow.json")
    }

    fn review(due_now: u32, due_today: u32) -> ReviewCard {
        ReviewCard {
            due_now,
            due_today,
            next_due_at: None,
            decks: Vec::new(),
        }
    }

    fn fetched(name: &str, prefix: &str, data: Result<Value, Unavailable>) -> Fetched {
        Fetched {
            feature: Feature {
                name: name.into(),
                prefix: prefix.into(),
                upstream: "http://127.0.0.1:8081".into(),
                display: Some(format!("{prefix}/api/display")),
                icon: None,
                attention: None,
                sections: Vec::new(),
                menu: true,
            },
            data,
        }
    }

    fn unavailable(name: &str) -> Card {
        Card::Unavailable { name: name.into() }
    }

    fn need(kind: NeedKind, feature: Option<&str>, path: &str) -> Need {
        Need {
            kind,
            title: "Rotate the keys".into(),
            project: "platform".into(),
            feature: feature.map(Into::into),
            path: path.into(),
        }
    }

    fn devflow(count: u32, first: Vec<Need>) -> DevFlowCard {
        DevFlowCard {
            needs: Needs { count, first },
            projects: 1,
            stale: false,
            needs_relink: false,
            claude_login: ClaudeLogin::Ok,
        }
    }

    #[test]
    fn a_feature_that_could_not_be_reached_is_unavailable() {
        let card = Card::from_fetched(fetched("Review", "/review", Err(Unavailable::TimedOut)));
        assert_eq!(card, unavailable("Review"));
    }

    #[test]
    fn data_that_does_not_fit_is_unavailable() {
        let card = Card::from_fetched(fetched("Review", "/review", Ok(json!({ "active": 4 }))));
        assert_eq!(card, unavailable("Review"));
    }

    // serde reads a struct from an array by position, so review's values in
    // order would otherwise make a card.
    #[test]
    fn values_as_a_list_are_unavailable() {
        let values = json!([12, 18, "2026-11-14T07:30:00Z", []]);
        let card = Card::from_fetched(fetched("Review", "/review", Ok(values)));
        assert_eq!(card, unavailable("Review"));
    }

    // The prefix decides, not the name or the data: review's data from a
    // feature the core has no card for is still a placeholder, and so is
    // Canary's, which Home no longer shows.
    #[test]
    fn a_feature_the_core_has_no_card_for_is_unavailable() {
        let card = Card::from_fetched(fetched("Desk", "/desk", Ok(review_fixture())));
        assert_eq!(card, unavailable("Desk"));

        let card = Card::from_fetched(fetched("Review", "/review-two", Ok(review_fixture())));
        assert_eq!(card, unavailable("Review"));
    }

    #[test]
    fn each_feature_takes_its_place_on_home() {
        let home = Home::of(vec![
            fetched("Desk", "/desk", Ok(json!({}))),
            fetched("Review", "/review", Ok(review_fixture())),
            fetched("Dev flow", "/devflow", Err(Unavailable::TimedOut)),
        ]);

        assert_eq!(home.needs, Some(unavailable("Dev flow")));
        assert_eq!(
            home.review,
            Some(Card::Review(
                serde_json::from_value(review_fixture()).unwrap()
            ))
        );
        assert_eq!(home.others, vec![unavailable("Desk")]);
        // Dev flow unread, nobody can say how many things need the person.
        assert_eq!(home.line(), None);
        assert!(!home.is_empty());

        let home = Home::of(vec![fetched("Dev flow", "/devflow", Ok(devflow_fixture()))]);
        assert_eq!(home.review, None);
        assert_eq!(home.line().as_deref(), Some("5 things need you."));

        assert!(Home::of(Vec::new()).is_empty());
    }

    #[test]
    fn the_committed_review_fixture_reads_into_the_card() {
        let card: ReviewCard = serde_json::from_value(review_fixture()).unwrap();

        // 1 794 641 400 seconds is 2026-11-14 07:30:00 UTC.
        assert_eq!(
            card,
            ReviewCard {
                due_now: 12,
                due_today: 18,
                next_due_at: Some(OffsetDateTime::from_unix_timestamp(1_794_641_400).unwrap()),
                decks: vec![
                    ReviewDeck {
                        name: "Real Time Systems".into(),
                        due_now: 8
                    },
                    ReviewDeck {
                        name: "Concurrent Algorithms".into(),
                        due_now: 4
                    },
                ],
            }
        );
    }

    #[test]
    fn no_next_due_reads_as_none() {
        let mut data = review_fixture();
        data["next_due_at"] = Value::Null;
        let card: ReviewCard = serde_json::from_value(data).unwrap();
        assert_eq!(card.next_due_at, None);

        // Any offset is read as the instant it names.
        let mut data = review_fixture();
        data["next_due_at"] = json!("2026-11-14T08:30:00+01:00");
        let card: ReviewCard = serde_json::from_value(data).unwrap();
        assert_eq!(
            card.next_due_at,
            Some(OffsetDateTime::from_unix_timestamp(1_794_641_400).unwrap())
        );
    }

    #[test]
    fn review_data_of_any_other_shape_does_not_read() {
        let mut missing = review_fixture();
        missing.as_object_mut().unwrap().remove("due_today");
        // Null is an answer, absent is not.
        let mut no_next = review_fixture();
        no_next.as_object_mut().unwrap().remove("next_due_at");
        let mut extra = review_fixture();
        extra["label"] = json!("12 cards due");
        let mut extra_in_deck = review_fixture();
        extra_in_deck["decks"][0]["colour"] = json!("red");
        let mut negative = review_fixture();
        negative["due_now"] = json!(-1);
        let mut string_count = review_fixture();
        string_count["due_now"] = json!("12");
        let mut not_a_time = review_fixture();
        not_a_time["next_due_at"] = json!("tomorrow");
        let mut seconds = review_fixture();
        seconds["next_due_at"] = json!(1_794_641_400);
        let mut decks_not_a_list = review_fixture();
        decks_not_a_list["decks"] = json!({ "Real Time Systems": 8 });

        for (case, data) in [
            ("a field missing", missing),
            ("next_due_at missing", no_next),
            ("an unknown field", extra),
            ("an unknown field in a deck", extra_in_deck),
            ("a negative count", negative),
            ("a count as a string", string_count),
            ("a time that is not RFC 3339", not_a_time),
            ("a time as seconds", seconds),
            ("decks that are not a list", decks_not_a_list),
        ] {
            assert!(
                serde_json::from_value::<ReviewCard>(data).is_err(),
                "{case} read"
            );
        }
    }

    #[test]
    fn reviews_data_is_reviews_card() {
        let card = Card::from_fetched(fetched("Review", "/review", Ok(review_fixture())));
        assert_eq!(
            card,
            Card::Review(serde_json::from_value(review_fixture()).unwrap())
        );

        // Dev flow's data is not review's.
        let card = Card::from_fetched(fetched("Review", "/review", Ok(devflow_fixture())));
        assert_eq!(card, unavailable("Review"));
    }

    #[test]
    fn the_fixture_reads_into_the_card() {
        let card: DevFlowCard = serde_json::from_value(devflow_fixture()).unwrap();
        let project = "01900000-0000-7000-8000-000000000011";

        assert_eq!(
            card,
            DevFlowCard {
                needs: Needs {
                    count: 5,
                    first: vec![
                        Need {
                            kind: NeedKind::Merge,
                            title: "Show the habits list".into(),
                            project: "habits".into(),
                            feature: None,
                            path: "/devflow?item=card/01900000-0000-7000-8000-000000000010/42"
                                .into(),
                        },
                        Need {
                            kind: NeedKind::Decision,
                            title: "Should the count be shown in words?".into(),
                            project: "platform".into(),
                            feature: Some("Find your way around".into()),
                            path: format!(
                                "/devflow?item=decision/{project}/717/01900000-0000-7000-8000-000000000020/0"
                            ),
                        },
                        Need {
                            kind: NeedKind::Step,
                            title: "Rotate the keys".into(),
                            project: "platform".into(),
                            feature: Some("Find your way around".into()),
                            path: format!("/devflow?item=step/{project}/11"),
                        },
                    ],
                },
                projects: 2,
                stale: false,
                needs_relink: false,
                claude_login: ClaudeLogin::Ok,
            }
        );

        // The prefix picks it.
        let card = Card::from_fetched(fetched("Dev flow", "/devflow", Ok(devflow_fixture())));
        assert_eq!(
            card,
            Card::DevFlow(serde_json::from_value(devflow_fixture()).unwrap())
        );
    }

    #[test]
    fn every_kind_on_the_list_reads_and_has_its_words() {
        for (name, kind, word) in [
            ("merge", NeedKind::Merge, "Merge"),
            ("waits", NeedKind::Waits, "Look"),
            ("questions", NeedKind::Questions, "Answer"),
            ("decision", NeedKind::Decision, "Decide"),
            ("step", NeedKind::Step, "Do"),
            ("stopped", NeedKind::Stopped, "Stopped"),
            ("project_stopped", NeedKind::ProjectStopped, "Stopped"),
            ("project_failing", NeedKind::ProjectFailing, "Stopped"),
            ("budget", NeedKind::Budget, "Look"),
            ("refused", NeedKind::Refused, "Look"),
            ("setup", NeedKind::Setup, "Look"),
            ("setup_stopped", NeedKind::SetupStopped, "Stopped"),
            ("setup_failed", NeedKind::SetupFailed, "Look"),
            ("merged_decision", NeedKind::MergedDecision, "Look"),
        ] {
            let read: NeedKind = serde_json::from_value(json!(name)).unwrap();
            assert_eq!(read, kind, "{name}");
            assert_eq!(kind.word(), word, "{name}");
            assert!(!kind.what().is_empty(), "{name}");
        }
    }

    #[test]
    fn devflow_data_of_any_other_shape_does_not_read() {
        let mut extra = devflow_fixture();
        extra["label"] = json!("3 waiting for you");
        let mut old = devflow_fixture();
        old["waiting"] = json!(2);
        let mut missing = devflow_fixture();
        missing.as_object_mut().unwrap().remove("needs_relink");
        let mut missing_needs = devflow_fixture();
        missing_needs.as_object_mut().unwrap().remove("needs");
        let mut missing_login = devflow_fixture();
        missing_login
            .as_object_mut()
            .unwrap()
            .remove("claude_login");
        let mut unknown_login = devflow_fixture();
        unknown_login["claude_login"] = json!("due");
        let mut negative = devflow_fixture();
        negative["needs"]["count"] = json!(-1);
        let mut string_count = devflow_fixture();
        string_count["needs"]["count"] = json!("5");
        let mut string_flag = devflow_fixture();
        string_flag["stale"] = json!("false");
        // A kind is a name from the list, never words to show.
        let mut unknown_kind = devflow_fixture();
        unknown_kind["needs"]["first"][0]["kind"] = json!("Merge this now");
        let mut extra_in_item = devflow_fixture();
        extra_in_item["needs"]["first"][0]["label"] = json!("Merge");
        // Null is an answer, absent is not.
        let mut no_feature = devflow_fixture();
        no_feature["needs"]["first"][0]
            .as_object_mut()
            .unwrap()
            .remove("feature");
        let mut no_path = devflow_fixture();
        no_path["needs"]["first"][0]
            .as_object_mut()
            .unwrap()
            .remove("path");
        let mut first_not_a_list = devflow_fixture();
        first_not_a_list["needs"]["first"] = json!({});
        let values = json!([{ "count": 0, "first": [] }, 1, false, false, "ok"]);

        for (case, data) in [
            ("an unknown field", extra),
            ("the old waiting", old),
            ("a field missing", missing),
            ("needs missing", missing_needs),
            ("the login missing", missing_login),
            ("an unknown login state", unknown_login),
            ("a negative count", negative),
            ("a count as a string", string_count),
            ("a flag as a string", string_flag),
            ("an unknown kind", unknown_kind),
            ("an unknown field in an item", extra_in_item),
            ("an item's feature missing", no_feature),
            ("an item's path missing", no_path),
            ("first not a list", first_not_a_list),
            ("its values as a list", values),
        ] {
            // Each gives the placeholder.
            let card = Card::from_fetched(fetched("Dev flow", "/devflow", Ok(data)));
            assert_eq!(card, unavailable("Dev flow"), "{case} read");
        }

        // Review's data is not Dev flow's.
        let card = Card::from_fetched(fetched("Dev flow", "/devflow", Ok(review_fixture())));
        assert_eq!(card, unavailable("Dev flow"));
    }

    #[test]
    fn home_shows_three_at_most_in_the_order_sent() {
        let many: Vec<Need> = ["a", "b", "c", "d", "e"]
            .iter()
            .map(|title| Need {
                title: (*title).into(),
                ..need(NeedKind::Step, None, "/devflow")
            })
            .collect();
        let card = devflow(5, many);
        let titles: Vec<&str> = card
            .needs
            .shown()
            .iter()
            .map(|item| item.title.as_str())
            .collect();
        assert_eq!(titles, ["a", "b", "c"]);
        assert_eq!(devflow(0, Vec::new()).needs.shown(), &[]);
    }

    #[test]
    fn the_line_counts_what_needs_the_person() {
        assert_eq!(
            devflow(0, Vec::new()).needs.line(),
            "Nothing needs you right now."
        );
        assert_eq!(devflow(1, Vec::new()).needs.line(), "1 thing needs you.");
        assert_eq!(devflow(3, Vec::new()).needs.line(), "3 things need you.");
    }

    #[test]
    fn an_item_says_what_it_is_and_where() {
        let step = need(NeedKind::Step, Some("Find your way around"), "/devflow");
        assert_eq!(step.line(), "Your step · Find your way around · platform");
        let merge = need(NeedKind::Merge, None, "/devflow");
        assert_eq!(merge.line(), "Ready to merge · platform");
        // A whole project's item has the project for its title.
        let stopped = need(NeedKind::ProjectStopped, None, "/devflow");
        assert_eq!(
            stopped.line(),
            "Something landed that Dev flow did not put there"
        );
    }

    #[test]
    fn only_dev_flows_own_paths_are_links() {
        for path in [
            "/devflow",
            "/devflow?item=step/01900000-0000-7000-8000-000000000011/11",
            "/devflow/projects",
        ] {
            assert_eq!(
                need(NeedKind::Step, None, path).href(),
                Some(path),
                "{path}"
            );
        }
        for path in [
            "",
            "/",
            "/review",
            "/devflowx",
            "/devflow-evil",
            "//devflow",
            "https://evil.test/devflow",
            "javascript:alert(1)",
            "/devflow/../auth/logout",
            "/devflow?item=..",
            "/devflow\\evil",
            "/devflow?item=a b",
            "/devflow?item=\u{e9}",
            "devflow",
        ] {
            assert_eq!(need(NeedKind::Step, None, path).href(), None, "{path}");
        }
    }

    #[test]
    fn something_needing_the_person_takes_the_outline() {
        let card = |count, needs_relink, claude_login| DevFlowCard {
            needs_relink,
            claude_login,
            ..devflow(count, Vec::new())
        };

        assert!(card(1, false, ClaudeLogin::Ok).needs_you());
        assert!(card(0, true, ClaudeLogin::Ok).needs_you());
        assert!(!card(0, false, ClaudeLogin::Ok).needs_you());
        assert!(!card(0, false, ClaudeLogin::None).needs_you());
        assert!(card(0, false, ClaudeLogin::DueSoon).needs_you());
        assert!(card(0, false, ClaudeLogin::Expired).needs_you());
    }

    #[test]
    fn a_claude_login_needs_him_from_a_month_before_it_is_due() {
        let card = |claude_login| DevFlowCard {
            claude_login,
            ..devflow(0, Vec::new())
        };

        assert_eq!(card(ClaudeLogin::None).claude_login_line(), None);
        assert_eq!(card(ClaudeLogin::Ok).claude_login_line(), None);
        assert_eq!(
            card(ClaudeLogin::DueSoon).claude_login_line(),
            Some("Your Claude login is due for renewal")
        );
        assert_eq!(
            card(ClaudeLogin::Expired).claude_login_line(),
            Some("Your Claude login has expired")
        );
    }

    #[test]
    fn more_later_today_is_what_is_due_today_beyond_now() {
        assert_eq!(review(3, 5).later_today(), Some(2));
        assert_eq!(review(3, 3).later_today(), None);
        // Counted a moment apart, today can trail now; that is not negative.
        assert_eq!(review(3, 2).later_today(), None);
    }

    #[test]
    fn the_next_due_is_relative_to_now() {
        let now = OffsetDateTime::from_unix_timestamp(1_800_000_000).unwrap();
        let next = |seconds: i64| {
            let mut card = review(0, 0);
            card.next_due_at = Some(now + time::Duration::seconds(seconds));
            card.next_due_in(now).unwrap()
        };

        assert_eq!(next(-30), "in under a minute");
        assert_eq!(next(0), "in under a minute");
        assert_eq!(next(59), "in under a minute");
        assert_eq!(next(60), "in 1 minute");
        assert_eq!(next(89), "in 1 minute");
        assert_eq!(next(90), "in 2 minutes");
        assert_eq!(next(59 * 60), "in 59 minutes");
        // Rounded to the nearest, so 59 minutes 40 seconds is an hour.
        assert_eq!(next(59 * 60 + 40), "in 1 hour");
        assert_eq!(next(3 * 3600 - 60), "in 3 hours");
        assert_eq!(next(23 * 3600), "in 23 hours");
        assert_eq!(next(23 * 3600 + 40 * 60), "in 1 day");
        assert_eq!(next(3 * 86_400 + 3600), "in 3 days");

        assert_eq!(review(0, 0).next_due_in(now), None);
    }
}
