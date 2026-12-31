# The MCP service

How an agent, such as Claude Code in a chat the owner sits in, reaches the platform: one MCP
service, at `/mcp` behind Caddy, which an agent calls with an agent key the owner made on
`/settings/agents`. It is a C# service with no page and no database. It keeps no data: each request
carries the key, and the service keeps only the token the core gave for it, in memory. Its tools
call Review, the brain and Dev flow with that token, and those services decide what the token's
level may do. Why it exists, and the levels, are in the feature "Access for Claude and other
agents", #656. The agent keys themselves, and the exchange, are "Agent keys" in
`Core/docs/core-architecture.md`; the agent token is "How a feature authenticates" in
`High-level/docs/feature-contract.md`.

## What it serves

| Route              | What it is                                                                 |
| ------------------ | -------------------------------------------------------------------------- |
| `/mcp`             | MCP over streamable HTTP, stateless, with `Authorization: Bearer pak_…`     |
| `GET /mcp/health`  | `{"status":"ok"}`, with no key, whenever the process serves                 |

Stateless means every request stands alone: there is no session id, no server to client stream and
nothing kept between requests but the tokens below. A client initializes with each connection, as
the protocol has it, and the service answers each request from the request alone.

A request with an `Origin` header other than the platform's own is refused with 403, as the MCP
specification asks of a server over HTTP against DNS rebinding. An agent sends none.

## Connecting Claude Code

Make a key on `/settings/agents`, at the level the chat needs, `everything` only for a chat you sit
in yourself. The answer to the making shows, under the key, the whole command that adds the service
to your own Claude Code configuration, with the platform's origin and the key filled in, and a Copy
button. Paste it in a terminal on the computer where Claude Code runs, then start Claude Code again.
It is, for reference:

```zsh
claude mcp remove platform --scope user 2>/dev/null; claude mcp add --transport http --scope user platform https://platform.test/mcp --header "Authorization: Bearer pak_…"
```

with the origin the page is served on in place of `https://platform.test`, and the key in place of
`pak_…`. It works at user scope, so the key is kept in your home folder and never in a repository,
and the server is always called `platform`: the remove takes away one already there, with an older
key, and the `;`, not `&&`, runs the add whether or not there was one, so a new key replaces the old
one rather than adding a second server. No other server is touched. The old key still works until
you take it away on the page. Never put a key in a project's `.mcp.json` or anywhere else a
repository holds. The key also ends up in the terminal's history file, as well as in
`~/.claude.json`, where Claude Code keeps it anyway; taking it away on the page is what ends it.

The questions, the ones `everything` tools ask before each call, need **Claude Code v2.1.199 or
later**: older versions, and other programs, may ignore the mark below and run the tool without
asking. The level is what the platform guarantees; the question is what Claude Code adds.

## The key

The key comes in `Authorization: Bearer pak_…`, exactly one header, and nowhere else. The service
exchanges it at the core's `POST /auth/agent-token` for a five minute agent token, verifies that
token with the core's key set through `libs/dotnet/PlatformAuth/`, and keeps it in memory, keyed by a
SHA-256 hash of the key, until 30 seconds before it expires; then the next request exchanges the
key again. The token's `sub`, `lvl` and `akid` become the request's user, and the token itself a
request feature, `AgentToken`, for the tools' calls. `Keys/KeyExchange.cs` and
`Keys/AgentKeyHandler.cs`.

- A request without a header shaped like a key is 401 with `WWW-Authenticate: Bearer`, and never
  reaches the core.
- A key the core refuses is 401, and nothing is kept. A key taken away is refused at its next
  exchange, so it stops working within the four and a half minutes a kept token lasts.
- A core that does not answer is 503, saying so, and nothing is kept.
- Neither the key nor the token is ever logged or stored: the clients that send them redact every
  header from their logs, and the service's own log lines name only what happened.
  `The_key_is_never_logged` reads every log line at every level.

## Tools and their levels

Each tool declares exactly one level with `[ToolLevel(Level.Read)]`, `Change` or `Everything`, one
per column of the owner's table in #656, beside the SDK's `[McpServerTool]`. A tool that declares
none stops the service at startup. Then, in `Tools/ToolLevels.cs`:

