# notifications

The notification service tells the owner, on his phone and his computers, when something waits for
him or goes wrong, and keeps a list of what it told him. A source, such as Dev flow, the nightly
backup or the release program, decides that something is worth saying and sends it here; the
service only delivers: accept, hold until its time, deliver, record. It knows nothing about any
feature, writes nothing to the brain and is never evidence about the person, see "Notifications and
reminders" in `High-level/docs/platform-architecture.md`. Its scope and cards are in its feature
issue, #818.

So far it starts, everywhere the platform does, with its database, its routes and its settings;
the owner turns notifications on on a device at `/notifications/settings` and sends himself a test
notification, see "Devices" and "Sending"; and a source says its groups, sends a notification, now
or at a time, and replaces or takes back one not yet sent, which the loop sends to each device, see
"How a feature sends a notification"; and the owner reads what he was told in the list at
`/notifications`, see "The list"; and he chooses which groups he is told about and removes a
device he no longer uses, see "What you are told about" and "Devices". The first real source is
Dev flow, see "Telling the owner" in `devflow/README.md`. It is a service, not a feature: like the
brain and the MCP service it is in `infra/services.json` and both Caddyfiles and not in
`features.toml`, and its row in the menu comes with a later card.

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
- `GET /notifications/api/push-key`, `{"public_key": "…"}`, the VAPID public key a browser subscribes
  with, see "Devices".
- `GET /notifications/api/devices`, the user's devices, and `POST /notifications/api/devices`, a
  browser's push subscription, which turns one on, `201` when new and `200` when it was a device
  already, `422` naming the field for an endpoint or keys that are refused.
- `POST /notifications/api/devices/{id}/test`, the test notification: `200` with the device once a
  push service took it, `404` for a device the user does not have, another user's included, `409`
  for one that is off, or that its push service says is gone, and `502` when it was not taken.
- `DELETE /notifications/api/devices/{id}`, removing a device, `204`, and `404` for one the user
  does not have, see "Devices".
- `GET /notifications/api/groups` and `PUT /notifications/api/groups/{source}/{key}`, the groups
  the sources offer and the user's choice for one, see "What you are told about".
- `PUT /notifications/api/source/groups`, `POST /notifications/api/source/notifications` and
  `DELETE /notifications/api/source/waiting/{slot}?to=…`, a source's three, with its key and never
  a token, see "Sources" and "How a feature sends a notification".
- `GET /notifications/api/notifications`, `POST /notifications/api/notifications/read`,
  `POST /notifications/api/notifications/{id}/read` and `GET /notifications/api/unread`, the
  user's list, marking it read and the number of unread, see "The list".
- `GET /notifications`, `GET /notifications/settings` and `GET /notifications/open/{id}`, the
  pages, `web/`'s build, behind the `Page` policy: without a session a `303` to
  `/auth/refresh?return_to=…`, the core's refresh. The built files are under
  `/notifications/assets/`, and the service worker is `/notifications/sw.js`, both with no token,
  and anything else under `/notifications` is `404`.

Every request that changes state must carry the platform's own `Origin`, PlatformAuth's middleware
in front of routing, but a source's, see "Sources". Its API is under `/notifications/api/`, port
8086.

### Agents

No route names an agent level, so every agent token, at every level, is answered as no token: a
`303` on the page and a `401` on the API. `IsolationTests` sends one to each route the app maps, so
a route added later is covered. Agents reading or sending notifications is not in this feature.

## Sources

A source authenticates with a key of its own, `Authorization: Bearer ntf_…`, as Dev flow's workers
do, since a background loop has no user's token. The key names the source, and lets it say its
groups, send its notifications and take them back, and nothing else: it reads no list, no device
and no setting, and opens no user's route, which answers it as no token, a `401` or the redirect to
refresh. A source's route takes only a key, `SourceAuthentication` in `src/Notifications/Sources/`:
no key, a wrong one, a user's token and an agent's are a `401` with an empty body, and the cookie is
never read, so a browser's session cannot reach one. So the source routes sit outside the `Origin`
check, as Dev flow's worker routes do: no browser sends the header by itself. The key in a request
is never logged, and neither are a title and a body. There are three, each a setting given to the
service and to its source, under the name the source knows it by:

