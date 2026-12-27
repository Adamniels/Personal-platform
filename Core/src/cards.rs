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
    /// Review's data, for the feature at `/review`.
    Review(ReviewCard),
    /// Dev flow's data, for the feature at `/devflow`.
    DevFlow(DevFlowCard),
    /// A feature whose data could not be shown: it could not be reached,
    /// its data did not fit its type, or the core has no card for it. The
    /// page says so with the registry's name for it; the log says why.
    Unavailable { name: String },
}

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

    /// Dev flow's card, when it was read.
    pub fn devflow(&self) -> Option<&DevFlowCard> {
        match &self.needs {
            Some(Card::DevFlow(devflow)) => Some(devflow),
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
    /// Each project's workers, in the order the projects were connected.
    pub workers: Vec<WorkerBox>,
    /// What happened since midnight yesterday, newest first.
    pub recent: Vec<Happening>,
    /// The cards done on each of the last seven days, today last.
    pub week: Vec<WeekDay>,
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
        devflow_href(&self.path)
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
    /// The projects Home shows, at most six: those with a problem first,
    /// then those working, then the rest, each in the order Dev flow sent.
    pub fn worker_boxes(&self) -> Vec<&WorkerBox> {
        let rank = |each: &WorkerBox| {
            if each.has(WorkerState::Problem) {
                0
            } else if each.has(WorkerState::Working) {
                1
            } else {
                2
            }
        };
        let mut boxes: Vec<&WorkerBox> = self.workers.iter().collect();
        boxes.sort_by_key(|each| rank(each));
        boxes.truncate(BOXES_SHOWN);
        boxes
    }

    /// The workers card's sum, "2 working, 1 free, 1 on hold", over every
    /// project, each state said only when a worker is in it.
    pub fn workers_line(&self) -> String {
        let count = |state| {
            self.workers
                .iter()
                .map(|each| each.count(state))
                .sum::<u32>()
        };
        let said: Vec<String> = [
            (count(WorkerState::Working), "working"),
            (count(WorkerState::Free), "free"),
            (count(WorkerState::OnHold), "on hold"),
            (count(WorkerState::Problem), "with a problem"),
        ]
        .into_iter()
        .filter(|(count, _)| *count > 0)
        .map(|(count, words)| format!("{count} {words}"))
        .collect();
        if said.is_empty() {
            "No worker placed".into()
        } else {
            said.join(", ")
        }
    }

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

/// How many projects Home shows; "All projects" leads to the rest.
const BOXES_SHOWN: usize = 6;

/// One project's workers, as Dev flow sends them: its name, its board,
/// how many of its cards are next, and a row per wanted worker, those idle
/// for the same reason as one.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WorkerBox {
    pub project: String,
    pub path: String,
    pub next: u32,
    pub rows: Vec<WorkerRow>,
}

impl WorkerBox {
    /// The link to the project's board, by the rule of `Need::href`.
    pub fn href(&self) -> Option<&str> {
        devflow_href(&self.path)
    }

    /// How many cards are next, "4 cards next".
    pub fn next_line(&self) -> String {
        match self.next {
            0 => "No cards next".into(),
            1 => "1 card next".into(),
            next => format!("{next} cards next"),
        }
    }

    fn has(&self, state: WorkerState) -> bool {
        self.rows.iter().any(|row| row.state == state)
    }

    fn count(&self, state: WorkerState) -> u32 {
        self.rows
            .iter()
            .filter(|row| row.state == state)
            .map(|row| row.count)
            .sum()
    }
}

/// One row of a project's workers: its state, how many workers it is, and
/// the names and times Dev flow sent, which the words below are written
/// from.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WorkerRow {
    pub state: WorkerState,
    pub count: u32,
    #[serde(deserialize_with = "present_or_null")]
    pub reason: Option<WorkerReason>,
    #[serde(deserialize_with = "present_or_null")]
    pub doing: Option<Doing>,
    #[serde(deserialize_with = "present_or_null")]
    pub title: Option<String>,
    #[serde(deserialize_with = "present_or_null")]
    pub feature: Option<String>,
    #[serde(deserialize_with = "rfc3339_or_null")]
    pub since: Option<OffsetDateTime>,
    #[serde(deserialize_with = "rfc3339_or_null")]
    pub until: Option<OffsetDateTime>,
    pub path: String,
}

/// The four states a worker is in. A state not on the list does not read,
/// as a kind of need does not.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum WorkerState {
    Working,
    Free,
    OnHold,
    Problem,
}

impl WorkerState {
    /// The status label's word.
    pub fn word(self) -> &'static str {
        match self {
            WorkerState::Working => "Working",
            WorkerState::Free => "Free",
            WorkerState::OnHold => "On hold",
            WorkerState::Problem => "Problem",
        }
    }

    /// The status label's colours: running for working, idle for free and
    /// on hold, failed for a problem. Never amber: a worker never needs the
    /// person, what does is under "Needs you".
    pub fn tone(self) -> &'static str {
        match self {
            WorkerState::Working => "running",
            WorkerState::Free | WorkerState::OnHold => "idle",
            WorkerState::Problem => "failed",
        }
    }
}

