# The brain

Status: decided for the first version, which is being built.

Last updated: 2026 11 13

How the brain is built. Everything here is internal: you need it to write the brain and you do
not need it to understand the platform.

What the rest of the system needs to know about the brain is in
`High-level/docs/platform-architecture.md` and is not repeated here: that it is its own service,
that profile lives in it, that reads never call a model, and that everything in it is scoped to
one user with isolation enforced by the datastore.

**Other documents in this folder**

- `trust-model.md` — authority, application, and how belief is corrected
- `knowledge-model.md` — what the brain is trying to know about a user
- `event-model.md` — how evidence gets recorded, and the event shape
- `data-model.md` — the tables, in their final shape

---

## Per feature code, written as needed

There is no generic envelope every feature must conform to. When feature B needs feature A's
data, the endpoint gets added to A and the reader to the brain at that moment, and the right
shape for that case gets decided then.

A containment rule comes with it: per feature code lives in one thin module per feature inside
the brain, modules do not reach into each other, and they only translate and route. The point is
that the brain stays legible at feature eight rather than becoming the biggest and most tangled
thing in the system.

## One interface facing out, separate modules facing in

A feature asks the brain a question and gets an answer. Whether that answer came from the
brain's own memory, from another feature, or from both merged, is not the feature's business.
The moment a feature has to know where data lives, the topology has leaked into every caller.

Inside, memory logic and broker logic are separate modules. One service for now, split only if
there is ever a real reason.

## Retrieval: per feature calls over shared primitives

**What v1 got wrong was genericity, not specificity.** One call had to serve every caller, which
is exactly why it needed a provider interface plus a switch on workflow type inside. The switch
was a symptom. Name the call "context for a learning session" and it disappears, because the
routing already happened at the function name.

Same for the response being nine kinds of thing. A learning session genuinely needs many kinds
at once. The problem was that every caller got the same nine whether they made sense or not.
Richness was never the issue, uniformity was.

**The structure:**

- **Facing out**, named per feature calls, living in that feature's thin module, written when
  that feature is built rather than guessed at now.
- **Facing in**, a small set of shared primitives: profile lookup, knowledge for topics, history
  for a subject, scoring, conflict detection. Features never see these, so a feature never merges
  anything itself, and ranking logic is not reimplemented in five modules.

**The building blocks.** The primitives so far are five functions in
`Brain/src/brain/retrieval.py`: `profile()`, `knowledge(topic_ids)`, `history(subject)` and
`now()`, each taking the door's connection, the time and whether the question is about now or
history, and `search(query)`, by words, which reads as now does and orders by when each item was
last supported, never by a rank. The `ask` endpoints, search, the evaluation cases and every later
per feature call read through them. Beside them, `narrower(topic_id)` and `related(topic_id)` walk
the topic relations, so an answer about a broad topic brings the topics under it and names the ones
related to it.

Conflict detection is `conflicts()` and `ranked()` in the same module. Two items in one answer
that contradict each other are both kept, and their scopes, compared by `compare` in
`Brain/src/brain/scope.py`, decide only their order, as "Conflicting decisions before
consolidation" in `event-model.md` says. Until consolidation exists a conflict comes only from a
`contradicts` relation the owner made by hand: nothing detects one on its own, and nothing
resolves one.

Scoring does not exist yet, on purpose: each item carries its support, counted per verb kind, and
when it was last supported, the facts a score would be computed from, and the weights wait until
the evaluation cases can test them, for the reason "No decay curves yet" in `trust-model.md`
gives.

**The line that will actually go wrong if unwatched.** The brain returns what it knows about the
person bearing on the task, and the feature decides what to do about it. So the brain says
competent at this topic, last evidenced in March, two misconceptions corrected, adjacent topics
he is solid on, one conflicting claim. Learning reads that and decides what to teach. The brain
never returns "teach B tree internals next", because that is pedagogy and pedagogy is learning's
domain. Nothing structural prevents it, only judgment each time a call is added.

**Response shape:**

