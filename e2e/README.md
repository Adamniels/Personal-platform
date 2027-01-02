# e2e

The platform's acceptance suite. Every planned acceptance criterion that has a UI is a test here,
written with Playwright (Python) and run against `https://platform.test`, the way a person would use
the platform. A card is not done until its criteria pass here. The same suite also runs against the
hosted copy's containers, from `infra/hosted/check.sh`, see "Against the hosted copy" below.

## Running it

The stack must be up: from `infra/`,
`docker compose up -d --wait`, the preflight; every service's migrations, through
`scripts/dev/services.sh`; every frontend built, since Caddy serves the
gallery, the brain serves the memory centre from `Brain/web/dist` and will not start without it, and the accessibility checks of the
gallery, the nav bar and the memory centre inject `design/ui/node_modules/axe-core/axe.min.js`,
from the repository root:

```zsh
for dir in $(bash scripts/ci/frontends.sh); do (cd "$dir" && npm ci && npm run build); done
```

and every service in `infra/services.json` on its port. `bash scripts/dev/gate.sh --start-platform`,
from the repository root, does all of it but the preflight, and `--stop-platform` stops the services
again. Then, from this directory:

```zsh
uv run playwright install chromium   # once
uv run pytest
uv run ruff check
uv run ruff format --check
```

With the stack down the tests fail with a connection error, which is the expected red.
Screenshots land in `screenshots/`, which is git ignored.

Dev flow shows these pictures on a card: `.devflow/project.json` names the folder in `pictures`,
and the worker takes a card's pictures from the check's own run of this suite rather than opening
a page on a fresh start, which would show the login page. So a card that changes a page has a test
that captures it, with `capture(page, name)` below, in the state the card is about. The `<name>`
part of a picture's name, without its size, is what the developer's report lists in `pictures`;
only `-desktop` and `-phone` are taken, and `-wide` is left out. See "From the project's own tests"
under "Screenshots" in `devflow/README.md`.

The agents do not run the suite by hand: CI, Dev flow's check and `scripts/dev/gate.sh` run the
tests a change can reach, the files `scripts/dev/e2e-scope.sh` picks from each service's `e2e`
globs in `infra/services.json` and the ones every page shares, by whole files and never single
tests. A change to a page runs every file of its service that photographs it, and every other file
that opens the page and takes a picture, such as `test_nav.py` around the shell. A change here
outside `tests/`, to `conftest.py` or a helper, runs the whole suite. A feature's pull request into
`main` and the nightly run on `main` run all of it.

## Running in parallel

`addopts` runs the suite on four workers (`-n 4`, pytest-xdist), each with its own browser, which
takes the suite from about 20 minutes to a fraction of it. It holds because every test signs up an
account of its own, and every feature's state, Dev flow's fake code host and fake worker included,
belongs to an account. `-n 0` runs it in one process, which a debugger needs.

A test that changes state no account owns is marked `serial`. Every serial test holds one exclusive
file lock, `platform-e2e-serial.lock` in the system's temp folder, for its whole run, fixtures
included, so no two run at once on any worker; the rest run beside them. Today that is the backup
line's two tests, which read and replace the hosted copy's one status file. A lock rather than
pytest-xdist's `xdist_group`, which 3.8.0 cannot apply under pytest 9: it renames each test's node
id in a field pytest 9 no longer reads, so the grouping silently does nothing.

CI also divides the suite over several jobs, each bringing up a stack of its own. `--part <i>/<n>`,
an option of `conftest.py`, keeps the `i`-th of `n` shares of the tests pytest collected, once the
marks have left out what the run does not run: runs of tests next to each other, so a file's tests
mostly stay in one part and its fixtures are not paid for in every part, and the shares differ by
one test at most. Every worker of a part collects the same tests in the same order, so each keeps
the same share, and a new test is always in one part. `tests/test_parts.py` holds it, with no
platform. How many parts a run takes is `scripts/ci/parts.sh`'s: four for the whole suite, or when
Dev flow's files are picked, and one for a short list of files, since each part pays about three
minutes to bring up its stack. Every part runs even when another fails, so one run shows every
failure, each is a job named such as "e2e / suite 2 of 4", and each uploads its pictures as the
artifact `screenshots-<i>-of-<n>`, since two artifacts cannot share a name. Without `--part`, as on
a worker and the gate, the whole of what was picked runs in one go.

```zsh
uv run pytest --part 2/4
```

## Fixtures

