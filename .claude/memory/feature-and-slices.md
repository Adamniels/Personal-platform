---
name: feature-and-slices
description: "Work is a feature parent issue, cards as its sub-issues (one branch and PR each), and a task checklist in each card; cards are the owner's, planned with /plan-feature and started by the pick-up label"
metadata:
  type: feedback
---

Work has two issue levels and a checklist. A **feature** is a parent issue holding the owner's description in his words and the decisions that span its cards. Each **card** is a sub-issue of it: one branch, one pull request, small enough for an agent to finish in one run and a reviewer to judge in one read, about 1 to 5 tasks. A card's **tasks** are a checklist in its body, one commit each, never issues of their own. The card body's six headings are fixed by `.claude/skills/plan-feature/SKILL.md`, and every acceptance criterion in it is a named test. A feature of one card is a card on its own, with no parent.

Cards run in sub-issue order, with blocked-by links wherever one needs another to land first, so "not blocked" keeps meaning "can start". What only the owner can do is a sub-issue carrying the owner's step label, `owner-task`, and the cards that need it are blocked by it. Work starts when the owner's account puts the pick-up label, `devflow`, on the parent, or on a card on its own, after every other change has been verified; there is no board and no status to set. A card marked for the owner's review carries `devflow-review`, and one with something undecided carries `devflow-hold`. The labels are settings of the project in Dev flow; how it reads them is "Cards" and "Features" in `devflow/README.md`.

**Why:** the shape was decided with the owner on 2026-11-10, so agents can build unattended, and moved onto Dev flow's labels on 2026-12-02, when the runner and its GitHub Project were retired. Every open question is settled in planning, since nobody answers one while a card is built, and a card is written and only ever edited from the owner's account, since Dev flow ignores a card that an account it does not trust wrote, edited or labelled.

**How to apply:** propose work in this shape, through `/plan-feature`. Never put the pick-up label on before everything is verified, and never edit a card body from an agent's account. Related: [[github-changes]].