/// Why a worker is on hold or has a problem. A reason the core does not
/// know yet reads as `Unknown`, so the worker is still shown, as on hold
/// with no reason said.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum WorkerReason {
    AllPaused,
    Paused,
    Schedule,
    Budget,
    UsageLimit,
    ApiCap,
    NoClaudeLogin,
    ClaudeLoginExpired,
    Stopped,
    Unwatched,
    CannotRun,
    Setup,
    Checking,
    Rebuild,
    Starting,
    NotHeard,
    NotStarted,
    Trying,
    #[serde(other)]
    Unknown,
}

impl WorkerReason {
    /// What holds the worker, or what is wrong with it.
    fn what(self) -> &'static str {
        match self {
            WorkerReason::AllPaused => "Everything is paused",
            WorkerReason::Paused => "Paused",
            WorkerReason::Schedule => "Outside its schedule",
            WorkerReason::Budget => "Daily budget reached",
            WorkerReason::UsageLimit => "At Claude's usage limit",
            WorkerReason::ApiCap => "API key spend reached for today",
            WorkerReason::NoClaudeLogin => "No Claude login",
            WorkerReason::ClaudeLoginExpired => "The Claude login has expired",
            WorkerReason::Stopped => "Something landed that Dev flow did not put there",
            WorkerReason::Unwatched => "Its default branch has not been read lately",
            WorkerReason::CannotRun => "Dev flow cannot run its cards",
            WorkerReason::Setup => "It needs setting up",
            WorkerReason::Checking => "Its recipe is being checked",
            WorkerReason::Rebuild => "Being built again",
            WorkerReason::Starting => "Starting",
            WorkerReason::NotHeard => "Not heard from",
            WorkerReason::NotStarted => "It could not start",
            WorkerReason::Trying => "You are trying a feature",
            WorkerReason::Unknown => "On hold",
        }
    }

    /// When a hold with no time of its own ends.
    fn ends(self) -> Option<&'static str> {
        match self {
            WorkerReason::AllPaused | WorkerReason::Paused => Some("Until you continue it"),
            WorkerReason::Schedule => Some("No schedule is on"),
            WorkerReason::NoClaudeLogin => Some("Until you give one"),
            WorkerReason::ClaudeLoginExpired => Some("Until you give a new one"),
            WorkerReason::Stopped => Some("Until you resume it"),
            WorkerReason::Setup => Some("Until it is set up"),
            WorkerReason::Trying => Some("Until you close it"),
            WorkerReason::Unwatched
            | WorkerReason::Checking
            | WorkerReason::Rebuild
            | WorkerReason::Starting => Some("Starts by itself"),
            WorkerReason::Budget
            | WorkerReason::UsageLimit
            | WorkerReason::ApiCap
            | WorkerReason::CannotRun
            | WorkerReason::NotHeard
            | WorkerReason::NotStarted
            | WorkerReason::Unknown => None,
        }
    }
}

/// What a working worker does to its card. One the core does not know yet
/// reads as `Other`, "Running".
#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Doing {
    Reading,
    Building,
    Checking,
    Reviewing,
    Fixing,
    JoiningChanges,
    #[serde(other)]
    Other,
}

impl Doing {
    fn word(self) -> &'static str {
        match self {
            Doing::Reading => "Reading",
            Doing::Building => "Building",
            Doing::Checking => "Checking",
            Doing::Reviewing => "Reviewing",
            Doing::Fixing => "Fixing",
            Doing::JoiningChanges => "Joining changes",
            Doing::Other => "Running",
        }
    }
}

impl WorkerRow {
    /// The row's first line: the card it works on, "No cards to take", what
    /// holds it, or what is wrong, a time it names said from `now`.
    pub fn title(&self, now: OffsetDateTime) -> String {
        match self.state {
            WorkerState::Working => self.title.clone().unwrap_or_else(|| {
                if self.doing == Some(Doing::Checking) {
                    "Checking the recipe".into()
                } else {
                    "Setting the project up".into()
                }
            }),
            WorkerState::Free => "No cards to take".into(),
            WorkerState::OnHold => match (self.reason, &self.title) {
                // Its place is lent to the person's copy of a feature.
                (Some(WorkerReason::Trying), Some(feature)) => format!("You are trying {feature}"),
                (reason, _) => reason.unwrap_or(WorkerReason::Unknown).what().into(),
            },
            WorkerState::Problem => match (self.reason, self.since) {
                (Some(WorkerReason::NotHeard), Some(since)) => {
                    format!("Not heard from since {}", since_when(since, now))
                }
                (Some(WorkerReason::NotHeard), None) => "Not heard from yet".into(),
                (Some(reason), _) => reason.what().into(),
                (None, _) => "Something is wrong".into(),
            },
        }
    }

