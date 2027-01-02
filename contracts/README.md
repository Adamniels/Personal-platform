# contracts

Contract fixtures: bytes that two services written in different languages are both tested
against, so drift between them fails a test instead of a request. They belong to neither service,
which is why they live here rather than in either one's directory. This is the one shared place
"One repository" in `High-level/docs/platform-architecture.md` names, and the rule that no service
imports from another service's directory still holds: a fixture is data that tests read, never
code. `scripts/ci/changed-areas.sh` maps a change in each folder here to those who read it, and a
folder it has no rule for runs everything, so a new contract needs a rule there:

| Folder | Runs |
|---|---|
| `token/` | the core, canary, the brain, the libraries, every C# service, the whole browser suite |
| `display/` | the core, canary, every C# service, the whole browser suite |
| `brain/` | the brain, Review, the frontends, and the browser tests of the brain and Review |
| `review/` | Review, the frontends, and Review's browser tests |
| `devflow/` | Dev flow, the frontends, and Dev flow's browser tests |
| `github/` | Dev flow's C# tests |
| `notifications/` | the notification service, Dev flow, the frontends, and the browser tests of both |
| this README | nothing |

The browser tests of a service are the files its `e2e` globs in `infra/services.json` match and
the ones every page shares, as `scripts/dev/e2e-scope.sh` picks them.

**Everything here is public material only.** A fixture holds what any verifier may see, tokens and
public keys, never a private key. The token fixture is signed with the RFC 8037 Appendix A test
seed, a published test vector that signs nothing real, and that seed is a constant in the core's
test, never a file, see "The signing key" in `Core/docs/core-architecture.md`.

## token/

The access token as the core produces it for fixed inputs:

- `token.jwt`: the token, with no trailing newline.
- `jwks.json`: the key set exactly as `GET /.well-known/jwks.json` serves it for the fixture's
  key, pretty printed, with a trailing newline.
- `claims.json`: the token's `sub`, `sid`, `jti`, `iat` and `exp`, and the `kid` in its header,
  so a verifier's test knows what to expect and which time to verify at.
- `agent-token.jwt`: an agent's token, signed by the same fixture key, with no trailing newline.
  Its claims are `sub`, `akid`, `lvl`, `jti`, `iat` and `exp`, with no `sid`, its level is
  `change`, the middle one, so a test can show a route it reaches and one it does not, and it lives
  the five minutes an agent token lives. See "A third way, an agent's token" in
  `High-level/docs/feature-contract.md`.
- `agent-claims.json`: the agent token's `sub`, `akid`, `lvl`, `jti`, `iat` and `exp`, and the
  `kid` in its header, as `claims.json` is for the user's token.

The core's test, `Core/tests/token_contract.rs`, checks that the core still produces these bytes
exactly, and that the token verifies at its `iat` and at `exp + 5` and is refused as expired at
`exp + 6`, the agent token included, read with its key id and level and no session. On the other
side, `platform-auth`, the one verifier every Python service installs,
verifies `token.jwt` against `jwks.json` at the same times in its `tests/test_verify.py`, and its
key cache reads `jwks.json` as the core serves it in `tests/test_keys.py`, see
`libs/python/platform-auth/README.md`. The brain's `tests/test_whoami.py` sends the token, and
tokens made from it, through its own route. `PlatformAuth`, the C# verifier, does the same in its
`VerifyTests` and `KeyCacheTests`, see `libs/dotnet/PlatformAuth/README.md`. A feature in another
language verifies them with that language's library. Both libraries also verify
`agent-token.jwt` and read its key id and level, in `test_verify.py` and `VerifyTests`, and refuse
it on every route that does not name the level it requires, in `test_auth.py` and `EdgeTests`.

Ed25519 signatures are deterministic, so the same inputs give the same bytes every time. A change
that alters them, a dependency reordering the header included, fails the core's test. That is the
point: the fixture is regenerated on purpose and its diff reviewed. From `Core/`:

