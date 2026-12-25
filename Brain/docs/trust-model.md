# The trust model

Status: decided for the first version. The stores exist, in `items`: profile and procedural hold
the entries the owner makes by hand, and the knowledge model, semantic memory and reported history
wait for the slices that write them.

Last updated: 2026 12 25

Who is allowed to change what, when a written thing takes effect, and how belief is scored and
corrected. This is the densest part of the design and the pieces below only make sense together.

Two related rules live upstream because they constrain features rather than the brain: how
finely a feature observes, and records applying immediately while claims wait. Both are in
`High-level/docs/feature-contract.md`.

---

## Nothing is destroyed, and only the owner retires

Nothing is ever deleted. An item can become inactive, meaning it stops applying but stays visible
in history and can be brought back.

Two causes, and no third: something superseded it, expressed as a relation, or the owner retired
it by hand. Never age, never a low score, never a consolidation decision.

**Consolidation never retires anything.** It proposes, it creates supersedes relations, and it
lets scores fall out of the evidence. Putting something away is the owner's action. This one is
written as a rule, and what goes wrong without it is that a permanent record quietly goes
invisible for being old or low value, which is the exact way a memory system stops being
trustworthy without anyone noticing. Age and confidence are ranking inputs only.

The owner can retire or edit anything in their own brain, not only rules. That manual override
is what makes the rest of this safe: whatever the system concludes, there is a place to go and
correct it. Related: consolidation proposes, it never silently rewrites.

**Purging is the one way anything is destroyed, and it is not part of the service.** Something that
truly must be gone, a password pasted into a field by mistake, cannot be answered by retiring it,
since a retired item stays readable. `uv run brain purge <account-id> <item-id>`, run from a
terminal as the owning role, removes one entry for good: every version of it, the items sharing its
`lineage_id`; their subjects, relations and evidence links; and the events linked to them that
nothing left behind still rests on. Topics and named things stay, and so does an event another
entry rests on. It shows what it will remove and asks before doing it, and writes no event about
itself. "Purging" in `Brain/README.md` has the details. It is the named, deliberate bypass path
that "Multi user, and how isolation is enforced" in `High-level/docs/platform-architecture.md` asks
for, in place of an ad hoc superuser connection. Row level security still applies to it, so it is
told which account it acts for. There is no button for it anywhere: a button would make destroying
memory an everyday action, and everything above rests on it not being one.

## Authority follows the store, not the source

"Explicit user input outranks inference" was doing too much work. It holds for preferences and
fails for self assessment, and reading it as one rule is what put skill levels inside profile,
where they could never be corrected.

Authority is a property of what a claim is about, and that is already expressed by which store
the claim lives in:

| Store            | What it holds                                                  | Who can change it                                                          |
| ---------------- | -------------------------------------------------------------- | -------------------------------------------------------------------------- |
| Profile          | identity, goals, values, interests, preferences, working style | The owner only. Evidence never moves it, it can at most raise the question |
| Knowledge model  | what the owner knows and how well                              | The owner seeds it, evidence moves it, silently or through the review queue |
| Reported history | what the owner says happened                                   | The owner only, since nothing else can confirm or contradict it            |

So there is no authority ordering to apply at read time and no exception to carve out. Where a
claim lives tells you who wins. The v1 ordering survives only inside a single store, for ranking
evidence of the same kind against itself.

This is also why seeding the knowledge model writes semantic memory carrying a high initial
confidence rather than writing profile. The seed is movable, and it stops being a special case.

Which knowledge model corrections happen silently and which go to the review queue gets worked
out when consolidation is built, since consolidation is what produces them. The lean is that
more goes through the queue at first, relaxed over time as it becomes clear what is safe to
apply silently.

## Scope is topic and entity, never feature

Scope is not an enum. It is the set of qualifiers on a claim, matched against the situation a
retrieval request already carries. Global is the empty set, which matches everything.

Two dimensions: **topic**, from the topic vocabulary, and **entity**, a specific named thing
like a project. A name the brain holds, not a pointer into a feature.

**Feature is deliberately not one.** It describes where a claim fires rather than what it is
about, and it is the dimension that lets contradictory behaviour accumulate quietly: concise in
learning, thorough in wiki, something else elsewhere, and in two years the system behaves
differently in each place for reasons nobody remembers. Topic and entity do not have that
failure mode, because they describe the subject rather than the caller.

Default scope falls out of the claim instead of needing a policy. If a claim names a subject,
that subject is its scope. If it names none, it is global.

Two consequences:

- **Procedural memory needs no scope matching at all.** Every rule is global by construction, so
  two rules are always at the same scope, and conflict is supersession plus recency. The
  machinery only has to exist for claims carrying a subject.
