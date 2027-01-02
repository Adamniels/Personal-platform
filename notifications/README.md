# notifications

The notification service tells the owner, on his phone and his computers, when something waits for
him or goes wrong, and keeps a list of what it told him. A source, such as Dev flow, the nightly
backup or the release program, decides that something is worth saying and sends it here; the
service only delivers: accept, hold until its time, deliver, record. It knows nothing about any
feature, writes nothing to the brain and is never evidence about the person, see "Notifications and
reminders" in `High-level/docs/platform-architecture.md`. Its scope and cards are in its feature
issue, #818.

So far it starts, everywhere the platform does, with its database, its routes and its settings, and
a page at `/notifications` that opens; the notifications themselves come with the cards after this
one. It is a service, not a feature: like the brain and the MCP service it is in
`infra/services.json` and both Caddyfiles and not in `features.toml`, and its row in the menu comes
with a later card.

## Why C#

The architecture left the language to this design and said Rust would fit. It is C#, on .NET 10,
an ASP.NET Core minimal API app built as Review is, since `libs/dotnet/PlatformAuth` and
`libs/dotnet/PlatformData` already hold token verification and isolation between users, security
code whose flaws are silent, which Rust would need written again. Rust becomes the better choice
once several small services would share such libraries.

## What it serves

- `GET /notifications/api/health`, `{"status": "ok"}`, without a token. It answers whenever the
  process serves, and says nothing about what it depends on.
- `GET /notifications/api/whoami`, `{"account_id": "<sub>"}`, the account the request's token
  names, `401` with an empty body without a valid one.
- `GET /notifications`, the page, `web/`'s build, behind the `Page` policy: without a session a
  `303` to `/auth/refresh?return_to=…`, the core's refresh. The built files are under
  `/notifications/assets/`, with no token, and anything else under `/notifications` is `404`.

Every request that changes state must carry the platform's own `Origin`, PlatformAuth's middleware
in front of routing. Its API is under `/notifications/api/`, port 8086.

### Agents

No route names an agent level, so every agent token, at every level, is answered as no token: a
`303` on the page and a `401` on the API. `IsolationTests` sends one to each route the app maps, so
a route added later is covered. Agents reading or sending notifications is not in this feature.

## Sources

A source authenticates with a key of its own, `Authorization: Bearer ntf_…`, as Dev flow's workers
do, since a background loop has no user's token. The key names the source, and will let it send and
withdraw that source's notifications and nothing else. There are three, each a setting given to the
service and to its source, under the name the source knows it by:

| Source          | The service's setting       | The source's                  |
| --------------- | --------------------------- | ----------------------------- |
| Dev flow        | `NOTIFICATIONS_KEY_DEVFLOW` | `DEVFLOW_NOTIFICATIONS_KEY`, with `DEVFLOW_NOTIFICATIONS_URL` |
| The backup job  | `NOTIFICATIONS_KEY_BACKUP`  | `BACKUP_NOTIFICATIONS_KEY`, with `BACKUP_NOTIFICATIONS_URL` |
| The release program | `NOTIFICATIONS_KEY_RELEASE` | read by the program from `infra/hosted/.env`, a later card |

Each is `ntf_` followed by 48 lowercase hex characters, made with
`printf 'ntf_%s\n' "$(openssl rand -hex 24)"`. The service refuses to start when one is missing or
malformed, or when two are the same, naming the setting and never showing a key. It keeps only each
key's SHA-256, made as it starts, and compares a presented key with every one in constant time,
`SourceKeys` in `src/Notifications/Settings/`. Nothing reads the callers' settings yet, and neither
caller waits for the service: each goes on when it is down.

Whoever holds a key and can reach the service can send false notifications in that source's name
until it is changed, so a notification's link is only ever a path on the platform.

## How it pushes

`NOTIFICATIONS_PUSH` says how a notification reaches a device: `fake`, the default, keeps it in
memory and nothing leaves the process; `web` sends it with Web Push, the browser's own
notifications. Real Web Push is only where it is asked for: the hosted copy, whose compose file sets
`web` itself, and a copy of a feature opened under Try it, which `.devflow/start.sh` starts with
`DEVFLOW=1` at an https origin. Everywhere else, the laptop, CI and Dev flow's check, it is faked.

With `web`, `NOTIFICATIONS_VAPID_KEY` is required: the private key Web Push is signed with by VAPID,
the standard by which a push service knows which server a message comes from. It is base64 of a
P-256 key in SEC1 DER, made with
`openssl ecparam -name prime256v1 -genkey -noout -outform DER | base64 | tr -d '\n'`, which macOS's
own openssl can. The public key a browser subscribes with is derived from it and is no setting.
With `fake` it is optional, and read all the same when it is set, so a wrong one is found before it
is needed. A copy of a feature makes a key for each start.

## Settings

Read from the environment once, at startup, by `NotificationsSettings` in
`src/Notifications/Settings/`. Unset is the default, and a value that is set must parse, so a typo
stops the service at startup, naming the setting; a secret's value is never in the message. It loads
no `.env` file.