    /// The line under it: what is done to the card and for how long, what
    /// waits for the person, or when the hold ends; None when there is
    /// nothing more to say.
    pub fn line(&self, now: OffsetDateTime) -> Option<String> {
        match self.state {
            WorkerState::Working => {
                let mut line = self.doing.unwrap_or(Doing::Other).word().to_string();
                if let Some(since) = self.since {
                    line.push_str(" for ");
                    line.push_str(&elapsed(now - since));
                }
                if let Some(feature) = &self.feature {
                    line.push_str(" · ");
                    line.push_str(feature);
                }
                Some(line)
            }
            WorkerState::Free => self
                .title
                .as_ref()
                .map(|title| format!("{title} waits for you")),
            WorkerState::OnHold => {
                let reason = self.reason.unwrap_or(WorkerReason::Unknown);
                match self.until {
                    Some(until) if reason == WorkerReason::CannotRun => {
                        Some(format!("Tries again {}", when(until, now)))
                    }
                    Some(until) if reason == WorkerReason::Trying => {
                        Some(format!("Closes by itself {}", when(until, now)))
                    }
                    Some(until) => Some(format!("Starts by itself {}", when(until, now))),
                    None => reason.ends().map(Into::into),
                }
            }
            WorkerState::Problem => None,
        }
    }

    /// "2 workers", for a row of more than one.
    pub fn count_line(&self) -> Option<String> {
        (self.count > 1).then(|| format!("{} workers", self.count))
    }

    /// The row's link, where it is acted on, by the rule of `Need::href`.
    pub fn href(&self) -> Option<&str> {
        devflow_href(&self.path)
    }
}

/// How many lines of what happened Home shows, whatever Dev flow sent.
const HAPPENED_SHOWN: usize = 5;

impl DevFlowCard {
    /// The lines "Since yesterday" shows: at most five, in the order Dev
    /// flow sent, newest first.
    pub fn recent_shown(&self) -> &[Happening] {
        &self.recent[..self.recent.len().min(HAPPENED_SHOWN)]
    }

    /// How many cards were done in the week.
    pub fn week_total(&self) -> u32 {
        self.week.iter().map(|day| day.cards).sum()
    }

    /// The week's heading, its finding: "13 cards done in 7 days".
    pub fn week_heading(&self) -> String {
        let days = self.week.len();
        match self.week_total() {
            1 => format!("1 card done in {days} days"),
            total => format!("{total} cards done in {days} days"),
        }
    }

    /// The week's bars, in the order sent, each its height as a share of
    /// the busiest day's, in whole percent; a day with none is 0.
    pub fn week_bars(&self) -> Vec<Bar> {
        let most = self.week.iter().map(|day| day.cards).max().unwrap_or(0);
        self.week
            .iter()
            .map(|day| Bar {
                letters: day.letters(),
                said: day.said(),
                cards: day.cards,
                height: (day.cards * 100).checked_div(most).unwrap_or(0),
            })
            .collect()
    }
}

/// One line of what happened, as Dev flow sends it: its kind, how many
/// cards, the title it is about, its project, when and its page. The words
/// are written here.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Happening {
    pub kind: HappenedKind,
    pub count: u32,
    /// The feature's or the card's title; null for cards merged on their
    /// own, which are said by their project.
    #[serde(deserialize_with = "present_or_null")]
    pub title: Option<String>,
    pub project: String,
    #[serde(deserialize_with = "rfc3339")]
    pub at: OffsetDateTime,
    pub path: String,
}

/// The kinds of what happened, a fixed list, as `NeedKind` is: a kind not
/// on it does not read.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum HappenedKind {
    CardsMerged,
    FeatureMerged,
    FeatureApproved,
    CardStopped,
}

impl Happening {
    /// What happened, in words: "7 cards were merged in Find your way
    /// around", "Usage is in main", "Usage was approved", "Show the habits
    /// list stopped".
    pub fn line(&self) -> String {
        let about = self.title.as_deref().unwrap_or(&self.project);
        match self.kind {
            HappenedKind::CardsMerged if self.count == 1 => {
                format!("1 card was merged in {about}")
            }
            HappenedKind::CardsMerged => {
                format!("{} cards were merged in {about}", self.count)
            }
            HappenedKind::FeatureMerged => format!("{about} is in main"),
            HappenedKind::FeatureApproved => format!("{about} was approved"),
            HappenedKind::CardStopped => format!("{about} stopped"),
        }
    }

    /// When, from `now`, both in the time's own offset: "07:40" today and
    /// "25 Dec" before.
    pub fn time(&self, now: OffsetDateTime) -> String {
        if now.to_offset(self.at.offset()).date() == self.at.date() {
            clock(self.at)
        } else {
            day_month(self.at.date())
        }
    }

    /// The time as a machine reads it, for the `datetime` attribute.
    pub fn datetime(&self) -> String {
        self.at.format(&Rfc3339).unwrap_or_default()
    }

    /// The line's link, its page, by the rule of `Need::href`.
    pub fn href(&self) -> Option<&str> {
        devflow_href(&self.path)
    }
}

/// One day of the week, as Dev flow sends it: the day in the person's zone
/// and how many cards were done on it.
#[derive(Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WeekDay {
    #[serde(deserialize_with = "plain_date")]
    pub day: time::Date,
    pub cards: u32,
}

const DAY_LETTERS: [&str; 7] = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];
const DAY_NAMES: [&str; 7] = [
    "Monday",
    "Tuesday",
    "Wednesday",
    "Thursday",
    "Friday",
    "Saturday",
    "Sunday",
];

