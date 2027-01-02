# infra/hosted

The hosted copy of the platform: every service built into an image and started as one compose
project of its own, apart from the dev stack in `infra/compose.yaml`. It is the copy that stays up
on the Mac mini, reached over Tailscale. Development still runs natively on a laptop, see
"Databases, migrations, and running it" in `High-level/docs/platform-architecture.md`.

This folder makes the containers, proves they start, runs the acceptance suite against them, and
backs up every database each night, see "Backups". The owner sets the real copy up once, see
"Setting it up", and releases a version into it with one command, see "Releasing", or with a press
on a page, see "Releasing from a page". CI runs
`check.sh` on a pull request that changes what the images are built from, see "In CI".

## What runs

| Service    | Image                       | Listens on | Reached                                  |
| ---------- | --------------------------- | ---------- | ---------------------------------------- |
| `postgres` | `postgres:18`               | 5432       | by the services, on the project network  |
| `core`     | `platform-hosted/core`      | 8080       | through the proxy                        |
| `canary`   | `platform-hosted/canary`    | 8081       | through the proxy                        |
| `brain`    | `platform-hosted/brain`     | 8082       | through the proxy                        |
| `review`   | `platform-hosted/review`    | 8083       | through the proxy                        |
| `devflow`  | `platform-hosted/devflow`   | 8084       | through the proxy                        |
| `agents`   | `platform-hosted/agents`    | 8085       | through the proxy, at `/mcp`             |
| `notifications` | `platform-hosted/notifications` | 8086 | through the proxy, at `/notifications`, by the release program too, and by Dev flow and the backup job directly |
| `proxy`    | `platform-hosted/proxy`     | 80         | published, `127.0.0.1:9080` by default   |
| `backup`   | `platform-hosted/backup`    | nothing    | runs the nightly backup, see "Backups"   |

Dev flow's workers run outside this project, started by the machine program on each machine a
project is placed on, FROM a base image that no service here builds: each machine builds it from
the build context Dev flow's image holds, see "The images", and "Starting a worker" in
`devflow/README.md`. The address a worker calls is the program's own, so this copy sets none. Dev
flow is given the base image's name as `DEVFLOW_WORKER_IMAGE`,
`platform-hosted/devflow-worker:${PLATFORM_RELEASE:-dev}`, so each machine builds it under the
release's tag and a worker on an older one is told to rebuild.

Two more of Dev flow's settings come from this copy rather than its `.env`'s own lines, see
"Machines" in `devflow/README.md`. `DEVFLOW_LOCAL_URL` is `http://${HOSTED_HTTP_BIND:-127.0.0.1:9080}`,
the proxy's published address, which the second command of "Add a machine" names for the machine
this copy runs on, since that machine cannot reach its own public origin. `DEVFLOW_RELEASE` is
`${PLATFORM_RELEASE:-dev}`, the release's tag, which a machine's `hello` answers so its program can
update itself.

The notification service, `notifications`, sends real Web Push here, the only place besides a copy
of a feature opened under Try it: the compose file sets `NOTIFICATIONS_PUSH=web` itself, so the
hosted copy never fakes it, and its `.env` holds the VAPID key it signs with,
`NOTIFICATIONS_VAPID_KEY`, and each source's key, `NOTIFICATIONS_KEY_DEVFLOW`,
`NOTIFICATIONS_KEY_BACKUP` and `NOTIFICATIONS_KEY_RELEASE`, each made as `.env.example` says. Dev flow
is given its key and the service's address as `DEVFLOW_NOTIFICATIONS_KEY` and
`DEVFLOW_NOTIFICATIONS_URL`, and the backup job as `BACKUP_NOTIFICATIONS_KEY` and
`BACKUP_NOTIFICATIONS_URL`, both passed empty when the key is unset; neither waits for the service,
and each goes on when it is down. The release program reads its own key from `.env` itself and
reaches the service through the proxy, see "Telling the owner" under "Releasing from a page". Its
database, `notifications`, is made by `infra/postgres/initdb/notifications.sh` at a release, as
step 4 of "Releasing" says. See `notifications/README.md`.

The proxy is the only container published, plain HTTP on the loopback. HTTPS is terminated in
front of it, by `tailscale serve` on the real copy and by a test front in `check.sh`, so the proxy
never holds a certificate. Postgres is published nowhere.

Each image is `platform-hosted/<service>:${PLATFORM_RELEASE:-dev}`, so a release can tag by
commit. Each `migrate` in `infra/services.json` has a `<name>-migrate` service in the `migrate`
profile: the service's own image, its migrate command, and the database owner's URL. Migrations
stay a command, never something that happens at startup, and no serving container ever has the
owner's URL.

## The files

- `compose.yaml`, the services above. It has no top level `name`: the project is always given
  with `-p`. The real copy's, `platform-hosted`, is passed by `scripts/deploy/release.sh`, and
  `check.sh` passes `hostedcheck`. A compose command typed here without `-p` gets Compose's default, the
  folder's name, `hosted`, which is neither, so a command typed in another clone never reaches
  the real copy by accident.
- `Caddyfile`, the proxy's: the dev Caddyfile's routes on one plain HTTP site, `:80`, with each
  upstream the service's compose name, `canary:8081`, `review:8083`, `devflow:8084`, `brain:8082`,
  `agents:8085` and the rest `core:8080`, and the same design paths, served from files copied into the proxy's
  image.
- `features.toml`, the core's registry in the hosted copy: `infra/features.toml` feature for
  feature, with each upstream `http://<service>:<port>`. Two files rather than one with
  placeholders, since the core reads a plain file; `tests/agree.test.sh` holds them together.
- `.env.example`, every variable `compose.yaml` reads, each with what it is. The real copy's
  values go in `.env` beside it, which git ignores.
- `proxy/Dockerfile`, the proxy's image. Each service's Dockerfile is in its own folder:
  `Core/Dockerfile`, `canary/Dockerfile`, `Brain/Dockerfile`, `review/Dockerfile`,
  `devflow/Dockerfile` and `agents/Dockerfile`.
- `backup/`, the backup job's image and its bash scripts, and `postgres/backup-role.sh`, the role
  it dumps as, see "Backups".
- `check.sh`, with `front/`, its test HTTPS front, `tests/agree.test.sh`,
  `tests/root-processes.sh`, the reading behind `no_container_runs_as_root`, with its test
  `tests/root-processes.test.sh`, and `tests/backup.test.sh` with its stand in bucket, `tests/s3_stub.py` and `tests/compose.yaml`, see
  below.

A route, a feature or a service added to the dev stack is added here in the same commit:
`agree.test.sh` fails until it is.

## The images

Every image builds from the repository root, since services install `libs/` and `design/ui` by
path; the root `.dockerignore` keeps build output, installed dependencies, `.env` files and `.git`
out of the context. Each Dockerfile is multi stage. The build stages hold the toolchain, at the
version the repository already pins for that language, and install only from the committed
lockfiles: `cargo build --locked`, `uv sync --locked`, `npm ci` and `dotnet restore --locked-mode`,
which `agree.test.sh` checks. The final stage holds only what runs, as a user that is not root,
with every file copied in readable by that user and owned by root, so a service cannot change its
own code. No image holds a `.env` file or a secret: everything a service reads comes from its
environment, by the names it reads natively, see each service's "Settings".

