# review

Review is a queue of cards that comes back to the owner, so what he marks as worth remembering
sticks. Cards are added by hand first, and later sent by other features. It is its own feature
rather than part of desk: three features will send it cards, it has its own logic for when a card
returns, and a card needs only a link back to where it came from, see "Being allowed to call is
not a reason to split" in `High-level/docs/feature-contract.md`. Until it was planned, on
2026-11-13, it was described as a part of desk, in `desk/docs/desk-architecture.md`, whose Review
section now points here. Its scope and slices are in its feature issue, #229.

It is the platform's first C# feature, on .NET 10, an ASP.NET Core minimal API app.

It has nothing to do with the brain's review queue, which is where the brain's consolidation
proposals wait for the owner, see "The review queue" in `Brain/docs/trust-model.md`.

## What it serves

- `GET /review/api/health`, `{"status": "ok"}`, without a token. It answers whenever the process
  serves, and says nothing about what review depends on.
- `GET /review/api/whoami`, `{"account_id": "<sub>"}`, the account the request's token names.
  Without a valid token it answers `401` with an empty body.
- `GET /review`, `/review/cards`, `/review/decks` and `/review/study`, with any query, the page:
  `web/dist/index.html`, revalidated on every load. Without a valid token each answers `303` to
  `/auth/refresh?return_to=<the path and query as received, URL encoded>`.
- `GET /review/assets/*`, the page's built files from `web/dist/assets/`, without a token, as the
  brain serves its own: they are the same for everyone and hold no data.
- The user's decks and cards, see "What a card is" below, each route needing a valid token, without
  which it answers `401` with an empty body, and reaching only the user's own rows, through the
  door:
  - `GET /review/api/decks`, every deck, by name without letter case: `id`, `name`, `card_count`
    and `created_at`.
  - `POST /review/api/decks`, `{"name": ...}`, a new deck, `201`.
  - `PATCH /review/api/decks/{id}`, `{"name": ...}`, renames it, `200` with the deck.
  - `DELETE /review/api/decks/{id}`, `204`, or `409` while it holds cards.
  - `GET /review/api/cards`, the cards, newest first, at most 500, each as a single read answers
    it, narrowed to one deck by `?deck=<id>`, to one topic by `?topic=<slug>`, or both.
  - `POST /review/api/cards`, `{"deck_id", "front", "back", "topics": [{"slug", "name"}],
    "source": {"path", "title"} | null}`, a new card, `201`, with `Location` its address. `source`
    may be left out. It is `new` and due at its creation time.
  - `GET /review/api/cards/{id}`: `id`, `deck` (`id` and `name`), `front`, `back`, `topics` in their
    order, `source` or null, `state`, `due`, `last_review`, `version`, `created_at` and
    `updated_at`.
  - `PATCH /review/api/cards/{id}`, `{"version", "deck_id"?, "front"?, "back"?, "topics"?,
    "source"?}`, `200` with the card. It changes the fields given and leaves the rest: a field
    left out stays, and one given as null is changed, so `"source": null` takes the source away.
    Topics are replaced whole. It never touches the schedule, and moves `version` on. `version`,
    the one the change was made from, is required, and one that is not the card's current version
    is `409` and changes nothing, so two tabs cannot silently overwrite each other.
  - `DELETE /review/api/cards/{id}`, `204`, its topics and its grades with it.
  - `GET /review/api/queue`, the cards due at or before now, oldest due first, at most 200, each as
    a single read answers it plus `previews`, `{"again", "hard", "good", "easy"}`, each the time
    that grade, given now, would bring the card back, in `{"cards": [...], "total": n, "as_of":
    ..., "next_due": ... | null}`, where `total` is how many are due in all, `as_of` the now every
    preview was counted from, and `next_due` the earliest due after it, null when no card is
    scheduled after it. Narrowed to one deck by `?deck=<id>`, to one topic by `?topic=<slug>`, or
    both, and `total` and `next_due` with them.
  - `POST /review/api/cards/{id}/grades`, `{"rating": 1-4, "version"}`, grades the card: Again 1,
    Hard 2, Good 3, Easy 4. `201` with the card as it now is and its new `previews`. The `version`
    is the one the grade was given from, and one that is not the card's current version is `409`
    and changes nothing, so a grade sent twice counts once. See "When a card comes back" below.
    After the response, the grade reaches the owner's brain, see "What Review tells the brain".
  - `GET /review/api/display`, what the core's front page shows of review, `{"due_now": n,
    "due_today": n, "next_due_at": ... | null, "decks": [{"name", "due_now"}]}`: `due_now`, the
    cards due at or before now; `due_today`, those due before the day ends, those due now
    included; `next_due_at`, the earliest due after now, in UTC, or null when no card is
    scheduled after it; and `decks`, every deck with a card due now, at most 20, the most due
    first, then by name without letter case. The day ends at 04:00 the next morning on the wall
    clock of `REVIEW_DAY_ZONE`, or at 04:00 the same morning before then, Anki's rule, so a late
    session does not roll over at midnight; a day holding a change of clocks is 23 or 25 hours
    long. It is data, never presentation: the core decides what to show, see "What a feature
    exposes for the front page" in `Core/docs/core-architecture.md`, and the core calls it with
    the user's token in the `Authorization` header. `contracts/display/review.json` pins its
    shape, see `contracts/README.md`.

  Each answers a problem document when it does not do what was asked: `404` for an id in the path
  the user does not have, another user's included, the same answer either way; `409` for a deck
  name the user has in any letter case, a deck holding cards, or a stale `version`; and `422` for a
  rule broken, a `deck_id` the user does not have included, with `errors` naming each field as it is
  on the wire, such as `front`, `topics[1].slug` or `source.path`, and `detail` saying why. A body
  that is not JSON, or JSON of the wrong shape, such as a number where text belongs, is ASP.NET
  Core's own `400`, before any rule is read. Numbers are JSON numbers, never strings holding one.

Everything else is `404`, and any request that changes state from another origin is `403`, before
routing, see "How review authenticates a request" below. An error the service did not plan for is
an RFC 9457 problem document, `application/problem+json` with `status`, `title` and `detail`,
through ASP.NET Core's `AddProblemDetails`, which the page's client reads as the memory centre's
reads the brain's.

## What a card is

A card is something worth remembering, a question and its answer: a **front** and a **back**, both
plain text, each 1 to 4000 characters once surrounding whitespace is trimmed, stored trimmed with
the line breaks inside kept. Characters are counted as Postgres counts them, so an emoji is one.

It lives in exactly one **deck**, review's own organisation, which is how the owner chooses what to
study. A deck has a name, 1 to 100 characters, stored trimmed, unique among the user's decks in any
letter case. A deck holding cards cannot be deleted; its cards are moved or deleted first.

It is about one to five **topics**, the brain's vocabulary, so a grade can later tell the brain
what the owner knows. Review never keeps topic tags of its own. Each topic is the brain's slug, by
the brain's rule, lowercase letters, digits and hyphens, starting with a letter or digit, 1 to 80
characters, with the brain's name for it when the card was saved, 1 to 200 characters, kept as
given: a snapshot, as "A reference to another feature's record is an address plus a snapshot" in
`High-level/docs/feature-contract.md` describes. The slugs on a card are distinct, and kept in the
order given. Review does not ask the brain whether a topic exists: the page picks or creates it in
the brain before saving, and a slug the brain does not know is still a valid name for one, which
an event later makes provisional. So making a card works while the brain is down.

It may have a **source**, the record of another feature it came from, as an address and a
snapshot: a `path` on the platform, at most 500 characters, and its `title` then, 1 to 200
characters. The path is held to the core's rule for a return path, "A return path is only ever a
relative path" in `Core/docs/core-architecture.md`: it starts with one `/` and never two, which
would name another host, and holds no backslash, control character or whitespace, since a browser
reads `\` as `/` and drops tabs and newlines, which turns `/\evil` and `/<tab>/evil` into `//evil`.