| Setting                          | Default                  | Holds |
| -------------------------------- | ------------------------ | ----- |
| `NOTIFICATIONS_LISTEN_ADDR`      | `127.0.0.1:8086`         | the host and port Kestrel binds |
| `NOTIFICATIONS_CORE_URL`         | `http://127.0.0.1:8080`  | the core's own address, where the key set is fetched |
| `NOTIFICATIONS_PUBLIC_ORIGIN`    | `https://platform.test`  | the origin every state changing request must carry |
| `NOTIFICATIONS_EXPOSE_OPENAPI`   | `0`                      | `1` maps the schema, for the contract test only |
| `NOTIFICATIONS_APP_DATABASE_URL` | required                 | the database as `notifications_app` |
| `NOTIFICATIONS_KEY_DEVFLOW`, `NOTIFICATIONS_KEY_BACKUP`, `NOTIFICATIONS_KEY_RELEASE` | required | each source's key, see "Sources" |
| `NOTIFICATIONS_PUSH`             | `fake`                   | `web` or `fake`, see "How it pushes" |
| `NOTIFICATIONS_VAPID_KEY`        | required with `web`      | the VAPID private key |

Where each comes from:

- **The dev stack**: `scripts/dev/services.sh` gives the service the keys, the push setting and the
  VAPID key from `infra/.env`, by the entry's `settings` in `infra/services.json`, and Dev flow its
  own key as `DEVFLOW_NOTIFICATIONS_KEY`. The three keys are made up for the laptop and written in
  `infra/.env` as the passwords are, see `infra/.env.example`; without them the service does not
  start, naming the first one missing.
- **CI**: `.github/workflows/e2e.yml` writes made up keys into `infra/.env`, and fakes Web Push.
- **Dev flow's check and a copy of a feature**: `write_infra_env` in `.devflow/lib.sh` makes the
  keys for each run, and `.devflow/start.sh` the VAPID key where it sends real Web Push; `demo/seed`
  is given Dev flow's key as `DEMO_NOTIFICATIONS_KEY`.
- **The hosted copy**: `infra/hosted/.env`, see `infra/hosted/.env.example` and
  `infra/hosted/README.md`.

## The database

`notifications`, owned by `notifications_owner`, which runs the migrations, and served as
`notifications_app`, both made by `infra/postgres/initdb/notifications.sh`, see "The databases" in
`infra/README.md`. The migrations are `migrations/*.sql`, embedded in the assembly, and `migrate`
applies them as the owner, with `NOTIFICATIONS_OWNER_DATABASE_URL`, through `PlatformData`'s
migrator, see `libs/dotnet/PlatformData/README.md`. The first holds only the default privileges, as
Review's does; each table comes with the card that needs it, scoped by user through the door,
`UserDb`, with row level security, which `IsolationTests` holds every table to.

## The page

`web/`, a React application built with Vite into `web/dist`, which the service serves and refuses
to start without. It draws the page's header, "Notifications", in the platform's frame, the design
files and `<platform-nav>` loaded from the proxy at runtime. It lists nothing yet.

## The schema

`contracts/notifications/openapi.json` is the service's HTTP schema, generated from the app with
`NOTIFICATIONS_EXPOSE_OPENAPI=1` and checked against what it serves by `ContractTests`. After
changing a route, regenerate it with `UPDATE_CONTRACTS=1 dotnet test --filter ContractTests` and
review the diff. See `contracts/README.md`.

## Running it

From this directory, with the .NET SDK `global.json` pins installed, and the page built first:

```zsh
(cd web && npm ci && npm run build)
```

Locally, from the repository root, `bash scripts/dev/services.sh run notifications migrate` and
`bash scripts/dev/services.sh run notifications start` migrate and start it, with the database
strings and its settings built from `infra/.env`. Its tests, the steps `.github/workflows/dotnet.yml`
runs, against the Postgres in `infra/`:

```zsh
dotnet restore --locked-mode
dotnet format --verify-no-changes --no-restore
dotnet build --no-restore -c Release
NOTIFICATIONS_TEST_ADMIN_DATABASE_URL="postgres://postgres:$(grep '^POSTGRES_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/postgres" \
NOTIFICATIONS_APP_DATABASE_URL="postgres://notifications_app:$(grep '^NOTIFICATIONS_APP_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/notifications" \
  dotnet test --no-build --no-restore -c Release
```

The harness is Review's, see "Running it" in `review/README.md`: a test that needs a database takes
its own copy of a migrated template, and one that needs none takes none. The page's, from `web/`,
are the steps `.github/workflows/web.yml` runs for every frontend, `npm ci`, `npx biome ci .`,
`npx tsc --noEmit`, `npx vitest run` and `npm run build`. The browser tests are
`e2e/tests/test_notifications*.py`.

## Libraries it is built on

`PlatformAuth` and `PlatformData`, by project reference, and `Microsoft.AspNetCore.OpenApi` at
Review's version, with Review's test packages. `WebPush`, for the encryption and signing of Web
Push, comes with the next card.