- **Scope comparison is a partial order, not a line.** Three outcomes: one scope is strictly
  narrower and wins regardless of age; scopes are equal and recency wins; scopes are
  incomparable, topic postgres versus entity operation rollout, and neither wins. The third has
  to be surfaced as a conflict rather than resolved by picking. The obvious implementation
  compares two scopes and returns a winner, and that would be silently wrong.

A known soft spot: nothing structurally prevents a subject being created that is a one to one
proxy for a feature, which quietly recreates what was avoided here. The guard is that it has to
be stated as a subject and shows up in the rules list as one. Discipline, not mechanism.

## Standing rules are created deliberately, conversation instructions are temporary

"Be more concise", said mid conversation, applies to that conversation or session and nothing
else. It is temporary, it is conversation state rather than memory, and it never becomes a
standing rule on its own.

A global procedural rule exists only because the owner added it to the rules list on purpose.
Because he typed it there, it applies immediately and there is nothing to confirm.

Why this rather than inferring the rule from the utterance: the channel resolves an ambiguity
that no amount of structure could. Said in conversation means temporary, typed into the rules
list means standing. No default to choose, no scope to announce, no confirmation step. A whole
cluster of scope and confirmation problems existed only to manage the consequences of the
opposite choice, and they all dissolved with it.

**The temporary instruction is still recorded as an event.** It changes nothing permanent, but it
is the evidence consolidation needs later to propose the standing rule, and it cannot be
backfilled.

Accepted cost, stated plainly: the brain does not pick up working style passively. The owner has
to notice he is repeating himself and add the rule. The eventual fix is consolidation proposing a
rule from repeated occurrences, which is a far stronger basis than one sentence, so the
capability is deferred rather than lost.

Where the temporary preference lives: with whatever runs the conversation. That is working
memory, already outside the brain as workflow state belonging to the workflow.

The rules list has to be easy to read, add to, edit and delete by hand. It is the surface that
makes global rules safe.

## Confidence, currency and status are three different things

The docs used to call all three decay. They are independent and they behave differently.

- **Confidence.** How strongly the evidence supports a claim. Moves when evidence arrives, never
  with time.
- **Currency.** How likely the claim still describes now. A function of time since it was last
  supported.
- **Status.** Active or inactive. Discrete, and set only by supersession or by the owner.

**Confidence and currency are both computed at read time from the evidence links. Neither is
stored.** No background job walks the table lowering numbers, since that is consolidation quietly
rewriting memory. Nothing can drift from the evidence behind it, and "why do you believe this" is
answered by the same structure that produced the score. Verbs already declare strength and
polarity, so the inputs exist, and every read is scoped to one user so the cost is nothing
regardless of how many accounts exist.

**They combine into one score, but the weighting depends on the question.** "What is he into
now" wants currency to dominate. "What has he worked on over the years" wants it ignored
entirely, because applying it there would hide the answer. That is why they cannot be stored pre
merged, and it is why a retrieval call has to say whether it is asking about now or about
history.

**Currency is undefined for records, not slow.** A record asserts nothing about now, so the
mechanic does not apply to it. The rule that records must never be downweighted into invisibility
stops being a special case anyone has to enforce and becomes a consequence of what a record is.

**Currency has a narrower job than it first appears.** "Focused on embedded in 2024" and "focused
on AI from 2025" are sequential rather than conflicting, and are handled by supersession with the
older claim keeping a closed time range. Nothing has to be guessed from timestamps. Currency is
for claims that go quiet with no successor: nobody said he stopped, the evidence simply stopped
arriving, and silence is the only signal. Applying currency where supersession should have been
used is the mistake to avoid.

**No decay curves yet.** Half lives per memory type are the same shape as the weighted relevance
formula already dropped for false precision: no ground truth to tune against and no way to tell
whether a change helped. Start by exposing when a claim was last supported, order by it, flag
anything past a crude threshold as worth re checking, and earn the curve through the evaluation
harness.

Accepted costs: there is no cheap answer to "what does the system believe right now" without
computing over the corpus, and materialising that is a cache needing invalidation on write, the
same trap the profile snapshot fell into. And belief becomes a gradient with no natural cutoff,
so rendering a "what I believe about you" list needs a display threshold somewhere.

## Editing changes provenance, and every edit records a judgment

**Editing a derived claim makes it the owner's.** Provenance changes from derived to asserted,
which is what decides who may move it afterwards. Edit a profile item and it is absolute. Edit a
knowledge model claim and it becomes a new prior that evidence may still move, exactly as seeding
does. Without this the claim keeps its old provenance and the system treats a correction as just
another inference it is free to revise.