```zsh
UPDATE_CONTRACTS=1 cargo test --test token_contract
```

Without the variable the test only compares, and a missing or different file fails it.

## display/

A feature's display data for the front page, one file per feature that has any, named after it.
Why each feature's shape is its own, and why it is still a contract, is in "What a feature
exposes for the front page" in `Core/docs/core-architecture.md`.

- `canary.json`: canary's data, an example response, pretty printed, with a trailing newline.
  Canary's `tests/test_display.py` checks that its real response has the same keys, each with the
  same JSON type; the values differ per request, so they are not compared. Home no longer shows
  canary, and the registry names no display endpoint for it, so the core has no card for it:
  `a_feature_the_core_has_no_card_for_is_unavailable` in `Core/src/cards.rs` reads it as a
  feature with none.
- `review.json`: review's data, an example response, pretty printed, with a trailing newline.
  Review's `DisplayTests.TheResponseMatchesTheCommittedFixture` checks that its real response has
  the same keys, each with the same JSON type, those of a deck in `decks` included. The core reads
  it into `ReviewCard` in `the_committed_review_fixture_reads_into_the_card` in
  `Core/src/cards.rs`.
- `devflow.json`: Dev flow's data, an example response, pretty printed, with a trailing newline:
  `needs`, its `count` and its `first` items, each with a `kind` from a fixed list, then the
  projects and the flags, then `workers`, a box per project, its `project`, `path` and `next`, and
  its `rows`, each a `state` from a fixed list, its `count`, a `reason` and what it is `doing` by
  name, a `title` and `feature` as given, `since` and `until` in RFC 3339 in the offset of the
  user's zone, and the `path` it leads to. Last `recent`, each line a `kind` from a fixed list, its
  `count`, its `title`, null for cards merged on their own, its `project`, `at` in RFC 3339 in the
  offset of the user's zone and its `path`; and `week`, seven days, each its `day` as `2026-12-27`
  and its `cards`. Dev flow's `DisplayTests.TheResponseMatchesTheCommittedFixture` checks
  that its real response has the same keys, each with the same JSON type, those of an item in
  `needs.first`, of the first box's first row, a worker never heard from, so its times are null,
  and of the first line of `recent`, cards merged in a feature, included. The core reads it into `DevFlowCard` in `the_fixture_reads_into_the_card`
  in `Core/src/cards.rs`, and refuses a kind, a kind of what happened or a state that is not on its list, while a reason
  it does not know yet still reads, as a hold it cannot name.

Each file is written by hand and changed together with the feature that serves it.

## brain/

The brain's HTTP schema, what every caller of the brain is written against.

- `openapi.json`: the OpenAPI document the brain's app generates, `app.openapi()`, with keys
  sorted, a two space indent and a trailing newline.

The brain's `tests/test_contract.py` checks that the app still generates exactly these bytes, so a
change to a route, a model or a route's docstring, which becomes its `description`, fails the test
until the file is regenerated on purpose and its diff reviewed. From `Brain/`:

```zsh
UPDATE_CONTRACTS=1 uv run pytest tests/test_contract.py
```

Without the variable the test only compares, and a missing or different file fails it. The pages
that call the brain generate their types from this file: the memory centre's, and review's for the
brain's topics, `review/web/src/api/brain-schema.d.ts`, whose `schema.test.ts` fails when it is
stale. After regenerating this file, run `npm run generate:api` in `review/web/` as well, see "The
data, and the brain's topics" in `review/README.md`.

Review's backend calls the brain too, through a client Kiota generates from this file into
`review/src/Review/Brain/Generated/`. `BrainClientTests.TheGeneratedClientIsCurrent` in review's
tests regenerates it and fails when the committed client is stale, so after regenerating this file,
regenerate that client as well, with the command in "What Review tells the brain" in
`review/README.md`.

## review/

