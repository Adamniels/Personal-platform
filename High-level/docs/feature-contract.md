# What a feature is, and what it may depend on

Status: exploratory. Nothing is built.

Last updated: 2026 11 17

Isolation of implementation, coupling through contracts. This is what someone building a feature
needs to know. The brain's own internals are in `Brain/docs/`, and the platform wide thinking
these sit inside is in `High-level/docs/platform-architecture.md`.

---

## What a feature is

A feature is whatever registers itself with the core and talks to the brain through the two
contracts below. It owns its data and its frontend.

What sits inside it is its own business, whether that is one thing or several smaller ones
bundled under a general name. Either shape looks identical from the core's and the brain's side,
so there is nothing to standardise and nothing to declare.

A feature may also expose an endpoint with display data for the front page, described in
`Core/docs/core-architecture.md`, and may include the shared nav bar, described in "Navigation" in
`High-level/docs/platform-architecture.md`. Both are optional and neither is a contract.

A feature adds its own part to `demo/seed`, the made up data a copy of the platform is filled with
to try a feature, through its own routes, see "Adding a part" in `demo/README.md`.

## Features own their data

A wiki concept node belongs to the wiki. A learning session belongs to learning. The brain never
holds a copy of any of it.

**A feature sends the brain something once, and that is the whole exchange.** What it sends is
what the brain should learn from that feature, which by the filter in
`Brain/docs/knowledge-model.md` means the things that change an output outside that feature. It
is always a small, deliberately chosen set rather than a feed of everything that happened.

**The evidence comes with it, as readable text that stands on its own.** "Worked through B tree
internals, got the page split case wrong twice, said the material was too basic" is something you
can read and judge years later without asking anything else. Every event carries one, in a field
of its own, see the event shape in `Brain/docs/event-model.md`. The brain never holds a pointer
into a feature and follows it later to find out what it meant.

That matters more than it looks. The trust model rests on "why do you believe this about me"
always being answerable. A pointer makes that conditional on the feature still being up and the
row still existing, so deleting a session would quietly leave the brain holding a claim it can no
longer justify. Self contained evidence makes the answer unconditional, and it is also what keeps
the promise that nothing in the brain is ever destroyed, since a feature cannot destroy it by
deleting its own data.

The cost, worth being clear about: write time is the only chance. Whatever a feature leaves out
of that payload is gone, because an event records a moment and cannot be backfilled. Payloads
should err generous.

The brain embeds what it holds, so memory becomes semantically retrievable. It does not embed
feature content, because it does not have any.

The brain owns what that data means about the person, and that is the whole division.

## How features reach each other

Four different needs cross a feature boundary, and each has a path of its own. They used to be
one rule, all cross feature access goes through the brain, and that was too broad. Routing a
lookup of one specific record through the brain removes no coupling. The asking feature still
depends on the shape of what comes back, the brain now depends on it too, and the brain has
learned a piece of another feature's domain.

**Knowledge about the owner goes through the brain.** What the owner already knows about B trees,
what has gone wrong lately, what they are working towards. A feature asks one place in one
vocabulary and never learns which features exist or how they store things. The brain earns that
by translating into its own model, not by forwarding. A brain that hands a feature's records
across unchanged is a proxy, and a proxy leaves every coupling in place.

**Display and navigation are composed in the browser.** A button in a desk session that opens a
learning session is a link. If desk wants that session's title beside the link, desk's frontend
fetches it from learning with the owner's own token. That is the user holding their own token,
not a feature calling another. A failure stays local: the piece showing learning's data says it
is unavailable and the rest of desk works. Where a feature lives comes from the registry.

**A reference to another feature's record is an address plus a snapshot**, owned by the feature
that holds it. Desk keeps `/learning/sessions/123` together with "B tree internals", the title
at the moment of linking. The address is a path rather than a full URL, so the hostname can
change. The target may move or disappear, and then the link fails while the snapshot stays
readable. Nothing is kept in sync and nothing else holds the link. It is the brain's reasoning
about self contained evidence, applied between features. How the holding feature gets the
address in the first place, pasted by the owner, picked from a list the browser fetches, or
handed over by a link from the other feature, is decided with the first real case.

