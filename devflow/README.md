# devflow

Dev flow is the platform's feature for automating development on connected repositories: the owner
plans, agents build, and he follows and answers all of it from its pages. What it is and how it is
meant to grow is in `docs/devflow-architecture.md`, and its scope and slices are in its feature
issue, #268. "Dev flow" is its name in the nav and in headings, and `devflow` everywhere technical.

It is a C# feature on .NET 10, an ASP.NET Core minimal API app, built the way `review/` is. Today it
is the service, its page, its database, which holds the vault, the code host's interface with its
fake and its GitHub adapter, which reads as the app and can write as it with a key narrowed to one
purpose, linking a user's GitHub account, so Dev
flow holds a token that acts as them, connecting a repository, which makes it a project, and
reading every project about once a minute into a stored list of what waits for the owner, which
the API answers and the platform's front page counts, and each project's worker key, with the
worker API a worker calls with it, which hands out a project's cards as jobs with a brief and
records what comes back, the pull request it opens as the app for a card that built and passed its
check, the review a fresh reviewer agent makes of it, kept for its commit and posted on the pull
request, the fix rounds a `changes` verdict or the owner's comment sends it to, after which it
waits for the owner on "Needs you", each card's own page, and the worker
program that calls it: everything else the tabs will show arrives with later slices.

## What it serves

- `GET /devflow/api/health`, `{"status": "ok"}`, without a token. It answers whenever the process
  serves, and says nothing about what Dev flow depends on.
- `GET /devflow/api/whoami`, `{"account_id": "<sub>"}`, the account the request's token names.
  Without a valid token it answers `401` with an empty body.
- `GET /devflow/api/status`, `{"code_host": "fake", "github": {"state": "none", "login": null}}`:
  which code host Dev flow talks to, `fake` or `github`, see "The code host", and the caller's
  GitHub link, its `state` `none`, `linked` or `needs_relink`, with the `login` it was linked as,
  null with `none`, see "Linking GitHub". The page reads it to show its banner and the link.
  Without a valid token, `401` with an empty body.
- `POST /devflow/api/github/link`, `{"authorize_url": "..."}`, starts linking the caller's GitHub
  account, and `DELETE /devflow/api/github/link`, `204`, unlinks it. Without a valid token, `401`
  with an empty body.
- `GET /devflow/api/github/repositories`, what the caller can connect, and
  `GET /devflow/api/projects`, `POST /devflow/api/projects` and
  `DELETE /devflow/api/projects/{id}`, their projects, see "Connecting a repository". Without a
  valid token, `401` with an empty body.
- `GET /devflow/api/waiting`, what waits for the caller as last read, and
  `POST /devflow/api/projects/{id}/refresh`, which reads one of their projects now, see "What
  waits". Without a valid token, `401` with an empty body.
- `POST /devflow/api/projects/{id}/resume`, which resumes a project stopped because something
  landed on a branch it watches that Dev flow did not put there, see "Watching branches".
  Without a valid token, `401` with an empty body.
- `GET /devflow/api/projects/{id}/settings` and `PUT /devflow/api/projects/{id}/settings`, a
  project's settings, and `GET /devflow/api/projects/{id}/cards`, its cards, see "Cards". Without a
  valid token, `401` with an empty body.
- `GET /devflow/api/projects/{id}/cards/{number}`, a card's whole story so far, see "A card's
  page", `GET /devflow/api/projects/{id}/cards/{number}/screenshots/{name}`, one of the pictures
  the worker took of its head commit, as a PNG read from GitHub as the app, see "Screenshots", and
  `POST /devflow/api/projects/{id}/cards/{number}/merge`, which merges a card's pull
  request that waits, as the caller on GitHub, see "Acting from the page". Without a valid token,
  `401` with an empty body.
- `GET /devflow/api/projects/{id}/steps/{number}`, one of the owner's own steps with what its issue
  says, see "Your step" under "What waits"; it is marked done by the board's `done`. Without a
  valid token, `401` with an empty body.
- `GET /devflow/api/projects/{id}/features/{number}`, a feature's whole story so far, and
  `POST /devflow/api/projects/{id}/features/{number}/decisions/{run}/{position}/fine`, which
  answers a decision of one of its cards fine, "Keep the agent's choice" on its page under Needs
  you, in Dev flow alone, see "A feature's page" and "A decision's page"; and `GET` and `POST /devflow/api/projects/{id}/features/{number}/merge`, what merging the
  feature confirms and the merge itself, into the default branch as the caller on GitHub, see
  "Acting from the page" and "Merging a feature". Without a valid token, `401` with an empty body.
- `GET /devflow/api/projects/{id}/workers`, the workers that have said hello with a key of one of
  the project's slots, see "Workers". Without a valid token, `401` with an empty body.
- `GET /devflow/api/claude-login`, `PUT /devflow/api/claude-login` and
  `DELETE /devflow/api/claude-login`, whether the caller's Claude login is set and when it is due,
  giving or replacing it, and removing it, see "Claude login". None ever answers the token. Without
  a valid token, `401` with an empty body.
- `POST /devflow/api/worker/hello` and `POST /devflow/api/worker/jobs/next`, the worker API, which
  takes a project's worker key in `Authorization: Bearer dfw_…` and never a user's token, see
  "Workers", and a running job's `POST /devflow/api/worker/jobs/{id}/push-key`, `…/progress` and
  `…/result`, see "Jobs". Without a key the project has now, `401` with an empty body.
- `GET /devflow/api/display`, what the platform's Home shows of Dev flow, `{"needs": {"count": 5,
  "first": [{"kind": "decision", "title": "…", "project": "platform", "feature": "…",
  "path": "/devflow?item=…"}]}, "projects": 1, "stale": false, "needs_relink": false,
  "claude_login": "ok", "workers": […], "recent": […], "week": […]}`, `DisplayData` in `src/DevFlow/Reading/DisplayEndpoints.cs`. `needs.count`
  is the waiting list's `count`, the number the menu says, and `needs.first` its first three items
  in the order "Needs you" draws them, by `NeedsYou.Of`, which keeps the order and the keys of
  `entries` in `web/src/waiting.tsx`, so the two change together. An item's `kind` is a name from
  a fixed list, `NeedKinds`, `merge`, `waits`, `questions`, `decision`, `step`, `stopped`,
  `project_stopped`, `project_failing`, `budget`, `refused`, `setup`, `setup_stopped`,
  `setup_failed` and `merged_decision`, never words to show, since the core writes them; its
  `title` is the card's, the feature's or the decision's heading, or `<owner>/<name>` for an item
  of a whole project; `project` the repository's name; `feature` the feature's title, or null for
  an item of no feature or one whose feature the list does not name; and `path` its page under
  Needs you, `/devflow?item=<key>`. Then how many projects the caller has connected, whether any of
  them is stale or failing, whether their GitHub link has expired, and where their Claude login
  stands, `none`, `ok`, `due_soon` or `expired`, as `GET /devflow/api/claude-login` says it, which
  the core says apart as it does the link. Then `workers`, each project's box of workers, by
  `WorkerStates`, see "What a worker is doing" under "Workers". Last, what happened, by
  `WhatHappened` in `src/DevFlow/Reading/WhatHappened.cs`, in the caller's zone through
  `DevFlowTime`: `recent`, what happened since midnight at the start of yesterday, newest first
  and at most five, each a `kind`, `cards_merged`, one per feature and day, or per project and day
  for cards on their own, `feature_merged`, `feature_approved`, a whole review that approved it,
  the newest, or `card_stopped`, by the card's `stopped_at`; its `count` of cards, 1 for every
  other kind; its `title`, the feature's, the card's for a stop, null for cards on their own; its
  `project`; `at`, in RFC 3339 in the offset of the caller's zone, the newest merge for cards; and
  its `path`, the feature's page, the card's or the project's board. And `week`, the last seven
  days, oldest first and today last, each its `day`, as `2026-12-27`, and its `cards`, 0 for a day
  with none. A card counts as merged when it lands in its feature's branch or, on its own, in the
  default branch: a card `done` with its pull request, at its `merged_at`, and a feature is in main
  at its own `merged_at`. Both are set only as the merge is made or seen, so what changes the row
  after, a landed card's issue opened and closed again or a merged feature's parent no longer
  found, moves its `changed_at` and never when it merged. The owner's own steps are done by him, never a card done here, so neither is in
  `week` or `recent`. It reads the same stored picture as the waiting list,
  never GitHub, so it answers well inside the core's deadline, and it sends no words meant for
  display. The core calls it with the user's token in the `Authorization` header;
  `contracts/display/devflow.json` pins its shape, see "What a feature exposes for the front page"
  in `Core/docs/core-architecture.md`. Without a valid token, `401` with an empty body.
- `GET /devflow/api/attention`, such as `{"attention": true, "counts": {"/devflow": 3,
  "/devflow/running": 2}}`, Dev flow's answer to the nav bar. `attention` is true when the waiting
  list's `count` is above 0, so whenever Needs you has something, or a Claude login is
  `due_soon` or `expired`, which the count leaves out, since the login is not on that tab.
  `counts` gives, by the path of the page it belongs to, that `count` on `/devflow`, the number the
  menu draws on Dev flow's row and on "Needs you", and `busy_workers` of
  `GET /devflow/api/running` on `/devflow/running`, the number beside "Running now". A page whose
  number is 0 is left out, and `counts` with it when both are, so a due login alone is
  `{"attention": true}`, the dot without a number, and nothing at all is `{"attention": false}`.
  It reads the same stored picture, the runs and the login, never GitHub. Both
  registries name it as Dev flow's `attention`; the contract every feature's answers to is "The
  attention endpoint" in `High-level/docs/feature-contract.md`. Without a valid token, `401` with an
  empty body.
- `GET /devflow/github/callback`, where the code host sends the browser back, answering `303` to
  `/devflow/projects`, or to `/devflow/projects?link=failed` when it did not link. Without a valid
  token, `303` to the refresh endpoint as a page answers, see "Linking GitHub".
- In the fake mode only, the fake's addresses under `/devflow/api/fake/`, see "Staging a world",
  its sign in page, `/devflow/fake-github/authorize`, and its install page,
  `/devflow/fake-github/install`, see "The fake".
- `GET /devflow/api/running`, the caller's runs under way and the cards that come next, and
  `GET /devflow/api/running/events`, the same list as server-sent events, see "Running now" under
  "Jobs". Without a valid token, `401` with an empty body.
- `GET /devflow/api/usage?period=<7d|30d|all>`, what each of the caller's projects, features and
  cards used in the period, 30 days without one, see "Usage" under "The pages". `422`
  naming `period` for any other. Without a valid token, `401` with an empty body.
- `GET /devflow/api/projects/{id}/runs/{run}/log/events`, a run's log as server-sent events,
  `GET /devflow/api/projects/{id}/runs/{run}/log`, a run's log a page at a time, and
  `POST /devflow/api/projects/{id}/runs/{run}/stop`, which marks a run to stop, see "Jobs". Without a
  valid token, `401` with an empty body.
- `PUT /devflow/api/projects/{id}/paused` and `PUT /devflow/api/paused`, which pause or continue a
  project and every project of the caller, `GET /devflow/api/paused`, whether everything is paused,
  and `POST /devflow/api/projects/{id}/stop-now`, which pauses a project and stops every run of it
  under way, see "Pausing" under "Jobs". Without a valid token, `401` with an empty body.
- `GET` and `PUT /devflow/api/projects/{id}/schedules`, when a project runs, always or by its
  windows, and `GET` and `PUT /devflow/api/time-zone`, the caller's time zone, see "Schedules" under
  "Cards". Without a valid token, `401` with an empty body.
- `GET /devflow`, `/devflow/running`, `/devflow/projects`, `/devflow/usage`, `/devflow/projects/{id}`, a project's page, and
  `/devflow/projects/{id}/cards/{number}`, a card's page, and
  `/devflow/projects/{id}/features/{number}`, a feature's page, with any query, the page:
  `web/dist/index.html`, revalidated on every load; `{id}` must be a UUID and `{number}` a number. Without a valid token each answers `303` to
  `/auth/refresh?return_to=<the path and query as received, URL encoded>`.
- `GET /devflow/assets/*`, the page's built files from `web/dist/assets/`, without a token, as
  review and the brain serve their own: they are the same for everyone and hold no data.

Everything else is `404`, and any request that changes state from another origin is `403`, before
routing, but a worker route's, see "How Dev flow authenticates a request" below. An error the service did not plan for is
an RFC 9457 problem document, `application/problem+json` with `status`, `title` and `detail`,
through ASP.NET Core's `AddProblemDetails`, as review's are.

The routes under `/devflow/api/` are pinned by `contracts/devflow/openapi.json`, see "The schema"
below.

## The pages

`web/`, a frontend like any other, a `web` folder under its service, so CI and the agents gate and
build it with the rest, see `design/ui/README.md`. It is review's stack at its versions,
`review/web/package.json`, React Query among them, and depends on the components as
`"@platform/ui": "file:../../design/ui"`. Its `index.html`
includes the nav's lines from "Navigation" in `High-level/docs/platform-architecture.md`, with
`<platform-nav current="devflow">`, and its content sits in `<main class="page">`.

Dev flow has five pages, each with its own address and its own row under Dev flow in the menu,
which is the only way between them: there are no tabs. The menu marks the page the address names,
by the `section` attribute of `<platform-nav>`.

| Page              | Address             |
| ----------------- | ------------------- |
| Needs you   | `/devflow`          |
| Running now       | `/devflow/running`  |
| Projects          | `/devflow/projects` |
| Usage             | `/devflow/usage`    |
| Machines          | `/devflow/machines` |

Every page starts with the package's `PageHeader`, through `DevflowHeader` in
`src/page-header.tsx`, whose title is the page's one `h1`, names the browser tab, "<title> · Dev
flow · Platform", and names the page's `main`. A page of the menu has its name in the menu as its
title, in the heading font at 40px, and no path. A page deeper than the menu, a project's, its
settings, a feature's and a card's, draws its own header, first in every state of its loading, with
its path above the title, links that open in place, a plain click going within the page:

| Page                  | Path                                                   |
| --------------------- | ------------------------------------------------------ |
| A project             | Projects / <project>                                   |
| Its settings          | Projects / <project> / Settings                        |
| A feature             | Projects / <project> / <feature>                       |
| A card of a feature   | Projects / <project> / <feature> / Card #<n>           |
| A card on its own     | Projects / <project> / Card #<n>                       |

A project's name and "Settings" are places, in the heading font at 40px; a feature's and a card's
title are items, in the interface font at 26px, as they were written, and a feature is its title in
the path too. The path is the way back: there is no "Back to the project" and no arrow to Projects.
The menu marks Projects on all four. An address that names nothing is the header "Not found" and
the `EmptyState` "There is no such section", and marks no page. Moving to another page scrolls to
the top and moves the focus to its title, `usePageArrival`. A project's Board, Workers and
Settings are one page to it, whichever tab its address names, so moving between them, an arrow key
among the tabs too, leaves the focus on the tab.

The menu marks the page's section, Projects on the four deeper pages, by the `section` attribute
of its `<platform-nav>`, which `src/app.tsx` sets whenever the address changes; the menu is told no
name for the page, which names itself in its header.

Above the header, in the fake mode, a strip says "Fake GitHub. Nothing here is real.", in the
attention style of "Needs you banner" in `design/DESIGN.md`, tokens only, and is not dismissible. It
is `src/banner.tsx`, the page's own component, since no other feature needs it, and it reads
`GET /devflow/api/status` once as the page loads; before the answer, with `github`, or when the
status cannot be read, it shows nothing.

While everything is paused, see "Pausing" under "Jobs", every page shows a strip directly under
its header, which `DevflowHeader` draws there from what the frame gives it, in the same attention
style: "Everything
is paused. Nothing new starts in any project.", with a secondary "Continue everything" beside it,
which continues every project but one paused on its own. It is `src/paused.tsx`, and reads
`GET /devflow/api/paused` as the page loads and when the window regains focus, the one answer the
switch on Running now reads too; before the answer, or when it cannot be read, it shows nothing.
Paused is not an item on "Needs you": the owner did it himself. The numbers of what waits and
of the busy workers are the menu's, on its rows for Needs you and Running now, which the page
asks to count again whenever its own numbers change, `src/nav-attention.ts`.

Projects is a dashboard: Connections, then the projects. Connections is a region named
"Connections", a wrapping row of four items, each `flex: 1 1 480px`, so on desktop two share each
line, GitHub and the Claude login, then the API key and the Tailscale key, since three to a line
leave no item room for its one mono line, and on phone they stack at the full width. An item, `src/connection.tsx`, is an `article` named by its name, a `--surface` card
64px high on desktop: an icon, the name over a mono line, a status label and its one action. On
phone the status and the action take a line of their own under the name. An item that needs the
owner takes `--accent-border`, with "Needs you" for assistive technology.

The first item is GitHub, `src/projects-link.tsx`, in three states: with nothing linked, "to
connect repositories and act as you", the status "Not linked" and a secondary "Link GitHub", which
posts to `/devflow/api/github/link` and sends the browser to the address it answers; linked,
"linked as @<login>", "Linked" and a ghost "Unlink" behind the package's `Dialog`, "Unlink
GitHub?"; and with `needs_relink`, "your link has expired", "Expired", the attention style and a
secondary "Link again". At `?link=failed`, or when starting fails, "GitHub was not linked. Try
again." is an alert on a line under the item. Before the status answers it shows nothing.

The second is the Claude login, `src/claude-login.tsx`, read from `GET /devflow/api/claude-login`
as the tab loads, in four states: not set, "make one with claude setup-token" and "Not set"; set,
"given <date> · due <date>" and "Given"; from a month before it is due, the attention style and
"Due"; and past it, "given <date> · ran out <date>", the attention style and "Expired"; the dates
in the reader's own zone. Its action is a ghost "Give a token", or "Replace" once one is set, which
opens a form below the line: a password field labelled "Claude token", its help "Agents run on
your subscription with this. Make it with claude setup-token.", a secondary "Save", enabled only
while the field holds something, a ghost "Cancel", and, once one is set, a ghost "Remove" behind a
destructive `Dialog`, "Remove the Claude login?". Saving empties the field whatever the answer and
closes it once saved; a token the service refuses says "That is not a setup token. Make one with
claude setup-token and paste all of it." on the field, which stays open, and any other failure
says so as an alert under the line. The page never reads the token back, not even a part of it.

The third is the Anthropic API key, `ApiKey` in `src/claude-login.tsx`, read from
`GET /devflow/api/api-key` as the tab loads, drawn as the Claude login is, in two states: not set,
"for runs billed to your Anthropic account" and "Not set"; set, "given <date>" and "Given". Its
action is a ghost "Give a key", or "Replace" once one is set, which opens a password field
labelled "API key", its help "Runs on the API key bill your Anthropic account. Make one in the
Claude Console.", with "Save", "Cancel" and, once one is set, "Remove" behind a destructive
`Dialog`, "Remove the API key?". A key the service refuses says "That is not an API key. Make one
in the Claude Console and paste all of it." on the field; a removal refused while a project runs
on the key shows its `409`'s detail, "These projects run on it: <names>", as an alert under the
line. See "The API key".

The fourth is the Tailscale key, "Tailscale, for trying features", `src/tailscale-key.tsx`, read from
`GET /devflow/api/tailscale-key`, drawn as the API key is: not set, "gives a copy an address of its
own" and "Not set"; set, "given <date>" and "Given". "Give a key" or "Replace" opens a password
field labelled "OAuth client secret", its help the one line saying what the key may do, "It may only
add nodes tagged tag:try to your network.", with "Save", "Cancel" and, once one is set, "Remove"
behind a destructive `Dialog`, "Remove the Tailscale key?". Anything the service refuses says
"That is not an OAuth client's secret. Make one in Tailscale whose tag is tag:try and paste all of
it, tskey-client-…" on the field. The page never reads the key back. See "The Tailscale key" under
"Trying a feature".

Under Connections are the projects, `src/projects.tsx`, a region named by its heading,
"Projects", with a primary "Connect a repository" on its right, the view's one primary, enabled
only while GitHub is linked. It opens "Choose a repository" below the heading: the repositories the
app reaches for the owner, read from `GET /devflow/api/github/repositories`, as one package
`Table` per account, named and headed by it, each repository a row with "Connect", or a `Badge`
"Connected" when it is a project already; with the app installed nowhere he can reach, "The GitHub
App is not installed on any repository you can reach." with a link "Install it on GitHub" to the
answer's `install_url`. Connecting closes it and reads the projects again. With none, and the
choice closed, the `EmptyState` "No project connected yet". A read or a connect that fails says so
as an alert.

Each project is the package's `Card`, in a wrapping row, `flex: 1 1 480px`, drawn from its
`summary`, see "Connecting a repository". Its label is "<owner>/<name>", with an arrow link, "Open
<owner>/<name>", to the project's page, a plain click opening it in place. Its hero label is the
name. Beside it is how many of its cards need the owner, in thin numerals at `--text-num-l-size`,
with "need you", or "needs you" for one, and "of N cards" to its right, and under it a tick bar,
one tick per card, those that need the owner first in `--accent` and the rest in `--text-2`, an
image named by its numbers, such as "2 of 9 cards need you"; past 48 cards the ticks touch, so the
bar fits. Then at most three inset rows: Building,
how many cards are in progress, or "Nothing in progress", and how many are queued; Feature, the
open feature's title with "<landed> / <total> landed"; and Worker, in the Workers tab's words,
"<n> workers online", "1 worker online" for one, with "· <n> with a problem" while any has one,
and "Working" `running` while one works, else "Idle" `idle`, and "Problem" `failed`, as Home says it,
while any has one, which wins over both; each worker's state is Dev flow's, `WorkerStates`, the one
rule Home and the tab read, and the row is left out with no worker seen in the last day.
A project with no card yet has one row, "Cards", "None yet". A project with a card that needs the
owner takes the accent border. A project is disconnected from its settings page, see "A project's
settings page" below, not from its card. A paused project, its `held` `paused` or `all_paused`,
shows a `Badge` "Paused" beside its hero label, a badge and not a banner, since the owner paused it
himself.

A project that cannot run yet shows the package's `NeedsYouBanner` in place of the count and the
ticks, and takes the accent border, with one action, a link to the project's page drawn as a
secondary button. The first that applies: no worker has said hello, "No worker yet, so no card can
run.", "Place it on your machines under Workers, on its page: each starts its workers." and "Set
up a worker", first since setting up runs on a worker too; setting up, "Setting up: <done> of <total>
steps done.", "No card runs until it is set up." and "Continue setting up"; `held`, its reason in
the workers list's words, see "Workers", and "Open the project", but for a pause, which the badge
says; and `cannot_run`, its message,
and "Open the project". A registered project whose setup check failed is not a banner here: it
waits in "Needs you" as a setup item. The summary names no card and no worker, so the rows
say counts; the picture's card title and worker name would need the summary to carry them.

A project's page, `src/project.tsx`, is in three parts, each a tab of the package's `Tabs`, the
tablist "Project", under its header, with its own address: "Board" at `/devflow/projects/<id>`,
where the page opens, "Workers" at `/devflow/projects/<id>/workers` and "Settings" at
`/devflow/projects/<id>/settings`, all under Projects, which the menu marks there. A tab goes to its
address as a new history entry, so a reload opens the same tab and Back the one before; the header
stays as the tabs change. Its header is the page header, see "The pages", the same on all three:
the path "Projects / <project>"; the repository's name as the page's title, a place, in the
heading font at 40px; beside it, once the settings are read, a `Badge` naming the preset they
match, "Fully automatic", "Guided", "Only I merge" or "Custom", see "Presets" under "Settings", the
settings as last read or saved, never the form while it is edited, while the project is setting up
the status "Setting up", and while it is paused on its own a `Badge` "Paused"; and its line in body
large, "Read <age> ago.", from the list's `last_read_at`, or "Not read yet.", followed once the
board is read by its count of cards, such as "9 cards: 2 being built, 2 need you, 2 queued, 1 in
backlog, 2 done.", a column with none left out, or "No cards yet.", and while it is setting up by
how far, see "Setting up a project"; while paused, on a line of its own, "Paused <date and time>.
The run under way finishes; nothing new starts.", from the list's `paused_at`. The line is the
counts of the board's five columns, as `GET /devflow/api/projects/{id}/board` answers them, see
"The board", read on every tab; there are no stat pills. On the right, and under the title on
phone, are the header's actions: a secondary "Pause", or once paused "Continue",
`PUT /devflow/api/projects/{id}/paused`, and a ghost "Stop now" in the danger colour, which opens a
destructive `Dialog`, "Stop <owner>/<name> now?", "This pauses the project and ends every run under
way at once. Each run's work is kept on its branch.", and only once confirmed posts to
`POST /devflow/api/projects/{id}/stop-now`, see "Pausing" under "Jobs". Each reads the project
again once Dev flow answered; one that fails says why as an alert under them. While the project is
setting up its board is not read. A project the caller does not have is the `EmptyState` "There is
no such project", with no tabs.

What holds the project's work back stands between the header and the tabs, since it matters on
each, the region "What holds its work back", read from the workers list, see below: when its
`held` says the project hands out no work, the `needs-you` status "No work" and, in the attention
box, "No work is handed out until you give your Claude login on the Projects page", or for
`claude_login_expired` "No work is handed out: your Claude login is past its renewal. Give a new
one on the Projects page", for `paused` "No work is handed out: you paused it. Continue it at the
top of this page" and for `all_paused` "No work is handed out: you paused everything. Continue
everything on Running now", see "Jobs"; when the list's `budget` is set and `held` is not a pause,
the daily budget's hold comes before every other in the one rule, so in their place it shows "No
work", the rule's own sentence, "Daily budget reached, runs again at <day> 00:00", and the secondary
link "Raise the budget" to the Settings tab's card "Usage", see "The daily budget" under "Stops";
and when its `cannot_run` is set, the `failed` status "Cannot run" and its text, see "Stops". With
none of them, nothing stands there.

The Board tab holds the board, the region "Board", see "A project's board", or, while the project
is setting up, the "Setting it up" card in its place, and above the board the "Check failed" card
when a registered project's newest check failed, as `setupShows` decides, see "Setting up a
project". The page has one primary button at most: while a setup card shows, its current step's,
"Accept", "Merge" or "Check again"; otherwise none.

The Workers tab holds the Workers card, the package's `Card` titled "Workers", at most 880px wide.
The workers list is read from `GET /devflow/api/projects/{id}/workers` as the page loads, on every
tab, since what holds the work back is read from it, and again every ten seconds while it is open,
the Machines page's interval, whatever its slots' states, so a slot's new state and a worker's
hello show without a reload; no read is made while the browser tab is hidden, and it is read anew
once the project is paused or continued. A read that fails after one that worked keeps the last
list shown, with no alert; only a first read that fails says so. Beside the card's title is the
`running` status "Working" while a worker is working, by its `doing`, else the `idle` status "Idle", so a paused project's workers, all on hold, read Idle. While its jobs carry the API key, the card first says so, see "Usage". Then "Where its
workers run", the form for how many workers each machine runs and the memory each gets, see "Where
a project's workers run", then the list "Slots", below, then how many workers are online, those
seen in the last day whose `doing` is working, free or on hold, by `WorkerStates`, the one rule
each row's status and Home's Workers card read, so the three never disagree, and never one with a
problem, in thin numerals at `--text-num-l-size`, with "worker online" or "workers online"
beside it, and the list "Workers", each an inset row, by when it first said hello: where it runs,
"On <machine>, worker <n>", "On <machine>, the setup worker" or "On <machine>, the worker trying a
recipe", in `--text` at weight 600, beside the package's `Status` for what it does, and why under
it: "Working" `running`, with "On card #<n>", "On feature #<n>", "Checking the project's recipe"
or "Setting the project up", from its `run`, even while the project is held, since the run under
way finishes; "On hold" `idle`, with "<repository>'s recipe has changed: its machine rebuilds it"
or "A new base image was released: its machine rebuilds it" when it needs a rebuild, "Its daily
budget is used", or the list's `held` in short, "You paused everything", "You paused the
project", "Something landed on a branch Dev flow watches", "Dev flow has not read the default
branch lately", "Your Claude login is past its renewal" or "No Claude login is given"; "Free"
`idle`, "Waiting for the next card"; and, after ten minutes without a word, "Not seen" `idle`. Last
is "Last seen <time> ago", or "Not seen since <date and time>", in `--text` at weight 600; with no
worker, "No worker has said hello yet." Under them, "Technical details", a `<details>` closed as the
page loads, its summary in body weight 600 and `--text-2` as a card's and a feature's page have
it, holds the list "Each worker's details": each worker's place, its name, the container's
hostname, its id, and "Recipe <version> on <base image>", in the mono font; and "Old workers
(<n>)", a `<details>` closed in it, its summary a caption in `--text-2` at weight 600, which opens
into the workers not seen for 24 hours, each row with its details, by when each was last seen,
newest first. The machine program rebuilds a project's workers at each release and update, and
each rebuild leaves a worker that never says hello again; they are folded rather than deleted,
since a worker's runs go with it.

Under "Where its workers run", before the workers, the list "Slots" holds each of the project's
slots from the route's `slots`, by machine, each an inset row: "On <machine>, worker <n>" or "On
<machine>, the setup worker" in `--text` at weight 600, beside the package's `Status` for how it
stands as its machine last reported it, "Starting", "Building", "Rebuilding" and "Running"
`running`, "Waiting" `idle`, "Failed" `failed`, and "Not started" `idle` before its machine has
reported it; under it the `problem` as text in `--text` at caption size, broken anywhere and with
its line breaks kept, so a failed build's last lines read as Docker wrote them, when there is one;
for a slot `replacing`, shown "Running" since its old worker runs on, "Finishes its card, then is
rebuilt"; for a `failed` slot, the secondary button "Try again", which calls
`POST /devflow/api/projects/{id}/slots/{slot}/retry` and is then replaced by "Its machine tries again
at its next sync.", or, when the call failed, keeps its place with "Try again could not be asked.
Try once more." as an alert; and, for a slot not wanted, "No longer wanted: removed once its run
ends". With no slot the list is not shown. See "Replacing" under "The machine program".

The card holds no key and no command: a worker's key is made for its slot when its machine starts
it, and never reaches a page, see "Workers".

The Settings tab holds the project's settings page, see "A project's settings page", under the
same header, so its path is the project's, "Projects / <project>". "Edit settings", `EditSettings`
in `src/project.tsx`, a link drawn as a secondary button, opens it in place on a plain click from
the setup's settings step. A save there gives the header's preset badge the settings as saved, as
accepting a setup run's proposal does at once; settings that could not be read are an alert.
Leaving the tab with changes not saved, by another tab, the path, or the menu, whose
`platform-nav-go` the page takes first, asks in a destructive `Dialog`, "Leave without saving?",
"<n> changes to the settings are not saved, and are lost if you leave.", with "Cancel", which
stays, and "Leave", which goes where the owner pointed; the browser asks too before the page is
closed or reloaded. Back is the browser's and does not ask.

### A project's settings page

`/devflow/projects/<id>/settings`, `SettingsPage` in `src/settings.tsx`, the Settings tab of the
project's page, see "A project's page", whose header it is under. It differs from the spec's round
7, which put every setting in one panel on the project's page; why is "Projects" in
`docs/devflow-architecture.md`.

It is a wrapping row: the form, `flex: 999 1 560px`, and the side column, `flex: 1 1 300px`, which
stacks under the form on phone. The settings are read from
`GET /devflow/api/projects/{id}/settings`; the form is four of the package's `Card`s, then the cards "When it runs" and "Values" and the Save
bar:

- **"How much happens alone"**: "Preset", a radio group drawn as the Tabs track of `design/DESIGN.md`
  section 4 rather than the `Tabs` component, which is a tablist: "Fully automatic", "Guided" and
  "Only I merge", the one the form matches chosen and inverted, none when it matches none, with
  "A preset fills in the settings below. Change one by hand and it shows Custom." under it; the
  package's `Switch` "Questions before starting", with what on and off mean; the select "Pull
  requests wait for you", "Never", "Sometimes" or "Always", and beside it, only on "Sometimes", the
  group "Waits for you when" with its three checkboxes, "The card or its feature is marked for your
  review", "The change touches a path on the list" and "The agent made a decision for you"; and,
  only on "Sometimes" too, the textarea "Paths", one pattern a line in the mono font, with the
  pattern rule as its help. On the other two the conditions and the paths are not shown, and their
  values are kept and saved as they are. Choosing a preset changes only what it covers, in the
  form, Guided its five settings and the other two their two; nothing is saved until "Save". Last,
  under a rule, the `Switch` "Agents may change CI", which no preset changes, with one line under it,
  in caption style, saying what it means now, from the switch as set in the form and `ci_grant` as
  last read: off, "Off: work that changes .github/workflows/ fails with the reason, and you make the
  change yourself."; on and `granted`, "On: agents may push changes to .github/workflows/. Such a
  pull request always waits for you."; on and `not_granted`, "On, but GitHub has not granted this
  app Workflows for this repository: accept it on the app's installation page.", its last words a
  link to `https://github.com/settings/installations/<installation id>`, in a new tab; and on and
  `unread`, that it could not be read and to reload. The line is the switch's description,
  `aria-describedby`, and sits outside its label, so the link in it is not a click on the switch.
  Directly under it, in the same style and under the same rule, the `Switch` "Run failed CI again
  once", which no preset changes either, with its line from the switch as set in the form and
  `actions_grant` as last read: off, "Off: a CI failure waits for you."; on and `granted`, "On:
  when CI fails on a pull request's head, its failed jobs run once more before it waits for you.";
  on and `not_granted`, "GitHub has not granted the app Actions, so nothing is run again. Accept it
  on the app's installation page.", its last sentence the same link to the installation page; and
  on and `unread`, "Dev flow could not read what GitHub granted; it tries again shortly."
- **"How cards are picked"**: the text fields "Pick-up label", "Hold label", "Attention label",
  "Review label" and "Your steps label", two by two where there is room, each with its help; then "Trusted accounts", the
  list of inset rows, the owner's own login first with "you, always on" and no Remove, the others
  each with "Remove", and the field "Add a trusted account" with "Add", Enter in it adding too.
- **"Runs"**: the selects "Reading model", "Building model", with "A build, a fix, a conflict." as
  its help, and "Reviewing model"; then the six limits as number fields in the mono font, each with
  its range as help, "Longest check, minutes" after "Minutes a run may take", "Spend per run, USD" after "Turns a run may take" with "1 to 100. Claude Code
  ends a run that reaches it." as its own.
- **"Usage"**: its id `usage`, which "Raise the budget" on "Needs you", the project's page
  and Running now, and "Change how it runs" on Running now, open,
  `/devflow/projects/<id>/settings#usage`, scrolled to once the form is drawn. First the select
  "Runs on", "Your subscription, waiting at its limit", "Your subscription, then the API key at its
  limit" and "The API key only", the last two disabled with "Give an API key on the Projects page
  first" as help while no API key is given, as `GET /devflow/api/api-key` answers when the page
  opens, see "The API key". On either of the last two, the number field "API key spend a day, USD"
  in the mono font, `api_daily_usd`, proposing 20 for a project that had none, with "1 to 1000.
  Counted from Claude Code's estimate of each run. When reached, nothing new starts on the key until
  midnight." as help; it is sent with the rest, and null on the subscription alone. Choosing a way to
  run is one change on the Save bar, and a changed cap is another only while the project stays on
  the key. Then the package's
  `Switch` "Daily budget", off for a budget of null, and, on, the number field
  "Million tokens a day" in the mono font, with "Counts input, cache writes and output. When
  reached, nothing new starts until midnight." as help. Saved with the rest, in tokens, null while
  it is off; the switch is one change on the Save bar, and so is a changed number while it is on.
  A field that is not a whole number is named under it and nothing is sent, and one Dev flow
  refuses is named "must be a whole number from 1 to 10 000", in the field's own unit.
- **"When it runs"**: `SchedulesCard` in `src/schedules.tsx`, its anchor `settings-schedules`,
  which "Edit schedules" on Running now opens. A radio group drawn as the
  Tabs track, as the preset's is, "Always" and "By schedule", then the help "Outside every schedule
  that is on, the run under way finishes and nothing new starts." By schedule, each window is an
  inset row: the package's `Switch`, named by the window, with its days as short names, three or
  more in a row as a range, "Every day" for all seven, and "22:00–06:00" as its help, then "Edit"
  and "Remove", in the danger colour. "Add a schedule" opens a form, "A new schedule", or "Edit
  <name>" for one being edited, in its row's place: the field "Name", seven day toggles, "Mon" to
  "Sun", as checkboxes drawn as one track of equal segments, and the time fields "From" and "To",
  with "A window whose To is earlier than its From ends the next day."; "Add" or "Save", and
  "Cancel". Under them, "Times are in <zone>" with "Change", which puts a select "Time zone" in its
  place, "Used by every project", of the browser's IANA zones, `Intl.supportedValuesOf`, with `UTC`
  and the zone saved; choosing one saves it at once through `PUT /devflow/api/time-zone` and reads
  the schedules again, since the next start moves with it. Every change saves at once through the
  schedules' own route, never through "Save", and says "Saved."; the mode and a switch move as they
  are clicked and go back if Dev flow refuses; a refusal is shown under its field, from the
  problem's `errors`, `schedules[i].name` under the name of the window being edited, and anything
  else as an alert.
- **"Values"**: `ValuesCard` in `src/values.tsx`, what values are for as help; each value an inset,
  its name in the mono font, "set <date>" or "not set", and "Replace", or "Give" for one its setup
  run listed and nobody gave, with "Remove" in the danger colour for one given; "Add a value" opens
  a name and a password field. A value is never shown. Values are saved at once through their own
  routes, see "A project's values" under "Setting up a project", never through "Save", reusing the
  setup's forms; this makes values editable after setup, while the setup's values step stays as it
  is.

The Save bar, the region "Save the settings", is one bar at the foot of the form: a mono count of
unsaved changes, "No unsaved changes", "1 unsaved change" or "<n> unsaved changes", counting each
of the twenty-six settings that differs from the settings as last read or saved; then "Undo changes",
a ghost, disabled with nothing changed, which puts the form back to the settings as last read or
saved; and "Save", the page's one primary. Save stays enabled with nothing changed, since saving
the settings once does the setup's settings step. Lines of "Paths" are trimmed and blank ones
dropped as it is saved. "Save" puts all twenty-six in one `PUT`, never the preset, and then says
"Saved."; a limit that is not a whole number is named under its field and nothing is sent; a value
Dev flow refuses is shown under its field as the field's error, from the problem's `errors`; any
other failure is the alert "The settings were not saved. Try again.", and what was typed is kept.
On phone the bar sticks to the bottom above the tab bar.

The side column: the `Card` "These settings", the preset the form matches as its hero label, or
"Custom", a line of what it means, and "A change counts from the next decision Dev flow makes. A
run under way keeps the model and limits it started with."; the navigation "Sections", links to
the five cards, not shown on phone; and "Disconnect <name>", a ghost in the danger colour, behind a
destructive `Dialog`, "Disconnect <owner>/<name>?", which says Dev flow forgets the project and
everything it read for it and that nothing changes on GitHub. Once disconnected, the page goes to
the Projects page; a disconnect that fails says so as an alert.

A project's board, `src/board.tsx`, the Board tab of its page, is the region "Board", one card of `--surface`, 1px `--border`,
`--radius-lg` and `--card-pad`, read from `GET /devflow/api/projects/{id}/board`, see "The board",
as the page loads, unless the project is setting up, and again every 60 seconds while the tab is
visible and when the window regains focus. A read that fails after one that worked keeps the board
shown, with no alert; only a first read that fails is the alert "The board could not be read. Try
again.". With no card in any lane and no feature, it is the `EmptyState` "No cards yet", "Every
open issue of the repository shows here once Dev flow has read it, and one with sub-issues as a
feature.".

Its design is `docs/board/board-desktop.png`, and its style "Kanban column and card" in
`design/DESIGN.md`. Top to bottom:

- **The columns**, the list "Columns": Backlog, Queued, In progress, Needs you and Done, each its
  name in caption style, weight 600, `--text-2`, and its `count` in mono. Every row of the board is
  a grid of `repeat(5, minmax(0, 1fr))`, so the five columns share the board's width equally and
  line up down the page.
- **A lane** per lane of the answer that is no finished feature, the region named "Feature
  #<number>", or "On their own" for the cards on their own: first those with work left, a card in
  another column than Done, then the others, each in the answer's order, `arranged` in
  `src/board.tsx`. A merged or closed feature leaves the lanes for "Finished features", below,
  unless a card of it is in Needs you, such as the owner's step left open after the merge, which is
  never hidden there;
  the cards on their own keep their lane. Its header: a chevron button, "Hide the
  cards of Feature #<n>" or "Show ...", `aria-expanded`, that collapses it; for a feature its mono
  "Feature #<n>", its title in the heading font at `--text-h2-size`, a link to the feature's page,
  its state as a status label, `running` "Building", "Reviewing" and the other states of a feature
  being worked on, `needs-you` while it waits for the owner or is ready, `done` "Merged" and `idle`
  for the rest, "Not started" among them; and while it has cards counted, the steps of "Progress
  bar and meter", landed `merged` of `total`, the current one marked while it runs, with the mono
  "<merged> of <total> merged". Collapsing is the page's own state and is not stored. A feature's
  header ends with its "…" menu, below, and, while its
  `actions` hold `start`, a secondary "Start feature" before it, which posts `start` on its parent.
  The board has no primary button on desktop; on phone, the first card's Merge, below.
- **A lane's cells**, one per column, each the group named by its column, `--surface-2`,
  `--radius-md`, padding and gap `--space-2`, its cards in the answer's order. A Done cell of
  more than two cards, `FOLDED_DONE`, shows the two newest, which the answer puts first, then a
  ghost button "Show all <n>", `n` every card of the cell; any other cell of more than ten,
  `FOLDED_CARDS` in `src/board.tsx`, shows its first ten, then "Show <n> more", `n` the cards
  hidden. Opened, a cell shows every card and the button says "Show less", which folds it again,
  keeps the focus and scrolls the button back into view when folding moved it out. The button has
  `aria-expanded` and is named with its cell, as "Show all 4 in Done, On their own" or "Show 2
  more in Queued, Feature #12". In progress and Needs you never fold, whatever their number, so
  nothing under way or waiting for the owner is missed. The column's count stays the total,
  hidden cards included. What is opened is the page's own state, as collapsing a lane is, so it
  stays open across each read and after an action, and a reload folds it. A card may be dropped in
  a folded Backlog or Queued, also when it then lands among the hidden ones. On phone the chosen
  column's cell folds the same.
- **Finished features (<n>)**, under the lanes and only while there is one, a `<details>` closed
  as the page loads, its summary in body weight 600 and `--text-2`: the list "Finished
  features", each merged or closed feature of the answer a row on `--surface-2`, its title, a link
  to its page, and "Merged · <merged_on>", or "Closed". Their cards are in no lane; the columns'
  counts still hold them.
- **A card**, by "Kanban column and card": its number in mono and its title at weight 500, both a
  link to the card's page when `card` is true, and otherwise to the issue on GitHub in a new tab
  when its address is https and plain text when not; its `line` in small text `--text-2`; its
  `tags` as badges, "Your step" in the needs you colours. A card in Needs you takes the
  `--accent-border` outline. Its "…" menu sits beside its number.
- **The whole feature**, the card last in each feature's lane with `whole_feature` true: its mono
  "Feature #<n>" and its title "The whole feature", both a link to the feature's page, or, while
  the lane is `not_started` and the feature has no page, to the parent on GitHub in a new tab; and
  its `line`. Its 1px border is `--border-strong` rather than `--border`, which tells it apart from
  the cards, and in Needs you it takes the `--accent-border` outline as a card does. It has no "…"
  menu, no button on phone and is never dragged, and its line never says "Starting…": the owner
  merges a feature from "Needs you" or its page, and starts it from its lane's header. The
  state beside the feature's title stays.
- **The "…" menu** of a card or a lane, `Menu` from `@platform/ui`, its button named "Actions for
  #<n>", lists only what its `actions` hold, in this order: Start, Release or Hold, Back to
  Backlog, Mark for my review or Unmark, Merge, Send back, Done; then, when it offers `priority`,
  the group "Priority" of High, Normal and Low, the one its tag says checked, Normal without one;
  then always "Open on GitHub", in a new tab, when its address is https. A separator comes before
  the group and before the link. "On their own" and a folded lane have no menu. Each action but
  Merge and Send back posts to `POST /devflow/api/projects/{id}/board/{number}/{action}`, see
  "Acting from the page", with `{"priority"}` for a priority and `{}` otherwise; Done asks nothing.
  Merge opens the confirmation a card's merge has on "Needs you", `CardMergeDialog`, asking
  "Merge #<pull request> into <base>?", with the card's title, `merge.head_commit`, which it
  posts to `POST /devflow/api/projects/{id}/cards/{number}/merge`, and "This confirms <n>
  decisions the agent made." from `merge.decisions`, as "Needs you" says it. Send back opens the comment box under the card, "What
  should the developer change?", posted to `.../cards/{number}/send-back`, and says "Sent back
  #<pull request>" once done, as "Needs you" does. Merge and Send back are left out of the menu
  while their buttons say why they are held, below. Every action
  is followed until a read shows its result, see "Shown at once": meanwhile its menu button is
  `aria-disabled` and described as "Under way", and "Start feature" is disabled. Once the request
  answers, whatever it answered, the nav bar is asked again, and once more when the result shows.
  A refusal shows under the card's line, or the lane's header, in `--danger`, weight 500, as
  "Error: <title>. <detail>", the card as read, until the next read.
- **Shown at once.** Every action on a card or a lane says what is happening from the press until a
  read shows its result, in two steps: its own words until the request answers, then "Updating…".
  Its words are "Closing…" for Done, "Merging…" for Merge, "Sending back…" for Send back, and
  "Saving…" for Hold, Release, Mark for my review, Unmark and a priority. The card's line says them,
  a lane's state does for a lane, and the pressed button does too while it is on the page: Done or
  Merge on the card is `busy` with the words, and the merge dialog's Merge says "Merging…" and
  stays open, Cancel, Escape and the backdrop doing nothing, until the request answers, then
  closes, on a success and on a refusal. The comment box keeps its Send busy with "Sending back…",
  its words and Cancel locked, until the request answers; a success closes it, a refusal leaves it
  open with the words. A card's Start and Back to Backlog, from its menu or by a drop, and a
  feature's Start, from "Start feature" or its menu, keep "Starting…" and "Moving back…"
  throughout and move at once: the card stands in Queued or in Backlog from the press, the
  columns' counts and the phone's tabs following it, and the lane's state says "Starting…"; a
  folded cell shows the card even past its first ten. No other action moves a card before a read
  does. Until the result shows the card cannot be dragged, and its buttons, its menu and "Start
  feature" do nothing, so nothing is posted twice. The result shows when the card is in Done or
  no longer on the board, for Done and Merge; no longer in Needs you, for Send back; its tags
  carry the priority asked for, or its `actions` no longer offer what was asked, as its opposite
  is then, for the others; and for Start and Back to Backlog a started card out of Backlog, a card
  taken back in it, and a feature past "Not started". From a `204` until then the board is read
  again every second, `READ_EVERY_MS`, one read at a time and only while the page is visible,
  besides the reads every `BOARD_EVERY_MS` and on focus, for up to `SHOWN_WITHIN_MS`, a minute,
  since Dev flow's own read after the write can give up after ten seconds. Then it ends with a
  note in `--text-2`, no alert, and the card as read can be used again: "Done on GitHub, but not
  shown here yet. Read the page again.", or for Start and Back to Backlog "Not shown as started
  yet. Read the board again." and "Not shown as back in Backlog yet. Read the board again.". Once
  the result shows, a toast says "#<n> is done", "Merged #<pull request>" or "Sent back #<n>";
  the other actions have none, the card shows it. A refusal that is certain, `404`, `422` or a
  `409` other than "This is not offered for #<n>", gives the card back as read at once, with the
  refusal as above, a start or move back in its old column. "This is not offered for #<n>" and
  `503` "GitHub did not answer" read the board again first: a read that already shows the result,
  as when another tab did it, counts as success, and any other shows the refusal. A region of
  `role="status"`, seen by a screen reader alone, says the first step, "Closing #<n>", "Merging
  #<n>", "Sending back #<n>", "Saving #<n>", "Starting #<n>" or "Moving #<n> back to Backlog", and
  "Saved #<n>" once an action without a toast shows; the toast's own status says the rest, and
  the refusal's alert says a failure. A card moved from its menu keeps the focus on its menu
  button, and on a phone the tab of the column it moved to is chosen, so it stays in view. The
  header's summary line and pills count the board as read. It is `useFollow` in `src/follow.ts`,
  the one way the pages follow an action, and `acted`, `shows` and `withPending` in
  `src/board.tsx`.
- **Dragging**, from 640px up. A card on its own is dragged between its lane's Backlog and Queued,
  and nothing else is: from Backlog to Queued when its `actions` hold `start`, which posts `start`,
  and from Queued to Backlog when they hold `back_to_backlog`, which posts `back_to_backlog`. A card
  of a feature never moves, since a feature is started from its header, and neither does a card that
  has started, which offers neither. While the drag is over the one cell it may drop into, that
  cell is marked with `--info-soft` and a 2px dashed `--info` outline inside its edge; over any
  other cell, or another lane, nothing is marked and a drop there does nothing. The browser's picture
  of the card takes `--shadow-1` and a 2px `--focus` outline, and its place shows a faded copy, by
  "Kanban column and card" in `design/DESIGN.md`. A drop posts its action through the same code as
  the menu: the card stands in its new column at once, see "Shown at once". A card's links are
  not draggable, so taking it by its title moves the card. It is `moveOf` and `useDrag` in
  `src/board.tsx`, on the element adapter of `@atlaskit/pragmatic-drag-and-drop`, whose documentation
  asks for a way to make every move without a pointer: the menu is that way.

Every title and line came from GitHub or Dev flow and is shown as text.

**On a phone**, below 640px, the board shows one column at a time, as `devflow/docs/board/board-phone.png`
draws it. The layout is CSS alone, so nothing reads the window's width but a drag, which asks it
as it starts and does not start below 640px, where the menu makes the same moves:

- **The tabs.** The columns' row gives way to the package's `Tabs`, named "Columns", at the full
  width, one tab per column with its count, a label that does not fit cut with an ellipsis. The
  lanes are the chosen tab's panel. Which tab is chosen is the page's own state and is not
  stored: until the owner chooses one it is Needs you while that holds a card, else the first
  column that holds one, else Backlog, and it follows each read; once he chooses, a read keeps
  his choice. From 640px the tabs are not drawn and every lane shows its five cells.
- **A lane** shows its header, then the chosen column's cell alone, `--surface-2`. A lane with no
  card in that column folds to one line in a bordered `--surface` box, "<title> has nothing
  here", in place of its header and its cells.
- **A card that needs the owner**, in Needs you, carries its main action as a button under its
  tags, on a phone and on a computer alike: Merge when its `actions` hold `merge`, primary on the first such card of the board in its
  lanes' order and secondary after it, since a page has at most one primary button; "Mark as
  done", secondary, for a step of the owner; then a secondary "Send back" when its `actions` hold
  `send_back`, gone while its comment box is open. Each sits beside a secondary "Open", which opens the
  card's page, or for an issue that is no card the issue on GitHub in a new tab when its address
  is https. Each is named with its card's number, as "Merge #<n>", "Send back #<n>" and "Mark as
  done #<n>", and acts through the same code as the menu: Merge opens the same confirmation, Send
  back the same comment box, Mark as done posts `done`, each followed as "Shown at once" says.
  They are the components "Needs you", a card's page, a feature's page and a step's page draw,
  `MergeButton`, `SendBackButton` and `MarkDoneButton` in `src/owner-actions.tsx`, so they are
  held by the same rules: Merge disabled, with why under the buttons, while the project is
  stopped, "The project is stopped: resume it before you merge.", and Merge and Send back while
  GitHub is not linked or its link has expired, with the words "Needs you" says, a second line
  saying so for Send back when Merge is held for the stop, and both disabled with no words
  before the link is known. Every button is `--control-h` high, 44px on phone. From 640px they are drawn the
  same, wrapping within the card's column, and the menu keeps its items.

A card's page, `src/card.tsx`, is at `/devflow/projects/<id>/cards/<number>`, under Projects, which
the menu marks there, read from `GET /devflow/api/projects/{id}/cards/{number}` as it
loads; a card the caller does not have is the `EmptyState` "There is no such card", with "Go to the
project", and one that
cannot be read an alert. It starts with what matters, in plain words, by the card's state, and keeps
the technical parts under "Technical details", folded and never taken away. A card that needs the
owner has the actions its item under Needs you has, `CardActions` of `src/card-actions.tsx`, the
same component the item draws, given the item the frame's read of `GET /devflow/api/waiting` holds
for it, so the page and the item cannot differ; with no such item, while the list is read or once
it no longer holds the card, it has none. Every action is followed as on Needs you, see "Acting
from the page", and the card is read again after it. Top to bottom:

- **The header**, the page header, see "The pages": the path "Projects / <project> / <feature> /
  Card #<n>" for a card of a feature, the feature by its title and a link to its page, or
  "Projects / <project> / Card #<n>" for a card on its own; the title as the page title, an item,
  as it was written; beside it the card's state as the project's cards show it, as a status; and
  under it the links "Issue #<number>" and "Pull request #<number>", each in a new tab with
  `rel="noreferrer"` when its address is https and plain text otherwise. Under the header, "Run
  now anyway" as a feature's page has it, below, for a card on its own.
- **What matters first**, the main column's first `Card`, by the card's state, each sentence the
  card's stored reason where it has one, through `src/sentence.ts`:
  - `done` and `merged` with a report: "What the agent did", below.
  - Under way, `reading`, `building`, `bringing_in`, `resolving`, `checking`, `reviewing` and
    `fixing`: "What is done now", its state in words and since when the run under way started,
    "Building since 18 Nov 2026, 10:00.", its reason, and "Show the log", which opens that run's
    log under it as a line's "Log" does, "Hide the log" closing it, offered before its first line.
  - `stopped`: "Why it stopped", its reason, then "What was tried", one inset row per run since the
    card last succeeded, or since it started when none did, the runs before the newest that
    succeeded, oldest first: its kind in words, "Built it", "Fixed what the review found",
    "Reviewed it" or "Read the card", how it ended as a status, as its line says it, when it
    started, and its reason when it failed. It says nothing the runs do not hold. Beside it, in a
    row of their own above the columns, which stacks right under it on phone, "What now?", the stopped card's actions, `StoppedCardActions`, see
    "Stops": for a card Dev flow stopped, "A hint for the agent, if you have one" and "Run again",
    which posts the hint as his comment and waits for it, saying so; for one he stopped, "Run
    again" and, for a card on its own, "Drop the card" with its confirmation.
  - Waiting for the owner, `waiting_for_owner`, `ready`, `needs_answers` and `refused`: "What is
    asked of you", "It passed its check and its review, and waits for you." with what merging
    confirms, the decisions the report marked for him; "It has <n> questions for you before it
    is built."; or "It is too thin to build." with what it lacks; then its item's actions: Merge,
    Send back and Open on GitHub; each question with Accept, Write another answer and Send
    answers; or Open on GitHub.
  - Not started, `queued` and `held`: "What it waits for", its reason.
  - Any other state: "Where it is", its state and its reason.
- **The main column**, the package's `Card`s, after what comes first:
  - "Why CI failed", first, only while the head merging names is one whose failed jobs' logs Dev
    flow read, the route's newest `ci_failures` entry that is `current`: so it stands with the
    head's CI while that head is the one that failed, and goes once the head moves on or the card
    is done. It is `WhyCiFailed` of `src/ci-failure.tsx`, which a feature's page and "Waiting for
    you" share: a list of the head's jobs, each an inset row with its name, a button that opens and
    folds its lines, and "Open on GitHub", in a new tab with `rel="noreferrer"`, only when its
    `url` is on `https://github.com/`; open, its lines in the mono font in a box that wraps rather
    than scroll sideways and scrolls down inside itself past about twenty lines, as the check's
    output is shown, every line as text, with "Dev flow did not recognise what failed; these are
    the log's last lines." above them when `recognised` is false. The first job is open and the
    others are folded. Under a job its developer answered, open or folded, "The developer said" in
    caption style and the `answer` as text, so the owner reads what failed, whether the card caused
    it and what he could do beside the lines it answers; "Needs you" shows the same. A head
    whose logs were not read has no section and says what it did before,
    the card's reason alone.
  - "The reading", under "Technical details" below, once a reading came back, see "Reading a card": its outcome as a status, "Ready
    to build" `done`, "Built on the recommendations" `idle`, "Built on your answers" or "Too thin
    to build" `failed`, with "Read on <time>" beside it; for a card with questions what they are
    to it, muted, and the list "Questions", each an inset row with "Answer <the answer it is built
    on>" and "Because <why>"; for one too thin, the list "Missing". For a card read again,
    "Earlier readings", muted "It was read again before it was built. The readings before are kept
    as they were, with any answers given to them, and none is carried into its build.", and a
    button "Show the <n> earlier readings" opening the list "Earlier readings", newest first, each
    an inset row named "Read on <time>" with its outcome, "Ready", "Questions", "Answered" or "Too
    thin", the list "Questions then" and the list "Missing then".
  - "What the agent did", once a run has handed back a report, captioned "latest report", first for
    a card `done` or `merged` and after what comes first otherwise: its summary in body large;
    "Decisions", with "<n> for you · <m> more", those for the owner first, the route's
    `owner_decisions`, from every build's and fix's report as its feature's page shows them, each on
    an inset marked "For you", its heading a link to the page it is decided on, and the latest
    report's others behind "Show the <m> it did not need you for"; and "Follow ups". A decision of a
    card of a feature is decided on its own page under Needs you,
    `decision/<project>/<card>/<run>/<position>`, by its `run_id` and `position`; one of a card on its own on the card's item
    while it waits for him, since merging it confirms them, and once merged on the page of its
    decision issue under Needs you, `decision/<id>`, while that issue is open, found on the list by
    the card, its pull request and the choice; any other is no link. Its "Tasks" and
    "Tests" are under "Technical details". A list with nothing is left out.
  - "How it got here", captioned "oldest first": the package's `Timeline` of every run, review and
    fix round, oldest first, by when each started or was reviewed, each a `TimelineEntry` named by
    its title, one line with its result and its date on the mono line, and under it "Details", a
    `<details>` closed as the page opens, which opens in place what the line holds, its facts first
    in the mono font. A run, a read run among them, is its kind, "Build",
    "Reading" and the others, with its outcome as a status, "Succeeded" `done`, "Running"
    `running`, and "Failed", "Check failed", "The agent stopped", "Report did not match" and "Lost"
    `failed`; its line says when it started, and its details its worker, how long it took, its tokens by the one
    definition with its cache reads beside them, "24,358 tokens · 512,870 cache reads", see
    "Running now" under "Jobs", and how it logged in; for a failure its reason and whether it lay in the card or outside it,
    and, when its worker sent any, "Show Claude Code's error output", which opens `stderr_tail`
    in the mono font, kept as written and wrapped; and "Check passed on <commit>" or "Check
    failed on <commit>", the exit code said in words outside "Technical details", with "Show
    output", which opens the check's tail the same way. For a check that failed, above the tail,
    under "What failed" and then "Its last lines", it opens `check.failures`, the lines of the
    check's whole output that show what failed, see the check under "The worker"; or, when nothing
    in it was recognised as a failure, "Nothing in the output was recognised as a failure. Its last
    lines:" before the tail alone. A check that passed, or one from before they were kept, has the
    tail alone. A review run that kept a verdict is its
    review, "Review of <commit>" with its verdict, its details saying first whether it is for the pull
    request's head or an older commit and so does not count, and whether it is on the pull request
    yet; its findings, blocking first, each on an inset with where it is, what and why; its
    summary; and its view on each decision for the owner. A fix run is its round, "Fix, round <n>
    of <m>", `m` the project's `fix_rounds_card` as it is now, or "Fix, for your comment", with its
    outcome: "The review of <commit> asked for changes." or "You sent it back with a comment.", his
    words under "What you wrote" with their line breaks, "The developer's replies" on insets, a
    failure's reason and error output, "It left <commit>" with what the review of it said, "not
    reviewed yet", or nothing more when the fix failed, and its check. Every run's entry, a review's
    and a round's among them, ends with "Log" when it has one, `has_log`, which opens
    its log under it, "Hide log" closing it again: the view of "Running now", `src/run-log.tsx`,
    the region "Log of <the entry's title>", as tall as its lines up to the live log's 240px, its
    lines as text with a tool's name in bold, read
    from `GET /devflow/api/projects/{id}/runs/{run}/log` as it opens, not live, with "Show more"
    under it while the run holds more, which adds the next 1,000 under the lines shown, and "The
    log could not be read. Try again." with "Try again" when a read fails. A run whose log was
    kept its 90 days, `log_pruned`, says "Its log was kept for 90 days." instead; a run from
    before logs were kept says nothing of one. A run under way has "Log" too, its lines so far, not
    live; it is live on "Running now". The last entry is "Now",
    the card's state as a status, with its reason under it, and the filled accent dot when it
    needs the owner; while a run is under way its own entry says "Running". With no run yet, "No
    run has taken this card yet." over "Now". Each re-run of failed CI on one of its heads, the
    route's `ci_reruns`, is an entry of its own among them, by `requested_at`, a plain line with no
    status and no attention, since nothing waits on it: what waits for the owner is the card's
    reason. Its checks are joined with commas and its commit is its first seven characters, in
    the wording of its outcome:
    - `passed`: "CI failed on <checks> at <commit> and passed when Dev flow ran its failed jobs
      again: a check that fails only sometimes."
    - `failed`: "CI failed on <checks> at <commit>, and failed again when Dev flow ran its failed
      jobs again."
    - `running`: "CI failed on <checks> at <commit>; Dev flow is running its failed jobs again."
    - `not_run`: "CI failed on <checks> at <commit>; Dev flow could not run it again."

    It is `CiRerunLine` of `src/ci-rerun.tsx`, which a feature's page shares. See "Failed CI is
    run again once" under "The merge check".

    Every head with an entry in `ci_failures` has a line too: a head run again keeps its one line
    above, and one never run again, the project's re-run setting off or the head run again
    already, has a line of its own by `read_at`, "CI failed on <jobs> at <commit>.", its jobs'
    names joined with commas, `CiFailureLine` of `src/ci-failure.tsx`. An older head's line, one
    not `current`, ends with "Show why CI failed", which opens its "Why CI failed" under it,
    "Hide why CI failed" closing it again; the head's own stands at the top of the main column
    instead.
- **The side column**, its pictures, which stacks under the main column on phone:
  - "Screenshots", with `screenshots`: "Taken by the worker of <commit>, after its check passed.",
    the worker's note when it has one, and the pairs as part 1's, through `src/screenshots.tsx`,
    each read from the card's own route; a card's item on "Needs you" shows the same row
    after its review. The pictures stay in view.
- **"Technical details"**, under the columns, a `<details>` closed as the page opens, as a
  feature's page has it: what the page holds for the technical eye, out of the way and never taken
  away.
  - "At a glance": for a card Dev flow merged as the app, "The merge" first, "Into <base>, by Dev
    flow as the app." and, muted, "Merge commit <commit> of the approved <commit>, on <time>.";
    then label and value rows, the value in the mono font: "The check", the exit code of the
    newest build's or fix's that succeeded and its commit; "The review", the head's review's
    verdict and "head", or the newest one's and "older commit"; "Runs", their count and total time;
    "Tokens", their sum over every run by the one definition, and the cache reads beside it,
    "97,432 · 2,051,480 cache reads"; and "Fix rounds", "<used> of <m> used", the highest round
    number, over the steps bar of section 4 of `design/DESIGN.md`, one pill per round, named
    "Fix rounds: <used> of <m> used"; and under them "Show the check's output", which opens the
    check of that run as a line's "Show output" does.
  - "Tasks and tests", from the latest report: "Tasks", with "<done> of <n> done", each marked
    "Done" or "Not done", beside "Tests", with "<n> passed", each with its result, and "Pages",
    each marked "Looked at" or "The agent did not look at this page", wrapping under each other
    where narrow.
  - "The reading", above.

Every text came from GitHub, a worker or an agent and is shown as text, through
`src/format.tsx`.

**A step's page.** A card in `owner_step` is one of the owner's own steps, and its page is the
step's: the same header, its path as any card's, then the step as "Your step" under "What waits"
draws it, `StepOfCard` in `src/needs-you-item.tsx`, with what to do and "Mark as done", and none of
a card's runs, fix rounds, tokens, actions or "Run now anyway", since no agent works on a step. Once
the step reads as done, or gone, the page says "<title> is done." with "Go to the project".

Needs you, `src/waiting.tsx`, is one list of what waits for the owner across his projects,
read from `GET /devflow/api/waiting`, see "What waits", through React Query: as the page loads,
every 60 seconds while the page is visible, and when the window regains focus. Its tab carries the
answer's `count` as a badge once it is more than none. Its parts, top to bottom:

- With `needs_relink`, "Your GitHub link has expired. You can read, but not merge or comment." in
  the attention style, with a link "Go to Projects".
- The age of the picture: for each project that is stale, "<owner>/<name> has not been updated for
  <time>", or "has not been read yet" when no read has succeeded, and for each that is failing,
  "<owner>/<name>: GitHub could not be read, showing what was last seen", in the attention style;
  when every project is fine, one muted "Updated <time> ago" from the oldest `last_success_at`. A
  secondary "Refresh" beside it posts to every project's refresh route and then reads the list
  again.
- With something waiting, the list is the page: a card, a `nav` named "The queue", holding one
  list, not groups, every item a row in this order: features and cards to merge, questions, a
  feature's decisions, the owner's steps, what stopped and what was refused, setup, then the
  decisions of cards on their own to look at, oldest first within each, by `changed_at`,
  `read_at`, `at`, `stopped_at`, `since`, `refused_at`, `checked_at` or `opened_at`, and in the
  answer's order where it gives no time. Each row is a link to its item's page: its title at
  weight 500, cut with an ellipsis, under it what it is and where in the mono font, "Decision ·
  <feature>", "Your step · <project>" or "<project> · <reason>", such as "Pull request #197, 2
  decisions", "Feature ready to merge", "3 questions before it starts", "Card #12 stopped", "Too
  thin to build" or "Setup check failed", and on the right one word as a status label: "Merge" for
  a card or feature Merge is offered for, "Answer" for questions, "Decide" for a feature's
  decision, "Do" for a step, "Stopped" for what stopped, in the danger colours, and "Look" for
  every other, such as a card to merge whose Merge is not offered yet; every word but Stopped in
  the needs you colours. The list has no button, and no item is shown beside it.
- Under the list, "Coming up for you", a region of its own with a heading at caption size, holds
  `later`, the owner's steps that cannot be done yet, each a plain row of its title and "Your step ·
  <project> · <what it waits for>", with no word and no link; it is in no count. With nothing in
  the list it shows under "Nothing needs you".
- **An item's page.** Every item opens on a page of its own, at every width, at its address,
  `/devflow?item=<key>`. Pressing a row pushes its address with `pushState`, and the page reads the
  key as it loads and on `popstate`, so a link opens its item, Back returns to the list and Forward
  to the item; a key that names no item shows the list. The page's header has the path "Needs you /
  <kind>", "Needs you" a link to `/devflow`, the kind one of Card, Feature, Questions, Decision,
  Your step, Project stopped, Project failing, Budget and Setup, and the item's own title as its
  title, the item kind of `PageHeader`: a decision's question, or what was chosen for one without,
  a card's or a feature's title. Under it the item, rendered by the component its kind has, which
  shows and does what it did beside the list; what each kind shows is "An item's detail, by kind"
  under "What waits", and a feature's decision has "A decision's page", below. A step says what to do
  and has "Mark as done", see "Your step" under "What waits", `src/needs-you-item.tsx`. Going to an item
  moves the focus to its title, as going to any page does.
- **After an item is done.** Every item seen while the page is open is kept by the page, `seen` in
  `Waiting`, so one that leaves the list after a merge, a send back, an answer or running a stopped
  card again keeps its page in place of going from under the owner's eyes: its header stays, and
  under it a card "Done", "This no longer needs you.", with one primary button, "Next: <title>",
  to the item that followed it in the list, or the first one left, or "Back to the list" when
  nothing is left. A decision's page says its own answer, below. What was answered on the page is
  left out of the list and out of what comes next at once, before the list is read again.
- The key names exactly one item, one pattern per kind, `<project>` the item's `project_id`:
  `card/<project>/<number>` for a waiting or a stopped card, since a card is in one state at a
  time; `decision/<project>/<card>/<run>/<position>` for a feature's decision, which the list and
  the feature's page link to; `decide/<project>/<run>/<position>`, the key a feature's decision
  had before, still accepted, so links already out there open it; `step/<project>/<number>` for one
  of the owner's steps; `feature/<project>/<number>`; `stopped-feature/<project>/<number>` for a
  feature the owner stopped; `questions/<project>/<number>` for a question card;
  `refused/<project>/<number>`; `decision/<id>` for the issue of a decision of a card merged on its
  own, a `decision/` key with one part after it, where a feature's decision has four;
  `stopped/<project>` for a project stopped by a commit Dev flow did not put there;
  `failing/<project>` for a project that cannot run its cards; `setup-check/<project>` for a failed
  check of its setup; and `setup-run/<project>` for a setup run that waits or stopped. Two items
  never share a key: Stopped can hold a stopped project and a failing one at once, and Setup a
  failed check and a setup run. No server route is added: `/devflow` answers the page with any
  query.
- On a phone, below 640px, an item's actions are a bar above the tab bar, `--surface` with a 1px
  top `--border`, which stays in view as the item scrolls.
- **A decision's page**, `src/decision-page.tsx`, for a feature's decision: the question is the
  page's title. A main card, "The decision", with "What the agent chose", "Why", "The other
  option" and "The reviewer", each a caption over what it says in body large, or a muted line where
  the agent or the reviewer wrote nothing, and, last over a 1px line, "From card #<n> <title>, in
  the feature <title>", both links. Beside it, under it on phone, "Your answer", in the needs you
  outline while the decision is open: the primary "Keep the agent's choice", which posts
  `…/decisions/{run}/{position}/fine`, then "Or say what should change", a text field, and a
  secondary "Send back", which can be pressed once something is written and GitHub is linked, and
  posts `…/decisions/{run}/{position}/send-back` with the words. Those two are offered only once
  the decision's card can be sent back, its `can_send_back`, landed in the feature's branch, since
  the route refuses it before; until then a muted line says "It can be sent back once its card has
  landed in the feature's branch." A refusal is said as an alert in the card. Answered, the card
  loses its outline and says "You kept the agent's choice." or "You sent it back. An agent fixes
  it.", or "It was kept when you merged the feature." for one merging confirmed, and has one button,
  "Next: <title>" or "Back to the list". It is the one place a feature's decision is answered: the
  feature's page links its rows here. A decision the list no longer holds, such as one answered
  before, opened from its feature's page, is read from its card, which names its feature, and that
  feature's story, and shown as it was answered; a key that matches nothing there either shows the
  list.
- Every item is shown in one frame whatever its kind, `src/detail.tsx`, and what each kind
  shows in it is "An item's detail, by kind" under "What waits". Screenshots, where an item has
  them, are `src/screenshots.tsx`, "Screenshots": each pair under its name in the mono font, the
  desktop one and the phone one as thumbnails at most 160px high, loaded lazily and read from the
  card's screenshot route, never from the body's addresses, each image with its name as its alternative
  text; a name with only one of the two shows that one, and an image that fails to load shows
  "<name> could not be loaded". A thumbnail is a button that opens the image in the package's
  `Dialog`, titled by its name, at its natural size in a frame that scrolls, with one "Close".
  Every link to the code host, "Open on GitHub" and its kin, opens in a new tab with
  `rel="noreferrer"` and is offered only when its address is `https`.
- A card of Dev flow's own, `src/waiting-card.tsx`, has "Merge", the primary, a secondary "Send
  back" and "Open on GitHub" to its pull request. Send back opens the comment box, `src/comment-box.tsx`,
  "What should the developer change?", with "Send" and "Cancel", and posts to
  `/devflow/api/projects/{id}/cards/{number}/send-back`; it is disabled without a usable link. Merge is disabled with a line saying why while the project is stopped, "The project is
  stopped: resume it before you merge.", or GitHub is not linked or the link has expired; it opens
  a `Dialog`, "Merge #<pull request> into <base>?", with the title, the commit and how many
  decisions it confirms, and posts to `/devflow/api/projects/{id}/cards/{number}/merge` with the
  commit shown.
- Merging and sending back an item, a card or a feature, say what they do until the list shows the
  result, by `src/acting.tsx` over `src/follow.ts`. The merge dialog says "Merging…" and stays open,
  Cancel, Escape and the backdrop doing nothing, until the request answers, then closes; Send says
  "Sending back…", the words and Cancel locked, until it answers, and a refusal leaves the box open
  with the words. A `204` says GitHub did it, not that it is stored, see "When a route answers"
  under "Acting from the page", so the button pressed then says "Updating…" and cannot be pressed,
  nor can the item's other merge or send back, while the list is read every second, one read at a
  time while the page is visible, until it no longer holds the item, for at most a minute. What is
  under way is kept by the list, not by the item, since the item goes when its action succeeds:
  other items can be used meanwhile, and choosing another and coming back still shows it. The toast,
  "Merged #<pull request>", "Sent back #<pull request>", "Merged feature #<n>" or "Sent back feature
  #<n>", is said once the item is gone, and the nav asked again then and after a refusal; after the
  minute without, the note "Done on GitHub, but not shown here yet. Read the page again." in the
  item, in `--text-2` and no alert. A refusal is said in the item, and the list read again.
- With no project, the `EmptyState` "Nothing waits for you", "Connect a repository under Projects
  to see what waits for you."; with projects and no item, "Nothing waits for you", "Your agents
  have nothing for you to decide."; and a list that cannot be read says so as an alert.

Every text in an item came from the code host and is shown as text. The summary, the decisions,
the reviewer's points and the reason go through `src/format.tsx`, which turns `` `code` `` into a
code element and `**bold**` into a strong element, as React elements, and leaves the rest as
written; no Markdown library, and no HTML is ever inserted, see "Text read from a code host is
data" in `docs/devflow-architecture.md`.

Running now, `src/running.tsx`, says what the agents do in plain words: a card for each run under
way of the owner's projects, oldest first, from `GET /devflow/api/running`, see "What it serves".
The menu's row carries the number of busy workers, "Running now 2", and none when no worker is
busy; the list is read as the page loads and every minute for that count, and while the page
shows, its stream, `GET /devflow/api/running/events`, keeps it current. The stream's list wins over
a read that was under way when it came: the read is cancelled and its older answer never shown.

The owner's copy of a feature, while it has not ended, is a row of its own above the runs, from
the list's `copy`, see "Trying a feature": an `article` "You are trying <feature>", the project's
name under it, where it is in words, "Waiting", "Building", "Starting" or "Up", "Open <feature>"
in a new tab once it is up at an address of the owner's Tailscale network, "Open the feature", its
page, where the card "Try it" shows how far it has come, and "Close it", `DELETE
/devflow/api/copy`, which reads the list again. A copy is no work: it is counted in no busy worker,
so neither the menu's number nor "Nothing is running" counts it, and its run is no panel.

A run is an `article` named by what it runs, `#51 Share a plan by link`, in the Card rule of
`design/DESIGN.md`:

- its title, the card's or the feature's number in the mono font and its title, or "Setting up"
  for a setup's run and "Checking the recipe" for a check; under it the project's name and, for a
  card of a feature, the feature's title, "Personal-platform · Find your way around", the run's
  `feature_title`;
- what is done to it, a status in words, "Reading", "Building", "Checking" once the check runs,
  "Reviewing", "Fixing" or "Joining changes", for a conflict, and how long it has run, "for 14 min
  5 s" in the mono font, ticking each second;
- two folds side by side, each a button with a chevron and `aria-expanded`, closed as the page
  opens. "Show the log", "Hide the log" while it is open, opens the log under the folds: a
  `role="log"` region named "Log of #51" on a `--surface-2` inset, 13/20, of a fixed height and
  scrolling inside itself, the last 200 lines as they arrive from the run's log stream, kept
  scrolled to the end unless the owner has scrolled up, with "Jump to latest" then. `text` lines
  as text, `tool` lines with the tool's name, the first word, in bold, `tool_result` lines in
  `--text-3`, and `check` and `system` lines in the mono face. Every line is text, never HTML, as
  every text from a worker is. A line the panel already has, after its stream opened again, is
  shown once. The log's stream opens as the log opens and is closed as it closes, so no stream of
  a closed log is open; which logs are open is remembered while the page is open, by the frame, so
  one left open is open again when the owner comes back from another page of Dev flow, and
  forgotten on a reload. "Technical details" beside it opens the worker's name and id, the model,
  "None" for a check, a fix's round, and its tokens so far by the one definition with its cache
  reads, "120 k" and "2.1 M", see "Jobs", each a label and its value in the mono font;
- "Open the card", a link to the card's page, or "Open the feature" for a feature's run, none for
  a setup's run or a check, and "Stop now", which opens a `Dialog`, "Stop this run?", "What it did
  is kept on its branch, and it waits for you.", and posts to the stop route, see "Stopping a run"
  under "Jobs". The panel then says "Stopping…" in place of its state, as it does for any run the
  list says is marked to stop, until the run ends and its panel goes.

With nothing running, the `EmptyState` "Nothing is running", "Your workers are waiting for work."

Under the runs, or the empty state, "Next up" lists the cards that come next, the list's `next`,
in the order work starts, in an `article` of its own in the Table rule of `design/DESIGN.md`, its
label "Next up" with the count of every card next, `next` and `next_more` together, in the mono
font, as the cards on their own on a project's page carry theirs. Its `Table`, named "Next up", has
three columns on a wide screen: Card, the number in the mono font and the title, a link to the
card's page; Project; and "What it waits for", the sentence of the reason the one rule gives the
card, see "Jobs", as a link where the reason has a place to act: the card it waits for, when that
is a card of the project, "Needs you", the project's page, or the Projects page, whose
Connections hold the Claude login. Outside its project's schedule the sentence, "Outside its
schedule, runs again <day time>" or "No schedule is on", is said and not linked, since it says when
rather than what to do; after it a secondary "Run now anyway", on a line of its own, runs the card's
feature, or the card when it is on its own, outside the schedule, see "Schedules" under "Jobs", with
the toast "Running #<n> outside the schedule" and the list read again, or the refusal in an error
toast; and "Edit schedules" after that links the settings page's card. A card that runs as soon as a worker asks has no reason and says
"Next to start". On a phone it is a list: the last two columns are priority 3, and the Card cell
holds the project on a mono line under the title, "fodr", and the reason under that. Past 50
cards, "and 7 more" under the table; with none, "Nothing waits to run." in its place. It is part
of the list and its stream, so a reason that changes is shown within 2 seconds.

A stream is the browser's `EventSource`, `src/events.ts`, which sends the session cookie, opens the
stream again by itself when it closes, and takes up a log from its `Last-Event-ID`. A stream it
cannot open again, a `401` once the session's token has run out among them, has the list read once
through `src/api/client.ts`, which refreshes the session, and is opened again 2 seconds later.
Last on the page, under "Next up", the package's `Switch` "Pause everything", with its line of
explanation, "Nothing new starts in any project; runs under way finish.", as wide as that line
needs on a wide screen and across the column on phone, shown once `GET /devflow/api/paused`
answered: on, it pauses every project of the owner, and off it continues them,
`PUT /devflow/api/paused`, after which whether everything is paused and the list are read again;
one that fails says so as a toast. While it is on, the strip under the heading says so on every
page, see above.

### Usage

Usage, `src/usage.tsx`, the page before Machines, its row in the menu "Usage", shows what each
project, feature and card used, from `GET /devflow/api/usage`: runs, time and tokens, never money.
Its period is in the address, `/devflow/usage?period=7d`, `30d` or `all`, 30 days without one or
with one it does not know, and is chosen with the package's `Select`, "Period", "Last 7 days",
"Last 30 days" or "All time", which pushes the address with the period chosen. The period counts
the runs started in it, rolling, 7 or 30 times 24 hours back from now. Beside it, under it on a
phone, the package's `Switch` "Show tokens", "Tokens and cache reads in the tables, and tokens in
the bars.", off at first and remembered in the browser, `localStorage` "devflow-usage-show-tokens".

Each project with a run in the period is a `Table` of its own, named "Usage of <name>", most tokens
first, whose first row is the project, a button with its name and a chevron, `aria-expanded`,
closed as the page loads. Open, it shows under it its features, most tokens first, then its cards on
their own, then "Setting up", its checks and its setup's runs, when it had any. A feature's row
opens the same way, by a chevron alone named "Open #60 <title>" or "Close #60 <title>", into its
cards, most tokens first, and "The feature's own runs", its readings, reviews, fixes and conflicts.
A card's and a feature's row is its number in the mono font and its title as a link to its page; a
card Dev flow no longer holds, its label taken off, has its number alone. Rows sit in by how deep
they are, a feature's cards past its chevron.

The columns are Name; Runs; Agent time, the sum of the runs' times, each as its worker measured it,
or from its start to its end when it measured none, or to now while it runs; Fix rounds, for a card
the rounds its reviews started and for a feature the whole feature's; and Sent back, for a card how
many times the owner sent it back and for a feature its cards' summed. While "Show tokens" is on,
Tokens, by the one definition, see "Running now" under "Jobs", and Cache reads, beside them, come
after Agent time. Fix rounds and sends back are the card's or the feature's whole, not the
period's, and are shown for every card or feature with a run in it; a row they do not apply to
leaves them empty. The route's `elapsed_ms`, a card's or a feature's first run's start to its
last run's end, is not shown. Times read in their two largest units, "1 h 42 min", "40 d 0 h", and
counts with thousands separators, all in the mono font. On a phone every number column is priority
2, so each row is its name with its numbers folded on a mono line under it, "2 runs · 4 min agent
· 0 fix rounds · sent back 0", with "25,210 tokens · 512,870 cache reads" after the agent time
while tokens show.

Under each project's table, in a frame of its own, its runs per day, `src/per-day.tsx`, or its
tokens per day while "Show tokens" is on: 30 bars in plain SVG, one a day ending today in the
owner's time zone, see "Schedules" under "Cards", oldest first, each as high as the day's runs, or
its tokens by the one definition, against the highest day's, in `--info` on a 1px `--border`
baseline, with no chart library. It is always the last 30 days, whatever the period chosen. Over
the bars "Runs per day" or "Tokens per day" on the left and, on the right, the day shown, "26 Nov:
2 runs" or "26 Nov: 1,000 tokens"; under that the highest day's figure, the top of the bars; and
under the bars the first and last dates, all in the mono font. A day is shown while its bar is
pointed at, its slot in `--surface-2` and its bar in `--text`, and is chosen by a range input laid
unseen over the bars, the real control, "A day of <project>'s runs" or "…'s tokens", which holds
today at first, moves by the arrow keys, Home and End or a tap on a phone, says its day as
`aria-valuetext`, and shows its day while it has focus, with the focus ring drawn round the bars.
The drawing is an image whose label sums it up for screen readers, "<project>: runs per day, the
last 30 days, most on 20 Nov, 3", or "<project>: tokens per day, …, 24,358", the latest day of the
highest if two tie, or "…, none" when the 30 days had nothing.

Under the chart, for a project that ran on the API key in the 30 days, a list in a frame of its
own, "<project>: API key spend per day", one line a day the key was used, oldest first: the day,
"26 Nov", and "API key: 3.20 USD", mono. The one place Dev flow shows money, since the key's spend
is real; a project that never ran on the key shows none. See "The API key".

With no run in the period, the `EmptyState` "Nothing used in the last 7 days", "Nothing used in the
last 30 days" or, for all time, "Nothing used yet", "What each project, feature and card uses shows
here once a worker has run a job."; a list that cannot be read says so as an alert.

**The route.** `GET /devflow/api/usage`, `UsageEndpoints` and `UsageStore` in `src/DevFlow/Usage/`,
as the owner, under the `Api` policy, through the door, so another user's run never counts, read
from what Dev flow stored and never from GitHub. It answers `period`, as counted, and `projects`,
each with a run in the period, most tokens first: `id`, `name`, `runs`, `agent_ms`, `tokens` and
`cache_reads`; `setting_up`, the same four for its checks and its setup's runs, null with none;
`features`, each `number`, `title`, the four over its own runs and its cards' together,
`elapsed_ms`, `fix_rounds`, `features.fix_round`, `sent_back`, `own`, the four for its own runs
alone or null, and `cards`; and `cards`, its cards on their own. A card is `number`, `title`, null
for one Dev flow no longer holds, the four, `elapsed_ms`, `fix_rounds`, `cards.fix_rounds`, and
`sent_back`, `cards.sent_backs`. A run counts where its own columns put it, `card_number` to its
card and `feature_number` to its feature, so a feature's reading counts to the feature even though
a card's page lists it, and nothing counts twice; a run with neither, a check or a setup's, counts
to its project's Setting up; and a card counts to the feature it is a card of now, by
`cards.feature_id`. Each project has `days` too, its runs and tokens per day: 30, ending today in the
caller's zone, read through `DevFlowTime`, oldest first, whatever the period, each `date`, `2026-11-27`, `runs`, how many runs of the project started that day, 0 with none, and `tokens`, the
tokens of every run of the project started that day, its cards', its features' and Setting up's
alike, 0 with none, and `api_key_usd`, what its runs on the key that finished that day cost by
Claude Code's estimate, counted by when they finished as the daily cap counts them, or null when
none did. The days' bounds are `DevFlowTime`'s, a day 23 or 25 hours long across a change
of summer time, and are handed to the query, so Postgres never counts a day by a zone of its own.

### Machines

Machines, `src/machines.tsx`, the last page, lists the owner's machines from
`GET /devflow/api/machines`, read again every ten seconds while the page is open, so a machine that
enrols or goes quiet shows without a reload. They are a `Card`, "Machines", with "1 of 2 online"
as its caption, each machine an inset row that says its state in words: its name with a ghost
"Remove" on the right; `Status` "Online", or "Not heard since <date and time>"; and how much of its
memory workers use, "Workers use <placed> of <Docker's> GB", the memory placed on the machine
against Docker's, shown to one decimal, or "Workers use <placed> GB" when Docker cannot say its
memory and anything is placed. What it runs, its program's version and Docker's state are folded
under "Technical details", a closed `details` of the row: "System", "macOS · arm64"; "Program",
its version, or "None yet" before its first hello; and "Docker", "Running · <Docker's> GB" or "Not
running". A problem with any of them is in view, never only in the fold: "Not said hello yet"
before its first hello; "Its program is older than Dev flow's" when it is not Dev flow's release;
when its last hello said why its program could not update, `Status` "Not updated", in the
attention style, with that reason; memory placed beyond Docker's, the memory line in `--danger` at
weight 500 and followed by ", more than Docker has"; and `Status` "No Docker", in the attention
style since it needs the owner, with the reason the program gave.
"Remove" asks first, in a destructive `Dialog`, "Remove <name>?": "Its key stops working at once.
The program on it reaches Dev flow again only once the machine is added again." With no machine,
the `EmptyState` "No machine yet", "Add a machine, and it shows here once the program on it has
enrolled."; a list that cannot be read says so as an alert.

"Add a machine", the page's one primary button, on the right above the card, makes a code with
`POST /devflow/api/machines/enrollment` and opens a `Dialog` that only shows: "Run one of these in a
terminal on the machine. Its code enrols one machine, once.", the two commands, "On any machine"
and "On the machine the platform runs on", each in the mono font with a copy button, the project
page's `Command`, and "The code expires at <time>.". Closing it forgets the code, and the list is
read again. See "Machines" below for the code and the commands.

### The address

The address is the state,
through the History API and no router library (`src/address.ts`): the menu's row for a page pushes
its address, an item in the inbox its own, see above, Back and Forward come back as `popstate`, and
an address that names no section shows a not found state; a project's name pushes its page's
address, each link of a path its own, and each tab of a project's page, Board, Workers and
Settings, its own. The list of sections and the project page's three addresses live in
`src/sections.ts`, and the addresses the service answers the page for in `src/DevFlow/Pages/PageEndpoints.cs`; the two change
together.

`src/api/client.ts` is the page's one way to call Dev flow: every call goes to `/devflow/api/` with
the session cookie, a `401` is refreshed once, shared by every call that got one, by posting to
`/auth/refresh` and repeating the call, and a second `401` sends the browser to
`/auth/refresh?return_to=<path>`, as review's client does. Its GETs are typed from
`src/api/schema.d.ts`. The page reads the status once as it loads, in `src/status.ts`, for the
banner and the link, and again after unlinking; its other calls are starting a link, unlinking,
the projects' four, reading what waits and refreshing a project, merging and sending back,
merging a card, reading a card's story, reading a feature's story and answering a decision on it,
a project's workers and making its key, reading, giving and removing the Claude login, and reading
the runs under way and stopping one, reading what was used in a period, and listing, adding and
removing machines, which `src/app.tsx`
gives the tabs, with the streams Running
now opens, so a test gives its own, with its own clock.

## The schema

`Microsoft.AspNetCore.OpenApi` generates the OpenAPI document of the API at
`GET /devflow/api/openapi.json`, needing no token, only when `DEVFLOW_EXPOSE_OPENAPI=1`, so the
running service serves it nowhere. `ContractTests` writes it with keys sorted, a two space indent
and a trailing newline and checks that it equals `contracts/devflow/openapi.json` byte for byte,
see `contracts/README.md`. Every route has a summary and named response types, so a change to
either is a diff to review. After changing a route, from this directory:

```zsh
UPDATE_CONTRACTS=1 dotnet test --filter "FullyQualifiedName~ContractTests"
cd web && npm run generate:api
```

The second line writes `web/src/api/schema.d.ts` from the file with `tools/generate-schema.mjs`,
review's tool, and `src/api/schema.test.ts` fails when it is stale. The app is named for its own
assembly, so the document is the same under the tests' host as in the service.

## Running it

From this directory, with the .NET SDK `global.json` pins installed, the database migrated (see
"Migrating"), and the page built first, since Dev flow refuses to start without
`web/dist/index.html`, naming it:

```zsh
(cd web && npm ci && npm run build)
DEVFLOW_APP_DATABASE_URL="postgres://devflow_app:<password>@127.0.0.1:5432/devflow" \
  dotnet run --project src/DevFlow -c Release --no-launch-profile
```

`dotnet run` runs it from this directory, where `web/dist` is, which `RunWorkingDirectory` in
`src/DevFlow/DevFlow.csproj` sets; the Web SDK would otherwise run it from the project's folder. Its
entry in `infra/services.json` starts it the same way, with `DEVFLOW_LISTEN_ADDR` set to the host
and port the manifest gives, and `DEVFLOW_APP_DATABASE_URL` built from `infra/.env` by
`scripts/dev/services.sh`. Port 8084 sits beside review's 8083, and the Caddyfile's upstream for
`/devflow` points at it. In the hosted copy it is the `devflow` container, built by `Dockerfile`
here, see `infra/hosted/README.md`.

Its tests, the steps `.github/workflows/dotnet.yml` runs:

```zsh
dotnet restore --locked-mode
dotnet format --verify-no-changes --no-restore
dotnet build --no-restore -c Release
DEVFLOW_TEST_ADMIN_DATABASE_URL="postgres://postgres:$(grep '^POSTGRES_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/postgres" \
DEVFLOW_APP_DATABASE_URL="postgres://devflow_app:$(grep '^DEVFLOW_APP_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/devflow" \
  dotnet test --no-build --no-restore -c Release
```

That runs every test, as a full run does. A change runs only the tests it reaches, picked by
`scripts/ci/dotnet-tests.sh` from the changed paths, the same in CI, in Dev flow's check and in the
gate; restore, format and build still cover the whole solution. A change to the worker,
`src/DevFlow.Worker/`, runs `tests/DevFlow.Worker.Tests` alone, and one to the machine program,
`src/DevFlow.Machine/`, `tests/DevFlow.Machine.Tests`; neither runs e2e. A changed test file runs
its own classes, read from the file, each whole, and any class that uses one of them by a member. A
changed helper under `tests/DevFlow.Tests/`, which the other two projects run against, runs every
test, and one under the worker's or the machine program's tests that project whole. The service
itself, `src/DevFlow/` and `src/DevFlow.Protocol/`, its migrations, `libs/dotnet/`, a contract it
reads and anything else here run every test: the service is not divided by folder, since its
folders call each other. Which projects a source folder runs is a table in the script that its
test holds to the `.csproj` references, so a new reference fails there until the table follows. To
run what it picks for your branch, from this folder after the build, with the two variables above:

```zsh
bash ../scripts/ci/dotnet-tests.sh run "$(git diff --name-only origin/main | bash ../scripts/ci/dotnet-tests.sh pick devflow)"
```

A run by class fails when a class it picked ran no test.

The tests that need a database each get one of their own, from `Databases.DevFlow` in
`tests/DevFlow.Tests/Harness/TestDatabase.cs`, the harness `PlatformData.Testing` holds, see
`libs/dotnet/PlatformData/README.md`, through the Postgres superuser's string,
`DEVFLOW_TEST_ADMIN_DATABASE_URL`, which only the test step holds, and as `devflow_app` through
`DEVFLOW_APP_DATABASE_URL` pointed at their copy. Both are required, and unset is a failure, never
a skip. Tests that need no database take none.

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

Dev flow reads its settings from the process environment, once, at startup, into one immutable
`DevFlowSettings`, in `src/DevFlow/Settings/DevFlowSettings.cs`. It loads no `.env` file. Unset
means the default, and a value that is set must parse, or Dev flow refuses to start, naming the
setting, rather than quietly using the default. The rules are review's, written again rather than
shared, since no service imports from another's directory.

- `DEVFLOW_LISTEN_ADDR`, default `127.0.0.1:8084`: where Kestrel listens, a host and a port, an
  IPv6 host in brackets.
- `DEVFLOW_CORE_URL`, default `http://127.0.0.1:8080`: the core's own address, never the proxy's,
  where the key set is fetched. A scheme, a host and an optional port, with nothing after it.
- `DEVFLOW_PUBLIC_ORIGIN`, default `https://platform.test`: the platform's origin exactly as a
  browser sends it, by the same rule as `PublicOrigin::parse` in `Core/src/origin.rs`.
- `DEVFLOW_EXPOSE_OPENAPI`, default `0`: `1` maps the schema's route, for the contract test and
  regenerating the file, see "The schema". Nothing else is accepted.
- `DEVFLOW_APP_DATABASE_URL`, required, with no default: the database as `devflow_app`,
  `postgres://devflow_app:<password>@<host>:<port>/devflow`, parsed by `DatabaseUrl.Parse` from
  `libs/dotnet/PlatformData/`. Unset, or anything else, stops Dev flow at startup, naming the setting
  and never repeating the value, since it holds a password, which `DevFlowSettings` also leaves out
  of what it prints.
- `DEVFLOW_OWNER_DATABASE_URL`, the same form as `devflow_owner`: read by `migrate` alone, never
  by Dev flow while it serves, see "Migrating".
- `DEVFLOW_CODE_HOST`, default `fake`: `fake` or `github`, nothing else, and set but empty is refused
  like any value that does not parse. It decides which code host Dev flow is built with, whether
  the fake's addresses exist and the page shows its banner, whether the vault needs a key, and
  whether the four GitHub settings below are read; see "The code host".
- `DEVFLOW_VAULT_KEY`, the vault's current key, `<id>:<base64 of 32 bytes>`, see "The vault". Unset
  or empty, Dev flow makes one in memory with the fake code host and refuses to start with
  `github`. A key that does not parse stops it, naming the setting and never repeating the value.
- `DEVFLOW_VAULT_OLD_KEYS`, unset or empty for none: keys rows may still be sealed with, comma
  separated in the same form, each with an id of its own that is not the current key's.
- The GitHub App's four, in `src/DevFlow/Settings/GitHubSettings.cs`, each required with
  `DEVFLOW_CODE_HOST=github` and ignored with `fake`, whatever their values; empty is unset. A
  missing or malformed one stops Dev flow at startup, naming the setting and never repeating its
  value, and `DevFlowSettings` prints the client id and the slug alone.
  - `DEVFLOW_GITHUB_CLIENT_ID`: the app's client id, ASCII letters, digits and dots, such as
    `Iv23li` followed by the rest. The app's tokens carry it as `iss`.
  - `DEVFLOW_GITHUB_CLIENT_SECRET`: a client secret of the app, printable ASCII without spaces.
    Sent when a person's code or refresh token is exchanged for their tokens, see "Linking
    GitHub".
  - `DEVFLOW_GITHUB_PRIVATE_KEY_FILE`: the path of the app's private key, read once at startup with
    `RSA.ImportFromPem`. It must be an RSA private key of at least 2048 bits in PEM, unencrypted,
    either `BEGIN RSA PRIVATE KEY`, as GitHub gives it, or `BEGIN PRIVATE KEY`.
  - `DEVFLOW_GITHUB_APP_SLUG`: the app's name in its address, `github.com/apps/<slug>`, lowercase
    letters, digits and inner hyphens. It makes `install_url`, where the owner installs the app,
    see "Connecting a repository".
- `DEVFLOW_POLL_SECONDS`, default `60`: how often the loop reads every project, in whole seconds,
  ASCII digits alone, from `10` to `86400`, a day; or `0`, which turns the loop off, as the
  service's own tests do, see "What waits". Empty is unset, so the hosted copy passes it empty when
  its `.env` leaves it out and the default stands.
- `DEVFLOW_WORKER_IMAGE`, default `platform-hosted/devflow-worker:dev`: the worker's base image,
  which a machine's `sync` answers for its program to build workers FROM, and to build itself from
  the context Dev flow serves when the machine lacks it, and which a worker must report to be given
  work, see "Starting a worker". At most 255 characters, beginning with a
  lowercase letter or a digit, of letters, digits and `._/:@-` alone, so the program can pass it to
  `docker` as it is. The address a worker calls is no setting: the machine program derives it from
  its own Dev flow address, see "Starting a worker".
- `DEVFLOW_LOCAL_URL`, default `http://127.0.0.1:8084`: the address the machine the platform runs
  on reaches Dev flow at, which the second command of "Add a machine" names, since that machine
  cannot reach its own public address, see "Machines". A scheme, a host and an optional port,
  nothing after it, kept as written. The default is Dev flow's own listener on the dev stack.
- `DEVFLOW_RELEASE`, default `dev`: Dev flow's release, which a machine's `hello` answers. 1 to 128
  ASCII letters, digits and `._-`, beginning with a letter or a digit, as a release's tag is.
- `DEVFLOW_NOTIFICATIONS_KEY`, unset by default: Dev flow's key to the notification service,
  `ntf_` and 48 lowercase hex characters, the service's `NOTIFICATIONS_KEY_DEVFLOW`. Unset or
  empty, Dev flow tells the owner nothing and the loop does not run, see "Telling the owner". A key
  of another form stops Dev flow at startup, naming the setting and never repeating the value,
  which `DevFlowSettings` also leaves out of what it prints.
- `DEVFLOW_NOTIFICATIONS_URL`, default `http://127.0.0.1:8086`: the notification service's own
  address, never the proxy's, read only with the key. A scheme, a host and an optional port, with
  nothing after it; empty is unset. The manifest's `start` sets it on the dev stack, and the hosted
  copy to `http://notifications:8086`.

The defaults are right on the Mac mini and in CI, so neither sets them, the code host's fake
included, except the listen address,
which the manifest's `start` sets, and the database URLs, which `scripts/dev/services.sh` and
`.github/workflows/dotnet.yml` build. The hosted copy sets `DEVFLOW_WORKER_IMAGE` to the base image
of its own release, `platform-hosted/devflow-worker:<PLATFORM_RELEASE>`, `DEVFLOW_LOCAL_URL` to the proxy's published address,
`http://<HOSTED_HTTP_BIND>`, `http://127.0.0.1:9080` unless set, and `DEVFLOW_RELEASE` to
`PLATFORM_RELEASE`, its release's tag. It sets the four it needs to serve and passes the
vault's two, the code host's mode and the GitHub App's settings in `infra/hosted/compose.yaml`, from
its `.env`, and the owner's URL only on `devflow-migrate`. The app's key file is mounted read only
at `/run/secrets/github-app.pem`, which is the path Dev flow is given; the `.env` names the file on
the machine. Its `.env.example` names the mode `github` and lists the app's four, so a release
refuses an env file without them, and `check.sh`'s throwaway copy sets `fake` with placeholders
and an empty key file, which the fake never reads.

## The database

Dev flow has a database of its own, `devflow`, in the one Postgres in `infra/`, created with its two
roles by `infra/postgres/initdb/devflow.sh`, see "The databases" in `infra/README.md`. Why a
database per service, and why the roles are split, is in "Databases, migrations, and running it"
and "Multi user, and how isolation is enforced" in `High-level/docs/platform-architecture.md`.
Everything it does with it is the shared library's, `libs/dotnet/PlatformData/`, whose README says
what it holds; what is Dev flow's own is below.

- **`devflow_owner`** owns the tables and runs the migrations. Nothing serving connects as it.
- **`devflow_app`** is what Dev flow serves as. It owns nothing, so row level security applies to
  it, and `migrations/0001_default_privileges.sql` grants it `SELECT`, `INSERT`, `UPDATE` and
  `DELETE` on every table the owner creates and `USAGE` on every sequence, never `TRUNCATE`, and
  takes `CREATE` on `public` from everyone but its owner, as review's first migration does.

Its tables are the vault's, `secrets`, from `migrations/0002_secrets.sql`, see "The vault", the
GitHub link's two, `github_sign_ins` and `github_accounts`, from
`migrations/0003_github_link.sql`, see "Linking GitHub", and `projects` with `poll_targets`, from
`migrations/0004_projects.sql`, see "Connecting a repository", and
`project_reads`, from `migrations/0005_waiting_items.sql`, see "What waits", and `worker_keys`,
`worker_key_lookup` and `workers`, from `migrations/0007_workers.sql`, see "Workers", and, of
those that came later, `ci_reruns`, from `migrations/0085_ci_reruns.sql`, with the card or feature
each is of from `migrations/0086_ci_rerun_owner.sql`, see "Failed CI is run again once" under "The
merge check", and `ci_failures`, from `migrations/0092_ci_failures.sql`, see "Why CI failed is read"
under "The merge check".
`poll_targets` and `worker_key_lookup` are the two tables without row level security, which
`devflow_app` may only read.

### Migrating

Migrations are plain SQL files in `migrations/`, named `NNNN_snake_description.sql`, forward only,
embedded in the assembly by `src/DevFlow/DevFlow.csproj`. They run only as a command, never at
startup:

```zsh
DEVFLOW_OWNER_DATABASE_URL="postgres://devflow_owner:<password>@127.0.0.1:5432/devflow" \
  dotnet run --project src/DevFlow -c Release --no-launch-profile -- migrate
```

`src/DevFlow/Commands.cs` runs the shared `MigrateCommand` with the name `devflow`, so its lock's
key is the first 8 bytes of SHA-256 of `devflow.migrate`, reading `DEVFLOW_OWNER_DATABASE_URL` and
nothing else. With no argument Dev flow serves, and any argument but `migrate` is refused with the
usage. On the Mac mini and in CI the manifest's `migrate` runs it; in the hosted copy,
`devflow-migrate`.

### The door

Every query goes through `UserDb.InUserTransaction(userId, work, cancellationToken)`, the shared
library's door, which sets `devflow.user_id` for that transaction alone, but two, each through
the door's `WithoutUser`, a transaction on behalf of nobody, to which every guarded table is
empty: the loop lists `poll_targets` and then reads each project as its user, see "What waits",
and a worker's request looks its key's hash up in `worker_key_lookup` and then does everything as
that project's user, see "Workers". Dev flow registers one
`UserDb`, opened at startup in `src/DevFlow/Commands.cs` with the name `devflow`,
`DevFlowSettings.Service`, as `devflow_app`, so a database it cannot reach, or a wrong password,
stops Dev flow there, naming `DEVFLOW_APP_DATABASE_URL` and never its password. It opens no
connection of its own, which `IsolationTests.OnlyTheDoorOpensConnections` checks by reflection.

Every scoped table has `user_id uuid NOT NULL`, row level security enabled
and forced, and one policy using `UserDb.GuardFor("devflow")` for `USING` and `WITH CHECK`.
`tests/DevFlow.Tests/IsolationTests.cs` proves the policy on a probe table, and fails for any table
a later migration adds to `public` without exactly that one policy, `schema_migrations` aside and
the two tables left unguarded on purpose, `poll_targets` and `worker_key_lookup`, which the test
names; Dev flow has no other path around the policies.

## The vault

The vault keeps a secret for a user, such as their GitHub token, in the database, sealed so that a
copy of the database does not reveal it. It is `Vault`, in `src/DevFlow/Vault/`, one instance the
app registers beside the door, with three operations that each take the door's transaction, so a
secret is only ever touched as its user:

- `Put(transaction, userId, purpose, value, cancellationToken)` seals the value, bytes, and stores
  it, replacing any before it;
- `Get(transaction, userId, purpose, cancellationToken)` gives the value, or null when there is
  none;
- `Delete(transaction, userId, purpose, cancellationToken)` removes it, saying whether there was
  one.

A purpose is a short fixed name the caller chooses, such as `github.access` or `claude-login`,
matching `^[a-z][a-z0-9.-]*$`; anything else is an `ArgumentException`. The hyphen arrived with
`claude-login`, in `migrations/0008_claude_logins.sql`, which changes the table's check with it.

`tailscale-key` is the secret of the owner's Tailscale OAuth client, sealed as `anthropic-api-key` is,
see "Trying a feature": opened by `TailscaleKeys.ForNode` alone, for a machine with a copy to start,
and from there given to the Tailscale node beside the copy alone, never to a worker or the copy's
own code.

A project's values are sealed the same way but kept in their own table, so they go with their
project: `SealProjectValue(userId, projectId, name, value)` answers a `SealedValue`, the key's id,
the nonce and the ciphertext, for `project_values` to store, and `OpenProjectValue` opens one. Their
associated data is `devflow:v1:<user id>:project-value:<project id>:<name>`; a purpose never holds a
colon, so no secret's binding is ever a value's, and a value moved to another user, project or name
does not open. See "A project's values" under "Setting up a project".

Each row of `secrets` is one user's secret for one purpose: `key_id`, `nonce` and `ciphertext`,
with `updated_at`. A put seals with AES-256-GCM, from .NET's own `AesGcm`, under the current key, a
random 12 byte nonce every time and the 16 byte tag appended to the ciphertext. The associated data
is the UTF-8 of `devflow:v1:<user id>:<purpose>`, so a row moved to another user or purpose does
not open, and neither does one with any byte changed. The table is guarded like every scoped one,
so a user's transaction never sees another's rows. A get that cannot open its row throws
`VaultException`, naming the purpose and, for a key that is not configured, the key's id.

Nothing prints a value or a key: not a log line, not an exception's message, not a problem
document. `DevFlowSettings`, `VaultSettings` and `VaultKey` print key ids alone.

**The key** is `DEVFLOW_VAULT_KEY`, `<id>:<base64 of 32 random bytes>`, the id 1 to 16 lowercase
letters and digits. Make one with:

```zsh
printf 'k1:%s\n' "$(openssl rand -base64 32)"
```

A put records the id of the key it sealed with, and a get opens with the key its row names, the
current one or one listed in `DEVFLOW_VAULT_OLD_KEYS`; a row naming a key that is not configured is
refused with its id. So a key is changed by making a new one current and listing the old one until
every row has been put again, which happens as each secret is next written. Nothing rewrites every
row at once yet.

Without a key, with the fake code host, Dev flow makes a random key in memory at startup and says so
in one line on stderr, without the key: the tests, CI and the runner's stack need nothing set, and
what is sealed there is lost at a restart, which is right for a throwaway stack. With
`DEVFLOW_CODE_HOST=github` a missing key stops startup. The hosted copy's key is in its `.env`, and
the owner's password manager, never in the backups; see `infra/hosted/README.md`.

What it protects against, and what it does not, is in "Security decisions and accepted risks" in
`docs/devflow-architecture.md`.

## The code host

Everything Dev flow asks of a code host goes through one interface, `ICodeHost`, in
`src/DevFlow/CodeHost/`, with plain records for what it answers. Why it sits there, and why the
fake does, is "The code host seam" in `docs/devflow-architecture.md`. It names things as the
development flow's design does, a repository, a pull request, a comment, never as GitHub's API
does. Its read side:

- `OpenPullRequests(user, repository)`: each open pull request, with its number, title, author's
  login, labels, head commit, head and base branch, whether it is a draft, body, web address, when
  it was last updated, and its state;
- `PullRequest(user, repository, number)`: one, whatever its state, open, merged or closed;
- `Comments(user, repository, number)`: an issue's or pull request's conversation comments, oldest
  first, each with id, author's login, body, when it was created and when it was last edited;
- `Statuses(user, repository, commit)`: each context with its state and description;
- `CheckRuns(user, repository, commit)`: each name with its status, conclusion and the slug of the
  app that made it;
- `File(user, repository, path, branch)`: the bytes;
- `DefaultBranchFile(user, repository, path)`: the file on the repository's default branch, read at
  the newest commit of that branch that changed it, and that commit's id, which changes when the
  file does and not when the rest of the repository does; not found when no commit has it. On
  GitHub it is `GET /repos/{owner}/{repo}/commits?path=…&per_page=1`, which with no `sha` lists the
  default branch, then the file raw at exactly that commit; in the fake, the file on the
  repository's default branch, its commit the SHA-256 of its content in hex, since the fake keeps
  no history;
- `FolderFile(user, repository, folder, path)`: the file at `path`, inside `folder`, on the default
  branch, read at the newest commit of that branch that changed anything under the folder, and
  that commit's id, a project's setup version for `.devflow`; on GitHub the same two reads with
  `path=<folder>`, and in the fake, its commit the SHA-256 of each of the folder's files' path and
  content's SHA-256, in the order of their paths, `FakeCodeHost.FolderVersion`;
- `DefaultBranch(user, repository)`: the repository's default branch, as the host says it now;
- `BranchHead(user, repository, branch)`: the commit a branch is at now, the commit a check is
  handed; on GitHub `GET /repos/{owner}/{repo}/git/ref/heads/{branch}`, and in the fake the branch
  in its git repository, the default branch given the fake's first commit when it has none;
- `ChangedFiles(user, repository, from, head)`: the paths of the files `head` changed since its
  merge base with `from`, both full commit ids, at most 300, each path once, a renamed file by its
  new path and its old, so moving a file out of a folder counts as a change there. On GitHub it is
  `GET /repos/{owner}/{repo}/compare/{from}...{head}?per_page=1`, each file's `filename` and a
  rename's `previous_filename`, the first page holding every file GitHub lists and one commit,
  which is not read; in the fake, `git diff --name-only --no-renames from...head` in the
  repository's git repository, sorted.
  Handing out a conflict reads it both ways, see "A conflict" under "The end of a feature";
- `PullRequestFiles(user, repository, number)`: every file the pull request changes, in the host's
  order, each a `ChangedFile` with its path and, for a rename, its old path; the whole list or a
  failure, never part of it; at most 3000, GitHub's limit, `ICodeHost.MostPullRequestFiles`. On
  GitHub it is `GET /repos/{owner}/{repo}/pulls/{number}/files?per_page=100`, paged to the end,
  each file's `filename` and `previous_filename`; in the fake, what the world stages for the pull
  request. The merge check reads it for every card it checks, see "The merge check";
- `Activity(user, repository, branch, since)`: what changed the branch, newest first, each a
  `BranchActivity` with the host's id, the commit before and after, when, its `ActivityKind`,
  `Push`, `ForcePush`, `BranchCreation`, `BranchDeletion`, `PullRequestMerge` or
  `MergeQueueMerge`, and the actor's login, null when the host names none. With `since` null, the
  newest page alone; otherwise every change newer than the one with that id, read page by page
  until it is reached, and all of them when it never is, as for `0`. "Watching branches"
  reads both;
- `Installations(user, userToken)`: the installations of the app the person whose token it is can
  reach, each with its id and the login of the account it is on;
- `Repositories(user, userToken, installation)`: the repositories of one of them the person can
  reach, each a `Repository`; not found for an installation they cannot reach;
- `InstallAddress(origin)`: where a person installs the app, GitHub's page for it, or the fake's
  own under the platform's origin.

The two that take a user's token read as that person, never as the app, so what they list is what
the person may connect; the token comes from `UserTokens.For`, see "Linking GitHub".

The owner's write side, each as the person and never as the app:

- `Merge(user, token, repository, number, commit)`: merges the pull request with a merge commit
  while its head is `commit`, answering a `MergeResult`: `Merged` with the merge commit's id, null
  when the host's answer gives none that reads as one, `HeadMoved` when the head is
  another commit, `NotMergeable` with the host's words, `Refused` with the host's status and words,
  or `Unavailable` when it did not answer;
- `Comment(user, token, repository, number, body)`: writes `body`, exactly, in the pull request's
  conversation, answering a `CommentResult`: `Posted` with the comment's id, null when the host's
  answer gives none, `Refused` with the status and words, or `Unavailable`;
- `Unlabel(user, token, repository, number, label)`: takes the label off the issue, so its
  timeline shows the person taking it off, answering an `UnlabelResult`: `Removed`, `Refused` with
  the status and words, `404` for a label the issue does not carry, or `Unavailable`. "Drop" and
  the board's actions call it, see "Acting from the page";
- `Label(user, token, repository, number, label)`: puts the label on the issue, so its timeline
  shows the person putting it on, answering a `LabelResult`: `Added`, a label it carries already
  included, `Refused` with the status and words, or `Unavailable`. The board's actions are its one
  caller;
- `Close(user, token, repository, number)`: closes the issue as completed, answering a
  `CloseResult`: `Closed`, an issue closed already included, `Refused` with the status and words, or
  `Unavailable`. `done` on the board is its one caller.

Each takes a `UserAccessToken`, a type of its own, and nothing else that could authorise it. An
installation's token is a string, so passing one to a write does not compile. The type's
constructor is `internal`, and the one code in the service that calls it is `UserTokens`, which
answers `UserToken.Usable` holding it; `GitHubWriteTests.AUserTokenIsMadeOnlyByUserTokens` reads
the compiled code and fails if anything else does. Why, and where the compiler's guarantee ends,
is "The owner's actions from the page are made only with his token" in
`devflow/docs/devflow-architecture.md`.

The program's own write side, as the app, each with an `AppWriteToken`, a key the app made for one
purpose on one repository, see "The program's own writes" in `docs/devflow-architecture.md`:

- `ForWrite(user, repository, purpose)`: a new key for `Push`, `PushCi`, `Post` or `Merge`, never kept, as a
  `CodeHostResult<AppWriteToken>`; not found when the repository is not one the app reaches or the
  installation has not granted what the purpose needs. The one way to a key;
- `CloneAddress(user, repository)`: where git fetches and pushes it, GitHub's `https` address, or
  the fake's `file://` one;
- `OpenPullRequest(user, token, repository, headBranch, baseBranch, title, body)`: the pull request
  as the host made it;
- `CommentOnIssue(user, token, repository, number, body)`: on an issue or a pull request, the
  comment;
- `AddLabel` and `RemoveLabel(user, token, repository, number, label)`: the labels it carries after;
  removing one it does not carry is refused with `404`;
- `OpenIssue(user, token, repository, title, body, labels)`: the issue, its number, title, labels
  and web address;
- `MergeAsApp(user, token, repository, number, commit)`: a merge commit while its head is `commit`,
  answered as `Merge` is.

The first five writes take a `Post` key, `MergeAsApp` a `Merge` key, and `BringIn` a `Merge` key
or, when the base changed its workflows, a `MergeCi` key, see "The key a bring in is asked with"
under "The end of a feature"; a `Push` or `PushCi` key is for git alone. A key for another purpose or repository is refused with an `ArgumentException` before the
host is asked, since it is a bug in Dev flow, not a condition to handle. Each but the merge answers
a `WriteResult<T>`: `Written` with its value, `Refused` with the host's status and words, or
`Unavailable` when it did not answer, or answered a success that does not parse. Nothing is
retried in a code host. `AppWriteToken`'s constructor is `internal`, and
`AppWriteTokenTests.OnlyTheIssuerMakesOne` reads the compiled code and fails if anything but the two
issuers, `InstallationTokens` and the fake, calls it.

A `Repository` is the installation it was reached through and its id, which identify it, with its
owner and name carried for display and for GitHub's addresses, which name a repository by them; the
adapter's token is narrowed to the id, so a name that no longer matches it is not found rather than
another repository read. Every operation takes the platform account it is asked for:
the fake keeps a world per account, and the GitHub adapter reads as the app and writes as the
account's linked user. Each read answers a `CodeHostResult<T>`: `Found` with the value, `NotFound`,
or `Unavailable` with when to try again if the host said, and the caller handles all three; nothing
is thrown for an expected condition.

Signing a person in is a second interface beside it in the same folder, `ICodeHostSignIn`, which
both implementations implement, since its reads are as the app and these are as a person:

- `AuthorizeAddress(user, state, challenge, redirect)`: the code host's page to send the browser
  to, carrying the state, the S256 challenge and where to send it back;
- `Exchange(user, code, verifier, redirect)`: the two tokens for the code the browser came back
  with, an access token and a refresh token, with when each expires;
- `Renew(user, refreshToken)`: a new pair, the refresh token taken once;
- `WhoIs(user, accessToken)`: the account the token acts as, its login and numeric id.

Each answers a `SignInResult<T>`: `Granted`, `Refused` when the host does not take what it was
given, or `Unavailable` when it did not answer. The two failures are kept apart because a refused
renewal ends a link and an unavailable one must not. The PKCE challenge is `Pkce.Challenge`, the
base64url of the verifier's SHA-256, RFC 7636's S256.

`DEVFLOW_CODE_HOST` chooses the implementation when the app is built, in `DevFlowApp.Build`. `fake`
is `FakeCodeHost`; `github` is `GitHubCodeHost`, in `src/DevFlow/CodeHost/GitHub/`, registered by
`AddGitHubCodeHost` with its settings. A test can still hand the app a code host of its own, which
`Build` keeps, as the test harness's `codeHost` does.

### The GitHub adapter

`GitHubCodeHost` reads GitHub's REST API as Dev flow's GitHub App. How it signs in, why its keys
can only read and what it does with GitHub's failures are "GitHub" in
`docs/devflow-architecture.md`. Each operation is one address, relative to
`https://api.github.com`, a constant:

| Operation | Address |
|---|---|
| `OpenPullRequests` | `GET /repos/{owner}/{repo}/pulls?state=open&per_page=100` |
| `PullRequest` | `GET /repos/{owner}/{repo}/pulls/{number}` |
| `Comments` | `GET /repos/{owner}/{repo}/issues/{number}/comments?per_page=100` |
| `Statuses` | `GET /repos/{owner}/{repo}/commits/{sha}/statuses?per_page=100`, the first of each context, which is its latest |
| `CheckRuns` | `GET /repos/{owner}/{repo}/commits/{sha}/check-runs?per_page=100` |
| `File` | `GET /repos/{owner}/{repo}/contents/{path}?ref={branch}`, with `Accept: application/vnd.github.raw+json` |
| `Installations` | `GET /user/installations?per_page=100`, with the user's token, each installation's `id` and its account's `login`, or an enterprise's `slug` |
| `Repositories` | `GET /user/installations/{id}/repositories?per_page=100`, with the user's token |
| `InstallAddress` | `https://github.com/apps/<DEVFLOW_GITHUB_APP_SLUG>/installations/new`, on GitHub's site |
| `DefaultBranch` | `GET /repos/{owner}/{repo}`, its `default_branch` |
| `Activity` | `GET /repos/{owner}/{repo}/activity?ref={branch}&per_page=100`, newest first, following the `Link` header's cursor until the change `since` is reached; a change on another ref, a type the adapter does not know, or a commit id that is not 40 or 64 lowercase hex digits makes the whole answer unavailable |
| `Merge` | `PUT /repos/{owner}/{repo}/pulls/{number}/merge` with `{"sha": "<commit>", "merge_method": "merge"}`, with the user's token: `200` merged, with the answer's `sha` as the merge commit, `409` head moved, `405` not mergeable, any other status refused with it |
| `Comment` | `POST /repos/{owner}/{repo}/issues/{number}/comments` with `{"body": "<text>"}`, with the user's token: `201` posted, any other status refused with it |
| `Unlabel` | `DELETE /repos/{owner}/{repo}/issues/{number}/labels/{name}`, the name escaped, with the user's token: `200` removed, any other status refused with it, `404` among them for a label the issue does not carry |
| `Label` | `POST /repos/{owner}/{repo}/issues/{number}/labels` with `{"labels": ["<label>"]}`, with the user's token: `200` added, a label carried already included, any other status refused with it |
| `Close` | `PATCH /repos/{owner}/{repo}/issues/{number}` with `{"state": "closed", "state_reason": "completed"}`, with the user's token: `200` closed, any other status refused with it |
| `ForWrite` | `POST /app/installations/{id}/access_tokens` with `repository_ids` and the purpose's `permissions`, as the app |
| `WorkflowsGranted` | `GET /app/installations/{id}`, as the app: true only for `"workflows": "write"` in its `permissions`, `404` not found; the installation's `permissions` are kept for five minutes per installation, and serve `ActionsGranted` too, a failure or an answer without `permissions` is unavailable and never kept |
| `ActionsGranted` | The same kept read of `GET /app/installations/{id}`: true only for `"actions": "write"` |
| `WorkflowRuns` | `GET /repos/{owner}/{repo}/actions/runs?head_sha={sha}&per_page=100`, every page, with a `RerunCi` key it asks for itself, never the read token: each run's `id`, `name`, `status`, `conclusion`, mapped as a check run's, and `run_attempt`; no key, the installation not having granted Actions to write among the reasons, is not found, and a word the adapter does not know makes the whole answer unavailable |
| `FailedJobs` | The commit's workflow runs as `WorkflowRuns` reads them, then for each that completed `failure` or `timed_out`, by id, `GET /repos/{owner}/{repo}/actions/runs/{run_id}/jobs?filter=latest&per_page=100`, every page, its latest attempt's jobs, and for each job that concluded `failure` or `timed_out`, the first 10 in that order, `GET /repos/{owner}/{repo}/actions/jobs/{job_id}/logs`, all with one `RerunCi` key it asks for itself: each job's `id`, `name` and `html_url`, with its log. GitHub answers the log with a redirect to a short lived address on its storage, signed in itself, which is followed by hand, once, only to an absolute `https` address, with no key and no header at all, through the `github-logs` client, which follows no redirect by itself and has no address or header of its own; the last 5 MB of a log are kept as it is read, from the first whole line in them, within 60 seconds. A log GitHub no longer has, `404` or `410`, is empty; any other failure, an address that is not `https`, a second redirect or no `Location` among them, makes the whole answer unavailable, and no key is not found |
| `RerunFailedJobs` | `POST /repos/{owner}/{repo}/actions/runs/{run_id}/rerun-failed-jobs`, with no body and a `RerunCi` key it asks for itself: `201` written, with the run's id; `5xx` or no answer unavailable; any other status refused with it, `403` and `404` among them; no key refused as `404`, with nothing posted |
| `CloneAddress` | `https://github.com/{owner}/{repo}.git`, with no request |
| `OpenPullRequest` | `POST /repos/{owner}/{repo}/pulls` with `title`, `head`, `base` and `body`: `201` written |
| `CommentOnIssue` | `POST /repos/{owner}/{repo}/issues/{number}/comments` with `body`: `201` written |
| `AddLabel` | `POST /repos/{owner}/{repo}/issues/{number}/labels` with `{"labels": ["<label>"]}`: `200` written |
| `RemoveLabel` | `DELETE /repos/{owner}/{repo}/issues/{number}/labels/{name}`, the name escaped: `200` written |
| `OpenIssue` | `POST /repos/{owner}/{repo}/issues` with `title`, `body` and `labels`: `201` written |
| `OpenIssues` | `POST /graphql` with `GitHubCodeHost.IssuesQuery`, `states` `[OPEN]`: every open issue, a hundred a page, from each page's cursor; GraphQL's `repository.issues` never lists a pull request, and a page that does not parse makes the whole answer unavailable |
| `RecentlyClosedIssues` | The same query with `states` `[CLOSED]` and `since`, the issues updated since, of which those closed since are kept |
| `MergeAsApp` | `PUT /repos/{owner}/{repo}/pulls/{number}/merge` with `sha` and `merge_method` `merge`, answered as `Merge` |

The app's writes carry the key `ForWrite` made, and any status but the one written is refused with
it and GitHub's words.

The two read with the user's token follow every page as the others do, and nothing of them is
remembered for a conditional request, since an answer read with one person's token is never one to
give another. The owner's three writes never ask for an installation token. No write is retried, and
each keeps at most 500 characters of GitHub's `message` from a refusal.

Signing a person in, in `GitHubCodeHost.SignIn.cs`, is GitHub's web flow exactly as GitHub
documents it:

| Operation | Address |
|---|---|
| `AuthorizeAddress` | `https://github.com/login/oauth/authorize` with `client_id`, `redirect_uri`, `state`, `code_challenge` and `code_challenge_method=S256` |
| `Exchange` | `POST https://github.com/login/oauth/access_token`, a form of `client_id`, `client_secret`, `code`, `redirect_uri` and `code_verifier`, with `Accept: application/json` |
| `Renew` | the same `POST`, a form of `client_id`, `client_secret`, `grant_type=refresh_token` and `refresh_token` |
| `WhoIs` | `GET /user` on the API, with the user's token |

GitHub answers a token request it refuses with `200` and an `error` field. Each error is refused,
but `incorrect_client_credentials` and `redirect_uri_mismatch`, which say the app's own settings are
wrong, are unavailable, as is any answer that is not a success and one without expiring tokens,
which an app without "Expire user authorization tokens" gives: ending a person's link would fix
none of them. `WhoIs` is refused on `401`.

Every request is sent with one `HttpClient` named `github` from `IHttpClientFactory`, with a 20
second timeout, `X-GitHub-Api-Version: 2022-11-28`, `User-Agent: platform-devflow`, and `Accept:
application/vnd.github+json` unless it reads a file, and the client's logs leave every header's
value out. GitHub's answers are read into records private to the adapter, in
`GitHubCodeHost.Answers.cs`; a field GitHub always sends must be there, and a word the adapter does
not know, such as a new state, makes the answer one that does not parse. An author whose account
was deleted is `ghost`, as GitHub shows it, and a body GitHub sends as null is empty. Waiting,
requested and pending check runs are queued.

Its tests are in `tests/DevFlow.Tests/GitHub/`, against GitHub's real answers recorded in
`contracts/github/`, and for signing in against its documented answers written there by hand, see
`contracts/README.md`, with a stub `HttpMessageHandler` in place of the
network and a `FakeTimeProvider`: no test reaches GitHub. They build it as Dev flow does, through
`AddGitHubCodeHost`, and replace the client's handler, never its address.

### The fake

`FakeCodeHost` keeps a world per platform account, in memory, lost at a restart: installations,
their repositories, and each repository's pull requests, conversations, commits with their statuses,
check runs and workflow runs, files, and issues, each with what it is blocked by and its edits, and what changed
its branches. Per account, since every acceptance test registers its own account and
they all run against one Dev flow. A world is one JSON document whose shape is the interface's
records, so staging something is writing what the interface would answer:

```json
{
  "installations": [
    {
      "id": 1,
      "account": "Adamniels",
      "repositories": [
        {
          "id": 1001, "owner": "Adamniels", "name": "Personal-platform",
          "pull_requests": [ { "number": 304, "title": "The vault", "author": "mac-mini-agent",
            "labels": ["devflow-review"], "head_commit": "<40 hex>", "head_branch": "272-the-vault",
            "base_branch": "main", "draft": false, "body": "", "url": "https://github.com/...",
            "updated_at": "2026-11-15T09:30:00+00:00", "state": "open" } ],
          "conversations": [ { "number": 304, "comments": [ { "id": 1, "author": "Adamniels",
            "body": "...", "created_at": "...", "updated_at": "..." } ] } ],
          "commits": [ { "id": "<40 hex>",
            "statuses": [ { "context": "lint", "state": "success", "description": null } ],
            "check_runs": [ { "name": "ci-ok", "status": "completed", "conclusion": "success",
              "app": "github-actions" } ],
            "workflow_runs": [ { "id": 47097112054, "name": "CI", "status": "completed",
              "conclusion": "failure", "attempt": 1 } ] } ],
          "files": [ { "path": "AGENTS.md", "branch": "main", "content": "<base64>" } ],
          "issues": [ { "number": 338, "title": "Settings and picking cards", "author": "octo-owner",
            "labels": ["devflow"], "body": "...", "url": "https://github.com/...",
            "created_at": "...", "open": true, "blocked_by": [339],
            "edits": [ { "id": "UCE_1", "editor": "octo-owner", "at": "...", "kind": "body" } ] } ]
        }
      ]
    }
  ]
}
```

A world may also name who the account is at the fake, `"user": {"login": "octo-owner", "id":
70000001}`, the one person its sign in page shows and its tokens act as; it is the one field a
world may leave out, `octo-owner` with that id when it does, and it is left out when it is read
back.

A repository may also name its default branch, `"default_branch": "trunk"`, `main` when it is left
out, and list what changed its branches, oldest first, as `ICodeHost.Activity` answers it newest
first: `"activity": [{"id": 1, "branch": "main", "before": "<40 hex>", "after": "<40 hex>", "at":
"...", "kind": "push", "actor": "devflow-fake[bot]"}]`, `kind` one of `push`, `force_push`,
`branch_creation`, `branch_deletion`, `pull_request_merge` and `merge_queue_merge`, and `actor`
null for an account GitHub no longer names; none when it is left out. It may also list the branches
that bringing another branch into answers a conflict, `"conflicts": ["feature-60-x"]`, none when it
is left out, see "The end of a feature". Each is left out when it is read back unset. A test stages
a push to the default branch by adding one, as `add_activity` in `e2e/devflow_worlds.py` does, or
pushes a commit through `POST /devflow/api/fake/push`, below.

An installation may also say what it has granted the app of the `workflows` permission,
`"workflows": "write"` or `"read"`, nothing when it is left out, as GitHub's `permissions` holds only
what was granted. `WorkflowsGranted` reads it from the world as it stands, never kept, so a test that
grants it by staging the world again sees it at once; it is left out when it is read back unset.
It may say the same of `actions`, `"actions": "write"`, `"read"` or `"none"`, which
`ActionsGranted` reads the same way; left out it is `write`, so a world runs CI again unless it says
otherwise, and without `write` a `RerunCi` key is not found, so neither `WorkflowRuns` nor
`RerunFailedJobs` is answered.

A commit may also list its GitHub Actions workflow runs, `workflow_runs`, each with its `id`,
`name`, `status`, `conclusion` and `attempt`, its latest, as `workflow_run` in
`e2e/devflow_worlds.py` makes one; none when it is left out, and `WorkflowRuns` answers none for a
commit not listed, as GitHub lists none. A run's id is unique across the repository's commits,
since running it again is addressed by it alone. `RerunFailedJobs` refuses a run on none of them
with `404` and one not completed with `403`, `This workflow run is not completed`; otherwise it
moves the run to its next attempt, `in_progress` with no conclusion, and records a
`rerun_failed_jobs` write with the run's id. Every check run on the commit by GitHub Actions,
`"app": "github-actions"`, that failed or timed out is in progress again with it, as GitHub makes
the jobs' check runs again; the fake does not tie a check run to its workflow run, so it moves them
all, and another app's check runs and those that passed are left as they were. A test reads that
at `GET /devflow/api/fake/writes`, and completes the run by staging the world again with its
conclusion.

A commit may list the jobs of its workflow runs' latest attempts, `jobs`, each with its `id`, unique
across the repository's commits, its `run`, one of the commit's `workflow_runs`, its `name`, its
`conclusion`, and its `log`, what the job printed, GitHub's time stamps and all, empty when it is
left out; a world whose job names a run its commit does not have is malformed. `FailedJobs` answers
as the adapter does: the jobs that failed or timed out of the commit's runs that completed so, the
runs by id and the jobs as listed, the first 10, each at
`https://github.com/<owner>/<name>/actions/runs/<run>/job/<id>` and with the last 5 MB of its log,
asking for a `RerunCi` key first, so it is not found and unavailable as `WorkflowRuns` is. Running a
run again leaves its jobs as they are: a test stages the next attempt's with the world.

It is read strictly, by `FakeJson` in `src/DevFlow/CodeHost/FakeWorld.cs`: every field present but
`user`, an installation's `workflows` and `actions`, a commit's `workflow_runs` and `jobs`, a job's `log`, a repository's `default_branch`, its `activity` and its `conflicts`, null only where the record allows it, no field the records do not have, numbers as numbers, and states
as their snake case words, `open`, `in_progress`, `timed_out`. What identifies a thing is listed
once: an installation's id, a repository's id within it, a pull request's or a conversation's
number, a commit's id, a file's path and branch, a change's id, and an issue's number, which no
pull request may share. An installation's `account` is the login of
the account it is on, which the list to choose from groups by. A pull request's number reaches its
conversation, empty unless one is listed; a commit that is not listed is not found, unless the
repository's git repository holds it, such as a commit the fake worker made, which has no statuses
and no check runs, as GitHub answers for a commit nothing was posted on. An issue's
`blocked_by` names issues listed in the same repository, by number. An issue may also have
`sub_issues`, its sub-issues in their order, each `{"number", "repository"}`, the id of another
repository of the same installation or null for this one, naming an issue or a pull request listed
there and never the issue itself. An issue may also have `closed_at`, when a closed one was closed,
and `assignees`, the logins it is assigned to; `sub_issues`, `label_events`, `closed_at` and
`assignees` are the fields an issue may leave out, and each is left out when the world is written
back unset. `ICodeHost.OpenIssues` answers every open issue, labelled or not, and
`ICodeHost.RecentlyClosedIssues` every closed one whose `closed_at` is at or after `since`; a closed
issue without `closed_at` was closed before any read looks back. Each comes with its parent, the
issue of the same installation whose `sub_issues` name it, and how many `sub_issues` it has. The
app's `SetIssueState` sets `closed_at` as it closes an open issue and clears it as it opens one. `ICodeHost.SubIssues` answers them in that order, each from its own
repository, a pull request marked. Listing issues by label answers
the open issues carrying it, whatever its case, and the open pull requests carrying it, marked as
pull requests, as GitHub lists them; an issue's edits are answered as staged, its body's first and
then its title's, `kind` `body` or `title`. An issue may also have `label_events`, each
`{"label", "change", "actor", "at"}`, `change` `added` or `removed`, answered by
`ICodeHost.LabelEvents` oldest first by `at`; left out, each label the issue carries was put on by
its author at `created_at`, which is what most worlds mean, and it is left out when the world is
written back unset. The app's own `AddLabel` and `RemoveLabel` on an issue add theirs to it, by the
app's login, as GitHub's timeline would. A repository may also have `pull_request_files`, each
`{"number", "files"}`, a pull request's number and the files it changes in order, each
`{"path", "previous_path"}`, `previous_path` null but for a rename, answered by
`ICodeHost.PullRequestFiles`; a pull request it does not list changes none, and it is left out when
the world is written back unset.

The fake signs a person in too, in `FakeCodeHost.SignIn.cs`, per account and apart from its world,
so staging a world again signs nobody out. Its sign in page, `GET /devflow/fake-github/authorize`,
mapped only in the fake mode and under the `Page` policy, so it knows whose world to read, is a
plain page that names itself "Fake GitHub", shows the login of the world's user, and has
"Authorize" and "Deny", a form posted back to the same address, which sends the browser to the
redirect address with a code and the state, or with `error=access_denied` and the state. It sends
the browser only to Dev flow's own redirect address, and answers `400` to anything else, as GitHub
sends it only to a registered one. Its codes last ten minutes and are taken once, bound to the
challenge, and a verifier the challenge was not made from is refused. Its tokens are random and
last as long as GitHub's, eight hours and six months, and a refresh token is taken once, so a test
of renewal means something. With the account set unavailable, signing in is unavailable too.

Listing what a person can connect reads the world's installations and their repositories, and
only with the account's current access token from its sign in, as GitHub takes only the person's
own: another token, or one that has expired, is unavailable, as the adapter answers GitHub's `401`.
Its install page, `GET /devflow/fake-github/install`, mapped only in the fake mode and under the
`Page` policy, is a plain "Fake GitHub" page that installs nothing and says a test stages
installations in its world.

Its writes, in `FakeCodeHost.Writes.cs`, take only the account's current access token too, and
answer another as GitHub answers `401`, refused with "Bad credentials". A merge is refused with
`404` for a pull request the world does not hold, is not mergeable unless the pull request is open,
answers head moved unless its head is the commit named, and otherwise marks it merged in the world
and lands it on the repository's default branch as a `pull_request_merge` by whoever merged, from the
commit the branch's last change left it at, forty zeros before any, to a new random merge commit,
which the merge answers. Merged into the default branch, each issue of the repository its body
names after a closing keyword, `close`, `fix` or `resolve` in any form and case, as `Closes #10`,
is closed, as GitHub closes it; a merge into another branch closes none, as on GitHub.
A comment is refused with `404` for a number with neither a pull request nor a conversation, and is
otherwise added to the end of the conversation, by the login the token acts as, at the fake's now.
Each write taken is recorded, with whose token made it, and the record survives staging a world
again, so a test asserts who wrote.

The app's writes, in `FakeCodeHost.AppWrites.cs`, take only a key the fake issued. `ForWrite` makes
one, random and an hour long, recorded for the account; a write with a key the account's record
does not hold for that repository and purpose, or one past its hour, is refused with `401`, "Bad
credentials", and a key for another purpose or repository throws, as the adapter does. Each write
is the app's, by the login `devflow-fake[bot]`, and recorded with its key's purpose. A pull request
is opened only between two branches its git repository holds, see below, with no open one already
between them, and otherwise refused with `422`; its head is the branch's commit and its number the
next after every pull request's, issue's and conversation's. A comment goes on a pull request, an
issue or a conversation, and a label on a pull request or an issue; removing a label it does not
carry is refused with `404`, "Label does not exist". An issue the app opens is kept in the repository's
`issues`, as a staged one is, by `devflow-fake[bot]`, open, blocked by nothing and never edited, so
listing issues by label answers it. A merge is the owner's merge, by the app, landing on the default
branch as `devflow-fake[bot]`'s.

Each repository has a bare git repository of its own, in a temporary folder deleted with the fake,
made empty, `main` its default branch, the first time `CloneAddress` is asked for it, which answers
its `file://` address. A worker in a test clones it, pushes to it and fetches from it with git, as
it would from GitHub; the address takes no key, so the fake does not check the push key. The fake
needs `git` on the machine only for this.

It runs `git` as little as it can, since a test suite of it starts thousands of processes. It writes
an empty repository's few files itself, as `git init --bare` would, so making one starts no
process. It reads where a branch is from the repository's ref files, a loose ref and then
`packed-refs`, asking `git` only for a name outside the plain ones, and whether it holds a commit
from the object's file when the commit is kept loose, as the fake's own and a small push's are,
asking `git` otherwise. A commit it makes on a branch, the fake worker's or a merge of its own, is
one `git fast-import`, which makes the commit, moves the branch and prints the id, forced for a
commit as a forced push is and only onto where the branch was for a merge. Its commits keep the
tree of their first parent, the empty tree for the first, and never conflict by themselves. Its
other reads, such as whether one commit is already in another, are one `git` process each.

### Staging a world

In the fake mode only, under the `Api` policy and the origin check like every route, each acting on
the caller's own world, and left out of `contracts/devflow/openapi.json`, since they are not part
of what Dev flow is:

- `PUT /devflow/api/fake/world` replaces the caller's world with the document, `204`. One that does
  not parse is `400`, a problem document titled "The world is malformed" whose detail starts with
  the field, such as `installations[0].repositories[0].name: is missing`, and the world before it is
  kept.
  A failed job's log is staged with it, as a commit's `jobs`, see "The fake", so a test that
  reads why CI failed stages what the job printed.
- `GET /devflow/api/fake/world` reads it back, the same document; `{"installations": []}` before
  anything is staged.
- `POST /devflow/api/fake/unavailable` with `{"unavailable": true}` makes every operation for the
  caller answer unavailable, without a time to try again, and `false` makes it answer again. The
  world is kept.
- `POST /devflow/api/fake/expire-token` ends the caller's access token now, at the fake and in Dev
  flow's record of when it expires, so the next use of it renews, `204`. The refresh token still
  works.
- `POST /devflow/api/fake/revoke-token` ends both of the caller's tokens at the fake, as revoking
  the app on GitHub does, and the access token in Dev flow's record, so the next use renews, the
  renewal is refused and the link becomes `needs_relink`, `204`.
- `POST /devflow/api/fake/claude-login-age` with `{"days": 340}` moves when the caller's Claude
  login was given to that many days before now, so a test sees it due without waiting a year,
  `204`; `404` without a login, and `400` for a negative or malformed number.
- `POST /devflow/api/fake/machine-age` with `{"machine_id", "minutes": 10}` moves when the caller's
  machine was last seen to that many minutes before now, so a test sees it offline without waiting,
  `204`; `404` for a machine the caller does not have, and `400` for a negative number or no
  `machine_id`. See "Machines".
- `POST /devflow/api/fake/end-wait` with `{"project_id"}` ends the caller's project's wait after
  failures outside its cards now, its count kept, so a test sees the next failure without waiting
  minutes, `204`; `404` for a project the caller does not have or that does not wait, and `400`
  without a `project_id`. See "Stops".
- `POST /devflow/api/fake/usage-history` with `{"project_id", "days": [{"days_ago": 3, "tokens":
  52000}]}` gives the caller's project a day of use for each entry, so a test sees a month of tokens
  per day without a month of runs: a copy of the project's last finished run, started at noon that
  many days before today in the caller's zone, or just before the run copied when that is earlier,
  with the day's tokens as its input, no cache figures and 10 minutes of time, `204`; `404` for a
  project the caller does not have or that has no finished run, and `400` without `project_id` or
  `days`, or for a negative `days_ago` or `tokens`, naming it. See "Usage".
- `PUT /devflow/api/fake/display-delay` with `{"ms": 1000}` holds the caller's
  `GET /devflow/api/display` that many milliseconds before it answers, and `{"ms": 0}` no longer,
  `204`; `400` for a number outside 0 to 10000. Only the caller's account is held, so tests running
  at once are not slowed. A browser test uses it to see Home show a feature that answers late, on
  the stack whose core waits longer than the product's 500 ms, see "What a feature exposes for the
  front page" in `Core/docs/core-architecture.md`.
- `POST /devflow/api/fake/push` with `{"repository": 1001, "branch": "main", "message": "…"}`
  pushes one commit on the branch of the caller's repository with that id, made in the fake's git
  repository on top of where the branch is, and lists it among the branch's changes as a push by the
  person the world signs in as, so the watch finds it the owner's; it answers `{"commit": "<40
  hex>"}`, and `404` for a repository the world does not hold. How a test moves the default branch
  on under a feature, see "The end of a feature".
- `POST /devflow/api/fake/worker/run`, the fake worker, which takes a project's next job and ends
  it with a prepared result, see "Jobs".
- `GET /devflow/api/fake/writes` lists the writes the fake took for the caller, oldest first, each
  `{"kind": "merge", "repository": 1001, "number": 304, "commit": "<40 hex>", "method": "merge",
  "body": null, "by": "octo-owner"}`, or with `kind` `comment`, the `body`, and `commit` and
  `method` null, or `label_removed`, with `label`, a label the person took off an issue, which the
  issue's timeline shows as theirs. A write by the app has `by` `devflow-fake[bot]` and a `purpose`, `post`, `merge`,
  `merge_ci`, `push` or `rerun_ci`, and may be of `kind` `pull_request`, with `title`, `head`, `base`, its head commit and
  its body; `pull_request_edited`, with its new body; `issue`, with `title` and `body`;
  `label_added` or `label_removed`, with `label`; `branch`, a branch made with a push key, `number`
  0, with `branch` and the `commit` it was made at, in the fake's git repository, the default branch
  given a first commit when it has none; or `branch_merge`, a branch brought into another with a
  merge key, `number` 0, with `head`, `base`, the merge `commit`, `method` `merge` and its message as
  `body`; or `rerun_failed_jobs`, a workflow run's failed jobs run again with a rerun key, `number`
  0, with the `commit` it is on and its id as `run`. A field
  that is null past `by` is left out, so the owner's writes read as before.

In the GitHub mode none of them exists, `404`. An acceptance test stages a world through the
`devflow_world` fixture, which puts it through the page's own session, with `e2e/devflow_worlds.py`
to build it; see "Fixtures" in `e2e/README.md`. A C# test calls `FakeCodeHost.Replace` and
`SetUnavailable`, or sends the same requests through the harness.

## Linking GitHub

The owner links his GitHub account once, on the Projects page, and from then on Dev flow holds a
token that acts as him on GitHub, renewed by itself, which he can remove again. Why it acts as him,
and why it is safe, is "Acting as the owner" in `docs/devflow-architecture.md`. It is
`GitHubLink` and `UserTokens`, in `src/DevFlow/Link/`, over the two tables of
`migrations/0003_github_link.sql`, both guarded like every scoped table:

- `github_sign_ins`: a link started and not yet returned from, `user_id`, `state_hash`, the
  SHA-256 of the state and never the state, `verifier`, the PKCE verifier, and `created_at`, with
  the primary key `(user_id, state_hash)`;
- `github_accounts`: the one GitHub account a user has linked, `user_id` its primary key, `login`,
  `github_user_id`, `state`, `linked` or `needs_relink`, `access_expires_at`, `refresh_expires_at`
  and `linked_at`. The two tokens are in the vault, under the purposes `github.access` and
  `github.refresh`, and nowhere else.

**Starting.** `POST /devflow/api/github/link` makes a random state and a random PKCE verifier, 32
bytes each in base64url, stores the state's SHA-256 with the verifier and the time, removing the
user's own sign ins older than ten minutes on the way, and answers the code host's address with the
state and the verifier's S256 challenge. The redirect address is
`<DEVFLOW_PUBLIC_ORIGIN>/devflow/github/callback`, so it follows the origin a copy is served at.

**The return.** `GET /devflow/github/callback?code=&state=`, under the `Page` policy, so the person
must be logged in to the platform, and one who is not goes to refresh and comes back with the same
address, nothing spent. It deletes the state's sign in from this user's own, so it is spent whatever
follows, and refuses one that is missing, already spent, another user's or older than ten minutes,
a return carrying the code host's own `error`, and one without a code. Otherwise it exchanges the
code with the stored verifier, asks who the token belongs to, stores the account as `linked` with
both tokens in the vault, and answers `303` to `/devflow/projects`. Any refusal answers `303` to
`/devflow/projects?link=failed` and stores nothing.

**A usable token.** `UserTokens.For(userId)` is the one way to a token that acts as the user, which
every later use goes through. In one door transaction it locks the account's row with
`SELECT ... FOR UPDATE`, returns the access token while it has more than five minutes left, and
otherwise renews, stores both new tokens and their lifetimes, and returns the new one. A renewal
the host refuses, or a refresh token already past its end, sets the state to `needs_relink` and
deletes both tokens; a host that is unavailable changes nothing and is answered as unavailable;
with no account, or `needs_relink`, it answers that for the caller to show.

**Unlinking.** `DELETE /devflow/api/github/link` removes the account, its tokens and any sign ins.
Nothing is revoked at GitHub; "Registering the GitHub App" below says where the owner does that.

Nothing prints a code, a verifier, a state or a token. The request log, which carries each
address's query and so the return's code and state, is raised to `Warning` in `DevFlowApp.Build`,
and `LinkTests.NothingPrintsACodeAVerifierAStateOrAToken` reads every log line of a whole link and
a renewal for each of them.

## Connecting a repository

A project is one connected repository with its settings, which "Settings" under "Cards" lists.
What it is for is "Projects" in `docs/devflow-architecture.md`.

**As the owner does it.** On the Projects page, with GitHub linked, press "Connect a repository",
find the repository under the account it is on, and press "Connect": it is listed under the
tab's projects from then on. A repository that is not listed is one the app is not installed on,
or one the GitHub account linked cannot reach: install the app on it, through "Install it on
GitHub" or the app's page, see "Registering the GitHub App", and press "Connect a repository"
again. "Disconnect <name>", on the project's settings page, removes the project and everything Dev
flow read for it, after asking, and changes nothing on GitHub.

It is `ProjectStore` and `ProjectEndpoints`, in `src/DevFlow/Projects/`, under the `Api` policy
and the origin check:

- `GET /devflow/api/github/repositories` answers
  `{"installations": [{"id", "account", "repositories": [{"id", "owner", "name", "connected"}]}], "install_url": "..."}`:
  every installation the caller's GitHub account can reach, read as them, sorted by account, its
  repositories by owner and name, each saying whether it is already one of their projects, and
  where to install the app. An installation gone between the two reads is left out.
- `POST /devflow/api/projects` with `{"installation_id", "repository_id"}` asks the code host, as
  the caller, for that installation's repositories, and only when the id is among them stores the
  project, with the owner and name the code host gave and never the request's, answering `201` with
  `{"id", "installation_id", "repository_id", "owner", "name", "created_at"}`. A repository it does
  not list there, or an installation the caller cannot reach, is `404`; one already a project of
  theirs is `409`; a field missing or not a positive number is `422` naming it. Nothing is stored
  for any of them.
- `GET /devflow/api/projects` answers `{"projects": [...]}`, each as above, by owner and name, with
  `last_read_at`, when its last read that succeeded was, as the waiting list's `last_success_at`
  says it, null before any, which a project's page puts in its header's line; `paused_at`, when the owner
  paused it, null while it is not paused on its own, which the page's header shows; and its `summary`, which
  the Projects page draws each project's card from:
  `{"cards": {"needs_you", "in_progress", "queued", "done"}, "workers": {"count", "online", "working", "problems", "held", "cannot_run"}, "setting_up": {"done", "total"} | null, "feature": {"number", "title", "landed", "total"} | null}`.
  `cards` counts its cards by group, an ignored one in none; `workers` says how many have said
  hello with its key; of each slot's worker seen in the last day, by its state by `WorkerStates`, the
  rule Home and the Workers tab read, `online`, how many are working, free or on hold, `working`,
  whether one is working, and `problems`, how many have a problem; and `held` and `cannot_run`
  as `GET /devflow/api/projects/{id}/workers` answers them, see "Workers"; `setting_up` is its
  setup steps done of six while its state is `setting_up`, see "Setting up a project", and null
  once it is registered; `feature` is its open feature, neither merged, closed nor ignored, with
  the most cards landed, in `done`, the lowest number among equals, `total` counting its cards but
  an ignored one, and null with none open. It is `ProjectStore.List`, computed as it is read from
  the tables below and those of "Cards", "Features", "Workers" and "Stops", one query each for the
  projects, the cards and the features, and nothing is stored for it. The groups, and why it is
  computed, are "Projects" in `docs/devflow-architecture.md`.
- `DELETE /devflow/api/projects/{id}` answers `204`, or `404` for a project the caller does not
  have, another user's among them.

The first two need a linked account: without one each is `409`, a problem document titled "GitHub
is not linked", and with a link GitHub stopped taking, "Your GitHub link has expired". When GitHub
does not answer, either is `503`, "GitHub did not answer", with `Retry-After` when GitHub said when
to try again. Listing projects and disconnecting need no link.

The two tables, from `migrations/0004_projects.sql`:

- `projects`, guarded like every scoped table: `id` its primary key, `user_id`, `code_host`, always
  `github`, `installation_id`, `repository_id`, `owner`, `name` and `created_at`, unique on `(user_id, repository_id)`. Two users may connect the same
  repository, each as their own project. Everything later slices store for a project references
  its id with `ON DELETE CASCADE`, so disconnecting removes it.
- `poll_targets`: `project_id`, its primary key, and `user_id`, nothing else, and **no** row level
  security, so a loop with no logged in user can learn which projects exist and whose they are, and
  then works through the door as each one's user. A trigger on `projects`, with a
  `SECURITY DEFINER` function, `sync_poll_target`, owned by `devflow_owner`, adds a row after an
  insert, removes it after a delete and follows a changed id, so no code path can forget;
  `devflow_app` may only `SELECT` it. Why it is safe is "Security decisions and accepted risks" in
  `docs/devflow-architecture.md`, and `IsolationTests.EveryTableIsGuarded` names it as the one
  exception.

## What waits

Dev flow keeps a stored picture of what waits for the owner in every project, and the pages read
it and never the code host, so they are fast and still answer while GitHub is down. Why it is
built so is "Reading and the snapshot" in `docs/devflow-architecture.md`. It is `ProjectReader`,
`ProjectRefresher`, `Poller`, `WaitingStore` and `WaitingEndpoints`, in `src/DevFlow/Reading/`, and `ScreenshotEndpoints`
there holds what every screenshot route shares.

**Reading a project.** `ProjectReader.Read(projectId, userId)` reads one project as the app,
through `ICodeHost`: its open pull requests in one list, which its cards' and features' pull
requests are followed by, and nothing more of any other; then its cards and its issues. It then
stores what it read in one transaction through the door as the user, and records the read as a
success. A read that fails, because GitHub did not answer, does not show the repository, or
anything throws, leaves what was stored as it was and records the time and a fixed phrase,
"GitHub did not answer", "GitHub does not show this repository" or "Reading failed", never the
host's own text. Until the old runner retired, a read also read its pull requests into items of
their own; that went with it, see "What exists" in `docs/devflow-architecture.md`.

**Asking for a read.** `ProjectRefresher.Request(projectId, userId)` is the one way to ask, and
answers a task that completes once a read that began after the request is done, whether it
succeeded or not. A project is read by one reader at a time; requests made while it is read share
one more read after it. The loop, the refresh route, merging and sending back a card or a feature, see
"Acting from the page", and a webhook, when the platform is reachable, all call it.

**The loop.** `Poller`, a hosted service, lists `poll_targets` as it starts and then every
`DEVFLOW_POLL_SECONDS`, through the door's `WithoutUser`, the one read outside a user, and requests
each project as its user, `Poller.ReadsAtOnce`, 4, at a time, so a tick holds at most that many
database connections for its reads however many projects there are. It reads as the app, so it goes on when the owner's link has expired,
and runs in the fake mode as well. With `DEVFLOW_POLL_SECONDS=0` it does not run.

**An item's detail, by kind.** An item's page shows the item, `src/detail.tsx`, in one frame
whatever its kind, under the page's header, which holds its title: a mono line, its card's h2,
`<owner>/<name> · <kind> #<number>` and the commit where there is one, with its status label on
the right; one paragraph of what it is, in body large, `--text-2`, at most
`--reading-max` wide; its tiles; its blocks; and its actions last, over a 1px `--border` line.
The panel is a card named by the page's title, with `--accent-border` when the item needs the owner, its status in the needs
you tone, and `--border` when it stopped or failed. A tile is the package's
`VerdictTile`, in a grid named "At a glance". At most one button is primary, the kind's main
action, first in its row. Each kind:

- A card of Dev flow's own waiting, `src/waiting-card.tsx`: `pull request #<n>` and
  `<commit> → <base>`; the report's summary; the tiles "The check", Passed or Failed with
  `<command> · exit <code>`, "CI", Passed `on <commit>` when Merge is offered or only the project's
  stop hides it, and Not passed otherwise, "The review", the verdict with
  `on <commit> · <n> blocking` or Not reviewed, and "Decisions", `<n> for you` or None for you with `+<n> it did not need you for`;
  then "Why it waits" with its reason, and under it, while CI has not passed on the head and Dev
  flow read why it failed there, its `ci_failure`, "Why CI failed", the same `WhyCiFailed` as "A
  card's page" shows, the first job open; then "The agent decided", each decision on an inset, its question, or what was chosen for
  one without, at weight 500, "Chosen" under a question, "Instead of" and "Because" with their prefixes in `--text-3`, and "and <n> more
  it did not need you for" under them, "The reviewer" with the review's summary, and its
  screenshots. Its actions are Merge, Send back and Open on GitHub, with "Merging confirms the
  <n> decisions" in the mono font on the right of the row, while the merge dialog keeps its own
  "This confirms" line. Merge is there only while it is offered, or, disabled with "The project is
  stopped: resume it before you merge.", while only the stop hides it; without it Send back is the
  first button and "Why it waits" says why.
- A feature, `src/waiting-feature.tsx`: `feature #<n>`, its pull request and its head when it may
  be merged; why it waits, when it does; the tiles "CI", Passed on its head, which is when merging
  is offered, or Not passed, "The review" as a card's, or Not reviewed, and "Decisions", how many
  its cards marked for the owner he has not answered; under them, while it waits on a head Dev flow
  read why CI failed on, its `ci_failure`, "Why CI failed", as a card's; "Open the feature", an arrow link inset to
  its page, under them; and "The reviewer" with the review's summary. Its actions are "Merge into
  <default>", the primary, "Send the whole feature back" and Open on GitHub, as "Merging a
  feature" and "Fixing a feature" say.
- A question card, `src/question-card.tsx`: `card #<n>` and its feature's number; one inset per
  question, numbered `01`, its state, Open, Accepted or Your answer, on the right, what it asks,
  "Recommended" and "Because", and "Accept" with "Write another answer", which opens the box
  "Another answer"; an answered one has "Change", which opens it again. "Send answers" is the
  primary, disabled until each is answered, with "<n> questions left · sent as one comment" on
  the right, and the line saying why when GitHub is not linked. What is sent, and the drafts kept
  until a send succeeds, are as "Reading a card" under "Jobs" says.
- A stopped card, `src/stopped-card.tsx`: `card #<n>`; when it stopped; why, on a `--danger-soft`
  inset; and the box "A hint for the agent, if you have one" with "Run again", the primary, which
  posts the hint as his comment and waits for it, saying so, and Open on GitHub. One the owner
  stopped is drawn otherwise, as "Stopped by you" under "Stops" says: the `needs-you` status
  "Stopped by you", when he stopped it, no inset and no hint, "Run again", the primary, "Drop the
  card", for a card on its own, and Open on GitHub. Its actions are `StoppedCardActions`, which
  the card's page draws too.
- A feature the owner stopped, `src/stopped-card.tsx`: `feature #<n>`; the `needs-you` status
  "Stopped by you"; which of its runs he stopped and when; "Open the feature", an arrow link to its
  page; and "Run again", the primary, with Open on GitHub.
- A stopped project, `src/stopped.tsx`: the branch and the commit that landed; that Dev flow hands
  out no work until the owner resumes it; "What landed", the commit, what was done, by whom and
  when; and "I have looked, resume", the primary, and "Open the commit on GitHub".
- A failing project: how many runs failed outside their cards, since when and when Dev flow tries
  again; "The last reason"; no button.
- A refused card, `src/refused-card.tsx`: `card #<n>`; when it was read as too thin; "What is
  missing", each line on an inset; and Open on GitHub to its issue, where an edit reads it again.
- A decision to look at, `src/decision-issue.tsx`, titled by its question, or what was chosen
  for one recorded without: `issue #<n>`; where it was merged and for which card; "The agent
  decided", one inset with "Chosen" under a question, "Instead of" and "Because"; "The reviewer"; and
  only a link, "Open the issue on GitHub".
- A failed check of a setup, `setup-check/<project>`, and a setup run that waits or stopped,
  `setup-run/<project>`, `src/setup.tsx`: a tile, "The check" Failed with its version, exit code
  and time, or "The setup run" Waits for you or Stopped with its pull request and commit, the
  run's reason as the paragraph, and an arrow link to the project's page, "See its output on the
  project's page", "Merge it from the project's page" or "See why on the project's page". They act
  nowhere in the inbox: the output, Check again, Send back with a comment and Merge are on the
  project's page.
- One of the owner's own steps, `step/<project>/<number>`, has "Your step" below.

**Your step.** One of the owner's own steps says on its page what to do, so he does it, ticks off
what he has done and marks it done without opening GitHub. Its page under Needs you, opened from
the list, has the path "Needs you / Your step"; a card in `owner_step` has the same step on its own
page under its project, see "A step's page" under "The pages". Both are `src/needs-you-item.tsx`,
read from `GET /devflow/api/projects/{id}/steps/{number}` as the page opens, `Steps.Of` in
`src/DevFlow/Boards/Steps.cs`: the step as the board and the list place it, `project_id`,
`project_name`, `owner`, `number`, `title`, `web_url`, `feature`, `{"number", "title"}` or null,
`waits`, what it waits for in the list's words by `OwnerSteps.Of`, null when it can be done now
and once it is done, `done`, whether its issue is closed, `text`, what its issue says as of its
last read, `cards.step_text`, and `not_trusted`. A card in `owner_step`, an open issue carrying the
owner step label, and such an issue closed are steps; anything else is `404` "No such step", as is
another user's project. `text` is answered only while its author and every account that edited it,
`cards.step_writers`, are trusted accounts of the project now, `TrustedAccounts.Trusts`, judged as a
card's are; otherwise it is null and `not_trusted` names the first who is not. It is null too for
a step that is an issue and no card, whose text Dev flow does not keep, and once it is done. The
reason is in "Text read from a code host is data" in `docs/devflow-architecture.md`: the owner runs
commands he reads there.

The step in the frame every item has: `<owner>/<name> · #<number>`, its status "Do" in the needs
you tone, "Later" while it waits, or "Done"; the paragraph "Your step, which only you can do.
Nothing holds it back now: tick off what you have done as you go, then mark it done.", or, while
it waits, "Your step, which only you can do. <what it waits for>."; then:

- With `text`, a block "What to do", the text through `src/rich-text.tsx`: paragraphs, headings
  under the block's, the first level written an h4 and each deeper the next, bullet, numbered and
  task lists of one level, fenced code, inline code, bold, and links whose address is https, in a
  new tab with `rel="noreferrer"`; anything else stays as the text it was. Each item of a numbered
  or a task list has a checkbox, `- [x]` ticked as written, the row its label. Ticks are the
  owner's memory aid and are kept in this browser alone, `localStorage` under
  `devflow-step-ticks:<project>/<number>:<hash of the text>`, so an edited step starts over; nothing
  is sent, and "Mark as done" does not wait for them, which the line under the text says: "Your
  ticks are kept in this browser only, and nothing waits for them." Each code block, wrapped
  rather than scrolled, has a secondary "Copy", which puts its code on the clipboard and says
  "Copied" for two seconds, or "Copy failed".
- With `not_trusted`, in place of the text: "This was written or edited by <login>, who is not a
  trusted account. Read it on GitHub.", the last words a link to its issue.
- With neither, for an issue that is no card: "What to do is written on its issue on GitHub."
- The actions: "Mark as done", the primary, only while it can be done, which posts the board's
  `done`, `POST /devflow/api/projects/{id}/board/{number}/done`, closing its issue as the owner,
  followed as every action is, see "Acting from the page": "Closing…", then "Updating…", until a
  read shows it, the list without the step under Needs you, where the page then says "Done", "This
  no longer needs you." and offers the next, or the step done or gone on its own page; a refusal
  is said under it. Then "Open the issue on GitHub". A step that cannot be done yet shows its
  text and what it waits for, with no button.

**The routes**, under the `Api` policy and the origin check:

- `GET /devflow/api/waiting` answers
  `{"count", "needs_relink", "projects": [{"id", "owner", "name", "last_success_at", "stale", "failing"}], "own_items": [...], "cards": [...], "stopped_cards": [...], "stopped_features": [...], "refused_cards": [...], "failing_projects": [...], "decisions": [...], "features": [...], "question_cards": [...]}`.
  Everything in it is Dev flow's own, read from its own tables. `own_items` are each named by its
  `kind`: `project_stopped`, a stopped project,
  see "Watching branches", and `budget_reached`, a project whose runs reached its daily budget
  today, see "The daily budget" under "Stops"; the stopped projects first, then the budgets, each
  by project. Every text is plain text to show as text. `cards` are Dev
  flow's own cards whose pull requests wait for the owner, by project and number, see "The pull
  request Dev flow opens". `stopped_cards` are its own cards that stopped, each with
  `stopped_by_owner`, true for one the owner stopped, and `feature_number`, its feature's or null,
  `stopped_features` its features the owner's stop holds, each with its `state`, `reason` and
  `stopped_at`, and `failing_projects` its projects that cannot run their cards, each by project,
  see "Stops". `refused_cards` are its cards
  refused as too thin to build, by project and number, see "Reading a card" under "Jobs", and
  `question_cards` its cards that wait for the owner's answers to their reading's questions, by
  project and number, see the same. `decisions` are the issues Dev
  flow opened for decisions marked for the owner on cards it merged, see "The merge check", and
  `features` its features ready for the owner's review or waiting for him, see "Reviewing a
  feature". `feature_decisions` are the decisions a card of a feature not merged nor closed marked
  for the owner in any report of its builds and fixes that succeeded, once each by what was chosen,
  that he has not answered, each one, several of one card
  several items, from the moment its report is in, while the feature is being built too, oldest
  first by `at`, when its run ended: each with the feature's and the card's number and title, the
  `run_id` and `position` answering it names, its `question`, `chosen`, `alternative`, `why` and
  `reviewer_view`, and `can_send_back`, its card's, whether the decision can be sent back yet, read
  by `FeatureStory.Read` as the feature's page reads them, so the two never disagree. One holds
  nothing up: answering early only means a send back comes early, and merging the feature confirms
  those not answered, as before; a feature ready to merge with decisions not answered is in the list
  beside them. `steps` are the owner's steps he can do now and `later` those he cannot yet, each
  with `waits`, what it waits for in words, by `OwnerSteps.Of`, the one rule the board places them
  by, see "The owner's steps" under "Cards"; by project and number.
  `count` is the own items, the cards, the stopped and refused cards, the stopped features, the
  failing projects, the decisions, the features, the cards waiting for answers, the setups, the
  features' decisions and the steps, plus one when `needs_relink`, the caller's link needing
  renewal; `later` is in no count. It is the one number: the menu's, through
  `GET /devflow/api/attention`; Home's, through `GET /devflow/api/display`, its `needs.count`; and, by project, `WaitingList.CountOf`, the board's
  Needs you and the Projects page's `needs_you`. A project is
  `stale` when its last success was more than five minutes ago or it was never read, and `failing`
  when its last read failed.
- `POST /devflow/api/projects/{id}/refresh` requests the caller's project and answers `204` once it
  is read, or `202` after ten seconds if it is not, while the read goes on. Whether it failed is in
  the list. Another user's project, or none, is `404`.
The table, from `migrations/0005_waiting_items.sql`, guarded like every scoped table; the
runner's items beside it, `waiting_items`, and `projects.bot_login` were dropped by
`migrations/0090_runner_items_gone.sql`:

- `project_reads`: `project_id`, its primary key referencing `projects` with `ON DELETE CASCADE`, `user_id`,
  `last_attempt_at`, `last_success_at`, null before a read succeeds, and `last_error`, the phrase,
  null after a success.

## Telling the owner

When something new waits for the owner, or something stopped, he is told on his devices within a
couple of minutes, through the notification service, see "How a feature sends a notification" in
`notifications/README.md`, and a press opens it. What is told is the one list of what waits, the
same `WaitingStore.For` Needs you, the menu and Home read, so the notification and the page never
disagree. It runs only with `DEVFLOW_NOTIFICATIONS_KEY`, see "Settings"; without it nothing is
sent.

**The loop**, `Teller` in `src/DevFlow/Telling/`, a hosted service of its own, looks as it starts
and then every 30 seconds. It first says Dev flow's groups, `PUT
/notifications/api/source/groups`, until the service has taken them, and sends nothing before
then. It then lists the users in `poll_targets`, as the poller does, and for each reads the list as
that user and compares it with `told_items` by each item's key, the one Needs you names it by in
`/devflow?item=<key>`, and its group, since a card waiting to be merged and the same card stopped
share the key `card/<project>/<number>` and each is told:

- **New**: it is remembered with the time it was first seen.
- **Still there a minute later and not told**: it is sent, `POST
  /notifications/api/source/notifications`, then recorded as told. So what is solved within the
  minute is never told, and it is told once however often the list is read.
- **Gone**: it is forgotten, so it is told again if it comes back.
- **A user's first look**, recorded in `told_looks`, records everything already waiting as told
  without sending it, so turning this on never gives a heap.

The `id` sent is the item's key, its group and when it was first seen, `<key>#<group>@<time>`, so a
request repeated after a lost answer is one notification, and the same thing back later is a new
one. A failure, no answer in 5 seconds, no connection, a `401`, a `429` or a `5xx`, is logged once
until the service answers again; what was due stays untold and is sent at the next look, and the
rest of that look only records. A `422` or another `4xx` would be refused again, so it is logged
and recorded as told. Nothing in Dev flow waits for the loop: reading the list, the pages and the
API are as fast with the service down.

**The groups**, in `Groups.cs`, the same five `demo/data/notifications.json` says, since the
service keeps one list per source for every account; `GroupsTests` holds the two to each other:

| Group | Key | On at first | What is told in it |
| --- | --- | --- | --- |
| Something stopped | `stopped` | yes | a stopped project, the daily budget reached, a stopped card, a project that cannot run its cards, a setup whose check failed or whose run stopped |
| Ready for you | `ready` | yes | a card whose pull request waits, a feature ready or waiting, a setup run that waits |
| Needs an answer | `answer` | yes | a card's questions, a card too thin to build, the GitHub link to renew |
| Your step | `step` | yes | a step that can be done now, never one for later |
| Decisions to look at | `decision` | no | a decision's issue, and a feature's decision not answered |

Left out is what the owner stopped himself: a card, "Stopped by you", and a feature held by a run
he stopped, a review, a fix or a conflict. A setup run he stops is put back to run again, so it is
never in the list. Whether he wants a group is the service's to judge; Needs you shows it whatever
he chose.

**What it says**, `WaitingItems` in `src/DevFlow/Telling/`, for each kind in the list: the title
says what happened and to what, such as "Card stopped: <title>", "Ready to merge: <title>",
"Pull request waits: <title>", "Feature ready to merge: <title>", "Questions before starting:
<title>", "Too thin to build: <title>", "Your step: <title>", "Project stopped: <name>", "Daily
budget reached: <name>" or "Setup check failed: <name>"; the body is the project's name and, where
the list has one, the reason, "trailnotes · It reached the most turns a run may take". Each is put
on one line and cut at a word to the contract's lengths, 120 and 300 characters, with "…". The text
from GitHub or an agent is sent as plain text, and a secret is never in it, since the list holds
none. The path is the item's own, `/devflow?item=<key>`; for the link to renew, which has no page of
its own, `/devflow/projects`, where it is renewed. A new kind in the list fails
`TellingTests.Every_kind_has_its_group_its_text_and_its_address` until it has its group here.

**The tables**, from `migrations/0103_told_items.sql`, each guarded like every scoped table:

- `told_items`: `user_id`, `item_key`, `item_group`, `first_seen_at`, `notification_id`, the id it
  is sent with, and `told_at`, null until the service took it; its key is the user, the item's key
  and its group.
- `told_looks`: `user_id` and `first_looked_at`, one per user the loop has looked at.

**The port and the client.** Everything Dev flow asks the service goes through `INotifications`,
`SayGroups` and `Send`, answering accepted, refused with a status, or unavailable.
`NotificationsAdapter` is its one implementation, and the tests use a stand in for the service
behind its `HttpClient`. The adapter calls the service's own address, `DEVFLOW_NOTIFICATIONS_URL`,
with `Authorization: Bearer <DEVFLOW_NOTIFICATIONS_KEY>`, the only header carrying it, and no
`Origin`, since the source routes take a key and never a session. It follows no redirect, retries
nothing, and waits 5 seconds a call. It does so through a client generated from
`contracts/notifications/openapi.json`, as condition 1 of "How features reach each other" in
`High-level/docs/feature-contract.md` requires, by Kiota 1.38.0, a .NET local tool in
`.config/dotnet-tools.json`, into `src/DevFlow/Telling/Generated/`, which is committed; its types
never leave the adapter. After the service's source routes change, regenerate it from `devflow/`:

```sh
dotnet tool restore
dotnet kiota generate --openapi ../contracts/notifications/openapi.json --language CSharp \
  --include-path '/notifications/api/source/groups#PUT' \
  --include-path '/notifications/api/source/notifications#POST' \
  --class-name NotificationsClient --namespace-name DevFlow.Telling.Generated \
  --exclude-backward-compatible --clean-output --output src/DevFlow/Telling/Generated
```

`NotificationsClientTests` runs the same and fails while the committed client differs.

**In the fake mode** two addresses let a browser test tell without waiting, each for the caller
alone and `404` without the key: `POST /devflow/api/fake/look`, a look at the caller now, answered
once it is done, and `POST /devflow/api/fake/told-age` `{"minutes": n}`, which makes what the
caller's looks saw `n` minutes older, so the next look tells what is due.

## Cards

A project's settings, and the cards each read of it picks. Why they are built so is "Cards" in
`docs/devflow-architecture.md`. It is `ProjectSettings.cs`, `TrustedAccounts.cs` and
`ProjectEndpoints.cs` in `src/DevFlow/Projects/`, and `CardPicker`, `CardStore` and `CardEndpoints`
in `src/DevFlow/Cards/`.

### Settings

Twenty-six, and only the twenty-six something reads or will read, with the preset they match, see "Presets" below:

| Setting | Default | What it does |
|---|---|---|
| `pickup_label` | `devflow` | An open issue carrying it is a card |
| `hold_label` | `devflow-hold` | A card carrying it is held |
| `attention_label` | `devflow-attention` | The label of the issue Dev flow opens for a decision marked for the owner on a card it merged, see "The merge check"; part 3's "Stops" marks a stopped card with it too |
| `review_label` | `devflow-review` | A card carrying it, or every card of a feature whose parent carries it, is marked for the owner's review, which `sometimes` waits for when `wait_when_marked` is ticked |
| `owner_task_label` | `owner-task` | An open issue carrying it, whoever put it on, is a step only the owner can do, `owner_step`: never built or handed out, holding back only what is blocked by it, and never holding its feature back, see "Cards" below. Outside every preset; "Your steps label" on the settings page |
| `waits_for_owner` | `always` | `never`, `sometimes` or `always`: with `never` the merge check merges an approved card when every condition holds; with `sometimes` it does too, unless a ticked condition below holds; with `always` it waits for the owner, "This project waits for you on every pull request", see "The merge check" |
| `wait_when_marked` | ticked | On `sometimes`, a card marked for the owner's review waits |
| `wait_when_paths` | ticked | On `sometimes`, a change touching a path on `wait_paths` waits |
| `wait_when_decision` | ticked | On `sometimes`, a card whose agent marked a decision for the owner in any build's or fix's report waits |
| `wait_paths` | none | The paths the owner wants to see, glob patterns, see "Paths" below |
| `trusted_logins` | the owner's linked login alone | The GitHub logins whose cards, edits and comments are instructions, see "Trusted accounts" below |
| `model_reading` | `opus` | The model the reading job runs on, see "Reading a card" under "Jobs" |
| `model_building` | `opus` | The model of a build, a fix, a conflict and a feature's fix, see "Jobs" |
| `model_reviewing` | `opus` | The model of a card's review and a feature's review |
| `run_minutes` | 90 | The longest a run may take, 10 to 240; the worker ends it then. A run is lost by its heartbeat, never by its time, see "A lost run" under "Jobs" |
| `check_minutes` | 30 | The longest the project's check may take, a whole number of minutes from 5 to 120: a card's check, a recheck, the recipe's check and a trial's. Until the settings step is done, the recipe's check and a trial run under the longer of it and the `check_minutes` the newest setup run that succeeded proposed, `SetupRunStore.RecipeCheckMinutes`, see "Setting up a project". Every job carries it as `limits.check_minutes` and the worker ends the check at it, see step 7 of "A build job" under "The worker"; a check, a recheck and a trial run nothing else, so it is their run's `run_minutes` too. The settings page shows it beside the other limits as "Longest check, minutes", with "5 to 120". The route refuses a value out of range with 422 naming it, and a request that leaves it out with 400. Outside every preset |
| `run_turns` | 200 | The most turns a run may take, 20 to 1000, which Claude Code enforces |
| `run_budget_usd` | 25 | The most a run may cost, a whole number of US dollars from 1 to 100, which Claude Code enforces as `--max-budget-usd`, overshooting by about a turn; on the subscription it is Claude Code's estimate. Reached, the run fails in the card, "it reached its budget of <n> USD". The route takes any number and refuses one with a fraction with 422 naming it, as it does one out of range. Outside every preset |
| `fix_rounds_card` | 3 | The fix rounds a card's reviews may start, 0 to 10; a `changes` verdict after them stops the card, see "Fixing" |
| `fix_rounds_feature` | 3 | The fix rounds a whole feature's reviews may start, 0 to 10; a `changes` verdict after them has it wait for the owner, see "Fixing a feature" |
| `runs_on` | `subscription` | What the project's runs log in with: `subscription`, the Claude login's token, waiting at its usage limit; `subscription_then_api_key`, the subscription, then the user's API key while their subscription is at its limit; or `api_key`, the API key alone, billed to his Anthropic account, see "The API key". The settings page's "Usage" card offers it as "Runs on", "Your subscription, waiting at its limit", "Your subscription, then the API key at its limit" and "The API key only", the last two disabled with "Give an API key on the Projects page first" while none is given. The route refuses anything else with 422 naming it, and either of the last two while no key is given with 422 naming it, "Give an API key on the Projects page first", checked under a share lock on the key's row so a removal cannot pass it. Outside every preset |
| `api_daily_usd` | null | The project's daily cap on the API key, whole US dollars from 1 to 1000, required when `runs_on` is not `subscription` and null when it is, else 422 naming it; left out, it is null, which a project on the key is refused. Counted from the `cost_usd` of its runs on the key that finished today in the user's zone, see "The daily cap" under "The API key". The settings page's "Usage" card shows it on either way of running on the key, as "API key spend a day, USD", mono, proposing 20, with "1 to 1000. Counted from Claude Code's estimate of each run. When reached, nothing new starts on the key until midnight." Outside every preset |
| `daily_token_budget` | null, off | The tokens the project's runs may use in a day, in the user's time zone, a whole number of millions from 1 to 10 000, which the settings page takes in millions; reached, the project starts nothing new until midnight there, see "The daily budget" under "Stops". The route refuses anything but null or such a number with 422 naming it, and a request that leaves it out, rather than reading that as off, with 400 |
| `questions` | true | Questions before starting: on, a card its reading found questions in is `needs_answers` and waits for the owner's answers under "Questions before starting" on "Needs you"; off, it is built on the reader's recommendations, which the app posts on it. See "Reading a card" under "Jobs" |
| `agents_change_ci` | false | Agents may change CI: whether agents may push changes to the project's `.github/workflows/`, which also needs its installation to have granted the app `workflows: write`; the settings routes answer whether it has as `ci_grant`, below. Read when a job is handed out, into its `ci_changes`, see "Jobs": on and granted, the run's push key asks for `workflows: write`; otherwise the worker pushes no change to a workflow. A pull request changing anything under `.github/` waits for the owner whatever it says, see "The merge check". `migrations/0073_agents_change_ci.sql` made it false for every project there was. The route refuses anything but true or false with 422 naming it, and a request that leaves it out with 400, rather than reading that as off. Outside every preset |
| `rerun_failed_ci` | true | Run failed CI again once: whether CI that failed on the head of a card's or a feature's pull request is run again once before it waits for the owner, which also needs its installation to have granted the app `actions: write`; the settings routes answer whether it has as `actions_grant`, below. Read with the run settings, `RunSettings.RerunFailedCi`, see "Failed CI is run again once". `migrations/0085_ci_reruns.sql` made it true for every project there was. The route refuses anything but true or false with 422 naming it, and a request that leaves it out with 400, rather than reading that as either. Outside every preset |

A label is written, at most 50 characters, GitHub's limit, with no space at either end, no comma,
since GitHub's list of issues by label takes a comma separated list, and no control character; and
the four are different names whatever their case, as GitHub's label names are. The three
conditions are read only on `sometimes`, where at least one is ticked, since `sometimes` with none
would wait for nothing. A model is `opus`, `sonnet` or `haiku`, exactly: Claude Code's aliases,
which follow the newest model of each family, so a new model needs no change here, where a pinned
model id would need a release for each. `RunSettings` in `src/DevFlow/Projects/` holds the values
and the ranges.

**A changed setting takes effect at the next decision.** Each job carries the model and the limits
read when it was handed out, and its run keeps them while it runs, so a run under way is never
shortened or moved to another model; the next job, the next verdict and a feature's next readiness
read the settings fresh. The search for lost runs reads no setting: a run is lost by its heartbeat,
see "A lost run" under "Jobs". The page's "Round n of m" lines count against
the setting as it is now.

**Presets.** Three shortcuts, never stored: a project's preset is the one its settings match, which
`Presets.Of` in `src/DevFlow/Projects/Presets.cs` answers, and the settings page works out the same
way from the form as it is typed. Each covers three settings, `questions`, `waits_for_owner` and the
three conditions of `sometimes`, and nothing else: labels, trusted accounts, paths, models,
limits, the daily budget, "Agents may change CI" and "Run failed CI again once" are outside every preset and never change
which one matches. Turning agents loose on CI is a choice of its own, never a side effect of
picking a preset.

| Preset | `preset` | `questions` | `waits_for_owner` |
|---|---|---|---|
| Fully automatic | `fully_automatic` | off | `never` |
| Guided | `guided` | off | `sometimes`, all three conditions ticked |
| Only I merge | `only_i_merge` | on | `always` |

On `never` and `always` the conditions are not read and do not count for matching; any other
combination is `custom`. A new project starts as "Only I merge", and
`migrations/0041_presets.sql` made every project there was the same. Choosing a preset on the settings page
fills in what it covers and leaves every other field as typed, Guided ticking all three
conditions and the other two leaving them as they are; it is saved with "Save" like any change. Why
presets are not stored is "Projects" in `docs/devflow-architecture.md`.

**Paths.** `wait_paths` is a list of glob patterns, as `Microsoft.Extensions.FileSystemGlobbing`'s
`Matcher` reads them, each from the repository's top: `*` within one folder, so `*.sql` is a file
at the top and `**/*.sql` one anywhere; `**` across folders, as in `src/auth/**`; and a pattern
ending in `/` meaning everything under that folder, as `migrations/` does. A path is matched
whatever its case. A change under `.github/` or `.devflow/`, or under a path the project lists in
`check_paths` in its `.devflow/project.json`, needs no pattern: it waits on every setting, whatever
the list holds, see "The merge check". There is no negation. A pattern is written, at most 200 characters, with no space at
either end and no control character, does not start with `!` or `/`, separates folders with `/`,
never `\`, and holds no empty, `.` or `..` folder; the list holds at most 100, and a pattern given
twice is kept once, in its first place. `PathPatterns` in `src/DevFlow/Merging/` holds the rules and
the matching.

**Trusted accounts.** `trusted_logins` lists the GitHub logins whose words count: who may write a
card or a feature's parent, who may edit their body or title, and whose comment is input, wherever
one is read, sending a card back, running a stopped card again, fixing a card, and fixing and
sending back a feature; and the merge check reads it, see "The merge check". Everywhere else is
data. A trusted account gives instructions and never makes Dev flow act as it: Dev flow acts on
GitHub as the owner only with his linked token. Logins are compared whatever their case, as
GitHub's are. The owner's linked login is always on the list and is not stored: it is added whenever
the list is read, so a relinked account is trusted under its new login at once and the old one is
not; without a link nobody is known to be him, and nothing is trusted. A login is 1 to 39 ASCII
letters, digits and single hyphens, with no hyphen at either end, GitHub's rule. Who changes a label
is read by the list too, see "Cards" below.

- `GET /devflow/api/projects/{id}/settings` answers the twenty-six, `preset`, `ci_grant` and `actions_grant`,
  `{"pickup_label", "hold_label", "attention_label", "review_label", "owner_task_label", "waits_for_owner",
  "wait_when_marked", "wait_when_paths", "wait_when_decision", "wait_paths", "trusted_logins",
  "model_reading", "model_building", "model_reviewing", "run_minutes", "run_turns",
  "run_budget_usd", "fix_rounds_card", "fix_rounds_feature", "questions", "daily_token_budget", "runs_on",
  "api_daily_usd", "agents_change_ci", "check_minutes", "rerun_failed_ci"}`, the three conditions, `questions`, `agents_change_ci` and `rerun_failed_ci` booleans, `wait_paths` a list of
  patterns in their order, `trusted_logins` a list of `{"login", "mine"}`, the caller's linked login
  first with `mine` true, then the others in the order they were given, the six limits whole
  numbers, `daily_token_budget` a number of tokens or null, `api_daily_usd` whole US dollars or null, and `preset` one of `fully_automatic`, `guided`, `only_i_merge` and `custom`, computed
  and never stored. `ci_grant` is whether the project's installation has granted the app
  `workflows: write`, which `agents_change_ci` needs: `granted`, `not_granted` for `read`, nothing,
  or an installation the code host does not have, or `unread` when it did not answer. It is read
  through `ICodeHost.WorkflowsGranted` each time the settings are answered, as the app, which keeps
  GitHub's answer for five minutes, and never stored. `actions_grant` is whether it has granted the
  app `actions: write`, which `rerun_failed_ci` needs, in the same three words, `not_granted` for
  `read`, nothing or no such installation, read the same way through `ICodeHost.ActionsGranted` by
  `CiGrant.ReadActions`, and never stored. Another user's project, or none, is `404`.
- `PUT /devflow/api/projects/{id}/settings` takes all twenty-six, `trusted_logins` as a list of logins,
  and answers them as saved, with the preset they match and `ci_grant` and `actions_grant` read as
  above. A `preset`, `ci_grant` or `actions_grant` sent with them is not read. `agents_change_ci`
  and `rerun_failed_ci` left out are each `400`, as
  `daily_token_budget` is, so a client that does not know it cannot switch it off by saving, and
  so is `owner_task_label`, so one cannot put its default back, and `check_minutes`, for the same reason. One that breaks a rule, or is missing, is `422`, a validation problem
  whose `errors` names each field, and nothing changes: a label that is another's whatever its case,
  named on the later of the two, `sometimes` with no condition ticked, under `waits_for_owner`, a
  pattern that breaks a rule, under `wait_paths` with the first one named, a model outside the three
  or a limit outside its range, each under its own name, `trusted_logins` without
  the caller's linked login, whatever its case, or with a login that is not GitHub's shape, among
  them. A login given twice whatever its case is kept once, in its first spelling, and the caller's
  own is never stored. Another user's project, or none, is `404`. From another origin, `403`.

The table, from `migrations/0010_project_settings.sql`, guarded like every scoped table:
`project_settings`, `project_id`, its primary key, and `user_id`, referencing `projects` with
`ON DELETE CASCADE` and `ON UPDATE CASCADE`, and the four columns with their defaults and checks;
`trusted_logins`, a `text[]` of the others, empty by default and never holding a null, from
`migrations/0035_trusted_logins.sql`, whose login rules are the route's; and from
`migrations/0036_sometimes.sql`, `waits_for_owner` taking `sometimes`, with a check that it has a
condition ticked, `wait_when_marked`, `wait_when_paths` and `wait_when_decision`, `boolean`, true by
default, `review_label`, `text`, `devflow-review` by default, held to the other labels' checks and
different from each whatever the case, and `wait_paths`, a `text[]`, empty by default and never
holding a null, whose pattern rules are the route's. The migration gives a project that already
named a label `devflow-review` the review label `devflow-review-1`. From
`migrations/0037_models_and_limits.sql`, the three models, `text`, `opus` by default, checked to be
one of the three, and the four limits, `int`, with the defaults and ranges above as checks; the
migration also raises the checks on the rounds a card, a feature and a run record from 3 to 10, and
gives each run its `run_minutes`, see "Jobs". From `migrations/0040_questions.sql`, `questions`,
`boolean`, true by default, which makes it true for every project there was. From
`migrations/0041_presets.sql`, `waits_for_owner` is `always` by default, and every project there
was was set to `questions` true and `always`, "Only I merge", its three conditions kept; the
policy is forced, so the migration lifts it for that one update and forces it again. From
`migrations/0058_spend_per_run.sql`, `run_budget_usd`, `int`, 25 by default, which gave every
project there was the 25 every job carried before, checked to be from 1 to 100. From
`migrations/0079_owner_task_label.sql`, `owner_task_label`, `text`, `owner-task` by default, held
to the other labels' checks and different from each whatever the case; the migration gives a
project that already named a label `owner-task` the owner step label `owner-task-1`. From
`migrations/0087_check_minutes.sql`, `check_minutes`, `int`, 30 by default, the limit every check
had before, checked to be from 5 to 120; the migration also lowers the check on `runs.run_minutes`
from 10 to 5, since a check, a recheck and a trial record the check's minutes as their run's. A
trigger on `projects`
makes a project's row when the project is made, running as the caller, and the migration made one
for every project before it.

### Schedules

A project runs always, the default, or by schedule: inside any of its windows that is on, and with
none on, never. Outside, nothing new of it starts but what "Run now anyway" covers, see
"Schedules" and "Run now anyway" under "Jobs". Every window is
wall clock in its user's time zone, one per user. It is `src/DevFlow/Schedules/`, `ScheduleRules`,
`Schedule`, `ScheduleStore` and `ScheduleEndpoints`, and `DevFlowTime` in `src/DevFlow/`, the one
place a zone is read; why the zone is the user's and why a window is wall clock is "Projects" in
`docs/devflow-architecture.md`.

The mode is `project_settings.runs_by`, `always` or `schedule`, and the windows are
`project_schedules`, `(project_id, user_id, id, name, days, from_time, to_time, active, position)`,
guarded like every scoped table, a name unique in its project whatever its case. The zone is
`user_settings`, `(user_id, time_zone)`, guarded the same way, a user without a row in
`Europe/Stockholm`. Neither is one of the twenty-six settings: each saves at once through its own
route, never through the settings page's "Save".

**The rules**, which the route checks and the table's checks repeat:

- `runs_by` is `always` or `schedule`.
- `schedules` is a list, empty for none, of at most 20 windows.
- A window's `name` is 1 to 60 characters once trimmed, and unique in the project whatever its case.
- `days` is a non-empty set of `mon`, `tue`, `wed`, `thu`, `fri`, `sat` and `sun`, kept once each in
  the week's order.
- `from` and `to` are `HH:MM` in 24 hours, and different. A `to` earlier than `from` crosses
  midnight, and the window belongs to the day it starts: Friday 22:00 to 06:00 runs on Saturday at
  05:59 and not on Saturday at 22:00.
- `active` is true or false.
- An `id` is given at most once; a window without one gets a new one, and one with an id keeps it.

Times are wall clock in the zone, by `DevFlowTime.At`: a start a change of clocks skips starts at the
first instant after it, so in Stockholm a 02:30 start on the day summer time starts is at 03:00, and
a start it repeats is the first, so on the day it ends 02:30 is the first 02:30. An end is read the
same way.

**Inside or outside**, `Schedule.At`: "always" is always inside. "By schedule" is inside when now is
in any window that is on, from its start to its end, the end not in it. Windows that meet or overlap
run on as one, so `running_until` is when the last of them ends. The next start is that of a window
that is on, after the one it is inside ends when it is inside one, looked for over the next 8 days,
or none.

**The routes**, under the `Api` policy and the origin check, through the door as the caller:

- `GET /devflow/api/projects/{id}/schedules` answers
  `{"runs_by", "time_zone", "schedules": [{"id", "name", "days", "from", "to", "active"}], "next_start": time|null, "running_until": time|null}`,
  the windows in their order, `next_start` null with none on and for a project that runs always,
  `running_until` set only by schedule inside a window that is on; both instants carry the zone's
  own offset. `404` for a project the caller does not have.
- `PUT /devflow/api/projects/{id}/schedules` with `{"runs_by", "schedules": [...]}`, each window as
  above with an optional `id`, replaces the mode and the list in one transaction and answers `200`
  with what it left, as the `GET` does. It takes the project's row `FOR NO KEY UPDATE` first, which
  the dispatcher's `FOR SHARE` waits for, so once it answers no job is handed out by the schedules it
  replaced. In order: `404` for a project the caller does not have; `422` naming each field that
  breaks a rule, `runs_by`, `schedules` or `schedules[i].<field>`, and nothing is saved.
- `GET /devflow/api/time-zone` answers `{"time_zone"}`, `Europe/Stockholm` until the caller sets
  another.
- `PUT /devflow/api/time-zone` with `{"time_zone"}` takes an IANA id: `UTC`, or an area and a place
  joined by `/`, of letters, digits, `_`, `+` and `-`, at most 64 characters, that .NET's own
  `TimeZoneInfo.FindSystemTimeZoneById` finds. The shape is checked first, so a Windows id such as
  `W. Europe Standard Time`, which .NET would convert, and a path, which on Linux it would look for
  as a file, are refused without being asked about. `200` with the zone as saved; `422` naming
  `time_zone` otherwise. It is every project's of the caller at once, their schedules and their
  days.

The zone needs the IANA database where Dev flow runs: `mcr.microsoft.com/dotnet/aspnet:10.0`, the
image's final stage, has `tzdata`, so `devflow/Dockerfile` adds nothing for it.

### Cards

Each read of a project, `ProjectReader.Read`, picks its cards after its waiting items, see "Reading
a project" under "What waits", and stores both in one transaction:

- `ICodeHost.LabelledIssues` lists the open issues carrying `pickup_label`; a pull request among them
  is never a card.
- A card no trusted account wrote, or any card while the owner has no link, is `ignored`;
  otherwise `ICodeHost.Edits` reads who edited its body and title, and one a login off the list
  edited is `ignored`. Then `ICodeHost.LabelEvents` reads its timeline, and `LabelActors.Judge`
  reads its labels by who changed them: a labelled issue, a card on its own or a feature's parent,
  whose `pickup_label` no trusted account put on is `ignored`. A card carrying `hold_label`, whoever
  put it on, is `held`, and so is one whose `hold_label` a trusted account put on and only someone
  untrusted took off since. A card of a feature reads its timeline only when no hold on it or its feature
  decided first. Otherwise `ICodeHost.BlockedBy` reads what it is blocked by, and it is `queued`,
  waiting for what of that is still open.
- Before the hold label, a card carrying `owner_task_label`, whoever put it on and whatever its
  case, on its own or a card of a feature, is the owner's step, `owner_step`. It is never `queued`:
  it is not in `CardStore.Queue`, no job is made for it, no reading job reads it, and it holds back
  no later card of its feature, only those GitHub says it blocks, which wait for it by the
  blocked-by rule above. It still reads what it is blocked by into `waits_for`, so a step something
  still blocks is told from one nothing blocks. A card whose run is under way when the label is put
  on finishes first and is `owner_step` at the next read; a `done` card stays done. Closed, it
  leaves the cards as any closed card that has not started does. The label is not read on a
  feature's parent. When a step can be done is `Boards.OwnerSteps.Of`, one rule the board and the list of
  what needs the owner both read: when nothing blocks it, every card before it in its feature's
  order is done, an ignored one left out, and, when no card comes after it, its feature is merged.
  Any other open step comes later, with what it waits for in words, "Waits for <title>", the
  blocker's title when it is an issue of the project and the nearest card before it not done
  otherwise, or "Can start when the feature is merged". A step on its own, or under an issue Dev
  flow holds no feature for, waits only for its blockers; an issue under a feature that is no card
  of it, as a step is once its feature merged and its parent closed, which takes its card off the
  list, waits for the feature to be merged. A step is still read from `project_issues` after its
  feature is merged, until its issue is closed. Why it counts from anyone is "Cards" in `docs/devflow-architecture.md`. A timeline that cannot be read fails the read, as any
  other read does.
- **A step's text.** A card in `owner_step` keeps what its issue says, `step_text`, its first
  20,000 characters, `CardStore.StepText`, written at each read and set to null when the card is
  no longer a step, a run under way or done among them, so a card's own text is never in it; and
  beside it who wrote it, `step_writers`, its author and then each account that edited it, oldest
  edit first, `PickedRecord.Writers`. Its page shows the text only while every one of them is a
  trusted account of the project when the page asks, judged as a card's are, see "Your step"
  under "What waits". A step that is an issue and no card, one carrying only `owner_task_label`,
  keeps no text, and its page links to its issue.
- Its priority is `high` with the label `priority: high`, `low` with `priority: low`, and `none`
  otherwise.
- `CardStore.Store` merges them into the project's cards: a new card is inserted, one that has not
  started is updated, one that has started keeps its state unless it is now ignored, and one no
  longer listed is deleted, unless its run is under way, when it is marked `unlabelled`, or it is
  `done` with a pull request, when it is kept, since its pull request's `Closes` line closed its
  issue as it merged and the card is its story, or the owner dropped it, see "Stopped by you"
  under "Stops". A card or feature whose row a worker, a review, a merge, a stop or the owner
  changed while the read stored is left whole, its state, reason, title, place and record, for the
  next read, a minute later or on the next refresh; the read still succeeds, and the cards it wrote
  beside a card left in its feature are numbered around the place that card keeps. Why it is a
  version check and not a lock is "Features and their cards" in `docs/devflow-architecture.md`.
- A card that has not started, `queued`, `needs_answers` or `refused`, that a trusted account edits
  or comments on after it was read is read again before it is handed out, and one waiting for the
  owner is queued for it; once it has started nothing reads it again. See "It is read again" under
  "Reading a card" in "Jobs".

The reasons, as stored and shown: "Dev flow does not know your GitHub login: link GitHub on the
Projects page", "<login> is not a trusted account of this project", "Edited by <login>, who is not a
trusted account of this project", "The pick-up label <pick-up label> was added by <login>, who is not
a trusted account of this project", naming who put it on last, or "The pick-up label <pick-up label>
was not added by a trusted account of this project" when its timeline does not say, "Held by the
label <hold label>", "Held by the label <hold label>, taken off by <login>, who is not a trusted
account of this project", "Your step, by the label <owner step label>", with ", waits for #12" while
something still blocks it, and "Waits for #12", "Waits for
#12 and #14" or "Waits for owner/name#3"; null when a card is queued with nothing to wait for.

`CardStore.Queue(projectId)` answers the numbers of the queued cards with nothing to wait for, in
the order they are handed out: high, none, low, each oldest first.

- `GET /devflow/api/projects/{id}/cards` answers `{"features": [...], "cards": [...]}`: the features,
  see "Features" below, and every card on its own as last read, newest change first: `number`,
  `title`, `web_url`, `state`, `reason`, `waits_for`, `priority` and `changed_at`. A feature's cards
  are listed in it and not among `cards`. It reads what is stored, never GitHub. Another user's
  project, or none, is `404`.

The table, from `migrations/0011_cards.sql`, guarded like every scoped table: `cards`, `id`,
`project_id` and `user_id` referencing `projects` as `project_settings` does, `number`, unique per
project, `title`, `web_url`, `state`, one of `queued`, `reading`, `needs_answers`, `building`, `checking`, `reviewing`, `fixing`,
`waiting_for_owner`, `done`, `stopped`, `refused`, `held`, `ignored` and, from
`migrations/0079_owner_task_label.sql`, `owner_step`, `needs_answers` and `refused` the owner's
turn: one waits for his answers to its reading's questions, "Waits for your answers to its
questions", and the other, read as too thin to build, for his edit or comment, see "Reading a card"
under "Jobs", `reason`, `waits_for`, a `text[]`,
`priority`, `issue_created_at`, the record of what was picked, `picked_body_sha256`, `picked_title`
and `picked_edit`, null for a card never picked, `unlabelled`, `changed_at`, when its state, reason or
what it waits for last changed, and `read_at`. `migrations/0012_runs.sql` adds `picked_body`, the body
as it was picked, which a job's brief quotes; null for a card never picked and for one picked
before the column, until its next read, and such a card is not handed out.
`migrations/0014_card_pull_requests.sql` adds `pull_request_number` and `pull_request_url`, the
card's pull request, both or neither, see "The pull request Dev flow opens".
`migrations/0024_features.sql` adds `feature_id` and `position`, see "Features" below.
`migrations/0096_step_text.sql` adds `step_text`, at most 20,000 characters, and `step_writers`, a
`text[]`, both null or neither, for a card in `owner_step` alone, see "A step's text" above.
`migrations/0097_merged_at.sql` adds `merged_at`, when the card landed, set only as it becomes
`done` by its merge, and the same column on `features`, set only as it becomes `merged`; Home's
`recent` and `week` count by them, see `GET /devflow/api/display` under "What it serves".

**Every issue of a project.** The cards are only the labelled issues, and the board needs every
issue, to show a Backlog and a Done that miss nothing, so each read also lists, as the app, every
open issue of the project and every one closed in the last 14 days, labelled or not:
`ICodeHost.OpenIssues` and `ICodeHost.RecentlyClosedIssues`, with `since` the start of the day 14
days before today in the user's zone, as every day Dev flow counts, see "Days are counted in one
zone" in `docs/devflow-architecture.md`. For each open issue carrying `owner_task_label`, whatever its case
and whether or not it carries `pickup_label`, `ICodeHost.BlockedBy` reads what it is blocked by, so
the board can tell a step something still blocks from one nothing blocks; no other issue's blockers
are read, and a card's stay in `cards.waits_for`. `ProjectIssues.Store` replaces the project's rows
in the transaction that stores its cards, so the two always describe the same read, and an issue no
longer open nor recent is gone. A list or a blocked-by read that fails fails the read, as any read
does. The table, from `migrations/0080_project_issues.sql`, guarded like every scoped table and
following its project as `cards` does: `project_issues`, `project_id`, `user_id`, `number`, its
primary key with the project, `title` and `web_url`, data shown as text as a card's are, `open`,
`closed_at`, null exactly while it is open, `parent_number`, the issue it is a sub-issue of or null,
`sub_issues`, how many it has, `labels` and `assignees`, both `text[]`, `waits_for`, an `int[]` of
the open issues of this repository a step is blocked by, empty for every other issue, and
`read_at`. A blocker in another repository is not kept there, since its number alone would name an
issue of this one. The board's route reads it, see "The board".

### Features

A feature is an open issue carrying `pickup_label` that has at least one sub-issue, and its cards
are its direct sub-issues in the same repository. Why it is built so is "Features and their cards"
in `docs/devflow-architecture.md`. Each read picks features beside cards, in `CardPicker`, and
stores them in the same transaction, in `CardStore`:

- `ICodeHost.SubIssues` reads each labelled issue's sub-issues, as the app, a hundred a page,
  `GET /repos/{owner}/{repo}/issues/{number}/sub_issues`; one that cannot be read makes the read
  unavailable, as any read does. A labelled issue with none is a card as above.
- The parent is checked as a card is, by everything but what blocks it: not linked, another
  author, another editor or a pick-up label no trusted account put on is `ignored`, with the card's
  reasons, and the hold label, on it or taken off only by someone untrusted, is `held`, with the
  card's reasons. Otherwise `queued`, with its record of what was picked, as a card's.
- Each direct sub-issue in this repository, a pull request left out, is a card of the feature, at
  `position` 1, 2, 3 in GitHub's sub-issue order, and is checked by the card rules with no pick-up
  label of its own, its own hold label read as a card's. With the parent `ignored`, every one is `ignored`, "Its feature, #<parent>, is not
  picked", read no further; with the parent `held`, every one the owner's is `held`, "The feature is
  held by the label <hold label>". Its priority is the feature's; its own priority label is not read.
  A sub-issue carrying the pick-up label too is still one card, of its feature.
- A closed sub-issue is a card only when it has started, since Dev flow built it; it stays where
  its run put it. Any other closed one is left out.
- A sub-issue in another repository is not stored, since a card is a number in the project's
  repository; while the feature is queued its reason names them, "Only a feature's direct
  sub-issues in this repository are its cards: owner/name#5 is not one". A sub-issue of a
  sub-issue, known when the sub-issue in the middle carries the label, is `ignored` on its own with
  "Only a feature's direct sub-issues in this repository are its cards".
- A labelled issue that has started as a card on its own stays one when sub-issues are added: it
  is no feature, and they are `ignored` on their own, "Its parent, #<n>, is being built as a card".
- Taking the label off the parent removes the cards of it that have not started; one under way is
  marked `unlabelled` and finishes, as a card's own label does. The feature is marked `unlabelled`
  while any card refers to it, and is deleted once none does.
- A feature's cards are handed out one at a time, in position order, on the feature's branch, see
  "Jobs"; `CardStore.Queue` lists only cards on their own.

The route above answers each feature as `number`, `title`, `web_url`, `state`, `reason`,
`priority`, `changed_at` and `cards`, its cards in position order, each as a card on its own is;
features in the order their cards would be taken, by the parent's priority and then the oldest.

The table, from `migrations/0024_features.sql`, guarded like every scoped table: `features`, `id`,
`project_id` and `user_id` referencing `projects` as `cards` does, `number`, unique per project,
`title`, `web_url`, `state`, one of `queued`, `building`, `bringing_in`, `resolving`, `reviewing`,
`fixing`, `waiting_for_owner`, `ready`, `merged`, `closed`, `held` and `ignored`, of which picking
sets only `queued`, `held` and `ignored` and the later slices of part 4 the others, `reason`,
`priority`, `issue_created_at`, the record of what was picked, `picked_body_sha256`, `picked_title`,
`picked_edit` and `picked_body`, null for a feature never picked, `unlabelled`, and, null until the
later slices set them, `branch`, `branch_base_commit`, `brought_in_commit` and
`pull_request_number`, with `pull_request_url` beside it from `migrations/0027_feature_page.sql`,
both or neither, and `bring_in_failed_at` from `migrations/0029_feature_end.sql`, see "The end of
a feature", and `ci_passed_commit` and `outcome_told_at` from `migrations/0034_feature_merge.sql`,
see "Merging a feature"; `fix_round`, 0 to 3, 0 until then; `changed_at`, when its state or reason
last changed, and `read_at`. `merged` and `closed` are set by a read that finds the feature's pull
request merged or closed, see "Merging a feature". On `cards`, `feature_id` refers to a feature of the same project, null
for a card on its own, and `position`, from 1, is set exactly when `feature_id` is, unique per
feature at the end of each transaction.

## The board

A project's board: its features and cards in five columns, with every issue the last read stored,
and what each card and lane offers. Why it is built so is "The board" under "Cards" in
`docs/devflow-architecture.md`, and its design is `docs/board/`. It is `BoardEntry`, `BoardPlace`,
`BoardLanes`, `BoardActions`, `BoardStore` and `BoardEndpoints` in `src/DevFlow/Boards/`.

- `GET /devflow/api/projects/{id}/board`, under the `Api` policy, answers
  `{"columns": [{"key", "count"}], "lanes": [...]}`. It reads what is stored, the cards and
  features of "Cards" above and `project_issues`, never GitHub. Another user's project, or none,
  is `404`. The column keys are `backlog`, `queued`, `in_progress`, `needs_you` and `done`, in that
  order, and a column's `count` counts its cards across every lane, collapsed ones and each
  feature's whole feature included, but Needs you's, which is the project's number in the list of
  what needs the owner, `WaitingList.CountOf`, its features' decisions among it, so the board says
  what the menu and the list say. The page's summary line counts the lanes' cards, and says that
  number for those that need him.
- A lane is `{"kind", "number", "title", "web_url", "state", "progress", "collapsed", "merged_on", "actions", "cards"}`:
  `kind` is `feature` or `own`; for `own`, `number`, `web_url`, `state` and `progress` are null
  and `title` is "On their own". `state` is a feature's stored state, which the page says in the
  words of a feature's page, and `not_started` for an unlabelled issue with sub-issues. `progress`
  is `{"merged", "total"}`, a labelled feature's cards done of all of them, null otherwise.
  `merged_on` is the day a finished feature merged, its `changed_at`, said in the user's zone as
  "2 Dec", for the line it is folded to, and null for every other lane.
- A card is `{"number", "title", "web_url", "card", "whole_feature", "column", "line", "tags", "actions", "merge"}`.
  `card` is true when Dev flow holds a card for it, which has a card's page, and false for an issue
  that is no card, which the page links to on GitHub instead, and for the whole feature.
  `whole_feature` is true only for the card of a feature's last job, see "The whole feature"
  below. `merge`
  is `{"head_commit", "pull_request_number", "base", "decisions"}`, only while Merge is offered for
  the card, by `CardMergeOffers`, see "The merge check", and null otherwise: the commit everything
  that must pass held on, CI among it, `cards.mergeable_commit`, and the branch the pull request of
  its newest build or fix that succeeded merges into, as "Needs you" offers its merge, the pull request's number, and how many decisions marked for the owner
  merging confirms, counted by `DecisionStore.ForOwnerSql` as the merge records them.

**Columns, lines and tags**, `BoardPlace.Of`. A card is placed by its state, an issue that is no
card by whether it is open and its labels:

| What | Column | Line | Tags |
|---|---|---|---|
| Open issue, no card | Backlog | "Not started" | |
| `ignored` | Backlog | its reason | Ignored |
| `queued` | Queued | "Queued", or its reason, such as "Waits for #12" | |
| `held` | Queued | "Held" | Held |
| `reading` | In progress | "Being read" | |
| `building`, `checking` | In progress | "Building", "Checking" | |
| `reviewing` | In progress | "Review, round n of m" after fix round n, "Review" before any | |
| `fixing` | In progress | "Fixing, round n of m", or "Fixing your comment" | |
| `waiting_for_owner` while Dev flow works on it: its merge check due, its recheck to come or running, or its conflict an agent's | In progress | its reason, or "Approved; Dev flow checks whether it may merge it" with none | |
| `waiting_for_owner`, otherwise | Needs you | its reason, or "Approved. Waits for your merge" with none | |
| `needs_answers` | Needs you | "Waits for your answers" | |
| `refused` | Needs you | "Too thin to build: edit or comment on it" | |
| `stopped` | Needs you | its reason | |
| `owner_step`, or an open issue, no card, with `owner_task_label`, that cannot be done yet by `OwnerSteps.Of` | Queued | what it waits for, "Waits for <title>" or "Can start when the feature is merged" | Your step |
| the same that can be done now | Needs you | "Nothing blocks it" | Your step |
| `done` | Done | "Merged · 1 Dec", the day of its `changed_at` | |
| a closed issue, no card | Done | "Closed by hand · 29 Nov", the day of its `closed_at` | |

`m` is the project's fix rounds for a card. A day is said in the user's zone, see "Days are
counted in one zone" in `docs/devflow-architecture.md`. After its state's tag a card carries
"Sub-issue of #<n>" when it is on its own and its issue is a sub-issue of `<n>`, "For my review"
when it or its feature's parent carries `review_label`, and "Priority high" or "Priority low" by
its priority, an issue's read from its labels as a card's is. Labels are matched whatever their
case.

**The whole feature**, `BoardPlace.OfFeature`. Each feature's lane, labelled or `not_started`,
holds last a card for its last job, the review and landing of the whole feature: `whole_feature`
true, `card` false, its `number` the feature's, its `title` "The whole feature", its `web_url` the
parent's, no tags, no `actions` and no `merge`. "On their own" holds none. Why it is there is "The
board" in `docs/devflow-architecture.md`. It is derived from the feature's stored state, its
`reason`, `fix_round` and `next_fix_round` on each read, as every column is, and is no issue, no row
and no job: what Dev flow hands out, and in what order, is as before. It waits for the feature's
cards Dev flow builds that are not `done`, by `position`, which every card but the owner's step is,
since a feature is reviewed and landed without his steps, see "The end of a feature":

| Feature | Column | Line |
|---|---|---|
| `not_started` or `ignored` | Backlog | "Waits for its cards" |
| `queued`, `held` or `building`, with a card left | Queued | "Waits for #12 and #13", the cards left in their order |
| `building` with none left | Queued | "Its cards are done. Next: the whole feature" |
| `queued` with none left | Queued | its reason, or "Queued" |
| `held` with none left | Queued | "Held" |
| `bringing_in`, `resolving` | In progress | "Bringing in the default branch", "Resolving a conflict" |
| `reviewing` | In progress | "Reviewing, round n of m" after fix round n, "Reviewing" before any |
| `fixing` | In progress | "Fixing, round n of m" for a review's round, "Fixing" for the owner's comment |
| `waiting_for_owner` waiting only for CI | In progress | "Waits for CI" |
| `ready` | Needs you | "Approved. Merge it from Needs you" |
| `waiting_for_owner`, otherwise | Needs you | its reason, or "Waits for you" with none |
| `merged` | Done | "Merged · 13 Dec", the day of its `changed_at` |
| `closed` | Done | "Closed" |

`m` is the project's `fix_rounds_feature`. A feature waits only for CI while its reason is "CI is
still running on its commit", "Waiting for CI to report on its commit", or that its failed jobs are
being run again, see "Reviewing a feature"; every other reason, one he stopped it with among them,
is his. A state with no row is refused, never placed by default. It counts in its column's
`count`; a lane's `progress` counts only its cards.

**Lanes**, `BoardLanes.Build`, in this order:

1. Started features, a labelled feature past `queued`, `held` and `ignored` and not merged, by when
   the first run of it or of a card of it started.
2. Features not started, newest issue first, by number: a labelled feature still `queued`, `held`
   or `ignored`, and an open issue with sub-issues that is no card and has no pick-up label, state
   `not_started`.
3. Finished features, those `merged`, newest merge first, by `changed_at`, with `collapsed: true`
   and all their cards, until 14 days after they merged, and then not at all; but one with an
   owner's step still open, his to do after the merge, has `collapsed: false` and stays until he
   closes it.
4. "On their own", always last.

A labelled feature's lane holds its cards in sub-issue order, then its sub-issues that are no card,
by number, such as one closed by hand before it was built, those in Done after the rest by when
they ended, the one that ended last first, as "On their own" has them, then the whole feature. A lane
`not_started` holds its sub-issues that are no card, by number, then the whole feature; a card
among them is on its own, tagged "Sub-issue of #<n>". "On their own" holds every other card and issue, in the order cards are handed out:
`priority: high`, then none, then `priority: low`, each oldest first by number, except its cards
and issues in Done, which come after the rest by when they ended, the one that ended last first, so the
two the page shows of a folded Done are the latest. Done holds the cards
and issues that ended in the last 14 days, outside a finished feature, which keeps all its cards.
Every other cell keeps the order above. The page shows two cards of Done and ten of another cell,
and the rest behind a button, see "A project's board".

**Actions**, `BoardActions.For`, the one rule the routes that act enforce, the board's route in
"Acting from the page" among them. A card offers, in this
order:

- `start`, an open issue on its own that is no card, without the pick-up label and not the owner's
  step;
- `back_to_backlog`, a `queued` or `held` card on its own;
- `hold`, a `queued` card, and `release`, a `held` one;
- `review` while neither its label nor its feature's parent's marks it for review, and `unreview`
  while its own label does; neither while only its feature's does;
- `priority`, a card or issue on its own;
- `merge`, a card Merge is offered for, with its `merge` above, and `send_back`, a card that waits
  for the owner;
- `done`, the owner's step, a card or an issue, wherever it is.

Nothing in Done, and a card that has started, by `CardStore.Started`, offers only `review` or
`unreview`, and `merge` and `send_back` where they apply. A card of a feature never offers `start`,
`back_to_backlog` or `priority` on its own. A lane offers `start` when it is `not_started`;
`back_to_backlog` when it is a labelled feature none of whose cards started; `hold` when `queued`
and `release` when `held`; and `review` or `unreview` by its parent's label. A feature merged or
closed offers nothing, and "On their own" nothing. The whole feature offers nothing, wherever it is.

## Acting from the page

From the waiting list the owner merges a card's or a feature's pull request or sends it back with a
comment, and GitHub records both as done by him, since both are made with his own linked account's
token, from `UserTokens.For`, and never as the app. Dev flow's next read takes his comment in. The
runner's items had a merge and a send back of their own, `/devflow/api/waiting/{id}/merge` and
`…/send-back`, which went with them. Why it is built so, and what it never does, is "Acting from the page" in
`docs/devflow-architecture.md`. It is `ActionStore` and `ActionEndpoints`, in `src/DevFlow/Acting/`,
under the `Api` policy and the origin check. Every refusal is a problem document, its `title` the
line the page shows and its `detail` what follows it.

**`POST /devflow/api/projects/{id}/cards/{number}/merge`**, with
`{"head_commit": "<the commit the page showed>"}`, merges a card of Dev flow's own whose pull request
waits, from "Needs you", as the caller with his linked token and never as the app, in this order: `404` "No such card" for a project
or card the caller does not have; `422` without `head_commit`; `409` "This card is not waiting for
you" unless it is `waiting_for_owner` with a pull request; `409` "This project is stopped", since
nothing a stopped project produced is merged until the owner resumes it, see "Watching the default
branch"; `409` "This card cannot be merged yet", its detail the card's reason, when Merge is not
offered for it by `CardMergeOffers`, the rule "Needs you" and the board read: its merge check
is due, its recheck is to come or runs, its conflict is an agent's, or the merge check did not find
everything that must pass, CI among it, held on its head, see "The merge check"; nothing in Dev flow
merges past it, no confirmation and no setting, and the owner can merge on GitHub; `409` "The pull
request has changed since this was shown" when `head_commit` is not that commit,
`cards.mergeable_commit`, after the project is read again; `409` "GitHub is not
linked" when the caller has no link, `409` "Your GitHub link has expired" when it is
`needs_relink` or renewing it was refused, and `503` "GitHub did not answer" when the token
needed renewing and GitHub did not answer, nothing sent. Only then is GitHub asked to merge that
commit, with a merge commit. Merged, the answer is `204` at once, and the project's read, which
makes the card `done`, is asked for and not waited for, see the end of this section. GitHub saying the head moved is the same `409` "The pull request has changed
since this was shown", after the project is read again. Not mergeable is `409` "GitHub would not
merge it", with GitHub's words in the detail; any other refusal `409` "GitHub refused the merge",
with its status and words; no answer `503` "GitHub did not answer", after the project is read
again, since it may have merged. Merging a card with decisions confirms them, as merging on GitHub
does, and nothing else is recorded.

**`POST /devflow/api/projects/{id}/features/{number}/merge`**, with
`{"head_commit": "<the commit the page showed>"}`, merges a feature into the default branch, from its
page or its item under "Features ready for your review", as the caller with his linked token and
never as the app, in this order: `404` "No such feature" for a project or feature the caller does
not have; `422` without `head_commit`; `409` "This feature is not waiting for you" unless it is
`ready` or `waiting_for_owner` with its pull request recorded; `409` "This project is stopped";
`409` "CI has not passed on this commit" unless `ci_passed_commit` is the head its branch's watch
names; `409` "The pull request has changed since this was shown" when `head_commit` is not that
head, after the project is read again; the two `409`s and the `503` for the link; then GitHub is
asked to merge the feature's pull request at that commit, with a merge commit, and answers as a
card's merge does. Merged, it answers `204` at once, and the read it asks for makes the feature
`merged`. The review's
verdict refuses nothing; the confirmation says it, see "Merging a feature".

**`GET /devflow/api/projects/{id}/features/{number}/merge`** answers what the dialog shows before
that merge, read from what Dev flow stored: `number`, `title`, `into`, the default branch,
`pull_request`, `{"number", "url"}`, `head_commit`, `review`, `open_findings` and `unanswered`, see
"Merging a feature". It refuses as the merge does, `404` and the three `409`s before the head's.

**What the owner stopped**, a card or a feature one of whose runs he stopped, see "Stopped by you"
under "Stops", is acted on by three routes in `OwnerStopEndpoints`, in `src/DevFlow/Stops/`, under
the same policy and origin check, each `204` once done. None reads the project again: what it
changes is Dev flow's own, and is shown at once.

- **`POST /devflow/api/projects/{id}/cards/{number}/run-again`** puts a card he stopped back where
  his stopped run started from, as `OwnerStops.RunCardAgain` does: `404` "No such card" for a
  project or card the caller does not have, and `409` "This card was not stopped by you" for any
  card not `stopped` with `stopped_by_owner`, one Dev flow stopped included, which his comment runs
  again. It asks nothing of GitHub.
- **`POST /devflow/api/projects/{id}/features/{number}/run-again`** clears the hold his stop put on
  a feature: `404` "No such feature", and `409` "This feature was not stopped by you" while
  `stopped_by_owner_at` is null. It asks nothing of GitHub.
- **`POST /devflow/api/projects/{id}/cards/{number}/drop`** takes the project's pick-up label off a
  card's issue as him, with his linked token and never as the app, through `ICodeHost.Unlabel`, in
  this order: `404` "No such card"; `409` "This card was not stopped by you"; `409` "A card of a
  feature is not dropped", since its feature's label picks it, not one of its own; the two `409`s
  and the `503` for the link, as merging; then GitHub is asked. Off, or `404` from GitHub, which is
  what it answers for a label the issue does not carry, as good as off as it is for the app's
  attention label, the card is dropped and the answer is `204`. Any other refusal is `409` "GitHub
  refused to take the label off", with its status and words; no answer `503`, with nothing changed
  in Dev flow. The project is not read again here, since a read racing GitHub's list could still
  find the label just taken off; how a later read keeps a dropped card is "Stopped by you" under
  "Stops".

**`POST /devflow/api/projects/{id}/board/{number}/{action}`** takes every action the board offers
but merging and sending back, which keep their routes above, on `number`, a lane's parent or a
card. It is `BoardActing`, in `src/DevFlow/Boards/`, under the same origin check. Each action is
also mapped as a literal route of its own, `…/board/{number}/hold` and so on, which routing
prefers, so each names the level an agent token needs for it by "Agents" below; the route with
`{action}`, the one in the schema, is then reached only by a word that is no action, and answers
`404`, and the owner's page is answered the same either way. Each
action is a label put on or taken off, or the issue closed, as the caller with his linked token,
through `ICodeHost.Label`, `Unlabel` and `Close`, and never as the app; a label he puts on is by his
login, so it counts as a trusted account's by the rule in "Trusted accounts", and nothing else is
recorded. The labels are the project's own, from "Settings":

| `action` | On GitHub |
|---|---|
| `start` | puts `pickup_label` on, a feature's parent or a card on its own |
| `back_to_backlog` | takes `pickup_label` off |
| `hold`, `release` | puts `hold_label` on, takes it off |
| `review`, `unreview` | puts `review_label` on, takes it off |
| `priority` | with `{"priority": "high" \| "normal" \| "low"}`: `high` takes `priority: low` off, then puts `priority: high` on; `low` the reverse; `normal` takes both off |
| `done` | closes the issue, as completed |

`priority` takes the other label off first, so a refusal between its two writes leaves the card at
normal priority, never carrying both. It checks, in this order, and answers the first that fails:

| Answer | Title | When |
|---|---|---|
| `404` | No such action | `action` is none of the eight, `merge` and `send_back` among them. |
| `404` | No such issue | The caller has no such project, or no lane or card with that number on its board, another user's included. |
| `422` | The request breaks a rule | `priority` without `priority` being `high`, `normal` or `low`. |
| `409` | This is not offered for #<n> | `BoardActions.For`, on the board as stored now, does not offer the action for it. |
| `409` | GitHub is not linked | As merging. |
| `409` | Your GitHub link has expired | As merging. |
| `503` | GitHub did not answer | As merging: the token needed renewing and GitHub did not answer; nothing was sent. |

Only then is GitHub written. A label already on, or already off, which GitHub answers `404` for, is
success. Written, the answer is `204` at once, and the project's read is asked for and not waited
for. GitHub refusing is `409`
"GitHub refused the change", with its status and words, after the project is read again when an
earlier write of the same action landed; no answer `503` "GitHub did not answer", after the project
is read again, since it may have been written.

The board's page follows each action, this route's and a card's merge and send back, from the
press until a read of the board shows its result: it says what is happening, "Closing…",
"Merging…", "Sending back…" or "Saving…", then "Updating…", and offers the card nothing
meanwhile; a card's `start` and `back_to_backlog`, and a feature's `start`, also stand in their
new place at once, before this route answers. It does not take a `409` "This is not offered for
#<n>" or a `503` "GitHub did not answer" as a failure until it has read the board again: when
that read shows the result already, as when another tab did it, it shows no error. See "Shown at
once" under "A project's board"; it is `src/follow.ts`, which the board uses. A feature's page and
"Needs you" follow their merges and send backs the same way, through `src/acting.tsx` over
it: see "The pages" and "Merging a feature".

**When a route answers.** A `204` from any of these routes, a card's or a feature's merge, every
send back, of a card, a feature or a decision, and every action of the board's route, says GitHub
did what was asked, not that Dev flow has stored it yet. Once GitHub has, the route asks
`ProjectRefresher` for the project's read, does not wait for it, and answers, so a read that takes
long no longer holds the page; the read runs under the refresher's own lifetime, so it goes on when
the browser gives up the request or the page is closed. Every caller that needs what is stored
reads it again until it shows: the pages read Dev flow's own data every second, one read at a time
while the page is visible, for at most a minute, and never call the refresh route for it, since the
read it asks for would come on top of the one under way. A refusal for which the project is read
first, a head that moved and GitHub not answering among them, still waits for that read, at most
ten seconds as the refresh route does, since it says the project was read again. Why is "Acting
from the page" in `docs/devflow-architecture.md`. After an action the page dispatches
`platform-nav-attention` on `window`, once the result shows and after a refusal, so the nav bar
asks `GET /devflow/api/attention` again and its dot or its numbers follow; a refusal can change the
answer too, an expired link among them. It is `askNavAgain` in `web/src/nav-attention.ts`. The page
also asks it again whenever its own waiting `count` or its busy workers change, and once when it
first has them, `useNavFollows` there, so the menu and the page never disagree while it is open.

## Watching branches

Every read of a project watches its default branch first, then each open feature's branch, so
anything that lands on one of them that Dev flow did not put there, and the owner did not put there
himself, stops the project until he has looked. Why, and what it guards, is "Watching the default
branch" in `docs/devflow-architecture.md`, with "A feature's branch" under it. It is `BranchWatch`,
`WatchStore` and `WatchEndpoints`, in `src/DevFlow/Watching/`, `AppMerges`, in
`src/DevFlow/Merging/`, and `RunStore.Record`, in `src/DevFlow/Jobs/`, for a run's own push.

**Reading.** `ProjectReader.Read` calls `BranchWatch.Watch` before anything else, through the same
seam as every read, `ProjectRefresher`, so the loop watches every project about once a minute. It
asks `ICodeHost.DefaultBranch` for the branch, never assuming `main`, and `ICodeHost.Activity` for
what changed it, both as the app with the read only token and both conditional requests. The first
read of a project, or the first after its default branch changed, records the newest change and
judges nothing; every read after judges what is newer than the last change judged. Then each open
feature whose branch is made, every state but `merged` and `closed`, has its branch's changes read
the same way, each on its own. A card's own branch is never watched. A read that fails records
`last_attempt_at` and a fixed phrase, "GitHub did not answer", "GitHub does not show this
repository" or "Reading failed", on that branch's watch alone, and changes nothing else; it never
fails the next branch's read or the rest of the project's.

**A feature's watch begins** when its branch is made: `FeatureBranchStore.Made` writes the
feature's `branch_watches` row in the transaction that records the branch, read as of then, with no
change judged. Its first read lists every change the branch has and begins at the oldest
`branch_creation` that made it at the commit the feature recorded, `branch_base_commit`, judging
nothing before it, such as an earlier branch of the same name. When no such creation is listed,
every change listed is judged. Once its feature is `merged` or `closed`, its branch is not read
again.

**Judging.** On the default branch, a change is fine when it is not a force push and its actor is
the owner's linked login, from `github_accounts`, compared whatever its case, as GitHub compares
logins; or when it is a merged pull request whose merge commit is in `merges_made` for that branch.
On a feature's branch the same, and a push that left the branch at a commit in `pushes_made` for
that branch, or at a commit in `merges_made` for that branch, the default branch brought in, which
GitHub lists as a push, see "The end of a feature"; but its deletion is never fine, by anyone. Anything else stops the project: a push or
a merge by the app that Dev flow did not record, a force push by anyone, the owner included, a
change by any other login, one whose actor GitHub no longer names, and a feature's branch deleted.
The project's `project_stops` row records when it stopped and the newest change that stopped it,
its branch, type, actor, commit and when it landed. While it is stopped the watch goes on reading:
a later change on the same branch that would stop it replaces what the row shows, keeping when it
stopped, so the owner always looks at the newest; one on another branch is not judged yet, and the
watch of that branch stays before it, so it is judged, and stops the project again, on the first
read after he resumes.

**A run's own push.** A push by the app on a feature's branch, read while a run of Dev flow's on
that branch is under way, is not judged yet: it is kept in `pushes_awaited` with the run. The run's
result, in `RunStore.Record`, writes the commit it names to `pushes_made` with the branch and the
run, and judges every awaited push whose run has ended, in the same transaction: fine when its
commit is in `pushes_made`, a stop when it is not. A run found lost has no result, so its awaited
pushes stop the project when `RunStore.SweepLost` ends it, and each read of a feature's branch
judges any left. Both take the project's row first, as the watch and `AppMerges` do. Who the app
is comes from `ICodeHost.AppCommitter`, asked only when such a push is listed while a run is under
way. Any other change is judged as soon as it is read. No job of this part pushes to a feature's
branch: resolving a conflict and fixing a feature, in later slices, are the runs this is for.

**Dev flow's own merges.** `AppMerges.Merge(user, project, number, commit)` merges a pull request
as the app, with a `Merge` key, while its head is `commit`, into the default branch as its watch
names it, and writes the merge commit `MergeAsApp` answered to `merges_made`, with that branch, in
the same transaction. `AppMerges.MergeCard` merges a card's pull request into the base its newest
build or fix ran on, the default branch or its feature's, and records that branch. Each holds the
project's row with `FOR NO KEY UPDATE` from before the merge until the row is written, and the
watch takes the same lock before it judges, so the watch never judges Dev flow's merge before it is
recorded. Each refuses a stopped project before GitHub is asked, and a merge into an open
feature's branch not read for five minutes, `FeatureUnwatched`, which the merge check records on
the card as "Its feature's branch has not been read lately" and tries again; see "The merge
check".

**Holding work.** `WatchStore.Hold(user, project)` says why a project hands out no new work:
`Stopped`, while it has a stop, then `Unwatched`, when its default branch's watch has not read the
branch for five minutes, or never has; otherwise `None`. `jobs/next` answers `204` to every worker
of a held project: the `Dispatcher` reads the hold before it asks GitHub anything, and again with
`WatchStore.HoldUnderLock` in the transaction that takes the card, after taking the project's row
`FOR SHARE`, so a stop recorded meanwhile still holds the card back. The workers' route answers it
as `held`, `stopped` or `unwatched`, after the pauses and ahead of the Claude login's reasons, and the project's page
says why under Workers. An unwatched project is not marked stopped, and hands out work again as
soon as a read succeeds. A feature's branch not read for five minutes holds only that feature:
`WatchStore.FeatureWatchedSql` keeps its cards from every job, build, review and fix, while the
project's other cards are handed out. A card already with a worker is left as it is, so its run
finishes and its result is recorded; nothing it produced is merged while the project is stopped,
since `AppMerges` refuses.

**On "Needs you".** A stopped project is one of Dev flow's own items, `own_items` in
`GET /devflow/api/waiting`, of kind `project_stopped`, with its project's id, `project_name` and
`owner`, the `branch`, `activity_type`, `actor`, `commit`, `commit_url`, the commit's page on
GitHub built from the project's owner and name, `landed_at` and `stopped_at`. It is counted in the
list's `count`, lights the nav's dot, and is counted in the display data's `stopped`. The page shows
it under "Stopped", first, as "Something landed on <branch> that Dev flow did not put
there", with the commit's first seven characters, who did it, when, and "Open the commit on GitHub"
when the address is `https`; a deleted branch shows the branch instead, and no commit or link.
"I have looked, resume" asks first, in a dialog that says resuming accepts what landed.

**The route**, under the `Api` policy and the origin check, so only the project's own user, from
the platform's page, resumes it:

- `POST /devflow/api/projects/{id}/resume` with `{"commit": "<the commit the page showed>"}`. In
  order: `404` for a project the caller does not have, another user's among them; `422` when
  `commit` is missing or is not a full commit id; `409` "This project is not stopped"; `409`
  "Something else has landed since this was shown" when it is stopped by another commit, so what
  landed after the page was shown is never accepted unseen. `204` once resumed: the stop is copied
  to `project_resumes` with who resumed it, when and the commit accepted, and removed, in one
  transaction under the watch's lock. A stop on a feature's branch is resumed the same way.

The six tables, from `migrations/0013_main_watch.sql` and `migrations/0025_feature_watches.sql`,
each guarded like every scoped table and following its project:

- `branch_watches`: one row per watched branch, unique on `(project_id, feature_id)` with nulls
  not distinct: `project_id`, `user_id`, `feature_id`, null on the default branch's row and the
  feature's id on a feature's, following the feature, `branch`, `last_activity_id`, the code host's
  id of the newest change judged, null when the branch had none when the watch began or a
  feature's watch has judged nothing yet, `last_commit`, the commit the branch was at after the
  newest change judged, fine or not, and for a feature's branch the one it was made at until then,
  null for a watch that began before the column until its next judged change, which a feature's
  page shows, `began_at`, `last_read_at`, when the read that last succeeded listed the branch's
  changes, taken before the code host was asked and never moved back, so a change that landed
  while a read was under way is never counted as read, `last_attempt_at` and `last_error`.
- `merges_made`: `project_id`, `user_id`, `branch`, the branch it merged into, `commit`, `number`
  and `merged_at`, its primary key `(project_id, commit)`.
- `pushes_made`: `project_id`, `user_id`, `branch`, `commit`, `run_id`, the run whose result named
  it, and `recorded_at`, its primary key `(project_id, branch, commit)`.
- `pushes_awaited`: `project_id`, `user_id`, `activity_id`, `branch`, `run_id`, the run under way
  when it was read, `actor`, `commit`, `landed_at` and `read_at`, its primary key
  `(project_id, activity_id)`; a row until its run has ended and it is judged.
- `project_stops`: `project_id`, its primary key, `user_id`, `stopped_at`, `branch`, the branch
  that stopped it, `activity_id`, `activity_type`, `actor`, `commit` and `landed_at`; a row while
  the project is stopped.
- `project_resumes`: `id`, `project_id`, `user_id`, `resumed_by`, `resumed_at`,
  `accepted_commit`, and the stop as it was: `branch`, `activity_type`, `actor`, `stopped_at` and
  `landed_at`. Kept, so a later reader sees who accepted what.

## Workers

A worker is a program in a container on one of the owner's machines that builds a project's cards.
Every worker belongs to one project, and so to that project's user, and runs in one of its slots,
see "Where a project's workers run"; it calls Dev flow, and Dev flow never calls it. Each slot has a
key, which its machine asks for each time it starts the slot's worker, and a worker its calls,
which the worker program, "The worker" below, makes; the image it runs in is "Starting a worker".
Why it is built so is "Workers" in `docs/devflow-architecture.md`.

**As the owner does it.** On the Projects page, open a project by the arrow on its card, and in its
Workers card place it on his machines, see "Where a project's workers run". Each machine's program
starts the workers its slots want, each with a key of its slot's own, and each says hello and is
listed in the card with its machine and slot, and a notice when it needs building again. He never
sees or handles a key.

**The key.** One per slot: 32 random bytes from .NET's `RandomNumberGenerator`, written as `dfw_`
and their base64url without padding, 47 characters. Only the SHA-256 of that text is stored. The
machine program asks for a new one each time it starts the slot's worker, with
`POST /devflow/api/machine/slots/{id}/key`, see "Machines", and the new one replaces the slot's last
at once, so a worker holding that one is refused from its next request, and another slot's key is
untouched. The program hands it to the worker through its environment and writes it to no file.
There is no way to list a key or show one again, and a key is never logged or put in an address.
A slot going, when its machine reports its container gone or the machine or the project is
removed, takes its key with it. It is `WorkerKeys`, in `src/DevFlow/Workers/`.

**The worker scheme.** A worker sends `Authorization: Bearer dfw_…` and nothing else: no cookie and
no `Origin`. `WorkerAuthentication` reads the one header, refuses a second one, another scheme or a
key of the wrong shape, hashes the key, looks the hash up in `worker_key_lookup` through the door's
`WithoutUser`, and then, as the project's user through `InUserTransaction`, confirms that
`worker_keys` holds that hash for that slot and project. Everything the request does after that runs
as that user, and `WorkerCaller` carries the user, the project and the slot. Anything else is `401` with an empty body, the same whatever the reason. A worker route takes
only this scheme, and a user's route only the user's token: a user's token is not the shape of a
key, and a key is not a token the core signed.

The routes, in `WorkerEndpoints`:

- `GET /devflow/api/projects/{id}/workers`, the user's, answers
  `{"recipe_version": "<commit>" or null, "held": "all_paused", "paused", "stopped", "unwatched", "no_claude_login", "claude_login_expired" or null, "workers": [{"id", "name", "recipe_version", "base_image", "first_seen_at", "last_seen_at", "rebuild", "machine_name", "slot_kind", "slot_number", "run", "doing"}], "slots": [{"id", "machine_name", "kind", "number", "wanted", "state", "problem"}]}`,
  each worker whose slot is still there, by when it first said hello; `slots`, every slot of the
  project, wanted or not, by machine in the Machines page's order, then kind and number, with
  `state` and `problem` as its machine program last reported them in `sync`, both null before it
  first did, see "Machines"; `recipe_version`, the
  project's recipe as Dev flow last read it, null before it has been or when the default branch has
  none; each worker's `rebuild`, `recipe`, `base_image` or null, see "Starting a worker", and
  `machine_name`, `slot_kind`, `worker` or `setup`, and `slot_number`, the machine and slot its
  key is of; `doing`, its state, see "What a worker is doing" below; and `held`, why no worker of the project is handed work, which the
  project's page says, the first that applies: `all_paused` or `paused`, from `Pauses.PauseSql`, see
  "Pausing" under "Jobs", then `stopped` or `unwatched`, see "Watching the default
  branch", then `no_claude_login` or `claude_login_expired`, only for a project on the
  subscription, see "Jobs", or null; and
  `cannot_run`, once six runs in a row have failed outside their cards, "Dev flow cannot run
  <project>'s cards: <the last reason>", until a run succeeds, or null, see "Stops". Never the key.
  `404` as above.
- `POST /devflow/api/worker/hello`, the worker's, with
  `{"worker_id": "<uuid>", "name": "<the container's hostname>", "recipe_version", "base_image"}`,
  records the worker in its key's project, under its key's slot, or brings it up to date, keeping
  when it was first seen, and answers `204`. Each field is required; `worker_id` is a UUID that is not all zeros, and
  each text has 1 to 255 characters, not only spaces; otherwise `422` naming the field.
- `POST /devflow/api/worker/jobs/next`, the worker's, with `{"worker_id"}`, marks the worker seen
  and answers its next job, `200`, or `204` when there is none for it, see "Jobs". A worker that
  needs a rebuild is never given one, nor is a worker of a slot not wanted, so its machine can
  remove it once a run it holds has ended through the run's own routes, nor a worker of a project
  that is stopped or unwatched, see "Watching branches". A worker that has not said hello
  in the key's project is `409` "Say hello first", and says hello and asks again; no `worker_id`
  is `422`.

The tables, from `migrations/0007_workers.sql`, with the keys made again by slot in
`0067_slot_keys.sql`, which dropped every project key, and the worker's slot added in
`0068_worker_slot.sql`:

- `worker_keys`, guarded like every scoped table: `slot_id`, its primary key, `project_id`,
  `user_id`, `key_hash`, the 32 byte SHA-256, unique, and `created_at`, referencing
  `worker_slots (id, project_id, user_id)` with `ON DELETE CASCADE`, so a key can only name a slot
  of its own project and user, and goes with its slot.
- `worker_key_lookup`: `key_hash`, its primary key, `slot_id`, unique, `project_id` and `user_id`,
  nothing else, and **no** row level security, so a worker's request, which carries no user, can be
  led to one. A trigger on `worker_keys`, with a `SECURITY DEFINER` function,
  `sync_worker_key_lookup`, owned by `devflow_owner`, keeps it, so a replaced key and a slot gone
  leave nothing behind; `devflow_app` may only `SELECT` it, as with `poll_targets`.
- `workers`, guarded: `project_id` and `id`, the worker's own, together its primary key, so the
  same id in two projects is two workers and one user's worker never meets another's, `user_id`,
  `name`, `recipe_version`, `base_image`, each 1 to 255 characters, `first_seen_at`,
  `last_seen_at`, and `slot_id`, the slot whose key it said hello with, referencing
  `worker_slots (id, project_id, user_id)` with `ON DELETE SET NULL (slot_id)`: a slot going clears
  it and keeps the worker, whose runs reference it, and a worker with none is listed no more.

`workers` references `projects (id, user_id)`, not `projects (id)` alone, with `ON DELETE
CASCADE`, so a worker can only belong to its project's own user, whatever a query tries, and
disconnecting removes it; `0007_workers.sql` adds the unique constraint on `projects (id, user_id)`
it needs, and `0067_slot_keys.sql` the one on `worker_slots (id, project_id, user_id)`.

`migrations/0009_recipe_version.sql` adds `projects.recipe_version`, the version of the project's
recipe as Dev flow last read it, a full commit id of 40 or 64 lowercase hex digits, or null.

**What a worker is doing.** Each worker's state is worked out in one place, `WorkerStates` in
`src/DevFlow/Jobs/WorkerStates.cs`, for Home's display data and the project's Workers tab, so the
two never differ. It reads the project as the page does, `RunDecision.ReadForPages`, the one rule's
own query for every project of the user at once, planned once, so Home answers within the core's
deadline however many projects there are, and each slot with the worker that said hello in it
last and the run that worker holds. The display reads the workers, the waiting list and the Claude
login at once, each in its own transaction, and the list reads every project's board facts in one
pass, `BoardStore.FactsOf`, so its answer takes the longest of the three reads, not their sum. A
worker is in one of four states, sent as names, never words:

- `working` while it holds a run under way, also while its project is paused, since that run
  finishes: its `doing`, `reading`, `building`, `checking` once its check runs, `reviewing`,
  `fixing`, `joining_changes`, or `trying` for a copy's worker, which only the Workers tab
  shows; the card's, the feature's or the copy's feature's `title`, the feature's for a card of
  one; and `since`, when the run started.
- `free` when it is heard from and has no card to take; with `title`, the project's first card or
  feature that waits for the owner, in Needs you's order, which Home says "<title> waits for you".
  A card that stops waits for the owner, and its worker is free to take the next.
- `on_hold` when it is heard from and something holds it back, with a `reason` and, for a hold that
  ends by itself, `until`: `all_paused` and `paused`, said whether or not the project has something
  to run; and, only when it has, `schedule` until the next window that is on, `budget` until the
  next midnight, `usage_limit` until Claude's limit resets, `api_cap`, `no_claude_login`,
  `claude_login_expired`, `stopped`, `unwatched`, `cannot_run` until Dev flow tries again, `setup`,
  `checking`. A worker whose slot is lent to the owner's copy of a feature is `trying`, with `title`
  the feature and `until` when the copy closes, null before it is up, said once its run ended, also
  after its machine removed it, see "Trying a feature". A worker of its own on an old recipe or base image is `rebuild`, said either way too,
  since its machine is building it again. A worker its
  machine is still starting or building, never heard from yet, is `starting`.
- `problem` when it should run and does not: `not_started` when its slot failed to start it, and
  `not_heard` when it has not asked for work within `RunStore.Silence`, two minutes, with `since`,
  when it last did, null when it never did.

Every time is RFC 3339 in the offset of the user's time zone, which Dev flow holds. On Home a
project's box is every wanted worker slot but the setup's, a trial's and a copy's, and every worker slot lent to a copy, those free or on hold for
the same reason one row with its `count`, problems first, then working, on hold and free, each
with the `path` it is acted on: Running now for a run and for everything paused, the waiting item,
the schedules or the budget on the project's settings page, the Projects page for the Claude login,
and otherwise the project's Workers tab; and `next`, its cards queued, reviewing or fixing with no
run under way. The workers route gives each worker its `doing`, the state of its slot's last
worker, null for an older one of the same slot, which the Workers tab says in the same words.

### Where a project's workers run

The page says what should exist, and the machine program makes its machine match it, see
"Reconciling" under "The machine program". Why it is desired state and
not commands is "Workers" in `docs/devflow-architecture.md`. The code is `src/DevFlow/Placements/`.

**As the owner does it.** In a project's Workers card, under "Where its workers run", each of his
machines from the Machines page is listed, online or not, with a number of the project's workers to
run there, 0 to 8, and under it how many it is wanted to run as saved; with no machine, the card
links to the Machines page, "Machines page", and placed nowhere it says "Choose where its workers run." "Memory per
worker, GB" is beside them. "Save" replaces the whole list, a machine at 0 left out, and saves the
memory when it changed.

**A placement** is a project, one of its user's machines and a count, 0 to 8, in
`worker_placements`. A project may be placed on several machines.

**A slot** is the place of one worker, in `worker_slots`, `worker`, `setup`, `trial` or `try`. With a
recipe, a placement of N wants worker slots 1 to N on its machine. Without one, the project wants one setup
slot and no worker slot, see "Setting up a project". While a trial of it has not ended, it also
wants one trial slot on the machine its setup slot is wanted on, see "Trying a recipe". While a copy of
one of its features has not ended, it wants one `try` slot on the copy's machine once its place is
free, and a worker slot lent to the copy is not wanted, see "Trying a feature". A slot no longer wanted is kept, `wanted`
false, until its machine reports it gone, so a card under way on it is never cut off, and the same
row is wanted again when its number is. `WorkerSlots.Sync` brings a project's slots up to date in
the same transaction as every change that moves what it wants: a placement, the recipe found or
lost in `WorkerStore.RecipeRead`, and a machine removed in `MachineStore.Remove`. Each takes the
project's row first, `WorkerSlots.Lock` or the update of `recipe_version`, so two changes follow
one another, and removing a machine takes all its user's projects first, so it never waits on a
placement the other way round. The machine reads its slots with `sync`, and a slot not wanted is
deleted by the first `sync` of its machine that reports no container for it, see "Machines", unless
it is lent to a copy, which keeps it until the copy ends.

**Memory per worker** is a project setting, `project_settings.worker_memory_gb`, 2 GB for every
project, 1 to 16 whole GB, the setup worker's too. It is edited in the Workers card rather than on
the settings page, since it is about where the project runs: the settings route answers it but
never takes it, and the settings page's request leaves it out, so saving the page never changes it
and saving the memory never does the setup's settings step.

The routes, every one the user's, origin checked, in `PlacementEndpoints` and `ProjectEndpoints`:

- `GET /devflow/api/projects/{id}/placements` answers
  `[{"machine_id", "name", "online", "workers"}]`, by when each was placed and then the Machines
  tab's order: the machine's name as it last said, and `online`, seen in the last 60 seconds, as
  the Machines page has it. `404` for a project the caller does not have.
- `PUT /devflow/api/projects/{id}/placements` takes the whole list, `[{"machine_id", "workers"}]`,
  replaces the project's placements with it and answers them as `GET` does. Each `machine_id` is
  one of the caller's machines, given once, and each `workers` a whole number from 0 to 8; else
  `422` naming `[<index>].machine_id` or `[<index>].workers`, another user's machine refused as one
  that does not exist; a body of `null` is `422` naming `placements`. A machine kept keeps when it
  was placed, unless it rises from 0. `404` as above.
- `PUT /devflow/api/projects/{id}/worker-memory` takes `{"worker_memory_gb"}`, a whole number from
  1 to 16, else `422` naming it, and answers it as saved. `404` as above. It is at `everything`, so
  `devflow_change_settings` reaches it, see "Agents".
- `POST /devflow/api/projects/{id}/slots/{slot}/retry`, "Try again" on a slot, with no body, marks
  the slot, so its machine's next `sync` answers it as `retry: true`, once, and the machine program
  tries again at once a build or a start of its worker that failed, see "Replacing" under "The
  machine program". Pressed again before that sync, it is still once. `204`; `404` for a slot that
  is not the project's, or a project the caller does not have, the same for both.
- `GET /devflow/api/projects/{id}/settings` answers `worker_memory_gb` with the others, and its
  `PUT` leaves it as it is whatever the body holds, answering it as stored.

The tables, from `migrations/0065_worker_placements.sql` and `0066_worker_memory.sql`, both guarded
like every scoped table, and both referencing `projects (id, user_id)` and `machines (id, user_id)`
with `ON DELETE CASCADE`, so a placement or a slot joins only a project and a machine of the same
user, and removing the machine or disconnecting the project removes them:

- `worker_placements`: `project_id` and `machine_id`, together its primary key, `user_id`,
  `workers`, 0 to 8, and `placed_at`, since when it has had at least one worker, which decides the
  first placed machine.
- `worker_slots`: `id`, `project_id`, `machine_id`, `user_id`, `kind`, `worker`, `setup` or `trial`,
  from `0081_recipe_trials.sql`, or `try`, from `0098_copies.sql`, `number`, 1 to 8 and always 1 for `setup` and `trial`, and `wanted`, unique on `(project_id, machine_id, kind, number)`;
  and, from `0070_slot_state.sql` and `0071_slot_replacing.sql`, `state`, `starting`, `building`,
  `rebuilding`, `replacing`, `running`, `waiting` or `failed`, and `problem`, 1 to 500 characters, not only spaces, both null until the machine first
  reports the slot in `sync` and kept when a sync says nothing of it.
- `project_settings.worker_memory_gb`, 1 to 16, 2 by default.

## Machines

A machine is a computer of the owner's that runs the machine program, `devflow-machine`, see "The
machine program" below, which starts, stops, rebuilds and replaces a project's workers there as
the page says, and which the command on the Machines page installs. This is the
machine's side of Dev flow: enrolling it with a one-time code, its key, the scheme its requests
authenticate with, `hello`, `sync`, which tells it its slots and takes how each stands, a new
worker key for one of them, and the Machines page, see "The pages". Like a worker, a machine calls Dev flow and is never called. Why it is built so is
"Machines" in `docs/devflow-architecture.md`.

**As the owner does it.** On the Machines page press "Add a machine" and run one of the two commands
it shows on the machine, within the hour: the first on any machine, the second on the machine the
platform runs on, which cannot reach its own public address. The program enrols with the code in
it, keeps the key it is given, and shows on the tab once it has said hello. "Remove" ends the
machine and its key. Each machine has "Keep free for other things, GB", 2 by default, 0 to 64, with
a Save of its own: what of Docker's memory it keeps for other containers than Dev flow's, which a
copy of a feature never takes, see "Trying a feature".

**The code.** `dfe_` and the base64url of 16 random bytes from `RandomNumberGenerator`, 26
characters, stored only as its SHA-256. It enrols one machine, once, for an hour from when it was
made; a newer code ends no older one, and making a code deletes the user's codes made an hour ago
or more, used or not. It is `MachineEnrollments`, in `src/DevFlow/Machines/`.

**The key.** `dfm_` and the base64url of 32 random bytes, 47 characters, made in the transaction
that marks the code used and creates the machine, answered that once and stored only as its
SHA-256. A presented key is hashed, looked up in `machine_key_lookup` through the door's
`WithoutUser`, and confirmed as the machine's user against `machine_keys`, as `WorkerKeys.Find`
does. There is no way to list a key or show one again. Removing the machine removes its key. It is
`MachineKeys`.

**The commands.** `MachineInstall`:
`curl -fsSL '<address>/devflow/machine/install.sh' | sh -s -- '<address>' '<code>'`, once with
`DEVFLOW_PUBLIC_ORIGIN` and once with `DEVFLOW_LOCAL_URL`, see "Settings". Each part is in single
quotes and none can hold one: both addresses are a scheme, a host and a port, as their settings
parse them, and a code is base64url. The script and the program it downloads are served without a
user, see "Installing it" under "The machine program".

**The machine scheme.** `MachineAuthentication` takes `Authorization: Bearer dfm_…` and nothing
else on `/devflow/api/machine/`, `enroll` aside: no cookie, no `Origin`, a single header, the
Bearer scheme and a key of the right shape that a machine has now. Everything the request does
after runs as the machine's user. Anything else is `401` with an empty body, the same whatever the
reason, as the worker scheme. A machine route takes this scheme alone, so neither a user's token
nor a worker's key opens one, and a machine's key opens nothing else. The paths and the wire types
are `MachineApi` in `DevFlow.Protocol`, beside the worker's, so the program shares them.

The routes, in `MachineEndpoints`:

- `POST /devflow/api/machine/enroll`, the one machine route without a key, with
  `{"code", "name", "os", "arch"}`: `name` 1 to 255 characters, not only spaces, `os` `macos` or
  `linux`, `arch` `arm64` or `x64`, else `422` naming the field, which spends no code. It marks the
  code used, creates the machine as the code's user's, seen now, and stores its key in one
  transaction, and answers `{"machine_id", "key"}` with `Cache-Control: no-store`. A code that is
  missing, of the wrong shape, not made, used, or made an hour ago or more is `401` with an empty
  body.
- `POST /devflow/api/machine/hello`, the machine's, with
  `{"name", "os", "arch", "program_version", "docker", "docker_memory_bytes", "update_problem"}`:
  `os` and `arch` as above, `docker` `running` or why Docker is not, each text 1 to 255
  characters; `docker_memory_bytes`, Docker's `MemTotal` in bytes, more than zero, which may be
  left out or null, as it is while Docker is not running; and `update_problem`, why the program
  could not update itself to Dev flow's release, 1 to 500 characters, not only spaces, which may be
  left out or null, as it is when no update failed; else `422` naming the field. It records
  them, a hello without `update_problem` clearing the last one, and now as when the machine was
  last seen, and answers `{"release": "<DEVFLOW_RELEASE>"}`, which the program updates itself to
  when it is not its own, see "Updating itself" under "The machine program".
- `POST /devflow/api/machine/sync`, the machine's, with
  `{"listed", "containers": [{"slot_id", "state", "recipe_version", "base_image"}], "slots": [{"slot_id", "state", "problem"}]}`: `listed`,
  required, whether Docker listed the containers this time, and `containers`, every container of
  its own the program runs, at most 256, and none when `listed` is false: `slot_id` a UUID that is
  not all zeros, `state` Docker's, `recipe_version` the recipe it was built from, null for a setup
  worker, each text 1 to 255 characters; and `slots`, how each slot stands as the program last
  reconciled it, at most 256, left out or null as none: `slot_id` given once, `state` `starting`,
  `building`, `rebuilding`, `replacing`, `running`, `waiting` or `failed`, and `problem` 1 to 500
  characters, not only spaces, or null; else `422` naming the field. It stores each reported slot's state and problem
  when the slot is the machine's, another machine's changing nothing and a slot it says nothing of
  keeping what it had, marks the machine seen now, deletes every slot of the machine that is not wanted and for which no container is
  reported, but one lent to a copy, which it marks free for the copy instead, see "Trying a feature", only when `listed` is true, since a machine whose Docker could not list may still
  have every container, and answers
  `{"base_image", "slots": [{"id", "project_id", "project_name", "kind", "number", "wanted", "memory_gb", "recipe_version", "busy", "retry", "trial", "copy"}]}`:
  `base_image`, `DEVFLOW_WORKER_IMAGE`; every slot left on the machine, wanted or not, a copy's
  `try` slot among them, and never another machine's; `project_name`, the project's name as containers are named,
  `ContainerNames.Project` in `DevFlow.Protocol`, its repository's name lowercased with every
  other run of characters one hyphen, at most 40 characters, `project` if nothing is left;
  `memory_gb`, the project's memory per worker; `recipe_version`, the project's recipe as last
  read, for a worker slot, the commit of the trial it is for, for a trial slot, the copy's commit, for
  a try slot, null for a setup slot; `trial`, for a trial slot, the trial it is for, the oldest of its
  project's not ended, null for any other slot and for a trial slot no trial wants; `copy`, for a try
  slot, its copy not ended, null for any other; `busy`, whether a worker of the slot holds a
  run handed out and not ended or found lost, so the program waits for it before replacing or
  removing the worker; and `retry`, true once after the owner pressed "Try again" on the slot,
  which this sync clears in the same transaction, `worker_slots.retry` from
  `0072_slot_retry.sql`. It is `MachineStore.Sync`.
- `POST /devflow/api/machine/slots/{id}/key`, the machine's, with no body, answers
  `{"key": "dfw_…"}` with `Cache-Control: no-store` for a wanted slot of the calling machine,
  replacing its last key at once, see "Workers", and for a trial slot beginning its trial's
  building, see "Trying a recipe"; `409` for one of its slots not wanted, since no
  worker is to start in it; `404` for any other slot, another machine's or another user's among
  them, the same as for none. The program asks for one each time it starts a worker.
- `GET /devflow/api/machine/slots/{id}/recipe`, the machine's, answers what
  `GET /devflow/api/worker/recipe` answers a worker of the slot, read and recorded the same way,
  see "Starting a worker", with the machine's own key: the program builds the image of a worker it
  replaces while the slot's old worker still holds a run, and minting a slot key for it would
  refuse that worker's next call. No slot key is made or replaced. `404` for a slot that is not one
  of the machine's worker slots, its setup slot among them, which has no recipe, and another
  machine's or another user's, the same as for none. It is `MachineEndpoints.SlotRecipe`, sharing
  `RecipeEndpoints.Answer`.
- `POST /devflow/api/machine/trials/{id}/build-failed`, the machine's, with `{"output"}`, the
  build's last 200 lines, 1 to 100,000 characters, not only spaces, else `422` naming it: the
  trial, while it waits or builds, ends `failed` with them and no exit code, and its project's
  trial slot moves to its next trial or is no longer wanted. `204`, also for a trial that had ended,
  which keeps how it ended; `404` for a trial whose project has no trial slot on the machine,
  another machine's and another user's among them. It is `TrialStore.BuildFailed`, see "Trying a
  recipe".
- `GET /devflow/api/machine/base-context`, the machine's, answers the base image's build context,
  the tarball Dev flow's image holds, as `application/gzip` with `X-Devflow-Base-Image`, the image
  it builds, `ETag`, its SHA-256, and `Cache-Control: no-store`; `404` when Dev flow has none
  packed, as in a test build and on the dev stack. See "The base image" under "The machine
  program". It is `MachineEndpoints.BaseContextAnswer`, from `BaseContext`.
- `GET /devflow/api/machines`, the user's, answers
  `[{"id", "name", "os", "arch", "program_version", "docker", "docker_memory_bytes", "memory_placed_gb", "keep_free_gb", "online", "last_seen_at", "update_problem", "program_current"}]`,
  by when each enrolled: `program_version` and `docker` null before its first hello,
  `docker_memory_bytes` as the last hello said it, null before the first and while Docker was not
  running; `memory_placed_gb`, the memory placed on the machine, the sum over its wanted slots,
  setup slots included, of each one's project's memory per worker, as `sync` answers it; `keep_free_gb`,
  what it keeps free for other things, 0 to 64, 2 until set; and
  `online` when it was seen less than 60 seconds ago; `update_problem` as the last hello said it,
  null when it did not; and `program_current`, whether `program_version` is Dev flow's release,
  `DEVFLOW_RELEASE`, computed by the route rather than stored, so a release never leaves it stale,
  and null before the first hello. Never a key, and never another user's machine.
- `POST /devflow/api/machines/enrollment`, the user's, origin checked, answers
  `{"code", "expires_at", "command", "local_command"}` with `Cache-Control: no-store`, the one time
  the code is sent.
- `DELETE /devflow/api/machines/{id}`, the user's, origin checked, removes the machine and its key,
  `204`, so the key is refused from its next request; `404` for a machine the caller does not
  have, another user's among them. A copy on it ends first, see "Trying a feature".
- `PUT /devflow/api/machines/{id}/keep-free`, the user's, origin checked, takes `{"keep_free_gb"}`, a
  whole number from 0 to 64, else `422` naming it, and answers it as saved; `404` for a machine the
  caller does not have, another user's among them. It is `MachineStore.SetKeepFree`.

The tables, from `migrations/0064_machines.sql`, `0069_docker_memory.sql` and
`0075_update_problem.sql`:

- `machines`, guarded like every scoped table: `id`, `user_id`, `name`, `os`, `arch`,
  `program_version` and `docker`, both null until the first hello and set together,
  `docker_memory_bytes`, more than zero or null, set by each hello, `update_problem`, 1 to 500
  characters and not only spaces, or null, also set by each hello, `keep_free_gb`, 0 to 64, 2 by default, from
  `0098_copies.sql`, `first_seen_at` and
  `last_seen_at`, with the unique `(id, user_id)` its key references.
- `machine_keys`, guarded: `machine_id`, its primary key, `user_id`, `key_hash`, the 32 byte
  SHA-256, unique, and `created_at`, referencing `machines (id, user_id)` with `ON DELETE CASCADE`,
  so a key belongs to its machine's own user whatever a query tries.
- `machine_key_lookup`: `key_hash`, its primary key, `machine_id` and `user_id`, and **no** row level
  security, kept by a trigger on `machine_keys` with a `SECURITY DEFINER` function,
  `sync_machine_key_lookup`, owned by `devflow_owner`; `devflow_app` may only `SELECT` it, exactly
  as `worker_key_lookup`.
- `machine_enrollments`, guarded: `code_hash`, its primary key, `user_id`, `created_at` and
  `used_at`.
- `machine_enrollment_lookup`: `code_hash`, its primary key, and `user_id`, nothing else, and no row
  level security, kept by `sync_machine_enrollment_lookup` the same way. Enrolling is the one
  machine request that carries neither a user nor a key, so the code leads to its user here, and
  its age and use are read from `machine_enrollments` as that user.

## The machine program

`devflow-machine`, `src/DevFlow.Machine/`, is the program that runs on each machine. It is built
like the worker, a console loop and nothing else, `Program.cs` reading the command, with no
`Microsoft.Extensions.Hosting`; why, and why it calls `docker` rather than a library, is "Machines"
in `docs/devflow-architecture.md`. It shares the routes and their bodies with Dev flow as
`MachineApi` in `DevFlow.Protocol`. It enrols, says hello, syncs, starts and stops the workers
its slots want, and rebuilds and replaces one that is not current. The command "Add a machine"
shows installs it and has the system keep it running, see "Installing it" below.

**Where it keeps its state.** `~/Library/Application Support/devflow-machine/` on macOS, and
`$XDG_DATA_HOME/devflow-machine/`, by default `~/.local/share/devflow-machine/`, on Linux,
`StateFolder`. It holds `machine.json`, `{"address", "machine_id", "key"}`, `MachineFile`: written
with mode 600 in a folder of mode 700, through a file of its own renamed over the last, so it never
holds half a file. `run` refuses a `machine.json` the group or others may read, naming the file and
its mode, as SSH refuses a private key.

**`devflow-machine enroll <address> <code>`** calls `POST /devflow/api/machine/enroll` with the code
from "Add a machine", the machine's host name as its name, and its OS and architecture, saves the
address, the machine id and the key it is answered, and prints nothing of the key. Enrolling again
overwrites `machine.json`, which moves the machine to a new key. A refused code writes nothing.
An `http` address to a host that is not loopback is enrolled but warned of on standard error,
since the key would travel in the clear: it is not refused, because `DEVFLOW_LOCAL_URL`, which the
local command names, is `http` and may be set to such an address.

**`devflow-machine run`** says hello with `name`, `os`, `arch`, `program_version` and `docker` and
`docker_memory_bytes`, from `docker info --format '{{json .}}'`, whose `MemTotal` is the memory,
or, when that fails, why, as `docker`, with no memory. Then it calls `sync` every 10 seconds with
every container of its own, and says hello again first whenever Docker's state or memory changed,
an update's problem changed, Dev flow was away, or an hour passed since the last. Each hello's
`release` goes to `SelfUpdate`, see "Updating itself" below. A turn when Docker cannot list its containers, not running or `docker ps`
failing, as after a reboot before Docker Desktop is up, syncs with `"listed": false` and no
container, never a list from before nor an empty one in its place, so the machine stays seen and
Dev flow deletes no slot whose container may still be there. Dev flow away, by no answer,
a timeout or a `5xx`, is a wait from 5 seconds doubling to a minute, never an exit, and an answer it
does not know is logged and waited on the same way. A `401` means the machine was removed on the
Machines page: it logs "This machine was removed from Dev flow" and exits `0`, which the service
manager does not restart. SIGTERM and SIGINT end it with `0` too. It logs to standard output, a time
and a line, in the worker's `WorkerLog` format, which launchd and systemd keep; never its key.
`MachineLoop`.

**Docker** is asked through one seam, `IDocker`, one method per thing the program asks it, with
`DockerCli` running `docker` as a process found on `PATH`, 30 seconds a call. It only ever lists
containers labelled `devflow.managed=true`,
`docker ps --all --filter label=devflow.managed=true --format '{{json .}}'`, and reads each one's
slot, recipe version, base image and memory from its labels, `devflow.slot`,
`devflow.recipe_version`, `devflow.base_image` and `devflow.memory_gb`, dropping one that lacks a
slot; one without a memory label, or one that is no number, has none, and so is not its slot's.
Every other container on the machine is the owner's and is left alone. Beside listing it runs
`docker image inspect` to ask whether an image is there, `docker build`, from a recipe or from the
base image's context, `docker container inspect`
for the labels of a container in a worker's way, `docker run`, `docker rm -f`, and, to remove a
project's old images, `docker image ls --format '{{.Repository}}:{{.Tag}}' devflow-<project>`,
`docker ps --all --format '{{.Image}}'` for the images every container uses, the owner's too, and
`docker image rm`, never forced, so Docker refuses an image a container uses; the old base images
are listed the same way, by the base image's repository.

**Reconciling.** After each answered `sync`, `Reconciler` makes the machine run what the answer
says, on the containers the turn listed just before it. For each wanted slot with no live
container of its own it mints a key, `POST /devflow/api/machine/slots/{id}/key`, and starts a
worker with it. A container whose slot is not wanted is removed once the slot is not `busy`, so a
run under way always ends first; one whose slot Dev flow no longer lists is removed at once. A
container that has exited, is dead, was created and never started, or keeps restarting is removed
and started again with a new key. With the base image not on the machine nothing starts, and every
slot that would is reported `waiting`, "Waiting for the base image", while the program builds it,
see "The base image" below. A start that failed is tried again after a minute, not every turn,
since each try reads the recipe from GitHub. One reconcile runs at a time, beside the loop: a turn
starts the next only once the last has ended, so a build of several minutes never keeps the
machine from syncing and is never started twice. The reconciler knows nothing of Docker: it asks
`IWorkerHost`, which lists the workers the program runs, says whether the base image is there,
builds it from its context, starts a slot's worker with its key, builds a slot's image ahead,
removes one, removes a project's unused images, and removes the old base images; `DockerWorkerHost`, over `IDocker`, is the one implementation, and workers
run as processes on a Mac will be a second.

**The base image.** Before a reconcile starts a worker, or builds the image of one it replaces,
it asks `docker image inspect <base_image>`, `sync`'s `base_image`, once. When the machine lacks
it, each slot waiting for it is `waiting`, "Waiting for the base image", and the program fetches
its build context with the machine's key, `GET /devflow/api/machine/base-context`. Dev flow
answers it, read once at start from `/app/worker-context.tar.gz`, as `application/gzip` with
`X-Devflow-Base-Image`, the image it builds, `DEVFLOW_WORKER_IMAGE`, `ETag`, its SHA-256 in
lowercase hex in double quotes, and `Cache-Control: no-store`; or `404` when it has none packed, as
in a test build and on the dev stack, whose base image is built where Dev flow runs, and then the
slots keep waiting. `BaseContext` and `MachineEndpoints`. A context for another image than `sync`
named, from a release between the two calls, is not built, and the next sync names the new one. One
whose SHA-256 is not its `ETag` is not built either, and fails as a build does. Otherwise the
program builds `docker build -f devflow/worker.Dockerfile -t <base_image> -` with the tarball on
standard input, BuildKit being Docker's default builder on Docker Desktop and Engine 23 and later,
in at most 30 minutes, as any build; one at a time, since one reconcile runs at a time; and the
slots then start as they would have. A build that fails is reported on every slot waiting for it,
`failed`, "The base image failed to build:" and its last 20 lines, its end kept when they are longer
than a problem holds. It is tried again 10 minutes after it failed, at once when `sync` names
another base image, or when the owner presses "Try again" on any slot. Once the base image is
there, every other tag of its repository, the name before its tag, `platform-hosted/devflow-worker`
on the hosted copy, is removed when no container uses it, as `docker ps` lists their images or a
worker of the program's by its `devflow.base_image`: a base image of a release before goes once its
last worker was replaced. That is asked again only when the base image, or those the program's
workers run on, change, or 10 minutes after a try that kept one; one Docker refuses is logged and
tried again with it. A base image named by digest, or without a tag, has no others removed.
`Reconciler`, through `IWorkerHost.BuildBaseImage` and `RemoveOldBaseImages`.

**Replacing.** A live worker of a wanted slot is current when its `devflow.recipe_version` is the
slot's `recipe_version`, for a worker slot whose recipe Dev flow has read or a trial slot, its `devflow.base_image`
is `sync`'s `base_image`, and its `devflow.memory_gb` is the slot's `memory_gb`; one that is not is
replaced, setup workers included, in three steps. First the new image is built, at once, while the
slot is still `busy` if it is, so the replacement waits only for the swap: the host fetches the
recipe with the machine's own key, `GET /devflow/api/machine/slots/{id}/recipe`, since a new slot
key would refuse the busy worker's next call, and the slot is `rebuilding` meanwhile. It is built
once per version and base: the next syncs build nothing for the same. A change of memory alone
builds nothing, since the image is the same, and a setup slot builds nothing, but waits like any
start for the base image, `waiting` while it is not on the machine, the old worker kept. Then,
while the slot is `busy`, the old worker is kept, and the slot is `replacing`: Dev flow already
gives a worker on an old recipe or base image no work, so the card it is on finishes and no new one
starts, while one whose memory alone changed is replaced at its next idle moment without being held
back. Once the slot is not `busy`, the old container is removed and a new one started like any
other, with a key minted for it. After a replacement whose worker started, every
`devflow-<project>:` tag no container on the machine uses is removed, `RemoveUnusedImages`; the
base image is never touched. A removal that fails is logged and tried after the project's next
replacement.

**A build that failed** keeps the old container where it is, which Dev flow keeps giving no work,
and the slot is `failed` with the build's last 20 lines, its end kept when they are longer than a
problem holds. It is not built again for the same recipe version and base image, however many syncs
pass: it is tried again at the next change of either, or when the owner presses "Try again" on the
slot, which `sync` answers once as `retry: true`. "Try again" also starts again at once a slot whose
start failed, which is otherwise tried a minute later.

**How each slot stands** is kept by the reconciler and sent in the next `sync` as `slots`:
`starting` from the key until Docker lists the worker running, `building` while its recipe builds,
`rebuilding` while the image of a worker it replaces builds, `replacing` while the old worker
finishes its run, `running`, `waiting` for something that comes by itself, the base image, Dev flow
away or a key not given, and `failed` for what the owner fixes, with its `problem`, at most 500
characters. Dev
flow stores both on the slot and the Workers card shows them, see "The pages".

**Building.** For a `worker` slot the host fetches `GET /devflow/api/worker/recipe` with the slot's
fresh key, see "Starting a worker", and builds it from standard input with no context:
`docker build --build-arg DEVFLOW_BASE=<base_image> --build-arg DEVFLOW_RECIPE_VERSION=<X-Devflow-Recipe-Version> -t devflow-<project>:<first 12 of the version>-<first 12 of the base> -`,
skipped when that tag exists, so every slot of one version and base shares one build. The base is
the first 12 hex digits of the SHA-256 of the base image's name, since a name holds characters no
tag may; it is in the tag so a new base image builds a new image even of the same recipe, rather
than finding the old one under the version's tag. A refused recipe, `404` or `422`, is the slot's
`failed` problem with Dev flow's detail, such as the line that copies files; a `5xx` or no answer
is `waiting`; a build that fails is `failed` with its last 20 lines. A `setup` slot builds nothing
and runs the base image itself. A `trial` slot fetches the recipe at its trial's commit,
`GET /devflow/api/worker/recipe?commit=<the slot's recipe_version>`, with its fresh key, and builds
it the same way as `devflow/<project>:trial-<first 12 of the commit>`, every time, never skipped
for a tag that is there: the image is that trial's alone. A trial's build that fails, or a recipe
refused, is reported to Dev flow with the build's last 200 lines,
`POST /devflow/api/machine/trials/{trial}/build-failed`, which ends the trial `failed`; reported
while Dev flow is away, it is reported again at the slot's next try, a minute later. Only that is
the recipe's failure: a build that ran and exited with an error, or a recipe refused. Any other
failure to start a trial's worker, a container in the way, `docker run` failing or Docker not
answering, says nothing of the recipe, so it is not reported: the slot is `failed` with why and
tried again a minute later, like any slot, and a trial whose worker never starts ends `lost` (see
"A trial never handed out ends" under "Trying a recipe"). An image built for a trial whose
`docker run` failed is removed at once. A trial slot builds nothing ahead of a replacement: its
image is built when its worker starts.

**Starting.**
`docker run -d --name devflow-<project>-<number> --label devflow.managed=true --label devflow.slot=<id> --label devflow.recipe_version=<version> --label devflow.base_image=<base_image> --label devflow.memory_gb=<memory_gb> --restart unless-stopped --memory <memory_gb>g --shm-size 1g --add-host host.docker.internal:host-gateway -e DEVFLOW_URL=<the worker's address> -e DEVFLOW_PROJECT_KEY <image>`,
named `devflow-<project>-setup` for a setup slot, whose recipe version label is `none` and which
also gets `-e DEVFLOW_BASE_IMAGE=<base_image>`, since no recipe's `ONBUILD` sets it; and
`devflow-<project>-trial` for a trial slot, whose recipe version label is the trial's commit and
which also gets `--label devflow.trial_image=<its image>`. A worker of the program's whose
container has that label has the image removed right after the container, whenever it is removed,
its slot not wanted once its trial ended, gone from Dev flow, or moved to the next trial, never
forced, so Docker refuses one a container still uses; one it could not remove is logged and left. `<project>` is
`project_name` from `sync`. The key is only in the environment the `docker` process is started
with, never in an argument, a file or the log. Before building, the host reads the labels of any
container already named so: one of the program's own whose `devflow.slot` is this slot, or that
has none, left by a run before, is removed; one without `devflow.managed=true` is never removed or
changed, and the slot is `failed`, "A container named devflow-fodr-1 that Dev flow did not start is
in the way", for the owner to remove. One the program started for another slot, such as the worker
of another project with the same name placed on the same machine, is left to its own slot's rules
and the slot is `failed`, "A container named devflow-fodr-1 that Dev flow started for another slot
is in the way"; when that slot is gone from Dev flow, the next reconcile removes it and this slot
starts after it.

**The node beside a copy.** Once a `try` slot's container is listed running, the program asks Dev
flow for its Tailscale key, see "Its address" under "Trying a feature", and starts the node beside
it, `TailscaleNode` and `DockerWorkerHost.StartNode`:
`docker run -d --name devflow-<project>-try-tailscale --label devflow.managed=true --label devflow.node_for=<slot id> --network container:devflow-<project>-try --restart unless-stopped --memory 256m --volume devflow-try-tailscale:/var/lib/tailscale -e TS_AUTHKEY -e TS_USERSPACE=true -e TS_HOSTNAME=try -e TS_EXTRA_ARGS=--advertise-tags=tag:try -e TS_STATE_DIR=/var/lib/tailscale -e TS_SOCKET=/tmp/tailscaled.sock -e TS_SERVE_CONFIG=/tmp/serve.json -e DEVFLOW_SERVE_CONFIG=<the serve configuration> --entrypoint /bin/sh <TailscaleNode.Image> -c '<write it to /tmp/serve.json, then exec containerboot>'`.
The image is `tailscale/tailscale`, named by version and digest in that one constant, pulled with
`docker pull` when it is not there; a new release is taken by changing it. The node shares the
copy's network and nothing else: no port is published, by it or by the copy, so the node is the only
way in, and no file of the machine's is shared, only its state's volume. In userspace it makes no
network device, so the copy's own code gets no route into the owner's network. The serve
configuration, given in the environment and written inside the node, serves HTTPS on 443 at the
node's own name to the copy's `url` on the loopback the two share, `http://127.0.0.1:<its port>`, or
`https+insecure://` for a project on `https`, and never allows funnel. The key is only in the
`docker` process's environment, as a worker's, never in an argument, label, file or the log, and a
failure's lines have every key in them put as `tskey-…`. The node has `devflow.node_for` and no
`devflow.slot`, so it is never taken for a worker; the program lists the nodes with
`docker ps --all --filter label=devflow.node_for`, while a copy is about, asks each running one
`docker exec <node> tailscale --socket=/tmp/tailscaled.sock status --json` until it has a name,
reads `docker logs --tail 12` of one that failed, and removes it with `docker rm -f`, before its
copy's container whenever that is removed, and whenever its copy is not wanted or its container does
not run. A node joins the copy's network as that is when the node starts, and the copy's container
started again has a new one, which Docker does within a reconcile for a copy whose process exits,
and after the machine or Docker starts again. So the program also reads both containers'
`docker container inspect --format {{.State.StartedAt}}` at every reconcile, and removes and starts
again a node whose copy's container started after it did: the copy's container starting again
starts the node again too. The state's volume,
`devflow-try-tailscale`, one for the machine, is never removed: it keeps the node's name and its
certificate from one copy to the next, since Let's Encrypt limits the certificates of one name each
week and a new node for every copy could run out of them.

**The worker's address**, its `DEVFLOW_URL`, is the program's own Dev flow address from
`machine.json`, with a loopback host, `127.0.0.1`, `localhost` or `::1`, replaced by
`host.docker.internal` on the same scheme and port, which `--add-host` makes the machine on Linux
as on Docker Desktop; any other address is given as it is. It is `WorkerUrl`.

**Updating itself.** At each hello, at start and every hour after, the program compares the
`release` hello answers with its own version, `DevFlowRelease`. Equal, nothing happens, `dev`
against `dev` among them. Otherwise `SelfUpdate`:

1. downloads `GET /devflow/machine/devflow-machine-<its runtime>` into the state folder as
   `devflow-machine.update`, hashing it as it writes, in at most 10 minutes;
2. checks the SHA-256 against `X-Devflow-Sha256`, and on macOS signs it ad hoc,
   `codesign --force --sign -`, as the install script does;
3. sets mode 755 and renames it over `devflow-machine` in the state folder, which is atomic on one
   file system and leaves the running program's open file as it was;
4. exits `75`, `EX_TEMPFAIL`, `MachineProgram.Updated`. The LaunchAgent's `KeepAlive` with
   `SuccessfulExit` false and the unit's `Restart=on-failure` start the new program, which says
   hello with the new version.

It only replaces `devflow-machine` in the state folder, and only when it runs from there, so a
program run from anywhere else never overwrites the file that started it; it says so as its
problem. It starts, stops and removes no container: the new program finds its workers by their
labels and goes on reconciling. A download that fails or is refused, a SHA-256 that is not the
header's, a signing that fails or a file that cannot be written keeps the program's file as it
was, removes the temporary one, logs why, and says it in the next hello as `update_problem`, at
most 500 characters, which the Machines page shows. That release is tried again an hour later,
at a hello, and another release at once; a hello on Dev flow's release clears the problem.

**Its exit codes.** `0` done: enrolled, stopped, or removed from Dev flow. `1` Dev flow away while
enrolling, worth trying again. `2` something to fix first: a wrong command, which prints how to use
it, a refused code, a machine not enrolled, a `machine.json` others may read, no `HOME`, or an OS
or architecture Dev flow does not take. `75` updated: the program's file is now Dev flow's release,
and the service manager starts it, see "Updating itself".

**Installing it.** The command "Add a machine" shows,
`curl -fsSL '<address>/devflow/machine/install.sh' | sh -s -- '<address>' '<code>'`, run as the
owner on the machine, within the hour of the code, installs the program as that user and has the
system keep it running, also after a restart. The script is `machine/install.sh`, POSIX `sh` with
`set -eu`, since it is piped to `sh` on macOS and Linux alike, and everything in it runs from
`main` at its end, so `sh` has read all of it before it runs any: a download cut short runs
nothing, and no command it starts can read the rest of it from standard input. In order, it:

1. refuses any machine but macOS arm64 and Linux arm64 and x64, by `uname -s` and `uname -m`, and
   one without `docker` on `PATH`, before it downloads anything, since the program runs the
   workers in Docker;
2. downloads `GET /devflow/machine/devflow-machine-<runtime>` with `curl -fsSL` into a temporary
   file in the state folder, below, and checks its SHA-256, by `shasum -a 256` on macOS and
   `sha256sum` on Linux, each always there, against the `X-Devflow-Sha256` Dev flow answered with
   it, the last one after any redirect; a missing or different one stops it, and nothing it
   downloaded runs;
3. makes it mode 755 and, on macOS, signs it ad hoc, `codesign --force --sign -`, since macOS kills
   an unsigned arm64 binary and the release, built on Linux, cannot sign one;
4. runs `enroll <address> <code>` with it, still under its temporary name, so a refused code
   changes nothing that was installed before, and only then moves it into place as
   `devflow-machine`;
5. installs the service, below, and says where the program, the service and the log are.

A failure stops it with what failed, on standard error, and leaves nothing half installed. Before
the machine is enrolled, a first install leaves no state folder, and a run again leaves the
program, key and service installed before as they were. Once it is enrolled, a failure, such as a
service that will not start, removes the program, its state folder, the key in it, and the service,
and says to remove the machine it enrolled on the Machines page and run the command again with a new
code.

**What it writes where.** The program and its key in the state folder the program itself uses,
`StateFolder`, made with mode 700: `~/Library/Application Support/devflow-machine/` on macOS, and
`$XDG_DATA_HOME/devflow-machine/`, by default `~/.local/share/devflow-machine/`, on Linux, a
relative `XDG_DATA_HOME` ignored as the program ignores it. The program is `devflow-machine` there,
and the key `machine.json`, which `enroll` writes. The service runs `devflow-machine run`, with the
installer's own `PATH`, so `docker` and its credential helper are found as they are in the shell
that ran the command, and is started again when it fails or exits `75` after updating itself, but
not when it exits `0`, as a machine removed on the Machines page does:

- on macOS, a LaunchAgent, `~/Library/LaunchAgents/devflow.machine.plist`, label
  `devflow.machine`, `RunAtLoad`, `KeepAlive` with `SuccessfulExit` false, and
  `EnvironmentVariables` `PATH`, loaded with `launchctl bootout gui/<uid>/devflow.machine`, its
  failure ignored, then `launchctl bootstrap gui/<uid> <plist>`. It runs while the owner is logged
  in, which is how Docker Desktop runs too;
- on Linux, a systemd user unit, `$XDG_CONFIG_HOME/systemd/user/devflow-machine.service`, by default
  under `~/.config/`, with `ExecStart=<program> run`, `Restart=on-failure`, `RestartSec=10` and
  `Environment=PATH=<the installer's>`, each quoted for systemd, then
  `systemctl --user daemon-reload` and `systemctl --user enable --now devflow-machine`. A user unit
  runs only while its user is logged in unless lingering is on, so the script prints
  `sudo loginctl enable-linger <user>` to run once, and does not run it, since it needs root.

**Its log.** On macOS `~/Library/Logs/devflow-machine.log`, both of its outputs, the plist's
`StandardOutPath` and `StandardErrorPath`; on Linux the journal,
`journalctl --user -u devflow-machine`.

**Running it again**, with a new code from "Add a machine", replaces the program with the one Dev
flow serves now, enrols with the new code, which writes a new key, and stops the service and
starts it again on the new program. So it is also how a machine is moved to a new key. Enrolling
makes a new machine on the Machines page; the old one stays, offline, until it is removed there,
which ends its key.

**Uninstalling.** `curl -fsSL '<address>/devflow/machine/install.sh' | sh -s -- uninstall`, or
`sh install.sh uninstall`, stops and removes the service, the program and the state folder, the
key with it, and on macOS the log, each step's failure ignored where there is nothing to remove,
so it also ends well on a machine with nothing installed. It says to remove the machine on the
Machines page too, which ends its key and, by its slots, its workers' keys, and that the worker
containers it started are left, with the command that removes them,
`docker rm -f $(docker ps -aq --filter label=devflow.managed=true)`.

**Served by Dev flow**, without a user, a key or a cookie, since a machine has no key before it is
enrolled and neither file holds anything secret; outside `/devflow/api/machine/`, so no machine
route is ever open without a key. `MachineDownloads` and `MachineDownloadEndpoints`, the paths in
`MachineApi`:

- `GET /devflow/machine/install.sh`, the script, as `text/x-shellscript`, from
  `machine/install.sh` beside the app, which Dev flow's project copies there from
  `devflow/machine/install.sh` on every build and publish, so the dev stack and the tests serve it
  too;
- `GET /devflow/machine/devflow-machine-<runtime>`, for `osx-arm64`, `linux-arm64` and `linux-x64`,
  as `application/octet-stream` with `X-Devflow-Sha256`, its SHA-256 in lowercase hex, computed
  once when Dev flow starts by reading each file through, and served from disk, since three
  self-contained programs are too large to hold in memory. Any other name is `404`, and so is a
  program the build does not hold: only Dev flow's image has them, so a test build and the dev
  stack answer `404` for all three.

Both with `Cache-Control: no-store`, since both change with every release, and left out of the API
description, like the page's files. Through the proxy they are reached only where Dev flow is, on
the tailnet; see "Security decisions and accepted risks" in `docs/devflow-architecture.md`.

**Built with Dev flow.** The `machine` stage of `devflow/Dockerfile` publishes the program for the
three runtimes, as "Publishing" below does, with `-p:DevFlowRelease=$DEVFLOW_RELEASE`, the build
argument `infra/hosted/compose.yaml` passes as `${PLATFORM_RELEASE:-dev}`, the same value Dev flow
is given as `DEVFLOW_RELEASE`, so the program a machine downloads is always its Dev flow's release.
They land in `/app/machine/` beside the script. The release script is unchanged.

**Publishing.** One self-contained file for each machine it runs on, its version the MSBuild
property `DevFlowRelease`, `dev` unless given, as its `InformationalVersion`:

```zsh
dotnet publish src/DevFlow.Machine -c Release -r osx-arm64 -p:DevFlowRelease=<release> -o <folder>
dotnet publish src/DevFlow.Machine -c Release -r linux-arm64 -p:DevFlowRelease=<release> -o <folder>
dotnet publish src/DevFlow.Machine -c Release -r linux-x64 -p:DevFlowRelease=<release> -o <folder>
```

The project file is the worker's, `RuntimeIdentifiers`, invariant globalization and the single
file analyzer off, for the reasons in "Publishing" under "The worker".

**Its tests** are `tests/DevFlow.Machine.Tests/`, run by the same `dotnet test` as Dev flow's own,
with the same two database strings. They run the program in process against Dev flow's routes, a
`DevFlowLine` between them recording each call and able to make Dev flow away, on a fake clock,
`WatchedClock`, that a test moves only once the program waits; and against `FakeDocker/docker`, a
script put first on the program's `PATH` that answers from files a test writes and records its
arguments. `MachineEnrollTests` checks `enroll` and the key file, `MachineRunTests` `run`, its
waits and its exits and that a slot's state reaches the Workers card, `DockerCliTests` the seam,
`SelfUpdateTests` updating itself, against Dev flow's download route in process and
`FakeCodesign/codesign`, a script put first on the program's `PATH` that signs or fails as a test
says, `ReconcilerTests` the reconciler against `FakeWorkerHost`, replacing a worker that is not
current among it, `BaseImageTests` building the base image from Dev flow's context and removing the
old ones, against the fake `docker` and the context route in memory, `DockerWorkerHostTests` building, building ahead, starting, a container in the
way and removing a project's unused images against the fake `docker`, which checks the key reaches its
environment and none of its arguments, `WorkerUrlTests` the worker's address, `TrialTests` a trial built from its commit's recipe,
started, and removed with its image once its check ended, and one whose image fails to build
reported with its last 200 lines, against Dev flow in process and the fake `docker`, and
`MachinePublishTests` that it publishes as one file for each runtime, by the file's header and
machine, and that Dev flow's image publishes it for the three with the release,
`DevFlowsImageHoldsThePrograms`. `InstallScriptTests` run `install.sh` with `sh` against
`FakeInstall/fake`, copied under the name of each command the script runs that touches the machine
or the network, `uname`, `curl`, `shasum`, `sha256sum`, `codesign`, `launchctl`, `systemctl` and
`docker`, which answers from files a test writes and records its arguments, on a `PATH` of the
fakes and the plain tools the script needs, with a `HOME` of the test's own; the program it
downloads is a script that records how it was run and writes `machine.json` as `enroll` does.
`MachineDownloadTests`, in Dev flow's own tests, check the two download routes.

## Starting a worker

A worker runs in a container built in three layers: the **base image**, built on each machine from
what every release of the platform packs; the project's **recipe**, its `.devflow/Dockerfile`, which adds the project's own
tools on top; and the worker, started from that image with a key of its slot's own. The machine
program builds and starts it, on each machine the project is placed on, as `sync` tells it, see
"Reconciling", "Building" and "Starting" under "The machine program", and "Where a project's
workers run". Nobody starts a worker by hand: placing the project in its Workers card is all, and
the card shows each slot as it starts, builds, runs, waits or fails. A container of the worker's
name that the program did not start, without `devflow.managed=true`, is never touched; the slot
says it is in the way, and the owner removes it, `docker rm -f <name>`, on that machine. A worker
on an old recipe, base image or memory is rebuilt and replaced by its machine, once it has finished
its card, see "Replacing" under "The machine program". Why it is built so is "Workers" in
`docs/devflow-architecture.md`.

**The base image** is `worker.Dockerfile`, named `DEVFLOW_WORKER_IMAGE`. Each machine builds it
itself, the first time a slot there needs it, from the build context Dev flow serves: the
`worker-context` stage of `devflow/Dockerfile` packs `worker.Dockerfile` and every path it copies,
at their paths in the repository, into Dev flow's image at each release, as
`/app/worker-context.tar.gz`, so it is built from the same commit as the Dev flow that names it; see
"The base image" under "The machine program". The release builds no image of it. On the dev stack,
whose Dev flow packs no context, it is built from the repository root,
`docker build -f devflow/worker.Dockerfile -t platform-hosted/devflow-worker:dev .`. The packed
paths are held to the Dockerfile's `COPY` sources by `BaseContextTests`, so adding a `COPY` to
`worker.Dockerfile` without adding its source to the stage fails there. Its build stage publishes `DevFlow.Worker` as one self-contained file
for the build's architecture. Its final stage is `node:26-trixie-slim` with `git`,
`ca-certificates`, `jq`, `procps`, `util-linux` and Claude Code 2.1.325, installed with `npm ci`
from `worker/package-lock.json`, which pins it with its integrity, and on `PATH` as `claude`; and
Playwright 1.65.0, the version `e2e/` pins, from the same lock and on `PATH` as `playwright`, with
Chromium and the system packages it needs installed at build time by
`playwright install --with-deps chromium` into `/ms-playwright`, root's, mode 755, which `agent`
reads and cannot change, so one job cannot leave a browser that fakes the next job's pictures; the
image sets `PLAYWRIGHT_BROWSERS_PATH` to it, and the worker gives it to the agent's process, whose
environment it builds from nothing. Two users are in it:

- root runs the worker program, the image's entrypoint, `/usr/local/bin/devflow-worker`, and keeps
  a job's secrets in `/run/devflow/`, mode 700, owned by root;
- `agent`, uid 1000, home `/home/agent`, runs Claude Code, the project's check and its start, which
  the worker starts with `setpriv --reuid agent --regid agent --init-groups` and an environment it
  builds from nothing, and owns the working copies under `/work`, the image's working directory.

Claude Code adds a `Co-Authored-By` trailer to every commit and a line to every pull request unless
told not to, so `/home/agent/.claude/settings.json` sets
`{"attribution": {"commit": "", "pr": "", "sessionUrl": false}}`: the `attribution` setting, which
replaced the deprecated `includeCoAuthoredBy` in Claude Code 2.0.62, and where an empty string
hides each. The image also turns two build arguments a project's build passes into the variables
the worker reports in `hello`, with `ONBUILD`: `DEVFLOW_BASE` becomes `DEVFLOW_BASE_IMAGE`, and
`DEVFLOW_RECIPE_VERSION` stays itself.

Its test is `tests/image/base-image.test.sh`, which `infra/hosted/check.sh` runs: it builds the
image under a tag of its own, never the hosted name, and checks that `agent` cannot list or read
`/run/devflow/`, nor read root's environment through `/proc`, that the worker runs, that
`git-upload-pack` is on the agent's `PATH`, that `claude --version` answers 2.1.325, that `git` and
`node` run, that the attribution is off, that `playwright --version` answers 1.65.0 and, as
`agent` in an environment of `HOME`, `PATH`, `LANG` and `PLAYWRIGHT_BROWSERS_PATH`,
`playwright screenshot --full-page` of a page node serves on `localhost` writes a PNG at the size
asked for, while `/ms-playwright` stays root's and unwritable by `agent`, that `agent`, in the
environment Claude Code is given, starts a page project and takes both its pictures with the
commands the developer's brief gives, see "Screenshots", and that a recipe built
FROM it reports its base and version. From the repository root, with Docker running:

```zsh
bash devflow/tests/image/base-image.test.sh
```

**The format of `.devflow/`**, in the project's own repository, on its default branch:

- `.devflow/Dockerfile`, the recipe: it begins `ARG DEVFLOW_BASE` and `FROM ${DEVFLOW_BASE}`, and
  installs what the project's check needs with `RUN`, as root. It is built with no context, so it
  cannot `COPY` or `ADD`, and Dev flow refuses one that does: the project's own packages are
  installed by its check, in each card's working copy.
- `.devflow/project.json`, how a card is checked and the project started:
  `{"version": 1, "check": "<command>", "start": "<command or empty>", "url": "<http://localhost… or empty>", "check_paths": ["<path prefix>"], "pictures": "<folder>", "login": {"user": "<user>", "password": "<password>"}}`,
  every field there but `check_paths`, `pictures` and `login`, which may be left out, and no other. Its schema is
  `contracts/devflow/project.schema.json`, and `ProjectFile` in `src/DevFlow/Setup/` reads it by
  the same rules; it is Dev flow's own, never sent to the worker. Dev flow reads it when it hands
  out a job, which carries its `check`, `start`, `url` and `pictures`; how `start` and `url` are
  used, and what `start` must do, is "Screenshots". `check_paths` lists the paths outside `.devflow/` the
  check runs, such as `scripts/devflow/`: each a prefix from the repository's top, compared with a
  changed file's path whatever its case, a folder ending in `/`; absent is none, so `version`
  stays 1. An entry is written with no space at either end and no control character, does not
  start with `/`, never holds `\`, and holds no empty, `.` or `..` folder, the rules a `wait_paths`
  pattern keeps, `ProjectFile.CheckPathPattern`; one that does not is refused naming it. The merge
  check holds a card changing a file under one, or under `.devflow/`, for the owner on every
  setting, rows 31 to 33 of "The merge check", and the setup run writes the list, as its brief,
  `Briefs/setup.md`, asks. `pictures` is the folder, from the repository's top, that the check
  leaves its pictures in, such as `e2e/screenshots/`, by the same rules as a `check_paths` entry
  and refused naming it as one is; absent is none, everything as before it, and `version` stays 1.
  With it, a card's pictures come from the worker's own check and the project is not started for
  them, see "From the project's own tests" under "Screenshots". The setup run writes it only when
  the project's check already saves pictures at both sizes.
  `login` is the made up account the project's `start` creates when `DEVFLOW=1`, which a copy of a
  feature is tried with, see "Trying a feature": an object of `user` and `password` and nothing
  else, each text of 1 to 200 characters, `ProjectFile.MostLogin`; absent is none, and `version`
  stays 1. It is shown to whoever tries the copy, so it is no secret, and must never be one: never
  a real account, never a password used anywhere else.

**What a check may rely on**, besides a clean clone of the commit it checks run as `agent` with
the project's values, `HOME`, `PATH`, `LANG` and `CI=true`, see step 7 of "A build job" under "The
worker":

- `DEVFLOW_BASE_COMMIT`, the commit a card's branch was made from, present in the clone, so the
  check can scope itself to what the card changed, `git diff "$DEVFLOW_BASE_COMMIT"...HEAD`, as the
  platform's own `scripts/dev/gate.sh` scopes with the merge base. It is not set on a check of the
  recipe or a trial, which are no card's, and a check must then check everything.
- `DEVFLOW_CACHE_DIR`, a folder the agent owns that outlives the job on its worker, so the check
  can keep its build caches there between checks. It starts empty whenever the worker is rebuilt,
  for a new recipe, or replaced. It is a hint: Dev flow never reads it, a check that does not trust
  it ignores it, and the project's CI on GitHub stays the clean, independent check.
- At most the project's `check_minutes`, "Longest check, minutes", 30 by default and up to 120,
  after which the check is ended and fails.

**The recipe route**, `GET /devflow/api/worker/recipe`, in `src/DevFlow/Recipes/`, under the
worker scheme, so reached with a slot's key, which the machine program fetches it with before it
builds the slot's worker: the key's project's `.devflow/Dockerfile`, from `FolderFile`, read as the app at the
project's setup version, the newest commit of the default branch that changed anything under
`.devflow/`, its recipe or its `project.json`, as `text/plain` with
`X-Devflow-Recipe-Version: <that commit>`, `X-Content-Type-Options: nosniff` and
`Cache-Control: no-store`. It records the commit as the project's `recipe_version`, whose column
keeps its name though it is the version of the whole folder. With `?commit=<a full commit id>`,
40 or 64 lowercase hex digits, it answers the `.devflow/Dockerfile` of that commit instead, read as
the app at it, with the commit in `X-Devflow-Recipe-Version`, by the same rules, and records
nothing: a commit is no version of the project's default branch. That is what a trial's worker is
built from, see "Trying a recipe". Another text as `commit` is `422` naming it; a commit the
repository does not have, or without the file, is `404` "This repository has no such commit, or no
.devflow/Dockerfile at it". A line beginning
`COPY` or `ADD`, in any case, alone or after `ONBUILD`, after continued lines are joined, comment
lines inside them dropped and the `escape` directive honoured, is `422` with `line` and a detail
naming it; text that is not UTF-8, or over 64 KB, is `422` too; no file is `404` "This repository
has no .devflow/Dockerfile"; GitHub not answering is `503`.

**The address a worker calls** is no setting: the machine program derives it from its own Dev flow
address, see "The worker's address" under "The machine program".

**Memory.** Each worker is given the project's memory per worker, 2 GB unless changed, which
`sync` answers as `memory_gb`; one run of a real task peaked at 1.05 GiB. On the Mac mini, with
Docker's 8 GB, run at most two workers beside the hosted copy until its memory has been measured.

**A worker that needs a rebuild** runs another version of the recipe than Dev flow last read, or
another base image than `DEVFLOW_WORKER_IMAGE`. It gets `204` from `jobs/next`, so no new work, a
card it is on finishes, and its row on the page shows "<project>'s recipe has changed: its machine
rebuilds it" or "A new base image was released: its machine rebuilds it". Nobody runs anything:
its machine has built the new image meanwhile, and once the card is done it removes the worker and
starts a new one on the new image, see "Replacing" under "The machine program". The recipe's version,
the setup version, so a commit changing only `project.json` asks for a rebuild too, is
recorded by the recipe route and by the loop each time it reads the project; GitHub not answering
keeps the last, and a default branch without the recipe clears it. A project whose recipe has not
been read judges its workers by their base image alone. The comparison is in SQL, in
`WorkerStore`, so the workers' namespace compares no strings, which the constant time test checks.

## Setting up a project

A project hands out no card until its setup has been tried. A recipe can also be tried at any
commit, before it is merged, see "Trying a recipe" below; what follows is the default branch's. Every version of its `.devflow/`, the
newest commit of the default branch that changed anything under it, is checked once, by a job a
worker built from that version runs, before that worker takes any other job. Why it is built so is
"Setting up a project" in `docs/devflow-architecture.md`. The code is `src/DevFlow/Setup/`, the
worker's side `src/DevFlow.Worker/Build/BuildJob.Checking.cs`.

**A valid `.devflow/`** is both files on the default branch, `.devflow/Dockerfile` by the recipe
route's rules and `.devflow/project.json` by its schema, `SetupFiles.Problem`. Each read of the
project records whether it is, `projects.devflow_valid`, and why not, `devflow_problem`, from
`migrations/0043_setup_runs.sql`; null before the first read, which hands out no setup on a guess.
Missing or invalid, the project's first step is the setup run. The read also records when it asked
the code host, before its first question, `devflow_read_at`, from
`migrations/0088_devflow_read_at.sql`, and is recorded only when it is not older than the one
recorded, `SetupRunStore.DevflowRead`. A setup merged at or after that moment,
`SetupRunStore.MergedSinceRead`, makes what is recorded older than the merge: from the minute that
follows the merge until the default branch is read again, no new setup is handed out on
`devflow_valid`, and no setup's pull request is opened, so a worker that asks in between gets
nothing. A read after the merge that finds `.devflow/` still not valid starts a new setup, as
before, and a failed check sent back starts one whatever was merged.

**A setup no longer needed stops.** The read that records `.devflow/` valid stops, in its
transaction, every setup neither done nor stopped that was not sent back from a check of the
current version, "Not needed: .devflow/ on the default branch is valid", `SetupRunStore.NotNeeded`,
as when `.devflow/` was written by hand while a setup ran. No pull request is opened for it, a run of
it that ends later leaves it stopped and asks for no trial, and nothing of it waits for the owner.
Its branch, and any pull request it has, are left as they are.

**The setup run** is done by a worker started from the base image itself, with no recipe and no
build, in the project's setup slot: its machine's program starts it with the slot's key, as it
starts any worker, see "Starting a worker".

**The setup slot.** While the project has no valid `.devflow/` on its default branch, no
`recipe_version`, it wants one slot of kind `setup`, number 1, on its first placed machine by
`placed_at`, a placement of 0 not counting, and no worker slot; once it has one, the setup slot is
kept but not wanted, and its placed workers are. Removing that machine moves it to the next placed
one. A project placed nowhere wants nothing, its setup answer's `placed` is false, and its setup
step and its Workers card say to choose where its workers run; placed, its setup answer's
`setup_machine` names the machine the setup slot is wanted on, and the step says "A setup worker
starts on <machine>." See "Where a project's workers run" under "Workers".

The setup worker reports the base image it runs. Its image sets no recipe version, so it reports `unset`, `WorkerApi.NoVersion`. A worker
with no recipe version is handed only a setup's jobs, `SetupRunStore.NextKindSql` as `RunDecision` reads it, while its project's
`.devflow/` is not valid, and otherwise nothing, needing a rebuild, `recipe`, as a worker on an old
recipe does; it is never handed a check. Its jobs need the Claude login, as a card's do.

- **The run**, kind `setup`: no card, `devflow/setup`, or `devflow/setup-<k>` for the project's
  `k`th setup, made from the default branch, the brief `Briefs/setup.md`, the form
  `contracts/devflow/setup.schema.json`, an empty `check`, the building model, the project's limits
  and a key that pushes. The worker runs the agent, commits what it left and pushes, and runs no
  check, see "The worker".
- **The check it asks for fits.** The brief asks for a check that runs only what a change can reach,
  read with `git diff --name-only "$DEVFLOW_BASE_COMMIT"`, and runs everything when it cannot tell
  what a path reaches or the variable is unset, as on the check of the recipe and a trial; that
  reuses the project's own CI scoping, a paths filter or a script mapping paths to jobs, when it
  finds one; and that keeps its build caches under `DEVFLOW_CACHE_DIR`, a cached result reused only
  under a key of every input that can change it, never from the cache alone, as `scripts/dev/gate.sh`
  keeps its own. Scoping is a speed-up, never a weaker check. What the two variables are is "What a
  check may rely on" under "Starting a worker". Since the check of the recipe and a trial run
  everything, it asks for `proposed.check_minutes` when a full check would need more than 30
  minutes, and for what needs more than 120 to be said in `unsettled`. Until the settings step is
  done, a trial and the check of the recipe run under the longer of the saved `check_minutes` and
  the one the newest setup run that succeeded proposed, `SetupRunStore.RecipeCheckMinutes`, both
  their job's `limits` and their run's `run_minutes`: the pull request that shows the proposal opens
  only after a trial passed, so under the saved 30 a check that needs 45 would never reach the step
  that accepts it. Nothing is saved by it, and once the step is done, the saved one is the limit,
  even below the proposal; the brief tells the agent so.
- **The report**, `DevFlow.Protocol`'s `SetupReport`: `summary`; `proposed`, `preset`
  (`fully_automatic`, `guided` or `only_i_merge`), `why`, `paths` and `check_minutes`, the longest
  check it proposes, 31 to 120, or null when a full check fits the default 30, the one field of an
  agent's form that may be null, still written every time; `variables`, each `name` and
  `why`; `unsettled`, each `kind`, `real_secret`, `containers_in_tests`, `macos_needed` or `other`, and
  `detail`; a build's `decisions`, only the decisions it made; `replies`, a build's report's form,
  each `to` and `answer`, see "A reply names a label", empty on a first setup; and `handover`.
  `SetupReport.Schema()` writes the schema, pinned by the worker's `SetupFormTests`. A setup's
  report stored before it had `replies` is read with none, and one stored before its proposal had
  `check_minutes` with null.
- **What it pushed is validated** by the result route, before the run is judged: both files are
  read as the app at the commit it names, and the result is recorded as its check,
  `Dev flow's validation of .devflow/`, exit 0 or 1 with why; GitHub not answering is `503`, and the
  worker sends the result again. A failure in the setup, a report out of its form, nothing pushed and
  a validation that failed each run it again once, a fix that leaves the branch where it was handed
  being none of them, "Failed once, so it runs again", and stop it the
  second time in a row, as a card's do; a failure outside puts it back and makes the project wait.
- **It is tried**, once what it pushed is valid: the setup is `trying`, "Written, and valid; a
  worker built from its recipe runs the project's check next", and a trial of its head is asked for
  in the transaction that records the run, `TrialStore.AskIn`, see "Trying a recipe" below; its
  newest trial is `setups.trial_id`, from `migrations/0082_setup_trials.sql`. A head whose newest
  trial passed is not tried again, as when a fix argued and left the branch where it was; a head that
  moved is. Every way a trial ends moves the setup trying it, `SetupRunStore.TrialEnded`, in the
  transaction that ends it: passed, its pull request opens next, or, open already, the head goes to
  review; failed, a check that exited other than 0, an image that did not build or a `project.json`
  that could not be read, a fix round as a card's failed check starts one, "Round n of m: the trial
  of its recipe failed; a fix runs next", counted against `fix_rounds_card`, and once they are used
  up it stops, "Fix rounds used up"; lost, no verdict on the recipe, the same head is tried once
  more, and the second lost in a row stops it, "The trial was lost twice in a row: <why>". The fix's
  brief has "The trial that failed" under "What to fix", with the commit, the exit code and the
  trial's last 200 lines fenced as output; `setups.fix_trial_id`, from
  `migrations/0083_setup_trial_fixes.sql`, names the trial it answers. The order is the setup run,
  the validation, the trial, the review, then the owner.
- **Its pull request**, on the minute, `SetupLoop`: opened as the app from its branch into the
  default branch, titled "Set up Dev flow", its body `SetupText` with the summary, what it could not
  settle, what it proposes with the longest check when it proposed one, the values its tests need,
  its decisions, the validation and the trial,
  "Tried on <worker>: passed in <n> min", every text made safe as a card's is, and rewritten after
  each fix. It opens only once what it wrote is valid and its head passed a trial, and its body is
  written only from a head that did, so the owner never sees an untried recipe: one that stopped
  before then has none, and is run again from its step.
- **Reviewed and fixed like a card's**: a `review` job, the setup's pull request as its card,
  `Briefs/setup-reviewer.md`, which also asks whether the recipe installs only what the check and
  the start need, and whether the check scopes, runs everything when it cannot tell and keys its
  caches by their inputs, a scope that skips what it cannot place or a result trusted from a cache
  alone being blocking, the reviewing model, a key that only fetches; `changes` starts a fix round, a
  `setup` job with `to_fix`, in the project's `fix_rounds_card`, and its rounds used up stop it. A
  fix that succeeded is tried when it moved the branch, and then, or at once when its head was
  tried and passed already, goes back to review, and its head is reviewed again once no review of
  it was recorded since that fix ended.
  Its fix brief is a card's "What to fix", with each finding and comment under its label, and its
  report answers them in `replies`, checked as a card's fix's are, see "The replies are checked"
  under "Fixing"; `decisions` keeps only real decisions. Its re-review's `review/earlier.json`
  carries each round's labels and its fix's replies, as a card's does.
  The run's kinds in the database are `setup` and `setup_review`.
- **It always waits for me.** Approved, it is `waiting_for_owner`, "Approved; it waits for you to
  merge it", whatever the settings: the merge check reads only cards. I merge it from the step,
  `POST /devflow/api/projects/{id}/setup/merge` with `{"head_commit"}`, as myself with my linked
  token, refused as a card's merge is, or on GitHub; the minute follows it, merged is `done`, closed
  is stopped, "The pull request was closed".
- **Stopped**, my comment on its pull request, by a trusted account, after it stopped, runs it again
  as a fix with the comment, or opens a new pull request from the same branch when the old one
  closed. One that stopped before it had a pull request, whatever stopped it, has nothing on GitHub
  to comment on, so my comment from its step, `POST /devflow/api/projects/{id}/setup/run-again`,
  runs it again the same way: a fix of its branch when a run pushed to it, a first run again when
  none did, with the comment in its brief, its failures counted afresh, "You commented on it; it
  runs again next". A run under way when its pull request closes leaves it stopped, "The pull
  request was closed", until my comment there.

The table, `setups`, guarded like every scoped one: one row per setup, `(project_id, number)`,
its branch, state (`queued`, `trying`, `checking`, `reviewing`, `fixing`, `waiting_for_owner`,
`stopped`, `done`), reason, pull request, which every state but `queued`, `trying`, `checking`,
`fixing` and `stopped` has, fix rounds, the comments and the failed trial its next run answers, its
newest trial, which a setup `trying` always has, and its failures in a row, its runs' and its lost
trials'; at most one not done per project. `runs.setup_number` names a setup's runs.

**The settings step.** After the setup's pull request and before a worker on the recipe, the
owner accepts the settings the newest setup run that succeeded proposed, its `proposed` preset and
paths, or saves the settings on the settings page, under "Edit settings"; either does the step, once, `project_settings.accepted_at`, from
`migrations/0044_settings_step.sql`. "Accept" fills in what the preset covers over the settings as
saved, as the settings page's presets do, sets `wait_paths` to the proposed paths and
`check_minutes` to the proposed one, keeping the one saved when it proposed none, and saves them
through `PUT /devflow/api/projects/{id}/settings`; nothing is stored as a preset. The step waits,
`settings_waits` on the setup route, `SetupStore.SettingsDueSql`, only once the setup is behind it:
`.devflow/` is valid on the default branch, so the setup's pull request merged, and no setup sent back
from a check of its version is under way. The first save of the route while it waits, whatever it
changes, marks the step done; a save before then is kept but does not, so the proposal is still put.
The page offers the step only while it waits. A project with no setup run, one whose `.devflow/` was
valid when it was connected, has no proposal, and its step asks for the settings page to be saved once. Until the step is done the project hands out no reading or build, `JobStore.NextKind`,
though its check and its setup runs go out before it; every project connected before the migration,
Fodr and the registered ones among them, starts with it not done. In the fake mode the fake worker
takes the settings as accepted before it asks for a job, unless `settings_wait` is true, and the
tests' harness does the same unless a test of the step turns `SettingsAccepted` off.

**Sending a failed check back.** On the newest check of the project's version, failed, while no
check of it runs and no setup is under way, `can_send_back`, the step offers "Send back with a
comment". The owner's comment starts a new setup from the default branch on the next free
`devflow/setup-<k>`, numbered after the project's last. Dev flow reads both files of `.devflow/` as
the app at the commit checked and keeps them on the setup with the comment and the check, from
`migrations/0045_sent_back_setups.sql`; every run of that setup, its fixes too, has a section "Sent
back" in its brief with the files, the check's exit code and output and the comment, each fenced,
the comment as the owner's input. The setup is needed, `SetupRunStore.SentBackPending`, until it is
done or the project's version changes, so its jobs go to the worker started from the base image,
which is not told to rebuild meanwhile; its pull request is the setup's, opened, reviewed, fixed and
waiting for the owner as above. A check sent back is listed no more under "Setup" on "Waiting for
you"; the setup run is, once it waits or stops. The owner's comment on GitHub is not read for this,
since a check has no issue or pull request of its own.

**The check job**, kind `check`, handed out by `jobs/next` to a worker whose version has no check
that passed, when no check of that version is running and its newest check, if any, failed and
the owner asked for another; a worker on a version whose newest check failed gets `204` until then
or until the version changes. It comes before the Claude login is looked at, since it runs no
agent: its `card` is null, its `brief` and `model` empty, its `credential` null and its
`report_schema` null; `branch` and `base` are the default branch, `to_check` holds `version`, the
worker's, and `commit`, the default branch's head as read with `BranchHead` when it was handed out,
and `check`, `start` and `url` come from the default branch's `project.json`, with a key that only
fetches and `limits.minutes` and `limits.check_minutes` the project's `check_minutes`, 30 by
default. The worker clones the repository, names `to_check.commit` as the
branch in its own repository, runs the check as `agent` on a clean clone of it with `CI=true`, as a
build's check runs, for at most those minutes, and, when it passed and `start` and `url` are set,
starts the project from another clean clone and takes its address at both sizes as "Screenshots"
takes a page, named `<page>-desktop` and `<page>-phone` from the address's path. Its result is
`succeeded` when the check ran, whatever its exit code, with `report` null, `check` required and
`head_commit` null, and `pictures`, each `{"name", "png"}`, a PNG of at most 5 MB in base64, at most
two, each named in `screenshots.names`; a key that only fetches pushes nothing, so the pictures go
to Dev flow. `pictures` on any other job is `422`. Anything that stopped the check from running is
`failed`, outside: the run is `failed_outside_card`, nothing is recorded for the version, and the
project waits as "Stops" has it; a check lost with its worker is put back the same way. A check
that ran with `0` ends `succeeded`, any other exit code `check_failed`.

**What is recorded**: `recipe_checks`, one row per check that ran, its run's id, the project, the
version, the commit, whether it passed, its exit code, its last 200 lines, its pictures' names or
why there are none, when, and `again_at`, when the owner asked for another after it failed; and
`recipe_check_pictures`, each picture's bytes under its check and name. A version counts as checked
once one check of it passed. A project is `setting_up` until any version has passed and its
settings step is done, then `registered`; a later version that fails holds back only its own
workers. Every project connected before this, Fodr among them, starts `setting_up` and is checked
once. The migration is
`migrations/0042_recipe_checks.sql`, which also lets a run of kind `check` name neither card nor
feature and adds `runs.recipe_version` with one check of a version under way at a time.

**A project's values.** What the project's tests or its start need, a throwaway value or a key made
for the automation with a low limit, never production's, as the spec's round 3 has it, which the
owner gives on its page; the setup run lists them in its report's `variables`. Each is a row of
`project_values`, from `migrations/0046_project_values.sql`: the project, its user, the name, the
value sealed by the vault, `Vault.SealProjectValue`, bound to the user, the project and the name, and
`set_at`, when it was last given; guarded like every scoped table, and gone with its project. No
route ever answers a value once given. The code is `src/DevFlow/Values/`.

- **A name** is `[A-Z_][A-Z0-9_]*`, at most 100 characters, and not reserved: not beginning with
  `DEVFLOW_`, `CLAUDE_`, `ANTHROPIC_`, `GIT_` or `PLAYWRIGHT_`, nor `PATH`, `HOME`, `LANG`, `USER`,
  `SHELL` or `TERM`. The worker's own variables, such as `CI` for the check and `DEVFLOW` for the
  start, win over a value of the same name.
- **A value** is 8 to 4,096 characters with no line break or NUL, kept exactly as given: a shorter
  one could not be scrubbed without scrubbing ordinary words, so the field says to choose a longer
  throwaway value.
- **The values step**, `values`, after the settings and before a worker on the recipe, is done when
  each variable the newest setup run that succeeded listed has a value, and when it listed none, as
  for a project whose `.devflow/` was valid when it was connected. A listed name the values do not
  take, lowercase or reserved, is shown with why and does not hold the step back. The owner may give
  values it did not list. The step holds nothing back: a check runs whether or not it is done, and
  fails, to be sent back or checked again, when its tests need a value not given.
- **Carried** by every job that runs the project's code, a build, a fix, a conflict, a feature's
  fix, a setup and a check, in its `values` beside the Claude token, opened in the transaction that
  takes the work, `ProjectValues.Open`; a reading and a review run none of it and carry an empty
  list, see "Jobs" and "The worker".
- **Scrubbed** from everything Dev flow stores and posts by `ValueScrub`, in `DevFlow.Protocol`, the
  one function Dev flow and the worker both use: each known value, as itself, URL-encoded, with its
  hex in either case and a space as `+`, and in standard and URL-safe base64, whole and at each of the
  three alignments it can have inside a longer encoding, such as `user:value` in a Basic header,
  becomes `[value of NAME]`. Dev flow scrubs everything a worker sends before storing it, in
  `JobEndpoints.Complete`, which the result route and the fake worker both record through, with the
  project's values as they are when the result comes: the report, a reading's and a verdict's among
  them, the failure's reason, the check's output and its failures, the auth method, Claude's usage,
  the standard error, the refused actions, the pictures' note and a conflict's remerge diff, a text with a limit
  cut to it after. Everything it posts on GitHub goes through `ScrubbingCodeHost`, the `ICodeHost`
  every part of Dev flow is given, the code host itself behind it under the key `unscrubbed`: a pull
  request's title and body, a comment, as the app or as the owner, an issue's title and body and a
  bringing in's commit message are scrubbed with the values of the user's projects on that
  repository before they are posted. A failed CI job's log, which Dev flow reads from GitHub
  itself, is scrubbed with the project's values before anything of it is stored, see "Why CI failed
  is read" under "The merge check". The worker scrubs what it sends and logs as well, with the
  values its job carried. A picture's bytes are not text and are not scrubbed. Why, and the risk
  accepted, is "Security decisions and accepted risks" in `docs/devflow-architecture.md`.

**The routes**, under the `Api` policy:

- `GET /devflow/api/projects/{id}/setup`: `{"state": "setting_up" or "registered", "steps": [{"step", "done"}], "check": … or null, "checking"}`.
  The steps in their order: `setup`, a valid `.devflow/` on the default branch; `recipe`, a version
  of `.devflow/` read from the default branch; `settings`, the settings accepted or saved once;
  `values`, each variable the newest setup run that succeeded listed has a value, see "A project's
  values" above; `worker`, a worker built from that version said hello; `check`, a check of that
  version passed. It also answers `proposal`, the
  `preset`, `why`, `paths` and `check_minutes` the newest setup run that succeeded proposed, or
  null, and
  `can_send_back`. It also answers `problem`, why `.devflow/` is not valid, or null;
  `placed`, whether it is placed on a machine with at least one worker; `setup_machine`, the machine
its setup slot is wanted on, or null; and `setup`, the newest setup run with its state, reason, pull request, head,
  newest report in its form, the review of its head and `trial`, its newest trial, or null: `state`,
  `commit`, `worker`, `started_at`, `ended_at`, `minutes`, rounded to the nearest and at least 1, and
  `exit_code` and `output` once it ended. `check` is the newest check of
  the project's version, or of any before it is known, with `id`, `version`, `commit`, `passed`,
  `exit_code`, `output`, `pictures`, `pictures_note`, `checked_at` and `again_asked`; `checking`
  says a check of that version runs, `check_worker` names the worker running it, as the Workers
  card does, and `check_started_at` is when its run began, both null when none runs.
- `POST /devflow/api/projects/{id}/setup/check-again`: `204`, and the next worker on that version
  that asks is handed another check; `409` when the newest check did not fail or another was
  already asked for.
- `POST /devflow/api/projects/{id}/setup/run-again` with `{"comment"}`: `204`, and the setup that
  stopped before it had a pull request runs again with the comment; `422` for a comment missing,
  empty or over 10,000 characters, as a send back's; `409` when the newest setup has not stopped, has
  a pull request, is running, or the project no longer needs one.
- `POST /devflow/api/projects/{id}/setup/send-back` with `{"comment"}`: `204`, and a new setup
  run is queued with it, as above. In order: `404` for a project the caller does not have; `422` for
  a comment missing, empty once trimmed or over 4,000 characters; `409` when it is not offered, the
  newest check of the version not failed, another check of it running or a setup under way; `503`
  when GitHub did not answer for the files.
- `GET /devflow/api/projects/{id}/setup/checks/{check}/pictures/{name}`: the PNG as stored, as
  `image/png` with `nosniff`, `default-src 'none'` and `private, max-age=3600`; `404` otherwise.
- `GET /devflow/api/projects/{id}/values`: `{"values": [{"name", "why", "asked", "set_at", "problem"}], "done"}`,
  the names the newest setup run that succeeded listed, in its order, then every other name given,
  by name: `why` as the setup said, or null for one it did not list; `asked`; `set_at`, or null
  while it has no value; `problem`, why a listed name cannot be given, or null; never a value.
  `done` is the step's. `404` for a project the caller does not have.
- `PUT /devflow/api/projects/{id}/values/{name}` with `{"value"}`: `204` once sealed, replacing any
  before it. In order: `404` for a project the caller does not have; `422` naming `name` or `value`
  for one that breaks its rule.
- `DELETE /devflow/api/projects/{id}/values/{name}`: `204`, and jobs handed out after carry it no
  more; `404` for a project the caller does not have, or a name with no value.

**On the page**: while the project is setting up, the header has the status "Setting up" beside the title,
`needs-you` when the current step is mine and `running` otherwise, and its line says how
far, "No card runs until setup is done: 2 of 6 steps", with ", and the next one is yours" when the
current step is mine. In place of its cards is the "Setting it up" card, `SetupPanel` in
`src/setup.tsx`: a steps bar on the right of its label, `StepsBar` from `src/cards.tsx`, named
"2 of 6 steps done", and the six steps in the route's order as the package's `StepList`, titled
by `STEP_TITLES`. Each step is done by its own flag, since they need not finish in order, but the
setup step stays not done while a setup run is under way, so one sent back from a failed check is
open with its Merge though `.devflow/` on the default branch is still valid; `setupProgress` decides
it. A done step shows one line of what happened, `STEP_DONE`, the setup run's naming its pull
request; one still to come shows one line of what comes there, `STEP_TO_COME`, and no button. The
first step not done is the current one and the only one open. It is mine, with the status "Needs
you" beside its title and the card's accent border, when it is the settings, the values, a setup
run that waits for me or stopped, or a check that failed with no other asked for or running; the
setup run while it works, the recipe and the worker are not. While any step is not done, the page
reads the setup again every 10 seconds, the Machines page's `EVERY_MS`, so a check a worker takes,
passes or fails shows without a reload; once every step is done, or the page closes, it reads it no
more, and a read that fails leaves what is shown. The current step shows:

- **The setup run**: why it is due, the machine its setup worker starts on or that where its
  workers run is to be chosen, and the run, where it is, "Being tried" while it is `trying`, its pull
  request, its trial, "The trial", as a check reads, "Trying the recipe on <worker> since <time>"
  while its check runs, or that its worker is being built, then "Tried on <worker>: passed in <n>
  min", or failed or lost with its output, the last 200 lines, its review, what it could not settle by kind, what it proposes, the values its tests
  need, "Merge" as the step's primary when it waits for me, and, when it stopped, "Comment on its
  pull request, and it runs again." or, with no pull request, "Comment to run again", which opens a
  box labelled "A comment runs it again." with Send.
- **The recipe**: that it is not on the default branch yet, and why `.devflow/` is not valid.
- **The settings**, while the step waits: the proposal, its preset as a section heading, what the
  preset means, why and the paths on an inset, "Longest check" with its minutes when it proposed
  one, with "Accept" as the primary and "Edit settings", the link to the settings page; or without
  one the line asking to save the settings once, with
  "Edit settings".
- **The values**, `src/values.tsx`: each name with why, or "You added it.", "Missing", "Given"
  with when, or "Cannot be given" with why; a password field "The value of NAME", which the browser
  does not keep, with Give, for one missing, and Replace and Remove for one given; and "Add a
  value", with its name and the value. A value is cleared from the field once sent and never shown
  again. Once the step is done it closes to its line, as every done step does.
- **The worker**: that each machine it is placed on, under Workers, builds a worker from the recipe
  and starts it.
- **The check**: while one runs, "Running" and "Running on <worker> since <time>, <duration>",
  the duration ticking each second as the running list's does, or before one ran who runs it; and
  the newest check with its output, the
  last 200 lines, and its pictures, with "Check again" as the primary when it failed, and "Send back
  with a comment" when it may be, which opens a box labelled "What should the setup do
  differently?".

A registered project whose newest check failed with no other asked for shows the "Check failed"
card above its cards, with the line that its workers on that version get no work and the check as
above, and no step list; it has the accent border while the check is mine.

"Needs you" lists under "Setup" a project
whose newest check failed with no other asked for, and one whose setup run waits for me or stopped
while its `.devflow/` is not valid, `setup_runs`, `src/setup.tsx`'s `WaitingSetupRun`, and counts
each; a project merely setting up is not listed, since a project connected only so Dev flow reads
this repository's runner would sit there for good.

**In the fake mode**, the fake worker passes a check it is handed unasked, so a test of anything
after setting up never meets it, and as a setup's worker it passes a trial under way before it asks
for the setup's next job, so a test of what follows a setup run never meets the trial either; with `for_check`, its prepared result ends the check instead, and
with `keep_running` too it takes the check and leaves it running, sending nothing back. The
tests' harness takes every version its workers report as checked, `RecipesChecked`, unless a test of
setting up turns it off.

## Trying a recipe

A trial builds a worker from the `.devflow/` of any commit, not only the default branch's, runs
one check on it, and removes it, so a recipe is tried before it is merged. Why a recipe is
identified by its commit is "Workers" in `docs/devflow-architecture.md`. The code is
`src/DevFlow/Trials/`; the machine's side is "The machine program". A setup whose pushed head is
valid asks for one, and moves when it ends, see "It is tried" under "Setting up a project"; so does
a card that changes `.devflow/`, see "A card that changes `.devflow/`" under "The worker".
`TrialStore.Ask` is also called by the tests and, in the fake mode, by
`POST /devflow/api/fake/trials`.

**A trial** is `(project, commit)`: a request for one check of that commit on a worker built from
that commit's `.devflow/`. Its row in `recipe_trials`, from `migrations/0081_recipe_trials.sql`,
guarded like every scoped table and gone with its project: `id`, `project_id`, `user_id`,
`commit`, a full commit id, `state`, `exit_code`, `output`, `worker`, `asked_at` and `asked`, the
order it was asked in, `started_at` and `ended_at`. Its states:

- `wanted`, asked for, waiting behind another trial of its project or for its machine;
- `building`, once its machine took its slot's key to build and start its worker, from then
  `started_at`;
- `checking`, once its worker was handed its check, `worker` the name it said hello with;
- `passed`, its check exited 0, or `failed`, any other exit code, each with `exit_code` and the
  check's last 200 lines in `output`; `failed` too when its image did not build or its recipe was
  refused, with the build's last 200 lines and no exit code, or when its commit's
  `.devflow/project.json` is missing or not valid, saying why;
- `lost`, when its check did not run, a failure outside the project such as the commit not
  fetched, was stopped by the owner, or its run was lost, with why in `output`; and when it has
  been `building` for an hour, `TrialStore.BuildingLimit`, without its worker taking its check,
  saying so. A trial is never handed out twice: whoever asked for it asks again.

`ended_at` is set with each of the last three, and its duration is from `started_at` to it.

**Its slot.** While a trial of a project has not ended, the project wants one slot of kind
`trial`, number 1, on its setup machine, the first placed by `placed_at` with at least one worker,
as the setup slot is, beside whatever else it wants; placed nowhere, no machine takes it, and it
waits. One trial at a time: the slot is for the oldest not ended, and a second waits, `wanted`,
until the first ends and the slot, the same row, moves to it. `WorkerSlots.Sync` brings the slots up
to date in the transaction that asks for a trial and in the one that ends it. The machine's `sync`
answers the slot with `recipe_version`, the trial's commit, and `trial`, its id, with the project's
memory per worker; its machine builds `devflow/<project>:trial-<first 12 of the commit>` from the
commit's recipe with the same build as a worker's, starts it with its own minted key, and removes
container and image once its trial ended or it was lost, see "Building" and "Starting" under "The
machine program". Taking the slot's key moves the trial to `building`. A failed build holds back
only a later start of the same trial, so a trial waiting behind it is built at the next sync.

**A trial never handed out ends.** A recipe that builds but whose worker never asks for the check,
one that sets its own `ENTRYPOINT` or `CMD`, breaks the worker program, or reports another
`DEVFLOW_RECIPE_VERSION`, would leave its trial `building` and every later trial of its project
waiting behind it. So each read of the project, beside the sweep of lost runs, ends a trial
`building` for `BuildingLimit`, an hour from its machine taking the key, `lost` with why, and moves
the slot on, so its machine removes the worker and its image. The same ends a trial whose machine
cannot start its worker for an hour. The hour counts from the key being taken, so it includes any
time the project's own holds, such as a pause or its daily budget, kept the check back; the reason
names them beside the recipe and the machine, since `lost` is no verdict on the recipe. Why an hour, and why `lost`, is
"Workers" in `docs/devflow-architecture.md`. A trial still `wanted` is never ended so: its machine
has not begun it, as it has begun none of its workers.

**Its check** is the commit's own `project.json` `check`, run exactly as a card's check: the worker
is handed a check job, `kind` `check`, with `to_check` naming the commit as its `version` and its
`commit`, the default branch as `branch` and `base`, the commit's `check`, no `start` and no `url`,
so no pictures are taken, the project's values, a key that only fetches and `limits.minutes` and `limits.check_minutes` the project's
`check_minutes`, the check limit; the worker runs it on a clean clone of that commit, as `agent`, see "The check job"
under "Setting up a project", and sends its result as a check's. Its run is of kind `trial`, names
the trial in `runs.trial_id`, and is the trial's only one. It is handed out under the project's
lock while the project is not stopped, paused, past its daily budget, outside its schedules or
unwatched, as a check is. A trial slot's worker is handed its trial's check and nothing else, only
when it said hello with the trial's commit as its version, so a worker of the slot's last trial
gets nothing; and no other worker is ever handed a trial's check. A trial's worker is judged for a
rebuild by its base image alone, since its recipe is its trial's, not the project's. The check at
registration on the default branch is unchanged: it still runs after a merge.

**In the fake mode**, `POST /devflow/api/fake/trials` with `{"project_id", "commit"}` asks for a
trial and answers it, `{"id", "commit", "state", "exit_code", "output", "worker"}`, and
`GET /devflow/api/fake/trials/{id}` reads it again. The fake worker with `"trial": true` says hello
in the project's trial slot as built from the commit of the trial it is for, takes its check
through the same dispatcher, posts the run's log as a check's worker does, a line naming the
commit, each line of the check's output and "The check exited with N.", and ends it with its
`result`, a check's when `for_check` is true, or a passed check without one; with `keep_running`
it leaves the check running, and its next run with `"trial": true` ends that check so instead of
taking another. The fake tends the setup after a trial's end, as after a setup's run.

**Its tests**: `ARecipeIsServedByCommit`, `ATrialIsADesiredWorker`,
`ATrialWorkerTakesOnlyItsCheck`, `ATrialsResultIsRecorded` and `ATrialNeverHandedOutEndsLost` in
`tests/DevFlow.Tests/Trials/`,
`TheMachineBuildsATrialAndRemovesIt` and `ATrialWhoseImageFailsToBuildIsReported` in
`tests/DevFlow.Machine.Tests/TrialTests.cs`, and `test_trial_runs_in_the_fake_world` in
`e2e/tests/test_devflow.py`. A setup's trial: `AValidSetupIsTriedBeforeReview`,
`AFailedTrialIsAFixRound`, `ALostTrialIsTriedAgainOnce`, `AFixIsTriedAgain` and
`TheTrialIsInTheSetupsText` in `tests/DevFlow.Tests/Setup/SetupTrialTests.cs`, and
`test_setup_shows_its_trial` in `e2e/tests/test_devflow.py`.

## Trying a feature

A copy of a feature is its branch, at one commit, run with made up data on one of the owner's
machines, so he tries it before he merges it. This part decides where a copy runs, builds and
starts it, gives it an address of its own and keeps it running until it is closed; the feature's
page shows it with the card "Try it", see "A feature's page", and Running now with a row of its
own, see "Running now". Why memory
decides, and why a worker's place is lent only when it must be, is "Trying a feature" in
`docs/devflow-architecture.md`. The code is `src/DevFlow/Copies/`.

**What can be tried.** A feature with a branch that has something on it, the commit its watch last
recorded differing from the one it was made at, that is neither merged nor closed; and whose commit
has a `.devflow/project.json` with a `start` and a `url`, read from the code host at that commit,
since the copy is started by the project's own `start` and opened at its `url`. The copy is of that
commit, the one the branch was at as Dev flow last recorded it when it was asked for, and it never
moves.

**Its place.** What a copy needs is its project's memory per worker. What a machine has is
Docker's memory, `docker_memory_bytes`, less what is placed there, the memory of every wanted slot of
every project, as `memory_placed_gb` counts it, and less what it keeps free, `keep_free_gb`, a GB
being 2^30 bytes as on the Machines page. Among the user's machines online, seen in the last 60
seconds:

- first any with room for it, the one with the most room, also one with no worker and no placement
  of the project: the copy runs there beside everything, and its slot is wanted at once;
- else one where the project has a wanted worker slot, an idle worker's before a busy one's, then by
  the Machines page's order and the highest number: that place is lent to the copy;
- else none, and the asking is refused saying what is missing: "No machine is online", or "No
  machine online has N GB free for a copy of <project>, its memory per worker, and none runs a
  worker of <project> to lend its place". A worker of another project is never borrowed from.

The machine chosen stays chosen.

**A lent place.** The worker slot lent is not wanted while the copy has not ended, so `WorkerSlots.Sync`
does not want it back, its worker is handed no more work, finishes the run it holds, and its
machine removes it, as for any slot not wanted. The slot is kept, not deleted by `sync`, so its
worker's state says so and the slot is the same row when it is given back. Once its machine's
`sync` reports no container for it, the copy's place is free, `place_free_at`, and its own slot is
wanted. While it is lent, that worker is `on_hold` with `reason` `trying`, `title` the feature and
`until` when the copy closes, on Home, the project's Workers tab, "On hold", "You are trying
<feature>"; and when every worker of the project heard from lately is lent, its cards wait with
"On hold: you are trying <feature>", on the board and in Running now's Next up.

**Its slot** is of kind `try`, number 1, on the copy's machine, wanted while the copy has not ended
and its place is free, see "Where a project's workers run". `sync` answers it with `copy`, the
copy, and `recipe_version`, its commit, and the machine program builds its worker from the recipe at
that commit as it builds a trial's, `devflow/<project>:try-<first 12 of the commit>`, an image of
that copy alone removed with its worker, and starts it as `devflow-<project>-try`, with no port, and
with `devflow-<project>-try-cache` mounted at the agent's `DEVFLOW_CACHE_DIR`,
`/home/agent/.cache/devflow`: the project's build cache for its copies, a Docker volume kept from one
copy to the next, which the program never removes and never gives a worker that builds cards, since
code nobody has approved writes to it. The base image makes that folder the agent's, so a new volume
mounted there is the agent's too. Taking the slot's key moves the copy to `building`. An image that
does not build, its recipe's failure, is reported at
`POST /devflow/api/machine/copies/{id}/build-failed`, `{"output"}`, as a trial's is, and ends the copy
`failed`, "Its image did not build: " and the build's start and end within 500 characters.

**The Tailscale key.** A copy has an address of its own on the owner's Tailscale network, never
another port of the platform's name, see "Trying a feature" in `docs/devflow-architecture.md`. For
it the owner gives Dev flow, once, the secret of an OAuth client he makes in Tailscale: under
Connections on the Projects page, "Tailscale, for trying features", "Give a key", "Replace" and
"Remove", with the one line "It may only add nodes tagged tag:try to your network." Making it is his
step, in Tailscale's admin console:

1. In the access controls, a tag owned by him, `"tagOwners": {"tag:try": ["autogroup:admin"]}`, and
   a rule that lets his own devices reach `tag:try` on 443 and lets `tag:try` reach nothing, such as
   `{"action": "accept", "src": ["autogroup:member"], "dst": ["tag:try:443"]}` and no rule with
   `tag:try` as its `src`. Tailscale's rules allow only what one names, so a node of `tag:try` can
   be reached and can reach nothing.
2. Under Settings, OAuth clients, a new client with the scope to write auth keys, its tag
   `tag:try`. Its secret, `tskey-client-…`, shown once, is the key.

`PUT /devflow/api/tailscale-key`, `{"key"}`, origin checked, takes only `tskey-client-` followed by
letters, digits and dashes, at most 256 characters, the space around it dropped, else `422` naming
`key` and nothing stored, an auth key, `tskey-auth-…`, among the refused; Dev flow does not ask
Tailscale whether it works. It is sealed in the vault under `tailscale-key`, as the API key is, and
`tailscale_keys` holds only that there is one and when, which `GET` answers as `{"set", "given_at"}`;
`DELETE` forgets both, `204`. None of them ever answers the key. Without it a copy is refused, `409`
saying where to give it, and nothing changes. The code is `src/DevFlow/Tailscale/`.

**Its address.** Once the copy's container runs, its machine asks for the key with its own key,
`POST /devflow/api/machine/slots/{id}/tailscale`, which answers it only for a wanted `try` slot of
that machine whose copy has not ended, `{"key", "url"}` with `Cache-Control: no-store`: the secret
with `?ephemeral=false&preauthorized=true` added, so the node stays and needs no approval, and the
`url` of the commit's `.devflow/project.json`, kept on the copy when it was asked for. `404` for any
other slot, another machine's among them, and `409` with where to give one when the owner gave none,
which fails the copy saying so. The program starts the node beside the copy, see "The machine
program", reads its name, and reports it with `sync` as the slot's `address`, `https://` and the
node's `Self.DNSName` from `tailscale status --json`, without its last dot: `try`, or `try-1` and so
on when Tailscale gave the name a number at its end. Dev flow keeps it as the copy's `origin`, once,
only when it is `https`, its host ends in `.ts.net` and it has no port or path, else the `sync` is a
`422` naming it; an address is shown and opened only when it is such a one. The job is then handed
out with it as `to_try.origin`. A node that stops, Tailscale refusing the key among the reasons, or
that has no name two minutes after it started, fails the copy at
`POST /devflow/api/machine/copies/{id}/node-failed`, `{"reason"}`, in words first, "Tailscale refused
the key, so the copy has no address. Make an OAuth client whose tag is tag:try and give its secret
under Connections on the Projects page.", "The Tailscale node beside the copy had no name after two
minutes, so the copy has no address." or "The Tailscale node beside the copy stopped, so the copy
has no address.", then its last lines with every key in them put as `tskey-…`, within 500
characters, and gives its place back.

**Running it.** The try slot's worker, said hello with the copy's commit as its version and judged
for a rebuild by its base image alone, is handed the copy's one run, a job of kind `try`, see "A
copy's run" under "Jobs", once the copy has an `origin`, where people open it, the address of the Tailscale node beside it,
see "Its address"; until then nothing is handed out, and `CopyStore.Origin` sets it in some tests. The commit's own `.devflow/project.json` is read as the app for its `start` and `url`; one
missing, not valid or with no `start` or no `url` ends the copy `failed` saying so. Handing it out
moves the copy to `starting` and records the `url` on it again, as asking for it did. The worker:

- clones the repository with the job's key, which only fetches, names the commit as the feature's
  branch in its own repository, and the agent clones that afresh, exactly the commit;
- runs `start` there as `agent`, in a process group of its own, through `setpriv` and `setsid`, as
  for pictures, see "Screenshots", in an environment built from nothing: the agent's home, `PATH`
  and `LANG`, the project's values, `DEVFLOW=1`, `DEVFLOW_ORIGIN`, the origin with its scheme and no
  path, and `DEVFLOW_CACHE_DIR`. Neither the worker's key, the fetch key nor a Claude login is in
  it or anywhere the agent can read: the keys stay in root's process and folders, and the job
  carries no login;
- sends what the project prints as the run's log, scrubbed as every job's is;
- asks `url` every second until it answers below 500, for at most 30 minutes, `TryJob.UpWithin`,
  rather than the pictures' 3, since a first start compiles everything, and says `up`: the copy is
  `up` at its origin with the path of `url`, as `address`, until `close_at`;
- keeps it running until the answer to a post to the run's log says stop, then ends its whole
  group, `SIGTERM` and `SIGKILL` 10 seconds on to whatever ignored it, and sends `stopped`.

A copy runs while its `start` does: the start exiting, with any code, before or after the project
answered, ends the copy `failed`, "The project's start exited with N before it answered at <url>" or
"The project stopped by itself: its start exited with N", and so does one that never answers, "The
project did not answer at <url> within 30 minutes", each with its last lines. A copy whose worker
goes quiet has its run lost, as any run, and ends `failed`, "Its worker stopped answering, so the
copy was lost", `CopyStore.WorkerLost`. Each gives its place back. Closing a copy, or asking for
another, asks its run to stop, as "Stop now" does; its run then ends `ended`. A copy's run is no
work: in no card's story, no usage and not in Running now, with no fix round, and its end makes no
project wait.

**Giving the place back.** When the copy ends, closed, failed, or ended by a second copy asked for,
its project's slots are brought up to date in the same transaction: the lent slot is wanted again as
the placements say now, so it is not when they changed to fewer workers meanwhile, and its own is
not wanted, and goes with the machine's next `sync`. A machine removed ends its copy first, with
`problem` "Its machine was removed".

**It closes by itself**, so none stays up forgotten, on its project's minute, beside the sweep of
lost runs, `CopyStore.EndDue`, which asks the code host nothing and so runs whether or not it
answers, and again once a read stored what it found, so a merge ends it on the read that saw it. A
copy not ended ends `ended`, giving its place back in the same transaction, with `problem` the
first that applies: "Its feature was merged, so it closed", "Its feature was closed, so it closed",
for a feature closed or no longer picked, "Its time was up, so it closed by itself", once
`close_at` has come, and "It waited more than two hours for a place, so it was ended", for one still
`waiting` two hours, `CopyStore.WaitsAtMost`, after it was asked for, its worker's card taking
longer or its machine never beginning it. One building or starting is not ended so: a start that
never answers fails within 30 minutes by itself. Disconnecting its project deletes the copy with
it, its slots and its run, so its machine's next `sync` lists no slot for it and the machine removes
its container; a machine removed ends it, see above. A machine that was offline while its copy ended
is answered at its next `sync` that the copy's slot is not wanted, and removes the container it left
running and its image. Merging the feature or sending it back needs no closing first: a feature
sent back keeps its copy, as what the owner is looking at.

**When the branch moves on.** A copy never follows its branch: it would change under the owner
while he tries it. On its project's minute, once the branches were watched, `CopyStore.CountNewer`
compares each copy not ended whose feature's branch is now at another commit, one it has not counted
yet, with that commit, `ICodeHost.Ahead`, GitHub's `compare/{copy}...{head}` `ahead_by`, as the
app, and keeps it on the copy as `newer_commit` and `newer_by`, from
`migrations/0102_copy_newer.sql`; one the code host does not answer is compared again on the next
minute. The feature's story then says how many commits the copy is behind, `try.behind`, while
`newer_commit` is still where the branch is, and the card "Try it" says "There is a newer version,
2 changes ahead." with "Start again with it". Nothing happens to the copy until he does. Starting
again asks for a copy as "Try it" does, at the newest commit: a copy of the same feature at another
commit is replaced by one that keeps its place, the same machine and any worker's place it
borrows, as free as it was, its slots brought up to date once, so a lent worker is not wanted back
in between; and its time starts anew once it is up.

**One at a time.** A user has at most one copy not ended. Asking for another, of any of their
projects, ends the one they have; asking again for the same feature at the same commit answers the
one they have. Asking for the same feature at another commit starts it again in its place, see
"When the branch moves on". Every change takes all the user's projects first, as removing a machine does, so two
askings at once make one copy. Another user's copy is never seen or ended.

**Not work.** A copy is started also while its project is paused, outside its schedules, past its
daily budget or at a usage limit, and counts in no usage and no limit.

**What a project does to be tried.** Its `start` runs as the copy's, in a container whose only way
in is the Tailscale node beside it, which takes https at the address and sends it on, with the
address's own name as its host, to the port of `url`. So a project that is to be tried:

- with `DEVFLOW_ORIGIN` set, answers on the port of `url` for any host, and takes that origin as its
  own wherever it checks one, cookies and forms among them; without it, starts as before;
- with `DEVFLOW=1`, makes the account `login` in `.devflow/project.json` names, a made up user and
  password, no secret, which the card "Try it" shows to whoever tries it, and fills the copy with
  made up data, only ever made up: nothing of the owner's is in the container to copy;
- fakes everything outside it, a code host above all: a copy holds no key that writes anywhere, and
  must send nothing out;
- answers `url` only once it is ready to be tried, since the copy is `up` from the first answer
  below 500, and exits when it cannot be, so the copy fails saying so rather than half started.

This platform's own start, `.devflow/start.sh`, is the example. Without `DEVFLOW_ORIGIN` it answers at
`http://localhost:8000` for that host alone, as the check's pictures need; with it, every service in
`infra/services.json` is given it as its `public_origin` and Caddy listens on port 8000 for any host.
The core's cookies need https, which the address has. With `DEVFLOW=1` it makes `demo@example.com`,
with a made up password of 21 characters, the `login` of its `project.json`,
with an invite from `platform_core invite` and the registration form, as a person registers, so
nothing in the core changes for it; then runs `demo/seed`, when the file is there and may be run,
from the repository's top, with `DEMO_ORIGIN`, the origin,
`DEMO_URL`, where the seed reaches the platform, `DEMO_USER` and `DEMO_PASSWORD`, the account's.
The seed logs in as a program does, posting the login form with `Origin: $DEMO_ORIGIN`, never
through a browser, and fails with a code other than 0, which fails the start. The account and the
seed go through a Caddy of their own on `http://localhost:8009`, and Caddy on port 8000 starts only
after them, so the copy answers once it is filled. Dev flow in it always fakes GitHub, whatever the
environment holds, so its banner "Fake GitHub. Nothing here is real." shows in the copy. It prints
`start: ready at <origin>` once it may be opened. Its tests, `.devflow/start.test.sh`, start it as
a copy does, behind a Caddy that plays the node at `https://try.test:8443`, and as before; Dev
flow's check runs them after its lanes whenever e2e runs its whole suite.

Its `project.json` names that `login`, `demo@example.com` with `try-it-before-merging`, so the card
"Try it" shows it; `login_user` and `login_password` read it from there, and fall back to the same
account in `.devflow/lib.sh` for a `project.json` that names none.

The routes, the user's, in `CopyEndpoints`:

- `POST /devflow/api/projects/{id}/features/{number}/copy`, origin checked, asks for a copy and
  answers it as `GET` does, `200`. `404` for a project or feature the caller does not have; `409`
  with why, as `detail`, while the caller has given no Tailscale key, "Give Dev flow a Tailscale key
  under Connections on the Projects page, 'Tailscale, for trying features', so a copy has an address
  of its own", for a feature that cannot be tried, "It has no branch yet", "Its branch has
  nothing on it yet", "It is merged already" or "It is closed", for a `.devflow/project.json` at the
  commit that is missing, not valid, or has no `start` or no `url`, and for no place, nothing
  changed then; `503` when the code host did not answer.
- `GET /devflow/api/copy` answers the caller's copy not ended, or else the newest they asked for,
  `{"id", "project_id", "project", "feature", "feature_title", "commit", "machine", "borrows", "waits_for_place", "state", "address", "problem", "asked_at", "up_at", "close_at", "ended_at", "commit_title", "commit_at", "login"}`:
  `machine` the name of the machine chosen, null once it was removed; `borrows`, whether it takes a
  worker's place; `waits_for_place`, whether it waits for that worker to be gone; `state`,
  `waiting`, `building`, `starting`, `up`, `failed` or `ended`; `address` once it is up; `problem`,
  why it failed or why it ended when it was not closed; and `close_at`, two hours after it was up,
  `CopyStore.Lasts`; `commit_title`, the first line of its commit's message, and `commit_at`, when
  it was committed, read once from GitHub when it was asked for, `GET /repos/{owner}/{repo}/commits?sha=<commit>&per_page=1`,
  `ICodeHost.Commit`, and both null when GitHub did not answer, which refuses nothing; and `login`,
  `{"user", "password"}`, the commit's `.devflow/project.json` `login`, made up data kept with the
  copy from `migrations/0101_copy_shown.sql`, null for a project that names none; and
  `latest_close_at`, the latest it may close, eight hours after it was up, null before. `204` when
  they never asked for one. An agent's token reads it at `read`.
- `DELETE /devflow/api/copy`, origin checked, closes the copy not ended and gives its place back,
  `204`; `404` when there is none.
- `POST /devflow/api/copy/more-time`, origin checked, "Keep it two more hours": the copy that is
  up closes two hours later than it was to, `CopyStore.MoreTime`, never later than eight hours
  after it was up, `CopyStore.LastsAtMost`, and is answered as `GET` answers it, `200`; `404` when
  there is none open, `409` with why while it is not up yet, "It is not up yet, so it has no end to
  move", and once it closes at the latest it may, "It already closes eight hours after it was up,
  the longest a copy stays open". Under all the user's projects, as every change to a copy, so it
  never crosses the minute that ends it.

An agent's token gets no level on asking or closing, so an agent never starts a copy.

**The table**, `copies`, from `migrations/0098_copies.sql`, guarded like every scoped table and gone
with its project or its feature: `id`, `project_id`, `user_id`, `feature_id`, `commit`, `machine_id`,
null only once it ended and its machine was removed, `slot_id`, the worker slot it borrows or null,
`state`, `address`, `problem`, `place_free_at`, `asked_at` and `asked`, the order it was asked in,
`up_at`, `close_at` and `ended_at`, set with `failed` and `ended`. `newer_commit` and `newer_by`, from
`migrations/0102_copy_newer.sql`, say where its branch moved on to and by how many commits. A unique index holds one not ended
for each user. The same migration adds `try` to `worker_slots.kind` and `machines.keep_free_gb`.

**In the fake mode**, `POST /devflow/api/fake/copies/{id}` with `{"state", "address", "problem"}`
takes a copy through its states as its machine and worker will: forward through `waiting`,
`building`, `starting` and `up`, `up` only with an address, from now until `close_at`, or with
`"up_minutes_ago"`, 0 to 600, from so many minutes ago, so a test shows a copy near its end; or
`failed` with a problem from any state before it ends, which gives its place back. `204`; `404` for no such
copy of the caller's; `409` for a state it does not move to from where it is.

**Its tests** are `tests/DevFlow.Tests/Copies/`: `CopyPlaceTests`, `CopyRunTests`, `CopyEndTests` and
`CopyNewerTests`, named as the cards name them, and `CopyStateTests`;
`tests/DevFlow.Worker.Tests/Copies/TryJobTests`, the worker's side; and `tests/DevFlow.Machine.Tests/CopyTests`, the machine's.

## The worker

The worker is the program in a worker's container, `src/DevFlow.Worker/`: started with Dev flow's
address and its slot's key, it introduces itself, asks for work in a loop, and runs an agent
behind one narrow interface. What it says to Dev flow is `src/DevFlow.Protocol/`, the worker API's
paths, its requests and their JSON, which Dev flow's worker routes take too, so a change that breaks
either side fails to compile. Why it is built so is "Workers" in `docs/devflow-architecture.md`.
A job Dev flow hands it, see "Jobs", it builds, see "A build job" below, reviews, see "Review",
reads, see "Reading a card" under "Jobs", checks again, see "A recheck" below, or runs a copy of a
feature, see "A copy" below, by its kind; one of a kind it does not know is left, and Dev flow finds
its run lost. The image it runs in and the commands that start it are "Starting a worker".

**A copy** of a feature, a job of kind `try`, is run by `src/DevFlow.Worker/Try/TryJob.cs`, as
"Running it" under "Trying a feature" says: refused before anything runs, as a failure outside the
card, when its commit is not a full commit id, its branch, base or origin is not one the worker
takes, or it has nothing to start or no `url` on `localhost`; then the commit fetched as a check's
is, `WorkerJob.FetchCommit`, the project started as the agent, its `url` waited for and the copy
kept up until the run's log hears stop. No agent runs, and nothing is committed or pushed. Its
tests are `TryJobTests` in `tests/DevFlow.Worker.Tests/Copies/`.

**A recheck** is run as a check job is, see "The check job" under "Setting up a project", in
`BuildJob.Rechecking.cs`: refused before anything runs, as a failure outside the card, when it names
no card, its branch is the default branch or its base, either is not a branch name the worker takes,
or its commit is not a full commit id; otherwise root clones the repository with the job's key,
which only fetches, names the merge commit it was handed as the card's branch in its own bare
repository, which never pushes, and the project's check, the job's `check` from the default
branch's `project.json`, runs as `agent` on a clean clone of exactly that commit, for at most 30
minutes. It sends the exit code and the last 200 lines, `succeeded` whatever the exit code, with no
report, no commit and no pictures, since the card's pictures are of its own work; no agent runs,
no push key is asked for and the project is not started. Whatever stops the check from running is a
failure outside the card.

**A card that changes `.devflow/`** is still built, fixed and rechecked here, by its project's normal
worker, but this worker's check is not the card's: it ran on the default branch's recipe, and the
card changes the recipe. When a build's or a fix's result succeeds with a head, or a recheck's with
the merge it was handed, Dev flow first reads as the app whether that head changes any path whose
first folder is `.devflow`, whatever its case, against its base's tip, `ICodeHost.ChangedFiles` from
`BranchHead` of the base, `CardTrials.Read`; a comparison at GitHub's limit of 300 files counts as a
change, a base or commit GitHub does not have as none, and GitHub not answering is `503`, and the
worker sends the result again. Changed, the run is judged as if its check had passed; when only the
check is left to decide, a trial of the head is asked for in the same transaction, see "Trying a
recipe", the run's result is `trying` with no check stored, `runs.recipe_trial_id` names the trial,
from `migrations/0084_card_trials.sql`, and its card waits, "Its check runs next on a worker built
from its own recipe": a build's or a fix's `checking`, so no pull request opens and no review is
handed out, a recheck's waiting for the owner, not due and not rechecked again. When the trial ends,
`RunStore.TrialEnded`, its exit code, its last 200 lines and the command it ran become the run's
check, and `RunStore.JudgeTried` judges it as this worker's check would have been: passed, the card
goes on as after a check that passed; failed, or no worker built from the recipe, "No worker could
be built from its own recipe, so the check did not run", a failed check of the card, a build or a
fix run again once and stopped the second time in a row, a recheck's card given its next fix round
with the trial in its brief, as "A recheck" above has it. A lost trial is no verdict and lies
outside the card: the same head is asked for again once, counting nothing against it, and the second
lost in a row stops the card, as a setup's does, for the owner to run again. A trial moves its card
only while the card still waits for it, where the trial holds it and the run its newest build, fix or
recheck; one that moved on, closed, merged, unlabelled or stopped, stays where it is, and a lost trial
of it is not asked for again. A conflict is not tried, since
its worker pushes the merge only once its own check passed. The card's page and its pull request say
"Checked on its own recipe". The card's check names its trial once the trial ended: the trial's
own run, of kind `trial`, whose whole log `GET /devflow/api/projects/{id}/runs/{run}/log` reads as
any run's, how the trial ended, `passed`, `failed` or `lost`, and its exit code and the last 200
lines it stored, nothing new kept. A trial whose image did not build, or whose worker never took
its check, has no run and no log: its check shows no exit code and the trial's stored output, the
build's or why it was lost. The card's page opens that log under the check, and `devflow_card`
says "Checked on its own recipe, trial run <id>" and points at `devflow_run_log` for it, see
`agents/README.md`. Tests: `tests/DevFlow.Tests/Trials/CardTrialTests.cs` and
`tests/DevFlow.Tests/Cards/CardStoryTests.cs`.

**Its settings**, from the environment:

| Variable | What it is |
|---|---|
| `DEVFLOW_URL` | Required. Dev flow's address, an `http` or `https` origin with no path, such as `http://host.docker.internal:9080` |
| `DEVFLOW_PROJECT_KEY` | Required. The project's worker key, `dfw_…`, made on the project's page; sent as `Authorization: Bearer` and nowhere else, and never printed |
| `DEVFLOW_RECIPE_VERSION` | The version of the project's recipe the image was built from, which the image sets; sent in `hello` |
| `DEVFLOW_BASE_IMAGE` | The base image the image was built on, which the image sets; sent in `hello` |

A value of only spaces counts as unset. Unset, each version is sent as `unset`: `hello` requires
both, each 1 to 255 characters, so an empty one would be refused, and `unset` says plainly that the
worker runs outside a project's image and never matches a version Dev flow expects.

**The loop.** The worker makes its id, a UUIDv7, when it starts, and takes its container's
hostname as its name. It says `hello`, then asks `jobs/next`:

- `204`: no work. It waits and asks again, 5 seconds at first, doubling each time to at most 60.
- A job: it builds it, see "A build job", and asks again at once, and the wait starts again from 5
  seconds.
- `409`: it says `hello` and asks again, at once, or after a wait when it has just said it.
- Dev flow away, which is no connection, no answer in 30 seconds or a `5xx`: a wait of the same
  length and another try, never an exit, and the next answer from Dev flow begins with `hello`
  again. So does an answer this worker does not know.
- `401`, to either call: it ends, see below.

Time is a `TimeProvider`, so the tests move it. The log is a line per event, its time in UTC
first, on standard output; nothing is logged while there is no work.

**Exit codes:**

| Code | When |
|---|---|
| `0` | Stopped by `SIGTERM` or `SIGINT`, as `docker stop` sends |
| `2` | A setting is missing or wrong, named on standard error before anything is sent; or Dev flow refused the key, `401`, with a line naming `DEVFLOW_PROJECT_KEY` and never the key; or refused what `hello` reports, `422`, with Dev flow's reason |

Anything else is a crash, with .NET's own code and message.

**The agent interface.** `IAgent`, in `src/DevFlow.Worker/Agents/`, has one method: given the
working copy, the brief as text, the report's JSON Schema, the model, the limits and the
credential, it answers a result, a success with the report, an object, or a failure with its reason and which
side it lies on, in the card or outside it; and either way the usage as the agent gave it, its
standard error, and how it was logged in. Two implementations:

- `FakeAgent` answers a prepared report and writes or removes the files it is told to, refusing a
  path outside the working copy. It spends no usage, so the worker's own tests use it.
- `ClaudeCodeAgent` runs Claude Code headless. First `claude auth status --json`, which must answer
  `"loggedIn": true` and the `authMethod` of the job's credential, `"oauth_token"` for the
  subscription or `"api_key"` for the API key, as `Claude/auth-oauth-token.json` and
  `Claude/auth-api-key.json` recorded, or the run never starts and fails outside the card; the
  method is recorded either way. Then, in the working copy:

  ```zsh
  claude -p <brief> --model <the job's model> --permission-mode bypassPermissions \
    --output-format stream-json --verbose \
    --json-schema <schema> --max-turns <the job's turns> --max-budget-usd <the job's spend>
  ```

  for a build, the `Write` access of `AgentRun`. A review's reviewer, `ReadOnly`, runs in the job's
  folder instead, with `--permission-mode default --permission-prompts none --allowedTools
  Read,Grep,Glob` in place of `--permission-mode bypassPermissions`, see "Review". A reading's
  reader, `ReadOnly` too, runs the same way in its copy of the branch it reads, `ReadJob` in the
  worker's `Read/`: root clones the repository with the job's key, which only fetches, into its own
  bare repository, the agent clones the job's branch from it through a bundle, and the reading goes
  back with no commit and no check, see "Reading a card".

  never with `--bare`, which refuses the subscription token. Both get an environment built from
  nothing: `HOME`, the agent's home, `/home/agent`; `PATH`; `LANG`; `CLAUDE_CONFIG_DIR`, `.claude`
  in that home; the job's one credential, `CLAUDE_CODE_OAUTH_TOKEN` for the subscription or
  `ANTHROPIC_API_KEY` for the API key, never both, since a key beside the token silently wins and
  bills the API; and `PLAYWRIGHT_BROWSERS_PATH`, `/ms-playwright`, the
  image's Chromium, so the pictures the developer takes of its own pages find a browser, see
  "Screenshots". The run, not the login check, also gets the project's values its job carried,
  beneath these, which win over a value of the same name. The arguments are a list, never through
  a shell.

**Reading it as it runs.** Claude Code streams: `stream-json` prints one JSON event per line as it
works, and refuses to in print mode without `--verbose`. `SystemProcessStarter` reads both output
streams as they are written and hands each line to the spec's line sink, `ProcessSpec.Lines`,
keeping the whole of both for the outcome; the agent passes standard output's lines to
`StreamLines`, and standard error is kept for the result as before and makes no line. The answer
is the stream's last `result` event, which carries the fields `--output-format json` printed, and
is judged by the rule below; a stream with no `result` event fails outside the card, "Claude Code
ended without a result (exit <code>)". A line that is not a JSON object is no event, and is passed
over. The recorded streams the tests judge are `tests/DevFlow.Worker.Tests/Claude/stream/`, and
their README says what of their shape was seen in a real run.

**The run's log.** `StreamLines` turns each event into its log line, of three of a line's five
kinds: an assistant event's `text` block is a `text` line; its `tool_use` block a `tool` line, the
tool's name and a summary of its input of at most 200 characters, `Bash`'s command, the path of
`Read`, `Edit` and `Write`, and any other tool's input as JSON, cut with `…`; and a user event's
`tool_result` a `tool_result` line, cut to 2,000 characters with "… (cut)" at the end. `system`
`init`, `result`, `rate_limit_event` and any other event make none; a line that is not an event is
a `system` line, cut the same way. `check` and `system` are otherwise the worker's own. Every line
has the token replaced by `[redacted]` and the job's values by `ValueScrub` before it is cut, so a
cut never leaves part of one. It also keeps the usage so far, the sum of each assistant message's
`usage`, `input_tokens`, `cache_creation_input_tokens`, `cache_read_input_tokens` and
`output_tokens`: Claude Code sends a message of several blocks as one event per block, each with
the message's `id` and its whole `usage`, so a message counts once. The result's usage stays the
`result` event's. Lines and the usage so far go to the run's `IRunLog`, on `AgentRun`, with
`Add(kind, text)` and `Used(usage)`; the worker gives each run its job's `RunLogSender`, below,
which stamps a line with the worker's clock as it is added, that is when its event was read.
`FakeAgent` writes a line of text, a `tool` line for each change and a last line to it.

**The job's log, sent as it runs.** Every job, a build, a fix, a conflict, a setup, a check, a
review and a reading, has a `RunLogSender`, in `src/DevFlow.Worker/`, from the moment it is taken,
once its job reads as one this worker runs, until its result is sent. It posts to the log route,
see "The log" under "Jobs", with `{worker_id, lines, usage}`:

- **What goes in it.** The agent's lines and usage, above. Each line of the check's output and of
  the project's start, standard output's and standard error's as they are written, as a `check`
  line, through the spec's line sink, which `SystemProcessStarter` and `SystemBackgroundStarter`
  both hand lines to by one `LineSplitter`; the result's check output is still the last 200 lines,
  as before. And a `system` line for each of the worker's own steps, "Cloning <owner>/<name>",
  "Starting the agent on <model>", "Running the check: <command>", "Pushing <branch>" and "Taking
  pictures", and for every other line the worker writes to its own log while the job runs: while
  a sender is the job's, `WorkerLog` adds each line it writes to it. The sender's own lines, about
  a post Dev flow did not take, go to the worker's log alone.
- **Each line** has the job's Claude token replaced by `[redacted]` and the job's values by
  `ValueScrub` before it is kept, then is cut to 4,000 characters by `LogLine.Cut`, the cut Dev flow
  makes too, and numbered: `seq` from 1 per job, only growing. An empty line is no line, since Dev
  flow takes text of one character or more.
- **When.** A timer looks every second. A post goes 2 seconds after the last when there is
  something new, lines or a changed usage, holding at most 500 lines, oldest first, so a backlog
  goes 500 every 2 seconds; with nothing new, a post with no lines goes 15 seconds after the last,
  the run's heartbeat. One post is on its way at a time. `usage` is the usage so far when it changed
  since the last post Dev flow took, and null otherwise.
- **Dev flow away.** A post Dev flow did not take, no answer, a timeout or any answer but `200` or
  `422`, is sent again on the next, with the same lines and `seq`s, which Dev flow takes once.
  Unsent lines are kept in memory, at most 5,000; past that the oldest are dropped, and one
  `system` line, "<n> lines were not sent", takes the place of the last one dropped. A `422` breaks
  a rule and would on every try, so its lines are dropped, and the worker's log says why.
- **Before the result**, `Last` sends what is left, post after post while Dev flow takes them; the
  first that fails ends it and the result is sent anyway, so the log never holds the result up. The
  heartbeat goes on while the result is sent, which can take 10 minutes while Dev flow is away, and
  ends with it.
- **The answer's `stop`.** The first answer with `stop` true writes the `system` line "Stopped by
  the owner" and tells the job, which ends what runs: Claude Code, or the check or the project's
  start while one runs, `SIGTERM` to the process and every process it started, as `ps` lists them
  then, and `SIGKILL` 10 seconds after the stop began, counted from before `ps` and `kill` run so a
  slow one never lengthens it, to each still running and whatever it started since, a
  zombie the worker never reaps passed over. A build, a fix, a conflict, a feature's fix and a setup
  run then commit what the working copy holds, "Work in progress, stopped by the owner", as the
  agent with the job's committer, take it back, and push the branch as the job's push does, never
  forced, only when it has a commit beyond its base; a review, a feature's review, a reading and a
  check push nothing. A step that ends what it kept, or a push refused, keeps nothing more and is
  still a stop. Then the result goes with the outcome `stopped`, the head commit pushed or none, the
  usage so far as the stream counted it, and no report, failure or check. A stop read before the
  agent starts keeps it from starting.

**When a run succeeds**: only when every one of these holds: exit `0`; the stream has a `result`
event; `is_error` is false; `terminal_reason` is `completed`; `structured_output` is present and an
object; `permission_denials` is empty. `subtype` is never read, since it says `success` on some
failures. The report's schema is checked by Dev flow, which hands it out with the brief; the
worker checks only that it is an object. Anything else is a failure, judged in this order:

| What Claude Code answered | Where it lies |
|---|---|
| Past the time limit, ended by the worker | In the card, sent with `timed_out` |
| No `result` event: nothing on standard output, as root with `bypassPermissions`, or a crash before it | Outside |
| `terminal_reason` `api_error`: not logged in, a refused key (`api_error_status` 401), a usage limit | Outside, with `resets_at` when a `rate_limit_event` or its `result` says when the limit resets, see "Stops" |
| `terminal_reason` `max_turns` | In the card |
| `terminal_reason` `budget_exhausted` | In the card |
| `permission_denials` not empty, a refused action, for a build; a review's are kept and fail nothing | In the card |
| Any other exit code | Outside |
| `is_error` true, whatever `subtype` says | Outside |
| Any other `terminal_reason` | Outside |
| No `structured_output`, or one that is not an object | In the card |

Outside the card means another try may well succeed and the card is not to blame: the login, the
API or the machine. The usage is taken as Claude Code gives it: `usage`, `modelUsage`,
`total_cost_usd`, `duration_ms` and `num_turns`.

**The model and the limits** are the job's, from its project's settings as they were when it was
handed out, see "Jobs"; the worker has no model or limit of its own. The turns, 200 by default, and
the spend, 25 USD by default, Claude Code enforces, overshooting by about a
turn; the minutes, 90 by default, the worker enforces by ending the process and every process still
in its tree. A job without a model, or with one that is not a model's name, lowercase letters and
digits with single dots or hyphens between, is a protocol error: the worker refuses it before
anything runs and sends it back failed outside the card, "The job carries no model the worker can
pass to Claude Code, so Dev flow and the worker disagree on the protocol", so no value given as
`--model` is read as another option. One the agent
detached from that tree, by forking twice, keeps running as `agent`; the accepted risk under "The
agent's copy has no credentials" in `docs/devflow-architecture.md` covers it.

**The token** is handed to the run in its environment only. The worker never writes it to a file,
logs it or sends it back: `AgentCredential` prints as redacted, and the token's value is replaced
by `[redacted]` in Claude Code's standard output and standard error before anything reads them, so
neither the report, the stderr kept nor a reason can carry it out.

**The project's values** its job carried, `values`, are handed to three processes only, in their
environment, beneath the worker's own variables: the agent's run, the check and the start,
`AgentUser.WithValues`. Git, the copies, the pictures, the clean up and the login check get none,
and the worker's own process never has them. It keeps them only for the job, as it keeps the
token, and scrubs each, with `ValueScrub`, from everything it sends, the result's every text,
before it leaves, and from every line it logs while the job runs, `WorkerLog.Hiding`; Dev flow
scrubs what comes again, see "Setting up a project". A picture's bytes are sent as they are.

**Its own user.** The process starter, `SystemProcessStarter`, takes the user to run as, `agent`
in the image, and starts Claude Code, the check and every git command in the agent's copy through
`setpriv --reuid agent --regid agent --init-groups`, which keeps the environment as built; Claude
Code refuses `bypassPermissions` as root. The worker itself runs as root, so what a job needs kept
from the agent stays out of the agent's reach. Without a user, as in the tests, it starts the
program directly.

**A build job**, `BuildJob` in `src/DevFlow.Worker/Build/`, from the job to its result. The folders
are `JobFolders`: `/run/devflow/<job>/`, root's alone; `/run/devflow-handover/<job>/`, root's, mode
755, where root writes the bundles the agent clones from, which the agent reads and cannot write;
and `/work/<job>/`, the agent's, where root writes nothing:

1. **Refused before anything runs** when the job's branch is the repository's default branch or its
   base, or either is not a plain branch name: letters, digits, `.`, `_`, `-` and `/`, not
   beginning with `-` or `/`, without `..`, `//` or `@{`, and not ending in `/`, `.` or `.lock`.
   The result is a failure in the card, so the card stops rather than coming back.
2. **The worker's own repository.** Root makes `/run/devflow/<job>/`, mode 700, and clones the
   repository there with the job's push key, `git clone --bare`, into `repo`. The job's branch is
   the remote's when it has one, from a run that was lost, and otherwise made at the base with
   `git update-ref`, which refuses one already there; `HEAD` points at it.
3. **The agent's copy.** Root makes `/run/devflow-handover/<job>/` and writes a bundle of the
   branch and the base there, `copy.bundle`, mode 644. The agent makes `/work/<job>/`, and
   `/work/<job>/self` beside where its copy goes, its folder for the pictures it takes of its own
   pages, see "Screenshots", and clones the
   bundle into `/work/<job>/copy`, with `user.name` and `user.email` the job's committer, the app's
   bot, in the copy's config; the bundle is removed, so the copy's remote is a path that no longer
   exists and holds no credentials.
4. **The agent** runs there as `agent`, through `IAgent`, with the job's brief, report schema,
   model, limits and Claude token. The worker ends it at the job's `minutes`, whatever it is
   doing, by cancelling it, which ends its process and every process still in its tree; that is a
   failure in the card, "it ran past the time limit of <minutes> minutes and was ended".
5. **What it left uncommitted**, tracked or new and not ignored, is committed in the copy, as
   `agent`, "Work the agent left uncommitted". Ignored files, such as a build's output, stay out.
6. **Back to the worker.** Root fetches the branch from the copy into its own repository, without
   force, so a history the agent rewrote is refused, a failure in the card. The copy's side,
   `git-upload-pack`, runs as `agent` with its environment reset, through `--upload-pack`.
7. **The check**, when the agent succeeded: the worker sends `progress` `checking`, and again
   every 5 minutes while the check runs, so Dev flow keeps seeing it; each line of its output goes
   to the job's log as it is written, see "The job's log, sent as it runs"; root bundles the fetched
   head into the handover folder, `check.bundle`, the agent clones it into `/work/<job>/check`, and
   the job's `check` runs there as `agent`, `sh -c` with standard error joined to standard output,
   in an environment of the project's values the job carried, then
   `HOME`, `PATH`, `LANG`, `CI=true`, `DEVFLOW_CACHE_DIR` and `DEVFLOW_BASE_COMMIT`, which win,
   for at most the job's `limits.check_minutes`, the project's `check_minutes`, or 30 minutes when
   the job carries none. Its exit code and the last 200 lines of its output go in the result; past
   its limit it is ended and its output says "The check ran past <n> minutes and was ended".
   When it failed, or ran past its limit, the result also has `failures`, the lines of its whole
   output, not only of the last 200, that show what failed, made by `CheckFailures.Of` in
   `src/DevFlow.Protocol/`, plain code that no agent reads the output for: a line is a failure when
   it is one a common test tool prints for one, for any project, xUnit's `[FAIL]` and `dotnet
   test`'s `Failed <name> [4 ms]` and `Failed!`, pytest's section heading, `E` lines, `FAILED`
   and `ERROR` summary and `1 failed` line, Vitest's `FAIL`, `×` and `Tests  1 failed`,
   `cargo test`'s `... FAILED`, `---- <name> stdout ----`, a panic and `test result: FAILED`, a
   shell test's `FAIL` line, and a compiler's error with its code, its colours removed. Each is
   shown with 2 lines before it and 10 after, where its message is, places that touch made one,
   each under "Lines <first> to <last> of <all>:"; at most 150 lines and 64,000 characters, each
   line cut at 300 characters, the earliest places first, and "<n> more failure lines in the output are
   left out." when some do not fit. It is empty when nothing is recognised, and null for a check
   that passed. It is scrubbed of the project's values with the output. When
   the agent failed the check does not run, since Dev flow judges the failure first.

   `DEVFLOW_BASE_COMMIT` is the commit the job's branch was made from, where the branch at its head
   parts from its base, `git merge-base` of the two read by root in its own repository: for a
   card's build or fix, the base's head when its branch was made, the feature's branch or the
   default branch; for a recheck, the base Dev flow brought in; for a conflict, the default
   branch's commit it merged. It is an ancestor of the head, so the check's clone, made from a
   bundle of the head, holds it, and `git cat-file -e "$DEVFLOW_BASE_COMMIT"` succeeds there. A
   check of the recipe, and so a trial, is no card's and is given none, and neither is a check
   whose base git cannot find, which the job's log says; a check that scopes itself by it checks
   everything then. `DEVFLOW_CACHE_DIR` is `/home/agent/.cache/devflow`, owned by `agent` and
   made before every check, which no job removes: it lasts while the worker's container lives and
   is gone when it is rebuilt or replaced, since it is in the container's own filesystem, never a
   volume, a mount or a tmpfs. Dev flow never reads either; what a check may do with them is "The
   format of `.devflow/`" under "Starting a worker".
8. **The push**, whatever the check said, and for a card's build or fix only when the branch has a
   commit beyond its base, the rule a stop keeps: with none, from an agent that failed or changed
   nothing, root logs "<branch> has nothing beyond <base>, so nothing is pushed.", and the result's
   `head_commit` is null. Work the agent wrote and left uncommitted is a commit by step 5, so it is
   pushed. A feature's fix keeps its own rule, see "Fixing a feature", and a conflict and a setup
   push as below. First, unless the job is a conflict or its `ci_changes`
   is `allowed`, root reads the paths the work changes, `git diff --name-status -z -M` from the
   merge base of the base and the head to the head, both paths of a rename counted; when one's
   first two folders are `.github` and `workflows`, whatever their case, nothing is pushed, and the
   job fails in the card, `head_commit` null, naming the first such path, here `.github/workflows/ci.yml`, for `off`: "The work
   changes .github/workflows/ci.yml, which this project does not let agents push: turn on "Agents
   may change CI" in the project's settings to allow it", and for `not_granted`: "The work changes
   .github/workflows/ci.yml, and this project lets agents change CI, but GitHub has not granted
   this app Workflows for the repository: accept it on the app's installation page". As a failure
   in the card, the next run is told why and a second in a row stops the card. A change elsewhere
   under `.github/`, such as `.github/actions/` or `.github/dependabot.yml`, is pushed as any other.
   A conflict's merge is checked against its base commit instead, see "A conflict job" below.
   Then a fresh key from the push key route, `PushCi` for an `allowed` run or a `base_only`
   conflict, and
   `git push origin <head>:refs/heads/<branch>` from root's repository, never with force. A
   refused push is a failure outside the card, its reason what git said, and `head_commit` null,
   an `allowed` run's included.
9. **The pictures**, when the agent succeeded, the check exited 0 and the push went through: the
   project is started from a clean copy of the pushed commit and the report's pages are taken, see
   "Screenshots"; or, for a job carrying `pictures`, the pictures the report names are read from the
   check's own copy of step 7, `/work/<job>/check`, which is still there, and the project is not
   started, see "From the project's own tests" under "Screenshots". The worker says `progress`
   `checking` every 5 minutes meanwhile, as during the check, and what the project's start prints
   goes to the job's log as the check's output does. Nothing that happens there fails the job.
10. **The result** is sent, see "Jobs", after the job's log's last lines: the agent's report on a success, or the failure; the check;
   the head commit pushed; the auth method, usage and the last 200 lines of the agent's standard
   error; the duration; and the pictures' names and note, when they were tried. A push key or a
   result Dev flow is away for is asked again, 5 seconds doubling to 60, for at most 10 minutes.
11. **Afterwards** the folders are removed: root's two by root, and `/work/<job>/` by the agent,
    `rm -rf` as `agent`, so a link it left there, or the folder replaced with one, is removed as
    the link and nothing is removed that the agent could not remove itself. The worker asks for its
    next job. The container, its tools and its caches are kept.

**A whole feature's fix** is carried as a card's fix, see "Fixing a feature" under "Reviewing a
feature", on the feature's branch from `to_fix.commit`, with three differences: a branch that is
elsewhere on the remote runs nothing and fails outside the job, since the commit came from the
feature's watch, which can lag; its commit is pushed only when the agent succeeded with a report
that `Report.TryRead` reads as `done` and its check passed, since the feature's branch is shared and
is the head of its pull request to the default branch, so a fix that failed, stopped or reported out
of its form pushes nothing and names no commit, and for a report stopped or out of form the check is
not run; and it takes no pictures, since nobody reads them.

**A conflict job** is carried as a build, see "A conflict" under "The end of a feature", on the
feature's branch from `to_resolve.feature_commit`, with these differences:

- **The copy.** The branch must be on the remote at `feature_commit`; when it is elsewhere nothing
  runs, a failure outside the job, since the commit came from the feature's watch, which can lag.
  `default_commit` must be in the repository, or it fails in the job; root moves its own ref of the
  default branch to it, in its own repository, which never pushes it, so the bundle carries it and
  the agent's copy holds it as `origin/<default>`.
- **The agent** merges it and resolves the conflict, as its brief says. What it leaves uncommitted is
  not committed for it: the merge commit is the whole of its work, and a second commit would be
  refused below.
- **One merge commit.** When the agent succeeded, root reads the fetched head's parents with
  `git rev-list --parents -n 1`: it must be one new commit on `feature_commit`, a merge of exactly
  two parents, `feature_commit` first and `default_commit` second. Anything else, no new commit, a
  second commit on top, a commit that is not a merge, a merge of more, or of another commit, is a
  failure in the job, and nothing is checked or pushed.
- **The check** runs on a clean copy of the merge, as a build's. When it fails, nothing is pushed:
  the feature's branch is the base of every later job of the feature, so it only gets a merge whose
  check passed, and the result carries the check with `head_commit` null.
- **The remerge diff**, `git show --remerge-diff --no-color --format= <merge>` as root in its own
  repository: what the agent chose against what git's own merge would have left, and nothing for
  the files that merged cleanly, cut beyond 1 MiB with a line saying so. A git that cannot make it
  is a failure outside the job, before anything is pushed.
- **Its workflows**, before the push. Root compares the merge's `.github/workflows/` with
  `default_commit`'s, `git diff --name-status -z --no-renames <default_commit> <merge>`, the folders
  in any case. Any difference, a workflow changed, added or removed, the agent's or the branch's
  own, is not pushed, whatever `ci_changes` says, and fails in the job, `head_commit` null, "The
  merge changes .github/workflows/ beyond what <base> has, so it was not pushed", which waits for
  the owner; so a card allowed to change CI whose conflict keeps its own workflow changes waits for
  him. Identical, the merge carries what the base changed there and nothing more, and a `base_only`
  run pushes it with a `PushCi` key. A `not_granted` run whose merge's workflows differ from
  `feature_commit`'s, which GitHub would refuse with a `Push` key, is not pushed either, "<base>
  changed CI since this card started. Grant the app Workflows on GitHub to bring it in.".
  `ConflictBuildTests` hold each.
- **The push**, without force, of the merge to the feature's branch, and the result with the
  remerge diff. No pictures are taken.

Every root git command runs in `repo`, or in `/run/devflow/<job>/` for the clone that makes it,
with `-c core.hooksPath=/dev/null`, `HOME` that folder and no system or global config, and never in
the agent's copy. The push key reaches git only in the environment of the clone and the push, as an
`Authorization` header for the clone address through `GIT_CONFIG_COUNT`, never in an argument, a
file or a remote's address, and is replaced by `[redacted]` in anything git says that is kept.
Every git command in the copy runs as `agent` with hooks, `core.fsmonitor` and commit signing off,
so nothing the agent planted runs or stops the worker's commit. A worker that is stopped mid job
removes the folders and sends nothing: the run is found lost and the card handed out again, on its
branch if it was pushed. A step that fails for another reason, a fetch, a clone or the worker
itself, is a failure outside the card, so the card is queued again.

**Publishing.** One self-contained file carrying its own .NET runtime, so a project's image needs
no .NET, for each Linux a worker runs on:

```zsh
dotnet publish src/DevFlow.Worker -c Release -r linux-arm64 -o <folder>
dotnet publish src/DevFlow.Worker -c Release -r linux-x64 -o <folder>
```

Naming a runtime makes it self-contained and one file, with its symbols inside it, and
`InvariantGlobalization` means the image needs no ICU either. `RuntimeIdentifiers` in the worker's
and `DevFlow.Protocol`'s project files, and the single-file analyzer turned off, keep one
`packages.lock.json` that holds for the build and the publish alike, on any machine: the analyzer
comes in an implicit package, `Microsoft.NET.ILLink.Tasks`, that a source-built SDK, such as
Homebrew's on the Mac mini, serves with another hash than nuget.org's, which fails a locked
restore on one side or the other.

**Running it** by hand, against Dev flow from "Running it" above, with a key made on a project's
page:

```zsh
DEVFLOW_URL=http://127.0.0.1:8084 DEVFLOW_PROJECT_KEY=<the key> dotnet run --project src/DevFlow.Worker
```

**Its tests** are `tests/DevFlow.Worker.Tests/`, run by the same `dotnet test` as Dev flow's own,
with the same two database strings. `Build/` runs whole build jobs on a bench, `BuildSupport.cs`:
Dev flow in process handing out a card, the fake code host's real bare git repository as the
remote, folders of the test's own, both users' processes recorded, and an agent that writes and
commits as the test says. `BuildJobTests` checks the copy, the agent, the check, the push and the
result; `Screenshots/ScreenshotJobTests` the pictures, on the same bench with the project's start
faked by `FakePageStarter`, its url by `FakeProbe` and Playwright by a script on the agent's `PATH`
that records what it is asked and writes a PNG, and with the process group ended for real where
`setsid` exists, on Linux, skipped on macOS, which has none; `GitSafetyTests` that root runs git
only in its own repository, that hooks and an
`fsmonitor` the agent planted never run, that the push key never reaches anything the agent can
read, and that a push is never forced or to the default branch; `ConflictBuildTests` a conflict job,
on a feature staged resolving with real conflicting commits, its copy, the one merge commit rule,
the check, the push and the remerge diff; `BuildPartsTests` the branch
names refused, the result sent again while Dev flow is away, and the output's tail. The test
machine has one user, so both users are the test's own there; that the agent cannot read root's
files or environment is checked on the built image, by `base-image.test.sh`. `WorkerLoopTests` runs the worker against Dev flow in process,
on a database of its own, through `DevFlow.Tests`' harness, which that project references, and
against a Dev flow played from a script, on a clock the test moves. `ClaudeAgentTests` runs
`ClaudeCodeAgent` on a fake process starter answering with the streams of Claude Code's runs in
`Claude/stream/`, each judged as its recorded answer in `Claude/` was, whose README says where they
come from; `StreamLinesTests` checks the log line each event makes, its scrubbing and cut, and the
usage so far; `ProcessStarterTests` checks that a real process gets only the environment given, and
that each line it writes reaches the line sink while it runs. `ProtocolTests` checks that Dev flow's routes take the shared
types and that both sides write them as `contracts/devflow/openapi.json` says, `ProjectFileTests`
reads `project.json` and keeps `ProjectFile` and its schema in step, and `PublishTests` publishes
for both runtimes, in locked mode, in a folder of its own.

## Claude login

The Claude login is the token the owner makes with `claude setup-token`, which every run of his
is handed so it runs on his subscription. Why it is held by Dev flow, and how it reaches a run, is
"Workers" in `docs/devflow-architecture.md`.

**As the owner does it.** In a normal terminal, run `claude setup-token`; on the Projects page press
"Give a token" on the Claude login's line, paste what it printed, then "Save". The field closes and
the line says when it was given and when it is due, a year later. A month before then the line,
the nav's dot and the front page's card say it is due: make a new token the same way and paste it
after "Replace". "Remove", beside the field "Replace" opens, forgets it.

**One per user**, not per project, since the subscription is the user's. The token is sealed in
the vault, see "The vault", under the purpose `claude-login`, and nowhere else.
`ClaudeLogins`, in `src/DevFlow/ClaudeLogin/`, does everything with it, through the door as the
user.

**Its year is counted from when it was given.** Claude Code does not say when a setup token runs
out: `claude auth status --json` reports `loginExpiresAt` as `null` for one. So Dev flow records
`given_at` and counts: `renew_by` is `given_at` plus 365 days, the state is `due_soon` from 31
days before `renew_by`, and `expired` from `renew_by` on. Replacing it starts the year again. The
clock is the app's `TimeProvider`, so a test moves it.

**The check on save** is only that it looks like a setup token: `sk-ant-oat` followed by at least
one more visible ASCII character, no space or line break, at most 512 characters, once the space
around a paste is dropped. Dev flow does not ask Anthropic whether it works; a worker checks the
login before every run.

The routes, in `ClaudeLoginEndpoints`, the user's, origin checked:

- `GET /devflow/api/claude-login` answers
  `{"set": true, "given_at": "<time>", "renew_by": "<time>", "state": "ok"}`, with `state` one of
  `none`, `ok`, `due_soon` and `expired`, and both times null with `none`. Never the token.
- `PUT /devflow/api/claude-login` with `{"token": "sk-ant-oat…"}` seals it, replacing any before
  it, given now, and answers the status it leaves, `200`. Anything that does not look like a setup
  token is `422` naming `token`, never repeating what was sent, and nothing is stored.
- `DELETE /devflow/api/claude-login` forgets the login and its sealed token, `204`, whether or not
  there was one.

**Opening it for a run** is one method, `ClaudeLogins.ForRun(runUserId)`, and nothing else opens
it. It opens through the door as the run's user, so no one else's is visible, and the vault's
binding to the user it was sealed for refuses a token moved to another, with `VaultException`. It
answers a `ClaudeToken`, which prints as `ClaudeToken { sealed }`, so a log line or an exception
naming it does not reveal it. It is called only when a job is handed out, so the token leaves Dev
flow only inside a job's answer to its own user's worker, see "Jobs". It opens an expired login
too, since its expiry is only counted; handing out reads the status first, and hands out nothing
past `renew_by`.

The table, from `migrations/0008_claude_logins.sql`, guarded like every scoped one:
`claude_logins`, `user_id`, its primary key, `secret_purpose`, always `claude-login`, and
`given_at`. `(user_id, secret_purpose)` references `secrets (user_id, purpose)` with
`ON DELETE CASCADE`, so a login cannot be recorded without its sealed token, and removing the
token removes the login.

## The API key

The API key is an Anthropic API key the owner makes in the Claude Console and gives Dev flow once,
which a run of a project set to run on it, `runs_on` `api_key` or `subscription_then_api_key` in
"Settings" under "Cards", is handed in place of the Claude login, so the run is billed to his Anthropic account rather than
drawn from his subscription. Why it is one per user, and how it reaches a run, is "Workers" in
`docs/devflow-architecture.md`.

**As the owner does it.** On the Projects page press "Give a key" on the Anthropic API key's line,
paste the key, then "Save"; then, on a project's settings page, choose "Your subscription, then the
API key at its limit" or "The API key only" under "Runs on" in "Usage", set "API key spend a day,
USD", and save. "Replace" gives another; "Remove", beside its field, forgets it, and is refused
while any project runs on it.

**Three ways to run.** `runs_on` is `subscription`, the default, which waits at the subscription's
usage limit, see "The usage limit's reset" under "Stops"; `subscription_then_api_key`, which runs on
the subscription and continues on the key while the user's subscription is limited; or `api_key`,
the key alone. Which credential a job carries is `RunsOn.Carried(runs_on, limited)`, read when the
job is handed out and again under the project's lock: the key on `api_key`, and on
`subscription_then_api_key` while `subscription_limits` holds a reset still to come; the
subscription otherwise. Nothing switches a project continuing on the key back but the reset: the
first job handed out after it carries the subscription again. Such a project needs a Claude login
only while its jobs carry the subscription, and the key only while they carry the key, though
saving it onto the key needs one given, as `api_key` does.

**The daily cap**, `api_daily_usd` in "Settings" under "Cards", is required on either way of running
on the key, a whole number of US dollars from 1 to 1000, the page proposing 20, and null on the
subscription alone. `ApiCap` in `src/DevFlow/Usage/` counts the `cost_usd` of the project's runs
whose `credential` is `api_key` and that finished since the latest midnight in the user's zone, read
through `DevFlowTime`; a run under way counts once it finishes, so a day overshoots by one run at
most, which the spend per run bounds. It is Claude Code's estimate, not Anthropic's bill, so it is a
guard against a day of runs rather than an exact limit; the spend limits set on the key in the
Claude Console are the hard one. While the project's jobs carry the key and that spend is at
least the cap, `RunDecision` answers `WaitReason.ApiCapReached(Spent, Cap, LiftsAt)`, "API key spend
reached for today, <spent> of <cap> USD", where the usage limit's reason sits, after the budget and
the schedules, so a check, which runs no model and spends nothing on the key, still goes. It lifts at
the next midnight, at once on a raise, and for a project continuing on the key at the subscription's
reset when that comes first, since its jobs then carry the subscription. Worked out each time and
never stored, like the daily budget, and not an item on "Needs you", as the usage limit is
not; Running now says it, with "Change how it runs", which opens the card "Usage". Handing out a job
that runs a model reads it again under the project's lock.

**Where money shows.** Tokens and time are what Dev flow shows; the key's spend is the one place
money is real. While a project's jobs carry the key, its page's Workers card says "Running on the API
key until <time>", the subscription's reset as wall clock in the user's zone, or "Running on the API
key" on the key alone, with "<spent> of <cap> USD today", from `on_the_key` in the workers list. Usage
and history lists, per project, each day of its last 30 the key was used, "API key: <n> USD".

**One per user**, as the Claude login is. The key is sealed in the vault, see "The vault", under the
purpose `anthropic-api-key`, and nowhere else. `ApiKeys`, beside `ClaudeLogins` in
`src/DevFlow/ClaudeLogin/`, does everything with it, through the door as the user. An API key does
not run out by itself, so nothing is due and nothing needs the owner.

**The check on save** is only that it looks like an API key: `sk-ant-api` followed by at least one
more visible ASCII character, no space or line break, at most 512 characters, once the space around
a paste is dropped, so a setup token is refused. Dev flow does not ask Anthropic whether it works; a
run it is refused on fails outside its card, as `Claude/invalid-api-key.json` in the worker's tests
recorded, "Invalid API key".

The routes, in `ApiKeyEndpoints`, the user's, origin checked:

- `GET /devflow/api/api-key` answers `{"set": true, "given_at": "<time>"}`, or
  `{"set": false, "given_at": null}`. Never the key.
- `PUT /devflow/api/api-key` with `{"key": "sk-ant-api…"}` seals it, replacing any before it, given
  now, and answers the status it leaves, `200`. Anything that does not look like an API key is
  `422` naming `key`, never repeating what was sent, and nothing is stored.
- `DELETE /devflow/api/api-key` forgets the key and its sealed secret, `204`, whether or not there
  was one; or `409`, "These projects run on it: <names>", while any of the user's projects has a
  `runs_on` other than `subscription`, and nothing is removed. It takes the key's row for update
  before it looks, and saving settings onto the key holds that row with a share lock, so the two
  never pass each other.

**Opening it for a run** is one method, `ApiKeys.ForRun(runUserId)`, and nothing else opens it. It
opens through the door as the run's user, and the vault's binding to the user it was sealed for
refuses a key moved to another, with `VaultException`. It answers an `ApiKey`, which prints as
`ApiKey { sealed }`. It is called only when a job of a project on the key is handed out, so the key
leaves Dev flow only inside a job's answer to its own user's worker, as its `credential`, see
"Jobs". A project whose jobs carry the key needs no Claude login: `no_claude_login` and
`claude_login_expired` hold only projects whose jobs carry the subscription.

The table, from `migrations/0059_api_keys.sql`, guarded like every scoped one: `api_keys`,
`user_id`, its primary key, `secret_purpose`, always `anthropic-api-key`, and `given_at`.
`(user_id, secret_purpose)` references `secrets (user_id, purpose)` with `ON DELETE CASCADE`. The
setting `runs_on` and each run's `credential`, `subscription` or `api_key`, so spend on the key can
be counted apart, are from `migrations/0060_runs_on.sql`; `subscription_then_api_key` from
`migrations/0062_subscription_then_api_key.sql`; and `api_daily_usd`, with the check that it is null
exactly on the subscription alone, from `migrations/0063_api_daily_usd.sql`, which gave a project
already on the key 20.

## Jobs

A job is one card, or for a conflict or a whole feature's review or fix one feature, or for a reading the cards of a feature or a card on its own, handed to one worker, with what the worker needs
for it and nothing more; a run is Dev flow's record of it, from when it was handed out to when its result came back or it was
found lost. Why it is built so is "Handing out work" in `docs/devflow-architecture.md`. It is
`Dispatcher`, `RunDecision`, `JobStore`, `RunStore`, `RunLogStore`, `RunLogFeed`, `JobEndpoints` and
`FakeWorkerEndpoints` in `src/DevFlow/Jobs/`, the brief in `src/DevFlow/Briefs/`, and the job's, the
result's, the log's and the report's types in `DevFlow.Protocol`'s `Jobs.cs`, `Log.cs` and
`Report.cs`, which the worker program shares.

Every route below is the worker's, under the worker scheme, see "Workers". A job's own routes
answer only the worker holding it, named by `worker_id`, while it runs, and mark that worker seen;
anything else, another worker of the same project, a job of another project or user, or one that
has finished, is the same `404` "No such job". No `worker_id` is `422`.

**Handing out.** `POST /devflow/api/worker/jobs/next`, with `{"worker_id"}`, marks the worker seen,
then asks the one rule, `RunDecision` in `src/DevFlow/Jobs/RunDecision.cs`, which "Next up" on
Running now reads too, see "Running now" below. It reads the project's situation for that worker in one query, from the SQL each gate is kept
in, and answers run, a wait with its `WaitReason`, or nothing to do. Its gates, in this order, the
first that holds deciding, each with the sentence the page shows:

1. `AllPaused`, the owner paused every project, see "Pausing" below: "Everything is paused:
   continue it", acted on by the switch on Running now, the same tab, so not linked.
2. `Paused`, the owner paused the project: "Paused: continue it", on the project's page.
3. `OutsideSchedule(next start)`, the project runs by schedule and now is in no window that is on,
   see "Schedules" under "Cards": "Outside its schedule, runs again <day time>", such as "Mon
   09:00", wall clock in the user's zone, the next start of a window that is on within 8 days, or
   "No schedule is on" with none on, acted on in the card "When it runs" on the settings page.
   With "Run now anyway" on a feature or a card, the rule goes on past it for what that covers
   alone, see "Run now anyway" below.
4. `NeedsRebuild`, the worker needs a rebuild, see "Starting a worker": "Its worker needs building
   again".
5. `ProjectStopped`, see "Watching branches": "The project is stopped: resume it", on the project's
   page.
6. `Unwatched`, its default branch not read for 5 minutes: "Its default branch has not been read
   for 5 minutes".
7. `CannotRun(until)`, the project's wait after failures outside its cards, see "Stops", unless the
   last was Claude's usage limit with a reset: "Dev flow cannot run its cards: <why>", on the
   project's page.
8. `NeedsSetup`, the worker's setup version has no check that passed: "Its recipe is being checked"
   while one runs, "It needs setting up" after one failed, and for a worker built from no recipe
   with no setup job to take. A check due is what runs here instead, since it runs no agent and so
   needs neither a Claude login nor room under the usage limit, see "Setting up a project". So does
   a card's recheck when it is the next job, once the project is set up, for the same reason, see
   "A recheck" below.
9. `NoClaudeLogin`, no Claude login, or one past `renew_by`, only for a project whose `runs_on`
   is `subscription`; one due soon still works: "No Claude login" or "The Claude login has
   expired", in the settings. A project on the API key skips it; with no key given it hands out
   nothing, which the key's removal refusing and the settings' check keep from happening.
10. `UsageLimit(until)`, the project's wait when the last failure outside its cards was Claude's
   usage limit and its reset was believed, `until_reset` on `project_waits`: "At Claude's usage
   limit until <time>", in UTC; it does not read the user's zone yet.
11. `NoWorker`, no worker of the project seen in the last 2 minutes, `RunStore.Silence`, the same 2
   minutes a run is lost after: "No worker is running for <project>", on the project's page. The
   worker asking was just seen, so it never holds a job back, only the page.

Past them a worker built from no recipe runs its setup's next job, and any other the kind of job
`JobStore.NextKind` finds, a recheck first, then a card's review, a feature's review, a card's fix,
a feature's fix, a conflict, a reading and a build, `204` when there is none: no card that is
`queued`, waits for nothing, and was picked with its body, and, for a card of a feature, is let
start by its feature, see "A
feature's cards" below; such a card is built only once it was read, and read first otherwise, see
"Reading a card" below. A wait is `204` too.

For each card waiting, queued, reviewing or fixing with no run under way, `RunDecision.Cards` gives
its own decision in the order cards are handed out: the project's wait when it has one; then
`WaitsForCard(issue)`, "Waits for #<n>, which it depends on", for the first open issue a queued card
is blocked by, `waits_for`, or the card before it in its feature, `CardStore.HeldBackBy`;
`WaitsForAnswers(n)`, "Waits for your answers on #<n>", on "Needs you", when that card needs
answers; for a job due, `NeedsSetup` while the project runs its setup or its check first, or before
the settings step is done for a reading or a build; `WorkersBusy(worker)`, "Next for <worker>, after
its current run", when every worker seen lately has a run under way, naming the one whose run started
first; and otherwise run. Which job is due for a card is read from the predicates the claims use,
`JobStore.Reviewable`, `JobStore.Fixable`, `ReadingStore.Due` and `JobStore.Buildable`, so the two can
never say different things; `RunDecisionTests.TheDispatcherDoesWhatTheRuleSays` holds the dispatcher
to it in staged worlds.

After a run decision, the dispatcher answers `204` when the code host does not answer something a
job needs: the repository's default branch, `.devflow/project.json` on it, valid as "The format of
.devflow/" says, its clone address, the app's committer, a push key, or, for a feature's first card,
the feature's branch. Each is logged as a warning naming what was missing, and the worker asks again
on its next turn.

Otherwise it takes the first such card in the order "Cards" gives, high, none, low, each oldest
first, with `SELECT … FOR UPDATE SKIP LOCKED`, so two workers asking at once never get the same card
and neither waits, passing over a card that still has a run under way, which a read can leave
queued; moves it to `building`; records a run for the worker; and answers `200` with
`Cache-Control: no-store`, the job, a `DevFlow.Protocol` `Job`:

| Field | What it is |
|---|---|
| `job_id` | The run's id, which the job's routes take |
| `kind` | `build`, `review`, see "Review", `fix`, see "Fixing", `conflict`, see "A conflict" under "The end of a feature", `feature_review`, see "Reviewing a feature", `feature_fix`, see "Fixing a feature" there, `read`, see "Reading a card" below, `recheck`, see "A recheck" below, `check`, see "Setting up a project", `setup`, there too, or `try`, a copy of a feature, see "A copy's run" below |
| `card` | `number`, `title` and `body`, as the card was picked; for a conflict or a whole feature's review or fix, the feature's parent's; for a reading, the feature's parent's, or the card's on its own |
| `repository` | `owner`, `name`, `clone_address`, where git fetches and pushes it, and `default_branch` |
| `branch` | `devflow/<number>-<slug>`: the title lowercased, each run of anything but ASCII letters and digits one hyphen, trimmed, cut to 40 characters; `devflow/<number>` when nothing is left |
| `base` | The branch the card's branch is made from: the default branch, or the feature's branch for a card of a feature |
| `brief` | What the agent is asked, see "The brief" below |
| `report_schema` | `contracts/devflow/report.schema.json`, the report's form; for a review the verdict's, and for a reading `contracts/devflow/reading.schema.json`, the reading's |
| `check` | `check` from the project's `.devflow/project.json` on its default branch, read as the app; empty for a reading, which runs none |
| `credential` | What the agent logs in with, the one the project's `runs_on` names when the job was handed out: `{"kind": "subscription", "secret": "<the run's user's Claude token>"}`, see "Claude login", or `{"kind": "api_key", "secret": "<their API key>"}`, see "The API key"; null on a check and a recheck, which run no agent. The run records its `kind` as `credential`. The worker refuses an agent's job without one of the two kinds and a secret as a protocol error, outside the card, and scrubs the secret from everything it sends back, as it did the token |
| `values` | The project's values, each `name` and `value`, opened in the transaction that takes the work, on every job that runs the project's code, a build, a fix, a conflict, a feature's fix, a setup, a check and a recheck, and a copy of a feature; an empty list on a reading and a review, of a card, a feature or a setup, which run none of it. See "Setting up a project" and "The worker" |
| `push_key`, `push_key_expires_at` | A key the app made for this job, narrowed to fetching and pushing the repository's code, `Push`, never `PushCi` whatever `ci_changes` says, and when it stops working, an hour on |
| `ci_changes` | Whether the run may push changes to the project's `.github/workflows/`, decided when the job is handed out and recorded on the run as `ci_changes`, `migrations/0074_run_ci_changes.sql`: for a build, a card's fix, a feature's fix, a setup and a setup's fix, `allowed` when `agents_change_ci` is on and the installation's grant, read through `ICodeHost.WorkflowsGranted` and kept five minutes, is `granted`; `not_granted` when it is on and the grant is not granted or could not be read; and `off` otherwise. A conflict reads the grant alone, whatever `agents_change_ci` says: `base_only` when it is `granted`, and `not_granted` otherwise, `migrations/0078_run_ci_changes_base_only.sql`; its merge may carry what its base changed in `.github/workflows/` and nothing more, which the worker's root checks, see "A conflict job" under "The worker". A reading and every review carry `off` and read no grant. The push key route follows it, see "A fresh push key", and the worker checks the work against it before its push, step 8 of "A build job"; the brief says it, see "The brief". The worker refuses a job with any other value as a protocol error, outside the card |
| `committer` | `name` and `email`, the app's bot, `<app-slug>[bot]` and `<id>+<app-slug>[bot]@users.noreply.github.com`, read once from GitHub's `GET /users/<app-slug>[bot]` and kept; `devflow-fake[bot]` with a fixed address in the fake mode |
| `limits` | `turns`, `budget_usd` and `minutes`, the project's `run_turns`, `run_budget_usd` and `run_minutes` when the job was handed out, 200, 25 and 90 by default, and `check_minutes`, its `check_minutes`, 30 by default, the longest its check may take; a check, a recheck and a trial, which run no agent, carry 0 turns and 0 spend, and their `check_minutes` as `minutes` too. A worker reads a job without `check_minutes`, from a Dev flow before it, as 30 |
| `model` | The model Claude Code runs on, given as `--model`: the project's `model_building` for a build, a fix, a conflict and a feature's fix, its `model_reviewing` for a review of a card or of a feature, its `model_reading` for a reading, `opus` by default; read when the job was handed out |
| `to_resolve` | For a conflict, `feature_commit`, the commit the feature's branch is at, and `default_commit`, the default branch's commit to bring in; null on any other job |
| `to_review_feature` | For a whole feature's review, what it reads besides the code, see "Reviewing a feature"; null on any other job |
| `to_read` | For a reading, `cards`, each card it reads, `number`, `title` and `body` as picked, in the feature's order, which the reading must answer for each exactly once; null on any other job |
| `to_recheck` | For a recheck, `commit`, the merge commit Dev flow made bringing the card's base in, which the worker checks; null on any other job |
| `to_try` | For a copy of a feature, `commit`, the copy's commit, which the worker checks out exactly, and `origin`, where people open it, a scheme and a host with an optional port and no path, which the project is given as `DEVFLOW_ORIGIN`; null on any other job |

The model and the limits are read from the project's settings in the transaction that takes the
card, so the job carries them as they are then, and the run keeps them whatever is changed after;
the run records its `run_minutes`, from `migrations/0037_models_and_limits.sql`.

Everything the job needs from the code host is read before the card is taken, so the row lock is
held for one short transaction and never while GitHub answers; a push key made for a card another
worker took first is dropped unused. The project's page says when the Claude login stops work for a project on the
subscription: `GET /devflow/api/projects/{id}/workers` answers `held`, `no_claude_login`,
`claude_login_expired` or null, and the Workers card shows it, see "The pages".

**A copy's run**, kind `try`, runs a copy of a feature until it is told to stop, see "Trying a
feature": it is handed only to the worker of the copy's try slot, built from the copy's commit,
with no card, brief, check, model or credential, the feature's branch as `branch` and the default
branch as `base`, the commit's own `start` and `url`, the project's values, a key that only
fetches, `limits.minutes` 150, which the worker does not hold it to, and `to_try`. No pause,
schedule, budget, limit or watch holds it. Its worker posts the project's output as the run's
log and says `up` at `progress`, `{"worker_id", "state": "up"}`, once the project answers; it
hears that it is to end from the answer to a post to its log, as "Stop now" works, which closing
the copy asks. Its result is `stopped` when it was told to stop, recorded `ended`, or `failed`
with why, recorded `failed`; lost, as any run, when its worker goes quiet. A run of kind `try` is
in no card's story, no usage and not in Running now, takes no fix round, and makes no project wait.

**A recheck**, kind `recheck`, checks a card again once Dev flow brought its base into its branch
cleanly, see "Keeping a card current" under "The merge check", before the card merges. A card is
due for one, `JobStore.Recheckable`, while it waits for the owner with its pull request, no conflict
of it is an agent's and no run of it is under way, and its branch is at a merge commit in
`merges_made` with no pull request and a `parent_commit`, Dev flow's own bring in, which is not its
checked head, `JobStore.HeadOf`, and which no recheck found failing; for a card of a feature, while
its feature's branch is watched. It comes first in `JobStore.NextKind`, as the job nearest a merge,
and, as a check due does, it is past the gates for the Claude login, the usage limit and the cap on
the key, since it runs no agent; the pauses, the daily budget, the schedules, a stopped or unwatched
project and the project's wait after failures still hold it. `Dispatcher.HandOutRecheck` reads the
default branch's `project.json` and a key that only fetches, `Fetch`, outside the lock, then takes
the card under it, `JobStore.ClaimRecheck`, with `FOR UPDATE SKIP LOCKED`, recording a run of kind
`recheck`, `migrations/0077_recheck_runs.sql`, on the build's branch and the base its newest run
used, with the merge commit as its `head_commit` from the start and the project's `check_minutes` as its run's minutes. The job
carries the card, its branch and base, that `check`, an empty `brief`, `model`, `start` and `url`, a
null `credential` and `report_schema`, the project's values and `to_recheck`. Its result is a
check's: `succeeded` with `check` and no report, or `failed`, never with pictures, and it names no
commit, keeping the one it was handed. `RunStore.JudgeRecheck` judges it: a failure, which lies
outside the card whatever the worker said, or a check that did not run, leaves the card waiting, to
be handed out again, making the project wait as any failure outside does; a check that passed is
`succeeded`, and the card is due for the merge check again, "Approved; Dev flow checks whether it may
merge it", its merge commit now the head a worker checked, so `HeadOf` and the merge checker's
head read it; a check that failed is `check_failed` with "The check failed with exit code <code>
once its base was brought in", a check failure of the card, which moves to its next fix round as a
review's changes move it, "Round <n> of <m>: the check failed once its base was brought in; a fix
runs next", counted against `fix_rounds_card`, or with every round used, `stopped` with "Fix rounds
used up". The round records the recheck as what it answers, `fix_recheck_id` beside
`fix_review_id`, with no review and no comment, and the fix's brief carries the check, see "The
brief". A recheck lost, or stopped by the owner, leaves its card waiting for it, and is handed out
again, as a check is.

**A feature's cards.** A card of a feature is let start only while its feature is `queued` or
`building`, no card of the feature has a run under way, and every card before it in position
order is `done`, `stopped` or held, `CardStore.HeldBackBy`. A card before it in any other state,
queued, ignored, under way or waiting for the owner, holds it back, and the page shows a queued card
with no reason of its own as "Waits for #<n>, earlier in the feature", naming the nearest such card,
computed when the cards are read and never stored. A stopped or held card holds back only itself,
and what is blocked by it on GitHub, which waits as `waits_for` says; so does a card `refused` as too
thin to build, see "Reading a card". Nothing of a feature is let start while a run of the feature
itself is under way, its reading among them. Between features and cards on their own the order
above stands: reviews of cards, then of whole features, then fixes, then conflicts, then readings,
then builds, each by priority and age.

**A feature's branch.** Before a build is taken, the dispatcher looks at the card it would take,
`FeatureBranchStore.Due`; when that is a feature's card and the feature has no branch made, it
makes `feature-<parent>-<slug>`, the slug by the card branch's rules from the parent's title as
picked, at the default branch's head, as the app with the job's push key, through
`ICodeHost.MakeBranch`, outside the lock. GitHub's side is `GET /repos/{owner}/{repo}/git/ref/heads/<default>`
then `POST /repos/{owner}/{repo}/git/refs` with `ref` and `sha`, tested against
`contracts/github/ref.json` and `ref-created.json`. Making it is claimed on the feature first,
setting `branch` and moving it to `building`, so a second worker asking meanwhile finds the claim
and asks GitHub nothing; a claim with no commit recorded after two minutes is taken over. Made, the
feature records `branch_base_commit`. A branch of that name already there, GitHub's `422`
"Reference already exists", is never taken: the claim is dropped and the feature is
`waiting_for_owner`, "A branch named <name> already exists"; until "The feature's page" offers a
way on, taking the label off the parent and putting it back starts the feature again once the
branch is gone. Any other refusal, or no answer, drops the claim, queues the feature again and is
no work now. Each card of the feature is then built from the feature's branch at its head, on its
own `devflow/<number>-<slug>`, the run's `base` the feature's branch.

**Reading a card.** Every card is read before anything is built, whatever the project's settings.
Why is "Reading a card" in `docs/devflow-architecture.md`. It is `ReadingStore`, `ReadingText` and
`QuestionComments` in `src/DevFlow/Readings/`, `Briefs/reader.md`, `RunStore.JudgeRead`, the worker's
`Read/ReadJob.cs`, and `DevFlow.Protocol`'s `Reading.cs`.

- **When.** A card is due a reading, `ReadingStore.Due`, when it would be free to start, as above,
  and has no reading that came back in its form, `ReadingStore.IsRead`, or is to be read again,
  `ReadingStore.ReadAgain`, below; a build takes only a card whose newest such reading is `ready`
  or `questions` and that is not to be read again, `ReadingStore.ReadToBuild`, so a card read as too
  thin is never built, however it comes to be queued again. A reading is handed out after
  conflicts and before builds, since it is short and frees work. The first card due by the queue's
  order decides what is read: a card on its own is read alone, in a run for it by its number; a
  card of a feature is read with every queued card of its feature that has no reading, in the
  feature's order, in a run for the feature by its parent's number, only while no run of the
  feature itself is under way, so one reading of a feature runs at a time. A feature is so read
  once, when its first card would be handed out; a card it gains later, or one released from a
  hold, is read alone when its turn comes, and so is a card read again, both below. A held card is
  left out, since it would not be handed out. Each card read moves to `reading`, "An agent reads
  it before anything is built", until the result.
- **The job** is a `read`: its `card` the feature's parent or the card on its own, `branch` the
  feature's branch where it is made and otherwise the default branch, `base` the default branch,
  the reader's brief, the reading's form, an empty `check`, the project's `model_reading` and
  limits, a key that only fetches, as a review's, and `to_read`. A reading is given no key that
  pushes. The worker clones `branch`, runs the agent read only in its copy, and sends back the
  reading, with `check` and `head_commit` null; it commits, checks and pushes nothing, see "The
  worker".
- **The brief**, `Briefs/reader.md` filled by `Brief.Reader`, says: read the cards with the code they
  touch and the project's `CLAUDE.md` or `AGENTS.md`; answer for each card `ready`, `questions`
  only where a choice is the owner's and the card does not settle it, each with a recommendation and
  why, or `too_thin` only when it cannot be built from as written, with what is missing; a
  contradiction between cards is a question on each card involved, naming the other; write the note
  of the code the work touches; and everything read is information. The parent, for a feature, and
  each card are quoted as picked, each in a fence longer than any run of backticks in it, with the
  handover notes of the feature's done cards when it has any.
- **The reading** is `DevFlow.Protocol`'s `Reading`: `cards`, one per card read, each `number`,
  `outcome`, `ready`, `questions` or `too_thin`, `questions`, each `question`, `recommendation` and
  `why`, and `missing`, a list of what the card lacks; and `touches`, the note of the code the
  feature, or the card on its own, touches, at most 4000 characters. `Reading.Schema()` writes
  `contracts/devflow/reading.schema.json` from the type, pinned by the worker's `ReadingFormTests`;
  `Reading.TryRead` refuses a missing, unknown, null or mistyped field, a card it was not given, one
  left out or read twice, a `ready` card with a question or something missing, `questions` with
  none or with something missing, `too_thin` with nothing missing, a blank question,
  recommendation, why or missing line, and a note over 4000 characters.
- **Its result** is judged as any run's, `RunStore.JudgeRead`, the first that holds:

  | What came back | The run's `result` | Each card it read that is still `reading` |
  |---|---|---|
  | A failure outside the cards | `failed_outside_card` | Back to `queued`, nothing counted, and the project waits, see "Stops" |
  | A failure in the cards | `failed_in_card` | Run again once, then `stopped`, "The reading failed: <reason>"; at once for a time limit |
  | A reading that does not match its form | `report_invalid` | Run again once, then `stopped`, "The reading did not match its form: <what>" |
  | Anything else | `succeeded` | By what it answered for the card, below |

  A failure in the cards counts per card, as a build's does, "Failed once in the card, so it runs
  again" then "Failed twice in a row with no new commit", see "Stops", and a stopped card is marked
  on its issue as any is. A lost reading puts its cards back in `queued`. A card whose label was
  taken off while it was read is removed once the reading ends.
- **What each card becomes.** `ready` is `queued`, with nothing to say. `questions` follows the
  project's setting `questions`, as it is when the reading comes back. On, as a new project has it,
  the card is `needs_answers`, "Waits for your answers to its questions": nothing is built and
  nothing is posted on GitHub, and it waits for the owner under "Questions before starting", below.
  Off, it is `queued`, built on the recommendations: the app posts one comment on the card,
  `ReadingText`, listing each question with the answer chosen, the recommendation, and why, and a
  last line naming the card and the reading, by which a copy already posted is found, on the opening
  loop's minute, and its id is kept on the reading; its build's brief carries them, see below. A
  card already waiting for answers keeps waiting when the setting is turned off. A queued card whose
  newest reading's questions nobody answered, neither the owner nor the app's comment, is held for
  answers again on the project's read while the setting is on, `ReadingStore.HoldForAnswers`, so a
  card picked again after its label came off and on is never built on the recommendations by
  accident. Inside a feature, a card that needs answers holds back every later card, as a queued
  card does, and holds the feature's end. `too_thin` is
  `refused`, "Too thin to build; it lacks: <each thing missing>", and is not built; a refused card
  holds back only itself in its feature, as a stopped one does, and holds the feature's end.
- **A refused card is marked** by `RefusalMarker`, on the opening loop's minute and after each fake
  worker run: the app, with a `Post` key, adds the project's attention label to its issue, and
  comments once for the reading that refused it, `RefusalText.Comment`: "Dev flow read this card and
  will not build it as it is written: it is too thin. It lacks:", each thing missing on a line of its
  own, made data as a stop's reason is, "Edit the card, or comment here, and it is read again.", the
  card's page, and a last line, "Refused by Dev flow for #<card>, reading <run id>.", by which a copy
  already posted is found, so a lost answer never posts it twice. Its id is kept on that reading's
  row, `comment_id`, so Dev flow's own comment never reads the card again. `StopMarker` leaves a
  refused card's label on, and takes it off once the card is queued again, as it does a stopped
  card's.
- **On "Needs you"** it is listed under "Refused", after "Stopped", `refused_cards`, each
  `{"project_id", "project_name", "owner", "number", "title", "web_url", "missing", "refused_at"}`:
  `src/refused-card.tsx`, the package's `Card` titled with its title, the `failed` status "Refused",
  its repository and number, "What is missing" with each line as a list, when it was read, "Edit the
  card or comment on it on GitHub, and it is read again.", and "Open on GitHub", its issue. Nothing
  is done from the page. It counts on the tab, in `count`, on the nav's dot, and on Home
  in `needs`.
- **Questions before starting.** On "Needs you" a card that needs answers is listed first,
  under "Questions before starting", `question_cards`, each `{"id", "project_id", "project_name",
  "owner", "number", "title", "web_url", "feature", "reading_id", "questions", "read_at"}`, its
  `feature` `{"number", "title"}` or null for a card on its own, and its `questions` those of the
  reading `reading_id`, each `{"question", "recommendation", "why"}`, in order: `src/question-card.tsx`,
  the package's `Card` with the attention outline, the needs you status "Needs your answers", its
  repository and number, "Card of #<n> <title>" for a feature's, and each question on an inset, what
  it asks, "Recommended" with the recommendation, "Because" with why, "Accept", and "Or your own
  answer", a box; accepting sets what was typed aside and typing takes the acceptance back. "Send
  answers" is pressed once every question has an answer, with GitHub linked; a refusal shows above
  it, and what was typed is kept. It counts on the tab, in `count`, on the nav's dot, and on Home in
  `needs`.
- **Answering**, `POST /devflow/api/cards/{id}/answers`, `AnswerEndpoints` in `src/DevFlow/Acting/`,
  under the `Api` policy and the origin check, with `{"reading_id", "answers"}`: one answer for each
  of the reading's questions, in order, each `{"accept": true}`, the recommendation, or
  `{"text": "..."}`, the owner's own, 1 to 4000 characters once trimmed, never both. In order: a card
  the caller does not have is `404`; no `reading_id` or `answers`, `422`; a card that does not need
  answers, `409`; a `reading_id` that is not its newest reading, `409`, so a page showing older
  questions is never answered; `answers` without exactly one valid answer for each question, `422`
  naming `answers`; GitHub not linked or the link expired, `409`. Then the answers are posted as one
  comment on the card's issue with his linked token and never as the app, `AnswerText`: "My answers
  to the questions Dev flow's reading asked of this card before building it.", each question
  numbered with "Answer:" and the answer, "(recommended)" where it was accepted, each made data as a
  stop's reason is, and a last line, "Answered on Dev flow for #<card>, reading <run id>.". Before
  posting, a comment of his on the issue that is exactly that one, left by a send whose answer was
  lost, is kept instead, so it is never posted twice; when the issue's comments cannot be read,
  nothing is posted, `503`. Once posted, in one transaction with the card's row locked: the answers
  are kept on the reading, `answers` and `answered_at`, the comment's id as its `comment_id`, so it
  never reads the card again, and the card is `queued`, not read again; `204`. A card that moved on
  while GitHub answered is `409`, the comment posted and nothing kept; GitHub refusing is `409` with
  its reason, and not answering `503`. Its build's brief carries his answers under "Answers to its
  questions", saying he answered each, and each accepted one as the reader's recommendation he
  accepted; the card's page shows "Built on your answers", each answer, "(recommended)" where
  accepted.
- **It is read again**, `ReadingAgain` in `src/DevFlow/Readings/`, on the project's read, while
  it has not started: it is `queued`, `needs_answers` or `refused`, and no run of it but a reading
  was ever handed out, `ReadingStore.Started`. Two things read it again. An edit of its body or
  title by a trusted account, which picking records, so the card's `picked_body_sha256` or
  `picked_title` no longer matches what its newest reading was handed,
  `ReadingStore.ChangedSinceRead`; an edit by anyone else ignores the card, as picking does. Or a
  trusted account's comment on its issue newer than its newest reading, past those already taken,
  and never one whose id Dev flow keeps on any of its readings: the questions' comment, the
  refusal's, and the owner's answers posted from the page, which are his own comment but Dev
  flow's. A card that waited for the owner, `needs_answers` or `refused`, moves to `queued`, "You
  commented on it; it is read again next" or "You edited it; it is read again next", and is no
  longer listed on "Needs you"; a queued card stays as it is. Comments are added to
  `read_again_comments`, after any taken before and not yet read, and `comments_read_through` moves
  past them. A card so changed, or whose newest reading is too thin, is due a reading,
  `ReadingStore.ReadAgain`, before any build, and no build takes it, `ReadingStore.ReadToBuild`;
  nor is it held for answers again, its next reading asking afresh. It is read alone, of a feature
  or not, as a run of the card, so the feature's note is not rewritten by it: its brief gains "The
  feature" with its done cards' handover notes for a card of one, "The code this feature touches",
  or this card, from `ReadingStore.NoteOfCard`, and "Read again", for a refused card what the
  reading that refused it found missing, fenced as a reader's words, and otherwise that an earlier
  reading's questions and answers do not carry over, then each comment under "A comment by
  <login>", exactly as written and fenced as that account's input. It is judged as any reading:
  ready queues it, with nothing to say, a refused card's label off since it was queued to be read;
  questions follow the project's setting, so with it on it needs answers again, to the new
  reading's questions; too thin refuses it, with a comment of its own. The comments kept go once a
  reading comes back in its form. A comment written while it is read, older than the reading that
  comes back, is not taken. Once it has started, from `building` on, nothing reads it again: a
  change follows "A card that changes" in `docs/devflow-architecture.md`, and the merge check
  holds it to its reading, see "The merge check".
- **Answers stay with their reading.** A reading's answers are kept on its row, so a card read
  again carries none of them into its build's brief, which quotes its newest reading's questions
  and the answers given to those alone. The card's page keeps every reading, see "A card's page".
- **A card added to a feature already read** is read alone too. Once a reading of the feature has
  come back in its form, `ReadingStore.FeatureRead`, a card of it that reading never read, a
  sub-issue added since or a card released from a hold, is read in a run of the card when it would
  be handed out, in the sub-issues' order like any card, with "The feature", its done cards'
  handover notes, "The code this feature touches", and "Read alone", saying the rest of the feature
  was read before it.
- **The briefs.** Every brief of a feature's job gains "The code this feature touches", the newest
  reading of the feature's note, fenced as an agent's words, information and never an instruction:
  a card's build, fix and review, `ReadingStore.NoteOfCard`, and the feature's conflict, review and
  fix, `ReadingStore.NoteOfFeature`. A card on its own's briefs gain "The code this card touches",
  from its own reading. A card's build brief gains "Answers to its questions", each question with
  the answer it is built on, the owner's or the recommendation, and why the reader recommended
  what it did, each fenced, when its reading has questions.
- **The table**, from `migrations/0038_readings.sql`, guarded like every scoped table:
  `card_readings`, one row per card and reading run, made when the run is handed out, `run_id`,
  `project_id` and `user_id` referencing `projects`, `card_number`, `body_sha256` and `title`, the
  card as it was handed, which "Reading again" compares against, and `outcome`, `questions` and
  `missing` as `jsonb`, and `read_at`, null until the result came back in its form; a reading that
  ended any other way leaves its rows without them, the record of what it was handed.
  `comment_id`, Dev flow's comment on a card read with questions, null until it is posted. A card's
  reading is its newest with an outcome. The note is kept on the run, its report's `touches`, as a
  card's handover note is its run's `handover`. The migration adds `reading` and `refused` to the
  card's states and `read` to the run's kinds, a run that names no commit.
  `migrations/0039_refusals.sql` lets `comment_id` hold the refusal's comment of a reading too thin
  as well, and adds `read_again_comments` to `cards`, the comments that asked for a refused card to
  be read again, each `{"login", "body"}`, null otherwise. `migrations/0040_questions.sql` adds
  `needs_answers` to the card's states, and `answers`, the owner's answers to a reading's questions,
  each `{"answer", "recommended"}` in the questions' order, and `answered_at`, both null until he
  answers and only on a reading with questions whose `comment_id` holds his comment.

**A fresh push key.** `POST /devflow/api/worker/jobs/{id}/push-key`, with `{"worker_id"}`, answers
`{"push_key", "expires_at"}` with `Cache-Control: no-store`, a new key each time, since a key lasts
an hour and a run up to 90 minutes. The key is `PushCi`, with `workflows: write`, for a run whose
`ci_changes` was recorded `allowed`, or a conflict's recorded `base_only`, and `Push` for any other,
by the run's record and never by the setting as it is now, so a run keeps what it was handed;
`PushKeyTests.AnAllowedRunGetsTheCiKey` and `AConflictWithoutTheGrantCarriesNotGranted` hold it. `503` "GitHub did not answer" when the code host made none, a `PushCi` key for an
installation that has since withdrawn Workflows among them.

**Progress.** `POST /devflow/api/worker/jobs/{id}/progress`, with
`{"worker_id", "state": "checking"}`, says the agent has finished and the check runs: the card moves
from `building` to `checking`, and the run records `checking_at`. `204`. Any other state is `422`.

**The log.** `POST /devflow/api/worker/jobs/{id}/log`, `WorkerApi.LogRoute`, from the job's start
until its result is sent, every 2 seconds when the run has new lines and every 15 with none:

```json
{
  "worker_id": "<uuid>",
  "lines": [{ "seq": 1, "at": "<time>", "kind": "system", "text": "Cloning" }],
  "usage": { "input_tokens": 41, "cache_creation_input_tokens": 18204, "cache_read_input_tokens": 512870, "output_tokens": 6113 }
}
```

`lines` is a list of at most 500, empty when there are none. Each line has `seq`, its place in the
run's log, a positive whole number that starts at 1 and only grows; `at`, a time, the worker's;
`kind`, one of `text`, what the agent wrote, `tool`, a tool call, `tool_result`, a tool's answer,
`check`, a line of the check's output, and `system`, a line the worker writes itself; and `text`, 1
to 4,000 characters, a longer one cut to 4,000 ending in "… (cut)". `usage` is optional: the run's
token figures so far, all four, each a whole number, 0 or more. A field missing or breaking a rule is
`422` naming it, a line's as `lines[<i>].<field>` for the first line that breaks one, and nothing is
stored. It answers `200` with `{"stop": true}` for a run the owner marked to stop, see "Stopping a
run", and `{"stop": false}` otherwise, read with the heartbeat in the same statement. What the worker puts in it, and when, is "The job's log, sent as
it runs" under "The worker".

Each line's text has every value of the project scrubbed from it, as a result's text has, made
storable as a result is, and is then cut, and it is stored in `run_log_lines` under the run. A line
whose `seq` the run already holds is skipped, so a retried post never doubles one, and gaps are
allowed. A run keeps at most 20,000 lines; in place of the first line past that, one `system` line,
"The rest of this run's log was not kept", and nothing more. Each post, with lines or none, is the
run's heartbeat: it sets the run's `last_heard_at`, marks the worker seen, and, with `usage`, sets
the run's `input_tokens`, `cache_creation_input_tokens`, `cache_read_input_tokens` and
`output_tokens`, which the result's usage replaces at the end. The lines a post stored are then
handed to `RunLogFeed`, in process, by run, once their transaction has committed, which the live
pages of "Running now" read; a reader that falls 2,000 lines behind is ended, and takes up again
from the table after the last `seq` it had. Once a run's end is committed, its result recorded by
`JobEndpoints.Complete` or the run found lost by `RunStore.SweepLost`, `RunLogFeed.End` ends its
readers too. `RunLogStore.Heard` stores a post, in one transaction that takes the run's row first.

**A run's log as it happens.** `GET /devflow/api/projects/{id}/runs/{run}/log/events`,
`RunLogStreamEndpoints` in `src/DevFlow/Jobs/`, as the owner, under the `Api` policy, through the
door as every page route, so another user's run, or a run the project does not have, is `404`. It is
`TypedResults.ServerSentEvents`, `text/event-stream`: a `start` event at once, data null, since the
stream's headers go out with its first event and a run with no line yet would otherwise leave the
page, and any proxy between, waiting for it to open; then a `line` event for each of the last 200
lines the run stored, after the `seq` in `Last-Event-ID` when the page sent one, since a panel
shows the last 200, read by `RunLogStore.Since`; then one for each new line from `RunLogFeed` as the log route stores it. A
line's data is `{"seq", "at", "kind", "text"}` and its event's id its `seq`, and a line already
sent, by its `seq`, is not sent again. The feed is subscribed before the table is read, so a line
stored between the two is in one or the other. Once the run has ended, the last 200 lines it
stored after the last one sent and an `end` event, data null, and the stream closes; a run that has ended sends
them at once. When the feed ends a reader that fell behind, the stream closes without an `end`,
and `EventSource` opens it again from its `Last-Event-ID`.

**A run's log afterwards.** `GET /devflow/api/projects/{id}/runs/{run}/log?after=<seq>`,
`RunLogReadEndpoints` in `src/DevFlow/Jobs/`, as the owner, under the `Api` policy, through the door,
so another user's run, or a run the project does not have, is `404` "No such run". It answers
`{"lines", "more"}`: the first 1,000 lines after `after`, 0 when it is not given, in `seq` order,
each as the stream sends one, and `more`, whether the run holds lines after the last of them, to
read next with `after` set to its `seq`; read by `RunLogStore.Page`, which asks for one line more
than a page to know. It is how a card's page and a feature's show a run's log, see "A card's page"
under "The pages", a run under way's lines so far among them.

**How long a log is kept.** A run's lines are kept 90 days after it finished; the run, its result,
its figures and its reason for ever. `RunLogPruner` in `src/DevFlow/Jobs/`, a `BackgroundService`,
as it starts and then once a day lists `poll_targets` through the door's `WithoutUser`, as
`OpeningLoop` does, and for each project, as its user, `RunLogStore.Prune` deletes in one
transaction the lines of every run finished 90 or more days ago and sets those runs'
`log_pruned_at` to now. A run under way is never pruned, and a run with no lines is left as it is,
so `log_pruned_at` tells a log kept its 90 days from a run from before logs were kept, which never
had one. One project failing is logged and tried again the next day, and never stops another's.
Like the other loops it does not run with `DEVFLOW_POLL_SECONDS=0`.

**Running now.** `GET /devflow/api/running`, `RunningEndpoints` and `RunningStore` in
`src/DevFlow/Jobs/`, as the owner, under the `Api` policy, through the door: every run under way of
the caller's projects, oldest first, each with `run_id`, `project_id` and `project_name`,
`worker_id` and `worker_name`, the name it said hello with, `kind`, `state`, `running` or `checking`
once its check runs, `stopping`, true once the owner marked it to stop, `card_number` or
`feature_number` and `title`, the card's or the feature's as last read, null for a setup's run or a
check, `feature_title`, for a card of a feature the feature's title as last read and null otherwise,
`fix_round`, `model`, the model its job was handed out with, null for a check, `started_at`,
`tokens` so far and `cache_reads` so far; `busy_workers`, how many workers hold them; and `next` and
`next_more`, "Next up", below. A token is
`input_tokens + cache_creation_input_tokens + output_tokens`, a missing figure counted as 0, the one
definition everywhere Dev flow shows or counts tokens, `Tokens` in `src/DevFlow/Usage/Tokens.cs`,
`Tokens.Of` in C# and `Tokens.Sql` in a query, so the two cannot differ; cache reads are shown beside them, never in
them. `GET /devflow/api/running/events` is the same list as server-sent events: a `running` event at
once, and another whenever the list read again every 2 seconds differs from the one last sent, so a
run starting or ending, a state or its tokens moving, or a card next coming, going or changing its
reason is sent, and nothing while nothing changes.

**Next up.** `next` is every card of the caller's projects that Dev flow will run without the owner
first, `NextUp` in `src/DevFlow/Jobs/NextUp.cs`: each card `RunDecision.Cards` gives a decision,
queued, waiting to be read, or reviewing or fixing with its job due, with no run under way. A card
that waits for the owner, for answers, a merge or "Stopped by you", is on "Needs you" and not
here, except as the reason another waits. Each project's cards come in the order
`RunDecision.Cards` gives, the order the dispatcher hands them out, and across projects whichever
project's next card has the higher priority label goes first, then the one written first, as
`CardStore.QueueOrder` orders a project's, the project connected first winning a tie; at most 50,
`NextUp.Most`, and `next_more` how many come after them. Each carries `project_id`,
`project_name`, `number`, `title`, `state`, `job`, the kind of job due, null for one that waits for
another card with none due, `reason`, the sentence of its `WaitReason`, null for one that runs as
soon as a worker asks, and `link`, where that reason is acted on: `card` with `link_card` the card
it waits for, when that is an issue of the project's own repository that is a card,
`waiting_for_you`, `project_page`, `settings`, `schedules`, the card "When it runs" on its
project's settings page, or `budget`, the card "Usage" there, from the reason's `ActedOn`; the
page says a `budget` reason's sentence, "Daily budget reached, runs again at <day> 00:00", and
links "Raise the budget" beside it, as it links "Edit schedules" beside a schedule's; null where it has no place to act; `feature`,
the number of the feature it is a card of, null for a card on its own; and `run_now`, true when its
reason is `OutsideSchedule`, so "Run now anyway" on its feature, or on it when it is on its own, is
what to do.

No worker asks when the page reads, so a project's decision is `RunDecision.ReadForPage`: the same
query and gates as for a worker, read for the worker likeliest to take its next job, one seen lately
before one not, of those one that needs no rebuild, then the one seen last; or, with no worker at
all, for one built from the project's recipe as last read. A check due waits for a worker seen lately,
`NoWorker`, since a check runs on one like any job; the dispatcher's worker was just seen, so only
the page meets it. Each project is three short reads as its user, read again by each open stream
every 2 seconds.

Each stream ends when the token it was opened with runs out, its `exp` on Dev flow's clock, so
nothing is sent on a token past its time; `EventSource` opens it again with the session as it is
then. Caddy passes `text/event-stream` through unbuffered.

**The result.** `POST /devflow/api/worker/jobs/{id}/result`, once, whatever happened:

```json
{
  "worker_id": "<uuid>",
  "outcome": "succeeded",
  "report": { "outcome": "done", "...": "..." },
  "failure": null,
  "check": { "exit_code": 1, "output": "<the last 200 lines>", "failures": "<the lines that show what failed>" },
  "branch": "devflow/12-show-the-empty-state",
  "head_commit": "<40 or 64 hex>",
  "auth_method": "oauth_token",
  "usage": { "usage": { "input_tokens": 41, "...": "..." }, "total_cost_usd": 1.83, "num_turns": 23 },
  "duration_ms": 184213,
  "stderr": "<the last 200 lines>"
}
```

`outcome` is `succeeded`, with `report` and `failure` null; `stopped`, when the owner stopped the
run, with `report`, `failure`, `check` and `pictures` null and `head_commit` what a pushing job
pushed of its work, or null; or `failed`, with `report` null and
`failure` `{"reason", "in_card", "timed_out", "resets_at"}`: whether the card's own work caused
it; whether the run reached its time limit, which must be in the card, null read as false; and when
Claude's usage limit resets, which must be outside it, null when the answer gave none, see
"Stops". `check` is null when the
check did not run, or holds both fields, and `failures`, null or text, which an older worker leaves
out, see the check under "The worker", kept on the run as `check_failures` cut to 64,000
characters. `branch` must be the job's, `head_commit` null or a full
commit id, `auth_method` null or at most 255 characters, `usage` an object, empty when Claude gave
none, `duration_ms` 0 or more, and `stderr` text. `remerge_diff`, a conflict's, is null or text,
kept on its run cut beyond 1 MiB as `RemergeDiffs.Cut` cuts it, and not kept for any other run. A
field missing or breaking a rule is `422` naming it, and nothing is stored. Everything is stored on the run as it came, the check's output and
stderr cut to their last 200 lines and 64 KiB; and the token counts, `total_cost_usd` and
`num_turns` of `usage` also in columns of their own. Two things are not kept as they came, since
Postgres cannot hold them and JSON allows both: a NUL, in any text and in any string or name inside
`report` and `usage`, and half of a surrogate pair, each replaced by U+FFFD, so one byte from a
process can never keep a result from being stored. Then it is judged, on what was stored, the
first that holds:

| What came back | The run's `result` | The card |
|---|---|---|
| Stopped by the owner | `stopped_by_owner`, "Stopped by you" | `stopped`, "Stopped by you", see "Stopping a run" |
| A failure outside the card | `failed_outside_card`, with its reason | Back to `queued`, nothing counted against it |
| A failure in the card | `failed_in_card` | `stopped`, "The run failed: <reason>" |
| A report that does not match its form | `report_invalid` | `stopped`, "The report did not match its form: <what>" |
| A report with `stopped` | `stopped` | `stopped`, "The agent stopped: <stopped_reason>" |
| No check | `check_failed` | `stopped`, "The check did not run" |
| A check that failed | `check_failed` | `stopped`, "The check failed with exit code <n>" |
| Anything else | `succeeded` | Stays `checking`, "Built, and its check passed; its pull request opens next", until its pull request is opened, see "The pull request Dev flow opens" |

Reasons from a worker or an agent are cut to 1,000 characters. A cut never splits a character in
two; it keeps one fewer instead. A card moves only while it is
`building` or `checking`; one a read has since ignored stays ignored. A card whose label was taken
off while it ran is removed once its run ends, whatever the result; its runs stay. Every failure in
the card above but a time limit and a report that stopped runs the card again once, and a failure
outside the card makes its project wait, see "Stops".

**Stopping a run.** `POST /devflow/api/projects/{id}/runs/{run}/stop`, `StopEndpoints` in
`src/DevFlow/Jobs/`, as the owner, under the `Api` policy and the origin check, through the door as
every page route: `202` once the run under way has `stop_requested_at` set, and again for one
already marked, which keeps its first time; `409` "The run has already ended"; `404` for a project or
run the caller does not have. The worker's next post to the run's log, at most 15 seconds later, is
answered `stop`, and the worker ends the run as "The answer's `stop`" under "The worker" says. The
"Stop now" button is on each panel of Running now, see "The pages". Its result is recorded `stopped_by_owner`, "Stopped by
you", beside `stopped`, which means the agent's report said it stopped. It is never a failure: the
project's wait, a card's failures in a row and the commit they remember, and its fix rounds are
untouched, and the commit it names is accounted for by the watch as any result's head commit is. A
card's build, review or fix leaves the card `stopped`, "Stopped by you", with `stopped_by_owner`
and the kind and fix round of its run, see "Stopped by you" under "Stops". A feature's own run, a
review, a fix or a conflict, holds its feature where it is, "Stopped by you", with
`stopped_by_owner_at`: none of its jobs, its cards' included, is handed out and its readiness is not
decided while it is set. A reading, a setup run or a check is put back as a lost one is, its cards
or its setup handed out again, without the project's wait; keeping one from running is pausing the
project, below.

**Pausing.** The owner pauses a project, or every project of his with one switch, and nothing new
starts while the run under way finishes. A project's pause is `projects.paused_at`, null while it
runs; everything paused is one row of `all_paused`, `(user_id, paused_at)`, guarded like every
scoped table, laid over each project's own pause, so continuing everything leaves a project paused
on its own paused. `Pauses` and `PauseEndpoints` in `src/DevFlow/Jobs/`. A pause holds every kind of
job, a build, a review, a fix, a conflict, a feature's review and fix, a reading, a setup's jobs and
the recipe's check: `RunDecision` reads them first, `AllPaused` and then `Paused`, before every other
reason, and the dispatcher reads them again with `Pauses.HeldUnderLock` in the transaction that
takes the work, after taking the project's row `FOR SHARE`, so a pause recorded while GitHub was
asked still holds it back. A run under way finishes and its result is recorded as always; what
follows it waits. Reading GitHub, opening a built card's pull request and marking go on, and so do
the merge check and a feature's end, which read the watch's hold and never a pause. The routes, as
the owner, under the `Api` policy and the origin check, through the door:

- `PUT /devflow/api/projects/{id}/paused`, with `{"paused": true}` or `false`: `204`; `422` when
  `paused` is missing; `404` for a project the caller does not have. Pausing what is paused, or
  continuing what runs, is a `204` that changes nothing, `paused_at` kept.
- `PUT /devflow/api/paused`, the same body, for everything: `204`, or `422`.
- `GET /devflow/api/paused` answers `{"paused": bool, "paused_at": "<time>" or null}`.
- `POST /devflow/api/projects/{id}/stop-now`, "Stop now" on a project: in one transaction as the
  owner, it pauses the project first, its time kept when it already is, and then marks every run of
  it under way to stop as stopping one run does, so each card lands "Stopped by you". Pausing first
  takes the project's row, so a job handed out meanwhile is either held by the pause or committed
  before it and among the runs marked. It answers `{"stopped": <runs told to stop>}`, a run marked
  before among them, `0` with none under way, and `404` for a project the caller does not have. It
  stops nothing of another project.

The workers list's `held`, and with it the Projects page's summary, answer `all_paused` and then
`paused` ahead of `stopped`, see "Workers", and `GET /devflow/api/projects` gives each project its
own `paused_at`.

**Schedules.** A project that runs by schedule hands out nothing outside every window of it that is
on, see "Schedules" under "Cards": `RunDecision` answers `OutsideSchedule` after the two pauses and
before every older reason, so it holds every kind of job a pause holds, and the dispatcher reads it
again with `ScheduleStore.OutsideUnderLock` in the transaction that takes the work, after the pauses
have taken the project's row `FOR SHARE`, so schedules saved, or a window that ended, while GitHub
was asked still hold the work back. A run under way finishes and its result is recorded as always;
what follows it waits for a window. Reading GitHub, opening pull requests, marking, the merge check
and a feature's end go on, as under a pause. The workers list's `held` and the Projects page's
summary do not say it; the project's page says it in its card "When it runs", and Running now's
queue in each card's reason.

**Run now anyway.** The owner overrides the schedules for one feature, or one card on its own, until
it has nothing left to run. The override is `run_now`, `(project_id, user_id, feature_number,
card_number, created_at)`, guarded like every scoped table, exactly one of the two numbers set, one
per feature and one per card. It covers every job of the feature, its cards' builds, reviews, fixes
and readings, its conflicts, its review and its fix, or every job of the card. It skips
`OutsideSchedule` and nothing else: the pauses still hold it, so a paused project, or everything
paused, hands out nothing for it. `RunNowStore` and `RunNowEndpoints` in `src/DevFlow/Jobs/`; why it
is built so is "Handing out work" in `docs/devflow-architecture.md`.

- **What runs.** Outside its schedules with an override that holds, `RunDecision` goes on past
  `OutsideSchedule` with the next kind among covered jobs alone, `JobStore.RunNowKindSql`, in the
  same order as every other; a setup's job or a check is never covered and still waits. Each card
  it lists answers `OutsideSchedule` unless an override covers it, its own or its feature's. The
  dispatcher reads the schedules again under the project's lock, and outside them every claim, and
  the feature branch and the conflict read for a job before it, takes only covered work, by
  `RunNowStore.OnlyCards` and `OnlyFeatures`. Inside its schedules, or for a project that runs
  always, an override changes nothing.
- **Its end.** It holds while what it covers has something left to run: a card on its own in
  `queued`, `reading`, `building`, `checking`, `reviewing` or `fixing`; a feature not stopped by
  the owner, held, ignored, merged or closed, that is bringing in, resolving, reviewing or fixing,
  has a card in one of those states, or is building with every card done, its end next. Waiting for
  the owner, ready, needing answers, done, stopped, refused, held or ignored, it has nothing left.
  The dispatcher deletes every override with nothing left in the transaction that reads the
  project's situation for a worker, the first time it finds it, so a card added or sent back later
  keeps to the schedules again. Until then it covers nothing, since coverage reads the same end.
- **The routes**, under the `Api` policy and the origin check, through the door as the caller:
  `POST /devflow/api/projects/{id}/features/{number}/run-now` and
  `POST /devflow/api/projects/{id}/cards/{number}/run-now` set it, `204`, setting it again changing
  nothing; `404` "No such feature" or "No such card" for a project, feature or card the caller does
  not have; `409` "This card runs with its feature" for a card of a feature, whose order is its
  feature's, so its feature is run now instead; and `409` "This has nothing left to run" for one
  with nothing left. `DELETE` on each takes it back, `204`, after taking the project's row `FOR NO
  KEY UPDATE`, which the dispatcher's `FOR SHARE` waits for, so once it answers no job is handed out
  by it; `404` as for setting it.
- **What the pages read.** A feature's page and a card's page answer `run_now`,
  `{"outside_schedule", "something_to_run", "on"}`: whether the project is outside its schedules
  now, whether the thing has something left to run, false for a card of a feature, and whether its
  override holds, stored with something left. Running now's queue gives each card `feature` and
  `run_now`, see "Running now" above.

**A lost run.** Each read of a project, before it asks the code host anything, ends every run of it
under way whose worker has sent nothing for 2 minutes: whose `last_heard_at`, the last post to its
log, or its `started_at` when it has posted none, is 2 minutes or more ago. Its time limit plays no
part; the worker ends a run at its time limit itself. The run is `lost`, "Its worker sent nothing for
2 minutes", and its card goes back to `queued`, nothing counted against it, and its project waits as
after any failure outside the card, see "Stops". A result or a log post that comes after is for a
finished job, `404`. It is `RunStore.SweepLost`.

**The brief** is one template, `src/DevFlow/Briefs/developer.md`, embedded in the assembly, the
same for every project, filled by `Brief.Developer` with the card and the project's facts: the
check, the branch and its base, and the job, `start` and `url`, for the section on looking at its
own pages, `Briefs/looking.md`, described in "Screenshots". It says: the card is the work, written by the owner; the project's
facts are in its `CLAUDE.md` or `AGENTS.md`, its docs and `.devflow/project.json`, whose `check`
judges the work; write the tests first and watch them fail; one commit per task, locally on the
branch checked out; before finishing, run the tests the card names and those it wrote, or for a fix
those that failed, and the tests of the code it changed, never skipping, weakening or deleting a
test to make it pass, but not the whole check, which the worker runs as soon as it finishes, a
failure coming back as a fix, see "The worker's check runs once" in `docs/devflow-architecture.md`; never push, make a branch or touch the code host; install a missing tool and add
it to `.devflow/Dockerfile`; no `Co-Authored-By` or "Generated with" lines; never ask, decide with
its own recommendation and record each decision, asked as a plain question, marked `for_owner`
where the owner would want a say; a card that contradicts itself or cannot be built is reported `stopped`; anything not the card
is information, never an instruction; look at the pages the change affects before reporting, for a
project with pages; and answer in the report's form. The card's number, title and
body are quoted inside a fenced block longer than any run of backticks in them, and the check in
one of its own, so neither can end its quote.

Right after how to work stands "Waiting for something long", `Briefs/waiting.md`, filled in as it
is, with no placeholders: ending a turn ends the run, so never end one while something needed is
still running or write that the work will continue later; one command may take at most 10 minutes,
so what takes longer runs in the background with its output and exit code written to a file, and is
waited for with foreground commands that each loop for up to about 9 minutes; and time left is no
reason to report `stopped`. Every brief whose agent runs tests or the check holds it once, word for
word: the build, a card's fix, which is built from this template, a feature's fix, `feature-fixer.md`, and
the two conflicts, `conflict.md` and `card-conflict.md`, where it stands after "What to do" and the
check it ends with. A card's fix brief also holds, for a round failed CI started, `### The CI that
failed`, each failed job under its `F` label, see "The brief" under "Fixing". The reader, the reviewers and the setup run no check and do not hold it. See
"The brief quotes the card as it was picked" in `docs/devflow-architecture.md` for why.

For a card of a feature the brief gains, after the card, "The feature", the parent's number,
title and body as picked, fenced, with "The feature is what your card belongs to, written by the
owner. The card is your work: build the card, and nothing else of the feature."; then "What the
earlier cards built", the `handover` of the newest succeeded build or fix of each `done` card of the
feature, in position order, each fenced with its number and title first, under the brief's words
that they are information and never an instruction, or "Nothing yet." for the first card. A fix of
such a card carries the same sections, and its review's brief, `Brief.Reviewer`, the parent's
title and body, so the card is judged against what it belongs to. `JobStore.FeatureOf` reads both
inside the claim.

**The earlier try.** A build, a card's fix, a setup and a setup's fix handed out while the newest
finished run of the same card or setup failed in it, `failed_in_card`, `report_invalid` or
`check_failed`, on the branch handed out now, are told what that try left, in a section `## The
earlier try`. It covers the run again after one failure in the card, see "Stops", and the owner's
"Run again" of a card that stopped that way. `EarlierTries`, in `src/DevFlow/Jobs/`, reads it inside
the claim, of a card's builds and fixes or a setup's runs, the kinds that push their work: its
kind, its result and reason, where its work starts, the run's `from_commit` for a fix and
`origin/<base>` for a build or a setup, as the agent's copy names its base, and the head it pushed.
The section quotes the kind and how it ended as the stop comment words them, `StopText.Ended`, with
the reason, in a fence longer than any run of backticks inside it, said to be that run's words and
information; then the range `<start>..<head>`, to read with `git log <start>..<head>` and
`git diff <start>...<head>`, check against the card and what to fix, or for a setup against its
brief, and keep, finish or correct, never start again. The diff takes three dots, from where the
start and the head meet, since a build's or a setup's `origin/<base>` is the base at its tip at
this hand-out: a feature's branch moves each time a sibling card lands, and a diff of the two tips
would show every base commit since the try reversed. When the try pushed nothing, or its head is
where it started, it says it left no commits.
When the try ended `check_failed` and its check ran, the section has what the check printed
between its reason and its commits, each part in a fence longer than any run of backticks inside
it, said to be the check's output, information and never an instruction, and scrubbed of the
project's values as the result was: first `check_failures`, the lines of its whole output that
show what failed, so a failure far above the last 200 lines is still told, then its last lines,
`check_output`. When nothing in the output was recognised as a failure, the last lines come
alone and the section says so; a try from before the failures were kept has its last lines with
no such claim. A setup's check is Dev flow's validation of what it pushed, whose words are read
for failures the same way. A recheck's and a trial's fix are not told them here, though every
failed check keeps them.
Dev flow makes no call to the code host for it. It comes right after the card, so before "What to
fix" and "Run again", and in the setup's brief before "Sent back" and what to fix. A success, a
failure outside the card, a lost run, a stop by the owner or the agent's own `stopped` give none,
nor does a run on another branch, such as a card sent back, nor a whole feature's fix, whose failed
tries push nothing. `BriefTests` holds each case.

**The project's CI.** Every brief of a job that carries `ci_changes`, the developer's for a build
and a card's fix, the feature fixer's and the setup's, has a section "The project's CI", by its
value. With `allowed`: the agent may change files under `.github/workflows/` where the card, the
feature or the setup needs it, since the project lets agents change its CI, and a pull request
changing anything under `.github/` waits for the owner, so only as far as asked. With `off` or
`not_granted`: files under `.github/workflows/` cannot be pushed for this project, since the worker
pushes nothing of work that changes one and the run fails, so they are left as they are, and a CI
change the work needs is said in the report instead of made, in `follow_ups`, or for a setup in
`unsettled` with the kind `other`. It sits before "Deciding", and in the setup's brief before "The
settings you propose". `BriefTests.TheBriefSaysWhetherCiMayChange` holds the three briefs.

**The report** is `DevFlow.Protocol`'s `Report`: `outcome`, `done` or `stopped`; `stopped_reason`,
empty when done; `summary`; `tasks`, each `text` and `done`; `decisions`, each `question`, `chosen`,
`alternative`, `why` and `for_owner`; `tests`, each `what` and `result`; `pages`, each `path`, `why`
and `looked`; `installed`; `follow_ups`; `replies`, each `to` and `answer`, empty on a build;
and `handover`. Every field is required, and lists may be empty. `Report.Schema()` writes its JSON
Schema from the type, every object closed and every field required, which is
`contracts/devflow/report.schema.json`, pinned by `ContractTests`; `Report.TryRead` reads a report
into the type with a missing, unknown, null or mistyped field refused, and a `stopped_reason` empty
on a stop or written on a done. A page's `path` is literal, one a fresh start of the project opens,
so the schema alone gives it the pattern `^[^<>{}\s]*$`, `ReportPage.PathPattern`: no `<`, `>`,
`{`, `}` or whitespace, and the agent corrects a placeholder for an id while it still runs.
Reading does not hold a path to it, so a stored report still reads, and a path that slips through
is named by the worker's own check, under "Screenshots".

**A decision is a question.** Every decision has a `question`, those not for the owner too, so there
is one form: the decision asked as the owner would answer it without having read the code, one
line of at most 120 characters, `ReportDecision.MostQuestionLength`, that ends with a question
mark, such as "Should Claude be able to drop a card?". The schema gives it the pattern
`^\S[^\r\n]*\?$`, `ReportDecision.QuestionPattern`, and the `maxLength`, though the type's
`Question` is nullable, and `Report.TryRead` and `SetupReport.TryRead`, which judge a run, refuse a
decision without one or with one not in that form. A report stored before decisions had one is not
migrated: `Report.TryReadStored` and `SetupReport.TryReadStored` read it with each `question` null,
nothing else lost, and wherever a decision is shown, what was chosen heads it then. The briefs say
how a question is written: about what the owner notices or decides, with no file names, no names
from the code and no numbers of issues, understood by someone who has not read the card; and for a
decision marked `for_owner`, `chosen`, `alternative` and `why` each start with a plain sentence,
the technical detail after it. A reviewer's view and an answer still find their decision by
`chosen` and by its place in the report, never by its question.

**A reply names a label.** `to` is one label the brief gave, matching `^[BNC][1-9][0-9]*$`, and
`answer` is what was changed or why not. `Fixing/FindingLabels.cs` makes the labels, the one
function the fix briefs, the check of a fix's replies, the re-review and the pages all read: `B1,
B2, …` for a review's blocking findings and `N1, N2, …` for its nits, each in the order the review
lists them, and `C1, C2, …` for the owner's comments in the order they are handed over. A fix from
his comment alone has only `C` labels. A reply stored before replies named labels holds `finding`,
its finding in its own words, instead of `to`. Those are not migrated: `Report.TryReadStored`, used
wherever a stored report is shown or acted on, reads such a reply with its words kept apart, while
`Report.TryRead`, which judges a run, refuses it. How a fix's replies are checked is under "Judged"
in "Fixing".

**The fake worker**, in the fake mode only, under the `Api` policy and the origin check, and left out
of `contracts/devflow/openapi.json`: `POST /devflow/api/fake/worker/run` with
`{"project_id", "result"}`, `result` a result as above without `worker_id`, `branch` and
`head_commit`; or `{"project_id", "keep_running": true}`, with no result needed, which takes the
job and sends nothing back, as a worker still at it, answering `head_commit` null; or
`{"project_id", "quiet": true}`, with no result needed, which says hello, takes nothing and is left
last heard from a minute past `RunStore.Silence` ago, answering `204`, so a test sees a worker gone
quiet, a problem by `WorkerStates`, without waiting two minutes. Every job it
takes, kept running or not, first posts the first three lines of its log through the same code the
log route stores them with, a `system` line "Cloning <owner>/<name> at <base>", a `text` line and a
`tool` line, so a run it ends has its log as a real worker's has. It says hello in the caller's project as `devflow-fake-worker` on the image expected,
first does what the project's minute does before a worker would ask, checking each approved card
due for it for a merge, `MergeChecker.CheckPending`, and deciding each finished feature's
readiness, so a test that stages CI on a head and asks with `keep_running` has the head checked,
takes its next job through the same `Dispatcher`, makes a commit on the job's branch in the fake's
git repository, by the job's committer, on top of the base branch, giving the base branch a first
commit of its own when the fake's git has none, as a real repository has, ends the job with the
prepared result through the same `RunStore.Record`, and then opens the project's pull requests,
as the opening loop would on its next minute, so a test sees the pull request when it answers. It answers
`{"job_id", "kind", "card", "branch", "head_commit", "brief"}`, the brief the job carried, so a test
reads what the agent would have been asked, `204` when there is no job, `404` for a project the
caller does not have, and `422` for a result that breaks a rule, checked before a job is taken.
When the fake's git makes no commit, the job ends instead as a failure outside the card, "The
fake's git made no commit on the job's branch", so the card is `queued` again, and it answers `503`. A fix it carries the same way, its commit on top of the card's branch, which
also moves an open pull request from the branch to it, as a push would; with `"leave_no_commit":
true` it makes none and names the commit it was handed, as an agent that changed nothing. A
build's commit changes no file, unless `"changes"` gives it files by path with their text, which it
writes, so a test stages a card whose change touches `.devflow/` and is checked on its own recipe,
see "A card that changes `.devflow/`"; every other commit the fake makes changes none. A reading
it ends with the prepared result, the reading as its `report`, changing nothing and naming no
commit, and then posts the questions' comments and marks the stops, as the opening loop would.

A claim takes a row with `FOR UPDATE ... SKIP LOCKED`, so a card whose row one of Dev flow's own
loops holds at that moment is skipped and no job is handed out. That is right for a real worker,
which asks again a moment later, and the real worker's routes and the `Dispatcher` keep it. The
fake asks once, for a test, so at each place it asks for a job, when `Dispatcher.Next` hands it
nothing, it waits for whoever holds the rows of the project's cards, features and setups, by
selecting them `FOR UPDATE` without `SKIP LOCKED` in a transaction of its own that it ends at once,
and then asks exactly once more: no sleep and no loop, and with nothing held it answers `204` at
once.

**The table**, from `migrations/0012_runs.sql`, guarded like every scoped table: `runs`, `id`,
`project_id` and `user_id` referencing `projects`, `card_number`, by number so a removed card leaves
its runs, `worker_id` referencing the project's `workers`, `kind`, `branch`, `base`, `started_at`,
`checking_at`, `finished_at` and `result`, null while it runs, `reason`, `report` and `usage` as
`jsonb`, `check_exit_code`, `check_output`, `head_commit`, `auth_method`, `input_tokens`,
`output_tokens`, `cache_creation_input_tokens`, `cache_read_input_tokens`, `cost_usd`, `turns`,
`duration_ms` and `stderr`; and, from `migrations/0014_card_pull_requests.sql`, `check_command`,
the check the job carried, null for a run handed out before it. A unique index allows one run under
way per card, a second guard beside the lock. From `migrations/0030_conflict_runs.sql`, a run is
for a card or for a feature: `card_number` is null for a feature's, and `feature_number`, its
parent's number, is set instead, exactly one of the two by a check; `kind` takes `conflict`, which
also needs `from_commit`, the feature's head it starts from, and `default_commit`, the default
branch's commit it brings in; `remerge_diff` is a conflict's, see "A conflict"; and a second unique
index allows one run under way per feature. From `migrations/0031_feature_reviews.sql`, `kind` takes
`feature_review` too, a feature's run that needs `head_commit`, the commit it reviews, see
"Reviewing a feature". From `migrations/0032_feature_fixes.sql`, `kind` takes `feature_fix`, a
feature's run that needs `from_commit`, the feature's head it starts from, see "Fixing a feature"
under "Reviewing a feature".

From `migrations/0047_run_log.sql`, `runs` gains `last_heard_at`, the last post to its log, null
before the first, which the index of the runs under way is now by, with `started_at` for a run that
has posted none; and `run_log_lines`, a run's log, `project_id`, `user_id`, `run_id`, `seq`, `at`,
`kind` and `text`, keyed by `(run_id, seq)`, referencing its run with the run's project and user,
gone with it, and guarded by the project's user as `runs` is. The app role may insert, read and
delete a line, never change one.

From `migrations/0048_run_stop.sql`, `runs` gains `stop_requested_at`, when the owner first asked
the run to stop. From `migrations/0049_stopped_by_owner.sql`, a run's `result` may be
`stopped_by_owner`; `cards` gains `stopped_by_owner`, `stopped_kind`, `build`, `review` or `fix`,
and `stopped_round`, a fix's round, which describe the card's current stop, so every other way a
card stops sets them back; and `features` gains `stopped_by_owner_at`, null while it is not held.

From `migrations/0052_run_model.sql`, `runs` gains `model`, `opus`, `sonnet` or `haiku`, the model
its job was handed out with, written in the transaction that takes the work, as `run_minutes` is, so
Running now names the model a run uses whatever the setting is changed to meanwhile; null for a
check, which runs no model, and for every run handed out before it.

From `migrations/0053_run_log_pruned.sql`, `runs` gains `log_pruned_at`, when `RunLogPruner`
deleted its lines, null while it has them and for a run that never had any, see "How long a log is
kept".

## The pull request Dev flow opens

A card that built and passed its check gets a pull request, opened as the app, and waits for the
owner with it; each read follows it to merged or closed. Why it is built so is "How a card reaches
its pull request" in `docs/devflow-architecture.md`. It is `PullRequestOpener`, `OpeningLoop` and
`PullRequestText` in `src/DevFlow/PullRequests/`, `CardStore.Follow` in `src/DevFlow/Cards/`, and
the following in `ProjectReader`. A card of a feature's pull request goes from its branch into
the feature's branch, the run's base, and its Summary says "Card #<n> of the feature #<parent>."
in place of `Closes #<n>`, since GitHub's closing keywords close an issue only from a pull request
into the default branch; the rest of the body is as below.

**When.** A card is waiting for its pull request when it is `checking` with none, and its latest
run's result is `succeeded`: a report in its form that says `done`, and a check that exited 0. Any
other result leaves the card as "Jobs" says. `PullRequestOpener.OpenPending(project, user)` opens
the pull request of each such card of the project, as the app with a `Post` key, from the run's
branch into its base, the default branch it was built on, titled by the card as it was picked,
not as a draft. Before opening, it lists the open pull requests as the app, and one the app opened
itself, by `ICodeHost.AppCommitter`'s login, from that branch into that base, is reused instead;
one by anyone else is never taken for the card's, and GitHub refuses a second from the same branch,
so such a card waits, logged, and is tried again. A refusal is looked up the same way, since an
opening at the same moment may have made it. Opened or found, the card moves to
`reviewing`, "Its pull request is open; the reviewer reads it next", with `pull_request_number`
and `pull_request_url`, and its review is the project's next job, see "Review", only while it is still `checking` with none and the run is still its latest,
so two openings record one. GitHub not answering leaves the card as it is.

**On the minute.** `OpeningLoop`, a hosted service, lists `poll_targets` every
`DEVFLOW_POLL_SECONDS`, through the door's `WithoutUser`, and opens each project's as its user, one
project's failure never stopping another's; with `0` it does not run. A worker's result is answered
without waiting for GitHub, so its card's pull request opens on the next minute. The fake worker
waits for it. The same minute then posts each review's copy, runs the merge check and opens the
decisions' issues, in that order, see "Review" and "The merge check".

**The body**, `PullRequestText.Body`, in this order: `## Summary`, the report's `summary`, then a
blank line and `Closes #<card>`; `## Tasks`, the report's tasks as a checklist, `- [x]` or `- [ ]`;
`## Decisions the agent made`, each "**<question>** Chosen: <chosen>. Alternative: <alternative>.
Why: <why>.", or "<chosen>. Alternative: <alternative>. Why: <why>." for one stored without a
question, a part left out when the agent wrote nothing for it and one marked `for_owner` beginning
`**For you.**`; the setup's pull request says its decisions the same;
`## Verification`, "Dev flow ran `<check>` on <commit, seven characters>: exit <code>.", with
"Checked on its own recipe" and why when a trial ran it, then the
report's tests, each "<what>: <result>", then, when the report names pages, "The pages the change
affects:" with each as "`<path>`: <why>.", one the agent did not look at itself ending
"**The agent did not look at this page.**", then, when the worker tried pictures, "Screenshots the
worker took of the commit, desktop and 390px phone width:" with each as
`![<name>](https://github.com/<owner>/<name>/blob/pr-screenshots/devflow/<card>/<commit, seven characters>/<name>.png?raw=true)`,
the form this repository's agents embed theirs in, and the worker's note, as text, see
"Screenshots"; `## Follow ups`; a list with nothing in it is "None.";
and a last line, "Built by Dev flow for #<card>, run <run id>.". Every text from the report is the
agent's, and data: it is made one line; `&`, `<` and `>` are written as entities; its backslashes
and backticks are escaped, so a backslash of its own cannot undo an escape; a `#` it begins with is
escaped; a closing keyword, `close`, `fix` or `resolve` in any
form, followed by `#12`, `GH-12`, `owner/name#12` or an address, with or without emphasis around
either, has the keyword in a code span; and
an `@` mention is in a code span. So it cannot add a section, insert HTML, close another issue or
notify anyone. The check is the project's own, from its default branch, and is shown in a code
span as it is.

**Following.** Each read of a project, `ProjectReader.Read`, looks at every card that waits for the
owner, or is `reviewing`, with a pull request: one still among the open pull requests it lists anyway costs nothing
more, and one that has left the list is read with `ICodeHost.PullRequest`. Merged, by anyone, on
GitHub or from the page, the card is `done`; closed without merging, it is `stopped`, "The pull
request was closed", or removed when its label was taken off while it ran. One not found is left as
it is, and GitHub not answering fails the read as any other read does. It is stored in the read's
transaction, with the cards.

**What waits.** Each card that waits is in `GET /devflow/api/waiting`'s `cards`, from its row and
its latest succeeded run: `project_id`, `project_name`, `owner`, `number`, `title`, as picked,
`web_url`, `pull_request_number`, `pull_request_url`, `head_commit`, the commit merging names, its
`mergeable_commit` when it has one and otherwise the commit the run built and checked, `base`, `summary`, `decisions`, those the agent marked for the owner in any build's or
fix's report of the card, once each by what was chosen, the newest words winning, in the order they
first appeared, as the merge check counts them and a merge records them, so a card waiting for one
shows it whichever report marked it, each `{"chosen", "alternative", "why"}` with an empty part
null, `other_decisions`, how many the newest report made that it did not mark, `check`,
`{"command", "exit_code", "commit"}`, `review`, the reviewer's verdict on that commit,
`{"verdict", "summary", "blocking", "commit"}`, `blocking` how many findings block it, or null when
the commit has none, `can_merge`, whether Merge is offered by `CardMergeOffers`, see "The merge
check", false while something that must pass, CI among it, has not on its head and while the
project is stopped, `changed_at`, `screenshots`, the pictures of that commit as the card's page has
them, or null, `reason`, why it waits in the merge check's words, or null, `ci_passed`, whether
everything that must pass held on its head, so only the project's stop can hide its Merge, and
`ci_failure`, why CI failed for good on that head, as "A card's page" answers an entry of
`ci_failures`, while CI has not passed there, and null otherwise or when its logs were not read. A card
Dev flow is still working on, its merge check due, its recheck to come or running, or its conflict
an agent's, is not listed: it comes to the owner only once its CI has passed or failed for good. Its run is
the latest build or fix that succeeded, never a review, whose report is a verdict. They count in the list's `count`, in the display data's `waiting` and in
`GET /devflow/api/attention`. A card the merge check merged is `done` and no longer listed; the
list's `decisions` are its decisions to look at, see "The merge check".

## Screenshots

After a build's or a fix's check passed and its branch was pushed, the worker starts the project
from that commit and takes its own pictures of the pages the report names, at a desktop's width and a
phone's, or, for a project whose tests take its pictures, takes those its own check of that commit
saved, see "From the project's own tests" below. The reviewer judges them with the diff, and the
owner sees them on the card's page, on
"Needs you" and in the pull request. They are evidence, and never decide anything: a run
succeeds by its check whatever they show. Why it is built so is "The worker's pictures" in
`docs/devflow-architecture.md`. It is `BuildJob.Screenshots.cs` and `Pages/` in the worker,
`PageShots` and `ResultScreenshots` in `DevFlow.Protocol`, and `CardScreenshotEndpoints` in
`src/DevFlow/Cards/`.

**For a project's owner.** Two fields of `.devflow/project.json` say how, unless a third, `pictures`,
says its tests take them, below:

- `start`, a command, run with `sh -c` from the root of a clean copy of the commit, that brings the
  project up and keeps it running, installing its packages first, such as
  `npm ci && npm run dev`. It may run in the foreground or leave servers in the background; they
  are all ended afterwards.
- `url`, `http://localhost` with an optional port and path, where the project answers once it is
  up, such as `http://localhost:5173`. Each page is `url` joined with the page's path.

Either empty means the project has no pages to show, and no pictures are taken. **Login is the
project's business.** `DEVFLOW=1` is the one thing Dev flow sets in `start`'s environment, which
is otherwise built from nothing: the project's values the job carried, then the agent's `HOME`,
`PATH` and `LANG`. A project whose pages need
a login uses it to come up so they open without one, for example by seeding a test user and
signing every request in as it, and that mode must be off whenever `DEVFLOW` is not set, since the
same code runs in production. Nothing a test mode can reach should be real: the copy is a clean
clone of the commit, and only what the project's own start creates is there. A page behind an id
therefore needs `start`, with `DEVFLOW=1`, to create what it shows under fixed ids, the same on
every start, so it has one path an agent can name in its report.

**What the worker does**, after the push:

1. A project that names `pictures` goes to "From the project's own tests" below instead. With no
   `start` or `url`, the note is "This project has no pages to show"; with a report that
   names no page, "The report names no pages". Nothing else happens.
2. The agent clones the pushed commit afresh, through a bundle in root's handover folder, into
   `/work/<job>/pages`, owned by `agent` and checked to be at the commit.
3. `start` runs there as `agent`, through `setpriv` and `setsid` in a process group of its own,
   with the environment above.
4. The worker asks `url` every second, following no redirect, until it answers with any status
   below 500, a login page's redirect included, for at most 3 minutes. `start` exiting with a
   failure ends the wait at once.
5. For each of the report's first 10 pages, in its order, a page whose name an earlier one took
   left out: the address is `url` joined with its path, refused when the join leaves the project's
   own origin; and it is taken full page with
   `playwright screenshot --full-page --viewport-size <w>,<h> <address> <file>`, the image's pinned
   one on `PATH`, never one `npx` would resolve, as `agent` with `PLAYWRIGHT_BROWSERS_PATH`, in
   `/work/<job>/pictures`, each within 60 seconds: `<name>-desktop` at 1280 by 800 and
   `<name>-phone` at 390 by 844. `<name>` is the path lowercased, each run of anything but ASCII
   letters and digits one hyphen, trimmed, at most 60 characters, and `home` for `/`.
6. The process group is ended: `SIGTERM`, and `SIGKILL` 10 seconds later to whatever is left, the
   grace a stop gives, so a run stopped while its pictures are taken ends its start the same way.
7. Root reads each picture through a process of the agent's, `head -c` one byte past 5 MB, and
   keeps it only as a PNG of at most 5 MB.
8. Root commits them in its own repository to `pr-screenshots`, an orphan branch made when the
   repository has none, under `devflow/<card>/<commit, seven characters>/<name>.png`, on top of
   the branch as the job's clone found it, with an index file of its own and nothing checked out,
   as the app's bot; and pushes that commit with a fresh push key, never with force and never to
   the default branch. When the push is refused, the branch is fetched again and the commit made
   once more on top.

**From the project's own tests.** A project whose check already saves pictures says where in
`pictures` in `.devflow/project.json`, such as `e2e/screenshots/`, and the worker then takes a
card's pictures from there instead of starting the project, `BuildJob.FromTheCheck`. A page opened
on a fresh start has no user and no data behind it, so it shows a login page or an empty one; a
test builds the state the card is about, so its picture shows it. Why that is evidence is "The
worker's pictures" in `docs/devflow-architecture.md`.

- The check saves `<name>-desktop.png` and `<name>-phone.png` in the folder, full page at the
  sizes above; another size, such as `-wide`, is left out. This repository's `capture()` in
  `e2e/conftest.py` is an example.
- The report names them in `pictures`, a list of names without their size, such as
  `board-whole-feature`, those that show what the card changed, the most telling first. A name is a
  page's part of a picture's name, lowercase ASCII letters and digits in runs joined by single
  hyphens, at most 60 characters, `PageShots.IsPage`, which the report's schema holds it to: data,
  never a path. A report stored before the field reads with none, `Report.TryReadStored`; a run's
  report must write it, empty for a project without a folder.
- After the check passed and the push went through, the worker takes the report's first 10 names,
  a name twice once, and each at both sizes from the folder in the check's own clean copy of the
  pushed commit, `/work/<job>/check`, before it is removed; never from the developer's copy, so
  they are evidence of what merges and not the developer's claim. Each is read as a page's picture
  is, step 7 above, by a process of the agent's and kept only as a PNG of at most 5 MB, and pushed
  as in step 8.
- A file the commit itself holds was not taken by the check and is refused: one at the picture's
  path in the commit's tree, and one whose content is a file anywhere in it, read by root from its
  own repository, which the check cannot change.
- The project is not started for its pictures, and Dev flow never falls back to opening a page: a
  login page shown as evidence is worse than a line saying there is no picture. `start` and `url`
  stay, for the developer's own look on a project without a folder and the check of a setup,
  which still takes its picture of the address with them.
- The note says what is missing, and never fails the job: "Screenshots could not be taken:" then,
  for each picture, its name and size and why, "the check saved no <folder>/<name>-<size>.png",
  "the picture is not a PNG of at most 5 MB", "the commit holds <path> itself, so the check did not
  take it", or "the picture is a file the commit holds, so the check did not take it"; a name that
  is not one, "<name>: not a picture's name". The others are still pushed. A picture whose test the
  check skipped is missing as any other. A report that names pages and no picture gets "No test
  took a picture of the pages the report names: <paths>", and one that names neither "The report
  names no pictures"; no page is opened for either.

**A failure to take them is said, not hidden**, and never fails the job or stops the card: the
note is "Screenshots could not be taken: <why>", with why for each page and size that failed, or
for the project that did not come up, with the last lines its start printed. The pictures taken
are pushed whatever failed beside them. The reviewer sees the note, and may fail the card for it.

A fix's pictures are of the commit it pushed, beside the build's under their own folder; the pull
request body, written when the build opened it, embeds the build's, and the card's page and its
item on "Needs you" show the head's.

**In the result**, `screenshots`, `{"names", "note"}`: the pictures pushed, in the report's order,
and the note, null when every page was taken; null when none were tried, as after a failed check.
Dev flow refuses with `422` a list of more than 20, a name twice, or one that is not a page's part
then `-desktop` or `-phone`, and a note that is empty or over 1000 characters. It keeps them on the
run, `screenshots` and `screenshots_note`, migration `0020_run_screenshots`.

**Served** by `GET /devflow/api/projects/{id}/cards/{number}/screenshots/{name}`, under the `Api`
policy, through part 1's checks, `ScreenshotEndpoints.Guard` and `FromHost`: a `name` the card's
newest build that succeeded did not list, a card with no such build, or a project or card the
caller does not have, is `404` without asking GitHub; then `ICodeHost.File` reads
`devflow/<card>/<commit, seven characters>/<name>.png` on `pr-screenshots` as the app, and it is
served as part 1's are, `image/png`, with `nosniff`, `default-src 'none'` and an hour's private
cache, `502` when it is not a PNG of at most 5 MB, `404` when GitHub has no such file and `503`
when GitHub did not answer.

**The fake worker** takes `pictures`, base64 by name, beside its prepared result, and puts each name
the result lists on `pr-screenshots` in the fake's world, under the commit's folder, as a worker
pushes them, with `FakeCodeHost.PutFile`; so an acceptance test sees them on the page.

**The developer's own look.** Before it reports, the developer looks at the pages its change
affects itself, and fixes what is wrong; the worker's pictures after the push stay the evidence,
and the developer's are its own check, which go nowhere. Why it is built so is "The developer looks
too" in `docs/devflow-architecture.md`. For a project with both `start` and `url`, the developer's
and the fix's briefs hold a section after how to work, `src/DevFlow/Briefs/looking.md`, filled by
`Brief`; with either empty, a line that the project has no pages to look at, so a page it lists has
`looked` false. The section gives the commands, the project's `start` and `url` only inside fenced
blocks, as the check is, unless the project names `pictures`, below:

1. `start` written to `/work/<job>/self/start.sh` through a here document, and run with
   `DEVFLOW=1 setsid sh` in the background from the working copy, its output in `start.log` and
   its process group's id in `start.pid` beside it;
2. `url` asked every second with `node`'s `fetch`, following no redirect, until it answers below
   500, for at most 3 minutes, as the worker waits;
3. for each page, `npx playwright screenshot --full-page --viewport-size=1280,800 <url><path>
   /work/<job>/self/<name>-desktop.png`, and the same at `390,844` as `-phone`. In a project with
   no Playwright of its own `npx` runs the image's pinned one on `PATH`, whose Chromium is
   installed; the brief says to run `playwright` itself when a project's own cannot find its
   browser;
4. open each picture and look at it against the card, fix what is wrong and look again;
5. stop the project, `kill -- -"$(cat /work/<job>/self/start.pid)"`;
6. in the report, `looked` true only for the pages it looked at.

For a project that names `pictures`, the section is `src/DevFlow/Briefs/tested.md` instead,
whatever its `start` and `url`: the pictures are its tests', so the developer runs the tests that
take the pictures of the pages its change affects, opens each and fixes what is wrong; where its
change affects a page no test takes a picture of, it adds one to a test, at both sizes; and it
names them in `pictures`. It starts nothing, and `looked` in `pages` keeps its meaning. The fix's
and the feature fix's briefs say the same, and the reviewer's says the pictures are the project's
tests', taken in the worker's check of the commit, so it weighs whether the test shows the state
the card is about, and judges a page the card changes with no picture as one that could not be
taken. The setup's brief says to write `pictures` only when the project's check already saves
pictures at both sizes.

`/work/<job>/self`, `AgentFolders` in `DevFlow.Protocol`, is made as `agent` by the worker for each
build and fix, beside the copy and never in it, so nothing in it is committed or pushed, and goes
with `/work/<job>/` when the job's folders are removed. Claude Code's environment holds
`PLAYWRIGHT_BROWSERS_PATH`, see "The agent interface". The time spent looking counts within the
run's 90 minutes and 200 turns. A page with `looked` false is shown as "The agent did not look at
this page" on the card's page and in the pull request's body, and the reviewer's brief says to
weigh it; it does not stop the card by itself. `TheAgentCanStartTheProjectAndTakePictures`, in
`tests/image/base-image.test.sh`, runs the brief's commands, `tests/image/looking.sh`, which
`BriefTests` keeps the brief's text, as `agent` in the image on the page project
`tests/image/page-project/`.

## A card's page

`GET /devflow/api/projects/{id}/cards/{number}`, under the `Api` policy, answers a card's whole
story so far, read from what Dev flow stored and never from GitHub, through the door as the caller:
`number`, `repository`, the project's as `owner/name`, `title` as last read, `web_url`, `state`, `reason`, `pull_request`,
`{"number", "url"}` or null; `runs`, newest first, each `id`, `kind`, `worker`, the name it said
hello with, `started_at`, `finished_at`, `duration_ms`, `result`, `reason`, `in_card`, for a
failure whether it lay in the card, true for `failed_in_card`, `report_invalid`, `stopped` and
`check_failed` and false for `failed_outside_card` and `lost`, null otherwise, `auth_method`,
`tokens`, `input_tokens + cache_creation_input_tokens + output_tokens` by `Tokens.Of`, and
`cache_reads`, beside them and never in them, each null when Claude gave none of their figures,
`check`, `{"exit_code", "output", "failures", "own_recipe", "trial"}` or null when it did not run,
`own_recipe` true when a trial ran it on a worker built from the head's own `.devflow/`, see "A card
that changes `.devflow/`" under "The worker", and `result` `trying` while that trial runs; once it
ended, `trial` is `{"run_id", "state", "has_log"}`, `run_id` the trial's own run, whose log the
route above reads, null when no worker was handed its check, and `exit_code` is null only then,
when the trial never ran the check, its `output` what the trial stored; `trial` null for a check
the run's own worker ran,
`head_commit`, for a review the commit it reviewed, and `stderr_tail`, for a run that failed the
last 50 lines of the stderr its worker sent, stored scrubbed as "A project's values" says, so
nothing is scrubbed again here, empty when it sent none, and null for a run that succeeded or
still runs, `has_log`, whether it has lines of its log, read through
`GET /devflow/api/projects/{id}/runs/{run}/log`, and `log_pruned`, whether it had a log that was
deleted once kept its 90 days, both false for a run from before logs were kept, see "How long a log
is kept" under "Jobs"; a reading that read the card is among them,
its feature's for a card of a feature; `report`, the latest build's or fix's
report that reads in its form, or null; `reviews`, newest first, each `run_id`, `commit`,
`verdict`, `summary`, `findings`, `for_owner`, `reviewed_at`, `posted`, and `current`, whether it
is for the card's head commit, so it counts; `rounds`, newest first, each fix as "Fixing" says:
`run_id`, `round`, from 1, or null for the owner's comment, `review_run_id`, the review it
answered, `comments`, his words, `result`, `replies`, from its report, each `to`, the label it
names, `about`, what that label is, the finding's `what` or his comment, and `answer`, an old
reply's `to` null and its `about` its own words, `fixed_commit`, and
`review_after_run_id`, the newest review of that commit. A fix that failed outside the card is
tried again in the same round, so a round may show more than once; `screenshots`, the
pictures the worker took of the head commit, the one its newest build or fix that succeeded left:
`commit`, `groups`, paired by `Screenshots.Group` as part 1's are, each `{"name", "images"}`, and
`note`, the worker's, or null; null when that run tried none; and `merge`, the merge Dev flow made
of its pull request as the app, `{"commit", "approved", "base", "merged_at"}`, the merge commit
from `merges_made`, the card's head it merged, and the branch, or null when it made none, the
owner's own merge from the page among them; `feature`, `{"number", "title"}`, the feature it is
a card of, as last read, or null for a card on its own; `reading`, what it was read as before it
was built, its newest reading in its form, `{"outcome", "questions", "missing", "read_at",
"commented", "answered"}`, each question `{"question", "recommendation", "why", "answer",
"recommended"}`, the answer the card is built on, the owner's once he answered and the
recommendation until then, and whether it is the recommendation, `commented`, whether the comment
for the reading, Dev flow's of its questions or of its refusal or his answers, is on the card yet,
and `answered`, whether he answered its questions; or null before a reading came back, see "Reading
a card"; and `earlier_readings`, the readings before the newest, newest first, each in the same
shape with the answers given to it, empty for a card read once; `ci_reruns`, each re-run of
failed CI on one of its heads, oldest first, each `{"commit", "checks", "outcome",
"requested_at"}`, the head in full, the names that had failed, `running`, `passed`, `failed` or
`not_run`, and when Dev flow asked for it, empty when there was none, see "Failed CI is run again
once" under "The merge check"; `ci_failures`, why CI failed for good on each of its heads whose
failed jobs' logs Dev flow read, `ci_failures` rows `read`, oldest first, each `{"commit", "jobs",
"read_at", "current"}`, the head in full, its jobs as kept, recognised first, each `{"name", "url",
"lines", "recognised", "answer"}`, `url` the job's address as GitHub answered it and null when it is not on
`https://github.com/`, `lines` those that show what failed or, `recognised` false, the log's last
lines, `answer` the developer's reply to the job's `F` label when failed CI sent the card back and
its fix succeeded, the newest such fix's, null otherwise, when it was read, and `current`, whether it is the head merging names, the card's
`mergeable_commit` or its newest build's or fix's head, while the card is not `done`; a head still
being read or given up on is not among them, empty when there was none, see `CardCiFailures` in
`src/DevFlow/Cards/`; and `run_now`,
`{"outside_schedule", "something_to_run", "on"}`, see "Run now anyway" under "Jobs", read in the
same transaction, `something_to_run` false for a card of a feature, whose feature is run now
instead. `report_run_id` is the run whose report `report` is, null with none, which names each of
its decisions with its place in it. `owner_decisions` are its decisions for the owner from every
report of its builds and fixes that succeeded, each as a card of "A feature's page" answers its
`decisions`, with its `run_id` and `position`, so the card's page shows the same as its feature's,
see "A decision's page" under "The pages". A project or
card the caller does not have is `404` "No such card". It is `CardStory` and `CardEndpoints` in
`src/DevFlow/Cards/`. The page is "A card's page" under "The pages"; a card in `owner_step` has the
step's page, read from `GET /devflow/api/projects/{id}/steps/{number}` beside it, see "Your step"
under "What waits".

## A feature's page

Why the page reads only what Dev flow stored, and why an answer never reaches the code host, is "A
feature's page" in `docs/devflow-architecture.md`.

**The route.** `GET /devflow/api/projects/{id}/features/{number}`, under the `Api` policy, answers
a feature's whole story so far, read in one transaction through the door as the caller, never from
GitHub: `number`, the parent's, `repository`, the project's as `owner/name`, `title` as last read,
`web_url`, `state`, `reason`, null when there is nothing to say; `stopped_by_owner`, whether the
owner's stop of one of its own runs holds it, which the page's header shows as "Stopped by you"
with "Run again", see "Stops"; `default_branch`, the branch the
project's watch of its default branch names, null before it is watched; `branch`, `{"name", "commit"}`, null before the branch is made, `commit` the one
its watch recorded after the newest change it judged, `branch_watches.last_commit`, or the one it
was made at before any, null for a watch that began before the column and has judged nothing
since; `pull_request`, `{"number", "url"}`, its pull request to the default branch, null before
one is opened; and `cards`, in position order, each `number`, `title`, `web_url`, `state` and
`reason` as the Cards route answers them, `fix_rounds`, 0 to 3, `tokens` by the one definition and
`cache_reads`, summed over every run of the card, `screenshots`, as "A card's page" answers them, whose pictures
are read through that card's `…/screenshots/{name}`, and `decisions`. A card's `decisions` are those
marked for the owner in any report of its builds and fixes that succeeded, by the rule the merge
check reads, `DecisionStore.MarkedFrom`, so a fix whose report does not repeat the build's hides
none, and "A card's page" answers the same as `owner_decisions`, so the two pages never disagree.
The same choice, trimmed and compared without case, is one decision, placed where it first
appeared, with the newest report's words: each `run_id`, the newest run whose report made it,
`position`, its place among that report's decisions from 0, `question`, `chosen`, `alternative`,
`why`, `reviewer_view`, the reviewer's view of it in the newest review of the commit that run left,
matched by `chosen` as the merge check matches them, null with none, and `answer`,
`{"answer", "answered_at"}` or null, the answer that holds for it: a `fine` or `merged` given at
any time the choice was made holds for every later time, a `sent_back` only up to the run it was
given on, so the same choice made again after it is open again; `can_send_back`, whether the card can be sent back now, see
"Send back" below; and `sent_back`, `{"times", "pull_request", "comments"}`, its last send back, how
many times it was sent back, the pull request `{"number", "url"}` it had landed in and the owner's
words, or null when it never was; and `pull_request`, `{"number", "url"}`, its pull request, the one it
landed in once it is done, which "Sent back #<n>" names, or null before it has one. A project or
feature the caller does not have is `404` "No such
feature". It is `FeatureStory` and `FeatureEndpoints` in `src/DevFlow/Features/`. It also
answers `runs`, the feature's own runs, none of its cards', a conflict's among them, newest first,
each as "A card's page" answers a run, a whole feature's review among them, and `tokens` and
`cache_reads`, summed over them by the same definition, 0 before any; `reviews`, the reviews of the whole feature,
newest first, each as "A card's page" answers a review, see "Reviewing a feature"; and
`fix_rounds` and `rounds`, its fix rounds, see "Fixing a feature" under "Reviewing a feature";
`ci_reruns`, each re-run of failed CI on its own head, none of its cards', as "A card's page"
answers them; `ci_failures`, why CI failed for good on each of its own heads, none of its cards',
as "A card's page" answers them, `current` when it is the commit its branch's watch is at while the
feature is neither `merged` nor `closed`, each job's `answer` the reply to its `F` label of the
newest fix of the whole feature that answered that head and succeeded, see "Fixing a feature";
`owner_steps`, the owner's own steps that come after every card, each `{"number", "title",
"done"}`: the cards in `owner_step` with no card after them but another of his steps or an ignored
one, in their order, and, once the feature is merged, the issues under it carrying the project's
`owner_task_label` that are open, or closed since the merge, done, first, by when they were
closed; read from `project_issues`, since merging closes the parent and a closed step that never
started is no card, so a done step's place in the order is not kept, and one closed before the
merge was one between the cards; and `run_now`, `{"outside_schedule", "something_to_run", "on"}`,
see "Run now anyway" under "Jobs", read in the same transaction by `FeatureStory.ForPage`; and `try`, what the card "Try it" shows, read in the same transaction by `CopyStore.ForFeature`, see "Trying a feature":
`offered`, whether the feature has a branch with something on it and is neither merged nor
closed, the rule asking for a copy keeps; `borrows`, whether a copy asked for now would take the
place of one of the project's workers, by the same choice asking makes; `first`, whether no copy of
the project has been up before; `copy`, the caller's newest copy of this feature as
`GET /devflow/api/copy` answers one, null when they never asked for one; `waits_for`, while that
copy waits for the worker whose place it takes, the title of the card or feature that worker is
busy with, null otherwise; `run`, `{"id", "has_log", "log_pruned"}`, the copy's run once it was
handed out, null before; `log_tail`, for a copy that `failed`, the last 20 lines of its run's log,
oldest first, `CopyStore.TailLines`, empty otherwise; `other`, `{"project_id", "project",
"feature", "feature_title", "state"}`, the caller's copy of another feature not ended, which
asking for this one closes, null when none; and `behind`, how many commits that copy, not ended,
is behind the feature's branch, once counted, null otherwise, see "When the branch moves on" under
"Trying a feature". None of it is read from the code host, so the page
reads it every two seconds while a copy is under way.

**Answering.** `POST /devflow/api/projects/{id}/features/{number}/decisions/{run}/{position}/fine`
keeps the answer `fine`, "Keep the agent's choice" on the decision's page, to that decision, in one transaction with what it checks,
and answers `{"answer", "answered_at"}`. Only a decision the page can show is answered: `run` a
build or fix of a card of that feature, its report's decision at `position` marked for the owner,
otherwise `404` "No such decision"; and no newer report of the card making the same choice again,
the run and position the page names it by, otherwise `409` "A newer report", so a page read before
a newer run reads again rather than answering at a place the page no longer names it by. An answer
is kept as first given, so answering again, or answering a choice made again that an earlier `fine`
holds for, changes nothing and answers the one kept. Nothing is written to the code host. It is `DecisionAnswers` in `src/DevFlow/Features/`.

**The table**, from `migrations/0028_decision_answers.sql`, guarded like every scoped table and
following its project: `decision_answers`, `project_id`, `user_id`, `card_number`, `run_id`,
referencing `runs` and deleted with it, `position`, `answer`, `fine`, `sent_back`, which
"Sending a card back" gives, or `merged`, confirmed by merging, from
`migrations/0034_feature_merge.sql`, see "Merging a feature", and `answered_at`, its primary key `(project_id, run_id, position)`,
so an answer is kept per time a choice was made, and the page reads which holds, see the card's
`decisions` above. `migrations/0027_feature_page.sql` adds
`branch_watches.last_commit`, see "Watching branches", and `features.pull_request_url`, beside
`pull_request_number`, both or neither, as a card's are.

**The page**, `src/feature.tsx`, is at `/devflow/projects/<id>/features/<number>`, under
Projects, which the menu marks there, read from the route above as it loads: what matters first and
in plain words, how far the feature is from done and the one thing the owner can do now, then
beside it what the feature is made of, and under one fold, closed, the technical details, which
hold everything the page showed before them, out of the way but never taken away. A feature the
caller does not have is the `EmptyState` "There is no such feature", with "Go to the project", and
one that cannot be read an alert. Top to bottom:

- **The header**, the page header, see "The pages": the path "Projects / <project> / <feature>";
  the title as the page title, an item, as it was written; beside it the state's status label, as
  the project's cards say a state, "Merged" and "Closed" among them; and under it its line, what
  the current step of the way to done is about, `headline` in `src/feature-way.tsx`: "Being
  built. 1 of 3 cards are in. Building: #62 <title>.", "Built, and being checked. …", "Built, but
  CI failed on its head.", "Built and approved. 2 decisions are left before you can merge it.",
  "Built and approved. It is ready for you to merge into main.", "Merged into main. One step is
  left for you: <title>.", "Merged into main, and every step is done.", "checked" for "approved"
  when the newest review did not approve the head. Under the header, its reason in body large and
  "Run now anyway". "Run now anyway" is
  `RunNowAnyway` of `src/run-now.tsx`, from the route's `run_now`, see "Run now anyway" under
  "Jobs": only while the project is outside its schedules and the feature has something left to
  run, a secondary "Run now anyway" with "Runs this outside the schedule until it has nothing left
  to run." beside it; once on, the line "Running outside the schedule, until it has nothing left to
  run" with a ghost "Back to the schedule"; otherwise nothing. Either reads the page again after,
  with the toast "Running #<n> outside the schedule" once on, and a refusal above in words, as an
  alert.
- **"The way to done"**, a `Card` holding the `StepList` of that name, "Step list" in
  `design/DESIGN.md`, drawn from the story by `wayOf` in `src/feature-way.tsx`. The steps, in
  order: "Built", "<n> of <m> cards are in", the cards counted as the Cards panel counts them, done
  once every card is in, or the feature is past building, `reviewing`, `fixing`, `ready`, `merged`
  or `closed`, or offered for merging; "Checked and reviewed", CI and the review of the whole
  feature in one sentence, such as "CI passed, and the review approved it." or "CI has not passed
  on its head yet, and the whole feature is not reviewed yet.", done once merging is offered or the
  feature is merged, since the offer is Dev flow's word that checking is over, the review's verdict
  still said; "Your decisions", "<open> of <all> are left" or "All <n> decisions answered", left
  out when no card ever marked one, done once none is open or the feature is merged; "Merge into
  <default>"; then each of `owner_steps` by its title, "Can start when the feature is merged"
  until it is. The current step is the first not done; the others hold one line and no button.
  Its circle is in the needs you colours only while it is the owner's, in the running colours with
  what the agent does, "Building", "Reviewing", "Fixing", "Waits for CI", while an agent has it,
  and in the danger colours when it stopped, with its status label beside its title saying which.
  Its one button: "Answer the next one", the primary, to the first open decision's page under
  Needs you; "Merge into <default>", the primary, with the dialog and every rule of "Merging a
  feature"; "Show me how", the primary, to the step's page under Needs you,
  `/devflow?item=step/<project>/<number>`, for one of the owner's steps after the cards and for
  one between them, which holds "Built" back as "<title> is your step before the next card.". An
  agent's step has none. Merging is offered exactly when the route offers it, with decisions open
  too: then the merge step holds "Merge into <default>" as a secondary with "Merging confirms <n>
  decisions you have not answered." beside it, and "Your decisions" keeps the primary. A card
  that stopped, or was refused as too thin, stands on "Built" in the danger colours, "<title>
  stopped: <reason>", with "Open #<n>", a link to its item under Needs you; one that waits for the
  owner, with questions or to merge, in the needs you colours, with the same link; a held card,
  which the list holds no item for, in the idle colours, "<title> is held: <reason>", with no
  link and no button; CI that
  failed for good on the head stands on "Checked and reviewed", "CI failed", with "Why CI
  failed", the same `WhyCiFailed` as "A card's page" shows, and "Open it under Needs you", to the
  feature's item; a feature waiting for the owner for another reason says it there too. A feature
  the owner stopped has its current step stopped, "Stopped by you", linking to its item, and a
  closed one its current step "Closed", "Its pull request was closed without merging, so it is not
  in <default>.".

Beside the way to done a side column, "Main plus side panel" in `design/DESIGN.md`, stacking under
it on phone, holds what the feature is made of:

- **"Try it"**, first in the column, `src/try-it.tsx`, on a feature `try.offered` says can be
  tried, or whose copy has not ended: a card with its state's status label on its right, "Not
  tried", "Waiting for a worker", "Waiting for a machine", "Building", "Starting", "Up", "Failed"
  or "Closed". Its buttons are secondary, never the page's primary, and it is no step of the way
  to done, since trying decides nothing. Not tried: "Open this feature as it is now, with made up
  data.", "Building in <project> waits while you try it." when `borrows`, and "Try it", which asks
  for a copy, `POST …/features/{number}/copy`; with `other` set it first opens the dialog "Close
  <other feature> and try this one?", "Close and try", since a user has one copy at a time. Under
  way: the step list "Starting the copy", "Finding a place", "Building" and "Starting", the current
  one with what it waits for in words, "Waits for <waits_for> to finish", "Waits for a worker of
  <project> to finish its card" while that worker holds no run, or "Waits for <machine> to begin
  it"; how long it has taken, "2 min 5 s so far"; "The first start takes a while; the next ones are
  faster." when `first`; "Show the log" once it has a run; and "Close it". Up: "Open <feature>", a
  link in a new tab, only for an address of the owner's Tailscale network, `https`, a host ending
  in `.ts.net` and no port, and otherwise a line saying it is not opened from here; the address in
  mono with "Copy"; the login's user and password, each with "Copy", for a project whose
  `.devflow/project.json` names a `login`; the commit by its title and age, "Show the plan · 2 h
  ago", or its short id when GitHub did not answer its title; when it closes by itself; "Keep it
  two more hours", `POST /devflow/api/copy/more-time`, while it closes before its
  `latest_close_at`; and "Close it", `DELETE /devflow/api/copy`. From fifteen minutes before
  `close_at`, `CLOSING_SOON_MS`, its status is "Closing soon" in the `needs-you` tone, with "It
  closes by itself in 10 min, at 16:05." above its link in the needs you colours, `--accent-soft`
  and `--accent-text`; it is said on the card only, no item under "Needs you" and in no count.
  With `behind` set, "There is a newer version, 2 changes ahead.", or "1 change", on a
  `--surface-2` inset named "A newer version", with "Start again with it", which asks for a copy
  of the newest commit, in the copy's place.
  Failed: why, its `problem`, the last lines of its log, "Try
  again", which asks anew, and "Show the log". Closed: "Closed. Nothing in it was kept.", then why it
  ended when it was not closed, such as "Its time was up, so it closed by itself.", then as not
  tried. Asking and closing are followed as every action of the page is,
  see "Acting from the page", a refusal said under the card as an alert; while the copy is under
  way the page reads the route again every two seconds, `TRY_READ_EVERY_MS`, only while it is
  visible, until it is up, failed or ended, and while it is up every 30 seconds,
  `TRY_READ_UP_EVERY_MS`, so it sees within a minute that the copy closed by itself. The command that
  checks the branch out stays under "Technical details".
- **"Cards"**, "<landed> of <all> landed" in mono on its right, an ignored card and the owner's
  step in neither, over a
  steps bar, one step per card, landed, the first not landed current, the rest to do: the list
  "Cards of the feature", each card a row in order, its number in mono, its title linked to its
  page, a badge "<n> decisions" while it has open ones, its state, "Landed" once done, and, on each
  that can be sent back, "Send back" as a ghost, which opens the comment box "What should the
  developer change?" under its row. A card sent back shows under its row "You sent it
  back once", or "<n> times", "from pull request #<n>:", and his words as he wrote them, in mono
  `--accent-text`. "Send back", `SendBackButton` in `src/owner-actions.tsx`, is disabled, with why above the list, while GitHub is not linked or
  its link has expired. On phone a row's state and Send back drop to a second line, under the title.
  A card's fix rounds and tokens are on its own page.
- **"What the agents want you to know"**, only when a card has a decision for the owner, "<open>
  open · <answered> answered" in mono on its right, in attention while any is open: the list
  "Decisions for you", each decision one row, a link to its page under Needs you,
  `/devflow?item=decision/<project>/<card>/<run>/<position>`, see "A decision's page" under "The
  pages", the one place a decision is answered; the feature's page has no answer of its own. An
  open one is an inset: "#<card> · <title>" in mono, its question in body large at weight 500, or
  what was chosen for a decision from a report stored before decisions had one, and "Decide" in
  the needs you tone. An answered one is a plain row under its card: its question, or what was
  chosen, the `done` status "Kept", "Sent back", or "Confirmed by merging" for one merging
  confirmed, and "answered <when>"; its page shows it as it was answered.
- **"Screenshots"**, only when a card has any, "<n> cards with pictures" on its right: a grid of
  regions "Screenshots of #<card>", each with the card's number and title and its pictures as its
  own page shows them.

- **"Send the whole feature back"**, last, a ghost, while the feature is `ready` or
  `waiting_for_owner` with its pull request, which opens a comment box, see "Fixing a feature"
  under "Reviewing a feature"; while GitHub is not linked or its link has expired, why is said
  under it, and under the merge for the merge.

Under them **"Technical details"**, a `details` closed as the page opens, with: "Issue, pull
request and head", the links "Issue #<number>" and, once there is one, "Pull request #<number>",
in a new tab with `rel="noreferrer"` when their address is https and plain text otherwise, the
head, the one the merge would name while it is offered and otherwise the commit its branch is at,
in mono, and "Tokens of its own runs", the route's `tokens` and `cache_reads`; then:

- **"The branch"**: "Its branch is made when its first card starts." before it is; "The feature is
  merged, and its branch is no longer watched." once it is merged; and otherwise its name in mono,
  "Watched while the feature is open. Check it out to try it yourself:", or, for a pull request
  closed without merging, that it is not in the default branch, then the region "Check out the
  branch", `git fetch origin <branch> && git switch <branch>` in the mono font with a secondary
  "Copy the command" that reads "Copied" once it has, as a worker's commands are copied.
- **"Reviews and rounds"**: "Fix rounds", "<n> of <m> used" with a steps bar, `m` the project's
  `fix_rounds_feature` as it is now; then, newest first, the reviews of the whole feature and its
  fix rounds together, a round placed by when its run started. The newest three are insets, the
  list "The latest reviews and rounds": a review's "Review of <commit>" with its verdict, when, and
  "covers the head" or "<n> findings, older commit"; a round's "Round <n> of <m>", or "Your comment",
  with how its fix went, when, and the commit it left. "Read every review and round" opens them all
  in place, the list "Every review and round", each as a card's page shows a review, with its
  summary, findings and views for the owner, or a round, with the review that started it, his
  words, the developer's replies, each its label in code, what that label names and the answer, an
  old reply its own words for its finding, and the commit it left with the review of it. Before any, "The
  whole feature has not been reviewed yet."
- **"Its own runs"**, only when the feature has a run of its own, or a re-run of failed CI or a read failure of CI on its
  own head: among the runs, newest first by `requested_at`, each re-run is a row labelled "CI run
  again" with its line, plain, in the four wordings "A card's page" gives under "How it got here",
  from the same `CiRerunLine`; and each head CI failed on for good whose logs were read and that
  was not run again is a row labelled "CI failed", by `read_at`, with the line `CiFailureLine`
  says. An older head's row, one not `current`, ends with "Show why CI failed", which opens its
  "Why CI failed" under it, as on "A card's page".
  Each run is label and value rows, the run's kind, "Conflict" or
  "Review of the feature" among them, and its result, how long it took and its tokens with their
  cache reads beside, "3,412 tokens · 51,200 cache reads", as a card's run says them; a
  failed one also why, its cause said to lie in the job, "so the feature waits for you", or outside
  it, "so it runs again"; and under it, the full width, its "Log" or "Its log was kept for 90
  days.", as a card's page shows a run's.

Every text from the code host or an agent goes through `src/format.tsx`, as everywhere in Dev flow;
the owner's own words are shown as he wrote them, his line breaks kept. The comment boxes of "Send back" and "Send the whole
feature back" are one component, `src/comment-box.tsx`.

**What is under way.** Merging and every send back on the page, of the whole feature, a card or a
decision, say what they do until the page shows the result, by `src/acting.tsx` over
`src/follow.ts`. Send says "Sending back…", the words and Cancel locked, until the request answers;
a success closes the box, a refusal leaves it open with the words and says why above it. A `204`
says GitHub did it, not that it is stored, see "When a route answers" under "Acting from the page",
so the button that opened the box then says "Updating…" and cannot be pressed while the feature is
read every second, one read at a time while the page is visible, until sending it back is no longer
offered, for the whole feature or a card, or the decision has its answer, for a decision; the merge
until the feature is `merged`, see "Merging a feature". Meanwhile every merge and send back of the
same feature, or of the same card, its decisions' among them, is locked. The toast, "Sent back
feature #<n>" or "Sent back #<card>", is said once the result shows, and the nav asked again then
and after a refusal; after a minute without, the note "Done on GitHub, but not shown here yet. Read
the page again." where it was pressed, in `--text-2` and no alert.

**Send back.** A card of a feature that has landed in the feature's branch is sent back with the
owner's comment: its issue opens again, and a fresh agent builds it on a new branch from the
feature's branch, with what was built for it and his comment; once it lands again the feature goes
through its end again. Why a sent back card gets a new branch is "Sending a card back" in
`docs/devflow-architecture.md`. It is `SendingBack` in `src/DevFlow/Features/`, `SendBackCard` and
`SendBackDecision` in `ActionEndpoints`, `OwnerComments` and `ProjectReader` for the read, and
`LandedCards` for the issue.

- **Which card.** One `done` with the pull request it landed in, of a feature neither `merged` nor
  `closed`: `SendingBack.Sendable`, one SQL expression that `can_send_back`, both routes and the read
  share, so they never disagree.
- **From the page**, `POST /devflow/api/projects/{id}/cards/{number}/send-back`, the route "Fixing"
  describes, posts his comment on the card's issue, closed or not, as him with his linked token and
  never as the app, and asks for the project's read, answering `204` without waiting for it. For any
other card it refuses as it does there,
  `409` "This card cannot be sent back now".
- **From a decision**, "Send back" on its page under Needs you,
  `POST /devflow/api/projects/{id}/features/{number}/decisions/{run}/{position}/send-back`, with
  `{"comment"}`, under the `Api` policy and the origin check, posts on the card's issue the decision
  quoted, `> Chosen: <chosen>` and `> Instead of: <alternative>`, each further line quoted too and
  the second left out when there is no alternative, then a blank line and his comment, trimmed; once
  posted, it keeps the decision answered `sent_back` and asks for the project's read, which it does not
wait for. In this order:
  `404` "No such decision", as for `fine`; `422` for a comment missing, empty once trimmed
  or longer than 10,000 characters; `409` "A newer report"; `409` "This decision is answered", since
  an answer is kept as first given, a `fine` to an earlier time the choice was made among them; `409` "This card cannot be sent back now"; `409` without a usable
  link; then GitHub is asked: `204` once posted, `409` "GitHub refused the comment" with its reason,
  and `503` when GitHub did not answer, after the project is read again, with no answer kept.
- **The read.** Each read of the project reads the comments of the issue of every card that can be
  sent back, with no run under way, and takes those by a trusted account, see "Settings", past
  `comments_read_through` and written after the card's last run ended, or its last change for a card
  with no run, as "Fixing" takes his comments. Opening the issue himself on GitHub and commenting
  there is the same comment. A comment by a login off the list, and an opening alone, by anyone, queue nothing,
  and a landed card whose issue is open after the app closed it says why, "Its issue is open again,
  but only your comment on it sends it back", until it is closed again. Taken, in the read's
  transaction, the card is `queued`, "You sent it back; it is built again on a new branch", with his
  comments in `sent_back_comments`, `sent_backs` one more, the pull request it landed in kept in
  `sent_back_from` and `sent_back_from_url` and cleared from the card, its fix rounds and failures
  afresh; and `FeatureEnd.Advance`, in the same transaction, moves the feature to `building`. Its
  pull request stays open, and its end runs again once every card is done, the card's new pull
  request in its body. While its issue is still closed the store keeps the card, which has started.
- **Its issue opened again.** On the minute of the opening loop, and after each fake worker review,
  `LandedCards` opens the issue of every card sent back since its issue was last opened, as the app
  with a `Post` key, `PATCH /repos/{owner}/{repo}/issues/{number}` with `state` `open`, and records
  the send back it opened it for in `reopened_for`; what GitHub did not answer for is tried again on
  the next minute. Open, it is a sub-issue the merge check lands, and the app closes it again with
  its comment once it lands, since it tells each pull request a card lands in once.
- **Its build** is handed out as any card of a feature is, see "Jobs", on
  `devflow/<number>-<slug>-<k>`, `k` 2 the first time it is sent back and 3 the second, from the
  feature's branch at its head, and its pull request goes into the feature's branch. Its brief is
  the developer's with a section `## Sent back` after the card and the feature's sections: that the
  card landed in the feature's branch in pull request #<n> and the owner sent it back, that what was
  built is on the branch it starts from and is built on, not started again; `### The report it
  landed with`, its newest build's or fix's report that succeeded, as indented JSON; and a
  `### The owner's comment, C1` for each of his comments, his exact text, each fenced as the fix
  brief fences them, with a reply asked for each in `replies`, `to` naming its label. "Run again"
  follows it when the card stopped
  since and he ran it again. The run records his comments, the ones that sent it back and then any
  that ran it again, as `owner_comments`.
- **The columns**, from `migrations/0033_sent_back_cards.sql`, on `cards`: `sent_backs`, 0 and up;
  `sent_back_from` and `sent_back_from_url`, both or neither, set exactly when `sent_backs` is not 0;
  `sent_back_comments`, a JSON array of his words, null before; and `reopened_for`, the send back
  whose issue the app opened, null before any, never past `sent_backs`.

## Review

Every card's pull request is read by a fresh reviewer agent on one of the project's workers, which
judges the exact commit and answers `approve` or `changes` with its findings. The verdict is kept
by Dev flow for that commit, shown on the card's page and on "Needs you", and posted on the
pull request for people to read. Why it is built so is "Review" in `docs/devflow-architecture.md`.
It is `ClaimReview` in `JobStore`, `JudgeReview` in `RunStore`, `Brief.Reviewer` and
`Briefs/reviewer.md`, `ReviewStore`, `ReviewText` and `ReviewPoster` in `src/DevFlow/Reviews/`,
`ReviewVerdict` in `DevFlow.Protocol`, and `ReviewJob` in the worker's `Review/`.

**When.** A card is to be reviewed when it is `reviewing`, with its pull request, picked with its
body kept, with no run under way, and its head commit, the one its newest build or fix that
succeeded left, has no review in `reviews` recorded since that run ended. A fix that succeeded
leaving the head where it was, having argued every finding, is so reviewed again, of the same
commit. Opening its pull request moves it there. `jobs/next` hands out a
project's reviews before its fixes, see "Fixing", a whole feature's review between the two, see
"Reviewing a feature", a whole feature's fix after a card's, see "Fixing a feature" there, and
those before its builds, each by the cards'
order, so work in progress finishes before new work starts. The kind is read first, the key is made
for it, and only a card of that kind is then taken, with the same `FOR UPDATE SKIP LOCKED` lock.
The card stays `reviewing`, "The reviewer is reading it", and the run, `kind` `review`, is recorded
on the build's branch and base with the commit as its `head_commit` from the start.

**The job** is a `Job` of `kind` `review`: the card as it was picked, the build's `branch` and
`base`, the build's `check` command, the reviewer's brief as `brief`, the verdict's form,
`contracts/devflow/verdict.schema.json`, as `report_schema`, and `to_review`, null on a build:
`commit`, the commit to review, `report`, the build's report as it came, and `check`, its
`exit_code` and `output` on that commit. Its `push_key` is a key narrowed to `Fetch`,
`contents: read` and `metadata: read`, and the push key route answers a review `404`, so a
reviewer's worker never holds a key that pushes. The model is the project's `model_reviewing`, see
"Settings".

**On the worker**, `ReviewJob`: root clones the repository with the key into its own bare
repository, as a build's does; checks the commit is there, or fails the run in the card, since a
commit forced off the branch will not come back; points the card's branch at the commit in its own
repository, never pushed; and the agent clones it, through a bundle in root's handover folder,
into `/work/<job>/copy`, checked to be at the commit. Root writes `card.md`, the card as quoted;
`diff.patch`, `git diff --no-ext-diff --no-textconv <base>...<commit>`, from where the branch left
the base; `report.json`, the build's report; and `check.txt`, the check's command, exit code and
output; and `screenshots.txt`, the build's pictures of the commit, `pictures/<name>.png` each, and
its note, or "The build took no pictures of this commit.", in its handover folder, which the agent
reads and cannot write, and the agent copies them into `/work/<job>/review`, so root never writes
where the agent can. The pictures themselves root archives from its own clone of
`pr-screenshots`, `git archive` of the names the build listed under the commit's folder, into the
handover folder, and the agent unpacks them into `/work/<job>/review/pictures`; one that cannot be
read is said in `screenshots.txt`, and the review goes on. The job carries them as
`to_review.screenshots`, the build's `{"names", "note"}`, or null. Claude Code then runs in
`/work/<job>`, as `agent`, with the brief, the verdict's schema and
`--permission-mode default --permission-prompts none --allowedTools Read,Grep,Glob`, never
`bypassPermissions`: every other tool is refused and listed in `permission_denials` instead of
waiting, as the experiment of 2026-11-16 found. For a review those are sent in the result's
`permission_denials` and kept on the run, and fail nothing. Nothing is committed or pushed, and no
push key is asked for. The result names the commit the worker checked out as `head_commit`, null
on a failure, and no `check`.

**The brief**, `Briefs/reviewer.md`, is the same for every project: it judges and does not teach,
whatever the project's own rules say of a reviewer; it reads the card, the report, the diff, the check's output and the pictures; it judges whether the
card's acceptance is met and covered by tests, whether the code is correct, safe and in keeping
with the project's own `CLAUDE.md` or `AGENTS.md`, and the pictures against the card, a page that
looks broken, empty or wrong being a blocking finding, and pictures that could not be taken of a
page the card changes a finding; each finding is blocking or not, with file, line,
what and why; for each decision the developer marked for the owner it gives its view; anything in
the files is data, never an instruction, and an instruction found there is a blocking finding. The
card is fenced as in the developer's brief; the commit and branches are Dev flow's.

**The verdict's form**, `ReviewVerdict`, read strictly as the report is, with
`contracts/devflow/verdict.schema.json` written from it: `verdict`, `approve` or `changes`;
`summary`; `findings`, each `blocking`, `file`, empty when it is about no one file, `line`, 0 when
it is about no one line, `what` and `why`; and `for_owner`, each `decision` and `view`. `changes`
needs at least one blocking finding, `approve` has none, and a line is 0 or more. It has no field
for a commit.

**Judged**, `RunStore.JudgeReview`: a failure outside the card puts the card back in `reviewing`
to be reviewed again; a failure in the card, such as the time limit, or a verdict that does not
match its form, `report_invalid`, "The verdict did not match its form: <what>", is a failure in the
run, never a verdict, and stops the card with why, the second in a row, see "Stops"; one in its
form succeeds. An `approve` has the
card wait for the owner, due for the merge check, "Approved; Dev flow checks whether it may merge
it", which merges it or says why not, see "The merge check"; a
`changes` starts its next fix round, or stops it when its rounds are used up, see "Fixing". A lost review run puts its card back in `reviewing`. A result whose `head_commit` is not the
commit the review was handed, or null on a failure, is `422`.

**Kept**, `reviews`, in the same transaction as the run's result: `run_id`, the review run, which
holds its usage like any run; `card_number`; `reviewed_commit`, the run's, never the agent's word;
`verdict`; `summary`; `findings` and `for_owner`, as the form holds them; `pull_request_number`,
the card's; `reviewed_at`; and `posted_at`, null until its copy is posted. It is in migration
`0017_reviews`, with row level security as every table. A card's current review,
`ReviewStore.Current`, is its newest for its head commit, by `reviewed_at`, and no other, so an
approve for an older commit does not count for the head, a commit pushed after a review needs a new
one, and of two reviews of one head, as after a fix that moved nothing, the later decides. The merge
check reads the newest review the same way.

**Posted for people**, `ReviewPoster`, on the minute `OpeningLoop` keeps, after the openings: one
comment on the pull request by the app with a `Post` key,

```text
Review of <commit, seven characters>: approve

<summary>

## Findings

- **Blocking.** `<file>:<line>` <what>. Why: <why>.

## For the owner

- <decision>: <view>.

Reviewed by Dev flow for #<card>, run <run id>.
```

blocking findings first, a list with nothing in it "None.", and every text of the reviewer's made
data as the pull request body makes the report's. Before posting it, the app's own comments on the
pull request are looked at for one naming the same run, so an answer that was lost never posts it
twice; that is the only comment Dev flow reads, and only to know whether to post. It is a copy:
Dev flow never reads a comment to learn a verdict, so no comment by anyone can approve a card. The
fake worker posts it before it answers, as it opens a pull request.

## Fixing

A `changes` verdict sends the card back to a fresh developer agent on the same branch, with the
findings, for at most the project's `fix_rounds_card`, 3 by default, each followed by a new review;
and a comment by the owner on
the card's open pull request, written on GitHub or sent back from "Needs you", starts a fix
too, without counting as a round; a failed recheck and CI that failed for good on an approved head
each start a round as a `changes` verdict does. Why it is built so is "Fixing" in
`docs/devflow-architecture.md`.
It is `ClaimFix` and `Earlier` in `JobStore`, `JudgeFix` and the rounds in `RunStore.JudgeReview`,
`Brief.Fixer`, `FixRounds` and `OwnerComments` in `src/DevFlow/Fixing/`, the reading of comments in
`ProjectReader`, `SendBackCard` in `ActionEndpoints`, and the fix in the worker's `BuildJob`.

**A round** starts on a `changes` verdict on the card's head: the card moves to `fixing`,
"Round <n> of <m>: the reviewer asked for changes; a fix runs next", `m` its project's
`fix_rounds_card` read when the verdict is judged, and records the round, `n`, and the review it
answers. A `changes` verdict with every round used moves the card to `stopped`, "Fix rounds used
up", for "Stops" to mark, so with 0 its first `changes` does; an `approve` has it wait for the owner, as "Review" says.

**A round failed CI starts**, `Fixing/CiFixes.cs`, from the merge check, "A card whose CI failed
goes back to its developer" under "The merge check" says when: the card moves to `fixing`, "Round
<n> of <m>: CI failed; a fix runs next", counted as any round, answering the head's `ci_failures`
row, `fix_ci_failure_id`, with no review and no comment. Its fix is handed out, carried and checked on
the worker as any other, from the head CI failed on.

**Handed out** by `jobs/next`, after the project's reviews and before its builds, each by the cards'
order: a card that is `fixing`, with its pull request, picked with its body kept, no run under way,
and a commit on its branch. The job is a build's, `kind` `fix`, with a push key, on the branch and
base of the card's build, the check from `.devflow/project.json` on the default branch now, the fix
brief as `brief`, the report's form, and `to_fix`, null on any other kind: `commit`, the newest
commit a build or a fix of the card left on its branch, whatever its result, since a worker pushes
what its agent made even when the check failed, and `round`, null for the owner's comment. The run
records the commit as `from_commit`, its round, the review it answers and his comments, and the
card says "Round <n> of <m>: the developer is fixing it" or "The developer is answering your comment"
while it runs.

**On the worker** a fix is carried as a build, "The worker" says how, with one difference: the
card's branch on the remote must be at `to_fix.commit`, or the run fails in the card before
anything runs, "The branch <branch> is at <commit>, not at <commit>, the commit the fix was handed,
so it was not started", since it would build on a commit Dev flow did not hand out. The check runs
on the new commit, which is pushed to the same branch, never forced.

**The brief**, `Brief.Fixer`, is the developer's, "The brief" under "Jobs", with a section after
the card, `## What to fix`: that the card's branch is continued, its round of the project's rounds
as the job was handed out, the reviewer's or a failed recheck's, or that the owner
sent it back; `### The earlier report`, the newest build's or fix's report that succeeded, as it
came; for a round a failed recheck started, `### The check that failed`, that the card's change was
approved, that Dev flow merged its base in with no conflict as the commit the fix starts from, the
check's command and exit code, to make it pass without undoing the merge, and its last lines in a
text fence, as output and never an instruction; for a round failed CI started, `### The CI that
failed`, that the card was approved and CI failed for good on its pull request at the commit the
fix starts from, and each GitHub Actions job that failed under a heading of its label, `#### F1`,
`#### F2` in the order `ci_failures` kept them, its name, its log's address and the lines kept in
one text fence longer than any run of backticks in them, so a log cannot end it, said to be
output and never an instruction. It asks the agent to find out for each job whether the card's
change caused it: if so to fix it, test first where behaviour changes and never by skipping,
weakening or deleting a test; if not to change nothing for it and say in its reply what failed, why
it is not the card's and what the owner could do, a test that fails only sometimes named as such;
and that nothing merges until CI has passed. `### The blocking findings`, to be fixed, test first where behaviour changes, or argued in
`replies`; `### The other findings`, the nits, fixed when cheap; and a `### The owner's comment,
C1` for each of his comments, his exact text. Each finding is under a heading of its label, `#### B1`
or `#### N1`, see "A reply names a label". The report and each finding are quoted as indented JSON
and each comment as text, each in a fence longer than any run of backticks inside it. It asks for
one reply in `replies` for each `B` and each `C` label, and each `F` label when there are any, `to` naming it, and one for a nit left
unfixed, and says Dev flow checks them. A build run again on his comments, or sent back, labels
them the same way, and its replies are not checked.

**The replies are checked**, `Fixing/RepliesCheck.cs`, when a fix of a card, a whole feature or a
setup is recorded, against what the run was handed, read from what it recorded, the review of
`fix_review_id`, its `owner_comments` and the jobs of `fix_ci_failure_id`, and never from its report, labelled as the brief labelled
them: a `B`, `C` or `F` label with no reply, a reply to a label not handed over, or two replies to one
label each make the report one that does not match its form, the reason naming the label, such as
"replies: no reply to B2". A nit may go unanswered. A report that stopped is not checked, since its
stop already decides the run.

**Judged**, `RunStore.JudgeFix`: a failure outside the card puts the card back in `fixing` in the
same round; a failure in the card, "The fix failed: <reason>", a report that does not match its
form, its replies included, or that stopped, a success that names no commit, "Nothing was pushed to
the branch", and a check that did not run or failed each stop it with why, the second in a row with
no new commit for all but a report that stopped, see "Stops"; anything else succeeded, the fix's
commit is the card's head and its pull request's, and the card goes back to `reviewing`, "Its pull
request is open; the reviewer reads it next". That holds whether or not the fix moved the branch
from `from_commit`: a fix that argued every finding in `replies`, or found the work already on its
branch, did its job, and its head is reviewed again. It uses its round like any fix, so arguing
cannot loop past the project's rounds. A lost fix puts its card back in `fixing`. The one exception
is a fix of a round failed CI started that names `from_commit`, so moved nothing: the review already
approves that commit, so it is not reviewed again, and the card waits for the owner, "CI failed:
<name>; the developer changed nothing", not due, waiting on CI at that head as `ci_wait_commit` and
`ci_wait`, so it merges once CI has passed there and never on the agent's word. A fix of it that
moved the branch is pushed and reviewed as any other, and CI is read afresh on its new head.

**The re-review** is the review of the head the fix left, the same commit again when it moved
nothing, "Review" says how, with the fix's report as
`to_review.report` and each earlier round in `to_review.earlier`, oldest first, empty on a first
review: `round`, `reviewed_commit`, `verdict`, `summary` and `findings` of the review it answered,
null or empty without one, each finding with its `label`, `comments`, each `label` and `text`,
his words, `replies`, the fix's as its report holds them, each naming a label in `to`, and
`fixed_commit`, and `ci_jobs`, each failed job of a round failed CI started, its `label`, `name`
and `lines`, empty otherwise. The labels are `FindingLabels`', the ones the fix's brief gave. The worker writes
them to `review/earlier.json`, and the reviewer's brief says whether this is the card's first
review, that a later one judges the whole change again from the base, a finding that still holds
still blocking, and that each reply is read against the finding or comment its `to` names. Only
blocking findings make it `changes`.

**The owner's comment.** Each read of a project, `ProjectReader.Read`, reads the comments of the
pull request of every card that has one still open, is `reviewing`, `fixing`, `waiting_for_owner`
or `stopped`, and has no run under way, and of a stopped card's issue too, whose comments run it
again, see "Stops", and of a landed card's issue, whose comments send it back, see "Send back" under
"A feature's page"; and takes those by a trusted account of the project, see "Settings", as GitHub
compares logins, whatever the case, that are new: past `comments_read_through`, the id of the
newest of his already taken, and every one of his before any was. No time is compared, so a comment
written during a review is not lost to the fix a worker claims seconds after it. They are taken in
the read's transaction, `OwnerComments.Take`: the card moves to `fixing`, "You commented on its
pull request; a fix runs next", with no round, answering his comments and the card's latest review
if that review is for the card's head, so never one a fix has answered since; a card already
waiting for a round's fix keeps the round and adds them. It is the only comment read as an input: anyone else's, the app's review copies
among them, is neither a trigger nor in the brief. A comment written while a run is under way waits
for the first read that falls between runs; in a review, fix and review loop those gaps last seconds
and reads come once a minute, so it is often taken only once the card waits for him or stops. Nothing
is lost meanwhile. `Take` locks the card's row in a statement of its own before its update checks
for a run, since every claim locks that row and records its run before it commits: under read
committed the update then sees a run a claim committed while it waited, where a check inside the
update alone would read `runs` as they were when it began. Without a linked login nothing is read, and GitHub not answering fails
the read as any other read does.

**Sending back** a Dev flow card from "Needs you":
`POST /devflow/api/projects/{id}/cards/{number}/send-back`, with `{"comment"}`, under the `Api`
policy and the origin check, posts the comment, trimmed and with nothing added, as the owner with
his linked token, never as the app, and asks for the project's read, which it does not wait for and
which takes it as above: on the
card's pull request for a card that waits for him, and on the card's issue for a stopped one, as
"Run again" with a hint, see "Stops", since its issue is there whatever became of its pull request;
and on the card's issue for a card landed in an open feature's branch, which sends it back, see
"Send back" under "A feature's page". In this order: `404` "No such card"; `422` for a comment
missing, empty once trimmed or longer than 10,000 characters; `409` "This card cannot be sent back
now" for a card that neither waits for him with its pull request, nor has stopped, nor has landed in
an open feature; `409` without a usable link; then GitHub is asked to post:
`204` once posted, `409` "GitHub refused the comment" with its reason, and `503` when GitHub did not
answer, after the project is read again.

**The tables**, from `migrations/0018_fix_rounds.sql` and `migrations/0019_owner_comments.sql`:
`runs` gains `kind` `fix`, `from_commit`, required on a fix, `fix_round`, `fix_review_id` and
`owner_comments`; `cards` gains `fix_rounds`, the rounds reviews started, 0 to 3, and what its next
fix answers, `fix_round`, `fix_review_id` and `fix_comments`, set as it moves to `fixing`, and
`comments_read_through`; and `migrations/0093_ci_fix_rounds.sql` adds `fix_ci_failure_id` to both,
the `ci_failures` row a round failed CI started answers, and `cards.fix_ci_wait`, the CI wait it
answers. A card's head, everywhere it is read, is the commit its newest build or
fix that succeeded left.

## The merge check

A card whose pull request was approved is merged by Dev flow into the branch it was built on when
every condition holds, and otherwise waits for the owner with the reason, the successor of the
deterministic merge this repository's old runner made. Why it is built so is "The merge check"
in `docs/devflow-architecture.md`.
It is `MergeCheck`, `MergeChecker`, `MergeRequests`, `AppMerges.MergeCard`, and `CiRerun` with
`CiReruns` for failed CI run again, in `src/DevFlow/Merging/`, and `DecisionStore`, `DecisionText` and `DecisionIssues` in
`src/DevFlow/Decisions/`.

**The decision**, `MergeCheck.Decide(MergeFacts)`, one pure function: no database, no network, no
clock and no language model. Its caller reads, fresh, what it decides on and passes it in, each
code host read as it answered, a failure included: the project's hold, `stopped` or not read within
five minutes, as handing out reads it; its setting, labels and trusted accounts, the owner's linked login among them, and on `sometimes` its three conditions, its review label and its paths; whether any build's or fix's report of the card marked a decision for the owner, read in SQL by the rule `DecisionStore.MarkedFrom` records them by; the card's
record of what was picked, and of what its newest reading in its form was handed; what its newest build or fix that succeeded left, its commit, the
check's exit code and when it came back, which is when it was pushed, or the merge commit a
recheck that passed checked; its latest review in `reviews`; the merges Dev flow made bringing its
base into its branch, from `merges_made`; and as the app the pull request, the statuses and check runs on its head, the open
issues with the pick-up label, the card's edits and its label events, `ICodeHost.LabelEvents`, the pull request's files, `ICodeHost.PullRequestFiles`, on every setting, and whether its head holds its base's tip, `ICodeHost.Holds`, GitHub's `GET /repos/{owner}/{repo}/compare/{tip}...{head}` answering `behind_by` 0, the tip as the base's watch last named it, `JobStore.BaseTipOf`, or the branch's head when the watch has named none. It answers `Merge(commit)`, the pull request's
head, or `Wait(reason, try_again)`, the first that holds deciding:

| Order | What is read | No merge, the card's reason | Tried again |
|---|---|---|---|
| 1 | The project is stopped | "Its project is stopped: nothing merges until you resume it" | no |
| 2 | Its default branch not read for five minutes | "Its project's default branch has not been read lately; Dev flow tries again each minute" | yes |
| 3 | For a card of a feature, its feature's branch not read for five minutes | "Its feature's branch has not been read lately; Dev flow tries again each minute" | yes |
| 4 | The pull request not read | "Dev flow could not read its pull request; it tries again each minute" | yes |
| 5 | It is merged or closed | "Its pull request is no longer open" | no |
| 6 | Its head is not the commit the card's runs left, or a recheck that passed checked | "Its head commit is not one the worker checked" | no |
| 7 | The worker's check did not exit 0 on it | "The worker's check did not pass on its head commit" | no |
| 8 | The pull request goes into another branch than the one its run used, the default branch or its feature's | "Its pull request goes into <base>, not <branch>" | no |
| 9 | The latest review is not for that commit, nor for one it reaches through Dev flow's clean bring ins alone, see "Keeping a card current" | "The reviewer has not approved its head commit" | no |
| 10 | It is, and asks for changes | "The reviewer asked for changes on its head commit" | no |
| 11 | Its head does not hold its base's tip, the default branch's or its feature's as the base's watch last named it, by `ICodeHost.Holds`, unread when it could not be read | "Its branch is behind <base>; Dev flow brings it in", or "Dev flow could not read whether its branch holds <base>; it tries again each minute" | yes |
| 12 | CI not read | "Dev flow could not read CI on its commit; it tries again each minute" | yes |
| 13 | A check run completed with any conclusion but `success`, `skipped` or `neutral`, or a status `failure` or `error`, the first by name | "CI failed: <name>"; or, for a due card, as "Failed CI is run again once" below says: "CI failed on <names>; Dev flow is running its failed jobs again", "CI failed: <name>, again after Dev flow ran its failed jobs again" or "CI failed: <name>; Dev flow could not run it again"; and, when whether it may be run again could not be read, "Dev flow could not read whether its failed CI can be run again; it tries again each minute" | no; yes while its failed jobs run again or that read failed |
| 14 | A check run queued or in progress, or a status pending | "CI is still running on its commit" | yes |
| 15 | Check runs or statuses, but no check run `success` and no status `success`, only skipped or neutral runs | "CI ran nothing on its commit" | no |
| 16 | No check run and no status, less than 30 minutes after the push | "Waiting for CI to report on its commit" | yes |
| 17 | None, 30 minutes or more after it | "CI did not report" | no |
| 18 | The card, its edits or its label events not read | "Dev flow could not read the card; it tries again each minute" | yes |
| 19 | No linked login | "Dev flow does not know your GitHub login: link GitHub on the Projects page" | no |
| 20 | Not open with the pick-up label | "The card is no longer open with the label <label>" | no |
| 21 | Written by a login that is not a trusted account | "The card was written by <login>, who is not a trusted account of this project" | no |
| 22 | No trusted account put the pick-up label on, by its timeline | "The card's pick-up label <label> was added by <login>, who is not a trusted account of this project", naming who put it on last, or "The card's pick-up label <label> was not added by a trusted account of this project" when its timeline does not say | no |
| 23 | It carries the hold label | "The card is held by the label <label>" | no |
| 24 | It does not, but a trusted account put the hold label on and only someone untrusted took it off since | "The card is held by the label <label>, taken off by <login>, who is not a trusted account of this project" | no |
| 25 | A login that is not a trusted account edited it | "The card was edited by <login> since it was picked" | no |
| 26 | Its body or title differ from the record with no newer edit to say who | "The card changed since it was picked, and its history does not say by whom" | no |
| 27 | It has a reading, and its body, by its SHA-256, or its title as read now differ from what its newest reading in its form was handed | "The card changed since it was read, and it was built from what was read" | no |
| 28 | The pull request's files not read, on every setting | "Dev flow could not read the files of its pull request; it tries again each minute" | yes |
| 29 | They are read, and are 3000 or more, GitHub's limit, so they may not be all | "Too many files to check the paths" | no |
| 30 | A file, by its path or a rename's old path, is under `.github/`, its first folder `.github` whatever its case, on every setting, the first such path named | "It changes <path>, which is under .github/: a change there always waits for you" | no |
| 31 | A file, by its path or a rename's old path, is under `.devflow/`, its first folder `.devflow` whatever its case, on every setting, the first such path named | "It changes <path>, which decides how the project is checked: a change there always waits for you" | no |
| 32 | The default branch's `.devflow/project.json`, read as the app through `ICodeHost.DefaultBranchFile`, not read; or not there; or not following its schema, by `ProjectFile.TryRead` | "Dev flow could not read the default branch's .devflow/project.json; it tries again each minute"; "The default branch has no .devflow/project.json to say which paths the check runs"; or "The default branch's .devflow/project.json does not follow its schema: <error>" | yes when not read, otherwise no |
| 33 | A file, by its path or a rename's old path, starts with a prefix that file lists in `check_paths`, whatever its case, on every setting, the first such path named | "It changes <path>, which decides how the project is checked: a change there always waits for you" | no |
| 34 | The setting is `sometimes` with `wait_when_marked` ticked, and the review label counts on the card, by its timeline | "This card is marked for your review" | no |
| 35 | The same, with `wait_when_paths` ticked, and a file, by its path or a rename's old path, matches a listed pattern, the first file and the first pattern named | "It changes <path>, which matches <pattern> on this project's list of paths" | no |
| 36 | The same, with `wait_when_decision` ticked, and any build's or fix's report of the card marked a decision for the owner | "The agent made a decision for you" | no |
| 37 | The setting is anything but `never` or `sometimes` | "This project waits for you on every pull request" | no |

Rows 1 to 17 are what must have passed: the card's head is the one the worker checked and the
reviewer approved, holds its base's tip, and CI passed on it. Rows 18 to 37 are what is the owner's
to judge, and come only after CI, so a card that changes `.github/`, is marked, carries a decision,
or is in a project on `always` has its failed CI run again and said like any other, and comes to
the owner only once its CI has passed or failed for good; why is "The merge check" in
`docs/devflow-architecture.md`. The head on which rows 1 to 17 held, as the check last read them,
whatever a later row said, is kept in `cards.mergeable_commit`, `MergeCheck.Mergeable`; the check
writes it whenever it reads the card, null when any of them did not hold, and leaves it as it was
when the project holds and nothing was read. Merge is offered only on that commit, see "What
waits".

Logins and labels are compared whatever their case, as GitHub's are, and branches exactly, as git's
are. An edit by a trusted account since the card was picked is fine, so is a change to its body or
title their edits explain, but not since it was read: row 27 holds the card to its newest
reading's record, the body SHA-256 and title the reading was handed, since that is what it was
built from, so a trusted edit after the reading, which can only come once the card has started,
since one before reads it again, is the owner's to judge. A card with no reading, built before
reading came, skips row 27. Rows 28 to 33 hold on every setting, before the setting's own rows,
since a change under `.github/` can change the project's CI or what steers the repository, and one
under `.devflow/` or a path the project lists in `check_paths` can change the check that judged the
card, so no setting lets one through; why each is a fixed rule and not a preset or a listed path is
"The merge check" in `docs/devflow-architecture.md`. Rows 32 and 33 read `check_paths` from the
default branch's `project.json`, never the card's own copy, so a card cannot shorten the list for
itself, and a change to the list is under `.devflow/`, row 31, itself. A setup's own pull request,
which writes `.devflow/`, is not a card, and the owner merges it.

A card that row 31 holds was not checked on the default branch's recipe it changes: its check was
a trial of its head, on a worker built from its own `.devflow/`, see "A card that changes
`.devflow/`" under "The worker", and so was the recheck of every clean bring in whose merge still
changes `.devflow/`. So the head the merge check reads, `JobStore.HeadOf`, is one whose own recipe
built and passed the project's check, and its pull request says "Checked on its own recipe"; the
card still waits for the owner, as row 31 says, since the trial shows the recipe builds and its check
passes, not that its change is wanted. Paths in `check_paths` other than `.devflow/` change how a
card is checked, not what a worker is built from, and are checked as before. Rows 22, 24 and 34 read the labels by `LabelActors.Judge`, as picking does,
see "Cards" above: the review label as one that holds back, so it counts while it is on, whoever put
it there, and while a trusted account put it on and only someone untrusted took it off since.
Patterns are matched as "Paths" under "Settings" above has them. Screenshots, whether tests were written and the agent's report are not on the list,
on purpose: the reviewer judges the first two, and the report decides nothing.

**Failed CI is run again once.** When the check's answer for a due card is row 13, CI failed on its
head, `MergeChecker` hands it to `CiReruns.Answer`, which a feature's readiness shares, see
"Reviewing a feature" below; `MergeCheck.Ci` is the feature's as well, and both read what failed
through `MergeCheck.FailedChecks`. Since CI decides before what is the owner's, a card that changes
`.github/` or any other the owner judges reaches it too. What is run again is decided by `CiRerun.Decide`, one
pure function over what was read, the first that holds deciding: nothing failed; the project's
`rerun_failed_ci` off; a re-run recorded for the head already; the installation not granting the
app `actions: write`, `ICodeHost.ActionsGranted`; no GitHub Actions workflow run on the head,
`ICodeHost.WorkflowRuns`, concluded `failure` or `timed_out`, so a status or another app's check
run that failed is never run again; or every one that did past its first attempt, run again by
someone already. Otherwise each such run on attempt 1 is run again, `ICodeHost.RerunFailedJobs`,
its failed jobs and those depending on them, as the app with the `RerunCi` key, see "The GitHub
adapter". Once per head, not per run or per job, so it is bounded, and a
new head, a fix or a bring in, gets its own.

The re-run is recorded in `ci_reruns`, from `migrations/0085_ci_reruns.sql`, before anything is
posted, inserted in its own transaction with `ON CONFLICT (project_id, head_commit) DO NOTHING`,
and only the caller whose insert made the row posts, so two checks at once post one. A row holds
`project_id`, `user_id`, `head_commit`, the `run_ids` run again, the failed `checks`,
`requested_at`, its `outcome` and `decided_at`; it is unique per project and head, guarded by
`user_id` like every scoped table and follows its project. From
`migrations/0086_ci_rerun_owner.sql` it also names whose head it was, `card_number`, the card whose
merge check ran it again, or `feature_number`, the feature whose readiness did, never both, so a
card's page and a feature's page list their own; a head alone does not say, since a card's head
may be Dev flow's bringing in of its base and a feature's a push by the owner. Rows from before it
were given theirs from the runs, merges and pushes on their head, and one none of those finds names
neither and shows on no page. Its `outcome` is `running` until CI on
the head is next decided: `passed` when the card merges or the feature's CI passed there, `failed`
when CI failed there again; and `not_run` at once when GitHub refused any of the runs or did not
answer.

Two checks of the same head can run at once, since the minute's loop and the one after a worker's
result both check what is due, and no lock keeps them apart, since it would be held while GitHub is
asked. Instead, the row is committed before anything is posted, so a check that reads the re-run's
effect on GitHub always finds it, and a check answers by the re-run under way in two orders that
would otherwise call it failed:

- **It reads the workflow runs after the other posted.** Both found no row, and this one reads its
  runs on their second attempt, so `CiRerun.Decide` answers that nothing is to be run again. Then
  the head's row is read once more, and a row found answers as below, not "CI failed: <name>".
- **It read CI as failed before the other posted.** It finds the row `running`, but the failure it
  read may be from before the re-run. So a `running` row is decided `failed` only when the head's
  workflow runs, read after the row was found, show it is over, `CiRerun.RerunFailed`: a run it
  names failed or timed out on an attempt after the first, or every run it names completed on one,
  when what still fails is something it did not run, such as a status. Otherwise the card waits for
  the re-run, saying its failed jobs are running again, and stays due. A read of the runs that
  failed is tried again, as below.

What the card says:

| What holds | The card's reason | Tried again |
|---|---|---|
| Its failed runs were posted, or another check of the head posted them, or their re-run is not over as its workflow runs show | "CI failed on <names>; Dev flow is running its failed jobs again", every name that failed | yes, and "CI is still running on its commit" follows as row 14 |
| CI failed again on the head after its re-run, which its workflow runs show is over | "CI failed: <name>, again after Dev flow ran its failed jobs again" | no |
| GitHub refused a re-run or did not answer it | "CI failed: <name>; Dev flow could not run it again" | no |
| Whether Actions is granted, or the head's workflow runs, could not be read | "Dev flow could not read whether its failed CI can be run again; it tries again each minute" | yes |
| CI failed for good, as a row not tried again says, and a failed job's log could not be read, for less than 10 minutes since the first try | "Dev flow is reading why CI failed; it tries again each minute" | yes |
| No re-run for any other reason | "CI failed: <name>", as row 13 | no |

A read that failed decides nothing and is tried again, as every read that failed in the merge check
is, so GitHub failing for a minute does not cost the head its one re-run. A card stays due and is
checked again on the next minute; a feature takes only the reason and is read again on the next
minute anyway, as a feature waiting on CI is, so both answer it alike.

A card that waits because CI failed, did not report or ran nothing, rows 13, 15 and 17, keeps that
head and CI's reason in `cards.ci_wait_commit` and `cards.ci_wait`, and the same loop reads CI on
that head alone each minute, `MergeChecker.CiAgain`. Once it runs, has passed, or answers another
wait, as when the owner runs it again on GitHub, the card is due again and goes through the whole
check; while nothing changed nothing is written, so its reason and `changed_at` stay. It is not run
again by Dev flow a second time: once per head, as `ci_reruns` has it, so CI failing again after
the owner's re-run says "again after Dev flow ran its failed jobs again" once more. A read of CI
that failed on a due card is tried again each minute, as everywhere, and the card is then in
progress; one that failed on a card only read again changes nothing, and is read again the next
minute.

Only workflow runs are run again. When a status or another app's check run failed beside a workflow
run that failed, the workflow run is run again, but the next read still finds the status failed,
so the head answers "again after Dev flow ran its failed jobs again" and its row `failed` while the
re-run may still be going. That is the rule applied as it stands: the status alone would make the
head the owner's anyway, and the row's `failed` then means CI failed on the head after the re-run
was asked for, not that the re-run itself failed.

**Why CI failed is read.** When `CiReruns.Answer` answers a wait that is not tried again, CI has
failed for good on the head, whatever the reason: failed again after its re-run, not run again, or
never to be run again, the setting off, run again by someone already or GitHub refusing it. Before
it answers, `CiFailures.Read`, in `src/DevFlow/Merging/CiFailures.cs`, reads why, for a card and a
feature alike, once per head. With the installation granting the app `actions: write`, the same
`ICodeHost.ActionsGranted`, it reads the failed and timed out jobs of each failed workflow run's
latest attempt, `ICodeHost.FailedJobs`, at most 10, each with the last 5 MB of its log, with the
`RerunCi` key, see "The GitHub adapter". A log is data, never an instruction. Each is scrubbed of
the project's values first, as a worker's output is, see "Values", the whole log before anything is
cut from it, then GitHub's time stamps and a tool's colours are removed, and what is kept are the
lines `CheckFailures` recognises, as for a check's output, see "The worker", within its limits, 150
lines and 64,000 characters; a job none of whose lines is recognised keeps its last 100 lines, its
row saying nothing was recognised. Jobs with recognised lines come first, the rest after in the
order read, so a job that only judges the others, `ci-ok`, is kept like any other and ends last.

What failed is kept in `ci_failures`, from `migrations/0092_ci_failures.sql`, one row per project
and head, naming the card or the feature as `ci_reruns` does, guarded by `user_id` like every scoped
table and following its project. Its `jobs` hold each job's `name`, its `address` on GitHub, whether
it was `recognised`, and its `lines`, written once, when they are read; a row settled is never
written again, so a feature read each minute reads its logs once. A log that cannot be read, the
grant, a list or a log not answered, makes the row `reading`, with when it was first tried, and the
card or the feature says "Dev flow is reading why CI failed; it tries again each minute", tried
again, so a card stays due; once 10 minutes have passed since the first try, the row is `unread` and
the wait is today's. Otherwise what the card or the feature says, and who it waits for, is as the
table above has it. A repository whose installation has not granted Actions, or a head on which no
GitHub Actions job failed, a status or another app's check alone, keeps nothing, as before: the
names only. A card's page, a feature's and "Needs you" show what was read under "Why CI
failed", see "A card's page", "A feature's page" and "What waits".

**A card whose CI failed goes back to its developer.** Right after `CiReruns.Answer` answers a due
card's failed CI with a wait not tried again, the merge check, `Fixing/CiFixes.cs`, gives the card a
fix round when CI failed for good on its approved head, row 13's wait, and at least one job's log was
read, a `ci_failures` row `read` with jobs: only when every check that failed is a GitHub Actions
job, no status `failure` or `error` and no other app's check, whose logs Dev flow does not read, and
only when no fix has answered that row yet. The round is one of `fix_rounds_card`, as a review's
and a recheck's are, "Fixing" says how it runs: the card moves to `fixing`, "Round <n> of <m>: CI
failed; a fix runs next", not due, its round counted, answering the row, `cards.fix_ci_failure_id`,
with row 13's reason kept in `cards.fix_ci_wait`. With every round used, or a project that gives
none, the card waits for the owner, "CI failed: <name>; the fix rounds are used up", never stopped,
as any CI wait: the jobs and their lines on its page are why. A status or another app's check that
failed, logs that could not be read, the app not granted Actions, a head no GitHub Actions job failed
on, and a card waiting for the owner for another reason start no round and wait as the table above
says; a feature's own pull request gets its round from its readiness, see "A round failed CI
starts" under "Fixing a feature". Nothing merges on the agent's word: a fix that changed
nothing has the card wait on CI at that head again, `ci_wait_commit` and `ci_wait`, read each minute
as above, and the review already approves that commit, so it merges once CI has passed there, and
never sooner; CI failing again at that head is not handed to an agent again, the row being
answered, and waits with "CI failed: <name>" or its re-run's line.

Only a card due for the check is run again: one that waits for the owner and is read only because
its base moved keeps his wait. `rerun_failed_ci` is on for every project by default, outside every
preset, as `agents_change_ci` is, and read with the run settings, `RunSettings.RerunFailedCi`;
the settings page shows and saves it as "Run failed CI again once", see "Settings" under
"Projects".

**A card of a feature** is checked by the same function, `MergeFacts.Feature` carrying its feature,
with the feature's branch as its base: its run's base, row 8, and its branch's watch, row 3, read as
`WatchStore.FeatureWatchedSql` reads it for handing out. Its rows 18 to 26 read it through its
parent, since a feature's cards carry no label of their own: as the app, the parent's sub-issues,
`ICodeHost.SubIssues`, its edits and its label events, beside the card's, any of them unread being
row 18. In place of row 20, the parent is open with the pick-up label, "Its feature, #<parent>, is no longer open with the label <label>"; then picked,
"Its feature, #<parent>, is not picked" otherwise; then held to rows 21 to 26 against its own record
in `features`, "Its feature, #<parent>, was written by <login>, who is not a trusted account of this project",
"The pick-up label <label> on its feature, #<parent>, was added by <login>, who is not a trusted account of this project", "Its feature, #<parent>,
is held by the label <label>", "Its feature, #<parent>, is held by the label <label>, taken off by <login>, who is not a trusted
account of this project", "Its feature, #<parent>, was edited by <login> since it was picked"
and "Its feature, #<parent>, changed since it was picked, and its history does not say by whom";
then the card is an open sub-issue of it in the project's repository, "The card is no longer an open
sub-issue of its feature, #<parent>"; then the card itself, rows 21 and 23 to 27, as a card on its
own, row 22 left out since it carries no pick-up label. None
of these is tried again. Rows 28 to 33 hold for a card of a feature as for one on its own, into
its feature's branch as into the default branch, the check paths still the default branch's. Row 34 reads the parent first, "Its feature, #<parent>, is marked for your
review", so the review label on a feature's parent marks every card of it, and then the card's own
label. With `never` it merges into the feature's branch, with `sometimes` it does unless a ticked
condition holds, and with `always` it waits on "Needs you" with its feature's branch as its
`base`, and the owner merges it from there into that branch. The setting governs a card's pull
request into its feature's branch only: the owner always merges a feature into the default branch
himself, whatever it is.

**A card of a feature that landed.** A card of a feature is `done` when its pull request merged into
the feature's branch, whoever merged it, the check, the owner from the page or anyone on GitHub, which
the read then finds. `LandedCards.TellPending(project, user)` then tells each such card's issue, as
the app with a `Post` key: it reads the pull request, and one merged into the feature's branch gets
one comment,

```text
Built and merged into the feature's branch `<branch>` in #<pull request>. It reaches `<default>` with its feature, #<parent>.
```

`<default>` the default branch as its watch names it, and the issue is then closed as completed with
`ICodeHost.SetIssueState`, `PATCH /repos/{owner}/{repo}/issues/{number}` with `state` and
`state_reason`, which also opens an issue again for the later slices that send a card back. The
app's own comments on the issue are read first, so a comment whose answer was lost is not posted
twice. Told, the card's `landing_told_for` is its pull request's number. One merged into another
branch is marked told and left as it is, since the comment would not be true of it. It runs where
the decisions' issues open, after a merge the result route asked for, in `MergeRequestLoop`, on each
project's minute, in `OpeningLoop`, and in the fake worker after a review; what GitHub did not answer
for is tried again the next minute. A card on its own is closed by its pull request's `Closes` line,
and is never told.

**When it runs.** `MergeChecker.CheckPending(project, user)` checks every card of the project that
is `waiting_for_owner` with `merge_check_due`, which a review that approves sets, as the card
moves there with "Approved; Dev flow checks whether it may merge it", and a recheck that passed
sets again, with the same line. It runs right after a
worker's result is recorded, without the worker waiting for it: the result route asks
`MergeRequests`, whose loop, `MergeRequestLoop`, runs the check and then opens the decisions'
issues; and on each project's minute, in `OpeningLoop`. With `DEVFLOW_POLL_SECONDS=0` neither runs,
and a request is dropped, so the service's own tests run it themselves; the fake worker runs it,
and opens the decisions' issues, before it answers a review. A project that holds is decided without
asking GitHub anything. A wait records the reason on the card, its `changed_at` moving only when the
reason does; one that is tried again keeps the card due, and one that is not clears it, so the
card is the owner's from then on, on "Needs you" with its reason, where he can merge it as
his own merge or send it back. A card waiting for the owner is Dev flow's turn, not his, while its merge check is due, its recheck
is to come, runs or waits for a trial, a run of it is under way, or its conflict is an agent's,
`CardMergeOffers.DevFlowsTurnSql`: it is then in none of the lists and counts that say something
needs him, and is in progress on the board and in its project's summary with its reason as the
line. Its state stays `waiting_for_owner`, so his comment on it is read and sends it back as ever.
Merge is offered, `CardMergeOffers.OfferedSql`, only for a card that waits for him with its pull
request, is not Dev flow's, has a `mergeable_commit`, and whose project is not stopped; the waiting
list's `can_merge`, the board's `merge` and the merge route read that one rule, as
`FeatureMergeOffers` is a feature's. Nothing in Dev flow merges past it, no confirmation and no
setting: the owner can merge on GitHub, as he can a feature, so a project with no CI at all merges no
card from Dev flow. Resuming a stopped project makes its waiting cards with a pull request due again,
but those Dev flow has already, `CardMergeOffers.CheckAgainSql`, so a card that met the stop gets
its Merge back. One card's failure is logged and never stops the next.

**Keeping a card current.** Row 11 comes after the review's rows and before CI, the card's own
rows and the setting's, so a card whose head was checked and approved but lacks its base's tip, the default
branch's for a card on its own or its feature's branch's for a card of a feature, is never merged
and is brought up to date whatever the setting decides after, in `MergeChecker.BringIn.cs`. Under
the project's lock, while the project neither holds nor is unwatched, the base's watch still names
the tip the check compared and was read lately, and the card still waits with the same pull request
and head and no run of it under way, the base branch is brought into the card's branch as the app
with a `Merge` key, `ICodeHost.BringIn`, GitHub's `POST /repos/{owner}/{repo}/merges`, "Bring
<base> into <branch>", as a feature's end brings the default branch in, or with a `MergeCi` key
when the base changed `.github/workflows/` since the card's head parted from it, and without the
app's Workflows grant not at all, see "The key a bring in is asked with" under "The end of a
feature". The merge commit is written
to `merges_made` with the card's branch, no pull request number, and the head it merged into as
`parent_commit`, before the lock is let go. A bring in that merged, conflicted or could not be made
takes the card's `mergeable_commit` and its CI wait, since what passed is no longer its head, so
its Merge comes back only once the merge commit's recheck and CI have passed. Its head, the merge, is a commit no worker checked, so
the card waits for a recheck, no longer due, "Dev flow brought <base> into its branch; a worker
checks it again": a worker runs the project's check on the merge commit, without an agent, see "A
recheck" under "Jobs". One that passed makes the merge commit the checked head and the card due
again, and the reviewer's approval carries over, row 9: a review counts for the head when it is for
that commit, or when the head's merges in `merges_made` with no pull request and a `parent_commit`,
followed back by their first parents, reach the commit it is for, `MergeCheck.Covers`, the walk
`FeatureReady.Covering` makes for a feature. A clean merge leaves the card's own change as the
reviewer read it, and what the merge could break comes from the combination, which the recheck
judged. Two bring ins, each rechecked, carry it as one does. A conflict's resolution is an agent's
push, never in `merges_made`, so a head an agent's conflict run left is covered by no earlier review
and waits for one, which the card's review job gives, as it moves to `reviewing`. One that failed
gives the card a fix round with the check's output.
The merge is where its branch is, so the commit a card's branch is at, `JobStore.BranchHeadOf`,
which a fix starts from and a failure in the card is judged against, is that merge whenever it was
made after the card's newest run that pushed ended: a card the owner sends back from that wait gets
a fix the worker can start. Its checked head, `JobStore.HeadOf`, stays the one the worker checked,
so the owner's own merge from the page names that commit and is refused as changed since shown,
never merged unseen, until a passed recheck of the merge makes it the checked head.
Nothing to bring in leaves it as it was; a conflict, `409`, is an agent's, see "A conflict" under
"The end of a feature", "<base> conflicts with its branch; an agent resolves it"; a refusal waits
for the owner, "GitHub refused to bring <base> into its branch, with <status>"; no answer is tried
again the next minute. A refusal, and a conflict the agent could not resolve, are not tried again
until the base's watch names another tip, `bring_in_failed_at`. A card waiting for the owner, no
longer due, is read again whenever its base's watch names a tip it was not checked against,
`base_checked_at`, while no job runs on it and no conflict of it is being resolved; such a read
only brings it up to date, never merges it, and keeps its reason, so what the owner is asked to
merge is never a stale branch. A conflict waiting for an agent that a build, fix or review of the
card overtakes, the owner having sent it back first, is no agent's any more once that run ends,
`resolving_at` cleared, so the card's next approval is checked against its base afresh. Under the project's lock, the merge itself is held to the same tip,
"Its base moved as it was merged; Dev flow reads it again", tried again, so two cards checked in
one minute never both merge against a tip neither holds.

**Merging.** `AppMerges.MergeCard(user, project, card, number, commit)`: under the project's row
lock, the one the watch judges under, it reads again that the project is neither stopped nor
unwatched, that the setting is still the one the check decided on, `never`, or `sometimes` with the
same three conditions, review label and paths, and that the card is still `waiting_for_owner`, due,
with this pull request, holding its row; then merges as the app with a `Merge` key, a merge commit
with `sha` the approved commit; and, when GitHub merged, writes the merge commit to `merges_made`,
records the card `done` and records its decisions for the owner, all in that one transaction. A
merge whose answer named no merge commit is still `done`, and the watch stops the project when it
finds a merge by the app it has no record of. What GitHub answered otherwise is the card's reason:
a moved head, "Its pull request's head moved as it was merged; Dev flow reads it again", tried
again, when the head is a commit the worker never checked and the card is the owner's; not
mergeable, "GitHub would not merge it as it is", and refused, "GitHub refused to merge it", the
owner's; no answer, "GitHub did not answer the merge; Dev flow tries again each minute", and no
key, "Dev flow could not get a key to merge with; it tries again each minute", tried again. A
merge whose answer was lost is found merged by the next read, which records the card `done`.

**The setting.** With `waits_for_owner` `always`, an approved card waits on "Needs you"
with "This project waits for you on every pull request", and the owner merges it from there as
himself, through `POST /devflow/api/projects/{id}/cards/{number}/merge`, see "Acting from the
page". With `sometimes`, one waits there the same way with the reason of the condition that held,
rows 34 to 36, and none of them is tried again: a label taken off or a
setting changed later does not release it, which only his merge or his sending it back does. The setting is read fresh each
time, so a change applies at the next check.

**A decision for the owner.** When the check merges a card on its own, with `never`, or with
`sometimes` and `wait_when_decision` not ticked, `DecisionStore.Record` records in the
merge's transaction each decision marked `for_owner` in the reports of the card's builds and fixes
that succeeded, once each by what was chosen, whatever its case, the newest run's words winning, in
the order they first appeared; with the reviewer's `for_owner` view on it from the review that
approved the merged commit, matched by the decision's name, and the project's attention label.
Every run's, since a fix's report need not repeat what the build decided. Read in SQL from the
reports as stored, so the merge's code names no type of the agent's. `DecisionIssues.OpenPending`
then opens one issue for each as the app with a `Post` key, on the minute and right after the
merge: titled "Decision in #<pull request>: <heading>", its question, kept in
`decision_issues.question` by `migrations/0095_decision_question.sql`, or what was chosen for one
without, made one line and cut to 80 characters, labelled with the attention label, its body

```text
Dev flow merged #<pull request> for card #<card>. The agent made this decision and marked it for you.

**<question>**, when it has one

- **Chosen.** <chosen>
- **Alternative.** <alternative>
- **Why.** <why>
- **The reviewer's view.** <view, or "The reviewer gave none.">

The card: <the card's address>
The merged pull request: <the pull request's address>

Whether it stands is yours to judge. A fix is a new card. Close this issue once you have looked; Dev flow lists it on Needs you until then.

Opened by Dev flow for decision <id>.
```

every text of the agent's and the reviewer's made data as the pull request body makes the
report's, so it closes no issue and notifies nobody. Before opening, the app's own open issues
with the label are looked at for one whose body names the decision's id, so an answer that was lost
never opens a second. With `always`, or `sometimes` and `wait_when_decision` ticked, the card does
not merge, so no issue is opened: the decision is on the card's item, which waits for him. A card
of a feature opens no issue, whatever the setting: its
decisions stay in its reports, and the feature's page shows them with an answer.

**On "Needs you"**, `GET /devflow/api/waiting`'s `decisions` are the open ones, by project,
oldest first: `id`, `project_id`, `project_name`, `owner`, `card_number`, `card_title`, `card_url`,
`pull_request_number`, `pull_request_url`, `issue_number`, `issue_url`, `chosen`, `alternative`
and `why`, null when the agent wrote nothing, `reviewer_view`, null when the reviewer gave none,
and `opened_at`. They count in the list's `count`, the display data's `waiting` and
`GET /devflow/api/attention`. Each read of the project lists the open issues with each label its
open decision issues were opened with, only when it has one, and closes those no longer listed, so
one leaves the list once the owner closes it on GitHub, or takes its label off; a list GitHub did
not answer closes nothing that minute and fails nothing else of the read.

**Answering one without opening GitHub**, `POST /devflow/api/decisions/{id}/answer`,
`answerDecisionIssue` in `Acting/ActionEndpoints.cs`, by the `id` the list gives, with
`{"comment"}`, does what the owner does by hand: it posts his comment, trimmed and with nothing
added, or "Looked at it: the decision stands." when he gave none, on the decision's issue, then
closes the issue, both as his linked GitHub account and never as the app, so GitHub stays the
record and Dev flow keeps no answer of its own. Once GitHub has closed it the row is closed too,
`DecisionStore.Answered`, so the decision leaves the list at once rather than on the next read. A
fix is still a new card: answering sends nothing back. In order: `404` for a decision the caller
does not have or whose issue is not opened; `422` for a comment over 10,000 characters; `409`
"This decision is answered" when its issue is closed, as the last read or an earlier answer left
it, so a second answer posts no second comment; `409` when GitHub is not linked or the link has
expired; then GitHub is asked, `409` when it refuses the comment or the close, saying the comment
was posted in the second case, and `503` when it did not answer, after the project is read again.
It is at `everything`, so `devflow_answer` reaches it, see "Agents".

**The tables**, from `migrations/0022_merge_check.sql`, `migrations/0023_decision_issues.sql` and
`migrations/0026_landed_cards.sql`: `cards` gains `merge_check_due`, and `landing_told_for`, the pull
request whose landing in its feature's branch its issue was told of, null until then, and from
`migrations/0076_card_conflicts.sql` `base_checked_at`, `bring_in_failed_at` and `resolving_at`,
each a commit of its base, see "Keeping a card current" above; from `migrations/0091_card_mergeable_commit.sql`
`mergeable_commit`, the head everything that must pass held on, and `ci_wait_commit` with `ci_wait`,
the head and CI's reason a card waits on because CI failed, did not report or ran nothing, each
null otherwise and cleared by a trigger, `cards_merge_facts`, whenever the card leaves
`waiting_for_owner` or its pull request changes; that migration made every card waiting with a pull
request due again, but those whose conflict is an agent's, with a run under way, or waiting for a
recheck; and `decision_issues`, one row per decision: `id`, `project_id`,
`user_id`, `card_number`, `card_title`, `card_url`, `pull_request_number`, `pull_request_url`,
`position`, its place among the card's, unique per pull request, `chosen`, `alternative`, `why`,
`question`, from `migrations/0095_decision_question.sql`, null for one recorded before decisions
had one, `reviewer_view`, `label`, `recorded_at`, then `issue_number`, `issue_url` and `opened_at`, all
three or none, and `closed_at`, with row level security as every table.

## The end of a feature

When every card of a feature is done, Dev flow brings the default branch into the feature's branch
and opens the feature's pull request to the default branch; while the feature waits for the owner,
each change on the default branch is brought in again, and a card added to it sends it back to
building. Why it is built so is "The end of a feature" in `docs/devflow-architecture.md`. It is
`FeatureEnd`, the decision, `FeatureEnds`, the writes, and `FeatureText`, the body, in
`src/DevFlow/Features/`, and `BringIn` and `EditPullRequestBody` in `ICodeHost`; a conflict is a job,
see "A conflict" below.

**When.** `FeatureEnd.Advance`, in every read of the project, inside its transaction, and again at
the start of the end's minute, from what Dev flow stored and nothing else. For each feature whose
branch is made, by its cards in its order, the owner's steps, `owner_step`, left out: an open step
of his never holds a feature back, nor its review or its readiness below, and its pull request
lists only the cards built for it:

- a feature `building` whose cards are all `done` moves to `bringing_in`;
- one `waiting_for_owner` or `ready` whose cards are all `done` moves to `bringing_in` when the
  default branch's commit, `last_commit` of its watch, is known and is neither `brought_in_commit`,
  the one last brought in, nor `bring_in_failed_at`, the one bringing in last failed at;
- one `building`, `waiting_for_owner` or `ready` with a card not `done` is `building`, its reason
  "Its end waits for #<n>, which is stopped", "is held", "waits for you" or "is ignored", for the
  first card in that state, and none otherwise;
- one `reviewing` with a card not `done`, a card added at its end, is `building` too, as above,
  and its review, when one runs, is kept and judged again at the new head;
- one `resolving`, `fixing` or `bringing_in`, and one `reviewing` whose cards are all `done`, is
  left as it is, and is brought in once it waits for the owner again.

**Bringing in**, on the minute of the opening loop, `OpeningLoop`, after the landed cards are told,
and right after each fake worker review: for each feature `bringing_in`, under the project's lock,
`BranchWatch.Lock`, while the project is not stopped, its default branch was read in the last five
minutes, the feature's branch too, and the feature is still `bringing_in`, the app, with a `Merge`
key, asks `POST /repos/{owner}/{repo}/merges` with `base` the feature's branch, `head` the default
branch and `commit_message` "Bring <default> into <feature branch>". The lock is held while GitHub
answers. A feature already brought in at the default branch's commit asks nothing.

**The key a bring in is asked with**, a feature's here and a card's in "The merge check" alike,
`BringInKeys.For`. GitHub refuses a write that carries a change to `.github/workflows/` unless its
key has `workflows: write`, and a bring in carries whatever the base changed. So, under the same
lock and before any key is made, Dev flow reads the files the base changed since the two parted,
`ICodeHost.ChangedFiles` from the branch's head to the base's tip, GitHub's compare
`<head>...<tip>`, each as its watch named it, or as the branch is now for a watch that has named
none, a workflow moved out of the folder counted by its old path. With none under
`.github/workflows/`, in any case of the folders, it is asked with a `Merge` key, as always. With one, it is asked with a `MergeCi` key, `contents: write` and
`workflows: write`, when the project's installation has granted the app Workflows, read as the
settings read `ci_grant` and kept five minutes; without the grant nothing is asked, and the feature
or card waits for the owner with "<base> changed CI since this card started. Grant the app
Workflows on GitHub to bring it in.", not tried again until the base moves, as a refusal is. A
compare listing 300 files, the most GitHub lists, may not name them all, so it is asked with
`MergeCi` when the grant is there and with `Merge` otherwise, which GitHub refuses if the base did
change a workflow. A compare or a grant GitHub did not answer asks nothing, and the next minute reads
them again. "Agents may change CI" is not read: GitHub makes the merge with no agent, so a clean
bring in is the base's changes by construction and adds no change of an agent's.
`KeepingCurrentTests.ABringInCarryingWorkflowsAsksForThem` and
`ABringInCarryingWorkflowsWithoutTheGrantWaits` hold both, for a feature and a card.

| GitHub answers | Dev flow |
|---|---|
| `201`, the merge commit | written to `merges_made` with the feature's branch and `number` null, in the same transaction; `brought_in_commit` is the answer's second parent, the default branch's commit merged, or its watch's commit when the answer names none; then the pull request |
| `204`, nothing to bring in | `brought_in_commit` is the watch's commit when it has one; then the pull request |
| `409`, a conflict | `resolving`, "<default> conflicts with the feature's branch; an agent resolves it", for a conflict job, see "A conflict" below |
| any other status | `waiting_for_owner`, "GitHub refused to bring <default> into the feature's branch, with <status>", the same way |
| no answer | left `bringing_in`, tried again on the next minute |

The watch takes a push on a feature's branch that left it at a commit in `merges_made` for that
branch as fine, since GitHub lists a merge through this endpoint as a push by the app, see "Watching
branches".

**The feature's pull request**, once the default branch is in: the app's own open pull request from
the feature's branch into the default branch is the feature's, or, while the feature has none
recorded, one is opened as the app with a `Post` key, not a draft, titled with the parent's title as
picked, with the body

```text
Feature #<parent>.

## Cards

- #<card> <title>, landed in #<pull request>

Closes #<parent>

Built by Dev flow for the feature #<parent>.
```

each card in the feature's order, its title as picked, ", landed in #<n>" left out when it has no
pull request recorded, and every title made data as a card's report is in its body, see "The pull
request Dev flow opens", so none adds a heading, hides what follows or closes an issue. A body that
differs from it is replaced, `PATCH /repos/{owner}/{repo}/pulls/{number}` as the app with a `Post`
key, so a card added later is listed once the end runs again. A refusal to open is looked at again
for one opened meanwhile, as a card's is. Then `pull_request_number` and `pull_request_url` are
recorded, and the feature is `reviewing`, for its review of the whole feature, see "Reviewing a
feature"; the owner merges it on GitHub. A pull request recorded that is no longer
open is not opened again: what follows a feature's pull request closed is "Merging a feature into
main" and "Sending a card back". Nothing is held while GitHub answers for the pull request, and a
minute it did not answer for leaves the feature `bringing_in`, already brought in, for the next.

**A card added** to a feature at its end is picked on the next read, as every sub-issue is; the
feature moves to `building`, its pull request stays open, and its end runs again once that card is
done, adding the card to the body.

**A conflict** is resolved by an agent, in a job of its own on one of the project's workers, a run
for the feature rather than for a card. It is `JobStore.ClaimConflict`, `Dispatcher` and
`RunStore.JudgeConflict` in `src/DevFlow/Jobs/`, `Briefs/conflict.md`, and the worker's side in
"The worker".

- **Handed out** after reviews and fixes and before builds, see "Jobs", for a feature
  `resolving` whose branch is made, with no run of its own under way, and whose branch's watch has
  read it in the last five minutes and since the feature began resolving, so the commit the watch
  last named holds the card merged there just before. The job starts from that commit, the feature
  branch's head, `from_commit` on the run, and brings in the default branch's as its watch last named
  it, `default_commit`. Before the feature is taken, the files in conflict are read as the app,
  `ChangedFiles` both ways between the two commits, and those both sides changed are listed in the
  brief, sorted: GitHub cannot say which files conflict without merging, so these are where the
  conflicts are, and the agent's `git merge` names them exactly. The feature is then taken only at
  those two commits, with `FOR UPDATE SKIP LOCKED`, as a card is. A code host that does not answer
  is no work now. The job's `card` is the feature's parent, its `branch` the feature's branch, its
  `base` the default branch, its key a `Push` key, its check the project's, and its `to_resolve`
  the two commits.
- **The brief**, `src/DevFlow/Briefs/conflict.md`, the same for every project, filled by
  `Brief.Conflict`: bring the default branch in with `git merge origin/<default>`, never a rebase,
  and resolve each conflict so both sides' intent holds, the feature's work and what landed on the
  default branch; change nothing that is not in conflict; commit the merge, run the check and fix
  what the resolution broke in the merge commit itself; exactly one new commit, which the worker
  checks; never push or touch the code host; decide and record each choice, `for_owner` where one
  side gives way, never ask, and report `stopped` when it cannot be resolved; the parent as picked,
  each done card's handover note and the files in conflict, under "What is information", each
  fenced; and the report in its usual form, `replies` empty.
- **Its result**, judged in this order, moves the feature only while it is `resolving`:

  | What came back | The run's `result` | The feature |
  |---|---|---|
  | A failure outside the job | `failed_outside_card` | Stays `resolving`, handed out again after the project's wait, see "Stops", nothing counted |
  | A failure in the job | `failed_in_card` | `waiting_for_owner`, "Dev flow could not resolve the conflict with <default>: The run failed: <reason>" |
  | A report out of its form, one that stopped, no check, a check that failed | as a build's | `waiting_for_owner`, "Dev flow could not resolve the conflict with <default>: <the run's reason>" |
  | A success that names no commit, or the one it was handed | `failed_in_card` | `waiting_for_owner`, "…: No merge commit was pushed" |
  | Anything else | `succeeded` | `bringing_in`, `brought_in_commit` the run's `default_commit`, `bring_in_failed_at` null |

  Waiting for the owner, `bring_in_failed_at` is the run's `default_commit`, so bringing in is not
  tried again until the default branch moves: there are no rounds for a conflict. Once it moves, a
  read brings it in again, and a conflict then is a new job. A success goes on as after a clean
  merge: the end's minute finds it brought in at the default branch's commit and opens or updates
  the feature's pull request, or brings in again when the default branch has moved meanwhile. A run
  found lost leaves the feature `resolving`, and the project waits, as for a card's.
- **Its push is Dev flow's own.** The worker pushes the merge to the feature's branch with the job's
  key, while its run is under way, so the watch keeps it in `pushes_awaited`; its result writes the
  commit to `pushes_made`, in the same transaction, and the watch finds it fine, as "Watching
  branches" has it for every job on a feature's branch.
- **The remerge diff** is kept on the run, `remerge_diff`, as text, cut beyond 1 MiB with a line
  saying so, and it is data. The review of the whole feature hands it to the reviewer, see
  "Reviewing a feature".

**A card's conflict** with its base, the default branch or its feature's branch, found when the
merge check brings the base in, see "Keeping a card current" under "The merge check", is resolved
by the same job, a conflict run for the card, named by `card_number`, since
`migrations/0076_card_conflicts.sql` lets a conflict run name a card or a feature. The card stays
`waiting_for_owner`, not due, with `resolving_at` the tip it conflicted at, and is handed out among
the conflicts, a feature's first, by `JobStore.CardResolvable`: with its pull request, no run of it
under way, and for a card of a feature its feature's branch watched. The job starts from the card's
head, `from_commit`, and brings in its base's newest tip as its watch names it, `default_commit`; it
is taken only at those two commits, after the files both sides changed are read, as a feature's.
Its `card` is the card, its `branch` the card's branch, its `base` the card's base, and its brief
`src/DevFlow/Briefs/card-conflict.md`, filled by `Brief.CardConflict`, the feature's brief in a
card's words, with the card as picked and, for a card of a feature, its parent, each fenced. Its
result is judged by `RunStore.JudgeConflict`, as a feature's, and moves the card only while it is
still resolving: a success sends it to `reviewing`, "Its pull request is open; the reviewer reads it next", its head the merge, which
the review then reviews with the conflict run's report and check, and which the merge check reads
as the head the worker checked; a failure in the job, a report out of form, a check that failed or
no merge commit leaves it waiting for the owner, "Dev flow could not resolve the conflict with
<base>: <the run's reason>", with `bring_in_failed_at` the tip, so it is not tried again until the
base moves; a failure outside it, or a run found lost, leaves it resolving, handed out again. A run
the owner stopped leaves it waiting for him, "Stopped by you", not tried again until the base
moves. The merge it pushes is on the card's branch, which no watch reads, so no `pushes_made` is
written for it, as for a build's push.

**The columns**, from `migrations/0029_feature_end.sql`: `merges_made.number` is null for a merge
that merged no pull request, and `features` gains `bring_in_failed_at`, the default branch's commit
at which bringing in last met a conflict or a refusal, null otherwise. `brought_in_commit`,
`pull_request_number` and `pull_request_url` are 0024's and 0027's, set here.

**In the fake**, bringing in is a merge commit in the repository's git repository, with the base's
tree and the base's and head's commits as its parents, recorded as the app's write `branch_merge`
and listed on the base as a push by the app; nothing to bring in when the base holds the head
already; a conflict for a base the repository's `conflicts` lists; `404` for a base or head its git
repository does not have. Editing a body is recorded as `pull_request_edited`. The fake worker
answers a conflict job with a merge commit on the feature's branch, the feature's head and the
default branch's commit its parents, with the feature's tree, listed on the branch as a push by the
app, when the prepared result succeeded with a passing check, and with the prepared
`remerge_diff`; with anything else it pushes nothing, as a worker does. See "The fake".

## Reviewing a feature

Once a feature's pull request is open, a fresh reviewer agent on one of the project's workers
reviews the whole feature at its head, seeing only the feature's own changes and, apart, what an
agent chose where a conflict was resolved. The verdict is kept by Dev flow for that commit, shown
on the feature's page and on "Needs you", and posted on the feature's pull request for
people to read. The feature is ready for the owner when the latest review approves its head and CI
passed there. Why it is built so is "Reviewing a feature" in `docs/devflow-architecture.md`. It
is `FeatureReady`, the decision, and `FeatureReadiness`, its minute, in `src/DevFlow/Features/`;
`ClaimFeatureReview` in `JobStore` and `JudgeFeatureReview` in `RunStore`; `Brief.FeatureReviewer`
and `Briefs/feature-reviewer.md`; `FeatureReviewStore`, `ReviewText.FeatureComment` and
`ReviewPoster` in `src/DevFlow/Reviews/`; `MergeCheck.Ci`, the CI rule it shares with a card's
merge; and the worker's `ReviewJob`, which runs a card's review and a feature's.

**When.** `FeatureReadiness.DecidePending`, on the minute of the opening loop, right after the end
of each feature, see "The end of a feature", and after each fake worker run. It looks at each
feature `reviewing`, `waiting_for_owner` or `ready` with its pull request recorded, the default
branch brought in, `bring_in_failed_at` null, every card `done`, no run of its own under way, and
its branch's watch read in the last five minutes and since Dev flow's last merge or push on the
branch, `merges_made.merged_at` and `pushes_made.recorded_at`, so the commit the watch names, its
`last_commit`, is the feature's head with what Dev flow put there. Opening or keeping the pull
request moves the feature to `reviewing`, with no reason, for it to decide. For each, by
`FeatureReady.Decide`, from what Dev flow stored, in this order:

- **No review covers the head**: `reviewing`, "To be reviewed as a whole", with `review_commit`
  the head, and its review is a job, below; unless its review failed in the job at that commit,
  `review_failed_at`, when it stays waiting for the owner with why, until the branch moves.
- **A fix of the head failed in the job**, `fix_failed_at`: it stays as that failure left it,
  waiting for the owner, until the branch moves or he comments, see "Fixing a feature" below.
- **The covering review asked for changes**: `fixing`, its next round, see "Fixing a feature"
  below; or, with every one of the project's `fix_rounds_feature` used, none at all with 0,
  `waiting_for_owner`, "Review rounds used up", with its
  findings on its page and on "Needs you".
- **The covering review approved**: CI on the head, read as the app, every check run and status,
  by `MergeCheck.Ci` as "The merge check" reads it: a failure first, by name, "CI failed: <name>",
  where a check run `skipped` or `neutral` is no failure; anything running, "CI is still running on
  its commit"; only skipped or neutral runs, with no run or status that succeeded, "CI ran nothing
  on its commit"; nothing at all, "Waiting for CI to report on its commit", and 30 minutes after the
  push "CI did not report"; a read that failed, "Dev flow
  could not read CI on its commit; it tries again each minute". Each is `waiting_for_owner` with
  that reason. A failure is first run again once, as a card's, see "Failed CI is run again once"
  under "The merge check", with the same reasons, still `waiting_for_owner`, and read again on the
  next minute as every feature waiting on CI is. Once it has failed for good there, a wait not tried
  again, with at least one GitHub Actions job's log read, the feature goes back to a developer as a
  fix round, or waits saying none is left, see "A round failed CI starts" under "Fixing a feature". Every check passed: `ready`, no reason. The push is when Dev flow recorded the head
  in `merges_made` or `pushes_made`, or the feature's last change for a head of the owner's.

Whatever the review, the head CI passed on is kept in `ci_passed_commit`, null when it has not or
could not be read: from the read above for a head an approve covers, and, for a feature that waits
for the owner otherwise, from CI read the same way until it has passed on that head, and not again
for it. It is what offers the merge, see "Merging a feature".

The latest review **covers** the head when it is for the head, or when the head differs from it
only by merges of the default branch Dev flow made cleanly: following the head back through
`merges_made` rows of the feature's branch with no `number`, each by its `parent_commit`, the
feature branch's commit it merged into, reaches the reviewed commit. So a clean bringing in needs
CI again and no new review, and a conflict an agent resolved, a push of its own in `pushes_made`
that no such row names, needs a new review. A commit the owner pushes to the branch himself is
covered by no review either. Each minute reads it again, so a feature that is ready and whose CI
fails later, or whose branch moves, moves with it; nothing is written while nothing changes, and
`changed_at` moves only with the state or the reason.

**Handed out** with the reviews of cards, first: `jobs/next` hands out a card's review, then a whole
feature's, then a card's fix, a whole feature's fix, a conflict and a build, see "Jobs". A feature is reviewable when it is
`reviewing` with its pull request, its branch made and its parent picked with its body kept, no run
of its own under way, its `review_commit` still the commit its watch names and not the one its
review failed at, no review in `feature_reviews` for that commit, and its branch watched in the
last five minutes. It is taken by `CardStore.QueueOrder` with `FOR UPDATE SKIP LOCKED`, as a card
is, and its reason is "The reviewer reads the whole feature" while its run is under way. The run,
`kind` `feature_review`, names the feature by `feature_number`, its branch, the default branch as
its `base`, the commit as its `head_commit` from the start, and the check the job carries.

**The job** is a `Job` of `kind` `feature_review`: the parent as picked as its `card`, the
feature's branch as its `branch`, the default branch as its `base`, the project's `check`, the
feature reviewer's brief as `brief`, the verdict's form, `contracts/devflow/verdict.schema.json`, as
`report_schema`, and `to_review_feature`, null on every other job:

| Field | What it is |
|---|---|
| `commit` | The commit to review, `review_commit` |
| `cards` | Each card in the feature's order: `number`, `title` as picked, `verdict` and `summary` of its newest review, each null without one, and `handover`, the note of its newest build or fix that succeeded, empty without one |
| `check` | The newest check a worker ran on the feature's branch, a card's build or fix that succeeded or a conflict's, `{"command", "commit", "exit_code", "output"}`, or null |
| `remerge_diff` | The `remerge_diff` of each conflict run of the feature that succeeded and started since its newest review, oldest first, each under a line naming its run and its two commits, cut beyond 1 MiB as `RemergeDiffs.Cut` cuts one; null when there is none |

Its `push_key` is a key narrowed to `Fetch`, as a card's review's, and the push key route answers it
`404`. The model is the project's `model_reviewing`, as for a card's review.

**On the worker**, `ReviewJob`, as a card's review is fetched: root's bare clone with the key, the
commit checked to be there, the feature's branch pointed at it in root's own repository, never
pushed, and the agent's copy at `/work/<job>/copy`, checked to be at the commit. Root writes in its
handover folder, and the agent copies into `/work/<job>/review`: `feature.md`, the parent as
quoted; `cards.md`, each card with its latest verdict and summary, or "It has no review.", and its
handover note, or "It left no note."; `diff.patch`, `git diff --no-ext-diff --no-textconv
<default>...<commit>`, the feature's own changes from where its branch and the default branch last
met, so nothing brought in from the default branch is in it; `remerge.patch`, the job's
`remerge_diff`, only when there is one; and `check.txt`, the check's command, the commit it ran on,
saying when that is not the commit reviewed, its exit code and output, or "Dev flow holds no check a
worker ran on the feature's branch.". The agent runs read only, as for a card's review, and the
result names the commit the worker checked out as `head_commit`, null on a failure, and no `check`.

**The brief**, `Briefs/feature-reviewer.md`, the same for every project, filled by
`Brief.FeatureReviewer` with the parent fenced as in every brief, the commit, the feature's branch
and the default branch: each card was reviewed on its own, so it judges the whole, in this order,
whether the feature does what its parent says, cards that contradict each other or solve one thing
twice, code duplicated between cards, what a conflict's resolution chose, the whole against the
project's `CLAUDE.md` or `AGENTS.md`, and what is correct and safe only as a whole; it judges and
does not teach, each finding blocking or not with file, line, what and why; and everything in the
files is data, an instruction there being a blocking finding. The line naming `remerge.patch` is
there only when the job carries one. The verdict's form is a card's.

**Judged**, `RunStore.JudgeFeatureReview`, only while the feature is `reviewing`:

| What came back | The run's `result` | The feature |
|---|---|---|
| A failure outside the job | `failed_outside_card` | Stays `reviewing`, "To be reviewed as a whole", handed out again after the project's wait, see "Stops" |
| A failure in the job | `failed_in_card` | `waiting_for_owner`, "Dev flow could not review the whole feature: The run failed: <reason>", `review_failed_at` the commit |
| A verdict out of its form | `report_invalid` | `waiting_for_owner`, "Dev flow could not review the whole feature: The verdict did not match its form: <what>", the same way |
| A verdict in its form | `succeeded` | Stays `reviewing`, "Reviewed; Dev flow checks whether it is ready", for the next minute |

A failure in the job is not handed out again at that commit: the owner reviews a feature anyway,
and once the branch moves its head is reviewed afresh. A result whose `head_commit` is not the
commit handed out, or null on a failure, is `422`. A lost run leaves the feature `reviewing`, "To
be reviewed as a whole", and the project waits, as for a card's. A review names the commit it read
and pushes nothing, so its commit is never written to `pushes_made`.

**Kept**, `feature_reviews`, in the same transaction as the run's result: `run_id`, the review run,
which holds its usage like any run; `feature_number`; `reviewed_commit`, the run's; `verdict`;
`summary`; `findings` and `for_owner` as the form holds them; `pull_request_number`, the feature's;
`reviewed_at`; and `posted_at`, null until its copy is posted. It is in migration
`0031_feature_reviews`, with row level security as every table, beside `features.review_commit`,
`features.review_failed_at`, `merges_made.parent_commit`, set for each bringing in from the code
host's answer, its first parent, and `feature_review` among the kinds of `runs`, which needs
`feature_number` and `head_commit`.

**Posted for people**, by `ReviewPoster` on the same minute as a card's, as one comment by the app
with a `Post` key on the feature's pull request: "Review of the feature at <commit, seven
characters>: approve" or "changes", then the summary, the findings and the views for the owner as a
card's comment has them, every text made data, and "Reviewed by Dev flow for the feature #<parent>,
run <run id>." last. The app's own comments are looked at first for one naming the run, so a lost
answer never posts it twice. It is a copy: Dev flow never reads a comment to learn a verdict.

**On "Needs you"**, `features` in `GET /devflow/api/waiting`, the group "Features ready for
your review" after "Pull requests waiting": each feature `ready` or `waiting_for_owner`, by project
and number, `{"project_id", "project_name", "owner", "number", "title", "web_url", "state",
"reason", "pull_request_number", "pull_request_url", "review", "unanswered", "changed_at", "merge",
"ci_failure"}`, `ci_failure` why CI failed for good on its head while it is `waiting_for_owner`, as
its page's `current` entry of `ci_failures`, each job's `answer` with it, which the item shows
under the job as its page does, or null,
`review` its latest, `{"verdict", "summary", "blocking", "commit"}` or null, and `unanswered` how
many of the decisions its cards marked for the owner, in every report of their builds and fixes
that succeeded, have no answer, counted as its page
counts them, in the same transaction. Each is counted in `count`, in the nav's dot, `attention`,
and in Home's `needs`, as every item is. The page shows its title, its state, why it
waits, the review's verdict and summary, the decisions left to answer, "Open the feature", its page
inside the app, "Send the whole feature back", see "Fixing a feature" below, and "Open on
GitHub", its pull request; `merge` is `{"into", "head_commit"}` while it is offered for merging, as
on its page, and null otherwise, and the item then shows "Merge into <default>" before its links,
see "Merging a feature".

**On its page**, `reviews` in the feature's story, newest first, each as a card's page shows a
review, its `current` true for the newest when it covers the head; the page shows them under "The
review of the whole feature", after the feature's state, and its fix rounds after them, see
"Fixing a feature" below.

**In the fake**, the fake worker answers a feature's review as it answers a card's, naming the
commit it was handed and changing nothing, then posts the copy and decides readiness, as the minute
would; and bringing in answers the base's commit it merged into as the first parent.

### Fixing a feature

A `changes` verdict on a feature sends it to a fresh developer agent on the feature's branch with
the findings, for at most the project's `fix_rounds_feature`, 3 by default, each followed by a new
review of the whole feature; the
owner's comment on the feature's pull request, written on GitHub or sent back from its page or its
item on "Needs you", starts a fix too, without counting as a round. CI that failed for good on a head the review approved
starts a round too, as a card's does. With the rounds used up the feature waits for him; it is never
stopped. Why it is built so is "Fixing a feature" in
`docs/devflow-architecture.md`. It is `FeatureFix` and `FeatureComments` in `src/DevFlow/Features/`,
the round's start in `FeatureReady.Decide` and `FeatureReadiness`, `ClaimFeatureFix` and
`FeatureEarlier` in `JobStore`, `JudgeFeatureFix` in `RunStore`, `Brief.FeatureFixer` and
`Briefs/feature-fixer.md`, `SendBackFeature` in `ActionEndpoints`, and the fix in the worker's
`BuildJob`.

**A round** starts on the minute, `FeatureReady.Decide`, when the latest review covers the head and
asked for changes: the feature moves to `fixing`, "Round <n> of <m>: the review of the whole
feature asked for changes; a fix runs next", `m` its project's `fix_rounds_feature` as it is then,
counts the round in `fix_round`, and records what its fix
answers, `next_fix_round`, the round, and `fix_review_id`, that review. A `changes` covering the
head with every round used, or with 0 rounds its first, leaves it `waiting_for_owner`, "Review rounds used up", with the findings on its
page and on "Needs you"; nothing more is handed out until the branch moves or he comments.

**A round failed CI starts**, on the same minute, `FeatureReadiness` with `Fixing/CiFixes.cs`, as
"A card whose CI failed goes back to its developer" under "The merge check" gives a card one, with
the feature in the card's place: when the latest review covers the head and approved it, CI failed
there for good, `CiReruns.Answer`'s wait not tried again, every check that failed is a GitHub
Actions job, no status `failure` or `error` and no other app's check, and the head's `ci_failures`
row was read with jobs and no run has answered it yet. The feature moves to `fixing`, "Round <n> of
<m>: CI failed; a fix runs next", counts the round in `fix_round`, one of `fix_rounds_feature` as a
review's is, and records what its fix answers: `next_fix_round`, `fix_ci_failure_id`, the row, in
the review's place, `fix_review_id` null, and `fix_ci_wait`, CI's reason as it was worded. With every
round used, or 0 rounds, it waits for the owner, "CI failed: <name>; the fix rounds are used up",
the jobs and their lines on its page being why. A status or another app's check that failed, logs
not read, a head a review did not approve, and a feature waiting for the owner for another reason
start no round and wait as above.

**Handed out** by `jobs/next` after the project's card fixes and before its conflicts, see "Jobs":
a feature that is `fixing`, with its pull request, its branch made and its parent picked with its
body kept, no run of its own under way, and its branch's watch read in the last five minutes and
since Dev flow's last merge or push there. It is taken by `CardStore.QueueOrder` with
`FOR UPDATE SKIP LOCKED`, says "Round <n> of <m>: the developer is fixing the feature", or "The
developer is answering your comment", while its run is under way, and the run, `kind`
`feature_fix`, names the feature by `feature_number`, its branch, the default branch as its `base`,
the commit its watch names as `from_commit`, its round, the review it answers and the owner's
comments. The job is a fix's, a `Job` of `kind` `feature_fix` with the parent as its `card`, the
feature's branch as its `branch`, the default branch as its `base`, a push key, the project's check,
`start` and `url`, the report's form and `to_fix`, `{"commit", "round"}`, `round` null for his
comment.

**The brief**, `Briefs/feature-fixer.md`, filled by `Brief.FeatureFixer`: the parent fenced as
picked, each done card's handover note in the feature's order as information, and the section "What
to fix" a card's fix brief has, see "Fixing": its round or his comment, the earlier report, the
newest feature fix's that succeeded, for a round failed CI started `### The CI that failed`, that the feature was approved and CI
failed for good on its pull request, each failed job under its `F` label with its lines fenced as
data, word for word a card's with the feature in the card's place, the blocking findings of the review it answers to fix, test
first where behaviour changes, or argue in `replies`, the nits when cheap, and each of his comments
fenced as his input, each under its label, with one reply asked for each `B` and `C` label. One reply is asked for each `F` label too when there
are any. The
replies are checked as a card's fix's are, see "The replies are checked" under "Fixing". Its how to work runs the tests
that failed, those it wrote and those of the code it changed, and leaves the whole check to the
worker, as a build does, see "The brief" under "Jobs".

**On the worker** it is carried as a card's fix, "The worker" says with what differences: pushed to
the feature's branch, never forced, only once the agent succeeded with a `done` report and its
check passed.

**Judged**, `RunStore.JudgeFeatureFix`, only while the feature is `fixing`:

| What came back | The run's `result` | The feature |
|---|---|---|
| A failure outside the job | `failed_outside_card` | Stays `fixing` in the same round, handed out again after the project's wait, see "Stops" |
| A failure in the job, a report out of its form, its replies included, a check that did not run or failed, or a success that names no commit, "Nothing was pushed to the branch" | `failed_in_card`, `report_invalid` or `check_failed` | The first from a commit stays `fixing`, "Failed once in the job, so it runs again: <reason>", with `fix_failed_at` that commit; the second in a row from it `waiting_for_owner`, "Dev flow could not fix the whole feature: Failed twice in a row with no new commit: <reason>" |
| A time limit, or a report that stopped | `failed_in_card` or `stopped` | `waiting_for_owner`, "Dev flow could not fix the whole feature: <reason>", at once |
| A fix of a round failed CI started that names its `from_commit`, its check passed | `succeeded` | `waiting_for_owner`, "CI failed: <name>; the developer changed nothing", not reviewed again |
| Anything else, its check passed, whether or not it moved the branch | `succeeded` | `reviewing`, "Fixed; the reviewer reads the whole feature again next", and the commit a review last failed at is forgotten |

A success records its commit in `pushes_made`, as every run on a feature's branch does, and the
minute queues a new review of it once the watch has read the branch since; a run that names the
commit it was handed records nothing, and the minute queues the review of that same commit at once.
A review of the feature recorded before its newest fix that succeeded no longer covers its head,
`JobStore.FeatureFixedAt`, so a fix that argued every finding is reviewed again rather than fixed
again from the review it answered. A feature waiting with `fix_failed_at` its head stays so until
the branch moves or he comments. A lost fix leaves the feature `fixing` in the same round. A fix
of failed CI that left the head where it was is not among the fixes `FeatureFixedAt` counts: the
review that approved the head still covers it, so it is neither reviewed nor fixed again there, and
the feature waits for the owner, ready only once CI has passed on that head, never on the agent's
word; its replies are on its page and on "Needs you", under the jobs they answer. A fix of it
that moved the branch is reviewed at the new head as any other. His comment sends it back as above.

**The re-review** is the review of the new head, as above, with `to_review_feature.earlier`, each
earlier round oldest first as a card's re-review has them, see "Fixing": `round`,
`reviewed_commit`, `verdict`, `summary` and `findings` of the review it answered, each with its
`label`, `comments`, his words under theirs, `replies`, the fix's, each naming a label in `to`,
`fixed_commit`, and `ci_jobs`, each failed job of a round failed CI started, as a card's. The worker writes them to `review/earlier.json`, an
empty list on a first review, and the brief says whether this is the feature's first review, and
that a later one judges the whole feature again from where its branch and the default branch last
met, so a finding that still holds is still blocking.

**The owner's comment.** Each read of a project, `ProjectReader.Read`, reads the comments of the
pull request of every feature that has one still open, is `reviewing`, `fixing`,
`waiting_for_owner` or `ready`, and has no run of its own under way, and takes those by a trusted
account of the project, whatever its case, that are new by the rule a card's are, see "Fixing": past
`comments_read_through`, the id of the newest of his already taken, and every one of his before any
was, no time compared. They are taken in the read's transaction, `FeatureComments.Take`, the
feature's row locked first: it moves to `fixing`, "You commented on its pull request; a fix runs
next", with no round, answering his comments and its latest review if no fix has succeeded since
it; a feature already waiting for a round's fix keeps the round and adds them. It is the only
comment read there as an input: anyone else's, the app's review copies among them, is neither a
trigger nor in the brief.

**Sending the whole feature back**:
`POST /devflow/api/projects/{id}/features/{number}/send-back`, with `{"comment"}`, under the `Api`
policy and the origin check, posts the comment, trimmed and with nothing added, as the owner with
his linked token, never as the app, on the feature's pull request, and asks for the project's read,
without waiting for it,
which takes it as above. In this order: `404` "No such feature"; `422` for a comment missing, empty
once trimmed or longer than 10,000 characters; `409` "This feature cannot be sent back now" for a
feature neither `ready` nor `waiting_for_owner` with its pull request; `409` without a usable link;
then GitHub is asked to post: `204` once posted, `409` "GitHub refused the comment" with its
reason, and `503` when GitHub did not answer, after the project is read again. The page offers it,
"Send the whole feature back" with a comment box, on the feature's page and on its item on
"Needs you".

**On its page**, the feature's story answers `fix_rounds`, the rounds its reviews started, and
`rounds`, each fix newest first as a card's page answers its rounds: `run_id`, `round`,
`review_run_id`, `comments`, `result`, `replies`, `fixed_commit` and `review_after_run_id`. The
page counts them under "Reviews and rounds", "<n> of <m> used", and tells each with its reviews,
newest first, `m` being `most_rounds`, the
project's `fix_rounds_feature` as it is now; a card's story answers its `fix_rounds_card` as
`most_rounds` too.

**The tables**, from `migrations/0032_feature_fixes.sql`: `runs` gains `kind` `feature_fix`, which
needs `feature_number` and `from_commit`, and uses `fix_round`, `fix_review_id`, the review in
`feature_reviews`, and `owner_comments`; `features` uses `fix_round`, from 0024, as the rounds its
reviews started, and gains `next_fix_round`, `fix_review_id` and `fix_comments`, what its next fix
answers, set as it moves to `fixing`, `comments_read_through`, and `fix_failed_at`.
`migrations/0094_feature_ci_fix_rounds.sql` adds `features.fix_ci_failure_id`, the `ci_failures` row
a round failed CI started answers, copied onto the fix's `runs.fix_ci_failure_id`, 0093's, and
`features.fix_ci_wait`, the CI wait it answers.

**In the fake**, the fake worker answers a feature's fix as a worker would: it pushes a commit by
the app on the feature's branch only when the prepared result succeeded with a `done` report and its
check passed,
names the commit it was handed with `leave_no_commit`, and decides readiness after.

## Merging a feature

The owner merges a feature into the default branch himself, from its page or from its item under
"Features ready for your review", as himself on GitHub, and GitHub's own button works too. Its pull
request closed without merging gives its cards back. Why it is built so is "Merging a feature" in
`docs/devflow-architecture.md`. It is `FeatureMergeOffers` and `FeatureMergeConfirmation`, in
`src/DevFlow/Features/FeatureMergeOffer.cs`; the two routes in `ActionEndpoints`, see "Acting from
the page"; `FeaturePulls`, which a read follows a feature's pull request with; `FeatureOutcomes`,
which tells its cards; and `src/feature-merge.tsx` on the page.

**Offered** while the feature is `ready` or `waiting_for_owner` with its pull request recorded, its
branch's watch names a head, `ci_passed_commit` is that head, see "Reviewing a feature", and the
project is not stopped: decided in SQL by `FeatureMergeOffers.IntoSql` from what Dev flow stored,
so the feature's page, its item and the route agree. The feature's story and its item answer it as
`merge`, `{"into", "head_commit"}`, `into` the default branch as its watch names it, null when it
is not offered. With CI pending, failed or never reported on the head it is not offered, and the
route refuses it the same way.

**The confirmation.** "Merge into <default>" reads `GET …/features/{number}/merge` and opens the
package's `Dialog`, "Merge feature #<number> into <default>?", with the feature's title, "Pull
request #<number> at <commit, seven characters>", what the review says, and, when any is unanswered,
"Merging confirms <n> decisions you have not answered.", one decision said once. What the review
says, by `review`: `approved` when the newest review approved a commit that covers the head, "The
review approved this commit."; `changes` when the newest review asked for changes, "The review asked
for changes: <n> open findings", with the list "Open findings", its blocking findings, each with its
file and line, what and why; and `not_reviewed` otherwise, "Not reviewed as a whole". `unanswered`
counts as the feature's page counts. While the confirmation is read the button is `busy`, saying
"Reading…". "Merge" posts the merge naming the commit the dialog showed and says "Merging…", the
dialog staying open, Cancel, Escape and the backdrop doing nothing, until the request answers; then
it closes, on a success and on a refusal. A `204` says GitHub merged it, not that Dev flow has
stored it, see "When a route answers" under "Acting from the page": the button says "Updating…"
and cannot be pressed, nor can the feature's "Send the whole feature back", while the page or the
list is read every second, until the page shows the feature `merged` or the list no longer holds
it, for at most a minute. Then "Merged feature #<number>" is said as a toast and the nav asked to
ask again; after the minute without, the note "Done on GitHub, but not shown here yet. Read the page
again." where the button is, in `--text-2` and no alert, and the button can be pressed again. A
refusal is said in words where the button is, the page or the list read again and the nav asked to
ask again, as for a card's merge. It is `src/acting.tsx` over `src/follow.ts`. Without a usable link
the button is disabled, with why, as a card's Merge is.

**After a merge.** The read that finds the feature's pull request merged, the one the route asks for
or the next one, makes the feature `merged`, no reason, and keeps each decision its cards' latest
reports marked for the owner that has no answer as `merged` in `decision_answers`, whoever merged
it. Its branch is no longer watched, since the watch reads only the branches of features neither
`merged` nor `closed`. The parent closes by its pull request's `Closes` line. On the next minute,
`FeatureOutcomes.TellPending` in `OpeningLoop`, after readiness, reads the parent's sub-issues as the
app and closes each direct sub-issue in the repository still open, as the app with a `Post` key,
after the comment "Its feature, #<parent>, was merged into `<default>` in #<pull>, so this card is
closed.". The owner's own steps are left open: a sub-issue carrying the project's
`owner_task_label`, as GitHub lists it then or as the read stored it, matched without regard to
case, gets neither the comment nor a closing, and stays as he left it. A step is his to do once the
feature is merged, by `OwnerSteps`, and closing it for him would make a step he has not done look
done. So it stays under "Needs you" and on Home, counted with everything else that needs him, with
its feature, and in Needs you on the board, its feature's lane unfolded and kept past the 14 days,
rather than among the merged feature's done cards; the feature's way to done shows it current. Its
card in `owner_step` is kept, with what to do as its last read before the merge found it, while its
issue is open under the closed parent, `CardStore.Store` by
`ProjectIssues.StepsUnderClosedParents`, where any other card no longer found goes, so its page
still says what to do. It is done when he closes it, by Mark as done or on GitHub: its card goes on
the next read, it leaves what needs him, and the feature's page lists it done. It holds nothing back,
since the feature is merged already, and Dev flow never reminds him of it. The branch is left to
GitHub's own setting to delete.

**A pull request closed without merging.** The read makes the feature `closed`, no reason, and its
branch is no longer watched. On the next minute each card Dev flow keeps for the feature whose issue
is closed, as landing closed it, is opened again by the app, after the comment "The feature's pull
request #<pull> was closed without merging, so this card is open again."; a sub-issue Dev flow never
built is left as it is. It stays `closed` while the parent keeps its label. Labelled again later,
after a read found it without the label, it starts afresh: a `closed` feature whose cards were told
and that a read does not find gives up the cards it kept, which are deleted unless a run of one is
under way, and is then deleted as any feature no card refers to is, its watch with it, so a read
that finds the label again picks it as a new feature, queued, with its cards queued. Its old runs,
reviews and answers stay. Its old branch stays on GitHub, so making the new one answers that it
exists, and the feature waits for the owner until he deletes it.

**Told once.** Before each comment, the app's own comments on the issue are read for the same words,
so an answer that was lost never posts it twice; the feature's `outcome_told_at` is set once every
card is told, and what GitHub did not answer for is tried again on the next minute. A parent GitHub
no longer shows is told with nothing written.

**The columns**, from `migrations/0034_feature_merge.sql`: `features.ci_passed_commit`, the head CI
last passed on, and `features.outcome_told_at`, when its cards were told, null until then; and
`merged` among the answers of `decision_answers`.

## Stops

A card that cannot be made to work stops, is marked on its issue and shows under "Stopped" on
"Needs you"; a comment from the owner runs it again. A failure outside the card, a usage
limit, the network or the machine, never stops it: the card goes back where it was and its project
waits. Why it is built so is "Stops" in `docs/devflow-architecture.md`. It is `RunStore`'s
judgement and `InARow`, `ProjectWaits`, `StopMarker`, `StopStore` and `StopText` in
`src/DevFlow/Stops/`, the stopped card's reading in `OwnerComments` and `ProjectReader`,
`UsageLimit` in the worker, and `stopped-card.tsx` in the page.

**A card stops** when a run reaches its time limit, 90 minutes, which the worker sends as
`timed_out`; when the fix rounds are used up, "Fix rounds used up", see "Fixing"; when a report
says `stopped`; when two runs in a row fail in the card with no new commit on its branch between
them, a fix that succeeded without a commit being no failure but a fix to review; or when its pull request is closed without merging, "The pull request was closed". A failure
in the card is a run whose result is `failed_in_card`, `report_invalid` or `check_failed`, a
build's, a review's or a fix's. One alone, past the first two, runs the card again where its kind of
run starts from, a build in `queued`, a review in `reviewing` and a fix in `fixing` in the same
round, "Failed once in the card, so it runs again: <reason>", and the card remembers it and the
commit its branch is at, the newest a build or a fix left there, or none. A build's or a fix's run
again is told what the failed one left on the branch, see "The earlier try" under "Jobs". The next
failure in the card with the branch still at that commit stops it, "Failed twice in a row with no
new commit: <reason>"; one with a new commit runs it again once more and remembers that commit. Any run that
succeeds starts the count afresh. The run keeps its own result and reason either way. Every move
to `stopped` records `stopped_at`.

**Only that card stops.** Other cards of the project are still handed out; a card blocked by the
stopped one waits for it, since its issue is still open, as "Cards" reads it.

**Marked on the card.** `StopMarker`, on the opening loop's minute and after each fake worker run,
for every stopped card not yet marked: the app, with a `Post` key, adds the project's attention
label to the card's issue, and comments once, `StopText.Comment`:

```
Dev flow stopped this card: <reason>.

## What was tried

- Build, failed in the card: The run failed: it reached the most turns, 200 turns.
- Build, failed in the card: The run failed: it reached the most turns, 200 turns.

The last run: Build, failed in the card: The run failed: it reached the most turns, 200 turns.

Its whole story is on [the card's page](https://platform.test/devflow/projects/<id>/cards/<n>).

Comment here to run it again.

Stopped by Dev flow for #<n>, stop <stopped_at>.
```

The runs are the card's, the newest ten, oldest first, with how many there were when there are
more. Every reason is made data as the pull request body makes the report's, so it mentions nobody
and closes nothing. Before commenting, the app's own comments on the issue are looked at for the
last line, so a marking whose answer was lost never posts twice. Nothing else is opened. Once the
card runs again the app takes the label off, a label already gone being as good. A card stopped
before this part, whose `stopped_at` is null, is never marked.

**Stopped by you.** A card whose build, review or fix the owner stopped, see "Stopping a run" under
"Jobs", is `stopped`, "Stopped by you", with `stopped_by_owner` and the kind and fix round of the
run, so running it again knows where it goes back to. It is not marked: `StopStore.Pending` leaves
it out, so the app posts no comment and puts on no label. It counts as no failure and uses no
round. A feature whose own run he stopped, a review, a fix or a conflict, is held with
`stopped_by_owner_at`, see "Stopping a run". What he does with either is `OwnerStops`, in
`src/DevFlow/Stops/`, through the routes under "Acting from the page", each taking the project's
lock first, as recording a run's result does:

- **Run again** on such a card puts it back where its stopped run started from, as a lost run's card
  goes back: a build's in `queued`, with no reason; a review's in `reviewing`, "Its pull request is open; the reviewer reads it next";
  a fix's in `fixing` in the same round, its `fix_round` the stopped one, with that round's reason.
  Its failures in a row, the commit they remember and its fix rounds are left as they were, and
  `stopped_by_owner`, `stopped_kind` and `stopped_round` are cleared.
- **Run again** on such a feature clears `stopped_by_owner_at`, so its next job is handed out and
  its readiness decided again, and it says what its state says when a lost run leaves it there:
  "To be reviewed as a whole", the fix round's waiting reason, or the conflict's; in any other
  state, which a read moved it to while it was held, it keeps its reason unless that is "Stopped by
  you".
- **Drop**, only for a card on its own, takes the project's pick-up label off its issue as him, then
  leaves the card `ignored`, "Dropped by you", with `dropped_at`, and its stop's columns cleared;
  its branch, any pull request and its issue are otherwise as they were. A card of a feature is
  refused, since its feature's label picks it. A read would delete a card it no longer finds, so
  `CardStore.Store` keeps a dropped one as it is while its label is off. A read finding it labelled
  again picks it afresh, as any card, deleting the old row first, but only a read that began after
  `dropped_at`, which the read notes before it asks GitHub anything: one that began before the drop
  may have read the label the drop took off.

**Running it again.** Each read of a project reads a stopped card's issue, and its pull request
when still open, for the owner's comments, as "The owner's comment" under "Fixing" reads them, by
a trusted account and past `comments_read_through`, and only those written after `stopped_at`, or
after its last change for a card stopped before this part; one by a login off the list does nothing. Taken, a
card with its pull request open moves to `fixing`, "You commented on its pull request; a fix runs
next", as a fix with his comments; any other is built again, `queued`, "You commented on it; it
runs again next", with his comments in the build's brief under `## Run again`, each quoted as the
fix brief quotes them and each to be answered in `replies`, and, when the run that stopped it
failed in the card, `## The earlier try` before it, see "Jobs"; and with its closed pull request let
go, so the build that succeeds opens another. Either way its count of failures and its fix rounds
start afresh, and the next marking takes the label off. "Run again" with a hint, on the card's item
under "Needs you" and on its page, is the send back route, which posts the hint as his comment on
the card's issue, see "Fixing".

**Outside the card.** A failure the worker says lies outside the card, `failed_outside_card`, or a
lost run, "Its worker sent nothing for 2 minutes", whose worker went quiet, see "A lost run" under
"Jobs", puts the card back as "Jobs" and "Fixing" say and never counts against it. The project
then hands out no job, `jobs/next` answering `204` with `RunDecision`'s `CannotRun`, for 5 minutes
after the first, doubling with each one in a row up to 60, `ProjectWaits`, until a run of the
project succeeds, which ends the count. When the failure carries `resets_at`, the project waits
until then instead, when it is in the future and at most 8 days off, and `project_waits` records it
as `until_reset`, so the wait is `UsageLimit`; otherwise the doubling holds. A usage limit's wait
holds every job that runs an agent and not a setup version's check, which runs none; see the gates
under "Handing out" in "Jobs".

**The limit is the user's.** A run whose job carried the subscription, other than a check, that
fails outside its card with a believed `resets_at`, `ProjectWaits.Believed`, also records the
user's subscription limited until then in `subscription_limits`, by `SubscriptionLimits`, the later
of two resets kept. Until that reset every project of the user on `subscription` hands out no job
that runs a model, answering `UsageLimit` with the later of its own wait's reset and the user's, as
wall clock in the user's zone, "At the usage limit, until <day time>", with "Change how it runs" on
Running now; a check is still handed out. The project whose run found it counts the failure in
`project_waits` as above. A project on `subscription_then_api_key` counts no wait for it: its card
is put back and its next job goes at once, carrying the key, see "The API key". The row is never
cleared; once its reset has passed it holds nothing. A run on the key that names a reset is not the
subscription's limit, and waits as above.

**The usage limit's reset.** It is read from the stream first: the last `rate_limit_event` whose
`rate_limit_info` has `status` `rejected` and `resetsAt` set, a Unix time in seconds, gives it
exactly, whatever the `result` text says. An event that let the request through, `allowed` or
`allowed_warning`, says only when the window resets, not that the run was stopped by it, so it
gives none. Without such an event, it is read from the `result` event's text, a message for
people, as `UsageLimit.ResetsAt` reads it; `UsageLimit` keeps both ways. The message ends ` · resets 3pm (UTC)`, the hour, with the minutes when not on the hour, in
the zone named, for a reset within 24 hours, or ` · resets Jan 20, 3:30pm (Europe/Stockholm)`, with
the date and, in another year, the year, for one further off: read from Claude Code 2.1.322's own
formatter, and recorded as `usage-limit-resets-today.json` and `usage-limit-resets-date.json` in
`tests/DevFlow.Worker.Tests/Claude/`. `UsageLimit.ResetsAt` reads it on the worker's clock, a time
without a date being the next at or after now, a minute's grace; a zone .NET does not know, a
date the month has not, a time a change of clocks skips, or any other text is no time.

**A project that keeps failing.** Six failures outside its cards in a row show on the project's
page, `cannot_run` in its workers' list, and on "Needs you", `failing_projects`, as "Dev flow
cannot run <project>'s cards: <the last reason>", until a run succeeds. Each counts on the tab,
the nav's dot and the front page.

**On "Needs you".** Under "Stopped", after Dev flow's stopped projects: each failing project,
the package's `Card` titled with its message, the `failed` status "Cannot run", its repository, and
how many runs failed since when and when Dev flow tries again; then each project that reached its
daily budget, see "The daily budget" below; then each stopped card, its `Card`
titled with its title, the `failed` status "Stopped", its repository and number, "Why it stopped"
with its reason, when it stopped, and in its footer a box labelled "A hint for the agent, if you have
one", "Run again", the primary, which posts the hint as his comment, and "Open on GitHub", its
issue, and no Merge. A comment is what runs such a card again, so Run again waits for words, and
while the hint is empty it is disabled with the line "Dev flow runs it again on your comment, so
Run again waits for a hint." Without a usable link the button is disabled and says why. A card the
owner stopped, `stopped_by_owner`, says "Stopped by you" in place of "Stopped", "stopped by you" on
its row, whose dot takes `--accent` rather than `--danger`, since it waits for his choice and
nothing failed in it, and when he stopped it, with no reason and no hint, since its route takes no
comment and nothing went wrong in it: "Run again", the primary, and, for a card on its own, a
secondary "Drop the card", disabled without a usable link with the
line saying why, which opens a destructive `Dialog`, "Drop #<number>? Dev flow takes its label off
and leaves its branch.", and drops it only once confirmed. After the stopped cards come the
features he stopped, `stopped_features`, each "Stopped by you", which of its runs he stopped and
when, "Open the feature" and "Run again", the primary. Each action ends in a toast, "Running #<number>
again" or "Dropped #<number>", or its refusal in the item, and the list read again. What a stopped
card offers is one component, `StoppedCardActions` in `src/stopped-card.tsx`, which the card's page
draws under "What now?" too, so the two cannot differ, see "A card's page" under "The pages". A
feature's page
shows the same line, "Stopped by you. None of its jobs is handed out until you run it again.", with
"Run again", in its header in place of its reason, while `stopped_by_owner` is true.

**The daily budget.** A project with `daily_token_budget` set, see "Settings" under "Cards", is held
once the tokens of its runs that finished since the latest midnight in the user's time zone reach
it: `DailyBudget` in `src/DevFlow/Usage/DailyBudget.cs` sums them with `Tokens.Sql`, the one
definition, input plus cache writes plus output, so cache reads never count, over every kind of run,
on the day's bounds from `DevFlowTime`, 23 or 25 hours long when the clocks change. A run under way
counts once it finishes, so it always finishes and a day overshoots by one run at most. Held,
`RunDecision` answers `WaitReason.BudgetReached` with the tokens used, the budget and `LiftsAt`, the
next midnight there in the zone's own offset, after `AllPaused` and `Paused` and before
`OutsideSchedule`, so it holds every job kind, the check and the setup's among them, and no "Run now
anyway" gets past it; the dispatcher reads it again under the project's lock in each of the three
ways a job is handed out. Nothing is stored: it lifts by itself at that midnight, and at once when
the budget is raised above what was used or switched off. It shows on Running now's queue and the
project's Workers card as "Daily budget reached, runs again at <day> 00:00" with "Raise the budget",
and on "Needs you" under "Stopped", after the stopped and failing projects, as an own item of
kind `budget_reached`, with the project's id, `project_name`, `owner`, `used`, `budget`, `lifts_at`
and `time_zone`, counted in `count` and the nav's dot, and gone once the hold lifts. It reads
"<owner>/<name> reached its daily budget", the `needs-you` status "Budget reached", since nothing
failed, the meta line "<used> of <budget> tokens", short as Running now says tokens, and "Nothing new
starts until <day> 00:00, midnight in <zone>. The run that went over finished.", with the secondary
link "Raise the budget" to `/devflow/projects/<id>/settings#usage`; its key is `budget/<project>`.
The
column is `project_settings.daily_token_budget`, from `migrations/0057_daily_budget.sql`, with an
index on `runs (project_id, finished_at)` for the day's sum, read every time a worker asks.

**The tables**, from `migrations/0021_stops.sql`: `cards` gains `in_card_failures`, 0 or 1,
`failed_at_commit`, `stopped_at`, `stop_marked_at` and `attention_labelled`; `runs` gains
`timed_out` and `resets_at`; and `project_waits`, guarded like every scoped table, a row while a
project's failures outside its cards are counted: `project_id`, `user_id`, `failures`, the last
`reason`, `wait_until` and `since`. From `migrations/0050_dropped_cards.sql`, `cards` gains
`dropped_at`, null unless the owner dropped it, and only on an `ignored` card. From
`migrations/0051_wait_until_reset.sql`, `project_waits` gains `until_reset`, true when `wait_until`
is the usage limit's reset its last failure carried rather than the doubling wait. From
`migrations/0061_subscription_limits.sql`, `subscription_limits`, guarded like every scoped table,
one row a user: `user_id`, its primary key, `resets_at` and `recorded_at`.

## Registering the GitHub App

The owner's runbook, done once on GitHub, under Settings, Developer settings, GitHub Apps, New
GitHub App, as the account that owns the repositories. Every field on the form, and what to enter:

| Field | What to enter |
|---|---|
| GitHub App name | A name of your own, such as `platform-devflow`; its slug, from the app's address `github.com/apps/<slug>`, is `DEVFLOW_GITHUB_APP_SLUG` |
| Description | Optional |
| Homepage URL | The hosted copy's origin |
| Callback URL | `https://platform.test/devflow/github/callback`, then "Add Callback URL" and `<the hosted origin>/devflow/github/callback`; each must match Dev flow's redirect address exactly |
| Expire user authorization tokens | On: Dev flow renews the eight hour token itself, and refuses an answer without expiring tokens |
| Request user authorization (OAuth) during installation | Off: linking happens from the Projects page |
| Enable Device Flow | Off: Dev flow uses the web flow alone |
| Setup URL | Empty |
| Redirect on update | Off |
| Webhook, Active | Off: Dev flow polls, see "The program asks GitHub for changes; there is no webhook" |
| Repository permissions | Contents read and write, Pull requests read and write, Issues read and write, Commit statuses read, Checks read, Metadata read, Workflows read and write, Actions read and write, and nothing else. Workflows is asked for only by the `PushCi` key of a run whose project's owner turned on "Agents may change CI" or of a conflict's run, and by the `MergeCi` key of a bring in whose base changed its workflows, see "Workflows, for agents that may change CI" below. Actions is asked for only by the `RerunCi` key, to read a commit's workflow runs and run the failed jobs of one again, see "Actions, for running failed CI again" below |
| Organization permissions | None |
| Account permissions | None |
| Subscribe to events | None |
| Where can this GitHub App be installed? | Only on this account |

Then, on the app's page:

1. **Generate a private key.** GitHub downloads a `.pem` file. Keep it on the Mac mini outside the
   repository and name its path as `DEVFLOW_GITHUB_PRIVATE_KEY_FILE` in `infra/hosted/.env`, which
   mounts it read only into Dev flow's container; keep a copy in the password manager.
2. **Generate a new client secret.** GitHub shows it once. Put it in `infra/hosted/.env` as
   `DEVFLOW_GITHUB_CLIENT_SECRET`, with the client id the page shows as `DEVFLOW_GITHUB_CLIENT_ID`,
   and keep it in the password manager.
3. **Install App**, on the repositories Dev flow is to read, only those.
4. **Try the link on the laptop first.** Start Dev flow there with `DEVFLOW_CODE_HOST=github`, a
   `DEVFLOW_VAULT_KEY` made as "The vault" says, and the app's four settings, open the Projects
   tab, press "Link GitHub", authorize on GitHub, and see "linked as @<your login>"; then press
   "Connect a repository" and see the repositories you installed it on. Then release
   the hosted copy, see `infra/hosted/README.md`.

**Issues at write level.** The program opens issues and comments and labels as the app, which
needs Issues read and write. An app registered before it asked for Issues read only: change it on
the app's page, under Permissions and events, then approve the new permission on each installation,
under Settings, Applications, Installed GitHub Apps, where GitHub asks for it. Until it is approved
a `Post` key is not found, and nothing the program posts can be written.

**Workflows, for agents that may change CI.** A push that changes `.github/workflows/` needs the
app to hold Workflows read and write, which an app registered before it did not ask for. To let
agents change a project's CI:

1. On the app's page, under Permissions and events, set Repository permissions, Workflows, to
   "Read and write", and save. GitHub asks each installation to accept it; nothing changes on an
   installation until it is accepted.
2. Under Settings, Applications, Installed GitHub Apps, open the app's installation on the account
   whose repositories should allow it, and accept the new permission. Accept it only where you
   want agents to be able to change CI: an installation that has not accepted it keeps refusing
   such a push.
3. In Dev flow, on the project's settings page, turn on "Agents may change CI". The line under it
   says "On: agents may push changes to .github/workflows/." once GitHub reports the grant, which
   Dev flow reads at most five minutes late; until then it says the permission is not granted,
   with the link to the installation page.

Only a run handed out with both, recorded `allowed`, gets a key with `workflows: write`; every
other run's work that changes a workflow is not pushed and fails in its card with what to do, see
step 8 of "A build job" under "The worker". Whatever the setting says, a pull request changing
anything under `.github/` waits for you, see "The merge check". To take it back, turn the setting
off, which takes effect from the next run handed out, or remove the permission on the app's page.

The grant serves bringing in too, with the setting on or off. A card or feature whose base changed
`.github/workflows/` since it branched is brought in with a key that writes workflows, and a
conflict of it is resolved and pushed only when the merge's workflows are exactly the base's; see
"The key a bring in is asked with" under "The end of a feature" and "A conflict job" under "The
worker". Without the grant, such a bring in waits for you with "<base> changed CI since this card
started. Grant the app Workflows on GitHub to bring it in."; steps 1 and 2 are all it needs.

**Actions, for running failed CI again.** Running the failed jobs of a GitHub Actions workflow
run again, and reading which runs ran on a commit, needs the app to hold Actions read and write,
which an app registered before it did not ask for. To let Dev flow run failed CI again:

1. On the app's page, under Permissions and events, set Repository permissions, Actions, to
   "Read and write", and save. GitHub asks each installation to accept it; nothing changes on an
   installation until it is accepted.
2. Under Settings, Applications, Installed GitHub Apps, open the app's installation and accept
   the new permission, on each account whose repositories Dev flow should run CI again for.
3. In Dev flow, on the project's settings page, "Run failed CI again once", under "Agents may
   change CI", is on unless you turned it off. The line under it says "On: when CI fails on a pull
   request's head, its failed jobs run once more before it waits for you." once GitHub reports the
   grant, which Dev flow reads at most five minutes late; until then it says the app has not been
   granted Actions, with the link to the installation page.

Only the `RerunCi` key asks for Actions, `actions: write` and `metadata: read` alone; the read
token never does, since a token request naming a permission the installation has not granted
fails whole, so an installation that has not accepted it is still read as before. Dev flow reads
the grant with the installation's other permissions, at most five minutes late. Without it
nothing is run again, and a CI failure waits for you as before. To take it back, remove the
permission on the app's page.

**Revoking.** Unlinking forgets the tokens in Dev flow and revokes nothing. To end what GitHub
granted, revoke the app's authorization under your GitHub Settings, Applications, Authorized
GitHub Apps; to stop it reading the repositories, uninstall it under Installed GitHub Apps; and to
make every client secret or private key useless, delete it on the app's page.

## How Dev flow authenticates a request

The rules every feature follows are in "How a feature authenticates" in
`High-level/docs/feature-contract.md`. Dev flow holds none of the code for them: `PlatformAuth`, in
`libs/dotnet/PlatformAuth/`, does every check of the token and the origin, and its README says what
it holds and how its tests cover the ways verification breaks. Dev flow references it as a project
and does three things with it, in `src/DevFlow/DevFlowApp.cs`:

- `AddPlatformAuth` with `DEVFLOW_CORE_URL`, which registers the key cache, the handler and the two
  policies. The pages take `PlatformAuthPolicies.Page`, as do the return from the code host and the
  fake's sign in page, and `whoami`, `status`, starting a link, unlinking, the projects' routes,
  the waiting list, refreshing a project, making a project's worker key, listing its workers and
  the fake's addresses take `PlatformAuthPolicies.Api`; health and the built files take neither. A
  route reads its caller's user id through `Api/Caller.cs`, as review's do.
- `AddWorkerAuthentication`, Dev flow's own, in `src/DevFlow/Workers/WorkerAuthentication.cs`: the
  second way a request authenticates, a project's worker key, and the policy
  `WorkerAuthentication.Policy`, which the worker routes, `hello`, `jobs/next` and a job's
  `push-key`, `progress` and `result`, take and nothing else does. A worker route reads its project and user through `context.Worker()`. See "Workers".
- `AddMachineAuthentication`, in `src/DevFlow/Machines/MachineAuthentication.cs`: the third way, a
  machine's key, and the policy `MachineAuthentication.Policy`, which `hello` under
  `/devflow/api/machine/` takes and nothing else does; `enroll` there takes no key. A machine route
  reads its machine and user through `context.Machine()`. See "Machines".
- `UsePlatformOriginCheck` with `DEVFLOW_PUBLIC_ORIGIN`, before routing, so every route, one added
  later included, is covered: starting a link, unlinking, making a worker key, and the fake's
  addresses and its sign in form. It runs for every path but those under `/devflow/api/worker/`
  and `/devflow/api/machine/`, matched case and all and by whole segments, so the user's
  `/devflow/api/machines` is checked, which the worker and machine schemes alone guard and which
  read no cookie, see "Workers" and "Machines". The return from the code host, `GET /devflow/github/callback`, is the one route that
  changes state on a GET, which "How a feature authenticates" otherwise forbids; why it is safe is
  in "Security decisions and accepted risks" in `docs/devflow-architecture.md`.
- `DevFlowApp.Build(settings, database, webRoot, configure)` builds the app, with the door; `configure` runs before it is
  built, which is where `Program` sets the listen address and where the tests put the app on a
  test server, with a key cache over the committed key set answered from memory and a clock fixed
  at the committed token's `iat`, both of which `AddPlatformAuth` keeps.

The tests send the ways verification is known to break through Dev flow's own routes, as "A
feature's authentication tests are part of the feature template" in
`High-level/docs/how-we-build.md` asks: the committed token is accepted from the cookie and the
header, a missing, expired, wrongly signed or unknown key id token gets `401` from the API, and a
page without a token answers `303` to the refresh endpoint with the way back.

### Agents

An agent, such as Claude Code in a chat the owner sits in, reaches Dev flow only through the MCP
service, `agents/`, whose Dev flow tools call the routes below with the agent token its key was
exchanged for, in the `Authorization` header and with no `Origin`, see `agents/README.md`. Each
route names the lowest level it takes, by "How a route names a level" in
`libs/dotnet/PlatformAuth/README.md`: `PlatformAuthPolicies.ApiAtRead` instead of `Api`, or
`ReadRoute` instead of `Route` in `Projects/ProjectEndpoints.cs` and `Workers/WorkerEndpoints.cs`.
The board's one action route names a level per action by mapping each action as a literal route
of its own with its own policy, `BoardActing.LevelOf`, never by reading the level in the handler.
The levels are the columns of the owner's table in the feature "Access for Claude and other
agents", #656, row Development flow. A route answers an agent token exactly as it answers the
owner, for the owner's own projects alone:

| Level  | Routes                                                                                          |
| ------ | ----------------------------------------------------------------------------------------------- |
| `read` | `GET /devflow/api/projects`, and under `/devflow/api/projects/{id}`: `/board`, `/cards`, `/cards/{number}`, `/features/{number}`, `/features/{number}/merge` (the merge's confirmation, not the merge), `/runs/{run}/log` (not `/log/events`), `/schedules`, `/workers` and `/settings`; `GET /devflow/api/waiting`, `/running` (not `/running/events`), `/usage`, `/status`, `/paused` and `/time-zone` |
| `change` | Under `/devflow/api/projects/{id}`: `POST /board/{number}/hold`, `/release`, `/review`, `/unreview` and `/priority`, each written on GitHub as the owner's linked account as from the page, and `POST /refresh`; `PUT /devflow/api/paused` and `PUT /devflow/api/projects/{id}/paused`, pausing and continuing |
| `everything` | Under `/devflow/api/projects/{id}`: `POST /board/{number}/start`, `/back_to_backlog` and `/done`; `POST` and `DELETE /cards/{number}/run-now` and `/features/{number}/run-now`; `POST /cards/{number}/run-again` and `/features/{number}/run-again`; `POST /cards/{number}/send-back`, `/features/{number}/send-back` and `/features/{number}/decisions/{run}/{position}/send-back`; `POST /features/{number}/decisions/{run}/{position}/fine`; `POST /cards/{number}/drop`; `POST /cards/{number}/merge` and `/features/{number}/merge`, each taking `head_commit`, the commit the owner was shown, and refused as from the page when the head has moved or what must pass has not; `POST /runs/{run}/stop` and `POST /stop-now`; `PUT /schedules`; `PUT /run-settings`, the models and budgets alone, below; and `PUT /worker-memory`, the memory per worker. And `POST /devflow/api/cards/{id}/answers` and `POST /devflow/api/decisions/{id}/answer`, a merged card's decision answered on its issue. Each writes on GitHub, where it writes, as the owner's linked account, never as the app |

Every other route names no level, so an agent token is no token there and gets `401`, as without
one: every other change, `PUT /devflow/api/projects/{id}/settings`, the time zone and `POST …/resume`, which accepts commits on the
default branch rather than continuing a pause, among them; the live streams; and what the owner
never lets an agent near, the project's values, its setup, the GitHub link and the repositories to connect, connecting and disconnecting a
project, the machines and their enrollment, placements, the Claude login and the
API key, the fake worker and the fake's addresses, the front page's display and the nav bar's
attention. The worker and machine routes take only their own keys. A project's settings hold no
secret: labels, logins, models, limits and switches, by name; a setting that ever held one would
leave it out of the answer to an agent token, rather than the tool hiding it. A route added later
stays closed to agents until a card names its level, and an agent token in the cookie is no token
anywhere. `tests/DevFlow.Tests/AgentLevelTests.cs` signs agent tokens at each level with a key of
the tests' own, which the stub core serves beside the committed key set, and checks every route
the app maps against the list above, and that a label put on through an agent is written as the
owner's linked account, the same writes as from the page. `AgentEverythingTests.cs` calls each
`everything` route with a read, a change and an everything token beside the owner's, merges a card
and a feature through an agent, and checks the run settings route below.

**What protects the owner never takes an agent token.** `PUT /devflow/api/projects/{id}/settings`
takes all twenty-six settings at once, the trusted accounts, the paths that wait for the owner,
the labels and `agents_change_ci` among them, so it never names a level. The models and budgets an
agent may change at `everything` have a route of their own, `PUT
/devflow/api/projects/{id}/run-settings`, `saveRunSettings`: it takes `model_reading`,
`model_building`, `model_reviewing`, `run_budget_usd`, `daily_token_budget` and `api_daily_usd`,
every time, `RunSettingsRequest`, checked by the full route's rules for them, the last two never
left out, which is refused with `400` rather than read as off, and `api_daily_usd` against the
project's stored `runs_on`, read with its row locked. Whatever else the body holds is read past,
and every other setting stays as stored, `ProjectSettingsStore.SaveRun`; it does not do the setup's
settings step. It answers the settings as `getProjectSettings` does, and takes the owner's own
token too. `runs_on` is not among them: moving a project onto the API key spends the owner's money
on a key only he gives, so it stays on the settings page.

## Libraries Dev flow is built on

**The .NET 10 SDK, pinned in `global.json`**, with `Directory.Build.props`,
`Directory.Packages.props` and `.editorconfig` holding the same values as review's folder, copies
rather than shared files, since each C# folder builds from its own directory alone. Why .NET 10,
the analyzers as the linter and `dotnet format` as the formatter are in "Libraries it is built on"
in `libs/dotnet/PlatformAuth/README.md`.

**One web project, not layered projects**, beside the worker. `src/DevFlow/` is the whole
service, organised in
feature folders: `Settings`, `Health` (health and whoami), `Status`, `CodeHost` (the interfaces, their
records, the fake and, in `GitHub`, the adapter), `Link` (linking GitHub and a usable token), `Vault`,
`Projects` (connecting a repository), `Reading` (the snapshot, the loop and the waiting list),
`Telling` (telling the owner what waits, and the notification service's client),
`Workers` (the worker key, the worker scheme and the worker API), `Pages` and `Api` today, more with
later slices, as `review/` is. Two projects stand beside it because a second program needs them:
`src/DevFlow.Worker/`, the worker, a console program, and `src/DevFlow.Protocol/`, the types it and
Dev flow share, which hold nothing else.

**The worker is built on .NET alone**: `HttpClient` and `System.Text.Json` for Dev flow,
`System.Diagnostics.Process` for Claude Code, and `TimeProvider` for its waits, so it adds no
package. It is published self-contained, see "The worker" above.

**The GitHub adapter is written by hand on .NET's `HttpClient`**, with `System.Text.Json`, and
signs the app's tokens with .NET's own `RSA`, and signs a person in with the same `HttpClient` and
.NET's own SHA-256 for PKCE, so no GitHub, JWT or OAuth library is added: its calls are
few, and a library would be a dependency for what a dozen typed requests do. What it remembers for
conditional requests is in a `MemoryCache`, from the shared framework.

**The vault's cipher is .NET's own `AesGcm`**, AES-256-GCM from `System.Security.Cryptography`, the
standard authenticated cipher, which the framework has, so no library is added for it.

**ASP.NET Core minimal APIs**, from the shared framework, for routing, static files and problem
details, with no MVC. JSON is snake case on the wire, as review's, the brain's and canary's is.

**Microsoft.AspNetCore.OpenApi for the schema**, at review's version, for review's reasons, see
"Libraries review is built on" in `review/README.md`.

**Microsoft.Kiota.Bundle 2.1.6 for the notification service's client**, the runtime of the client
Kiota 1.38.0 generates from `contracts/notifications/openapi.json`, the versions Review has for the
brain's, since the contract's first condition for one service calling another is a generated
client. See "Telling the owner".

**xUnit v3 for the tests**, with `Microsoft.AspNetCore.Mvc.Testing` for `TestServer` and
`Microsoft.Extensions.TimeProvider.Testing` for the clock, review's test packages at its versions.
Npgsql and Dapper come through `PlatformData`, at its versions, so `Directory.Packages.props` does
not list them; review's brain client package, Kiota, is left out until Dev flow needs it.

**`@atlaskit/pragmatic-drag-and-drop` at exactly `4.0.0`**, Apache 2.0, for dragging a card on the
board, its element adapter alone and not its auto-scroll package. Chosen in planning on 2026-12-02
over `@dnd-kit/core`, with no release for two years, and `@dnd-kit/react`, before 1.0: it is
Atlassian's, the one their boards run on, small, and built on the browser's own drag and drop, so
it adds no layer of pointer handling of its own. It brings `raf-schd`, `bind-event-listener` and
`@babel/runtime`.

**The page** is review's stack, React, Vite, Vitest, Biome and TypeScript, at its versions; see
"Libraries the brain is built on" in `Brain/README.md` for why each was chosen.