Review's HTTP schema, what its page, and any later caller of review, is written against. Review is
C#, so this is the same pin as `brain/` in another language.

- `openapi.json`: the OpenAPI document review generates with `Microsoft.AspNetCore.OpenApi`, at
  `GET /review/api/openapi.json`, with keys sorted, a two space indent and a trailing newline. The
  route is mapped only when `REVIEW_EXPOSE_OPENAPI=1`, for the test and for regenerating this
  file, so the running service serves it nowhere.

Review's `ContractTests` check that the app still generates exactly these bytes, so a change to a
route, its summary, its description or a response type fails the test until the file is
regenerated on purpose and its diff reviewed. From `review/`:

```zsh
UPDATE_CONTRACTS=1 dotnet test --filter "FullyQualifiedName~ContractTests"
```

Without the variable the test only compares. The page's types in `review/web/src/api/schema.d.ts`
are generated from this file, and its `schema.test.ts` fails when they are stale, see
`review/README.md`.

## devflow/

Dev flow's HTTP schema, what its page, and any later caller of Dev flow, is written against. Dev
flow is C#, so this is the same pin as `review/`.

- `openapi.json`: the OpenAPI document Dev flow generates with `Microsoft.AspNetCore.OpenApi`, at
  `GET /devflow/api/openapi.json`, with keys sorted, a two space indent and a trailing newline. The
  route is mapped only when `DEVFLOW_EXPOSE_OPENAPI=1`, for the test and for regenerating this
  file, so the running service serves it nowhere.
- `project.schema.json`: the JSON Schema of a project's `.devflow/project.json`, written by hand,
  for people and editors. .NET does not validate against a schema, so `DevFlow.Protocol`'s
  `ProjectFile` reads the file by the same rules, and `ProjectFileTests` checks the two hold the
  same fields, the same required ones, and the same pattern for `url`. See "The format of
  .devflow/" in `devflow/README.md`.
- `report.schema.json`: the JSON Schema of a developer agent's report, which every job hands the
  agent, written by `DevFlow.Protocol`'s `Report.Schema()` from the type that reads a report, with a
  two space indent and a trailing newline, its fields in the type's order. Since the type writes it,
  the two hold the same fields. A decision's `question` is nullable in the type, for a report stored
  before it, and the schema has it as a string with the pattern and `maxLength` of a question,
  `ReportDecision.AskQuestion`, as `setup.schema.json` has it too. See "Jobs" in `devflow/README.md`.
- `verdict.schema.json`: the JSON Schema of a reviewer agent's verdict, which every review job hands
  the agent, written by `DevFlow.Protocol`'s `ReviewVerdict.Schema()` the same way. It has no field
  for a commit, since a verdict is for the commit the worker reviewed. See "Review" in
  `devflow/README.md`.
- `reading.schema.json`: the JSON Schema of a reader agent's reading, which every reading job hands
  the agent, written by `DevFlow.Protocol`'s `Reading.Schema()` the same way, with the note's
  `maxLength` of 4000 added. See "Jobs" in `devflow/README.md`.
- `setup.schema.json`: the JSON Schema of a setup run's report, which every setup job hands the
  agent, written by `DevFlow.Protocol`'s `SetupReport.Schema()` the same way. See "Setting up a
  project" in `devflow/README.md`.

Dev flow's `ContractTests` check that the app still generates exactly these bytes, as review's do,
and that `Report.Schema()` and `ReviewVerdict.Schema()` still write exactly `report.schema.json` and
`verdict.schema.json`; the worker's `ReadingFormTests` and `SetupFormTests` check that
`Reading.Schema()` and `SetupReport.Schema()` still write exactly `reading.schema.json` and
`setup.schema.json`.
From `devflow/`:

```zsh
UPDATE_CONTRACTS=1 dotnet test --filter "FullyQualifiedName~ContractTests"
```

Without the variable the test only compares. The page's types in
`devflow/web/src/api/schema.d.ts` are generated from this file, and its `schema.test.ts` fails when
they are stale, see `devflow/README.md`.