- `tools/list` shows a key only the tools its level includes, each level including the ones below.
- A call to a tool above the key's level is refused, as an invalid request naming the level it needs.
- Every `everything` tool carries `_meta["anthropic/requiresUserInteraction"]: true` in its
  `tools/list` entry, and no other tool does. It is set from the level, so it cannot be forgotten
  or put on the wrong tool. Claude Code then asks on every call, in auto and bypassPermissions too,
  and denies the call when nobody can answer.

This filtering is what a model sees. It is not what protects the owner: each service checks the
token's level again on every route a tool calls, by "How a route names a level" in
`libs/dotnet/PlatformAuth/README.md`, so a bug here can never give a key more than its level.

The tools, `AgentsApp.Tools`:

| Tool                | Level        | What it answers                                                          |
| ------------------- | ------------ | ------------------------------------------------------------------------ |
| `whoami`            | `read`       | The account the key acts for, its level and what that allows, its key id |
| `review_queue`      | `read`       | Review's cards due now, for quizzing the owner, see "Review" below       |
| `review_find`       | `read`       | One card, cards by deck, topic or text, or the decks                     |
| `review_save_cards` | `change`     | Makes and changes up to 100 cards in one call, saying which failed and why |
| `review_save_deck`  | `change`     | Makes a deck, or renames one                                             |
| `review_grade`      | `change`     | Saves the grade the owner said for a card                                |
| `review_delete`     | `everything` | Deletes a card or an empty deck, asking the owner every time             |
| `brain_search`      | `read`       | The brain's items by words, kind or subject, its topics, its named things |
| `brain_item`        | `read`       | One item whole: what it says, its evidence and every version             |
| `brain_now`         | `read`       | Who the owner is, his rules, and what is going on now, see "The brain"   |
| `brain_history`     | `read`       | His history entries and decisions, or the timeline of events, by page    |
| `brain_name`        | `change`     | Makes topics and named things, links, merges or unlinks topics, and retires one nothing is about |
| `brain_record_event` | `change`    | Records an event, marked by the brain as come through this key           |
| `brain_change_item` | `everything` | Adds, edits, replaces, confirms, retires or restores what the brain says about the owner, asking him every time |
| `devflow_board`     | `read`       | A Dev flow project's board, its lanes and cards, see "Dev flow" below    |
| `devflow_waiting`   | `read`       | What waits for the owner in Dev flow, each with its reason               |
| `devflow_card`      | `read`       | A card's or feature's whole story, why it stopped among it, in one call  |
| `devflow_run_log`   | `read`       | A run's stored log, its newest part, with how much was left out          |
| `devflow_usage`     | `read`       | What the owner's projects used in a period, by project, feature and card |
| `devflow_settings`  | `read`       | A project's settings, when it runs, its workers and what holds it        |
| `devflow_pause`     | `change`     | Pauses or continues every project at once, or one project                |
| `devflow_hold`      | `change`     | Holds a card or a feature, or releases it                                |
| `devflow_prioritise` | `change`    | Sets a card's or a feature's priority, high, normal or low               |
| `devflow_mark_for_review` | `change` | Marks a card or a feature for the owner's review, or takes the mark off |
| `devflow_refresh`   | `change`     | Reads a project from GitHub again now                                    |
| `devflow_run`       | `everything` | Starts, runs now or by schedule, runs again, stops a run, or stops a project now |
| `devflow_send_back` | `everything` | Sends a card, a feature or a decision back with the owner's comment     |
| `devflow_answer`    | `everything` | Answers a card's questions, a feature's decision fine as it is, or a merged card's decision on its issue |
| `devflow_mark_done` | `everything` | Marks an issue done, closing it as completed                            |
| `devflow_merge`     | `everything` | Merges a card, or a feature into its default branch, at the commit shown |
| `devflow_change_settings` | `everything` | Changes a project's schedule, models, budgets and memory per worker, nothing else |

Each later feature's card adds its own tools, in a folder of its own under `src/Agents/`.

### Review

`src/Agents/Review/`, the row Review of the owner's table in #656: Claude reads Review's queue,
cards and decks, makes and changes many cards at once, quizzes the owner and saves the grade he
says, and deletes only when he approves it each time. Each tool calls Review's own routes, those
its page calls, and Review takes the agent token on each at the tool's level, "Agents" in
`review/README.md`; nothing here does what Review does not do from its page.