| Source          | The service's setting       | The source's                  |
| --------------- | --------------------------- | ----------------------------- |
| Dev flow        | `NOTIFICATIONS_KEY_DEVFLOW` | `DEVFLOW_NOTIFICATIONS_KEY`, with `DEVFLOW_NOTIFICATIONS_URL` |
| The backup job  | `NOTIFICATIONS_KEY_BACKUP`  | `BACKUP_NOTIFICATIONS_KEY`, with `BACKUP_NOTIFICATIONS_URL` |
| The release program | `NOTIFICATIONS_KEY_RELEASE` | read by the program from the clone's `infra/hosted/.env`, see "Telling the owner" under "Releasing from a page" in `infra/hosted/README.md` |

Each is `ntf_` followed by 48 lowercase hex characters, made with
`printf 'ntf_%s\n' "$(openssl rand -hex 24)"`. The service refuses to start when one is missing or
malformed, or when two are the same, naming the setting and never showing a key. It keeps only each
key's SHA-256, made as it starts, and compares a presented key with every one in constant time,
`SourceKeys` in `src/Notifications/Settings/`. Dev flow reads its two, see "Telling the owner" in
`devflow/README.md`, and no caller waits for the service: each goes on when it is down.

Only `backup` and `release` may send to `everyone`, and take back from everyone, since their news
is every account's, as the backup line on Home is shown to every account; `devflow` gets `403`.
Which may is written beside the key's setting, `SourceKeys.Entries`.

Whoever holds a key and can reach the service can send false notifications in that source's name
until it is changed, so a notification's link is only ever a path on the platform.

## How a feature sends a notification

Written for whoever adds the next source. The service knows nothing about any feature: it never
asks whether a card stopped or how many cards are due. A source works out its own condition and
sends, and the service accepts, holds it until its time, judges whether the owner wants its group,
sends it to each of his devices and keeps it in his list. A new source needs a key, its list of
groups and its calls, and no change to the service's code but its key's setting, in
`SourceKeys.Entries`, and the settings that carry the key to it, see "Sources". The routes are in
`src/Notifications/Sources/`, and their schema is `contracts/notifications/openapi.json`. Every call
carries `Authorization: Bearer ntf_…`; a source keeps working when the service is down, and
sends again later, which `id` makes safe.

**Say its groups, as it starts.** `PUT /notifications/api/source/groups`:

```json
{"name": "Dev flow", "groups": [
  {"key": "stopped", "name": "Something stopped", "description": "A card or a feature stopped and waits for you.", "on_by_default": true},
  {"key": "decision", "name": "Decisions to look at", "description": "A decision an agent made that you may want to change.", "on_by_default": false}
]}
```

`name` is shown above the groups, and the groups in the order given. It is the whole list, `204`,
and safe to send again: a name, a description, a default and the order change, a new group is
added, and one left out is no longer offered, is refused when sent to, and makes one waiting in it
off when it is due. What the owner chose for a group is kept, one left out included, for when it is
offered again. Two sources may have the same `name`; their groups are then shown together under it,
as Backups and Releases are under Platform. The rows are in `groups`, one source's never touched by
another's PUT.

**Send a notification.** `POST /notifications/api/source/notifications`:

```json
{"id": "card-812-stopped-3", "group": "stopped", "to": "<user id>",
 "title": "A card stopped", "body": "#812 stopped: its check failed twice.",
 "path": "/devflow/cards/812", "send_at": "2027-01-03T08:00:00+01:00", "slot": "card-812"}
```

`202` when accepted. `send_at` and `slot` are optional: without `send_at` it is sent now, and one
whose time has passed, as after the service or the source was down, is sent at once.

- `id`, chosen by the source: the same `id` twice from one source to one user is one notification,
  even with other words, so sending again after a failed request is safe. An `id` already known,
  waiting, sent, replaced or taken back, changes nothing and is `202` too. Make it name the event,
  so a new event, or the same thing worked out again, gets a new one.
- `group`, one of the source's keys. Whether the owner wants it is judged when it is due, not when
  it was accepted: turned off meanwhile, it is neither sent nor listed.
- `to`, a user's id, or `everyone`, every account that has used notifications, see "Who it is
  for", which only `backup` and `release` may send to; `devflow` gets `403`.
- `title`, at most 120 characters, and `body`, at most 300, plain text, never markup, and never
  empty. A source shortens its own text: too long is refused, never cut.