- Calls are bespoke, items are not. Every returned item carries id, content, store, provenance,
  scope as its subjects, evidence references, status, and what confidence and currency are read
  from: its support per verb kind, when it was last supported, and the stale flag. The item shape
  is listed under "Asking" in `Brain/README.md`.
- **Evidence references are included by default, not on request.** That is what makes "why do
  you believe this" answerable where it is used rather than only in the memory centre, and it is
  what decides whether the thing is still trusted in year three.
- A call declares whether it is asking about now or about history, since that changes how
  currency is weighted.
- Conflicts come back as conflicts rather than being silently resolved.

**Every call and every primitive takes a user scope, and it is not a parameter.** The scope
comes from the verified identity in the token, never from an argument the caller supplies. This
one is firm, and what goes wrong without it is not a wrong answer: a call that accepts a user id
as data is one bug away from returning another person's memory.

**This is not the generic envelope that was dropped.** That one was an envelope every *feature*
conforms to when exposing its own data, which is the upward contract. A consistent item shape on
the way down is a different thing and costs nothing.

At the first milestone there are no features, so there are no named calls to write and the
context packet has no caller. That milestone builds the shared primitives, and the evaluation
harness is the first caller. Per feature modules arrive with the first feature, shaped by what
it really needs, which is better than designing the learning context call before learning
exists.

## Evaluation exists from early on

A frozen set of example situations, a seeded memory state, and what should and should not come
back. A runner scores recall, precision, and ranking, run on every change.

Why: the brain's core job is a judgment with no obviously correct answer, so it cannot be unit
tested normally. Without this, "is the brain getting better" is unanswerable, and the goal is a
system that improves over years.

Not first, since there must be a schema and a crude retrieval path to run against. Immediately
after the simplest retrieval works, so everything from that point on is measured.

**It exists**, as `uv run brain eval`, see "Evaluating" in `Brain/README.md`: a fictional
person's memory, `Brain/eval/person.json`, loaded through the functions the API uses, and over
thirty cases in `Brain/eval/cases/`, each a question to an `ask` call or search with what must and
must not come back, in what order, with which conflicts and stale flags. The brain's tests run it,
so it runs on every change. For now it is a hard gate: every case must pass exactly, recall and
precision 1.0, with ranking checked as pass or fail through each case's `order` rather than
scored, since everything the brain answers today is deterministic. When ranking or search by
meaning arrive, the cases they touch become scored against a threshold instead, and the committed
report, `Brain/eval/report.md`, is where the scores are tracked. The report also writes out every
answer, so a change in behaviour shows as a diff in review even where no case judges it.

Free evaluation data: every accept or reject in the review queue is a labelled example. Keep
rejections rather than discarding them, since they are impossible to reconstruct later.

Evaluating consolidation is a separate and harder problem, given these events did it learn the
right thing, and comes later.

## Consolidation is idempotent and re runnable

Same window processed twice produces no duplicate proposals. Good practice regardless, and it
happens to be the only thing that makes adding durable orchestration later a config change
rather than a rewrite.

There is no durable orchestration today and nothing assumes one. If the consolidation schedule
ever needs it, Temporal is the candidate, and some features may end up running their own jobs
instead.

## The brain owns its own surface

The memory centre is the brain's own UI over its own data. It is not a feature and does not use
the feature contract. It holds the profile editor, the general item browser that being able to
edit anything turns it into, the timeline, the standing rules list, and later the review queue. It
once held an Ask page too, where the owner asked one of the brain's questions and saw exactly what
a feature asking the same thing would get, so retrieval could be checked by using it before any
feature existed to do the asking. Neither the owner nor any agent used it, so it was removed:
retrieval is checked by the evaluation cases, "Evaluation exists from early on" above, on every
change, and through the MCP service's brain tools, whose `brain_now` asks who this person is. The questions' routes,
under `/brain/api/ask/`, stay for those tools and for the features that come later.