impl WeekDay {
    /// The day's two letters, under its bar: "Mo".
    pub fn letters(&self) -> &'static str {
        DAY_LETTERS[usize::from(self.day.weekday().number_days_from_monday())]
    }

    /// The bar in words, for a screen reader: "Monday 21 Dec, 3 cards".
    pub fn said(&self) -> String {
        let name = DAY_NAMES[usize::from(self.day.weekday().number_days_from_monday())];
        let cards = match self.cards {
            1 => "1 card".to_string(),
            cards => format!("{cards} cards"),
        };
        format!("{name} {}, {cards}", day_month(self.day))
    }
}

/// One bar of the week as Home draws it.
#[derive(Debug, PartialEq, Eq)]
pub struct Bar {
    pub letters: &'static str,
    pub said: String,
    pub cards: u32,
    /// Its height, as a share of the busiest day's, 0 to 100.
    pub height: u32,
}

/// A day as "25 Dec".
fn day_month(date: time::Date) -> String {
    format!(
        "{} {}",
        date.day(),
        MONTHS[usize::from(u8::from(date.month())) - 1]
    )
}

/// A time's wall clock in its own offset, the person's zone as Dev flow
/// sent it: "10:26".
fn clock(at: OffsetDateTime) -> String {
    format!("{:02}:{:02}", at.hour(), at.minute())
}

const WEEKDAYS: [&str; 7] = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
const MONTHS: [&str; 12] = [
    "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec",
];

/// When a time comes, from `now`, both in the time's own offset: "today
/// 18:00", "tomorrow 00:00", a weekday within the week, and a date further
/// out.
fn when(at: OffsetDateTime, now: OffsetDateTime) -> String {
    let today = now.to_offset(at.offset()).date();
    let days = (at.date() - today).whole_days();
    let day = match days {
        0 => "today".to_string(),
        1 => "tomorrow".to_string(),
        2..=6 => WEEKDAYS[usize::from(at.weekday().number_days_from_monday())].to_string(),
        _ => format!(
            "{} {}",
            at.day(),
            MONTHS[usize::from(u8::from(at.month())) - 1]
        ),
    };
    format!("{day} {}", clock(at))
}

/// When a time that has passed was, from `now`, both in the time's own
/// offset: "10:26" today, "yesterday 22:05", and a date before that, so a
/// worker quiet since an earlier day does not read as quiet since today.
fn since_when(at: OffsetDateTime, now: OffsetDateTime) -> String {
    let today = now.to_offset(at.offset()).date();
    match (today - at.date()).whole_days() {
        ..=0 => clock(at),
        1 => format!("yesterday {}", clock(at)),
        _ => format!(
            "{} {} {}",
            at.day(),
            MONTHS[usize::from(u8::from(at.month())) - 1],
            clock(at)
        ),
    }
}

/// How long a run has gone: "under a minute", "12 min", "1 h 5 min".
fn elapsed(span: time::Duration) -> String {
    let minutes = span.whole_minutes();
    match minutes {
        ..=0 => "under a minute".into(),
        1..=59 => format!("{minutes} min"),
        _ => format!("{} h {} min", minutes / 60, minutes % 60),
    }
}

/// A link to one of Dev flow's own pages, `/devflow` or under it, and
/// nothing else: no scheme, no other host, no backslash, no `..`, nothing
/// but printable ASCII.
fn devflow_href(path: &str) -> Option<&str> {
    let rest = path.strip_prefix(DEVFLOW_PAGES)?;
    let under = rest.is_empty() || rest.starts_with('/') || rest.starts_with('?');
    let plain = path.bytes().all(|byte| byte.is_ascii_graphic()) && !path.contains('\\');
    let climbs = path
        .split(['/', '?', '#', '&', '='])
        .any(|segment| segment == "..");
    (under && plain && !climbs && !path.starts_with("//")).then_some(path)
}

fn rfc3339_or_null<'de, D: Deserializer<'de>>(
    deserializer: D,
) -> Result<Option<OffsetDateTime>, D::Error> {
    let text = Option::<String>::deserialize(deserializer)?;
    text.map(|text| OffsetDateTime::parse(&text, &Rfc3339).map_err(serde::de::Error::custom))
        .transpose()
}

fn rfc3339<'de, D: Deserializer<'de>>(deserializer: D) -> Result<OffsetDateTime, D::Error> {
    let text = String::deserialize(deserializer)?;
    OffsetDateTime::parse(&text, &Rfc3339).map_err(serde::de::Error::custom)
}

// A day as "2026-12-27", and nothing else.
fn plain_date<'de, D: Deserializer<'de>>(deserializer: D) -> Result<time::Date, D::Error> {
    let text = String::deserialize(deserializer)?;
    let format = time::format_description::parse_borrowed::<2>("[year]-[month]-[day]")
        .map_err(serde::de::Error::custom)?;
    time::Date::parse(&text, &format).map_err(serde::de::Error::custom)
}