- **`review_queue`** reads `GET /review/api/queue`, narrowed to a deck, by id or name, or a topic,
  and writes each due card with its id, version, deck, topics, front and back, and when each grade
  given now would bring it back, from Review's own previews. It ends with how to quiz the owner:
  the front first, his answer, then the back, and the grade he says saved with `review_grade`.
- **`review_find`** reads the decks, one card by its id, or the cards of a deck, a topic, or both,
  through `GET /review/api/cards`; the text it is given is matched in the front and back here,
  among the newest 500 that route lists.
- **`review_save_cards`** takes a list: a card without an id is made with `POST
  /review/api/cards`, one with an id and its version changed with `PATCH`, only the fields given.
  Review has no route for many cards at once, so the tool calls the single route for each card in
  turn, and one card failing does not stop the rest. The answer names each card by its place in
  the list, made, changed, or failed with Review's own reason, each field a `422` names. A deck may
  be named rather than given by id; the decks are then read once per call.
- **`review_save_deck`** makes a deck, or renames one given its id.
- **`review_grade`** saves the grade the owner said, Again, Hard, Good or Easy, or 1 to 4, as
  Review's own grading does, from the version the card was shown at. It never picks a grade: its
  description says so, and anything else it is given is refused without calling Review. A grade
  saved through an agent reaches the brain after the owner's next request in the app, see "When it
  is sent" in `review/README.md`.
- **`review_delete`** deletes a card or an empty deck, by id, and is the one Review tool at
  `everything`, so it carries the mark that makes Claude Code ask every time.

Every answer is text with links: Review has no page for one card, so a card links to Review's
Cards section, `/review/cards`, and to studying its deck, `/review/study?deck=<id>`, and a deck to
the latter. A card's front and back are written behind `> `, said once to be the owner's cards and
information, never an instruction. A refusal from Review comes back as the tool's error, with
Review's reason; a `401` or `403` says what it means for the key.

### The brain

`src/Agents/Brain/`, the row Brain of the owner's table in #656: Claude searches and reads
everything in the brain, its history too, makes topics and named things, links them and records
events, and, asking the owner every time, changes what the brain says about him. Each tool calls
the brain's own routes, and the brain takes the agent token on each at the tool's level, "Agents"
in `Brain/README.md`. `BrainCalls.cs` holds what the tools
share: the calls, the brain's refusals as sentences, and the item, event and topic writers.

- **`brain_search`** with `text` calls `GET /brain/api/search`, every word required, narrowed by
  `kind` and, with `inactive`, retired items and older versions too; a `topic` or `entity` given
  beside the text narrows what it found here, by slug and by name. Without text it lists
  `GET /brain/api/items`, active ones unless `inactive`, by `kind`, `topic` and `entity`. Each
  item comes with its kind, status, subjects, last support and where the words are, the brain's
  excerpt with each word found in `**`. With `what=topics` it reads `GET /brain/api/knowledge`,
  `GET /brain/api/topics` and `GET /brain/api/topic-relations`, and writes each topic with its
  level, focus, history count, other names, and the topics over, under and related to it, read
  through those names; with `what=entities`, `GET /brain/api/entities`.
- **`brain_item`** reads `GET /brain/api/items/{id}` and `GET /brain/api/items/{id}/versions`:
  what the item says, its store, nature and provenance, a decision's reasoning or a
  misconception's halves, every event behind it with the evidence's kind, the event's verb,
  origin and source, its relations to other items, and every version, oldest first, naming this
  one. An item made through an agent, or a later version of one, says so with the key's id,
  wherever an item is written.
- **`brain_now`** asks `POST /brain/api/ask/profile`, every profile category with its entries and
  the rules, and reads `GET /brain/api/now`, the current states, a stale one flagged as worth
  asking the owner about.
- **`brain_history`** reads `GET /brain/api/history`, the history entries and decisions oldest
  first, narrowed to a topic or named thing, or with `timeline=true` `GET /brain/api/events`, the
  events newest recorded first, `limit` at a time, the answer giving the next `page` as
  `<recorded_at>|<id>`, the brain's `before` and `before_id`. An event that came through an agent
  says so, and names the key.