## notifications/

The notification service's HTTP schema, what its sources and its page are written against. The
service is C#, so this is the same pin as `review/`, and Dev flow, its first C# source, runs with a
change here.

- `openapi.json`: the OpenAPI document the service generates with `Microsoft.AspNetCore.OpenApi`, at
  `GET /notifications/api/openapi.json`, with keys sorted, a two space indent and a trailing
  newline. The route is mapped only when `NOTIFICATIONS_EXPOSE_OPENAPI=1`, for the test and for
  regenerating this file, so the running service serves it nowhere. It holds the page's routes,
  tagged `Notifications`, and the three a source calls, tagged `Sources`, under
  `/notifications/api/source/`: `PUT groups`, `POST notifications` and `DELETE waiting/{slot}`,
  each with `Authorization: Bearer ntf_…`. A source is written against these, whatever its
  language: the backup job and the release program, in shell, against the routes and their
  answers, and a C# source, Dev flow first, against the schema, through a client Kiota generates
  from it, whose `NotificationsClientTests` fail until it is regenerated after a change to the
  source routes, see "Telling the owner" in `devflow/README.md`. What each field means, its limits
  and how `id` and `slot` behave, is "How a feature sends a notification" in
  `notifications/README.md`.

The service's `ContractTests` checks that it still generates these bytes, and that the running
service serves no schema; `UPDATE_CONTRACTS=1` regenerates the file, whose diff is reviewed. See
"The schema" in `notifications/README.md`.

## github/

GitHub's own answers, which Dev flow's GitHub adapter is tested against, since no automated test
may reach GitHub. Each is read by `devflow/tests/DevFlow.Tests/GitHub/ReadTests.cs`, which checks
every field of the code host's records equals what the file holds, see "The GitHub adapter" in
`devflow/README.md`. They hold what is already in this repository's history on GitHub, and no
token.

Recorded once, on 2026 11 15, from this repository with `gh api` as the bot, from pull request 305,
"The code host seam and its fake", merged, by the bot, with a review verdict, and its merge commit
`1154137dceb065f226823ec720f1f5e55d7c205d`; each pretty printed with `jq .`:

- `pull.json`: `gh api repos/Adamniels/Personal-platform/pulls/305`.
- `pulls-open.json`: `gh api 'repos/Adamniels/Personal-platform/pulls?state=closed&per_page=2'`,
  the list the adapter reads with `state=open`, in the same shape. No pull request was open when it
  was recorded, so it holds 305 and 304, both merged.
- `issue-comments.json`: `gh api repos/Adamniels/Personal-platform/issues/305/comments`, its one
  comment, the reviewer's, with the body's first line dropped, piped through
  `jq '[.[0] | .body |= (split("\n")[1:] | join("\n"))]'`. That line is the marker the merge gate
  reads, which the agents' tooling refuses to write anywhere.
- `statuses.json`: the `statuses` array of
  `gh api repos/Adamniels/Personal-platform/commits/<sha>/status`, the combined status, whose
  entries have the shape `GET .../commits/<sha>/statuses` lists, since the runner's gh guard
  refuses any address with `statuses` in it.
- `check-runs.json`: `gh api repos/Adamniels/Personal-platform/commits/<sha>/check-runs`, trimmed
  with `jq '.check_runs |= .[0:2] | .total_count = 2'` to two runs, a success and a skipped one.

`commits-path.json` was recorded on 2026 11 17, the same way: `gh api
'repos/Adamniels/Personal-platform/commits?path=devflow/Dockerfile&per_page=1'`, the newest commit of
the default branch that changed `devflow/Dockerfile`, a commit by the bot, of which the adapter reads
`sha` to read a project's recipe at, see "Starting a worker" in `devflow/README.md`.