And it has its **schedule**, FSRS-6's card state as `py-fsrs` 6.3.3's `Card` holds it: `state`
(`new`, `learning`, `review` or `relearning`), `step`, `stability`, `difficulty`, `due` and
`last_review`. A new card is `new` and due at its creation time; grading reads and writes the rest,
see "When a card comes back" below, and changing a card never touches it, nor does moving it to
another deck. Its `version` moves on with every change, a grade included.

The tables are `decks`, `cards` and `card_topics`, in `migrations/0002_decks_and_cards.sql`, which
checks the same rules again. Each is scoped as "The door" below describes, and every reference
between them carries `user_id`, as the brain's do: a foreign key is checked without row level
security, so one on the id alone would let a card sit in another user's deck.
`IsolationTests.ARowCannotPointAtAnotherUsersRow` checks it. Time comes from the injected
`TimeProvider`, never the clock, and ids are UUIDv7s made by review with `Guid.CreateVersion7`, from
that time.

The routes under `/review/api/` are pinned by `contracts/review/openapi.json`, see "The schema"
below.

## When a card comes back

Grading a card schedules it by FSRS-6, the Free Spaced Repetition Scheduler, Anki's default since
2023, chosen over SM-2 and Leitner boxes with the owner: it predicts forgetting better, and avoids
SM-2's ease hell, where a card failed a few times stays too frequent for good. FSRS models each
card's memory by a stability, the days until the chance of recall falls to 90%, and a difficulty
from 1 to 10. A new card goes through two learning steps, 1 and 10 minutes, before it is scheduled
in whole days by its stability; a card forgotten in review goes through one relearning step of 10
minutes. Each of the four grades moves stability and difficulty by FSRS's formulas, and the next
interval is the one at which recall is predicted to fall to 90%.