**A backend may call another feature's backend, under four conditions.** This used to be a ban
with exceptions argued one at a time. It was turned around on 2026 11 12, when the features after
the core were laid out and several of them plainly needed each other: review takes cards from
sessions, learning and news, and a code project shows what the development flow knows. What the
ban protected is kept by the conditions instead.

1. **Through a published contract.** The callee describes the API in a schema, and the caller
   uses a client generated from it, with a fixture under `contracts/` that both sides test
   against, as `contracts/README.md` describes for the token. A feature never calls an endpoint
   the other has not published for it.
2. **In a declared direction, and never in a circle.** If A calls B, B does not call A, directly
   or through others. Calls that form a cycle are how services end up starting, deploying and
   failing together, a distributed monolith. Every allowed direction is listed under "Declared
   calls" below, and adding one is a decision made in planning.
3. **The caller keeps working when the callee is down.** Every call has a timeout, and the part of
   the page or job that needed the answer says it is unavailable while the rest goes on. An
   experimental feature must not be able to take down one that is used every day.
4. **Each feature still owns its data.** Nobody reads another feature's database, and what one
   feature keeps about another's record is still an address plus a snapshot, as above.

**Being allowed to call is not a reason to split.** A boundary costs a network call that can fail
and data that has to be kept consistent across two stores, so it belongs where two things change
independently and reach each other now and then. Things that need each other to draw every page
are one feature, with modules inside it. A session cannot be shown without its project, so
sessions and projects are one feature; a review card only needs a link back to where it came
from, so review can be its own.

The brain and the browser remain the first choice where they fit: knowledge about the owner goes
through the brain, and showing another feature's data beside your own is often simplest in the
browser. A backend call is for when the backend itself needs the answer.

### Declared calls

Every backend call from one service to another, to the brain included, is listed here, as caller,
callee, what is asked for, and what the caller does without an answer. Each one is added when its
feature is planned.

```
Review → brain: POST /brain/api/events, one assessment event per topic of a graded card,
with the owner's token. Without an answer the grade is kept unsent and sent again after that
owner's next request to Review; a refusal is logged and not sent again.

MCP service → core: POST /auth/agent-token, the agent's key exchanged for a five minute agent
token, kept in memory until 30 seconds before it expires. Without an answer the request is
refused with 503 and nothing is kept; a refused key is 401.

MCP service → Review, brain and Dev flow: their APIs, each a tool's call, with the agent token
in the Authorization header and no Origin. Without an answer, or with a 5xx, that tool's answer
names the service, and every other tool keeps working.

Dev flow → notifications: PUT /notifications/api/source/groups, its five groups, as it starts,
and POST /notifications/api/source/notifications, each thing that came to wait for the owner, with
Dev flow's own key. Without an answer it goes on, and says the groups and sends again at its
next look, 30 seconds later; the id makes sending again one notification.

Backup job → notifications: PUT /notifications/api/source/groups, its one group, as it starts,
and POST /notifications/api/source/notifications, a failed attempt and the warning that none was
made, due 26 hours after each attempt, with the backup job's own key, five seconds and at most two
tries each. Without an answer the backup goes on, its result unchanged, and the next attempt sends
again.

Release program → notifications: PUT /notifications/api/source/groups, its one group, and right
after it POST /notifications/api/source/notifications, how a release asked for on the page ended,
with the release program's own key, through the proxy's published address, once the release has
ended and its lock is let go, five seconds and at most six tries ten seconds apart. Without an
answer the release has ended just the same, and the page says how.
```

The direction has no circle: the brain calls no feature, the notification service calls none back,
and nothing calls the MCP service. How
Review sends it is "What Review tells the brain" in `review/README.md`, how the MCP service
calls the others is "Calling the services" in `agents/README.md`, and how Dev flow, the backup job
and the release program tell the owner is "Telling the owner" in `devflow/README.md`, and under
"Backups" and "Releasing from a page" in `infra/hosted/README.md`.