Why it is not a feature: a feature owns domain data and exposes a narrow read API the brain
calls. These own no domain data at all. They read and write the brain's own stores, so there is
nothing for the brain to call, and putting them behind the feature contract would mean the brain
calling itself over HTTP to reach its own tables.

What follows:

- No registry entry, no read API, no thin module. None of the machinery applies, because none of
  it has anything to do.
- It still has a real frontend of its own, TypeScript like anything else, talking to the brain.
- It sits behind the same authentication and carries the same verified user scope as any other
  caller. Outside the feature contract is not outside the platform.
- Edits made here still record judgment events, see `trust-model.md`.

Part of the first version, except the review queue, which waits for consolidation. It was first
left for later, when the first milestone was drawn small, see "What is built now" in
`High-level/docs/how-we-build.md`.

The application exists, at `/brain`, opened from Memory in the menu: a React frontend in
`Brain/web/`, served by the brain itself, in the platform's style. It has five sections, each a
page of Memory in the menu, the only way between them, with its own address: About you at
`/brain`, then Rules, Knowledge, History and Activity, each at `/brain/<name>`. Each
page starts with its own name as its title, and a topic's, a decision's or an item's page with a
path back to its section. How it is built, served and tested, and how it calls
the brain, is "The memory centre" in `Brain/README.md`.

The general item browser exists, as Activity's search, at `/brain/activity`: every item, active
or not when asked, narrowed by kind and subject and searched by its words, with nothing deleted
and nothing acted on in bulk. Each item has a page, `/brain/activity/<id>`, that says what it is
and where it came from, the events behind it as its evidence, its versions and its relations, and
is where it is corrected, retired, brought back or, for a decision, marked as contradicting
another. Each of those records its judgment event, so the page's evidence shows it.

---

## What we are not doing

**One magic GetMemoryContext call.** v1 had a single method taking an arbitrary task string and
returning nine kinds of thing. It did not fit, and ended up needing a provider interface plus a
switch on workflow type. Let callers ask for what they need.

**A weighted relevance formula with fixed constants.** v1 had authority times 0.35 plus
similarity times 0.25 and so on. There is no ground truth to tune against and no way to tell if
a change helped. Start with filtering and simple ordering, earn the weights through evaluation.

**A side table for decisions.** They have a lifecycle, active then superseded, that an append
only event log cannot carry, which looked like it needed special handling. It does not: a
decision is a thing that happened plus a thing with current status, which is exactly the shape of
a semantic memory, and memory items are already separate from memory events. Working through it
also corrected an error, that decisions were pure records that never decay. A decision produces
a permanent record *and* a standing claim that can be superseded. Detail in `event-model.md`.

**Section level instrumentation as a global requirement.** Considered as the passive signal that
would maintain the knowledge model. Superseded by direct assessment: the quiz already wanted at
the end of learning sessions measures knowledge rather than guessing at it. Emit section detail
where a feature knows its own structure for free, do not build tracking for it.

---

## Carried from v1

Ideas worth keeping, as ideas, not code. v2 is a fresh build.

- **Events then consolidate.** Features record what happened; a background pass interprets it
  later. Refined since: features never write claims directly, but records are fine, and explicit
  assertions do not wait for consolidation to take effect.
- **The review queue.** Proposals with evidence and confidence that the owner accepts or rejects.
  This is the trust mechanism and the reason the system stays inspectable. See `trust-model.md`.
- **Authority ordering.** Explicit user input outranks confirmed suggestion outranks repeated
  evidence outranks inference. Kept, but demoted: it applies within a store rather than across
  all of memory, and the fixed decimal weights were false precision.
- **The memory centre UI concept.** A place to see and correct what the system believes. Carried,
  and described above.
- **Not markdown as the storage substrate.** Markdown is a fine authoring format for things
  written by hand. It is a bad query substrate. Storage and retrieval is Postgres plus pgvector.

One thing v1 wanted and could not do: letting an agent find relevant data itself rather than
being fed it. v2's shape, a brain sitting in front of every feature's read API, is the shape that
makes that possible. Not designed for, but worth noticing.