It is written here, `src/Review/Scheduling/Fsrs.cs`, because no .NET port is
trusted as a dependency, and it ports `py-fsrs` 6.3.3's `Scheduler`
(https://github.com/open-spaced-repetition/py-fsrs) expression by expression. It is pure:
`Fsrs.Grade(state, rating, now)` gives the next state and `Fsrs.Preview(state, now)` the four
dues, from `Grade` four times, and neither reads the clock. `FsrsTests.EveryReferenceVectorIsReproduced`
holds it to `py-fsrs` value for value, through `tests/Review.Tests/Scheduling/fsrs-vectors.json`,
which `tests/tools/fsrs_vectors.py` writes from `py-fsrs` itself. From the repository root:

```zsh
uv run --with fsrs==6.3.3 python review/tests/tools/fsrs_vectors.py \
  > review/tests/Review.Tests/Scheduling/fsrs-vectors.json
```

It is not run in CI, since the reference changes only when the version does, and adds nothing to
any lockfile.

**The settings** are `py-fsrs` 6.3.3's defaults, as constants in `Fsrs`: its 21 parameters, desired
retention 0.9, the learning and relearning steps above, a maximum interval of 36,500 days, and
fuzzing off. Fuzzing spreads due dates at random so cards learnt together do not stay together; it
is off so intervals are deterministic and testable, and adding it later means an injected random
source. The parameters are FSRS's defaults, fitted to many people's reviews; fitting them to the
owner's own needs hundreds of his grades first, which is why they are kept.

**Grading**, `POST /review/api/cards/{id}/grades`, reads the card, runs `Fsrs.Grade` at the
request's time from the injected `TimeProvider`, and in one transaction updates the card only
`WHERE id = @id AND version = @version`, writing its schedule, `last_review` and `version + 1`, and
logs the grade only when that update changed a row. Every change to a card moves its version, so
the state graded from is the state replaced, and a stale or repeated grade is a `409` that changes
nothing. `updated_at` stays: it says when the card itself was last edited.

**The grade log**, `grades` in `migrations/0003_grades.sql`, keeps every grade from the first: the
rating, when it was given, the days since the card's last grade with their fraction, 0 for the
first, and the card's state, stability and difficulty before and after, with its due after. It is
what later fits FSRS's parameters to the owner's memory, and a review's history cannot be
recreated, so it is history: `review_app` inserts a grade and never changes or deletes one, which
the migration enforces by taking `UPDATE` and `DELETE` back, leaving only `UPDATE` of the
`brain_*` columns, which mark whether the brain has the grade, see "What Review tells the brain"
below. Deleting a card
deletes its grades, since the cascade runs as the table's owner. Like every reference here, a
grade points at its card with `user_id`.

**The queue**, `GET /review/api/queue`, is the cards due at or before now, oldest due first, with
each one's previews, so the page can show on each button when that grade would bring the card back.
A new card is due when it is made, so it is in the queue at once.

## What Review tells the brain

Every grade tells the owner's brain what he recalled and what he forgot, on each of the card's
topics. A grade is direct evidence of what he knows about each, which is what passes the brain's
filter, see `Brain/docs/knowledge-model.md`, and the brain's `assessment` kind was added for it.
It is Review's one call to another service's backend, listed under "Declared calls" in
`High-level/docs/feature-contract.md`.

**The event**, one per topic of the graded card, in the card's topic order, sent as
`POST /brain/api/events`, built in `src/Review/Brain/AssessmentEvents.cs`:

- `verb`: `forgot` for Again, `recalled` for Hard, Good and Easy.
- `topic`: the slug on the card. One the brain does not know becomes a provisional topic there,
  the brain's rule.
- `origin` `review`, `source` `grade`, and `run` the grade's id, so consolidation sees the events
  of one grade as one observation and does not count it once per topic.
- `occurred_at`: the grade's `reviewed_at`, with `occurred_precision` `instant`.
- `evidence`: `Reviewed a card in "<deck>": "<front>", recalled it (Good), 3 days after the last
  review.`, or `forgot it`, with the front cut to 200 characters, the last of them `…`, counted so
  an emoji is never cut in half. A card's first grade ends `its first review.` instead, and one
  less than a day after the last `the same day as the last review.` Days are rounded down.
- `payload_version` 1, and `payload`: `card_id`, `deck_id`, `rating` 1 to 4, `rating_name`
  (`again`, `hard`, `good` or `easy`), `elapsed_days` with its fraction, `state_before`,
  `stability_before` (null for a first grade), `stability_after`, `difficulty_after` and
  `due_after`.
- `idempotency_key`: `<grade id>:<slug>`, so sending an event the brain already has is harmless:
  it answers `200` with the one it holds.

The deck's name, the front and the topics are the card's as they are when the grade is sent, which
for a grade sent at once is the card as it was graded.

**When it is sent.** Grading never waits for the brain: the grade's transaction commits and the
response goes first. Then, with `HttpContext.Response.OnCompleted`, Review sends the user's unsent
grades in the background, with the token the request was verified with, from `IPlatformToken`,
since the brain accepts only a user's token and a job of Review's own has none. The same happens
after any request under `/review/api/` made with a user's token, so the grades left unsent while
the brain was down go after the owner's next request, the core's call for the front page included.
A request made with an agent's token, through the MCP service, sends nothing, see "Agents" below:
its level may be below what the brain asks, which would mark the grades refused for good, and a
grade the owner made in the app would otherwise go to the brain under the agent's key. A grade made
through an agent goes after the owner's next request. Each send
takes the user's oldest unsent grades, at most 50, each with its own events, and runs through the
door as that user, so another user's grades are never sent with this one's token. One send per
user runs at a time; a request during one asks for another after it, with the newer token. The
sending is `src/Review/Brain/GradeSender.cs`, hooked in by `BrainSending.cs`.

**What each answer does**, per grade, in `brain_sent_at`, `brain_refused_at` and
`brain_refused_status` of `grades`:

- every event `201` or `200`: the grade is marked sent;
- a `422`, or any other `4xx` but `401` and `429`: the grade is marked refused with the first such
  status and logged once, with its id and the status, never the token, and is not sent again,
  since it would be refused again. Its other topics' events are still sent;
- a `401`, a `429`, a `5xx`, a timeout of 2 seconds, no connection, or any other answer: the grade
  stays unsent and the send stops there, since the next grade would meet the same brain. The next
  request tries again.

The brain being down changes nothing the owner sees in Review.

**The port and the client.** Everything Review asks the brain goes through `IBrain`, in
`src/Review/Brain/IBrain.cs`, one method, `RecordEvent(token, event, ct)`, answering recorded,
refused with a status, or unavailable. `BrainAdapter` is its one implementation, and the tests
outside it use a fake. The adapter calls the brain's own address, `REVIEW_BRAIN_URL`, never
Caddy's, with `Authorization: Bearer <the user's token>`, the only header carrying it, and the
platform's `Origin`, without which the brain answers `403` to any request that changes state. It
follows no redirect and retries nothing.

It does so through a client generated from `contracts/brain/openapi.json`, as condition 1 of "How
features reach each other" requires, by Kiota 1.38.0, a .NET local tool in
`.config/dotnet-tools.json`, into `src/Review/Brain/Generated/`, which is committed; its types
never leave the adapter. After the brain's schema changes, regenerate it from `review/`:

```zsh
dotnet tool restore
dotnet kiota generate --openapi ../contracts/brain/openapi.json --language CSharp --include-path '/brain/api/events#POST' --class-name BrainClient --namespace-name Review.Brain.Generated --output src/Review/Brain/Generated --exclude-backward-compatible --clean-output
```

`BrainClientTests.TheGeneratedClientIsCurrent` runs the same command into a temporary folder and
compares every file, so a stale client fails the tests. The lock file's `descriptionLocation`, the
schema's path relative to the output folder, is the one thing it does not compare, and Kiota's
`.kiota.log` is git ignored.

## The page

`web/`, a frontend like any other, a `web` folder under its service, so CI and the agents gate and
build it with the rest, see `design/ui/README.md`. It is the memory centre's stack at its versions,
`Brain/web/package.json`, and depends on the components as
`"@platform/ui": "file:../../design/ui"`. Its `index.html` includes the nav's lines from
"Navigation" in `High-level/docs/platform-architecture.md`, with `<platform-nav current="review">`,
and its content sits in `<main class="page">`.

Each section is a page of Review in the menu, which is the only way between them, each with its own
address. A page starts with the package's `PageHeader`, `src/page-header.tsx`: its `h1` is the
section's name, which names the page's `main` and the browser tab, "Cards · Review · Platform",
and Study alone carries the line "Cards that come back to you, so what you mark as worth
remembering sticks." under it. Going to another page scrolls to the top and moves the focus to its
title, `usePageArrival`. The menu marks the page's section by the `section`
attribute of its `<platform-nav>`, which `src/app.tsx` sets, a study session marking Study; the menu
is told no name for the page, which names itself:

| Section | Address         |
| ------- | --------------- |
| Study   | `/review`       |
| Cards   | `/review/cards` |
| Decks   | `/review/decks` |

`/review/study` is the address of a study session, see "Studying" below, a page under Study: its
title is "Session", with the path "Study / Session" back. The address is the state, through the
History API and no router library (`src/address.ts`): the menu's pages and the path's link push
their address, Back and Forward come back as `popstate`, and an address that names no section
shows a not found state. The list of sections lives in `src/sections.ts`,
what each shows in `src/app.tsx`, and the addresses the service answers the page for in
`src/Review/Pages/PageEndpoints.cs`; the sections and the addresses change together.

### Studying

`src/study/`. Study, at `/review`, is the start view: an `h2` with how many cards are due
("12 cards due"), Start everything, the page's one primary action, then two `Card`s, By deck and By
topic, each row a deck's or a topic's name, its due count as a `Badge`, and a secondary Start. A
deck or topic with nothing due is not listed. The counts come from one call, the queue without a
filter, grouped in the browser, so a card with two topics counts under both; when more than 200
are due, the queue answers 200 and the lists say they count the first 200. With nothing due the page
says so, and when the next card is, with a link to Cards.

Start everything and each Start are links to a session's address, `/review/study`, or
`?deck=<id>` or `?topic=<slug>`, styled as buttons by `src/study/app-link.tsx`, which follows an
address of review's in place through `src/address.ts`. It stays in review's frontend, not
`@platform/ui`, until a second feature needs a link drawn as a button.

A session, `src/study/study-session.tsx`, reads the queue for its filter once at the start, again
after every 20 grades and again when it runs out, so a card graded Again that is due again within
the session comes back in it. It shows one card at a time in a `Card` named by its deck, the card's
topics as `Chip`s above its front, then Show answer, primary. Show answer or Space shows the back
under a divider, with the card's source as a link under it when it has one, its title as the text
and its path as the target, and the four grades in one row: Again `destructive`, Hard and Easy
`secondary`, Good `primary`, each with when it would bring the card back, "Good · 4d". On desktop a
muted line under them says "Space to show, 1 to 4 to grade". Above the card the progress reads
"<n> of <total at start>" in the mono font, so a card that comes back after Again can take n past
the total.

The intervals are the queue's `previews`, never computed in the browser, written by
`src/study/intervals.ts` as the time from the queue's `as_of` to the preview, rounded down: `now`
under a minute, then `<n>m`, `<n>h`, `<n>d` under 30 days, `<n>mo` in 30 day months under 365
days, and `<n>y`. Counting from `as_of` rather than the browser's clock matters because a preview
is exact, a learning step a minute or a review four days from `as_of`, and any later clock would
round it down a step.

Keys: Space shows the answer, and 1 to 4 grade, only once it shows; a key held down acts once, and
a key pressed on another control, such as a tab, is that control's own. Focus moves to Show answer
for each new card and to the answer once it shows, so it is read out. A grade is sent once, with
the card's `version`: the buttons and keys are disabled while it is in flight. A `409`, the card
changed elsewhere, reads the queue again and goes on, with a toast "This card changed elsewhere";
any other failure keeps the card shown and the buttons enabled, with the error toast from
`src/providers.tsx`. Every grade refreshes everything under `["review"]`, so Cards shows the new
next due. Leaving needs no confirmation: every grade is already saved.

Finished, the session says "Done for now", how many were reviewed in it, and when the next card is
due, the minutes counted up under an hour so a card graded Again a moment ago reads "in 1 minute",
with a link to Cards; the path is the way back to Study. A session that finds nothing due at the start says so as the start
view does.

On a 390px phone the four grades sit in one row fixed above the bottom tab bar, within thumb reach,
each at least 44px tall with its interval under its name, and the keys line is not shown.

### Cards

`src/cards/`. A `Select` "Deck" filter, "All decks" by default, and "Add card", the page's one
primary button, above the cards, newest first, in the package's `Table`: Front, its first line cut
at 120 characters, Deck, Topics as `Chip`s, and Next due, a relative time ("in 3 days", "now" once
it is due) with the exact time as its title. On phone the table's column priority folds Deck,
Topics and Next due into one mono line under Front, so each card is a stacked row with the same
fields. Each row has Edit and Delete, ghost buttons. With no decks the page says "Make a deck
first", with a link to Decks; with decks and no cards, "No cards yet" with "Add card".

"Add card" opens the form in a `Card` above the list: `TextArea` "Front", `TextArea` "Back",
`Select` "Deck" with the owner's decks and "New deck…", which turns into a `TextField` for the
name and makes the deck when the card is saved, and the topic picker "Topics". Each is required and
refused empty in the form, before anything is sent, and a `422` from review shows on the field it
names. Save is the form's primary button and Close a ghost one, and Ctrl or Cmd with Enter saves.
After a save the form stays open with the deck and topics kept, Front and Back cleared and focus on
Front, so adding ten cards after a lecture is front, back, save, ten times, see "The capturing
costs almost nothing" in `desk/docs/desk-architecture.md`. It remembers the last deck and topics in
`localStorage` under `review-last-card`, a per browser convenience read and written inside `try`
and ignored when unavailable, and offers them on the next visit, dropping silently a deck or topic
that no longer exists and offering a topic that has since become an alias as the topic it resolves
to.

Edit opens the same form in the card's row, which the table draws as selected, and Save sends the
card's `version`, so a card changed elsewhere since is refused with `409` and said in a toast.
Delete asks in a `Dialog`, "Delete this card? Its review history goes with it.", then says "Card
deleted", without undo. One form is open at a time, so the view has one primary button.

### Decks

`src/decks/`. The decks by name, each with its card count as a `Badge`, "Add deck" as the page's
primary button, and Rename, in place, and Delete, ghost buttons, Delete asking first in a `Dialog`.
A duplicate name shows review's `409` on the field. A deck holding cards cannot be deleted, so its
Delete is disabled, with "Move or delete its cards first." as its description and title.

### The data, and the brain's topics

`src/providers.tsx` wraps the page in the package's `ToastProvider`, the two clients below, and
React Query, as the memory centre's does: every failed call raises an error toast in one place,
except a change marked `meta: { fieldErrors: true }`, whose `409` or `422` its form shows on the
field, a change marked `meta: { conflicts: true }`, whose `409` its view says itself, as a study
session does, and a query marked `meta: { ownError: true }`, whose view says it failed itself.
Review's own queries live under `["review"]`, and every change refreshes every query under it, so a
deck's count and a card's deck name are never stale. The page's clock is passed in there too, so a
test sets the time.

`src/api/client.ts` is the page's one way to call a service, as the memory centre's client is, one
implementation over a generated schema instantiated twice: review's, rooted at `/review/api/`, and
the brain's, rooted at `/brain/api/`. Every call goes there with the session cookie, a `401` is
refreshed once, by posting to `/auth/refresh` and repeating the call, and a second `401` sends the
browser to `/auth/refresh?return_to=<path>`. The two instances share one refresh, so calls to
either that get a `401` together wait for the same one. Their GETs are typed from
`src/api/schema.d.ts` and `src/api/brain-schema.d.ts`, and a problem document's `errors`, the
fields a `422` names, are read for the form.

A card's topics are the brain's vocabulary, so the page picks them from the brain's own API,
directly from the browser with the session cookie: the owner holding his token, not review calling
another feature, see "Display and navigation are composed in the browser" in
`High-level/docs/feature-contract.md`. Review's backend never calls the brain for topics.
`GET /brain/api/topics` is read once per opening of a form, cached by React Query under
`["brain", "topics"]`, and `POST /brain/api/topics` with `{"name"}` creates one, canonical, since
the owner named it deliberately, and adds it to that cache. A card stores a topic's slug and its
name at the time, the slug of the topic an alias resolves to when an alias is picked.

The topic picker, `src/topics/topic-picker.tsx`, is the ARIA combobox pattern, a text field that
controls a listbox, built from the package's `TextField` and `Chip`. Typing filters the owner's
topics by name and slug, an alias shown as the topic it resolves to; the arrow keys move the active
option, Enter or a click picks it, and a name no topic has is offered as "Create topic <name>".
Each picked topic is a `Chip` with a ghost button "Remove <name>", Backspace in the empty field
removes the last, and a card takes at most five. When the brain cannot be reached the picker says
"Topics are unavailable while the brain cannot be reached", and the form's Save is disabled with
that as its description, since a card without a topic cannot be saved; the rest of the page works.
It stays in review's frontend, not `@platform/ui`, until a second feature needs it, as
`design/ui/README.md` says.

The tests render the real page at an address over `src/test/fake-platform.ts`, an in-memory stand in
for review's deck and card routes, its queue and grading, and the brain's topic routes behind the
clients' fetch, which keeps the rules the page relies on. Its schedule is not FSRS's: each grade
brings a card back after a fixed interval from a clock the test moves, which is how a card coming
back within a session is tested without waiting. The picker's are checked with axe, `axe-core` run
against the form in jsdom, contrast aside, which jsdom cannot compute.

## The schema

`Microsoft.AspNetCore.OpenApi` generates the OpenAPI document of the API at
`GET /review/api/openapi.json`, needing no token, only when `REVIEW_EXPOSE_OPENAPI=1`, so the
running service serves it nowhere. `ContractTests` writes it with keys sorted, a two space indent
and a trailing newline and checks that it equals `contracts/review/openapi.json` byte for byte,
see `contracts/README.md`. Every route has a summary and named response types, so a change to
either is a diff to review. After changing a route, from this directory:

```zsh
UPDATE_CONTRACTS=1 dotnet test --filter "FullyQualifiedName~ContractTests"
cd web && npm run generate:api
```

The second line writes `web/src/api/schema.d.ts` from the file with `tools/generate-schema.mjs`,
the memory centre's tool, and `web/src/api/brain-schema.d.ts` from `contracts/brain/openapi.json`
the same way, for the brain's topics, and `src/api/schema.test.ts` fails when either is stale. Run
it after the brain's contract changes too. The app is named
for its own assembly, so the document is the same under the tests' host as in the service.

## Running it

From this directory, with the .NET SDK `global.json` pins installed, and the page built first,
since review refuses to start without `web/dist/index.html`, naming it:

```zsh
(cd web && npm ci && npm run build)
REVIEW_APP_DATABASE_URL="postgres://review_app:<password>@127.0.0.1:5432/review" \
  dotnet run --project src/Review -c Release --no-launch-profile
```

The database is migrated first, as the owner, by `dotnet run --project src/Review -c Release
--no-launch-profile -- migrate`, see "Migrating" below. Locally, from the repository root,
`bash scripts/dev/services.sh run review migrate` and `bash scripts/dev/services.sh run review
start` do both, with the strings built from `infra/.env`.

`dotnet run` runs it from this directory, where `web/dist` is, which `RunWorkingDirectory` in
`src/Review/Review.csproj` sets; the Web SDK would otherwise run it from the project's folder. Its
entry in `infra/services.json` starts it the same way, with `REVIEW_LISTEN_ADDR` set to the host
and port the manifest gives. Port 8083 sits beside the brain's 8082, and the Caddyfile's upstream
for `/review` points at it.

Its tests, the steps `.github/workflows/dotnet.yml` runs, against the Postgres in `infra/`:

```zsh
dotnet restore --locked-mode
dotnet format --verify-no-changes --no-restore
dotnet build --no-restore -c Release
REVIEW_TEST_ADMIN_DATABASE_URL="postgres://postgres:$(grep '^POSTGRES_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/postgres" \
REVIEW_APP_DATABASE_URL="postgres://review_app:$(grep '^REVIEW_APP_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/review" \
  dotnet test --no-build --no-restore -c Release
```

The tests that need a database each get one of their own, from `Databases.Review` in
`tests/Review.Tests/Harness/TestDatabase.cs`, the harness `PlatformData.Testing` holds, see
`libs/dotnet/PlatformData/README.md`: once per run it creates a template database, migrated as
`review_owner`, and each test a copy of it, through the Postgres superuser's string,
`REVIEW_TEST_ADMIN_DATABASE_URL`, which only the test step holds, the pattern of the brain's
`tests/harness.py`. Tests that act as review does connect as `review_app`, through
`REVIEW_APP_DATABASE_URL` pointed at their copy. Both are required, and unset is a failure, never a
skip. Tests that need no database take none, and run without either. `MigrateTests` and
`IsolationTests` are also where the shared library's migrator and door are tested on a real
database, so they run whenever `libs/dotnet/` changes.

and the page's, from `web/`, the steps `.github/workflows/web.yml` runs for every frontend:

```zsh
npm ci
npx biome ci .
npx tsc --noEmit
npx vitest run
npm run build
```

`packages.lock.json` is committed beside each project; after changing a package, run
`dotnet restore` without `--locked-mode` once to update it, and commit the change. The default
`.editorconfig` wants no final newline in a C# file, and `dotnet format --no-restore` fixes one.

## Settings

Review reads its settings from the process environment, once, at startup, into one immutable
`ReviewSettings`, in `src/Review/Settings/ReviewSettings.cs`. It loads no `.env` file. Unset means
the default, and a value that is set must parse, or review refuses to start, naming the setting,
rather than quietly using the default. The rules are canary's, written again rather than shared,
since no service imports from another's directory.

- `REVIEW_LISTEN_ADDR`, default `127.0.0.1:8083`: where Kestrel listens, a host and a port, an
  IPv6 host in brackets.
- `REVIEW_CORE_URL`, default `http://127.0.0.1:8080`: the core's own address, never the proxy's,
  where the key set is fetched. A scheme, a host and an optional port, with nothing after it.
- `REVIEW_PUBLIC_ORIGIN`, default `https://platform.test`: the platform's origin exactly as a
  browser sends it, by the same rule as `PublicOrigin::parse` in `Core/src/origin.rs`.
- `REVIEW_EXPOSE_OPENAPI`, default `0`: `1` maps the schema's route, for the contract test and
  regenerating the file, see "The schema". Nothing else is accepted.
- `REVIEW_APP_DATABASE_URL`, required to serve, with no default: review's database as
  `review_app`, `postgres://review_app:<password>@127.0.0.1:5432/review`, the password percent
  encoded. It is parsed once, by `DatabaseUrl.Parse` from `libs/dotnet/PlatformData/`, into
  Npgsql's settings: a `postgres` or `postgresql` scheme, a user and a password, a host, a port,
  5432 when left out, and the database, with no query. It holds a password, so it is never shown, in an error or in the
  settings' `ToString`, and is set on the command that starts review rather than written to a file.
- `REVIEW_OWNER_DATABASE_URL`, the same form as `review_owner`, read by `migrate` alone, see
  "Migrating". Serving never reads it, and `services.sh` unsets it for `start`.
- `REVIEW_DAY_ZONE`, default `Europe/Stockholm`: the time zone whose wall clock says when the day
  ends, at 04:00, for `due_today` in the display data. An IANA name, exactly as the zone names
  itself; a name .NET does not know, or a Windows name, which .NET would otherwise map, stops
  review at startup naming it. One zone for every user until a second user exists, when it
  belongs in the profile.
- `REVIEW_BRAIN_URL`, default `http://127.0.0.1:8082`: the brain's own address, never the
  proxy's, by the rule of `REVIEW_CORE_URL`, where grades are sent, see "What Review tells the
  brain".

The defaults are right on the Mac mini and in CI, so neither sets them, except the listen address,
which the manifest's `start` sets, and the two database strings, which `services.sh` builds from
`infra/.env`.

## The database

Review has a database of its own, `review`, beside the core's and the brain's, in the one Postgres
in `infra/`, created with its two roles by `infra/postgres/initdb/review.sh`, see "The databases"
in `infra/README.md`. Why a database per service, and why the roles are split, is in "Databases,
migrations, and running it" and "Multi user, and how isolation is enforced" in
`High-level/docs/platform-architecture.md`.

- **`review_owner`** owns the tables and runs the migrations. Nothing serving connects as it.
- **`review_app`** is what review serves as. It owns nothing, so row level security applies to it,
  and `migrations/0001_default_privileges.sql` grants it `SELECT`, `INSERT`, `UPDATE` and `DELETE`
  on every table the owner creates and `USAGE` on every sequence, never `TRUNCATE`, and takes
  `CREATE` on `public` from everyone but its owner. A table that needs less revokes it in its own
  migration. Unlike the brain, which deletes nothing, review deletes cards.

### Migrating

Migrations are plain SQL files in `migrations/`, named `NNNN_snake_description.sql`, forward only:
an applied file is never edited, renamed or removed, and a change is a new file. They are embedded
in the assembly, so the command reads them wherever it runs. They run only as a command, never at
startup, since the app role is not allowed to:

```zsh
REVIEW_OWNER_DATABASE_URL="postgres://review_owner:<password>@127.0.0.1:5432/review" \
  dotnet run --project src/Review -c Release --no-launch-profile -- migrate
```

The command is the shared library's, `MigrateCommand` and `Migrator` in
`libs/dotnet/PlatformData/`, which `src/Review/Commands.cs` runs with review's name,
`REVIEW_OWNER_DATABASE_URL` and the files review's assembly embeds; what it does, the lock, the
ledger and every refusal, is in "What it holds" in `libs/dotnet/PlatformData/README.md`. What is
review's own: it reads `REVIEW_OWNER_DATABASE_URL` and nothing else, its lock's key is the first 8
bytes of SHA-256 of `review.migrate`, the key review's migrator had before it moved, and its
files are `migrations/`, embedded by `src/Review/Review.csproj`. With no argument review serves,
and any argument but `migrate` is refused with the usage.

### The door

Every query goes through `UserDb.InUserTransaction(userId, work, cancellationToken)`, the shared
library's door, which sets `review.user_id` for that transaction alone; how, and why it must be
transaction scoped, is in "What it holds" in `libs/dotnet/PlatformData/README.md`. Review
registers one `UserDb`, opened at startup in `src/Review/Commands.cs` with the name `review`,
`ReviewSettings.Service`, as `review_app`, so a database it cannot reach, or a wrong password,
stops review there, naming `REVIEW_APP_DATABASE_URL` and never its password. The work writes its
SQL out, mapped to records with Dapper, so the query a policy guards is the one in review's code.

Review opens no connection of its own: the door opens every one, the owner's one for `migrate`
included, and `IsolationTests.OnlyTheDoorOpensConnections` checks by reflection that no type in
review's assembly holds a connection or a data source in a member.

Every scoped table has `user_id uuid NOT NULL`, row level security enabled and forced, and one
policy, `USING (user_id = nullif(current_setting('review.user_id', true), '')::uuid)` with the same
`WITH CHECK`, the expression `UserDb.GuardFor("review")` returns. With no user set it is null, so a
query outside the door returns nothing rather than everything, and a row written for another user
is refused. `tests/Review.Tests/IsolationTests.cs` proves it on a probe table, and fails for any
table a later migration adds to `public` without exactly that one policy, `schema_migrations`
aside; review leaves no table unguarded on purpose. `migrations/0002_decks_and_cards.sql` still
names the expression `ReviewDb.Guard`, the door's name when it was applied, since an applied
migration is never edited. There is no path around the policies yet: purging and exporting, if
review needs them, are planned later.

## How review authenticates a request

The rules every feature follows are in "How a feature authenticates" in
`High-level/docs/feature-contract.md`. Review holds none of the code for them: `PlatformAuth`, in
`libs/dotnet/PlatformAuth/`, does every check of the token and the origin, and its README says what
it holds and how its tests cover the ways verification breaks. Review references it as a project
and does three things with it, in `src/Review/ReviewApp.cs`:

- `AddPlatformAuth` with `REVIEW_CORE_URL`, which registers the key cache, the handler and the two
  policies. The pages take `PlatformAuthPolicies.Page`, `whoami` and the display take
  `PlatformAuthPolicies.Api`, and the decks', cards', queue's and grades' routes the level each
  names for an agent, see "Agents" below; health and the built files take none.
- `UsePlatformOriginCheck` with `REVIEW_PUBLIC_ORIGIN`, before routing, so every route, one added
  later included, is covered: the decks' and cards' `POST`, `PATCH` and `DELETE` among them.
- `ReviewApp.Build(settings, webRoot, configure)` builds the app; `configure` runs before it is
  built, which is where `Program` sets the listen address and where the tests put the app on a
  test server, with a key cache over the committed key set answered from memory and a clock fixed
  at the committed token's `iat`, both of which `AddPlatformAuth` keeps.

The tests send the ways verification is known to break through review's own routes, as "A
feature's authentication tests are part of the feature template" in
`High-level/docs/how-we-build.md` asks: the committed token is accepted from the cookie and the
header, a missing, expired, wrongly signed or unknown key id token gets `401` from the API, and a
page without a token answers `303` to the refresh endpoint with the way back. That every kind of
invalid token is the same to a page is `PlatformAuth`'s own test.

### Agents

An agent, such as Claude Code in a chat the owner sits in, reaches Review only through the MCP
service, `agents/`, whose Review tools call the routes below with the agent token its key was
exchanged for, in the `Authorization` header and with no `Origin`, see `agents/README.md`. Each
route names the lowest level it takes, by "How a route names a level" in
`libs/dotnet/PlatformAuth/README.md`, with `AgentRoute(level, ...)` in `src/Review/Api/Problems.cs`
instead of `UserRoute`; a token below it gets `403` naming the level. The levels are the columns of
the owner's table in the feature "Access for Claude and other agents", #656, row Review:

| Level        | Routes                                                                                          |
| ------------ | ----------------------------------------------------------------------------------------------- |
| `read`       | `GET /review/api/queue`, `GET /review/api/cards`, `GET /review/api/cards/{id}`, `GET /review/api/decks` |
| `change`     | `POST /review/api/cards`, `PATCH /review/api/cards/{id}`, `POST /review/api/decks`, `PATCH /review/api/decks/{id}`, `POST /review/api/cards/{id}/grades` |
| `everything` | `DELETE /review/api/cards/{id}`, `DELETE /review/api/decks/{id}`                                |

Every other route names no level, so an agent token is no token there: `GET /review/api/display`,
the front page's, which the core calls with the owner's token, and `whoami` answer it `401`, and
the pages `303`, as without a token. A route added later stays closed to agents until a card names
its level. An agent token in the cookie is no token anywhere, since only a browser puts one there.
A grade saved through an agent is the owner's grade, the one he said: the tool never picks one.
`tests/Review.Tests/AgentLevelTests.cs` signs agent tokens at each level with a key of the tests'
own, which the stub core serves beside the committed key set.

## Libraries review is built on

**The .NET 10 SDK, pinned in `global.json`**, with `Directory.Build.props`,
`Directory.Packages.props` and `.editorconfig` holding the same values as `PlatformAuth`'s folder,
copies rather than shared files, since each C# folder builds from its own directory alone. Why .NET
10, the analyzers as the linter and `dotnet format` as the formatter are in "Libraries it is built
on" in `libs/dotnet/PlatformAuth/README.md`.

**One web project, not layered projects.** `src/Review/` is the whole service, organised in
feature folders: `Settings`, `Health` (health and whoami),
`Pages`, `Decks`, `Cards`, `Scheduling` (FSRS, grading and the queue), `Brain` (the port to the
brain, its adapter and generated client, and sending grades), and `Api`, what the routes
over the user's data share (who is asking, the problem documents, and the rule collector a 422 is
made from), more with later slices. The door and the migrations' code are the shared library's,
`libs/dotnet/PlatformData/`. The service is small, and folders inside one project keep it
readable without Clean Architecture's ceremony.