What handing out a job reads, read by `devflow/tests/DevFlow.Tests/GitHub/GitHubJobReadTests.cs`;
see "Jobs" in `devflow/README.md`:

- `repository.json`: recorded on 2026 11 17 for the slice "Watching main", and taken byte for byte
  from its branch, so the two slices add the same file: `gh api repos/Adamniels/Personal-platform`,
  piped through `jq 'del(.temp_clone_token)'`, since GitHub documents that field as a short lived
  credential; the repository is public and the answer held none. The adapter reads
  `default_branch`.
- `bot-user.json`, recorded on 2026 11 18 as the bot: `gh api 'users/dependabot[bot]'`, an app's bot as GitHub answers
  `GET /users/<app-slug>[bot]`, since Dev flow's own app's slug is a setting and not in this
  repository; the test renames its `login` to the test app's. The adapter reads `login` and `id`.

The app's own writes are answered with the same shapes as these reads, so four more are recorded
for them, read by `devflow/tests/DevFlow.Tests/GitHub/GitHubAppWriteTests.cs`, and checked by
`ContractTests.TheRecordedWriteAnswersHoldWhatTheAdapterReads` for every field the adapter reads.
Recorded on 2026 11 17, as the bot, with the reads below, since recording the writes themselves
would write to this repository:

- `pull-opened.json`: `gh api repos/Adamniels/Personal-platform/pulls/352`, cut with
  `jq 'del(.head.repo, .base.repo, ._links)'` as the runner's are, a pull request open, with two
  labels, when it was recorded, the shape `POST /repos/{owner}/{repo}/pulls` answers with `201`.
- `labels.json`: `gh api repos/Adamniels/Personal-platform/issues/267/labels`, the list of labels
  adding one or removing one answers with `200`.
- `issue.json`: `gh api repos/Adamniels/Personal-platform/issues/336`, an open issue, the shape
  `POST /repos/{owner}/{repo}/issues` answers with `201`. The adapter reads it as it reads an entry
  of `issues-labelled.json` below, the same fields.
- `merge.json`, written by hand from GitHub's documented `200` answer to merging a pull request,
  `sha`, `merged` and `message`.

What making a feature's branch sends and reads, for the slice "The feature's branch", read by
`devflow/tests/DevFlow.Tests/GitHub/GitHubBranchTests.cs`; see "Jobs" in `devflow/README.md`:

- `ref.json`: `gh api repos/Adamniels/Personal-platform/git/ref/heads/main`, recorded on
  2026 11 19 as the bot, `main` at `eb0521e8`, the merge of "Features and their cards"; the answer
  to the read of the branch a feature's branch is made from, of which the adapter reads
  `object.sha`.
- `ref-created.json`, written by hand from GitHub's documented `201` answer to
  `POST /repos/{owner}/{repo}/git/refs`, the same shape as `ref.json`, for a branch
  `feature-361-dev-flow-features` made at that commit, since recording it would make a branch in
  this repository. `422` with the `message` "Reference already exists", GitHub's answer for a name
  that is taken, is stubbed in the test rather than kept as a file.

What an installation has granted the app, for the slice of the setting "Agents may change CI",
read by `devflow/tests/DevFlow.Tests/GitHub/InstallationGrantTests.cs`; see `WorkflowsGranted`
under "The GitHub adapter" in `devflow/README.md`:

- `installation.json`, written by hand on 2026 11 30 from GitHub's documented `200` answer to
  `GET /app/installations/{installation_id}`, for installation 41 of a test app, with `workflows`
  `write` among its `permissions`. That address answers only as the app, with a JWT signed by the
  app's private key, which the bot does not hold, so it cannot be recorded with `gh api`. The
  adapter reads `permissions` alone; the test sets `workflows` to `read` or removes it for the other
  cases. `actions` `write` was added by hand on 2026 12 06, for the slice "The code host runs a
  commit's failed CI again", as GitHub documents the permission; `ActionsGranted` reads it from the
  same answer, and the test sets it to `read` or removes it the same way.