**An edit or a retirement is recorded as a judgment event against the original.** Otherwise the
supporting evidence is still sitting there, consolidation runs, sees the same pattern and
proposes the same claim again. Retire it, it returns, retire it again. That is the most
irritating failure a memory system can have, and one event prevents it rather than any clever
logic. It also lands the rejection in the evaluation set for free.

**Rejection strength follows the store.** Rejecting a profile claim is absolute, because the
owner is definitionally correct there. Rejecting a knowledge model claim is strong negative
evidence that later evidence may still move, because that is the store where he is a fallible
witness. No new rule needed.

Being able to edit anything is what makes the memory centre a general item browser rather than a
profile page plus a rules list. Architecturally free, but a meaningful share of the real build
work sits there, and it is larger than what the first milestone scopes.

## Through an agent

An agent reaches the brain only through the MCP service, `agents/`, with an agent key's token, and
in a chat the owner sits in, Claude can change what the brain says about him: add, edit, replace,
confirm, retire and restore an item, with one tool, `brain_change_item`, at the level
`everything`. Claude Code asks him before every such call and shows him the call, the text to store
among its parameters. The owner's words in the feature "Access for Claude and other agents", #656:
a chat he sits in is him, using a tool, and what he asks for there and approves counts as done by
him. Two rules follow, and each closes a way the rest of this document could be undone from a
chat.

**What the owner approves in a chat is his, and only an explicit tool call makes it standing.**
The text he approved is stored exactly as he would have typed it in the app: provenance
`asserted`, the same events, the same judgment event for an edit or a retirement, so "Authority
follows the store, not the source" and "Editing changes provenance" apply unchanged. The store's
rules about who may change what do not move: an agent token at `everything`, in a chat he sits in,
counts as him, and an agent token below it changes no item at all. The text is a parameter of the call and
never composed by the tool, so the question he answers shows exactly what will be stored; what he
approves is the words, not a description of them. And "be more concise", said in the chat, stays
temporary, as "Standing rules are created deliberately" says: the channel still decides. It becomes
a rule only when Claude calls the tool to add that rule and he approves its text, which is the
deliberate act the rules list stands for, done from the chat instead of the page.

**What came through an agent is marked for good.** Every item and event made through an agent
carries the agent key's id, `agent_key_id`, written by the brain from the verified token and never
taken from a body, so an agent can neither leave the mark off nor forge another's. An item's new
version carries it over from the one it supersedes, so an entry first made through an agent still
says so after the owner corrects it in the app, and an edit through another key marks the new
version with that key. Listing by a key finds every version made through it and every later
version of its entry, whatever key or app made that one, so a key's entry stays findable by it
after another agent edits it. Nothing changes or removes the mark. Why: an agent reads text it did
not write, a web page, a card, a review, and can be fooled by it into proposing something, and the
owner can approve a call without reading it closely. If that happens, he finds everything that came
through that key, `agent_key=<id>` on the item list and the timeline, and retires it, as he would
any entry: nothing is destroyed, see "Nothing is destroyed, and only the owner retires". The
item's page says it came through an agent, with the key's id; the key's name lives in the core,
which the brain does not read.

What an agent does on its own, without the owner in the chat, is not this: a key for such an agent
is undecided in #656, and the brain's rules here are written for the chat.

---

## Duplicates

How duplicates are detected and merged is consolidation's work and gets written when
consolidation does. It belongs here because merging is the one operation that can lose an
evidence link, and nothing is ever destroyed, so a merge is a supersedes relation with both sides
still readable rather than a rewrite that leaves one claim standing.

## What is never inferred

Some things should not be concluded about a person even where the evidence supports them.
Profile is already protected, since evidence cannot move it at all. What is left is the knowledge
model and behavioural patterns, and the live case is the creepiness problem flagged under
Behavioural patterns in `knowledge-model.md`. Worth drawing when consolidation exists and there
is something concrete to refuse, rather than as a list written in advance.

## The review queue

A proposal arrives carrying its evidence and its confidence, and the owner accepts, rejects, or
edits it. The three do different things, and two are already covered above: an edit transfers
provenance to the owner, and both an edit and a rejection record a judgment event so the next
pass does not re propose what was just refused.

**Rejections are kept, never deleted.** Every accept and every reject is a labelled evaluation
example, and it cannot be reconstructed later, so the lifecycle has to preserve them.

The rest, what a proposal looks like while it waits and what happens to one nobody ever answers,
gets written when the queue is built.

## Open: what a session is

What a session means across the platform, and who keeps track of it, is not settled. It may be up
to each feature: a learning session should hold every time the owner works with it, even across
several conversations. It is decided when the first feature with sessions is planned.
