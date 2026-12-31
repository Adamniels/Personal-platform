---
name: plan-feature
description: 'Use when the owner wants to plan a feature for the platform ("plan a feature", "/plan-feature", "let us plan X", "I want the platform to ..."), so agents can build it unattended. Runs on the laptop with the owner, logged into gh as himself; ends with a feature issue and its cards, started by the pick-up label on the parent.'
---

# Plan a feature

The owner describes what he wants in his own words, as loosely as he likes. He never thinks in
cards: cutting the feature is your job. You ask until nothing is open, then cut the feature into
cards that Dev flow builds, reviews and merges without asking anything. Every decision a card
leaves open is made **here, with the owner**, never left for the agent to guess. You write no code.

How Dev flow reads a feature and its cards is "Cards" and "Features" in `devflow/README.md`, and
why, "Cards" and "Features and their cards" in `devflow/docs/devflow-architecture.md`. How work is
cut and ordered is `High-level/docs/how-we-build.md`. Read them once per session.

**The labels.** Dev flow is steered by four labels, settings of the project on its settings page
in Dev flow. For this repository they are:

- the pick-up label, `devflow`: on a feature's parent, every sub-issue of it is a card, built in
  sub-issue order; on an issue without sub-issues, that issue is a card on its own. Putting it on
  starts the work.
- the review label, `devflow-review`: a card carrying it, or every card of a feature whose parent
  carries it, is marked for the owner's review and waits for him to merge it.
- the hold label, `devflow-hold`: a card carrying it is held, never started; it holds back only
  itself and what is blocked by it.
- the owner's step label, `owner-task`: an issue carrying it is a step only the owner can do. Dev
  flow never builds it, and holds back only what is blocked by it.

If the project's settings page names others, use those.

## 0. Check who you are

Cards must be created from the owner's account. Dev flow takes a card as an instruction only when
a trusted account of the project wrote it, only trusted accounts edited it, and a trusted account
put the pick-up label on, and the owner is the one trusted account here. Before anything else, run:

```sh
gh api user --jq .login
```

If it does not print exactly `Adamniels`, stop and say so: planning on the bot's account, or any
other, produces cards Dev flow ignores.

## 1. Read everything first

Before the first recommendation, as the `read-the-plan-first` memory says:

- The feature's page in the owner's planning notes, when the session has the Notion connector.
  The notes are the Features database on the "Personal Platform" page in his Notion: one page per
  thing he might build, with the headings What I want, Why, Rough shape, Open questions and Notes
  for planning. Find the page for this feature by its name and read it. If there is no page, or
  no connector, plan from what the owner says, and tell him which of the two it was. The page is
  intent, never design: where it and a doc disagree, that is a question for step 2, not something
  to pick a side on.

  Something built in several rounds, such as the brain, is one page for the area with a page per
  part under it, linked by Part of. Each part has its own Status and Issue, and one that cannot be
  planned yet says why in Waits for. Read the area's page and every part's: the part being planned
  is the scope, the area's page is what the owner wants from the whole, and the other parts say
  what is deliberately left for later. A part whose Waits for still holds is not planned: say so
  and ask.
- `AGENTS.md`, `docs/README.md`, and every doc passage the feature touches. Grep the docs, do not
  work from memory of them.
- Every issue body in the repository, once per session, and grep it for what the feature touches:
  `gh issue list --state all --limit 300 --json number,title,body`.
- The code the feature builds on: the modules, routes, migrations and tests it will change or call.
- An existing feature issue, if the owner names one: its body and labels, its cards in order with
  `gh api repos/Adamniels/Personal-platform/issues/<n>/sub_issues --jq '.[] | "#\(.number) \(.state) \(.title) \([.labels[].name] | join(","))"'`,
  each card's state on the feature's page in Dev flow, and its blockers with
  `gh api graphql -f query='query{repository(owner:"Adamniels",name:"Personal-platform"){issue(number:<n>){blockedBy(first:50){nodes{number state title}}}}}'`.
  Replanning may add cards and edit cards that have not started, with
  `gh issue edit <n> --repo Adamniels/Personal-platform --body-file <file>` run as `Adamniels`; Dev
  flow reads a card that has not started again when the owner edits it. Never edit a card that has
  started: one being read, built, checked, reviewed or fixed, waiting for the owner, stopped or
  done.