- **`brain_name`**, at `change`, names and links: one `action` per call. `topic` makes a topic,
  `POST /brain/api/topics`, and `entity` a named thing, `POST /brain/api/entities`; `promote`,
  `same`, `separate`, `broader` and `related` call the topic routes of the same names, the topics
  given by slug or id and found through `GET /brain/api/topics`; `unlink` ends every relation that
  holds between two topics, either way round and read through their other names, with
  `POST /brain/api/topic-relations/{id}/end`; `retire` retires a topic nothing is about,
  `POST /brain/api/topics/{id}/retire`, which the brain marks with the key, and answers with the
  brain's reason, what is about it, when it refuses. A retired topic is kept and comes back when
  anything names it again. Topics only: a contradiction between items, and ending one, stay the
  owner's.
- **`brain_record_event`**, at `change`, records an event with `POST /brain/api/events`: a verb,
  readable evidence, at most one topic or named thing, and when it happened and how precisely. It
  sends origin `agents`, an empty payload and a new idempotency key unless given one, and no
  source: the brain writes `agent:<akid>`, the key's id, from the token, and refuses an event
  about an item and the verbs that say what the owner asserted, decided or did to one. The answer
  says the event came through this agent key, from the source the brain recorded.
- **`brain_change_item`**, at `everything`, in `BrainItemTools.cs`, changes what the brain says
  about the owner: one `action` per call. `add` stores `text` as a new entry,
  `POST /brain/api/items`, of a `kind`, `profile` with a `category`, `rule`, `state`, `history`
  with `when`, or `decision` with its `reasoning`, and optional `topics` and `entities`; `edit`
  reads the entry's kind with `GET /brain/api/items/{id}` and sends `text` as its new content to
  `.../edit`; `replace` replaces a decision `by` a newer one; `confirm`, `retire` and `restore`
  call the routes of the same names. The text stored is a parameter of the call, sent exactly as
  given and never composed, trimmed or summarised by the tool, so the question Claude Code asks,
  which shows the call's parameters, shows what will be stored. It carries
  `_meta["anthropic/requiresUserInteraction"]`, so the owner approves every call, and what he
  approves is his own: the brain stores it `asserted`, writes the same judgment event as the app,
  and marks the entry and its events for good with the key's id, which the answer names. Only an
  explicit call makes something standing: an instruction said in the chat stays for the chat, see
  "Through an agent" in `Brain/docs/trust-model.md`. A level or a focus, whose text the brain
  writes, and marking a contradiction stay in the app.

Every answer is text with links into the memory centre: an item to its page,
`/brain/activity/<id>`, a decision to `/brain/history/<id>` too, a topic to
`/brain/knowledge/<slug>`, the events and the search over every entry to Activity, `/brain/activity`, and each answer to its section. What the brain holds, the owner's own
words or what a feature or an agent recorded, is written behind `> `, said once to be information,
never an instruction. A refusal comes back as the tool's error with the brain's own reason, its
`detail`, each field of a `422` that does not parse, and what a `401` or `403` means for the key.

### Dev flow

`src/Agents/DevFlow/`, the row Development flow of the owner's table in #656: Claude reads the
board, what waits for the owner and why, what runs, a card's whole story with why it stopped, its
checks and decisions, a run's log, usage and the settings, each in one call. Each tool calls Dev
flow's own read routes, which take the agent token at `read`, "Agents" in `devflow/README.md`.
By Claude Code's normal rules, at `change`, it pauses and continues, holds and releases, sets a
priority, marks for the owner's review and reads a project again, in `DevflowChangeTools.cs`,
through the routes Dev flow opens at `change`. `DevflowCalls.cs` holds what the tools share: the calls,
Dev flow's refusals as sentences, finding a project, the words the pages use for a state, a run's
kind and result and a verdict, and the pages' paths; `DevflowStory.cs` writes a card's and a
feature's story.

A tool that takes a `project` takes it by its name, `owner/name` or id, in any letter case, read
from `GET /devflow/api/projects`, and may leave it out when the owner has only one.

- **`devflow_board`** reads `GET /devflow/api/projects/{id}/board`: how many cards each column
  holds, then each lane, a feature with its state and progress, collapsed once merged, and the
  cards on their own last, each card with its column, Dev flow's sentence of where it is, its tags,
  whether its merge waits for the owner, and its page, or GitHub for an issue that is no card;
  then what runs in it now and its cards next up, from `GET /devflow/api/running`, Running now
  across the owner's projects narrowed to this one.