- `base_url` is the one address the suite uses: `https://platform.test` by default, set in
  `pyproject.toml`, and another with pytest's `--base-url`. The local gate passes the dev stack's
  origin, `bash scripts/dev/services.sh origin`, which carries a port where 443 is taken, see "The
  HTTPS port" in `infra/README.md`, and Dev flow's check passes its own Caddy's,
  `https://localhost:9443`. A test that needs the address takes the
  `base_url` fixture and compares against it, as in `expect(page).to_have_url(f"{base_url}/review")`;
  none spells it out, which `tests/test_base_url.py` checks, and none reads it from an environment
  variable. The browser context ignores HTTPS errors, so the suite does not depend on the laptop's
  keychain trusting Caddy's local CA, nor on the hosted check's test front's.
- `invite_code` runs the core's `invite` command and returns the code. Each test gets its own.
  `another_invite_code` is a second one, for a test that registers two accounts.
- `reset_token` is a function: `reset_token(email)` runs the core's `reset <email>` command and
  returns the token. A function rather than a value, since the account usually exists only once
  the test has registered it.
- The core's command is `cargo run -q --` in `Core/`, the dev core's. With `E2E_CORE_COMMAND` set it
  is that value instead, split as a shell would and run from the repository root with the command's
  arguments appended; `check.sh` sets it to a `docker compose ... exec -T core platform_core` into
  the hosted copy's core. Set but empty counts as unset. A command that fails or takes more than ten
  minutes fails the test, with the command line in the message.
- `backup_status` is a function: `backup_status(status)` replaces the hosted copy's backup status
  file, `/status/backup.json` in the backup's container, with `status` as JSON, for a test that needs
  the front page's backup line in a chosen state. The real file is read before and written back
  after the test. It runs two commands from the repository root, split as a shell would:
  `E2E_BACKUP_STATUS_READ`, which prints the file, and `E2E_BACKUP_STATUS_WRITE`, which writes its
  standard input to it, to a temporary file renamed over it as the backup job does. `check.sh` sets
  both to a `docker compose ... exec -T backup`; without them a test that needs the file fails
  saying so. No test helper is in the backup image.
- `release_files` is a function: `release_files(files)` writes the release program's files that
  Settings › Release reads, `available`, `status`, `history` and `log`, from a dictionary of each name and
  its text, each by renaming a temporary file into place as the program does, and removes those the
  dictionary leaves out, and the `request` the core writes with them; what the folder held is put
  back after the test. `release_request()` reads that `request`, or None, as the program would.
  The folder is the one the core reads as `CORE_RELEASES_DIR`, named here by `E2E_RELEASES_DIR`,
  which every stack the suite runs against sets, see "The test stack's releases folder"; without
  it a test that needs the folder fails saying so. A test that uses it is marked `serial`, since
  the folder is the stack's.
- `devflow_world` is a function: `devflow_world(world)` replaces Dev flow's fake code host's world
  for the account the page is logged in as, by a `PUT /devflow/api/fake/world` through the page's
  own session, with the platform's origin, so it lands in this test's account and no other. Call it
  after logging in. The world is a dictionary, the document "The fake" in `devflow/README.md`
  describes; `devflow_worlds.py` beside this file builds one, so a test says only what matters to
  it: `one_repository()` makes a world with one installation, on the repository owner's account,
  and one empty repository,
  `add_pull_request(world, number, ...)` adds a pull request with any fields the test cares about,
  its conversation, and the statuses, check runs and workflow runs on its head commit, made with
  `comment`, `status`, `check_run` and `workflow_run`, and `add_file` adds a file on a branch. `png(width, height, rgb)` makes a
  one colour PNG, with no image library. It works on the dev stack and in
  the hosted check, both of which fake GitHub. `link_github(page, base_url)` links the account's
  GitHub through the fake's sign in page, from Dev flow's Projects tab, which the page must be on,
  as connecting a repository needs. A project shows its setup steps in place of its cards until a check of
  its setup has passed: `with_setup(world)` puts a `.devflow/project.json` naming `CHECK` on the
  world's default branch, and `registered(page, base_url, project)` reads the project and has the
  fake worker, which says hello as `devflow-fake-worker`, pass that check, through
  `fake_check(page, base_url, project, exit_code, output)`, which a test of a failed check calls
  itself.
- `viewport` runs the test twice, `[desktop]` (1280x800) and `[phone]` (390x844), and sizes the page.
- `capture(page, name)` writes a full page screenshot to `screenshots/<name>-<viewport>.png` and
  returns the path. It needs the page sized by the `viewport` fixture, or set to `WIDE` (1920x1080),
  which it names `wide` and which the fixture never runs a test at.