**ASP.NET Core minimal APIs**, from the shared framework, for routing, static files and problem
details, with no MVC. JSON is snake case on the wire, as the brain's and canary's is.

**Microsoft.AspNetCore.OpenApi 10.0.15 for the schema**, the generator that ships with ASP.NET
Core, so the document follows the routes and their types without annotations of a second library.
Swashbuckle was the alternative, which ASP.NET Core no longer includes by default.

**Npgsql 10.0.3**, the PostgreSQL driver for .NET, **with Dapper 2.1.89** for mapping rows to
records, both through `PlatformData`'s reference and at its versions, with the SQL written out
where it runs, the same shape as sqlx in the core and psycopg in
the brain, so the query a policy guards is visible. EF Core was the alternative and was turned
down: migrations here are plain SQL, so its migrations would go unused, its row level security
setting would sit in an interceptor rather than in one visible door, and its generated SQL makes
"which query does the policy guard" harder to read.

**Kiota 1.38.0 for the brain's client**, as a .NET local tool, with **Microsoft.Kiota.Bundle
2.1.6** as the client's runtime. NSwag was rejected, since its OpenAPI 3.1 support is partial and
the brain's optional fields are `anyOf` with `null`, which it mishandles, and a hand written client
by condition 1 of "How features reach each other". The adapter hands Kiota a plain `HttpClient`, so
none of Kiota's own handlers, its retries and redirects among them, are in the way.

**The migrator and the door from `libs/dotnet/PlatformData/`**, which review wrote and which
moved there so every C# service with a database shares one copy of the code that keeps users
apart; why a migrator of the platform's own rather than DbUp is in its README.

**xUnit v3 for the tests**, with `Microsoft.AspNetCore.Mvc.Testing` for `TestServer` and
`Microsoft.Extensions.TimeProvider.Testing` for the clock, the five test packages `PlatformAuth`
uses, at its versions.

**The page** is the memory centre's stack, React, Vite, Vitest, Biome, TypeScript and
`@tanstack/react-query` 5.107.1, at its versions; see "Libraries the brain is built on" in
`Brain/README.md` for why each was chosen. React Query came with the Cards and Decks tabs, the first
sections to load data.

**axe-core 4.14.0**, a dev dependency at the version `design/ui` pins for the accessibility checks
in `e2e/`, checks the topic picker's ARIA in its Vitest tests. No new library came with it: both
were already pinned in the platform.