// A value or null, which with `deserialize_with` must be there: serde lets
// a plain Option be left out.
fn present_or_null<'de, D: Deserializer<'de>, T: Deserialize<'de>>(
    deserializer: D,
) -> Result<Option<T>, D::Error> {
    Option::<T>::deserialize(deserializer)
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
            workers: Vec::new(),
            recent: Vec::new(),
            week: Vec::new(),
        }
    }

    fn at(text: &str) -> OffsetDateTime {
        OffsetDateTime::parse(text, &Rfc3339).unwrap()
    }

    // The fixture's workers, as contracts/display/devflow.json has them.
    fn fixture_workers() -> Vec<WorkerBox> {
        let habits = "/devflow/projects/01900000-0000-7000-8000-000000000010";
        let platform = "/devflow/projects/01900000-0000-7000-8000-000000000011";
        vec![
            WorkerBox {
                project: "habits".into(),
                path: habits.into(),
                next: 4,
                rows: vec![
                    WorkerRow {
                        reason: Some(WorkerReason::NotHeard),
                        path: format!("{habits}/workers"),
                        ..row(WorkerState::Problem)
                    },
                    WorkerRow {
                        doing: Some(Doing::Building),
                        title: Some("Show the habits list".into()),
                        since: Some(at("2026-12-27T10:02:00+01:00")),
                        path: "/devflow/running".into(),
                        ..row(WorkerState::Working)
                    },
                    WorkerRow {
                        count: 2,
                        title: Some("Rotate the keys".into()),
                        path: "/devflow?item=step/01900000-0000-7000-8000-000000000010/11".into(),
                        ..row(WorkerState::Free)
                    },
                ],
            },
            WorkerBox {
                project: "platform".into(),
                path: platform.into(),
                next: 1,
                rows: vec![WorkerRow {
                    reason: Some(WorkerReason::Schedule),
                    until: Some(at("2026-12-27T18:00:00+01:00")),
                    path: format!("{platform}/settings#settings-schedules"),
                    ..row(WorkerState::OnHold)
                }],
            },
        ]
    }

    // The fixture's lines of what happened, as contracts/display/devflow.json
    // has them.
    fn fixture_recent() -> Vec<Happening> {
        let habits = "/devflow/projects/01900000-0000-7000-8000-000000000010";
        let platform = "/devflow/projects/01900000-0000-7000-8000-000000000011";
        vec![
            happening(
                HappenedKind::CardsMerged,
                7,
                Some("Find your way around"),
                "platform",
                "2026-12-27T07:40:00+01:00",
                &format!("{platform}/features/701"),
            ),
            happening(
                HappenedKind::CardStopped,
                1,
                Some("Show the habits list"),
                "habits",
                "2026-12-27T06:15:00+01:00",
                &format!("{habits}/cards/42"),
            ),
            happening(
                HappenedKind::FeatureApproved,
                1,
                Some("Usage in plain words"),
                "platform",
                "2026-12-26T21:05:00+01:00",
                &format!("{platform}/features/650"),
            ),
            happening(
                HappenedKind::FeatureMerged,
                1,
                Some("Settings is a page"),
                "platform",
                "2026-12-26T18:30:00+01:00",
                &format!("{platform}/features/640"),
            ),
            happening(
                HappenedKind::CardsMerged,
                2,
                None,
                "habits",
                "2026-12-26T09:10:00+01:00",
                habits,
            ),
        ]
    }

    fn fixture_week() -> Vec<WeekDay> {
        [2, 0, 1, 0, 0, 3, 7]
            .into_iter()
            .enumerate()
            .map(|(at, cards)| WeekDay {
                day: time::Date::from_calendar_date(2026, time::Month::December, 21 + at as u8)
                    .unwrap(),
                cards,
            })
            .collect()
    }

    fn happening(
        kind: HappenedKind,
        count: u32,
        title: Option<&str>,
        project: &str,
        at_: &str,
        path: &str,
    ) -> Happening {
        Happening {
            kind,
            count,
            title: title.map(Into::into),
            project: project.into(),
            at: at(at_),
            path: path.into(),
        }
    }

    #[test]
    fn home_says_what_happened_in_words() {
        let now = at("2026-12-27T10:00:00+01:00");
        let card = DevFlowCard {
            recent: fixture_recent(),
            ..devflow(0, Vec::new())
        };
        let said: Vec<(String, String)> = card
            .recent_shown()
            .iter()
            .map(|line| (line.time(now), line.line()))
            .collect();
        assert_eq!(
            said,
            [
                ("07:40", "7 cards were merged in Find your way around"),
                ("06:15", "Show the habits list stopped"),
                ("26 Dec", "Usage in plain words was approved"),
                ("26 Dec", "Settings is a page is in main"),
                ("26 Dec", "2 cards were merged in habits"),
            ]
            .map(|(time, line)| (time.to_string(), line.to_string()))
        );

        // Every kind reads from its name, one card is said as one, and a
        // card merged on its own is said by its project.
        for (name, kind) in [
            ("cards_merged", HappenedKind::CardsMerged),
            ("feature_merged", HappenedKind::FeatureMerged),
            ("feature_approved", HappenedKind::FeatureApproved),
            ("card_stopped", HappenedKind::CardStopped),
        ] {
            let read: HappenedKind = serde_json::from_value(json!(name)).unwrap();
            assert_eq!(read, kind, "{name}");
        }
        let one = happening(
            HappenedKind::CardsMerged,
            1,
            None,
            "habits",
            "2026-12-27T00:00:00+01:00",
            "/devflow/projects/x",
        );
        assert_eq!(one.line(), "1 card was merged in habits");
        // Midnight is today; a minute before is yesterday's date.
        assert_eq!(one.time(now), "00:00");
        let late = happening(
            HappenedKind::CardStopped,
            1,
            Some("Late"),
            "habits",
            "2026-12-26T23:59:00+01:00",
            "/devflow",
        );
        assert_eq!(late.time(now), "26 Dec");
        // Today is the day in the time's own offset: 00:30 there is today
        // though it is still the 26th in UTC.
        let early = happening(
            HappenedKind::CardStopped,
            1,
            Some("Early"),
            "habits",
            "2026-12-27T00:30:00+01:00",
            "/devflow",
        );
        assert_eq!(early.time(at("2026-12-26T23:45:00Z")), "00:30");
        // An unknown kind does not read, so the card is the placeholder.
        let mut data = devflow_fixture();
        data["recent"][0]["kind"] = json!("card_built");
        assert!(serde_json::from_value::<DevFlowCard>(data).is_err());
        // At most five, whatever was sent.
        let mut more = fixture_recent();
        more.extend(fixture_recent());
        let card = DevFlowCard {
            recent: more,
            ..devflow(0, Vec::new())
        };
        assert_eq!(card.recent_shown().len(), 5);
        // Each line leads to its page, only Dev flow's own.
        assert_eq!(
            fixture_recent()[0].href(),
            Some("/devflow/projects/01900000-0000-7000-8000-000000000011/features/701")
        );
        let elsewhere = happening(
            HappenedKind::FeatureMerged,
            1,
            Some("X"),
            "p",
            "2026-12-27T07:40:00+01:00",
            "https://evil.test/devflow",
        );
        assert_eq!(elsewhere.href(), None);
    }

    #[test]
    fn the_week_is_its_bars_and_its_finding() {
        let card = DevFlowCard {
            week: fixture_week(),
            ..devflow(0, Vec::new())
        };
        assert_eq!(card.week_heading(), "13 cards done in 7 days");
        let bars = card.week_bars();
        assert_eq!(
            bars.iter()
                .map(|bar| (bar.letters, bar.cards, bar.height))
                .collect::<Vec<_>>(),
            [
                ("Mo", 2, 28),
                ("Tu", 0, 0),
                ("We", 1, 14),
                ("Th", 0, 0),
                ("Fr", 0, 0),
                ("Sa", 3, 42),
                ("Su", 7, 100),
            ]
        );
        assert_eq!(bars[0].said, "Monday 21 Dec, 2 cards");
        assert_eq!(bars[2].said, "Wednesday 23 Dec, 1 card");
        assert_eq!(bars[1].said, "Tuesday 22 Dec, 0 cards");
        // One card is said as one, and a week of none has no bar higher
        // than another.
        let mut week = fixture_week();
        for day in &mut week {
            day.cards = 0;
        }
        week[6].cards = 1;
        let card = DevFlowCard {
            week,
            ..devflow(0, Vec::new())
        };
        assert_eq!(card.week_heading(), "1 card done in 7 days");
        // A day of any other shape does not read.
        let mut data = devflow_fixture();
        data["week"][0]["day"] = json!("21 Dec");
        assert!(serde_json::from_value::<DevFlowCard>(data).is_err());
    }

    fn row(state: WorkerState) -> WorkerRow {
        WorkerRow {
            state,
            count: 1,
            reason: None,
            doing: None,
            title: None,
            feature: None,
            since: None,
            until: None,
            path: "/devflow".into(),
        }
    }

    fn held(reason: WorkerReason, until: Option<&str>) -> WorkerRow {
        WorkerRow {
            reason: Some(reason),
            until: until.map(at),
            ..row(WorkerState::OnHold)
        }
    }

    #[test]
    fn home_says_each_state_in_words() {
        // Noon in the person's zone, an hour east of UTC.
        let now = at("2026-12-27T12:00:00+01:00");

        // Working: the card, what is done to it, and for how long.
        let working = WorkerRow {
            doing: Some(Doing::Building),
            title: Some("Show the habits list".into()),
            since: Some(at("2026-12-27T11:48:00+01:00")),
            ..row(WorkerState::Working)
        };
        assert_eq!(working.title(now), "Show the habits list");
        assert_eq!(working.line(now).as_deref(), Some("Building for 12 min"));
        assert_eq!(
            (working.state.word(), working.state.tone()),
            ("Working", "running")
        );
        let long = WorkerRow {
            doing: Some(Doing::JoiningChanges),
            feature: Some("Find your way around".into()),
            since: Some(at("2026-12-27T10:55:00+01:00")),
            ..row(WorkerState::Working)
        };
        assert_eq!(long.title(now), "Setting the project up");
        assert_eq!(
            long.line(now).as_deref(),
            Some("Joining changes for 1 h 5 min · Find your way around")
        );
        for (doing, word) in [
            ("reading", "Reading"),
            ("building", "Building"),
            ("checking", "Checking"),
            ("reviewing", "Reviewing"),
            ("fixing", "Fixing"),
            ("joining_changes", "Joining changes"),
            ("dreaming", "Running"),
        ] {
            let doing: Doing = serde_json::from_value(json!(doing)).unwrap();
            assert_eq!(doing.word(), word);
        }

        // Free: no cards to take, and what waits for the person, two as one row.
        let free = WorkerRow {
            count: 2,
            title: Some("Rotate the keys".into()),
            ..row(WorkerState::Free)
        };
        assert_eq!(free.title(now), "No cards to take");
        assert_eq!(
            free.line(now).as_deref(),
            Some("Rotate the keys waits for you")
        );
        assert_eq!(free.count_line().as_deref(), Some("2 workers"));
        assert_eq!(row(WorkerState::Free).line(now), None);
        assert_eq!(row(WorkerState::Free).count_line(), None);
        assert_eq!((free.state.word(), free.state.tone()), ("Free", "idle"));

        // On hold: what holds it and when it ends, in the person's zone.
        let schedule = held(WorkerReason::Schedule, Some("2026-12-27T18:00:00+01:00"));
        assert_eq!(schedule.title(now), "Outside its schedule");
        assert_eq!(
            schedule.line(now).as_deref(),
            Some("Starts by itself today 18:00")
        );
        assert_eq!(
            (schedule.state.word(), schedule.state.tone()),
            ("On hold", "idle")
        );
        let budget = held(WorkerReason::Budget, Some("2026-12-28T00:00:00+01:00"));
        assert_eq!(
            budget.line(now).as_deref(),
            Some("Starts by itself tomorrow 00:00")
        );
        let limit = held(WorkerReason::UsageLimit, Some("2026-12-30T09:30:00+01:00"));
        assert_eq!(
            limit.line(now).as_deref(),
            Some("Starts by itself Wed 09:30")
        );
        let later = held(WorkerReason::ApiCap, Some("2027-01-05T00:00:00+01:00"));
        assert_eq!(
            later.line(now).as_deref(),
            Some("Starts by itself 5 Jan 00:00")
        );
        let cannot = held(WorkerReason::CannotRun, Some("2026-12-27T12:10:00+01:00"));
        assert_eq!(cannot.line(now).as_deref(), Some("Tries again today 12:10"));
        // Lent to a copy: the feature it is, and when the copy closes.
        let trying = WorkerRow {
            title: Some("Try a feature".into()),
            ..held(WorkerReason::Trying, Some("2026-12-27T14:00:00+01:00"))
        };
        assert_eq!(trying.title(now), "You are trying Try a feature");
        assert_eq!(
            trying.line(now).as_deref(),
            Some("Closes by itself today 14:00")
        );
        let not_up = WorkerRow {
            title: Some("Try a feature".into()),
            ..held(WorkerReason::Trying, None)
        };
        assert_eq!(not_up.line(now).as_deref(), Some("Until you close it"));
        // Wall clock in the offset sent, whatever the core's own: 23:30 UTC
        // is tomorrow 00:30 an hour east.
        let east = held(WorkerReason::Schedule, Some("2026-12-28T00:30:00+01:00"));
        assert_eq!(
            east.line(at("2026-12-27T23:00:00Z")).as_deref(),
            Some("Starts by itself today 00:30")
        );
        for (reason, title, ends) in [
            (
                "all_paused",
                "Everything is paused",
                Some("Until you continue it"),
            ),
            ("paused", "Paused", Some("Until you continue it")),
            (
                "schedule",
                "Outside its schedule",
                Some("No schedule is on"),
            ),
            ("budget", "Daily budget reached", None),
            ("usage_limit", "At Claude's usage limit", None),
            ("api_cap", "API key spend reached for today", None),
            (
                "no_claude_login",
                "No Claude login",
                Some("Until you give one"),
            ),
            (
                "claude_login_expired",
                "The Claude login has expired",
                Some("Until you give a new one"),
            ),
            (
                "stopped",
                "Something landed that Dev flow did not put there",
                Some("Until you resume it"),
            ),
            (
                "unwatched",
                "Its default branch has not been read lately",
                Some("Starts by itself"),
            ),
            ("cannot_run", "Dev flow cannot run its cards", None),
            ("setup", "It needs setting up", Some("Until it is set up")),
            (
                "checking",
                "Its recipe is being checked",
                Some("Starts by itself"),
            ),
            ("rebuild", "Being built again", Some("Starts by itself")),
            ("starting", "Starting", Some("Starts by itself")),
        ] {
            let reason: WorkerReason = serde_json::from_value(json!(reason)).unwrap();
            let row = held(reason, None);
            assert_eq!(row.title(now), title, "{reason:?}");
            assert_eq!(row.line(now).as_deref(), ends, "{reason:?}");
        }

        // A problem: what is wrong, in the danger colours.
        let quiet = WorkerRow {
            reason: Some(WorkerReason::NotHeard),
            since: Some(at("2026-12-27T10:26:00+01:00")),
            ..row(WorkerState::Problem)
        };
        assert_eq!(quiet.title(now), "Not heard from since 10:26");
        // Quiet since an earlier day, the day is said too.
        let yesterday = WorkerRow {
            since: Some(at("2026-12-26T22:05:00+01:00")),
            reason: Some(WorkerReason::NotHeard),
            ..row(WorkerState::Problem)
        };
        assert_eq!(yesterday.title(now), "Not heard from since yesterday 22:05");
        let earlier = WorkerRow {
            since: Some(at("2026-12-20T09:00:00+01:00")),
            reason: Some(WorkerReason::NotHeard),
            ..row(WorkerState::Problem)
        };
        assert_eq!(earlier.title(now), "Not heard from since 20 Dec 09:00");
        assert_eq!(quiet.line(now), None);
        assert_eq!(
            (quiet.state.word(), quiet.state.tone()),
            ("Problem", "failed")
        );
        let never = WorkerRow {
            reason: Some(WorkerReason::NotHeard),
            ..row(WorkerState::Problem)
        };
        assert_eq!(never.title(now), "Not heard from yet");
        let failed = WorkerRow {
            reason: Some(WorkerReason::NotStarted),
            ..row(WorkerState::Problem)
        };
        assert_eq!(failed.title(now), "It could not start");

        // Every state of the contract reads, and one not on it does not.
        for (name, state) in [
            ("working", WorkerState::Working),
            ("free", WorkerState::Free),
            ("on_hold", WorkerState::OnHold),
            ("problem", WorkerState::Problem),
        ] {
            assert_eq!(
                serde_json::from_value::<WorkerState>(json!(name)).unwrap(),
                state
            );
        }
        assert!(serde_json::from_value::<WorkerState>(json!("sleeping")).is_err());
    }

    #[test]
    fn an_unknown_reason_still_shows_the_worker() {
        let mut data = devflow_fixture();
        data["workers"][1]["rows"][0]["reason"] = json!("a_reason_from_later");
        data["workers"][1]["rows"][0]["until"] = Value::Null;
        let Card::DevFlow(card) = Card::from_fetched(fetched("Dev flow", "/devflow", Ok(data)))
        else {
            panic!("an unknown reason left Dev flow unread");
        };
        let row = &card.workers[1].rows[0];
        assert_eq!(row.reason, Some(WorkerReason::Unknown));
        assert_eq!(
            (row.state.word(), row.title(at("2026-12-27T12:00:00+01:00"))),
            ("On hold", "On hold".to_string())
        );
        assert_eq!(row.line(at("2026-12-27T12:00:00+01:00")), None);
        assert_eq!(
            row.href(),
            Some(
                "/devflow/projects/01900000-0000-7000-8000-000000000011/settings#settings-schedules"
            )
        );
    }

    #[test]
    fn the_boxes_put_problems_first_and_show_six() {
        let boxed = |project: &str, state| WorkerBox {
            project: project.into(),
            path: "/devflow/projects".into(),
            next: 0,
            rows: vec![row(state)],
        };
        let card = DevFlowCard {
            workers: vec![
                boxed("a", WorkerState::Free),
                boxed("b", WorkerState::Working),
                boxed("c", WorkerState::OnHold),
                boxed("d", WorkerState::Problem),
                boxed("e", WorkerState::Free),
                boxed("f", WorkerState::Working),
                boxed("g", WorkerState::Free),
            ],
            ..devflow(0, Vec::new())
        };
        let shown: Vec<&str> = card
            .worker_boxes()
            .iter()
            .map(|each| each.project.as_str())
            .collect();
        assert_eq!(shown, ["d", "b", "f", "a", "c", "e"]);
        assert_eq!(
            card.workers_line(),
            "2 working, 3 free, 1 on hold, 1 with a problem"
        );

        let card: DevFlowCard = serde_json::from_value(devflow_fixture()).unwrap();
        assert_eq!(
            card.workers_line(),
            "1 working, 2 free, 1 on hold, 1 with a problem"
        );
        assert_eq!(card.workers[0].next_line(), "4 cards next");
        assert_eq!(card.workers[1].next_line(), "1 card next");
        assert_eq!(devflow(0, Vec::new()).workers_line(), "No worker placed");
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

        let card = Card::from_fetched(fetched("Canary", "/canary", Ok(committed("canary.json"))));
        assert_eq!(card, unavailable("Canary"));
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
                workers: fixture_workers(),
                recent: fixture_recent(),
                week: fixture_week(),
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
        let mut no_workers = devflow_fixture();
        no_workers.as_object_mut().unwrap().remove("workers");
        let mut unknown_state = devflow_fixture();
        unknown_state["workers"][0]["rows"][0]["state"] = json!("Not heard from since 10:26");
        let mut words_in_a_row = devflow_fixture();
        words_in_a_row["workers"][0]["rows"][0]["label"] = json!("Free");
        let mut not_a_time = devflow_fixture();
        not_a_time["workers"][0]["rows"][1]["since"] = json!("10:02");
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
            ("workers missing", no_workers),
            ("an unknown state", unknown_state),
            ("words in a row", words_in_a_row),
            ("a time that is not RFC 3339", not_a_time),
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
