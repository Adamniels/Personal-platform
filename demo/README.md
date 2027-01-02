# demo

The made up data a copy of the platform is filled with, so the owner tries a feature on a page with
something on it and can press every button. `.devflow/start.sh` runs `demo/seed` once the copy's
services are up and its account is made, with `DEVFLOW=1`, see "Trying a feature" in
`devflow/README.md` for what it is given and when.

Every name and text in it is made up, believable and in English, and nothing is the owner's. Its
person is Elin Marsh, a backend engineer in Uppsala who studies compilers and networks and reads
Swedish history. The only text that says the data is made up is the one line on Home, "Made up
data", which the core shows when it was started with `DEVFLOW=1`, see `AppState::made_up` in
`Core/src/lib.rs`.

## What it holds

The data are files a person reads and changes, in `data/`, one per part; the code in `seeding/`
only carries them through the routes:

- `memory.json`, Memory: the person's topics with their levels and focus, her profile, her rules,
  what is going on now, her decisions, what happened over the last month and a misconception,
  through the brain's `POST /brain/api/topics` and `POST /brain/api/items`, see `Brain/README.md`.
- `review.json`, Review: three decks, Compilers, Computer networks and Swedish history, of thirty
  cards, through `POST /review/api/decks`, `POST /review/api/cards` and
  `POST /review/api/cards/{id}/grades`, see `review/README.md`. Each card's `grades` are given in
  order as the seed runs: one with none is new and due now, one ending on Again comes back within
  minutes, and the rest days later. Review records a grade at the time it is given, so the history
  of grades starts on the day the seed runs.
- `devflow.json`, Dev flow, through its own routes and the fake code host's, see "Staging a world"
  in `devflow/README.md`: two projects. `ledgerline` has a feature being built, with a card landed,
  one building, one queued and the owner's step that comes after them; a feature ready to merge
  with two decisions open; a merged one; a step of the owner's that can be done; a card on its own
  merged and an issue in the backlog. `trailnotes` has a stopped card. Two machines, `atlas` and
  `studio`, run a worker that works, one on hold, since its machine rebuilds it on the new recipe,
  and one that is free.
- `notifications.json`, Notifications: Dev flow's five groups, as the Notifications feature lists
  them, and eight made up notifications of Dev flow's, sent with Dev flow's own key,
  `DEMO_NOTIFICATIONS_KEY`, through `PUT /notifications/api/source/groups` and
  `POST /notifications/api/source/notifications`, see "How a feature sends a notification" in
  `notifications/README.md`. Each leads to a page the copy has, a project named by
  `{ledgerline}` or `{trailnotes}`, its id here. Those marked `read` are then read as the account,
  by `POST /notifications/api/notifications/{id}/read`, as opening one does, so the list has some
  new and some read. A source cannot set a time in the past, so all are sent when the seed runs,
  today, and each id is the same on every run, so running it again sends nothing new. Without
  `DEMO_NOTIFICATIONS_KEY` the seed says so and sends none.

Times are counted back from when it runs, `days_ago`, so today and yesterday always have something.
An id a route lets the caller choose is the same on every start: the fake world's repository ids
and issue numbers, so `ledgerline`'s feature is #10 on every start, and the workers' ids. Ids a
service makes itself, a project's or a deck's, are new on each start.

## How it fills Dev flow

The seed stages the fake code host's world with every issue but none labelled for Dev flow yet,
links the fake GitHub through its sign in page, gives a made up Claude login and connects both
repositories. Then it labels each feature and card in its turn and carries it to its state with the
fake worker, `POST /devflow/api/fake/worker/run`, as the end to end tests do: read, built, CI
passed on its commit, approved, so Dev flow merges it itself, and a feature's whole review approved
on a head CI passed on. What lands on the default branch comes first and the ready feature's end
last, so nothing moves `main` on under the ready feature after its review. Every step checks what
Dev flow answered, so a change that puts a card elsewhere fails the seed, naming the step.

Then the machines enrol with a code from the Machines page, as the machine program does, each
project is placed on its machine, and each slot's worker says hello with its slot's key; the
working one asks for work and takes the card being built. The fake worker's own machine is removed,
since it only did the seeding.

**The keep-alive.** A machine reads offline a minute after its last hello, a worker is not heard
from after two, and a run whose worker sends nothing for two minutes is lost. So the seed forks
`seeding/keepalive.py` in the background, in the start's process group, so it ends with the copy:
every 15 seconds each machine says hello and syncs, each worker says hello, and the working one
posts the next line of `working_log` to its run's log, its heartbeat. A run the owner stops in
Running now is ended as stopped. It writes to `DEMO_KEEP_ALIVE_LOG`, a file in `TMPDIR` unless set,
and ends by itself once the platform has not answered for two minutes, or after twelve hours.

## What it refuses

It changes nothing and exits with 2, saying why, unless `DEVFLOW=1` is set, the account,
`DEMO_USER`, is on `example.com`, a domain no person's account is on, and Dev flow, asked once the
account has logged in, answers that its code host is the fake. Each part adds only what is not there
yet, a topic, an item, a deck or a card by its text, and Dev flow only for an account with no
project, so running it twice changes nothing.

## Running it

It is a Python script with no dependency but the standard library, run with `uv` as `e2e/` is,
from the repository's top:

```zsh
DEVFLOW=1 DEMO_URL=http://localhost:8009 DEMO_ORIGIN=http://localhost:8000 \
  DEMO_USER=demo@example.com DEMO_PASSWORD=try-it-before-merging demo/seed
```

`DEMO_URL` is where it reaches the platform, `DEMO_ORIGIN` the origin every change carries.

## Its tests

`tests/test_seed.py`, against a started stack, as the end to end suite runs: `e2e/pyproject.toml`
collects `demo/tests` with its own `tests`, so CI's end to end job and Dev flow's check run them
with the suite, and `base_url` is the address it was given. Each test registers an account of its
own. The browser tests of the filled platform, every part of it pressed and the look of its pages,
are `e2e/tests/test_demo.py`, which take the pictures `demo-home`, `demo-needs-you`,
`demo-project` and `demo-review`. The end to end tests themselves never use the seed: each stages
its own world.

## Adding a part

Each later feature adds its own part, as `High-level/docs/feature-contract.md` says: a file in
`data/` and a function in `seeding/` that fills it through the feature's own routes as the made up
account, adds only what is not there yet, and is called from `seeding/main.py`; and a check of it in
`test_the_seed_fills_every_part`.