The proxy's image holds the served files of `design/` and the built component gallery, so the
look is part of what is released rather than mounted from a checkout.

Dev flow's final stage also holds git, from Debian's packages, for its fake code host alone: in the
fake mode it keeps a bare git repository per repository, so `check.sh`'s suite can build a card.
The real code host never runs git there.

The worker's base image, `devflow/worker.Dockerfile`, is built by no service here but on each
machine, from its build context, which Dev flow's image holds as `/app/worker-context.tar.gz`,
packed by the `worker-context` stage of `devflow/Dockerfile`: the Dockerfile and every path it
copies, sorted, with fixed times, owners and modes, so the same commit packs the same bytes. See
"The base image" in `devflow/README.md`. Its build stage publishes the worker program from the
committed `packages.lock.json` files, and its final stage installs Claude Code and Playwright with
`npm ci` from `devflow/worker/package-lock.json`, with Playwright's Chromium, so it is held to the
same rules, which `agree.test.sh` checks. Its final stage runs as root, the one that does: the
worker program keeps a job's secrets from the agent, which runs as `agent`, uid 1000. Since no
container of it runs here, `no_container_runs_as_root` leaves it out;
`the_worker_base_context_is_packed` builds it from the packed context, and
`devflow/tests/image/base-image.test.sh` checks it.

Dev flow's image also holds the machine program, one self-contained file for each of `osx-arm64`,
`linux-arm64` and `linux-x64` in `/app/machine/`, published by the `machine` stage of
`devflow/Dockerfile` from the committed `packages.lock.json` files, beside the install script
Dev flow serves with them; see "Installing it" in `devflow/README.md`. The compose file passes
that stage the build argument `DEVFLOW_RELEASE`, `${PLATFORM_RELEASE:-dev}`, the same value it
gives Dev flow as its setting `DEVFLOW_RELEASE`, so the program a machine downloads is this
release's. The release script needs nothing more, since it builds with this compose file.

## Setting it up

Once, by the owner, over SSH on the Mac mini unless a step says otherwise. Every command is written
out in full for zsh. The real copy's project is always `platform-hosted`, its clone `~/platform`
and its settings `infra/hosted/.env` in that clone.

1. **Docker's memory.** In Docker Desktop's settings, Resources, set the memory to 8 GB, see
   "Resources".
2. **The bucket and the key pair.** Set the bucket up as "Setting up the bucket" says: versioning
   and Object Lock with a default retention of 30 days in governance mode, the lifecycle rule for
   current and noncurrent versions, and the restricted key. Make the `age` key pair on another
   machine, as "Making the age key pair" says: its public key goes into `.env` in step 3, and its
   private key never comes onto the Mac mini. Step 4 of the bucket's setup, checking that an
   uploaded file cannot be deleted, waits for the first upload, in step 8.
3. **The clone and its settings.** The real copy is released from a clone of its own, never from
   `~/dev/Personal-platform`, where the runner checks out slice branches. The release script does
   not check the path; this step is what keeps them apart.

   ```zsh
   git clone https://github.com/Adamniels/Personal-platform.git ~/platform
   cd ~/platform
   cp infra/hosted/.env.example infra/hosted/.env
   chmod 600 infra/hosted/.env
   openssl rand -hex 24
   ```

   Fill in each value in `infra/hosted/.env` as its comment says: each of the ten passwords from
   its own run of `openssl rand -hex 24`, Dev flow's vault key, `DEVFLOW_VAULT_KEY`, from
   `printf 'k1:%s\n' "$(openssl rand -base64 32)"` and saved in the password manager at once,
   Dev flow's code host, `DEVFLOW_CODE_HOST`, left as `github`, Dev flow's GitHub App, its
   `DEVFLOW_GITHUB_CLIENT_ID`, `DEVFLOW_GITHUB_CLIENT_SECRET` and `DEVFLOW_GITHUB_APP_SLUG` from the
   app's page on GitHub and `DEVFLOW_GITHUB_PRIVATE_KEY_FILE`, the path on the Mac mini of the
   private key that page makes, `PLATFORM_PUBLIC_ORIGIN` from step 4, and the backup settings from step 2.
   The key file stays outside the clone, for example `chmod 600` in `~/.config/platform/`, and
   in the password manager; `compose.yaml` mounts it read only into Dev flow's container at
   `/run/secrets/github-app.pem`, and a path that names no file stops compose before anything
   starts. Register the app first, as "Registering the GitHub App" in `devflow/README.md` says; its
   homepage and callback are the origin from step 4, so step 4 comes before it. Then make the
   signing key in the core's own image, which appends its line to the file:

   ```zsh
   docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml build core
   docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml run --rm --no-deps -T core keygen >> infra/hosted/.env
   ```

   The key is made for this copy alone, never copied from another environment, see "The signing
   key" in `Core/docs/core-architecture.md`.
4. **Tailscale.** In Tailscale's admin console: turn on MagicDNS and HTTPS certificates, under DNS,
   and disable key expiry for the Mac mini, under Machines, so it never drops off the tailnet by
   itself. `PLATFORM_PUBLIC_ORIGIN` is then `https://<machine>.<tailnet>.ts.net`, the machine's
   name and the tailnet's DNS name as the console shows them, with no port.
5. **The first release**, from `~/platform`:

   ```zsh
   bash scripts/deploy/release.sh
   ```

   It takes several minutes the first time; "Releasing" says what it does and what each failure
   means. It ends by printing the commit and each service running.
6. **HTTPS inside the tailnet.** Share the proxy, plain HTTP on `127.0.0.1:9080`, over HTTPS to the
   tailnet alone:

   ```zsh
   tailscale serve --bg 9080
   tailscale serve status
   ```

   If the installed version documents another form for sharing `http://127.0.0.1:9080`, use that;
   `tailscale serve --help` says. With the Mac app, the command is not on the `PATH` over SSH
   unless its command line was installed; the app's own is
   `/Applications/Tailscale.app/Contents/MacOS/Tailscale`, which takes the same arguments. The
   setting survives a restart. **Never `tailscale funnel`**, which would put the platform on the
   public internet. Then open `PLATFORM_PUBLIC_ORIGIN` on the phone, with Tailscale on, and check
   the login page loads with a valid certificate.
7. **An account, and the memory.** Make an invite code in the core's container, and register with
   it from the phone or the laptop:

   ```zsh
   docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml exec -T core platform_core invite
   ```

   Then move the brain's memory from the laptop. Export it there, as "Export and import" in
   `Brain/README.md` says, and copy the file into `~/platform` over SSH as `memory.json`. Find the
   new account's id, and import the file under it:

   ```zsh
   docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml exec -T postgres psql -U postgres -d core -c 'SELECT id, email FROM accounts'
   PLATFORM_RELEASE="$(head -n 1 infra/hosted/.release | cut -c 1-12)" docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml run --rm -T -v "$PWD/memory.json:/import/memory.json:ro" brain brain import /import/memory.json --as <account-id>
   rm memory.json
   ```

   The file is the whole memory in plain text, so it is removed from both machines once imported,
   and the clone must hold no untracked file at the next release anyway. A `run` after a release
   names the release's tag, the first 12 characters of the commit in `infra/hosted/.release`, as
   above: without it compose looks for the `dev` image, says pull access is denied, and builds one
   from the clone. An `exec` uses the running container and needs no tag.