- `path`, where a press leads, on the phone and in the list: a path on the platform, beginning with
  exactly one `/`, with no `\`, whitespace or control character, so never an address elsewhere,
  since whoever holds a leaked key could otherwise lead the owner anywhere.
- `send_at`, RFC 3339 with an offset, at most a year away.
- `slot`, at most 200 characters, see below. `id` is at most 200 too.

What is malformed is a `422` whose `errors` name each field, and nothing is kept.

**Replace or take back one not yet sent, with `slot`.** At most one waiting notification of a
source's to one user is in a slot: a new one in it replaces the one waiting, which is then never
sent, and `DELETE /notifications/api/source/waiting/{slot}?to=<user id or everyone>` takes back the
one waiting, `204` whether or not anything waited. One already sent in the slot is left as it was,
in the list and on the phone; the new one waits beside it. A slot is the source's own name for "the
one notification about this", and the two worked examples are:

- **Review, "12 cards are due, tomorrow at 08:00".** Each time the owner grades or adds cards,
  Review works out how many will be due tomorrow morning and, when it is worth saying, sends
  `{"id": "due-2027-01-03@2027-01-02T17:40:12Z", "slot": "due-2027-01-03", "send_at":
  "2027-01-03T08:00:00+01:00", "title": "12 cards are due", …}`. When the count changes to 15
  before 08:00 it sends again with a new id, made when it worked the count out again, in the same
  slot, which replaces the one waiting, so the owner gets one notification, with the count as it
  was last worked out. An id made of the count alone would go wrong: back at 12, it is an id
  already known, which changes nothing, and 15 would be sent. When nothing will be due it takes
  the slot back. The condition, "more than 20 are due" or any other, is Review's, never the
  service's. The slot names the day, so tomorrow's notification never replaces today's, which has
  been sent.
- **Workbench, "starts in 10 minutes".** When a session is planned for 14:00, Workbench sends
  `{"id": "session-41-r1", "slot": "session-41", "send_at": "…T13:50:00…", "title": "A session
  starts in 10 minutes", …}`, the id holding the session's revision. Moved to 15:00, it sends
  `session-41-r2` in the slot `session-41`, replacing the 13:50 one with a 14:50 one; cancelled,
  it takes back `session-41`.
  Once 13:50 has passed and it was sent, moving the session sends a new one beside it.

A notification waiting is held in `notifications`, and sent by the loop, see "Sending". The service
never holds the source's condition, only what to say and when.

## Who it is for

A notification is for one user, or for `everyone`: each account that has used notifications, the
`recipients`, from the first time it opens a page of this service, turns on a device or asks for
its number of unread. A notification to a user who is not one yet makes them one. `everyone` is
the recipients when the notification is accepted, each with a notification of their own, and
taking one back from `everyone` takes it back from each. A user with no device still gets it in
the list.

Recording a recipient on a GET, a page or the number of unread, is the one state this service
changes on a GET, a named exception in "How a feature authenticates" in
`High-level/docs/feature-contract.md`: it is an insert of the account's own id and the time, which
does nothing when it is one already, so a forged request gains nothing. A page whose insert fails
is served all the same, and the next one tries again.

`recipients` and `groups` are the two tables not scoped to a user, which `IsolationTests` names as
the exceptions. `groups` is the sources' own lists and holds nothing about a person.
`recipients` holds only the ids of the accounts and when each was first seen, which the loop reads
with no user to know whose notifications to look at, as Dev flow's `poll_targets`, and everything
after that runs as the user through the door. Everyone may read it, but a row is added only as its
own user, and the app can neither change nor remove one.

## The list

What the platform told the owner, at `/notifications`, is the notifications sent to him in the last
30 days, the time one is kept, newest first by when it was sent. One that waits for its time, was
replaced or taken back, or was in a group that was off when it was due, is not in it. The
routes are users', `Listing/ListEndpoints.cs` in `src/Notifications/`, each the user's own through
the door:

- `GET /notifications/api/notifications`, `{"notifications": [...], "more": false}`, 50 at a time,
  and with `?before=<id>`, the last one shown, the 50 before it; a `before` that is not in the list
  is a `422` naming it. Each has its `id`, `title`, `body`, `path`, `source_name` and `group_name`,
  the names its source gave, its group's key when the source no longer offers it, `sent_at`, and
  `read_at`, null while it is new.
- `POST /notifications/api/notifications/read`, `{"up_to": "<id of the newest shown>"}`, marks read
  every one up to it in the list's order, and none newer, so one that came after the page read the
  list stays new; `204`, `404` for an id the user does not have, `422` without one.
- `POST /notifications/api/notifications/{id}/read`, opening one: `200` with it, its path to go on
  to, `404` for one the user does not have, another's and one still waiting included.
- `GET /notifications/api/unread`, `{"unread": n}`, those in the list not read, for the bell.

One read keeps the time it was first read, `read_at`, from `migrations/0006_read.sql`. A `GET`
never marks anything: marking is only ever one of the two `POST`s, behind the `Origin` check, as
"How a feature authenticates" in `High-level/docs/feature-contract.md` requires. The one thing a
`GET` changes is the account becoming a recipient, on a page and on the number of unread, see "Who
it is for".

**The page.** It lists them under day headings, "Today", "Yesterday" and the date, in the browser's
time, 50 at a time with "Show more". A row is the whole link to the notification's path, with its
title, its text, its source's name, its group and its time, and while it is new "New" on the right
and its title heavier. Once the page has drawn the list it marks it read up to the newest it shows,
and the marks stay until the owner leaves the page, so he sees what was new; back on it from a row,
the list is read again and shows them read. A device's failure is not shown here: the devices on
the settings page say which no longer receives. Empty, it says "Nothing yet. What the platform
tells you about shows here for 30 days.", and, when no device is on, links to turning one on.
"Settings", at the top right, is Notification settings.

**The address that opens one.** A notification on a device opens
`/notifications/open/<id>?path=<its path>`, which the loop puts in the message as its path, see
"Sending". It is a page of the service, so a session that has run out gets the ordinary refresh,
and it changes nothing as it is served: the page marks the notification read with
`POST /notifications/api/notifications/{id}/read`, then replaces itself with the path the service
answers, so going back does not come to it again. When marking fails it goes on to the path beside
the id all the same, and an id that is unknown or another's goes to `/notifications`. Only ever a
path on the platform: one that is not, whatever the query holds, is `/notifications`, by the same
rule as the service worker's. A path so long that the address would pass 2000 characters is left
out of it, and the page then goes on to the path the service answers. The test notification is not
in the list, and opens `/notifications/settings` as before.

## What you are told about

The owner chooses which groups he is told about, on `/notifications/settings` under "What you are
told about". The routes are users', `Choices/ChoiceEndpoints.cs` in `src/Notifications/`, each the
user's own through the door:

- `GET /notifications/api/groups`, `{"sources": [{"name": "Dev flow", "groups": [...]}, ...]}`:
  every group a source offers, one part per source's display name, in alphabetical order, and in
  each the groups in the source's own order, one source after another where two share a name, as
  the backup job and the release program share "Platform". Each has its `source`, `key`, `name`,
  `description` and `on`: his choice, or the source's default until he chooses.
- `PUT /notifications/api/groups/{source}/{key}`, `{"on": false}`, his choice: `200` with the group
  as now shown, `404` for a group no source offers, one it has left out included, and `422`
  without `on`.

A choice is a row in `group_choices`, his alone, for every device: there are no choices per
device. Until he chooses, a group follows its source's default, as the source changes it; once he
has chosen, a change of default no longer moves it, even when the default comes to be what he
chose. A group the source leaves out is not shown, and his choice for it is kept, for when it is
offered again. A source that says its groups later appears by itself, with no change here.

What he chooses is judged when a notification is due, not when it was accepted, see "Sending":
turning a group off takes nothing away from the list, and one waiting in it when it comes due is
`off`, neither sent nor listed; turned on again, the next one is. There is no switch for a whole
source, since each has few groups.

**The page.** One part per display name, its name over it, and in it a switch per group, `Switch`
from `@platform/ui`, its name the switch's label and its description under it. A switch saves at
once; while it saves it cannot be pressed again, and one that could not be saved goes back to what
the service keeps and says so under it, "Not turned off: …". With nothing on offer it says that a
feature that sends notifications shows there by itself.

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

With `fake` and no key set, the service makes a key for the process as it starts, so a browser can
still subscribe; nothing is signed with it.

## Devices

A device is one browser's push subscription, RFC 8030: the push service's address for it, its
`endpoint`, and the browser's P-256 public key and auth secret, `p256dh` and `auth`, RFC 8291,
which a message is encrypted to. The owner turns it on from that browser, on
`/notifications/settings`, and the page posts the subscription to `POST /notifications/api/devices`.
They are in `devices`, `migrations/0002_devices.sql`: `user_id`, `id`, `name`, `endpoint`, `p256dh`,
`auth`, `added_at`, `last_sent_at` and `off_at`, guarded as every scoped table, so another user's
device is neither listed nor sent to. One endpoint is one device for a user: turning it on again
keeps its id, name and `added_at`, takes the keys the browser gives now, and clears `off_at`. The
same browser turned on by two accounts is a device of each, since the index is on `user_id` and
`endpoint`. Its name, `DeviceName`, is made from the `User-Agent` of the request that turned it on,
the browser and the system, such as "iPhone" or "Chrome on Mac", and cannot be changed yet; an
iPad's Safari says it is a Mac, so it is named "Safari on Mac".

**Removing a device**, `DELETE /notifications/api/devices/{id}`, is "Remove" on its row, which asks
first in a dialog, "Remove iPhone?": the row goes, and with it its deliveries, by their reference,
so nothing waiting for it is sent and nothing more is made for it; the list keeps what it was sent.
`204`, and `404` for a device the user does not have, another user's and one removed already
included. Removing the device the page is on also ends the browser's own subscription, so the page
offers "Turn on notifications" again; turned on again, any device is a new one, with a new id.

**The allowed hosts.** The service sends to whatever address a device holds, so an address is the
one thing a caller could use to make it call something else: a service on the Mac mini, Postgres,
or a host on the tailnet. So an endpoint is taken only as `https`, without a port, a user or a
password, on `*.push.apple.com`, `fcm.googleapis.com`, `*.push.services.mozilla.com` or
`*.notify.windows.com`, the push services of Safari, Chrome and Edge on Android and elsewhere,
Firefox, and Edge on Windows, `PushAddress` in `src/Notifications/Devices/`. Hosts are compared by
whole labels, so `evilpush.apple.com` and `web.push.apple.com.example.com` are refused, and an IP
address and `localhost` are no allowed host's name. Only lower case letters, digits, dots and
hyphens make the host, and the rest holds no backslash, whitespace or control character, so no
parser reads another host out of it. A refused address is a `422` naming `endpoint`, and nothing
is stored. It is checked again before every send, whatever the table holds.

## Sending

Sending is behind one interface, `IPushSender` in `src/Notifications/Push/`, so another channel,
such as an iPhone app's, can be added beside Web Push. `NOTIFICATIONS_PUSH` chooses:

- **`WebPushSender`**, with `web`: the message, JSON of its `id`, `title`, `body` and `path`, is
  encrypted to the device, RFC 8291 in the `aes128gcm` coding of RFC 8188, signed with VAPID,
  RFC 8292, `Authorization: vapid t=<jwt>, k=<public key>`, the JWT's `aud` the push service's
  origin and its `sub` the platform's public origin, never the owner's email address, since it is
  sent to Apple and the others, and posted to the endpoint with `TTL: 86400`, so a phone that is
  off for a night still gets it. It goes out on `PushHttp`, the service's own `HttpClient`, which
  never follows a redirect, so a push service cannot send the service on to another address, and
  ends a send after 10 seconds.
- **`FakePushSender`**, with `fake`: sends nothing and keeps what it would have sent, in memory.

A `2xx` is sent, and `last_sent_at` is set. A `404` or `410` says the subscription is gone: the
device is off, `off_at`, and nothing more is sent to it until it is turned on again on that device.
Anything else, a `429`, a `5xx`, a redirect, or no answer in time, leaves it on and says why. The
page says "Sent", never "Delivered": a push service taking a message does not prove that the phone
showed it.

**The loop**, `Sender` and `SendLoop` in `src/Notifications/Sending/`, sends what sources sent. It
looks as the service starts, every 5 seconds after, and at once when something is accepted for
now. Each look reads `recipients` with no user, the one thing it reads so, and then, as each
recipient through the door:

1. Each waiting notification whose `send_at` has come is taken with `FOR UPDATE SKIP LOCKED` and
   judged: when its group is on, the owner's choice in `group_choices` or else the group's
   default, it is `sent`, in the list, with a row in `deliveries` for each of the user's devices
   that is on; when it is off, or its group is no longer offered, it is `off`, neither sent nor
   listed.
2. Each delivery due is taken with `FOR UPDATE SKIP LOCKED` and moved two minutes on, its lease, in
   one transaction, then sent outside any transaction, eight at a time, each recorded as it ends,
   so one device that is slow or failing holds back no other. So two loops at once, as two
   processes would be, send a notification to a device once: each takes a row the other has not.
   A push service that fails, `Failed` above, is tried again after 1, 5, 15 and 60 minutes and
   then hourly, for as long as the next try is within a day of the first, and then given up,
   `failed`, leaving the device on. One that is gone turns the device off, as the test does.
3. Once a day, the notifications settled more than 30 days ago are removed, with their
   deliveries.

A crash between sending and recording can send one twice, when its lease runs out; the
notification's id is its `tag` on the device, so the device shows one. The message is the
notification's id, title and body, and for its path the address that opens it,
`/notifications/open/<id>?path=<its path>`, which marks it read and goes on, see "The list".
Nothing it logs holds a title, a body or a key: ids and the push service's answer.

**Why not the WebPush package.** The card named `WebPush` 1.0.13 from NuGet for the encryption and
the signing. That package sends only the drafts before the RFCs: `Content-Encoding: aesgcm` with
`Encryption` and `Crypto-Key` headers, and `Authorization: WebPush <jwt>` with the key in
`Crypto-Key: p256ecdsa=…`. RFC 8291 and RFC 8292 are `aes128gcm` and `vapid t=…, k=…`, and
Apple's push service, the one this feature is for, takes the RFCs. So it is written on .NET's own
primitives, ECDH, HKDF, AES-GCM and ECDSA, in `WebPushCrypto.cs`, about a hundred lines, with no
dependency. `PushTests.The_encryption_is_rfc_8291s` holds it to RFC 8291's own example, byte for
byte, and `PushTests` reads each message a stand in push service takes as the browser would.

**The test notification**, `POST /notifications/api/devices/{id}/test`: "A test from Platform",
"Notifications reach this device.", opening `/notifications/settings`.

## The service worker

`/notifications/sw.js`, scope `/notifications/`, built by Vite from `web/src/sw/worker.ts` to
`web/dist/sw.js`, at that fixed name since a browser registers it by its address, and served with
no token. It is a build of its own, `vite build --mode worker` in `npm run build`, so it is one file
that imports nothing, as a classic worker must be, though the page uses its functions too. It
handles `push` and `notificationclick` and has no `fetch` handler, so it never stands between the
browser and the platform. Every `push` shows a notification, with the message's id as its `tag`,
so the same one delivered twice shows once, and one it cannot read shows all the same, since iOS
takes the permission away from an app that stays silent. A press focuses the platform's
window at the message's path, takes a window the worker controls there, or opens one; a path that
does not begin with exactly one `/`, or holds a backslash, whitespace or a control character, opens
`/notifications` instead, so a press only ever opens the platform. Its functions are in
`web/src/sw/logic.ts`, tested there. The page registers it on the press that turns a device on and
uses the registration it gets back, never `navigator.serviceWorker.ready`, since the page's own
address may be outside the scope.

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
Review's does, the second `devices`, see "Devices", the third `groups`, `group_choices` and
`recipients`, the fourth `notifications` and the fifth `deliveries`, see "How a feature sends a
notification", "Who it is for" and "Sending", and the sixth the time one was read, see "The list".
Each table comes with the card that needs it, scoped by user through the door, `UserDb`, with row
level security, which `IsolationTests` holds every table to but `groups` and `recipients`, the two
exceptions it names, see "Who it is for".

## The page

`web/`, a React application built with Vite into `web/dist`, which the service serves and refuses
to start without, its `sw.js` included. Each page is in the platform's frame, the design files and
`<platform-nav>` loaded from the proxy at runtime, and links the web app manifest, so the platform
can be added to a Home Screen from here, see "The design folder" in `infra/README.md`.

- `/notifications/settings`, "Notification settings", with the path "Settings / Notification
  settings", reached from the row "Notifications" in the core's Settings, card Account, which the
  menu marks. "This device" says what stands between this device and notifications, in order: on
  an iPhone or iPad outside the Home Screen, where there is no Push API, how to add the platform
  there, press Share in Safari, choose "Add to Home Screen", open Platform from there, sign in again
  and come back through Settings; a browser without push says so; a permission denied says where to
  change it, the Settings app on an iPhone and the site's settings elsewhere; and otherwise "Turn on
  notifications", which asks for the permission on the press, as iOS requires. Once on, it says so,
  the browser keeping the device's id to know which one it is. "Your devices" lists each with its
  name, when something was last sent to it, "Send a test" and "Remove"; one that is off says "No
  longer receives notifications. Turn it on again on that device.", with "Remove" alone. Last, "What
  you are told about", a switch per group, see "What you are told about".
- `/notifications`, "Notifications", the list of what the platform told the owner, reached from a
  notification on a device until the bell, a later card, leads to it, and with its "Settings" to
  Notification settings, see "The list".
- `/notifications/open/<id>`, where a notification on a device leads, which marks it read and goes
  on to its path, see "The list".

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
Review's version, with Review's test packages. Web Push's encryption and signing are .NET's own
cryptography, with no package, see "Why not the WebPush package" in "Sending".