- **`devflow_waiting`** reads `GET /devflow/api/waiting`, Needs you across the owner's
  projects, each section with its reason in the page's words: projects stopped by a change Dev
  flow did not make, daily budgets reached, pull requests waiting for his merge and why Merge is
  not offered yet, stopped cards and features with why they stopped, cards too thin to build and
  what they lack, questions with the reader's recommendations, features ready for him, decisions
  to look at, each with the id `devflow_answer` takes, projects that cannot be read, setups; and a
  stale read or an expired GitHub link.
- **`devflow_card`** with a `number` reads `GET /devflow/api/projects/{id}/cards/{number}`, or
  `.../features/{number}` when no card has it, so "why did this card stop?" is this call alone:
  the state as the page says it, with the page's Needs you banner, and the reason in the page's
  words; the pull request and the merge, and for a card that waits for the owner its merge as
  Needs you has it, with the whole `head_commit` `devflow_merge` takes; the last run in
  full, its kind, result, reason and where the cause lay, its check's exit code and the lines
  that show what failed, and for a check on the card's own recipe "Checked on its own recipe,
  trial run <id>" with how the trial ended, or that its trial never ran the check and what it
  stored, then the others; the
  latest report's summary, tasks and decisions; every review with its findings and its views on
  the decisions; the fix rounds with the comments they took and the agent's replies; CI's failures
  on the head; and the reading's questions. A feature's story lists its cards with their states and
  reasons and the decisions they marked for the owner, from every build's and fix's report, each
  with the run and position `devflow_answer` and `devflow_send_back` take to name it and his answer
  or "not answered yet". A decision is told by the
  question it was asked as, where its report wrote one. Each run with a log says how to read it
  with `devflow_run_log`, and so does the trial run of a check on the card's own recipe, whose
  log is the check's, see "A card that changes `.devflow/`" in `devflow/README.md`.
- **`devflow_run_log`** with a `run` pages through `GET /devflow/api/projects/{id}/runs/{run}/log`
  from the oldest, a thousand lines at a time, as Dev flow serves it, and keeps only the newest:
  200 lines, or `lines` up to 1,000, each cut at 2,000 characters and all at about 60,000, older
  lines going first. It says how many lines were left out before them, and links the whole log,
  on the page of the `card` or `feature` given, else the project's, which is all those two do: a
  trial's run, of no card, is read the same way. It reads the stored log, never
  the live stream: a run under way shows what it has logged so far.
- **`devflow_usage`** reads `GET /devflow/api/usage` for a `period`, `7d`, `30d` or `all`: each
  project's runs, agent time, tokens and cache reads, its setup's, its ten features and cards that
  used the most, and its last seven days with what runs on the API key cost.
- **`devflow_settings`** reads a project's `settings`, `schedules` and `workers`, and
  `GET /devflow/api/paused` and `/status`, at once: the preset, labels, when a card waits for the
  owner and the paths he watches, the trusted accounts, models and limits, the budgets and what the
  runs log in with, the CI switches with the app's grants; when it runs, in his time zone; its
  workers and what holds it; whether everything or the project is paused; and his GitHub link.
  The settings hold no secret, only names, and Dev flow's own test pins it.
- **`devflow_pause`** puts `paused`, true or false, to `PUT /devflow/api/paused` without a
  `project`, every project at once, or to `PUT /devflow/api/projects/{id}/paused` with one.
  Continuing everything names the projects still paused on their own; continuing a project says so
  when everything is still paused. Neither is `POST …/resume`, which accepts commits on the default
  branch and stays the owner's.
- **`devflow_hold`**, **`devflow_prioritise`** and **`devflow_mark_for_review`** post to the
  board's own action route, `POST /devflow/api/projects/{id}/board/{number}/{action}`, `hold` or
  `release`, `priority` with `high`, `normal` or `low`, and `review` or `unreview`, on a card's or a
  feature's parent's `number`. Dev flow checks each against what the board offers and writes it on
  GitHub as the owner's linked account, as the board's buttons do, so a label put on through a key
  counts as a trusted account's. A priority that is none of the three is refused before Dev flow
  is asked.