`register_and_log_in(page, invite_code, base_url)` registers a fresh account with the code, logs in and
returns its email, ending on the front page, for a test that only needs to be logged in. Its two
halves are there for a test that logs in from somewhere else: `register(page, invite_code)` returns
the email and password and ends on the login page, not logged in, and `log_in(page, email,
password)` submits the login form the page is on, which ends wherever its return path says.

`open_section(page, label, name)` opens a section of a page by its tab's name, among the tabs
named `label`: it clicks the tab when the tab list is shown, and chooses the option when the
select that stands for more than five tabs on phone is, so a test passes at both viewports.
`sections(page, label)` is whichever of the two is shown, for a test that waits for the page to
draw. See "Tabs" in `design/ui/README.md`.

`/register` does not prefill the code from a query string, so tests fill the `code` field.

## The look checks

`look.py` beside this file holds the rules of `design/DESIGN.md` that hold on every page, as
functions a test calls on an open page once it has drawn:

- `assert_headings_are_capitals(page)`: every visible element in the heading font is in capitals at
  weight 600, hard rule 12.
- `assert_nothing_scrolls_sideways(page)`: the document does not scroll sideways, and no visible
  element whose `overflow-x` is `auto` or `scroll` has more to scroll than it shows, hard rule 13.
- `assert_active_is_inverted(page)`: no visible element with `aria-current="page"` or
  `aria-selected="true"` is marked in `--accent-border`, and each tab or nav item among them has the
  `--text` fill, hard rule 11. A selected table row or option keeps its own rule, `--info-soft`. The
  current item of an in-page breadcrumb, a `nav` named "Breadcrumb", is no nav item or tab, so it
  needs no fill, though it is still never marked in amber.
- `assert_nothing_active_is_amber(page)`: no visible element with `aria-current` or
  `aria-selected="true"`, a selected table row or option included, has a border, an outline or a
  box shadow in `--accent` or `--accent-border`, hard rules 4 and 11.

Each reads the elements inside open shadow roots too, so the nav bar is checked as a person sees
it, and fails naming the elements that break its rule.

`tests/test_look.py` runs them on every page of the platform, at desktop and phone width and in
both themes. Its list of pages, `PAGES`, is written out one entry per page with how it is opened,
so a card that adds a page adds its entry there. It opens each page in one state, as a fresh
account with one Review card due; a change that restyles a page also calls the checks on each of
the page's states, as `test_the_core_pages_follow_the_look` in `tests/test_style.py` does for the
core's pages. They are not a replacement for the page's own tests of its look, only the rules
every page shares.

## Markers

Three markers, registered in `pyproject.toml`, which runs with `--strict-markers` so a misspelt one
fails:

- `dev_stack_only(reason=...)`, for a test that cannot hold against the hosted copy. The reason says
  why. A test that fails against the containers because of the hosted shape, a file missing from an
  image or a wrong setting in the compose file, is fixed there and never marked. One test carries
  it: the front page has no backup line on the dev stack, where `CORE_BACKUP_STATUS_FILE` is unset,
  and the hosted copy sets it. So does the test that Home still shows Dev flow when it answers about
  a second late, `test_home_waits_for_a_slow_feature_on_the_test_stack`: the hosted copy keeps the
  core's 500 ms deadline and has no fake to hold Dev flow's answer.
- `hosted_only`, for a test that needs something only the hosted copy has: the backup line's tests,
  which need the backup job and its status file.
- `serial`, for a test that changes state no account owns, so no two such tests run at once; see
  "Running in parallel".

A plain `uv run pytest` runs `tests/` and `../demo/tests`, the seed's own tests, see "Its tests" in
`demo/README.md`, against the dev stack, and leaves `hosted_only` out, through `addopts`.
A `-m` on the command line replaces that one.

## The test stack's display deadline

The stack the suite runs against in Dev flow's check and in CI's `e2e` job differs from the hosted
copy in one setting of the core: `CORE_DISPLAY_DEADLINE_MS=3000`, so the front page waits 3000 ms
for each feature's display data rather than the product's 500. On a busy machine Dev flow answered
Home in up to 1351 ms, and the tiles the tests look for said "could not be reached" instead. The
tests themselves wait no longer and retry nothing; only the stack under them differs. The plain dev
stack, `gate.sh --start-platform` included, and Dev flow's own start of the platform keep 500 ms; a
run by hand on a busy machine can export the same setting before starting the core. A test that
needs a feature shown as not reached does not rely on the deadline: it makes the feature not
answer at all, and the deadline itself is the core's own tests'. See "What a feature exposes for the
front page" in `Core/docs/core-architecture.md`.