8. **A backup, and the bucket.** The release took one already; take another by hand and look:

   ```zsh
   PLATFORM_RELEASE="$(head -n 1 infra/hosted/.release | cut -c 1-12)" docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml run --rm backup now
   ```

   Look in the bucket for one file per database under the prefix, and do step 4 of "Setting up the
   bucket": deleting a version of one of them must be refused.

## Releasing

From `~/platform`, over SSH:

```zsh
bash scripts/deploy/release.sh
```

releases `origin/main` as it is after a `git fetch`. To release an older commit again, such as the
one before a bad release, name it. It must be on `main`, so a branch is never released:

```zsh
cat infra/hosted/.release
bash scripts/deploy/release.sh <commit>
```

A release is the owner's, by this command or on Settings › Release, see "Releasing from a page", and
never happens on a merge, see "The hosted copy is released by the owner, by command or on Settings ›
Release" in `High-level/docs/platform-architecture.md`. `scripts/deploy/release.sh` prints each
step as it starts:

1. **Preflight.** Docker answers; `infra/hosted/.env` exists, and every variable `.env.example`
   sets, and `CORE_SIGNING_KEY`, is set and not empty in it; each password is letters and digits
   only; `PLATFORM_PUBLIC_ORIGIN` begins with `https://`; and the clone has no changes, untracked
   files included. The env file is the only source of settings: a variable exported in the shell
   is ignored, unlike for a compose command typed by hand. No value is ever printed or put on a
   command line.
2. **Fetch and choose.** `git fetch origin`, then the commit, which must be `origin/main` or before
   it, checked out detached.
3. **Build** every image as `platform-hosted/<service>:<the commit's first 12 characters>`.
4. **Postgres.** Started, then every script in `infra/postgres/initdb/` and the backup role's run
   inside it. Each is safe to run again, so a service added in this release gets its database and
   roles here, with no step by hand. Its two passwords must be in `infra/hosted/.env` first, or
   step 1 refuses: Dev flow's, `DEVFLOW_OWNER_PASSWORD` and `DEVFLOW_APP_PASSWORD`, came with its
   database, so a copy set up before them refuses every release until both are added, each from
   its own run of `openssl rand -hex 24`. So does Dev flow's code host, `DEVFLOW_CODE_HOST=github`,
   which came with the code host's slice: the hosted copy names its mode, since Dev flow's default
   elsewhere is the fake, which must never be on where real data is. With `github`, the GitHub
   App's four settings are required too, see step 3 of "Setting it up". The notification
   service's came with it: a copy set up before it refuses every release until its two passwords,
   `NOTIFICATIONS_OWNER_PASSWORD` and `NOTIFICATIONS_APP_PASSWORD`, the three sources' keys and
   `NOTIFICATIONS_VAPID_KEY` are in `.env`, each made as `.env.example` says.
5. **Back up**, with `backup now`. Its time names the backup in any later message.
6. **Migrate**, each `<name>-migrate` service in the compose file's order, one at a time.
7. **Start** the new containers, `docker compose up -d`, which replaces those whose image or
   settings changed.
8. **Health.** Each health path `scripts/dev/services.sh health` lists answers `200` through the
   proxy's published address, within 180 seconds.
9. **Record** the commit in `infra/hosted/.release`, git ignored, print what is running, and remove
   the images of releases older than the previous one, so a rollback always has its images.

What each failure means:

- **Before step 7**, a refused preflight, a commit not on `main`, or a failed build, Postgres,
  backup or migration: nothing was started or stopped, the previous release is still serving, and
  the clone is checked out where it was. A failed migration says which `-migrate` service failed
  and which ran before it, since those are not undone, and names the backup step 5 took.
- **`rolled back`**: the new containers did not answer and no file under any `migrations/` folder
  changed since the recorded release, so its images were started again and its commit checked out
  again. Nothing is recorded; read the failed release's logs, below, to find why.
- **`the database is ahead of the previous version`**: the new containers did not answer, and a
  migration changed since the recorded release. Migrations only go forward and the old code may
  not fit the new schema, so nothing is rolled back and the new containers are left up. Read their
  logs. Either release a fix, or go back: restore each database from the backup the message names,
  with `--replace`, as "Restoring" says, then release the recorded commit again.
- **`nothing to roll back to`**: the first release did not answer. The containers are left up for
  their logs.

Logs, for any service:

```zsh
docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml logs --tail 100 core
```

`release.sh --local` builds the tree as it is under another project, for `check.sh`. It is refused
for `platform-hosted`, tags its images with the env file's `PLATFORM_RELEASE` or `local` rather than
a commit, and records, rolls back and removes nothing.

## Releasing from a page

The owner can release on Settings › Release instead of over SSH. The page does not run anything
itself: the core writes a request into a folder shared with it from the Mac mini, and the release
program, `scripts/deploy/release-agent.sh`, a bash script run by macOS outside Docker as the
owner's user, runs `release.sh` for it and writes its progress back. Nothing else reaches the
program, no port, no key and no SSH, and only the newest `main` or the previous release can be asked
for; anything older is still `release.sh <commit>` over SSH. The program is not Dev flow's, and
nothing in Dev flow reaches it.

**The folder** is `~/platform-releases/` on the Mac mini, mode 700, made by the install. The
program's paths come from `PLATFORM_RELEASES_DIR`, that folder unless set, and `PLATFORM_CLONE`,
`~/platform` unless set. Its files are plain text, one value per line, each written to a temporary
file in the folder, `.tmp.<name>.<random>`, and renamed into place, so neither side reads half a
file:

- `request`, by the core: `release <commit>`, the commit's 40 lowercase hex characters.
- `available`, by the program on every start: `running <commit>`, what `.release` names, then
  `previous <commit>` when there is one, `main <commit>`, `origin/main` after the fetch,
  `checked <time>`, and one `merge <commit> <subject>` line per commit of
  `git log --first-parent --format='%H %s' <running>..origin/main`, newest first. With no release
  recorded, there is no `running` line and no `merge` line.
- `status`, by the program: `state idle|running|released|rolled_back|failed`, `commit`, `step`,
  the last `==>` line of `release.sh` without its `==> `, `started`, `ended`, `exit`, `release.sh`'s
  exit code, and `message`, the last `release:` line without its `release: `. Every key is written,
  in that order, one whose value is empty as the key alone. The program never writes `idle`: it is
  what no `status` means, before the first request.
- `log`, by the program: the release's output, renamed into place at each step, each `release:`
  line, and its end.
- `history`, by the program: one line per release, `<time> <commit> <state>`, `released`,
  `rolled_back` or `failed`.
- `running.lock`, a folder made by `mkdir` while a start runs, holding `pid`, its process, and
  `started`, that process's start time as `ps -o lstart=` prints it.

Times are UTC, as `2026-12-31T10:00:00Z`.

