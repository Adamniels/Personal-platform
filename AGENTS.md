# Working in this repository

Instructions for any coding agent working here. `CLAUDE.md` is a symlink to this file, so Claude
Code and Codex read the same thing.

This is a personal platform: a core, features built one at a time, and a brain. Its owner plans
every feature with an agent, and Dev flow's agents build, review and merge it unattended, so he can
try the result and iterate. That shapes most of what follows.

## Where things are

Start at `docs/README.md`. It says how the documentation is organised, how firmly to read it, and
where each decision lives. Nothing is restated here, so read the docs rather than working from
memory of them.

Feature scope and tickets are not in the docs. They live on GitHub, in the issues: a feature is a
parent issue, each card is a sub-issue of it with one branch and one pull request, and the card's
task checklist is the work. How work is cut and ordered is in `High-level/docs/how-we-build.md`.

Project memory lives in `.claude/memory/`, indexed by `.claude/memory/MEMORY.md`. Read the index at
the start of a session. When something should outlive the session, propose adding it there rather
than writing it silently, and keep memory to what the docs and the code do not already record.

## AI and code

Dev flow builds, reviews and merges each card into its feature's branch, and waits for the owner
where this project's settings say. The owner plans every feature, answers what waits for him, and
merges every feature into `main` himself. Who does what, from planning a feature to merging it, is
in `High-level/docs/agent-workflow.md`, and Dev flow itself is `devflow/README.md`.

- **Planning runs through the workflow skill.** `/plan-feature` plans a feature with the owner, on
  the laptop, and writes it as a parent with its cards. Dev flow then builds them from its own
  briefs, `devflow/src/DevFlow/Briefs/`. Code written outside them, in an interactive session, is
  written when the owner asks for it.
- **Only Dev flow or the owner merges:** never `gh pr merge`, never an admin bypass, even when
  asked. Dev flow merges a card by its merge check; what that leaves, and every feature, the owner
  merges.
  A merge through the platform's agent tools, in a chat the owner sits in and approves,
  is the owner merging through Dev flow. An agent working on its own never calls it,
  and a Dev flow worker never holds an agent key.
- **Unattended runs decide and record, they do not ask.** Nobody answers a question while a worker
  runs. Where the card and the docs leave something open, decide it the way the docs lean and
  record it in the report, as the brief says, marked for the owner only where he must answer.
- **A pull request explains itself.** It says what changed, in the order to read it, and why, so
  the reviewer and the owner can judge it from the body and the diff alone. Dev flow writes it from
  the report, see "The pull request Dev flow opens" in `devflow/README.md`.
- **The reviewer judges, it does not teach.** It gives one verdict, `approve` or `changes`, that
  Dev flow's merge check reads, and never writes the fix.
- **Explaining stays a first class use.** Asked by the owner to explain code or a pull request in an
  interactive session, teach: concept first, then this repository's code, and ask questions.
- **No agent attribution.** No `Co-Authored-By` naming an agent and no "Generated with" lines, in
  commits or pull requests. The bot as author already says who wrote it.

## Working agreement

- **Git:** read freely. Commit only on a card's branch, in a Dev flow run, or when the owner asks.
  Never push to `main`, never force push, and never rewrite a pushed commit. Commits follow the
  owner's convention: a subject and a short body saying what and why, one commit per task.
- **GitHub:** read freely. An agent in a Dev flow worker never touches GitHub: the worker pushes its
  commits, and Dev flow opens the pull request and moves the card. Cards are created and edited
  only from the owner's account, through `/plan-feature`, since Dev flow takes a card as work only
  from an account the project trusts. Anything else, creating, editing or closing an issue among
  them, only when asked for that specific action, with the command shown first.
- **Paths that steer the agents**, `.github/`, `scripts/`, `.claude/`, `AGENTS.md` and `CLAUDE.md`,
  change in an unattended run only when the card names them. A pull request touching them waits
  for the owner: `scripts/`, `.claude/`, `AGENTS.md` and `CLAUDE.md` by this project's `wait_paths`
  in Dev flow, and `.github/` and `.devflow/` always.
- **New dependencies, deletions and architecture changes** are settled with the owner in planning.
  In an interactive session, ask first. In an unattended run, one the card did not settle is
  decided and recorded like any other decision, and marked for the owner where the docs call it
  expensive to reverse.
- **Commands for the owner** run in zsh, which does not split an unquoted variable into words. Write
  flags out in full rather than keeping them in a shell variable.
- **One item at a time** in an interactive session: explain it, recommend, and wait before moving
  to the next. A Dev flow run never waits, and ends early only where its brief says.
- **When a doc and a plan disagree**, weigh it by the cost of undoing it: the docs are tripwires,
  not law, see `docs/README.md`. In an interactive session, say so rather than picking one. In an
  unattended run, decide it and record it for the owner.