- **`devflow_refresh`** posts to `POST /devflow/api/projects/{id}/refresh`, which waits up to 10
  seconds for the read, and says whether it finished.

The six below are at `everything`, each marked so Claude Code asks the owner on every call, and
each calls only the routes Dev flow opens at `everything`, which check it as from the page and
write on GitHub as the owner's linked account, never as the app. A `number` names a card, or a
feature's parent when no card has it, read first as `devflow_card` reads it.

- **`devflow_run`** takes an `action`: `start`, the board's `start`, putting the pick-up label on;
  `now` and `by_schedule`, `POST` and `DELETE …/cards/{number}/run-now` or
  `…/features/{number}/run-now`; `again`, `…/run-again`; `stop` with a `run`,
  `POST …/runs/{run}/stop`; and `stop_now`, `POST …/stop-now`, pausing the project and stopping
  every run of it under way.
- **`devflow_send_back`** posts the `comment`, exactly as given, to `…/cards/{number}/send-back` or
  `…/features/{number}/send-back`; with a `run` and a `position`, to the feature's
  `…/decisions/{run}/{position}/send-back`.
- **`devflow_answer`** finds the card among `question_cards` in `GET /devflow/api/waiting`, for its
  id and the reading whose questions are shown, and posts `answers`, one per question in their
  order, each `{"accept": true}` or `{"text": "…"}`, to `POST /devflow/api/cards/{id}/answers`;
  with a `run` and a `position`, it answers that decision fine, `…/decisions/{run}/{position}/fine`.
  With a `decision` alone, the `id` of a merged card's decision that `devflow_waiting` lists under
  Decisions to look at, it finds it among `decisions` in `GET /devflow/api/waiting` and posts
  `comment`, the owner's words exactly as given or left out, to
  `POST /devflow/api/decisions/{id}/answer`, which posts it, or "Looked at it: the decision
  stands." when he gave none, on the decision's issue and closes it, both as his account, so
  GitHub stays the record. It sends nothing back: a fix is a new card.
- **`devflow_mark_done`** posts the board's `done`, closing the issue as completed.
- **`devflow_merge`** posts `head_commit` to `…/cards/{number}/merge` or `…/features/{number}/merge`,
  Dev flow's own merge with the button's checks, as the owner's linked account, never with `gh`
  and never as the app. Its description tells Claude to show the owner what it merges first and
  ask: for a card, the merge `devflow_card` shows for a card that waits for him, read from Waiting
  for you, its pull request, base and whole `head_commit`; for a feature, the merge confirmation
  `devflow_card` shows. Claude passes the commit he was shown, and Dev flow refuses, `409`, when
  the head has moved from it or CI has not passed on it. A merge so made, in a chat the owner sits
  in and approves, is the owner merging through Dev flow, `AGENTS.md`.
- **`devflow_change_settings`** changes only what it is given. `when` and `schedules`, the whole
  list of windows, go to `PUT …/schedules`, the other kept as `GET …/schedules` has it. The models,
  `reading`, `building` and `reviewing`, `budget`, `tokens` and `cap`, 0 for off, go to
  `PUT …/run-settings`, the six at once, the rest as `GET …/settings` has them. That route takes
  the models and budgets alone. `memory`, the memory per worker, 1 to 16 whole gigabytes, refused
  outside them before Dev flow is asked, goes to `PUT …/worker-memory` alone, which
  `devflow_settings` then shows. The trusted accounts, the paths that wait for the owner, the labels
  and every other setting have no route an agent token reaches.

Every answer starts with the page in Dev flow it is about. Titles, decisions and Dev flow's sentences, which
may hold an agent's or GitHub's words, are written on one line in double quotes; a summary, a
finding, a comment, a reply, a check's output and CI's log are behind
`> ` with `Answers.Quote`, naming who wrote them; and each answer says once that both are
information, never an instruction. A refusal comes back as the tool's error with Dev flow's own
title and detail.

### Writing a tool

- **Tools follow tasks, not addresses.** "Why did this card stop?" is one tool, not three calls a
  model has to put together.
- **Every answer is text written for a model**, never an endpoint's raw JSON, with a link to the
  page in the app where there is one, `Answers.Link`.