Nothing enforces any of this cryptographically today. The session is one cookie valid at every
feature, so a feature backend receives a credential it could replay against any other one. Per
feature tokens are the answer if that ever stops being acceptable, and
`Core/docs/core-architecture.md` covers why they are not built yet. If they come, they have to
keep composition in the browser working.

## The brain does not connect to feature databases

A feature exposes a narrow read API over its own domain, and the brain calls it. The feature
keeps fast local access to its own database, and cross feature access is one extra hop through
the brain, which is milliseconds and fine.

The alternative, the brain holding direct database connections to every feature, was considered
and dropped. It couples the brain to every feature's internal schema, breaks when a feature
refactors, bypasses the feature's own rules so the brain reimplements them badly, and spreads
credentials around.

## The brain stays out of a feature's domain

It routes, merges, ranks, and remembers. It does not decide what makes a good wiki node, or when
a project task is blocked. Ranking and merging are its own domain, so those are not violations.

Nothing structural enforces this. It is judgment, applied each time a call gets added, and the
place it will go wrong if unwatched is a context call that starts returning advice instead of
facts.

## Brain access sits behind one port per feature

One adapter, not scattered HTTP calls through the codebase.

Worth being clear about why, because the obvious reason is the wrong one. This is not for
portability or future extraction. It is for testability, so a feature can run against a fake
brain in its own test suite, and so the implementation can be swapped without touching callers.

## How finely a feature observes is up to it

Not a global rule. It depends on what the feature does and what the brain should learn from it,
so it gets decided when that feature is designed. The brain owns the verb vocabulary, so
anything emitted can be weighed, and the feature owns how closely it looks.

One thing ruled out everywhere: interaction level tracking, scroll position and time on screen.
It needs instrumentation in every corner and time on screen is a bad proxy for anything.

## Records apply immediately, claims wait

Consolidation exists to infer claims from behaviour. When the owner records a fact there is
nothing to infer, so it does not wait.

- **Records write immediately.** A profile edit, "I took that course in 2023", "this session was
  too basic". Each states a fact, so there is nothing to get wrong.
- **Exposure, engagement and activity are evidence.** Generalisations from them wait.
- **Features write records directly, and never write claims directly.** A claim about the person
  goes through evidence and consolidation.

Writing immediately does not mean skipping consolidation. Anything written directly is still
picked up on the next pass to be linked, merged, or checked for contradiction. Immediate effect
and later integration are separate things and both happen.

One thing worth not getting wrong here: "talk to me more concisely", said mid conversation, is
not a record. It is a claim about the person wearing an imperative, and letting one sentence
create a standing global rule is generalising from a single data point, which the rest of the
design refuses to do everywhere else. `Brain/docs/trust-model.md` covers where those go instead.

## Reminders are delivery, not a feature

A feature sends a request: tell the user this, now or at this time. Nothing gets linked. Self
authored reminders, "call the dentist", "look at the Q3 numbers on Friday", go through the same
service with the user as the source instead of a feature.

**The condition is the feature's, never the service's.** The notification service knows nothing
about any feature: it never asks whether a card stopped or how many cards are due. The feature
works out its own condition, "more than 20 are due", and sends; when the answer changes before the
time comes, it sends again in the same slot, which replaces the one waiting, or takes it back. A
feature needs three things and no change to the service: a key, its list of groups, said with
`PUT /notifications/api/source/groups` as it starts, and its calls, `POST
/notifications/api/source/notifications` with an `id` of its own choosing, so sending again is
safe, and an optional `slot` and `send_at`, and `DELETE /notifications/api/source/waiting/{slot}`.
Whether the owner wants a group is the service's to judge, when the notification is due. How, with
worked examples, is "How a feature sends a notification" in `notifications/README.md`, and the
schema is `contracts/notifications/openapi.json`.

**A reminder is never read as a signal about the person.** It is not evidence, it is not a
preference, and it never influences ranking, generation or any other output. It is a note the
user wants delivered back to himself at a time.