**The folder in the core.** `compose.yaml` mounts the folder into the `core` service at
`/releases`, read and write, and into no other service, and sets `CORE_RELEASES_DIR=/releases`,
from which Settings › Release reads `available`, `status` and `history` each time it is opened,
see "The release page" in `Core/docs/core-architecture.md`. The folder on the Mac mini is
`${HOME}/platform-releases`, the one the install makes, unless `PLATFORM_RELEASES_HOST_DIR` in
`.env` names another; `check.sh` sets it to a folder under its own temporary one, open to every
user since the core's user in the container is not the host's, and hands that folder to the suite
as `E2E_RELEASES_DIR`, so a hosted check never writes a request the real program would run. A
folder that does not exist when the copy starts is made by Docker, which on Linux makes it root's,
hence `check.sh` making its own first. Without the setting, as in development, the page says
releasing from it is not set up.

**Releasing on the page.** Settings › Release offers Release when `main` is not what runs, and
"Release <previous> again" when there is a previous release, neither while `status` says `running`
or a `request` waits. Each asks in a dialog what it releases, the merges it brings or that a
migration since the previous one is not undone, and for the owner's current password. The core
then checks, with `available` read again, that the commit is the newest `main` or the previous
release and not what runs, and that nothing runs or waits, writes `request` as
`release <commit>` by hard linking `.tmp.request.<random>` to it, and says "Release asked for. It
starts within a minute.": the program takes it at its next start, by `WatchPaths` or the 60
seconds. A link fails when anything is at the path, so a request never replaces one that waits:
of two presses at once one is written and the other answered as while a release runs. The core
also counts the request it wrote as waiting after the program has taken it, until `status` has
another `started` or two minutes have passed, so nothing more is offered in the moment between.
The link needs the folder's filesystem to take hard links; where it refuses them every press
says the core could not write in the folder.
An agent token never reaches the page or its `POST`, at any level. See "The release page" in
`Core/docs/core-architecture.md` for each check and what it answers.

**Following it on the page.** While a release runs, or a request waits, the page asks the core for
`status` and `log` every 3 seconds and shows `release.sh`'s steps as they come, the newest last and
marked Running, with the log under "Technical details". While the platform restarts during the
release nothing answers, and the page says "The platform is restarting…" and keeps asking until it
answers again. Then it shows how the release ended, as "Releasing" above says what each means:

- **Done**, released: "<the commit's 12 characters> is running." Nothing to do.
- **Needs you**, rolled back: "The new version did not answer, so <previous> is running again.",
  and the message. Nothing was recorded; read the failed release's logs, as "Releasing" says,
  before releasing it again.
- **Failed**: the message, `release.sh`'s last `release:` line. Before step 7 nothing was started
  or stopped and the previous release still serves. When the release named a backup, after a
  failed migration or when the database is ahead of the previous version, the page adds "Read
  'Releasing' in infra/hosted/README.md before releasing again.", since going back may mean
  restoring that backup. The log under "Technical details" has every `release:` line.

**Telling the owner.** The program is a source of the notification service, `release`, with its
own key, see "How a feature sends a notification" in `notifications/README.md`, so the owner is
told how a release he asked for ended without keeping the page open:

- **What it sends.** Once the release has ended, `status` and `history` are written and the lock is
  let go, it says its one group, "Releases", "When a release you asked for has ended", on by
  default, under "Platform", right before the notification, since the program does not run all the
  time. The notification goes to `everyone`, every account that has used notifications, with the
  path `/settings/release`: "Released", "<the commit's 12 characters> is running."; "Release rolled
  back", "<12> did not answer, so the previous release runs again. The release page says why."; or
  "Release failed", "<12> was not released. The release page says why.". The text is fixed but for
  the commit, never `release.sh`'s own. Its id is `<commit>-<started>`.
- **While the platform restarts** nothing answers, so it tries at most 6 times, 10 seconds apart,
  each at most 5 seconds, with the same id each time, which makes a try whose answer was lost one
  notification. A refusal, a `4xx`, is not tried again. Then it gives up, and the log says so: when
  the platform did not come up at all, no notification can be sent, and the page says how it ended.
  Nothing here changes the release's `status`, `history` or exit, and the lock is already free, so
  the next release never waits for it.
- **Its key** is `NOTIFICATIONS_KEY_RELEASE` in the clone's `infra/hosted/.env`, the same the
  service is given, read by its name alone, without sourcing the file. It reaches `curl` as a config
  on standard input, so it is in no argument list and no log. Without it, or malformed, nothing is
  sent, and the log says so. The service is reached through the proxy's published address,
  `HOSTED_HTTP_BIND` from the same file, `127.0.0.1:9080` unless set, the loopback when it is every
  interface, as `release.sh`'s health check reaches it.
- **Not told:** a release over SSH with `release.sh`, which whoever runs it is watching, a refused
  request, which the page answers at once, and a release during which the program itself stopped.
  The release that brings this is run by the program as it was before it, the copy made before
  `release.sh` checks out the new commit, so the first one told is the one after.

**What a start does.** The program starts when `request` changes and every 60 seconds, and its log
says which. Each start:

1. takes the lock. One whose process still runs is left alone, and the start changes nothing,
   `request` included, so two starts never release twice: its `pid` is alive and that process
   started at the time `started` records. A lock from before `started` was recorded, with only
   `pid`, is judged by its `pid` being alive alone. One whose process is gone, after a restart or a
   kill, is taken over, and so is one whose `pid` now names another process, started at another
   time, as macOS may give a restart's old process id to a new one. Then a `status` still saying `running` becomes `failed`, with
   a `failed` line in `history` and the message "the release program stopped during the release;
   read ~/Library/Logs/platform-release.log and 'Releasing' in infra/hosted/README.md": read the
   log, and `infra/hosted/.release` for what runs;
2. records a release made over SSH: when `infra/hosted/.release` names a commit that is not the
   newest `released` line of `history`, it adds one, so `previous` names the version that really
   ran before;
3. runs `git fetch origin main` in the clone, checking nothing out, and writes `available`.
   `previous` is the newest `released` line's commit that is not the running one. A failed fetch
   keeps the `available` there was, and the log says why;
4. reads `request`, if there is one, and removes it. It is taken only when it is exactly
   `release <40 lowercase hex>` and the commit is `main` or `previous` of `available`. Anything
   else is refused: `status` says `state failed` with why as `message`, and nothing runs;
5. runs the release taken. It copies itself and `release.sh` into a folder of `mktemp -d`, since
   `release.sh` checks another commit out in the clone, and the copy runs
   `release.sh <commit>` from the clone's root, with `RELEASE_ROOT` the clone, its output to `log`
   and `status` updated at each `==>` and `release:` line. It ends `released` on exit `0` with
   `.release` naming the commit, `rolled_back` when the output said `rolled back:`, and `failed`
   otherwise, with what "Releasing" says each failure means; then a line goes in `history`, and
   `available` is written again;
6. lets go of the lock, then tells the owner how the release ended, see "Telling the owner" above.