Then say back, in a few sentences, what you understood the owner to want and what the feature
touches, so he can correct it before the questions start.

## 2. Settle every open question

Collect the questions: what the owner left open, the Open questions on his planning page, what
the docs leave open, and every collision between the feature and a doc or another issue. Cover at
least behaviour, edge cases, what the UI looks like and where it lives, scope and what is
deliberately left out, new dependencies with exact versions, and doc changes.

Ask them **one at a time**, each with a proposal and a recommendation, and wait for the answer
before the next. For each proposal:

- Recommend what holds up in the long run and what a professional team would choose, tested
  against the later cards and issues that touch the same thing, as the
  `long-run-over-slice-simplest` memory says. Cheap to reverse still beats complex.
- A collision with a doc is weighed by the cost of undoing it, see `docs/README.md` and the
  `docs-are-tripwires` memory: either the doc changes, which the card then does in its own pull
  request, or the plan does.
- Where a feature needs another feature, settle how it reaches it, as the `cross-feature-calls`
  memory says. A backend call in a new direction is a decision for the owner, and a card then
  records it under "Declared calls" in `High-level/docs/feature-contract.md`.
- Settle up front what the agent would otherwise have to decide alone: a new dependency, with its
  version and why; a deletion; anything touching the architecture.
- Settle what only the owner can do, such as a setting on GitHub, a secret, an account or a
  purchase: each becomes one of his steps, see step 3.

Trivial points the owner need not weigh, such as a name, a file location or a default that follows
an existing pattern, are not asked one by one. Show them together as "assumptions I will record in
Settled unless you object", and record them once the owner has seen the list.

Keep going until nothing is open. If something cannot be decided now, the card that needs it is
still created, but carries the hold label, see step 5.

## 3. Cut the feature into cards

A **feature** is a parent issue. Each **card** is a sub-issue of it, one branch and one pull
request. Propose the whole cut at once: each card's title, goal, tasks, whether it is marked for
the owner's review, what blocks it, and the owner's steps.

**Size.** One pull request that an agent finishes in one run and a reviewer judges in one read:
1 to 5 tasks, a few hundred lines excluding tests. Split anything larger. Each task is one commit.

**Tests.** Every acceptance criterion is a named test the agent writes first: a cargo test, a
pytest test, an xUnit test, a Vitest test, or a Playwright test in `e2e/`. UI acceptance also names
the screenshots to capture, at desktop and at 390px phone width. A card whose acceptance cannot be
written as named tests is not complete: cut it differently or settle what is missing, and
otherwise it is held, see step 5.

**Marked for the owner's review.** Marking a card means the owner wants to read its pull request
before it lands, and nothing else: it goes through the same build and review loop, then waits for
him to merge it. A marked card carries the review label; marking the parent marks every card of
the feature.

- **The default is not marked**, including for auth and token logic, a migration, and a contract
  between the core, the brain and features. The reviewer and the tests carry the checking there,
  and the owner's read adds little to them. Ask him only where a card is unusual enough that he
  might want to see it, and recommend.
- **A card that touches a path the project waits on waits for him whether or not it is marked**:
  `.github/` and `.devflow/` always, the `check_paths` in `.devflow/project.json`, and the
  project's wait paths in Dev flow's settings, among them `.claude/`, `AGENTS.md` and `CLAUDE.md`.
  Say so in its Context, and gather such changes into as few cards as the work allows, early in
  the order, so the rest of the feature merges unattended.
- **Not marked makes thorough cards matter more.** The agent decides whatever Settled leaves
  open, and the reviewer judges the decision. It marks a decision for the owner, which makes the
  pull request wait for him, only in three cases: the decision goes against something the card's
  Settled or a doc says; it changes what the owner sees or does as a user in a way the card did
  not plan; or it is a matter of the owner's taste, where no option is better on the merits.
  Being about auth, a migration or a contract is not a reason by itself. So settle here what he
  would want a say in.

