# How we build

Status: exploratory. The walking skeleton is being built.

Last updated: 2026 12 13

How work gets cut up and ordered, as opposed to what gets built. What a particular feature must
deliver, and the cards that get it there, live in its GitHub issues rather than here, see
`docs/README.md`. Who does each part, the owner planning and Dev flow building, reviewing and
merging, is in `agent-workflow.md`.

Everything below was decided while planning the core sprint and argued against that sprint's
checks. It is written as platform wide because nothing in it is specific to the core, but it has
not yet met the brain. Planning the brain track is where it gets re examined, and if the brain
needs something different, that goes here as a difference with its reason rather than as a
second copy in `Brain/docs/`.

---

## A walking skeleton, then vertical slices

**Work is cut vertically**, into cards. A card goes through every tier it touches, storage, logic,
HTTP and the page, and ends in something that can be used and tested end to end. It is not cut by
layer, building the schema, then the logic, then the endpoints, then the pages.

**When the pieces have never been connected, the first piece of work is a walking skeleton**: the
thinnest path through every moving part, end to end, with no behaviour in it. The proxy on the real
hostname with real HTTPS, each service reachable through it, the database with its roles and the
migrations command working. It holds no authentication and no domain code.

**Cards are ordered by risk, not by the order a feature's behaviours happen to be listed in.**
The claim most likely to be wrong gets tested first, while little is built on top of it. Within
that, the cards the owner can try soonest come first.

**What a feature must do is written as acceptance criteria on its cards, not as tickets.** Most
criteria are a behaviour one card delivers. Some are properties that fall out of the design, such
as staying logged in across a restart, and those get attached to the card that makes them true
rather than becoming work of their own.

**Acceptance criteria are automated tests, written first.** Each criterion is a named test, a cargo
test, a pytest test, an xUnit test or a Playwright test in `e2e/`, that the agent writes before the code and
watches fail. A card is done when they pass. Because they are tests, they keep running: the
Playwright tests a change can reach run in continuous integration on its pull request, so a later
card breaking an earlier one fails its own pull request instead of waiting to be noticed, and the
whole suite runs on a feature's pull request into `main` and on `main` once a night. CI's e2e job
starts the whole stack fresh each time. What a change reaches is decided by rules in
`scripts/ci/changed-areas.sh`, which name every path in the repository: documentation runs
nothing, and a path no rule names runs everything. A feature is done when the owner merges it into `main`, once its
last card has merged into its branch. A criterion that cannot be written as a test is a sign the
card is not understood yet, and it is not started until it can be.

**Work is a feature, then cards, then a task checklist**, in GitHub issues and on no board. A
feature is a parent issue, which the owner starts by putting the pick-up label, `devflow`, on it.
Each card is a sub-issue of it, one branch and one pull request, sized so an agent finishes it in
one run and a reviewer judges it in one read. Its tasks are a checklist in the card, one commit
each, not issues of their own. Only the card has to end in something testable.

### Why not layers

Layers buy two things. The first is designing each tier coherently before code accumulates on top
of it, and the documentation already does that: the tables, the token format and the cookie model
are decided before a line is written, so a layer phase would pay for a benefit already held. The
second is people working in parallel on different tiers, which does not exist with one person.

What layers cost is real. Every check is an end to end behaviour, so none of them passes until the
last layer lands, and the integration claims, which are the least tested ones, get tested last.
The core sprint's clearest case is a feature in another language verifying the core's token, which
is the reason `canary` exists at all, see the first milestone in
`High-level/docs/platform-architecture.md`. Layers would find out whether that works at the very
end.

### Why a skeleton rather than cards alone

Without one, the first card silently absorbs all the plumbing, so a ticket named after a small
behaviour turns out to be the whole infrastructure, and nothing is visible when it is done. The
skeleton makes that work its own piece with its own finish line, and it retires the integration
risks, TLS, routing, several languages, database roles, before any logic depends on them.

### The rules that keep it honest

**The skeleton holds nothing a later card would be the first to need.** Its known failure is
growing into a layer phase in disguise, the whole schema, an error handling framework, a config
system, because it is there and it is early. Anything with a card to own it waits for that card.

**A table arrives with the first card that needs it, in its documented final shape.** The shape is
already designed, so building it incrementally would only add migrations, and forward only
migrations make that churn permanent.

**Each card carries its own tests.** Tests are not a later pass over finished cards. Which
tests, see what gets tests below.

### What it costs

The skeleton is the one piece of work that no behaviour stands behind, so its done condition has to
be written as concretely as an acceptance test would be, or it has no finish line.