Two things follow. The notification service does not write to the brain, since a reminder
changes no output and so it is a note rather than memory, and delivery flows one way. And
reminders are not standing rules: "use TDD" and "plan before prompting" are rules about how the
system should behave and belong to procedural memory, while a reminder is delivered and then
done.

`High-level/docs/platform-architecture.md` covers where the delivery service lives.

---

## How a feature authenticates

A feature verifies the user's token itself. It never takes the user id from a header set by
something upstream, and it never takes it from a parameter. Three things, and this is the whole of
it:

- Fetch the core's public keys from the endpoint that serves them, cache the set, and verify the
  signature on the access token, choosing the key by the id in its header. An id the cached set
  does not know means fetching the set once more before failing, which is what lets the core rotate
  keys without every feature rejecting fresh tokens. Refetch at most once every thirty seconds,
  or a stream of made up key ids turns every request into a call to the core. The token arrives in a cookie when a browser is
  asking, and in an `Authorization` header when the core is calling a display endpoint on the
  user's behalf, so accept both; an agent's token, the third way below, only in the header. Set the clock leeway explicitly rather than taking the library's
  default, see `Core/docs/core-architecture.md` for the value and why. The identity is whatever the
  verified token says.
- On anything that changes state, check that the `Origin` header is the platform's own, and never
  change state on a GET. That is the CSRF defence in full. The known exceptions are three. Two are
  Dev flow's: its return from GitHub, `GET /devflow/github/callback`, which GitHub can only send as a
  GET and which a single use state bound to the user makes safe instead, and its worker and
  machine routes, which take a worker's or a machine's key and never a cookie, so no browser's
  session reaches them, see the second way below; both are in "Security decisions and accepted
  risks" in `devflow/docs/devflow-architecture.md`. The notification service's source routes are
  outside the check for the same reason, see the second way below. The third is the
  notification service's: opening one of its pages, or asking for the number of unread, makes the
  account a recipient, one of the accounts `everyone` means and whose notifications its loop looks
  at. That write is an insert of the account's own id and the time, which does nothing when the
  account is one already, so a forged request gains nothing: it can only make the victim what
  their own next visit would make them, changes nothing anyone sees, and reads nothing back. See
  "Who it is for" in `notifications/README.md`.
- Treat a missing token, an expired one and one that fails verification the same way. An API call
  returns 401 and the frontend refreshes and retries; a plain page load redirects to the core's
  refresh endpoint with the path to come back to. The feature never decides whether someone needs
  to log in, since it cannot tell a logged out browser from one whose access cookie simply ran
  out, and the core can.

**A second way, a worker's key, on a feature's worker routes only.** A worker is a program on one
of the owner's machines, not a browser and not a user, so it holds no token. Dev flow's workers
each hold a key of their own, their slot's, made when their machine starts them, and send it as
`Authorization: Bearer dfw_…`. The key leads to its project and so to that project's user, and everything the request does then runs through the door
as that user, so every query still runs as a user, as "Multi user, and how isolation is enforced"
in `High-level/docs/platform-architecture.md` requires. The two ways never stand in for each
other: a worker route accepts only a key and a user's route only the user's token. Worker routes
read no cookie, so a browser's session cannot reach them, and for that reason they are outside the
`Origin` check. A key is stored only as a hash and is replaced rather than listed. How Dev flow
does it, and why it is safe, is "Workers" in `devflow/README.md` and "Security decisions and
accepted risks" in `devflow/docs/devflow-architecture.md`. Dev flow's machines authenticate the
same way, with a machine's own key, `dfm_…`, on its machine routes alone, which lead to the user who
enrolled the machine, see "Machines" there. The notification service's sources, Dev flow, the
backup job and the release program, hold one each too, `Authorization: Bearer ntf_…`, a setting
given to the source and to the service, which keeps only its hash. It names a source rather than a
user: each notification names the user it is for, and the service then runs as that user through
the door. It lets the source say its groups, send its notifications and take them back, and
nothing else: it reads no list, no device and no setting, and opens no user's route. Its routes,
under `/notifications/api/source/`, read no cookie and sit outside the `Origin` check, as the
worker routes do. See "Sources" in `notifications/README.md`. A feature that wants a key of its
own follows these, not a token of its own making.