**The LaunchAgent** is `platform.release`, `~/Library/LaunchAgents/platform.release.plist`:
`/bin/bash` running the clone's `scripts/deploy/release-agent.sh`, `WatchPaths` the folder's
`request`, `StartInterval` 60, so a write from a container that macOS does not see as a change is
still read within a minute, `RunAtLoad`, and `EnvironmentVariables` `PATH`, the installer's own, so
`docker` and `git` are found, and `PLATFORM_RELEASES_DIR` and `PLATFORM_CLONE`. It runs while the
owner is logged in, as Docker Desktop and `devflow-machine` do.

**Installing it**, once, from `~/platform` on the Mac mini, in a terminal there or over SSH:

```zsh
bash scripts/deploy/install-release-agent.sh install
```

makes the folder, writes the LaunchAgent and loads it, `launchctl bootout gui/<uid>/platform.release`,
its failure ignored, then `launchctl bootstrap gui/<uid> <plist>`, as `devflow-machine`'s install
does. Running it again replaces the LaunchAgent, as after a change to `PATH`. To remove it:

```zsh
bash scripts/deploy/install-release-agent.sh uninstall
```

unloads and removes the LaunchAgent, and leaves the folder and the log.

**Its log** is `~/Library/Logs/platform-release.log`, both outputs, a time and a line each: what
started it, a failed fetch, a refused request, each release with how it ended, and whether the
owner was told. The release's own output is the folder's `log`.

**What it does not protect against.** Someone who can write in `~/platform-releases/` or get into
the core container can ask for a release of the newest `main` or the previous one, and nothing
else; someone with SSH to the Mac mini could already run `release.sh`. The backup before every
migration and the rollback stay as `release.sh` has them.

## After a reboot

Nothing to do. Docker Desktop starts at login, set in its settings under General, and every service
has `restart: unless-stopped`, so the containers come back by themselves, with the release they
were running. To check, from `~/platform`:

```zsh
docker compose -p platform-hosted --env-file infra/hosted/.env -f infra/hosted/compose.yaml ps
```

Docker Desktop starts only once the Mac mini's user is logged in, so after a power cut the copy is
down until someone logs in there, unless automatic login is on, which FileVault does not allow.

## What to keep elsewhere

The `age` private key, in the password manager and one offline copy, and the bucket's account, its
endpoint, region and name, so a new machine can find the backups. And Dev flow's vault key,
`DEVFLOW_VAULT_KEY` from `.env`, in the password manager: the backups hold Dev flow's secrets sealed
with it and never the key, so without it they cannot be opened and each is entered again, a GitHub
link by linking again, see "The vault" in `devflow/README.md`. Nothing else: the passwords and the
signing key in `.env` are made again on a new machine, which only logs everyone out, see "What is
backed up", and Dev flow's GitHub App's private key and client secret are made again on the app's
page on GitHub, which leaves the old ones to revoke there.

## Backups

The hosted copy shares a machine with agents that run unattended, so its backups are what has to
survive a dead disk and a bad command alike. Every night each database is dumped, encrypted to a
public key whose private half is never on the Mac mini, and uploaded to a bucket that cannot delete
what it holds for 30 days. The brain's own export stays a way to move one account's memory, see
"Export and import" in `Brain/README.md`; it is not the backup.

### What is backed up

Every database in the hosted Postgres except `postgres` and the templates, found by asking
Postgres at each run, so a database added later can never be forgotten. Nothing else: not the
volumes of the other services, which hold nothing of their own, and not the hosted `.env`.
Passwords can be set again, and a lost signing key only logs everyone out. Keep these outside the
machine, in a password manager: the `age` private key, which is the only way to read a backup, the
bucket's details, its endpoint, region and name, so a new machine can find the files, and Dev
flow's vault key, without which the secrets in its backed up database stay sealed.

A backup succeeds only when every database was dumped and every file uploaded. Anything else makes
the run exit non zero, records the step that failed, and keeps the files it made.

### How a backup runs

The `backup` service runs `schedule`: it sleeps until the next `BACKUP_AT` in `TZ`, runs a backup,
and repeats. A failed night is recorded and the schedule goes on to the next. One backup runs at a
time; a second started meanwhile waits for the first.

1. It connects as `platform_backup` and lists the databases.
2. For each, `pg_dump --format=custom` is piped straight into `age -r "$BACKUP_AGE_RECIPIENT"`, so
   nothing unencrypted touches a disk, into the volume `backups` as
   `<UTC time as YYYYMMDDTHHMMSSZ>-<database>.dump.age`, the same time for every file of a run.
3. Each file is uploaded with one `PUT` by `curl`, to
   `$BACKUP_S3_ENDPOINT/$BACKUP_S3_BUCKET/$BACKUP_S3_PREFIX/<file name>`, signed with
   `--aws-sigv4` and carrying the `Content-MD5` a bucket with Object Lock requires. The key id and
   key reach `curl` as a config file on a file descriptor, never as arguments, so neither shows in
   a process list.
4. The status file is written, the owner is told, see "Telling the owner" below, and local files
   dated, by their names, more than `BACKUP_KEEP_LOCAL_DAYS` days ago are removed. A failed run
   removes nothing.

The bucket's retention is the bucket's own rule, below. The job never deletes anything in the
bucket, and its key cannot.

**The status file** is `/status/backup.json` in the volume `backup_status`, written after every
attempt to a temporary file renamed over the old one, so it is never seen half written:

```json
{
  "last_attempt_at": "2026-11-15T02:00:04Z",
  "last_attempt_ok": true,
  "last_success_at": "2026-11-15T02:00:04Z",
  "last_error": null
}
```

Times are RFC 3339 in UTC, the attempt's start. `last_error` is `dump`, `encrypt` or `upload`,
the step that failed, never a command's output, whose detail is in the service's log.
`last_success_at` is `null` until the first success and survives a failed attempt. A run stopped
by a missing setting is not an attempt and writes nothing.

**Where the result shows.** The core has the volume mounted read only at `/status`, with
`CORE_BACKUP_STATUS_FILE=/status/backup.json`, and its front page ends with a line saying when the
last backup succeeded. The line turns amber when the last success is more than 26 hours old, the
last attempt failed, none has succeeded, or the file cannot be read; see "The backup line on the
front page" in `Core/docs/core-architecture.md`. The job also tells the owner, below.

**The backup role** is `platform_backup`, made by `postgres/backup-role.sh`: it logs in with
`BACKUP_DB_PASSWORD`, has `BYPASSRLS`, and is a member of `pg_read_all_data`, with `CONNECT` on
every database. `pg_dump` turns row level security off and fails on a table whose policy would hide
a row, and every scoped table here forces its policy even on its owner, so a dump needs a role that
bypasses it. It is the named bypass "Multi user, and how isolation is enforced" in
`High-level/docs/platform-architecture.md` asks for, and it reads everything and writes nothing.
The script runs when the volume is created and again in every release, after the init scripts,
see "Releasing", so a database added later gets its `CONNECT`.

### Telling the owner

The job is a source of the notification service, `backup`, with its own key, see "How a feature
sends a notification" in `notifications/README.md`. Its code is `backup/notify.sh`.

- **Its group.** As the job starts, `schedule` or `now`, it says its one group, "Backups", "When a
  backup failed or is missing", on by default, under "Platform". A service that is not up yet is
  told again before the next attempt's notifications.