Security logic lands across several cards rather than in one piece reviewed as a whole. That is
acceptable while each card implements behaviour already written down in a design document, and
the logic most at risk is covered by tests.

A card can span more than one service. In the core sprint, a feature verifying the token touches
the core, which serves the keys, and `canary`, which checks them, in one piece of work.

### When this would be the wrong call

Layers would win if the data model were genuinely uncertain and had to settle before anything
could stand on it, or if several people were dividing the work by tier. The skeleton can be dropped
when the stack is already proven end to end, such as a later feature on the same pieces, and cards
alone are enough.

---

## What is built now

**A part is built now when it passes three tests: it is not waiting on anything, its design is
settled, and it can be checked now**, by a test or by the owner using it. A part that fails one of
the three waits, and the plan says which test it failed: in the feature issue, under "Not in this
feature", and from there as a part of its own in the owner's planning notes, so what is left and
why is kept in one list rather than remembered.

This replaced sizing a first version by how little could be built. That made sense while the owner
wrote the code by hand, and the brain's first milestone was drawn that way: profile, events,
deliberately dumb retrieval and ten evaluation cases, nothing else. With agents building, effort
stopped being the constraint, and a small first version only postponed work whose design was
already written down.

**The third test is what keeps it honest.** Agents make building cheap. They do not make being
wrong cheap. A part that waits on nothing and has a settled design, but cannot be checked, would be
built, merged and trusted with nobody knowing whether it is right. Consolidation is the standing
example: its rules are written, and it still waits, because nothing can tell whether it concluded
the right thing until features have sent it real events.

**What it costs:** more is decided in planning, since a larger first version raises more questions
up front, and the open points a doc left "until the schema is written" have to be settled before
the first card. And the temptation runs the other way now: a part that fails the third test must
not ride along because it is cheap to build.

---

## What gets tests

**Acceptance tests prove a card does what was planned. The rest exist to make the thing good.**
The acceptance tests answer whether a card is finished, and keep answering it on every later pull
request. The tests below answer whether something holds in cases nobody can produce by clicking,
and whether it is still true after a change months later. They are chosen per card, for the sake
of the code, and are more than the acceptance tests whenever the code meets a criterion below.

**Anything meeting one of three criteria gets tests:**

- **It is security and it breaks silently.** A missing cookie flag or an open redirect looks
  exactly like a working platform.
- **It cannot be reproduced by hand.** Races, time boundaries, concurrency, a dependency slow in
  one particular way.
- **It is a contract between two languages.** Drift there is otherwise only caught at runtime, and
  a test is the cheapest runtime there is.

Anything meeting none of them is covered by its card's acceptance tests, and that is enough.

**A card whose work meets a criterion names those tests in its Acceptance.** Without
that floor, the tests that matter most are the ones skipped, because they are also the awkward
ones, a clock to inject, a database to run, a stub to stand up, and the feature already works when
it is clicked.

**Time is an input.** Anything deciding on expiry, a window or a limit takes the current time as a
parameter rather than reading the clock itself. Otherwise the only way to test it is to wait.

**A guarantee that lives in SQL is tested against a real Postgres, never a mock.** A mocked
conditional update tests the mock. Continuous integration runs a database for this reason.

**A deterministic test beats a race.** Where correctness rests on a single statement, the test
exercises that statement's guarantee directly, for example running the same conditional update
twice and expecting the second to change nothing. Firing concurrent requests and hoping for the
bad interleaving passes whether or not the code is right.

**A feature's authentication tests are part of the feature template.** Verifying the core's token
is the one piece of security logic every feature carries, and the ways it gets broken are known:
an expired token, a bad signature, an unknown key id, and a token naming an algorithm it should not,
`none`, or a symmetric one keyed with the public key. `platform-auth`, the library every Python
service verifies with, carries these, along with a test verifying a token the core actually
produced, and so does `PlatformAuth`, its C# twin in `libs/dotnet/PlatformAuth/`. A feature that installs it still sends them through its own routes, as the brain's
`tests/test_whoami.py` does, since the library cannot tell whether a route is behind it.

**Browser tests drive the real stack.** The suite in `e2e/` is Playwright, run through Caddy on
`https://platform.test` the way a person would use the platform, on four workers. A card runs the
test files its change can reach, which `scripts/dev/e2e-scope.sh` picks for continuous integration,
Dev flow's check and `scripts/dev/gate.sh` alike, and a page's change always runs those that
photograph it; a feature's full run and the nightly run take the whole suite. The browser ignores TLS errors rather than trusting
Caddy's local certificate authority, since TLS is covered by `curl --cacert`; how to run it and its
fixtures are in `e2e/README.md`.