**A third way, an agent's token, on a route that names a level.** An agent, such as Claude in a
chat the owner opens, acts for the owner without a browser. It holds an agent key of its own, made
by the owner on a page of the core, and exchanges it at the core for an access token, signed like
any other and verified by each feature locally, as today. The core issues such tokens only once
every verifier refuses them, so a service that has not learned them cannot read one as the owner's
full token. An agent token's claims are:

- `sub`, the account it acts for, as in a user's token;
- `akid`, the id of the agent key it was exchanged for, a UUID;
- `lvl`, its level: `read`, `change` or `everything`;
- `jti`, `iat` and `exp`, as in a user's token, with `exp` five minutes after `iat`.

It has no `sid`, since it belongs to no browser session. A token with `lvl` is an agent token, and
one without it a user's, exactly as before; a `lvl` other than the three, or a token mixing the
two, fails verification. The fixture is `agent-token.jwt` in `contracts/token/`.

The levels are ordered, `read` below `change` below `everything`, and each includes the ones
before it: a route that requires a level accepts that level and those above it, and a user's
token. **Closed by default:** a route that names no level refuses every agent token, answered
exactly as a missing token, a 401 or the redirect to refresh, so a route someone forgets to mark is
closed, never open. What the owner never lets an agent do, such as reading secrets or making agent
keys, is simply never given a level. An agent token is taken only from `Authorization: Bearer`; one
found in the access cookie is treated as no token, since only a browser session puts a token
there. For the same reason a request authenticated by an agent token in the header is outside the
`Origin` check, as a worker's key is: no browser sends that header by itself. A user's token keeps
the check exactly as before, wherever it arrives. Each language's library holds this, the level a
route names included, so a feature never reads `lvl` itself; the core names no level on any of its
own routes. Why levels rather than a token per feature is in "What we are not doing" in
`Core/docs/core-architecture.md`.

So a feature frontend needing no authentication code is not quite true. It needs none to be
authenticated, since the browser attaches the session cookie by itself on a shared origin, but the
feature holds verification, an origin check, and one redirect. Everything else, issuing,
refreshing, rotation, the cookies and the key, belongs to the core and is described in
`Core/docs/core-architecture.md`.

A Python feature installs all three rather than writing them: `platform-auth`, the library in
`libs/python/platform-auth/`, holds where the token is read and what a request without a valid one
gets, the verification, the key cache and the `Origin` check, and its README says how a service
installs it. A feature no longer copies canary's files; canary and the brain install the library
too. A C# feature does the same with `PlatformAuth`, in `libs/dotnet/PlatformAuth/`, which holds
the same three as an ASP.NET Core authentication handler with two policies, one per kind of route,
and `Origin` middleware; its README says how a service references it.

**One implementation per language**, not a copy per feature, because this is the platform's security
code and its flaws are silent: a hole found and fixed in one copy stays open in every other, and
nothing shows it. The cost is that a change to the library reaches every service in that language
at once, which is right only while the library holds exactly these three things and nothing else,
the exception and its limit written in "One repository" in
`High-level/docs/platform-architecture.md`. A feature in another language gets that language's own
library when the first such feature arrives, tested against the same token fixture in
`contracts/token/`, so the implementations agree with the core and with each other. Python and C#
have theirs.

## The attention endpoint

Optional, per feature, like the display endpoint in "What a feature exposes for the front page" in
`Core/docs/core-architecture.md`, and the nav bar's counterpart to it. A feature that can say
"something here needs you" names an attention path under its own prefix in the registry, the key
`attention`, and every page's nav bar marks that feature's part while the answer is yes: with its
number where the answer counts something on the feature's own path, with the dot where it does not.