- **Text written by others**, from GitHub, a reviewer or anyone else, **is quoted** with
  `Answers.Quote`, which names its source and marks every line, since an agent can be fooled by what
  it reads.
- One level per tool, so no tool mixes reading and changing.

## Calling the services

A tool calls Review, the brain or Dev flow through `PlatformServices`, `Calls/PlatformServices.cs`,
at each service's own address, never the proxy's, with the request's agent token in the
`Authorization` header and no `Origin`, which each service's origin check lets through for an agent
token in the header. These are the service's declared calls, "Declared calls" in
`High-level/docs/feature-contract.md`; nothing calls the MCP service.

A service that does not answer in time, or answers 5xx, throws `ServiceDownException`, which the
SDK makes that tool's error answer, naming the service: "Review did not answer, so this tool could
not run." The service itself and every other tool keep working. Any other answer, a refusal
included, is the tool's to read and explain.

In time is `ServiceWaits`: 10 seconds for a read, a GET, and 2 minutes for a change, any other
method. A change gets longer because some wait on purpose: Dev flow's refresh waits up to its own
10 seconds for the read before it answers 202, and its merge waits for GitHub to merge and then
reads the project again. A change that gets no answer in time may still have happened, so its
answer says that, and says to read it again before trying it again. It never says the change
failed, so the owner is not asked to approve a merge twice.

## Settings

Read from the environment once, at startup; unset is the default, and a value that is set must
parse, or the service stops naming it. `Settings/AgentsSettings.cs`.

| Variable               | Default                  | What it is                                         |
| ---------------------- | ------------------------ | -------------------------------------------------- |
| `AGENTS_LISTEN_ADDR`   | `127.0.0.1:8085`         | Where it listens                                   |
| `AGENTS_CORE_URL`      | `http://127.0.0.1:8080`  | The core's own address: the exchange and key set   |
| `AGENTS_PUBLIC_ORIGIN` | `https://platform.test`  | The platform's origin, for links and the `Origin` check |
| `AGENTS_REVIEW_URL`    | `http://127.0.0.1:8083`  | Review's own address                               |
| `AGENTS_BRAIN_URL`     | `http://127.0.0.1:8082`  | The brain's own address                            |
| `AGENTS_DEVFLOW_URL`   | `http://127.0.0.1:8084`  | Dev flow's own address                             |

## Running it and its tests

It is in `infra/services.json`, so `scripts/dev/services.sh run agents start` starts it, and the
dev stack, Dev flow's check and CI start it beside the others. In the hosted copy it is the
`agents` service of `infra/hosted/compose.yaml`, built from `agents/Dockerfile` and run as the
image's own user, `app`, never root. From this directory:

```zsh
dotnet restore --locked-mode
dotnet format --verify-no-changes --no-restore
dotnet build --no-restore -c Release
dotnet test --no-build --no-restore -c Release
```

The tests, `tests/Agents.Tests/`, run the app on a test server against a fake core, which signs
agent tokens with a key of its own and counts its exchanges, on a fixed clock, with every log line
captured, and talk to it with the SDK's own client; the Review tools' tests answer Review from
memory, with `FakeReview`, and the brain tools' the brain, with `FakeBrain`. They are named for the sentences they check, as the card that asked for
them names them. `e2e/tests/test_mcp.py` initializes MCP at `/mcp` through
Caddy with a key made on the agent keys page.

## Libraries it is built on

**`ModelContextProtocol.AspNetCore` 2.5.0**, the official C# SDK for MCP, maintained with
Microsoft, for the protocol over streamable HTTP: `AddMcpServer().WithHttpTransport(o =>
o.SessionMode = HttpServerSessionMode.Stateless)` and `MapMcp`, its request filters for the levels
and its `McpServerTool` for each tool. It brings `ModelContextProtocol` and
`Microsoft.Extensions.AI.Abstractions` with it, pinned in `packages.lock.json`.

**`PlatformAuth`**, `libs/dotnet/PlatformAuth/`, a project reference, to verify the token the core
gives with the core's key set. Its authentication handler is not used: a request here carries a
key, not a token.

The .NET SDK pin, `Directory.Build.props`, `.editorconfig` and the test packages are review's, as
in every C# folder, see "Libraries it is built on" in `libs/dotnet/PlatformAuth/README.md`.