What running failed CI again reads, for the same slice, read by
`devflow/tests/DevFlow.Tests/GitHub/GitHubActionsTests.cs`; see `WorkflowRuns` under "The GitHub
adapter" in `devflow/README.md`:

- `workflow-runs.json`, recorded on 2026 12 06 as the bot: `gh api
  'repos/Adamniels/Personal-platform/actions/runs?head_sha=25702b070601b488642d75b66df411891a1ba11e'`,
  piped through `jq 'del(.workflow_runs[].repository, .workflow_runs[].head_repository)'`, the two
  long objects the adapter does not read. The commit is a merge to `main` whose one run, `CI`,
  failed on its first attempt. The adapter reads `id`, `name`, `status`, `conclusion` and
  `run_attempt`; the test makes a second page from it for the other cases. Running failed jobs
  again answers `201` with no body, so nothing is recorded for it.
- `workflow-jobs.json`, written on 2026 12 19 in the shape GitHub documents for `GET
  /repos/{owner}/{repo}/actions/runs/{run_id}/jobs?filter=latest`, for the recorded run above,
  since the worker that added it does not reach GitHub: the run's jobs `changes`, which passed,
  and `dotnet (devflow)` and `ci-ok`, which failed. Recording it as the bot, with `gh api
  'repos/Adamniels/Personal-platform/actions/runs/47097112054/jobs?filter=latest'`, replaces it.
  The adapter reads `id`, `name`, `conclusion` and `html_url`; the test makes other runs' jobs
  from it. A job's log, `GET /repos/{owner}/{repo}/actions/jobs/{job_id}/logs`, answers `302` to
  a short lived address on GitHub's storage, whose plain text nothing here records.

What handing out a conflict reads, for the slice "Resolving a conflict", read by
`devflow/tests/DevFlow.Tests/GitHub/GitHubJobReadTests.cs`; see "A conflict" in
`devflow/README.md`:

- `compare.json`, recorded on 2026 11 20 as the bot: `gh api
  'repos/Adamniels/Personal-platform/compare/e437065c9ae0bd12e33d638268ef827aacace112...812a7cf8b9afa1482500f8c480ad2b00399af025'`,
  `main` before and after "Bringing main in, and the feature's pull request" merged, piped through
  `jq '{url, status, ahead_by, behind_by, total_commits, merge_base_commit: {sha: .merge_base_commit.sha}, commits: [.commits[0] | {sha}], files: [.files[0:3][] | del(.patch)]}'`,
  cut to one commit and its first three files without their patches. The adapter asks with
  `per_page=1`, since it reads no commit, and reads each file's `filename`.
- `pull-files.json`, recorded on 2026 11 21 as the bot for the slice "Sometimes": `gh api
  'repos/Adamniels/Personal-platform/pulls/286/files?per_page=100'`, the redesign's foundation,
  piped through `jq '[.[0], (.[] | select(.status == "renamed")), (.[] | select(.status == "added"))][0:3] | map(del(.patch))'`,
  cut to its first file, its one rename and its first added file, without their patches. GitHub
  writes `previous_filename` only on a rename. The adapter asks with `per_page=100`, follows `Link`
  to the end, and reads each file's `filename` and `previous_filename`, read by
  `devflow/tests/DevFlow.Tests/GitHub/GitHubPullFilesTests.cs`.

What bringing one branch into another answers, for the slice "Bringing main in, and the feature's
pull request", read by `devflow/tests/DevFlow.Tests/GitHub/GitHubBranchMergeTests.cs`; see "The end
of a feature" in `devflow/README.md`:

- `branch-merge.json`, written by hand on 2026 11 20 from GitHub's documented `201` answer to
  `POST /repos/{owner}/{repo}/merges`, a commit, since recording it would make a merge commit in
  this repository: `main` brought into `feature-361-dev-flow-features` with the message Dev flow
  writes, by the app, its two `parents` the feature branch's head and `main` at `e437065c`. The ids
  of the merge commit, its tree and the first parent are made up. The adapter reads `sha` and
  `parents[1].sha`, the commit brought in, and
  `ContractTests.TheRecordedWriteAnswersHoldWhatTheAdapterReads` checks both are there. `204`,
  nothing to bring in, and `409`, a conflict, have no body worth keeping and are stubbed in the
  test.

The answer to commenting as the app is the first entry of `issue-comments.json`, the same shape.

What watching a project's default branch reads was recorded on 2026 11 17, as the bot, read by
`devflow/tests/DevFlow.Tests/GitHub/GitHubActivityTests.cs`; see "Watching branches" in
`devflow/README.md`:

- `repository.json`, the same file handing out a job reads, described above; the watch reads
  `default_branch` from it too.
- `activity.json`: `gh api 'repos/Adamniels/Personal-platform/activity?ref=main&per_page=3'`, the
  three newest changes to `main`, each a merged pull request, one by the bot and two by the owner,
  newest first; the adapter asks for `per_page=100`, in the same shape.

GitHub answered the activity with a weak `ETag` and a `Link` header whose `next` carries an
`after` cursor, which `GitHubActivityTests` stubs, since the recorded file is the body alone.

What picking cards reads was recorded on 2026 11 17 the same way, read by
`devflow/tests/DevFlow.Tests/GitHub/GitHubIssueTests.cs`; see "Cards" in `devflow/README.md`. The
two REST answers have each `body` cut to its first line with
`jq 'map(.body |= (if . == null then . else (split("\n")[0]) end))'`, since the adapter keeps a
body as it is and the full ones are long:

- `issues-labelled.json`: `gh api 'repos/Adamniels/Personal-platform/issues?state=open&per_page=2'`,
  the list the adapter reads with `labels=<the pick-up label>`, in the same shape. No issue carried
  a label when it was recorded, so it holds the two newest open ones: 353, a pull request, which
  GitHub marks with a `pull_request` field, and 347, an issue. The adapter reads `number`, `title`,
  `user.login`, `labels[].name`, `body`, `html_url`, `created_at` and whether `pull_request` is
  there.
- `issue-blocked-by.json`: `gh api repos/Adamniels/Personal-platform/issues/339/dependencies/blocked_by`,
  the four issues 339 is blocked by, two open and two closed, of which the adapter reads `number`,
  `state`, `html_url`, `repository.name` and `repository.owner.login`.
- `issue-edits.json`: `gh api graphql` with the query `GitHubCodeHost.EditsQuery` in
  `devflow/src/DevFlow/CodeHost/GitHub/GitHubCodeHost.Issues.cs`, exactly, and `owner`
  `Adamniels`, `name` `Personal-platform`, `number` 4 and both `with` variables true: issue 4's two
  body edits, the first version among them, and its one change of title.
- `sub-issues.json`, recorded on 2026 11 19 the same way for the slice "Features and their cards",
  read by `devflow/tests/DevFlow.Tests/GitHub/GitHubSubIssueTests.cs`:
  `gh api 'repos/Adamniels/Personal-platform/issues/330/sub_issues?per_page=100'`, the ten
  sub-issues of 330, the feature "Dev flow: one card, end to end", all closed, in GitHub's order.
  Each `body` is cut to its first line as above, and each `repository` to the fields the adapter
  reads and its identity, with
  `jq 'map((.body |= (if . == null then . else (split("\n")[0]) end)) | (.repository |= {id, name, full_name, owner: {login: .owner.login, id: .owner.id}}))'`,
  since the full repository is repeated in each and long. The adapter reads `number`, `title`,
  `body`, `state`, `user.login`, `labels[].name`, `created_at`, `html_url`, `repository.name`,
  `repository.owner.login` and whether `pull_request` is there.