The default was to have the owner read all of that ground until 2026 11 12. It is worth going back
to when the platform has users besides the owner, or holds data that cannot be entered again.

**The owner's steps.** What only the owner can do is a sub-issue of the feature carrying the
owner's step label, in the place in the order where it is needed. Its body says what to do, and
how he and Dev flow can tell it is done: the step is done when he closes it. Every card that
needs it is blocked by it, so it waits until he has. A step uses no card headings, since no agent
builds it.

A step that releases, "Release …", says how, with the hosted copy's origin in the link: "Press
Release on Settings › Release, `<origin>/settings/release`. To release over SSH instead: `ssh mini`,
`cd ~/platform`, `bash scripts/deploy/release.sh`."

**Order.** Cards run in their sub-issue order, one at a time on the feature's branch. Add a
blocked-by link wherever one card needs another to land first, so "not blocked" keeps meaning "can
start". Put the cards the owner can try soonest first.

A feature of one card is a card on its own: no parent, the card itself carries the pick-up label.

Show the cut and let the owner change it. When he agrees, write the bodies.

## 4. The card body

Every card body uses exactly these headings, in this order, and nothing else at that level. The
body holds no other `## ` heading outside these six. Quoted doc text goes in a fenced block, and
any subheading uses `###`. Whether a card waits for the owner is its review label, never a heading.

```markdown
## Goal
<One or two sentences, user visible.>

## Context
<The doc passages and code it builds on, linked: `path/to/file.rs`, `High-level/docs/x.md`, "Section".>

## Acceptance
- `<test name>` (<cargo | pytest | xUnit | Vitest | Playwright in e2e/>): <what it shows>
- Screenshots: `<name>` at desktop and 390px, of <what>. <Or "none".>

## Tasks
- [ ] <first task, one commit>
- [ ] <next task>

## Settled
- <every decision made in planning that this card depends on: the question and the answer>
- Dependencies: <name, exact version, and why; or "none new">
- Docs to change in this pull request: <passage and what changes; or "none">

## Out of scope
- <what is deliberately left out, and where it goes if anywhere>
```

`## Settled` holds every answer the card needs, not only the hard ones, so the agent never has to
decide what was the owner's to decide. Repeat a decision in each card that depends on it rather
than pointing at another card: an agent reads its own card and its feature's parent.

The feature parent's body holds the owner's description in his words, the decisions that span
cards, and the cards in order, the owner's steps among them, with which wait for him and why. What
his planning page says under What I want and Why is copied into it, since the agents that build
the cards cannot read Notion.

It also holds a section, "Not in this feature": everything the owner wants from the area that
this feature leaves out, one line each, with which of the three tests in "What is built now" in
`High-level/docs/how-we-build.md` it failed and what it waits for. This list is where the
remaining parts in his planning notes come from, see step 6, so nothing left out is left
unrecorded.

## 5. Write it to GitHub

Show every GitHub change as one dry run first, run it on the owner's yes, then verify each change
with a read, as the `github-changes` memory says. Commands for the owner run in zsh, so flags are
written out in full and never kept in a variable.

Write each issue body to a file and pass it with `--body-file`, never as an inline string. Creating
several issues is a script: show it, run it once with a fake `gh` first on `PATH` or a `DRY=1`
mode, and run it for real only on the owner's yes. It runs on macOS's bash 3.2, and a partial
failure gets a resume step, never a rerun.

Nothing gets the pick-up label until the end, so Dev flow starts nothing half written.

1. **The feature parent**, without the pick-up label:
   `gh issue create --repo Adamniels/Personal-platform --title "<title>" --body-file <file>`.
2. **Each card and each of the owner's steps**, in order: `gh issue create` the same way, a step
   with `--label owner-task`, then add it as a sub-issue with
   `gh api -X POST repos/Adamniels/Personal-platform/issues/<parent>/sub_issues -F sub_issue_id=<id>`,
   the id from `gh api repos/Adamniels/Personal-platform/issues/<n> --jq .id`.