## The test stack's releases folder

Settings › Release reads the files the release program writes in a folder shared with the core,
`CORE_RELEASES_DIR`, which the plain dev stack leaves unset, so the page says it is not set up. The
stacks the suite runs against each set it to a folder of their own and give the suite the same path
as `E2E_RELEASES_DIR`, so a test can put the page in the state it is about with `release_files`:
Dev flow's check and `gate.sh` a folder in their logs, which `gate.sh --start-platform` prints,
CI's `e2e` job one under the runner's temporary folder, and `infra/hosted/check.sh` the one it
mounts into the hosted core as `/releases`. A run by hand against a stack started otherwise
exports both before starting the core. See "The release page" in `Core/docs/core-architecture.md`.

A test of the list of notifications sends one as Dev flow does, with `notify(page, id, title, path,
body, group)` from `conftest.py`: it says Dev flow's groups, the ones `demo/data/notifications.json`
holds, and sends to the account the page is logged in as, with Dev flow's key to the notification
service. The key is `E2E_NOTIFICATIONS_KEY` when set, as `infra/hosted/check.sh` sets it from its
env file, and otherwise `NOTIFICATIONS_KEY_DEVFLOW` in `infra/.env`, which the dev stack, CI and Dev
flow's check start the service with. See "The list" in `notifications/README.md`.

A test of Notification settings says the groups of a source with `say_groups(page, source)`: Dev
flow's, or with `backup` the platform's, `PLATFORM_GROUPS` in `conftest.py`, with the backup job's
key, `E2E_NOTIFICATIONS_KEY_BACKUP` when set, as `infra/hosted/check.sh` sets it, and otherwise
`NOTIFICATIONS_KEY_BACKUP` in `infra/.env`. See "What you are told about" in
`notifications/README.md`.

## Against the hosted copy

`bash infra/hosted/check.sh`, from the repository root, starts a throwaway hosted copy, runs one
`backup now` in it, and runs, from this folder, with `<exec>` standing for
`docker compose -p hostedcheck --env-file <its env file> -f infra/hosted/compose.yaml exec -T`, and
`<its releases folder>` for the folder under its temporary one that it mounts into the core as
`/releases`:

```zsh
E2E_CORE_COMMAND="<exec> core platform_core" \
  E2E_BACKUP_STATUS_READ="<exec> backup cat /status/backup.json" \
  E2E_BACKUP_STATUS_WRITE="<exec> backup sh -c 'cat > /status/backup.json.tmp && mv /status/backup.json.tmp /status/backup.json'" \
  E2E_RELEASES_DIR=<its releases folder> \
  uv run pytest --base-url https://platform.test:9443 -m "not dev_stack_only"
```

With `HOSTED_SUITE=short`, as CI runs it, the command names `tests/test_look.py` and
`tests/test_front_page.py` after `-m`, so only the pages, every feature's card and the
`hosted_only` tests run; the browser suite against the platform started from the code is CI's
`e2e` job's.
Unset, as a run by hand, it is the whole suite. A new `hosted_only` test goes in one of those two
files, or its file in `short_suite` in `check.sh`, which `infra/hosted/tests/agree.test.sh` holds.

It installs nothing: `uv` and Playwright's Chromium must be there, as for a dev run, and it says so
when one is missing. `platform.test` must resolve to `127.0.0.1`, as for a dev run; the port is the
test front's. See "check.sh" in `infra/hosted/README.md`.

A test simulates an expired access token by deleting the `__Host-access` cookie with
`context.clear_cookies(name="__Host-access")`. The cookie's `Max-Age` matches the token's
lifetime, so at expiry the browser drops it and makes exactly that request, without the thirty
minute wait. `tests/test_refresh.py` does this.

## Libraries

**uv for the toolchain**, as in `canary/`: a locked `uv.lock` and the Python pinned in
`.python-version`.

**pytest with pytest-playwright (0.10.0, playwright 1.65.0).** Chosen because the plugin supplies
the `page` fixture, browser lifecycle and `base_url`, so tests are plain functions like canary's.
Playwright's own Node test runner was the alternative, but it would add a second language to a
repository that already has Rust and Python. Playwright over Selenium for auto-waiting assertions
(`expect`), which removes most sleeps and flakiness.

**pytest 9.2.0** and **ruff 0.17.4** with default rules, as in `canary/`.

**pytest-xdist 3.8.0**, for the four workers in "Running in parallel": the standard way to run a
pytest suite in processes, and pytest-playwright starts a browser per worker by itself. Its
`--dist loadgroup` does not work under pytest 9, which is why `serial` is a lock.