- **A failed attempt** is sent at once to `everyone`, every account that has used notifications,
  as the backup line is shown to every account: "Backup failed", "It stopped at upload. The next
  one runs at 03:00.", with the step's fixed name, `dump`, `encrypt` or `upload`, never a command's
  output. Its id is `failed-<attempt time>`.
- **The warning that none was made.** Every attempt, whether it succeeded or failed, then puts
  "No backup for 26 hours", "The last attempt began 2026-11-15 03:00 CET. Is Docker running on the
  Mac mini?", in the slot `missing`, due 26 hours after it began, with the id
  `missing-<attempt time>`. The next attempt replaces it, so it is only ever sent when no attempt
  came: the schedule stopped, the container is gone, or Docker is not running. The service needs
  to know nothing about backups, and the job needs no second process watching it. 26 hours are the
  backup line's, so both say the same thing at the same time.

Both lead to `/settings`, where the backup line is. Each is sent after the status file is written
and never changes the attempt's result: `curl` with `--max-time 5`, at most two tries, and a failure
is one line in the log, so a backup with the service down ends as one with it up, a few seconds
later at most. The key reaches `curl` as a config file on a file descriptor, as the bucket's key
does, and the JSON is written by `printf` from fixed texts, a step's name and times, so nothing
needs escaping. `backup now`, which every release runs before it starts the new version, does the
same; in the release that brought this, the service was not up yet, so that one was not told.

What this does not catch is the whole Mac mini being off, since the service is silent too. The
warning that was waiting is then sent as soon as the service is up again, if no backup has been
tried by then. An alert from outside the machine, which would catch that, is not built.

Nothing is said when a backup succeeds; the backup line says that.

### Settings

In `.env` beside the compose file, each listed in `.env.example`. The job checks them all when it
starts and stops, naming each one missing or malformed and never its value. There is no mode
without a bucket: a dump that never left the machine is not a backup.

| Setting                  | Default            | What it is                                                     |
| ------------------------ | ------------------ | -------------------------------------------------------------- |
| `BACKUP_DB_PASSWORD`     |                    | `platform_backup`'s password, also read by Postgres            |
| `BACKUP_AGE_RECIPIENT`   |                    | the `age` public key, `age1` followed by the rest              |
| `BACKUP_S3_ENDPOINT`     |                    | the bucket's endpoint as an origin, such as `https://s3.eu-north-1.amazonaws.com` |
| `BACKUP_S3_REGION`       |                    | its region, as the signature names it                          |
| `BACKUP_S3_BUCKET`       |                    | its name                                                       |
| `BACKUP_S3_KEY_ID`       |                    | the key id of a key restricted to the bucket                   |
| `BACKUP_S3_KEY`          |                    | that key                                                       |
| `BACKUP_S3_PREFIX`       | `platform`         | the folder in the bucket                                       |
| `BACKUP_AT`              | `03:00`            | the time of the nightly backup, `HH:MM`                        |
| `TZ`                     | `Europe/Stockholm` | the zone `BACKUP_AT` is in                                     |
| `BACKUP_KEEP_LOCAL_DAYS` | `7`                | days a dump stays in the local volume                          |

Two more are set by the compose file rather than `.env`: `BACKUP_NOTIFICATIONS_KEY`, the backup
job's key at the notification service, `NOTIFICATIONS_KEY_BACKUP` from `.env`, and
`BACKUP_NOTIFICATIONS_URL`, the service's own address, `http://notifications:8086`, passed only
with a key. Both empty means nothing is sent, and the log says so once as the job starts. One set
without the other, a key that is not `ntf_` and 48 lowercase hex characters, or an address that is
not an http or https origin stops the job naming it, as the others do. See "Telling the owner".

A time the change to summer time skips, such as `02:30` on the night clocks go from 02:00 to
03:00, runs at the same distance past the gap, `03:30`; a time the change back repeats runs once,
at its second occurrence. As for every variable, one exported in the shell running compose wins
over `.env`, `TZ` included.

### Setting up the bucket

Once, by the owner, at a provider that speaks S3 and supports Object Lock:

1. Create the bucket with versioning and **Object Lock** on, and a default retention of **30 days**
   in **governance** mode, as a fixed retention rather than an event hold, which would keep every
   file until someone lifts the hold. Nothing uploaded can then be deleted or overwritten for 30
   days by the job's key or by the lifecycle rule; only an account allowed to bypass governance
   retention can, which is the owner's login at the provider and never the key on the Mac mini.
   Compliance mode would refuse the owner too. Governance is chosen so that the owner can still
   remove what a leaked key uploaded, at the cost of trusting the provider account, which has MFA
   and is not used day to day.
2. Add a **lifecycle rule** for the prefix that expires current versions 30 days after they were
   created and permanently deletes noncurrent versions 1 day after they become noncurrent, so the
   bucket keeps a month of nights. Object Lock needs versioning, and in a versioned bucket an
   expiry only adds a delete marker, so without the second action nothing is ever removed and the
   bucket grows every night. A locked version is removed only once its retention has passed, which
   on day 31 it has.