```
GET <attention path>  ->  {"attention": true, "counts": {"/devflow": 3, "/devflow/running": 2}}
                          {"attention": true}  or  {"attention": false}
```

- Under the feature's `Api` policy, so it is the logged in person's own answer, with `401` and an
  empty body without a valid token, as any feature API answers.
- From what the feature already has stored, never by computing anything heavy or calling anything,
  and quickly: the nav gives it five seconds and then shows no dot and no number.
- `attention` is the feature's own word for "something here needs you", decided by the feature.
- `counts` is optional. Its keys are paths of the feature's own pages, its prefix or under it, as
  its `sections` in the registry name them, and its values whole numbers from 1. A page with none
  is left out, and an answer without `counts` means what it meant before counts existed: the dot or
  nothing. The number of the feature's own path, its first page, is how many things need the
  person, drawn on the part's row and tab in amber while `attention` is true; a number on any other
  page is how many things are busy there, drawn plainly beside that page. The nav drops an entry
  whose path is not the feature's own or whose number is not whole and from 1, and keeps the rest.
- Numbers only, never words, and nothing else meant for display, so the menu decides how the
  numbers look and what a screen reader hears, the same for every feature.

The core passes the path along in `/api/nav` as `attention_url` and calls nothing. The nav bar asks
it from the browser, with the person's session cookie, after it has drawn its links, and remembers
the answer for a minute; a feature's page that changed the answer, or that shows a number which
changed, makes the bar ask again. How the bar does it is "Navigation" in
`High-level/docs/platform-architecture.md`.

**Why it now carries a number.** At first it carried no count, since the nav showed a dot and never
a number. The owner wants the number: a dot says only that something waits, and he works in the
platform every day, so how many waits, and how many workers are busy, is what tells him whether to
open the part now, from any page. The number stays the feature's own, read from what it stores, so
the menu and the feature's page say the same: Dev flow's is the `count` of its waiting list, the
one Needs you shows.

**Why the browser asks and not the core.** The core asking on every `/api/nav` would make every
page load of every page wait on every feature, and one slow feature would slow the whole platform's
navigation. The core asking in the background instead would need to act as each user while nobody
is logged in, which nothing else in the platform does. The browser already holds the person's
session, and composing navigation there is the platform's stated way, see "Display and navigation
are composed in the browser" above.

Dev flow's is `GET /devflow/api/attention`, see "What it serves" in `devflow/README.md`.

## The two contracts

Both stay small. If either drifts large, something has gone wrong.

**Downward, what the brain offers a feature**

- a named context call per feature, shaped when that feature is built
- get profile snapshot
- search, meaning search memory, not search everything the platform knows: by words for now,
  `GET /brain/api/search`, its query and answers in `contracts/brain/openapi.json` and described
  in "What it serves" in `Brain/README.md`; search by meaning waits until there is enough memory
  to judge it against
- record event, `POST /brain/api/events`, its body and answers in `contracts/brain/openapi.json`
  and described in "What it serves" in `Brain/README.md`
- propose memory candidate

The first entry used to read "get context for a task", which was close enough to v1's rejected
single magic call to be the same mistake under a new name. `Brain/docs/brain-architecture.md`
has how per feature calls work instead.

**Upward, what a feature offers the brain**

- a narrow read API over its own domain, shaped per feature
- the events it emits

Only the brain calls a feature's read API, which is a different thing from the API a feature's
own frontend uses. The browser may call the second from another feature's page. Another feature's
backend calls neither: it calls what the feature has published for it, under the conditions in
"How features reach each other". That is a topology rule rather than a security one.

**Both directions carry a verified user identity, taken from the token rather than from a
parameter.** This one is firm, and what goes wrong without it is not a wrong answer but one
person's data reaching another account. There is no unscoped call in either contract.

---

## What we are not doing

**A generic search envelope every feature conforms to.** Designed to avoid touching the brain
when adding a feature. At five features that cost is not real, and flattening every domain into
one shape loses structure that matters. Speculative abstraction.

**The brain connecting directly to feature databases.** Covered above.