3. **Order**, when it differs from creation order:
   `gh api -X PATCH repos/Adamniels/Personal-platform/issues/<parent>/sub_issues/priority -F sub_issue_id=<id> -F after_id=<id>`.
4. **Blocked-by links**, between cards and from each card to the owner's steps it needs:
   `gh api -X POST repos/Adamniels/Personal-platform/issues/<n>/dependencies/blocked_by -F issue_id=<id>`.
5. **The review label** on each card marked for the owner, or on the parent when every card is:
   `gh issue edit <n> --repo Adamniels/Personal-platform --add-label devflow-review`. **The hold
   label** on each card with something still undecided, the same way with `devflow-hold`, and every
   card that needs it blocked by it.

Then verify with reads: each issue's body, author and labels
(`gh issue view <n> --repo Adamniels/Personal-platform --json author,body,labels`), the parent's
sub-issues in order, and each card's blockers. Fix anything that differs from the plan before
going on. A body fix is only ever
`gh issue edit <n> --repo Adamniels/Personal-platform --body-file <file>` run as `Adamniels`.

6. **The pick-up label**, only after every change above is verified, on the parent, or on the card
   itself for a card on its own:
   `gh issue edit <n> --repo Adamniels/Personal-platform --add-label devflow`. Its cards are never
   labelled one by one. Read it back, then look at the feature in Dev flow after its next
   read: every card listed in order, none ignored, the held ones held and the owner's steps shown
   as his.

## 6. Finish

Say what Dev flow starts first, the cards in order, which will wait for the owner, those marked
for his review and those touching a path the project waits on, which are held with what is still
missing for each, and the owner's steps with what each blocks.

Tell the owner that any later edit to a card's body or title should be his own: an edit by an
account that is not a trusted account of the project makes Dev flow ignore the card.

**Then update his planning notes**, when the session has the Notion connector. Show the change
first, like any other, and make it on his yes:

- If the feature has a page, set its Issue to the feature parent's URL and its Status to
  `Building` when the pick-up label went on, since Dev flow starts on the cards at once, or to
  `Planned` when the issue exists and nothing is started yet. Where what was planned is one part
  of an area, the part's page gets the Status and the Issue, and the area's page gets neither an
  Issue nor a change beyond a Status that says where the area is as a whole.
- **What was left out becomes parts.** For each line under "Not in this feature" in the feature
  parent, make sure the area has a part page for it: Status `Idea`, Part of the area, What I want
  in a sentence or two of the owner's intent, and Waits for saying what it waits on. Update a part
  that exists rather than adding a second. If the area had no parts before, the page that was
  planned becomes its first part, under a page for the area. This is what keeps "what is left" true
  without the owner writing it down.
- Leave Order alone. The order across the platform is the owner's, and a new part has none until
  he places it.
- If it has no page, do not create one. The notes hold what the owner wants the platform to do,
  not every piece of work: something that turned up while building, such as a fix or a CI check,
  is an issue and nothing more.
- Add nothing else to a page. From here on the feature's scope lives on GitHub. Property changes
  are sent on their own, never together with a change to a page's content, and read back.
- An idea that came up while planning and was left out of scope goes to the Inbox on the
  "Personal Platform" page, one line, if the owner wants it kept.

Without the connector, tell the owner to set the page himself, with the issue's URL to paste.

## Never

- Write or change code. Planning ends at the pick-up label on verified issues.
- Create or edit issues from any account but `Adamniels`.
- Leave a question for the agent "to decide at pickup". If it cannot be decided now, the card
  carries the hold label.
- Put the pick-up label on before every GitHub change is verified, or on a card of a feature.
- Edit a card that has started.
- Set a board field or a status: Dev flow reads the labels, the sub-issues and the blocked-by
  links, and nothing else.
- Write design or scope into the planning notes. Notion holds what the owner wants and why; design
  belongs in the docs, through a card, and scope belongs in the issues.