3. Create a **key restricted to this bucket**, allowed to put objects under the prefix and nothing
   more: no delete, no list, no change to the bucket's rules and no bypass of its retention. The
   job makes one `PUT` per file and sends no lock headers of its own, so on AWS this is an IAM user
   without console access whose one inline policy is:

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Effect": "Allow",
         "Action": "s3:PutObject",
         "Resource": "arn:aws:s3:::<bucket>/platform/*"
       }
     ]
   }
   ```

   Its access key id and secret are `BACKUP_S3_KEY_ID` and `BACKUP_S3_KEY`.
4. **Check the lock**: after the first backup, in the provider's console with an account that may
   delete, show the bucket's versions and delete one version of one of its files, without
   bypassing governance retention. It must be refused. Deleting a file without choosing a version
   only adds a delete marker, which the lock allows, so it proves nothing.

### Making the age key pair

On another machine than the Mac mini, never on it, with `age` installed there:

```zsh
age-keygen -o backup-key.txt
```

It prints the public key, `age1…`, which goes into `BACKUP_AGE_RECIPIENT`. The file holds the
private key. Put it in the password manager and one offline copy, then delete the file. It must
never be on the Mac mini, in `.env`, in this repository or in the bucket: then neither a leaked
backup nor anything running on the machine can read one. Without it no backup can be restored.

### The first backup

With the settings in `.env` and the stack up, run one by hand, from this folder:

```zsh
docker compose -p <project> run --rm backup now
docker compose -p <project> run --rm --entrypoint cat backup /status/backup.json
```

In the hosted copy each `run` names the release's tag, as step 8 of "Setting it up" does.

It prints each database dumped and each file uploaded, and exits non zero if any step failed. A
refused upload shows only its status, such as `403`, since `curl --fail` keeps the provider's
reply out of the log. The likeliest cause on a first run is a value pasted by hand that lost a
character: an AWS key id is 20 characters and starts with `AKIA`, and its secret is 40. The
stand in bucket of the tests checks no signature, so **this first real run is the check** that the
provider accepts `curl`'s signature and the `Content-MD5`: look in the bucket for one file per
database under the prefix, and do step 4 of the bucket's setup. Every release runs `backup now`
before it migrates, see "Releasing".

### Restoring

`restore` decrypts one file with the private key given on standard input, and runs
`pg_restore --exit-on-error --single-transaction` as the superuser, so owners and grants come back
as they were, all of the dump or none of it. The superuser's password is given to that one run by
the person running it; the `backup` service's own environment never has it.

1. **Get the file.** A file still in the volume is named by its name alone. One from the bucket,
   downloaded from the provider's console, is mounted into the run, as in step 3.
2. **Choose the target.** By default the dump goes back into the database of its name. It must have
   no table in `public`, or the restore refuses and changes nothing. `--as <name>` restores beside
   it under another name, to look at an old backup next to the live one; `--replace` drops the
   target and creates it again first, for a live database that is broken. A target created this
   way is owned by the owner of the database it replaces, or of the database of the dump's name,
   with the same grants on it, so its app role connects as before. On a fresh volume the init
   scripts have made each service's database empty, so a plain restore of each is the way back.
3. **Run it**, from this folder, with the superuser's password in the shell and the private key on
   standard input. Copy the key from the password manager and pipe it from the clipboard, so it
   never lands in a file on the machine:

   ```zsh
   export POSTGRES_PASSWORD="$(grep '^POSTGRES_PASSWORD=' .env | cut -d= -f2-)"
   pbpaste | docker compose -p <project> run --rm -T -e POSTGRES_PASSWORD backup \
     restore brain 20261115T020004Z-brain.dump.age --as brain_old
   ```

   Then copy something else over the clipboard, and `unset POSTGRES_PASSWORD`. `-T` is needed for
   the key to arrive on standard input. For a file from the bucket, add
   `-v "$PWD/20261115T020004Z-brain.dump.age:/restore/file.age:ro"` before `backup`, and give
   `/restore/file.age` as the file.
4. **Check it** before pointing anything at it: the tables and their row counts, as the superuser.
   A restore under `--as` is dropped when you are done with it,
   `docker compose -p <project> exec -T postgres psql -U postgres -c 'DROP DATABASE brain_old'`.

Before anything is dropped, `restore` checks that the file decrypts in full with the key and holds
a `pg_dump` archive. `age` reads the key from standard input once; the script holds it in memory
and hands it to `age` on a pipe, so it is never written to a file inside the container.

### Testing the backups

`tests/backup.test.sh` runs from `check.sh` against its throwaway project, never `platform-hosted`,
which it refuses. It makes its own `age` key pair in the backup image and removes it at exit,
creates a database `probe` with a table under forced row level security holding rows of two users,
and checks: every database is dumped, encrypted and uploaded byte for byte with a signed request
and a matching `Content-MD5`; every database restores under another name with the same tables,
row counts, row hashes in primary key order, owners, grants and policies, and the app role reads
the copy through its policy; a non empty target is refused without `--replace`; a failed upload is
a failed backup with the status saying so; local retention; each setting missing or malformed; no
secret in the output, the status or any program's arguments; the backup role reads and cannot
write; and the schedule's sleep around `BACKUP_AT` and across both daylight saving changes.

Its bucket is `tests/s3_stub.py`, Python's standard library only, run as `s3stub` on
`python:3.14-slim-trixie` and published nowhere. It stores each `PUT`, refuses one without an
`AWS4-HMAC-SHA256` authorization or with a `Content-MD5` that does not match, and refuses
everything while told to. It does not verify the signature; the first real backup is the check
of that.

## check.sh

`check.sh` proves the stack works, on a throwaway copy. From the repository root, with Docker
running, and `uv`, Playwright's Chromium and `design/ui`'s packages installed for the acceptance
suite, which it never installs (from `e2e/`, `uv run playwright install chromium`, and from
`design/ui/`, `npm ci`, for the `axe-core` its accessibility checks inject), and `platform.test`
resolving to `127.0.0.1`, as for the dev suite:

```zsh
bash infra/hosted/check.sh
```

`HOSTED_SUITE` says how much of the acceptance suite runs: `whole`, the default, every test but
those marked `dev_stack_only`, or `short`, the files `short_suite` names in `check.sh`:
`tests/test_look.py`, which opens every page, and `tests/test_front_page.py`, which renders every
feature's card and holds the `hosted_only` tests, still without `dev_stack_only`. Any other value is
refused before any docker command runs. A run by hand is the whole suite, and CI runs the short one,
see "In CI".

It runs `tests/agree.test.sh` and `tests/root-processes.test.sh` first, then makes passwords, a
signing key and backup settings for this run in a temporary env file, building the core's and the backup's images to make the last two,
and starts the stand in bucket. Then it starts the project `hostedcheck` the way the real copy is
released, with `scripts/deploy/release.sh --local`: every image built, Postgres and its scripts, a
backup, every `*-migrate` service, the rest started and each health path answering through the
proxy, see "Releasing". It starts the test front last, and waits up to 180 seconds for each health
path `scripts/dev/services.sh health` lists to answer `200` through it. The test front,
`front/`, is `caddy:2` with `tls internal`, serving `https://platform.test:9443` on
`127.0.0.1:9443` and proxying to `proxy:80`, standing in for `tailscale serve`; its file is added
with a second `-f` and is no part of the hosted copy. The stand in bucket, `s3stub`, is added the
same way, from `tests/compose.yaml`, see "Testing the backups". Its images are tagged `check`, so it never
retags one the real copy runs.

It prints `ok <name>` or `FAIL <name>` for each case and exits non zero if any failed:

- `agree_test`, `tests/agree.test.sh` passes;
- `root_processes_test`, `tests/root-processes.test.sh` passes: the reading behind
  `no_container_runs_as_root`, with a fake `docker` on `PATH`, so it needs no Docker;
- `it_refuses_the_real_project`: with `HOSTED_PROJECT=platform-hosted` it exits non zero before
  running any docker command;
- `a_release_brings_the_stack_up`: `release.sh --local` exits `0` on this copy, so every step of a
  release passed, its own health check through the proxy among them;
- `the_stack_builds_and_every_service_answers`: the build, every migration, every health path
  answering `200` through the front, and `/canary/api/whoami` answering `401`;
- `the_design_files_and_the_gallery_are_served`: `/design/tokens.css` and `/design/gallery/`
  answer `200`, and `/design/DESIGN.md` answers `404`;
- `nothing_but_the_proxy_is_published`: of the project's containers only the proxy and the front
  publish a port, both on `127.0.0.1`;
- `the_worker_base_context_is_packed`: Dev flow's image, as the release built it, holds
  `/app/worker-context.tar.gz` with `devflow/worker.Dockerfile` in it, and building it with
  `docker build -f devflow/worker.Dockerfile -` and the tarball on standard input, as a machine
  does, gives an image whose worker runs, refusing to start without its settings; built under a tag
  of its own and removed after;