- `issue-edits-not-found.json`: the same query for issue 99999, which does not exist, GraphQL's
  `200` with `issue` null and an error of type `NOT_FOUND`.
- `issue-label-events.json`, recorded on 2026 11 21 for the slice "Who changes a label": `gh api
  graphql` with the query `GitHubCodeHost.LabelEventsQuery` in the same file, exactly, and `owner`
  `cli`, `name` `cli`, `number` 15122, formatted with `python3 -m json.tool --indent 2`. It is
  GitHub's own CLI's public repository, since no issue in this one has ever had a label put on or
  taken off: issue 15122's three label events, two put on and one taken off, each by a different
  bot, oldest first. The adapter reads `__typename`, `createdAt`, `actor.login` and `label.name`, and
  the same `NOT_FOUND` answer above for an issue that is not there.
- `issues-open.json` and `issues-closed.json`, recorded on 2026 12 03 for the slice "Dev flow reads
  every open issue": `gh api graphql` with the query `GitHubCodeHost.IssuesQuery` in the same file,
  exactly, and `owner` `Adamniels`, `name` `Personal-platform`, the one with `states` `[OPEN]` and
  no `since`, the other with `states` `[CLOSED]` and `since` `2026-11-18T23:00:00Z`, the start of
  the Stockholm day 14 days back. Each answer was one page, of 27 issues and of 96, cut to three
  with `jq '.data.repository.issues.nodes |= map(select(.number == 567 or .number == 562 or .number == 542))'`
  and `jq '.data.repository.issues.nodes |= map(select(.number == 541 or .number == 516 or .number == 407))'`,
  `pageInfo` kept as GitHub answered it: open, 567, an owner's step with a parent, 562, a parent
  with five sub-issues, and 542, without a label; closed, 541, 516, a parent with eleven
  sub-issues, and 407, the only one with an assignee. GraphQL's `repository.issues` lists issues
  alone: 90 pull requests were closed in the closed answer's window, and none of their numbers is
  among its 96. The adapter reads `number`, `title`, `url`, `closedAt`, `labels.nodes[].name`,
  `parent.number`, `subIssuesSummary.total` and `assignees.nodes[].login`.

`installation-token.json` is written by hand from GitHub's documented answer to
`POST /app/installations/{installation_id}/access_tokens`, with a made up token. The tests set its
`expires_at` from their clock.

Signing a person in cannot be recorded without a real authorization, so its three are written by
hand from GitHub's documented shapes, with made up values, and read by
`devflow/tests/DevFlow.Tests/GitHub/GitHubSignInTests.cs`:

- `oauth-token.json`: the answer to `POST https://github.com/login/oauth/access_token` exchanging a
  code, with expiring tokens: `access_token`, `expires_in` of eight hours, `refresh_token`,
  `refresh_token_expires_in` of six months, `scope` and `token_type`.
- `oauth-refresh.json`: the answer to the same address renewing with a refresh token, the same
  shape with new tokens.
- `user.json`: the answer to `GET /user`, a made up account, `octo-owner`, of which the adapter
  reads `login` and `id`.

Listing what a person can connect is read with their token for the app, which the bot's `gh` does
not hold, so these two are written by hand the same way, from the shapes GitHub documents, and read
by `devflow/tests/DevFlow.Tests/GitHub/GitHubConnectTests.cs`:

- `user-installations.json`: the answer to `GET /user/installations`, `total_count` and
  `installations`, two installations of a made up app, 41 on the person `octo-owner` and 52 on the
  organisation `octo-lab`, of which the adapter reads `id` and `account.login`.
- `user-installation-repositories.json`: the answer to
  `GET /user/installations/41/repositories`, `total_count`, `repository_selection` and
  `repositories`, two repositories of `octo-owner`, of which the adapter reads `id`, `name` and
  `owner.login`.

To record one again, run its command from the repository root into the file, with the same `jq`,
and run Dev flow's tests: a field GitHub renamed or dropped fails `ReadTests`.