- `no_container_runs_as_root`: every process of each service in `compose.yaml` that has replicas
  runs as a user id other than 0. The front, which is not one of them, runs as Caddy's image does.
  `tests/root-processes.sh` reads each with `docker top`, and a service whose reading has a process
  of uid 0 is read again after 2 seconds; it fails only for a pid with uid 0 in both, and for a
  service not running or with no process. So a process that runs as root for less than 2 seconds
  is not found: Postgres's health check, `pg_isready` every 2 seconds, runs as root for a moment,
  since `postgres:18` names no user. The check is for a service that runs as root, which stays;
- `the_acceptance_suite_passes_against_the_containers`: one `backup now`, so the status file the
  front page's backup line reads exists, then the suite in `e2e/` `HOSTED_SUITE` selects, the
  whole one or the short one, without the tests marked `dev_stack_only`, passes against
  `https://platform.test:9443`, with invite codes and reset tokens made in the core's container
  through `E2E_CORE_COMMAND`, and the status file read and replaced in the backup's container
  through `E2E_BACKUP_STATUS_READ` and `E2E_BACKUP_STATUS_WRITE`, see "Fixtures" in
  `e2e/README.md`. Its output is shown as it runs, and it says so when `uv` or Chromium is
  missing. A test that fails here because of the hosted shape is fixed in the image or the compose file, never marked; see "Markers" in
  `e2e/README.md`. Its screenshots land in `e2e/screenshots/` and are not published;
- `base_image_test`, `devflow/tests/image/base-image.test.sh` passes: it builds the worker's base
  image under a tag of its own, from the repository, and checks the agent
  cannot read the worker's files and that the worker, Claude Code, git and node run;
- `backup_test`, `tests/backup.test.sh` passes, after the suite so the databases it backs up hold
  the suite's data, see "Testing the backups";
- `it_leaves_nothing_behind`: after the run, and after a run made to fail once Postgres is up, no
  container, network or volume of the project exists;
- `it_saves_the_logs_of_a_failed_run`: that failed run wrote Postgres's log and its container's
  state to a directory before its teardown, as a failed case does to `HOSTED_CHECK_LOGS`.

With `HOSTED_CHECK_LOGS` naming a directory, a run in which any case failed writes the project's
`docker compose ps -a`, as `ps.log`, and `docker compose logs`, as `compose.log`, there before the
teardown removes the containers. CI's hosted job sets it and uploads the directory, see "In CI".

It always ends with `docker compose down -v` for its project, by a trap, and removes nothing else:
images and Docker's build cache stay, so a second run builds only what changed. `HOSTED_PROJECT`
names another project, for two runs side by side. It works while the dev stack is up, since it
uses neither its ports, 80, 443 and 5432, nor its project. Later slices add their cases to it.

`tests/agree.test.sh` reads files only and needs no Docker, in the style of
`scripts/ci/services.test.sh`: each manifest entry is a compose service on its port with its
`-migrate` service, no serving service has an owner's URL, the hosted registry and Caddyfile match
the dev ones, the proxy's image holds every design path it serves, every variable the compose file
reads is in `.env.example`, every install in a Dockerfile, `devflow/worker.Dockerfile` among them,
is locked, by the rules in
`scripts/ci/dockerfile.sh`, which `scripts/ci/workflows-locked.test.sh` also holds every Dockerfile
to on every pull request, the compose file names no
project, and `platform-hosted` is in it only as an image's name, a service's or Dev flow's
`DEVFLOW_WORKER_IMAGE`, the compose file builds no `devflow-worker` and still gives Dev flow
`DEVFLOW_WORKER_IMAGE`, and each script in `infra/postgres/initdb/` is mounted into the hosted Postgres with the
backup role's last, and `check.sh`'s short suite names `tests/test_look.py` and
`tests/test_front_page.py`, each file it names exists, and it holds every file with a `hosted_only`
test. Each check also runs on a broken copy, so it cannot pass by matching nothing.

The suite runs after the cases above. The whole one takes as long as a dev run of it, several
minutes, on top of the build, and the short one a fraction of that; the backup tests take about a
minute more.

### In CI

`.github/workflows/hosted.yml` runs `check.sh` on GitHub's runner, called by `ci.yml` as the job
`hosted` whenever `scripts/ci/changed-areas.sh` prints `hosted=true`, and `ci-ok` fails when it
fails. That is a change under `infra/hosted/`, `scripts/deploy/`, `infra/postgres/` or
`.github/workflows/`, to `infra/services.json`, to any `Dockerfile` or `.dockerignore`, or to any
dependency manifest, lockfile or toolchain pin: `Cargo.toml`, `Cargo.lock`, `rust-toolchain.toml`,
`pyproject.toml`, `uv.lock`, `.python-version`, `package.json`, `package-lock.json`,
`.node-version`, `*.csproj`, `Directory.Packages.props`, `Directory.Build.props`,
`packages.lock.json` and `global.json`. Source code alone does not run it, since building every
image adds minutes to a queue the runner waits on.

A full run, a feature's pull request into `main` or a run started by hand, sets `hosted` with every
other area, see "The check and the gate" in `High-level/docs/agent-workflow.md`.

CI runs the short suite, `HOSTED_SUITE=short`, on every pull request, a feature's too: `ci.yml`
calls `hosted.yml` with its input `suite` set to `short`, unless its caller asks otherwise by
`ci.yml`'s input `hosted_suite`. The whole browser suite runs once in a
full run, in the `e2e` job, against the platform started from the code; running it again against
the containers took 414 seconds on 2026-12-13, 713 tests beside the 710 that job had
already run. What the short suite still proves on the images is that every page opens and every
feature's card renders through the proxy, and the `hosted_only` tests, which nothing else runs.
The build of every image, the backup round trip and the worker image's test run as before. The
whole suite against the containers runs at night: `.github/workflows/nightly.yml` calls `ci.yml`
with a full run and `hosted_suite` set to `whole`, see "The check and the gate" in
`High-level/docs/agent-workflow.md`. On a clone it is `check.sh` with `HOSTED_SUITE` unset.

What that leaves to a release, knowingly: a source change that breaks an image without touching
any of those, such as a new file a service reads at runtime that its Dockerfile does not copy. The
release's build or health check fails, and the release changes nothing, see "Releasing". Running the
check on every pull request waits for the runner's retirement, as the hosting feature records.

The job points `platform.test` at the runner, installs uv, Playwright's Chromium and `design/ui`'s
packages for the suite, and no Rust or .NET, since the images bring their own toolchains. It has no
Docker layer cache, so each run builds every image from nothing, within its 45 minute timeout. On a
failure it uploads `HOSTED_CHECK_LOGS` as the artifact `hosted-logs`.

The job runs on `ubuntu-24.04-arm`, GitHub's `linux/arm64` runner, free for a public repository:
the architecture of the Mac mini, where the hosted copy runs, so the images are proven on what is
released, before it merges. Nothing builds them for `linux/amd64`, since nothing runs them there.
The implementer's local gate, `scripts/dev/gate.sh`, does not run `check.sh`: it built every image
and ran the whole suite a third time in every such run, for what this job checks on every pull
request that sets `hosted`.

## Resources

Building every image at once needs more memory than Docker Desktop's default; the Mac mini's is
raised to 8 GB. The first build fetches every crate and package, and takes several minutes; later
builds reuse Docker's cache.
