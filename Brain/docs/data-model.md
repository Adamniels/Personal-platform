# The brain's data model

Status: decided and built. Every table below exists; `profile`, `rule`, `topic_level`,
`topic_focus` and `history`, as misconceptions so far, are written, and `state` and `decision`
arrive with the slices that write them.

Last updated: 2026 11 14

The tables the brain stores its memory in, in their final shape. The reasoning behind the shape is
in the three documents beside this one and is not repeated here: `event-model.md` for events,
verbs, topics and relations, `trust-model.md` for stores, status and what is never destroyed, and
`knowledge-model.md` for what the brain is trying to know. This document is the shape itself, so
every slice builds from one description.

Storage is Postgres. How isolation between users is enforced, and why, is in "Multi user, and how
isolation is enforced" in `High-level/docs/platform-architecture.md`.

---

## What holds for every table

- **Scoped to a user.** Every table has `user_id uuid NOT NULL`, the account id the core minted,
  taken from the verified token. The exceptions are named global below.
- **Row level security, enabled and forced**, with one policy for all commands:
  `user_id = nullif(current_setting('brain.user_id', true), '')::uuid`. Forced, so owning the
  table is not a way around it. A query with no user set returns nothing: the setting is missing on
  a connection that never had it and reverts to `''` after a transaction that set it, and a bare
  `current_setting('brain.user_id')::uuid` raises in both cases, where this is null and matches no
  row. `brain.db.CURRENT_USER_SQL` holds the expression, see "The door" in `Brain/README.md`.
  It is the only permissive policy, with no `WITH CHECK` of its own: Postgres ORs permissive
  policies, so a second one, for any command, would let a user past it. A table that needs less
  adds a restrictive policy, which is ANDed with it and only narrows.
- **One door.** The service reaches the database only through a function that opens a transaction
  and sets `brain.user_id` for that transaction alone. Nothing else may take a connection.
- **Two roles.** `brain_owner` owns the tables and runs migrations. `brain_app` is what the running
  service connects as. It may select and insert, update only where a table says so, and never
  delete.
- **Ids are UUIDv7, minted by the brain**, and times are passed in. No column has a default for
  either, so nothing gets an id or a time the code did not choose.
- **Nothing is deleted by the service.** An item becomes inactive, a relation ends, a topic
  nothing is about is retired, and all three stay readable. The one exception is the purge
  command, see `trust-model.md`.

## The tables

```
topics            id, user_id, slug (lowercase letters, digits, hyphens), name,
                  state ('canonical' | 'provisional'), alias_of (topics.id or null),
                  created_at, retired_at (null while it is listed),
                  retired_agent_key_id (the agent key that retired it, or null).
                  unique (user_id, slug).
                  An alias never points at another alias.
                  Only a topic nothing is about is retired: no item, active or
                  inactive, no relation that holds, no alias of it, and it no alias.
                  A retired topic is left out of every list and search of topics,
                  and is read by its id or slug. Whatever names its slug again, an
                  event, an entry or a new topic, brings the same one back, and
                  retired_agent_key_id stays. brain_app updates state, alias_of,
                  retired_at and retired_agent_key_id only.

topic_relations   id, user_id, from_topic, to_topic, kind (text: 'broader_than',
                  'related_to', open to more), created_at, ended_at (null while it holds).

entities          id, user_id, name, label (free text or null), created_at.
                  unique (user_id, lower(name)).

verbs             GLOBAL, read only to the service. verb (pk), kind ('exposure' |
                  'engagement' | 'judgment' | 'assertion' | 'decision' | 'activity' |
                  'assessment'),
                  strength (1 weak, 2 medium, 3 strong), polarity (-1, 0, 1).

events            id, user_id, verb, subject_topic, subject_entity, subject_item
                  (each null or one id), origin (a feature's name, or 'brain'),
                  source (text or null), run (text or null), occurred_at,
                  occurred_precision ('instant' | 'day' | 'month' | 'year'),
                  recorded_at, evidence (text, not empty), payload (jsonb),
                  payload_version (int), idempotency_key,
                  agent_key_id (uuid or null: the agent key whose token recorded it),
                  search (tsvector, generated from evidence).
                  unique (user_id, origin, idempotency_key).
                  Append only: the service may insert and read, never update.

items             id, user_id, lineage_id (shared by every version of one entry),
                  kind ('profile' | 'rule' | 'topic_level' | 'topic_focus' | 'state' |
                  'history' | 'decision'), store ('profile' | 'procedural' | 'knowledge' |
                  'semantic' | 'reported_history'), nature ('claim' | 'record'),
                  provenance ('asserted' | 'derived'), content (text), value (text or
                  null: a level or a focus), category (text or null: a profile category),
                  details (jsonb), occurred_at, occurred_precision (both null except for
                  history and decisions), status ('active' | 'inactive'),
                  inactive_reason (null | 'superseded' | 'retired'), created_at,
                  created_by_event (events.id), agent_key_id (uuid or null: the agent key
                  whose token made it or a version it supersedes, kept for good),
                  search (tsvector, generated from
                  content, value, category and every text value in details).
                  unique (user_id, created_by_event): an event makes at most one item.
                  The service may update status and inactive_reason only.

item_subjects     item_id, user_id, topic_id, entity_id (exactly one of the two).
                  An item with no rows here is global.

item_relations    id, user_id, from_item, to_item, kind (text: 'supersedes',
                  'contradicts', open to more), created_at, ended_at (null while it
                  holds), created_by_event.
                  The service may update ended_at only: a relation is taken back by
                  ending it, never deleted.

item_evidence     id, user_id, item_id, event_id, kind ('supports' | 'contradicts'),
                  created_at.

schema_migrations GLOBAL, the owner's only. version, name, applied_at.
```

Both `search` columns are stored generated columns, in the `english` text search configuration,
each with a GIN index: Postgres computes them on every write, so no code sets them and the service
needs no grant for them. They are what searching by words reads, `GET /brain/api/search` in
`Brain/README.md`, an item matching on its own column or on that of an event linked to it in
`item_evidence`. Search by meaning, with embeddings, is not here yet.

`verbs` and `schema_migrations` are the two global tables: they hold nothing about a person, so
they have no `user_id` and no policy.

## Which kind goes in which store

The store decides who may change a claim, see "Authority follows the store, not the source" in
`trust-model.md`.

| Kind          | Store              | Nature | What it is                                                    |
| ------------- | ------------------ | ------ | ------------------------------------------------------------- |
| `profile`     | `profile`          | claim  | Identity, goals, values, interests, preferences, working style |
| `topic_focus` | `profile`          | claim  | What the owner is doing about a topic                          |
| `rule`        | `procedural`       | claim  | How the platform should work with the owner. Always global     |
| `topic_level` | `knowledge`        | claim  | How well the owner knows a topic. Evidence may move it later   |
| `state`       | `semantic`         | claim  | What is going on now. It goes stale                            |
| `history`     | `reported_history` | record | Something that happened, with when                             |
| `decision`    | `semantic`         | claim  | The standing claim that a decision holds                       |

A decision is two things, as "Decisions" in `event-model.md` says. The `decided` event is the
permanent record that it was made, and the item is the claim that it is in force, which a later
decision can supersede.

A profile entry's `category` is one of `identity`, `goals`, `values`, `interests`, `preferences`,
`working_style`.

## Versions

An edit never changes an item. It inserts a new item with the same `lineage_id`, marks the old one
inactive with reason `superseded`, and links them with a `supersedes` relation. An entry's history
is every row of its lineage.

## The verb list

A verb declares where it sits, or it cannot be weighed, see "Verbs" in `event-model.md`. A new verb
is a migration that adds its row.

| Verb           | Kind       | Strength | Polarity |
| -------------- | ---------- | -------- | -------- |
| `exposed`      | exposure   | 1        | 0        |
| `opened`       | engagement | 1        | 1        |
| `completed`    | engagement | 2        | 1        |
| `saved`        | engagement | 2        | 1        |
| `abandoned`    | engagement | 2        | -1       |
| `skipped`      | engagement | 1        | -1       |
| `rated`        | judgment   | 3        | 0        |
| `accepted`     | judgment   | 3        | 1        |
| `rejected`     | judgment   | 3        | -1       |
| `edited`       | judgment   | 3        | -1       |
| `retired`      | judgment   | 3        | -1       |
| `restored`     | judgment   | 3        | 1        |
| `confirmed`    | judgment   | 3        | 1        |
| `asserted`     | assertion  | 3        | 1        |
| `decided`      | decision   | 3        | 1        |
| `worked`       | activity   | 1        | 0        |
| `contradicted` | judgment   | 3        | 0        |
| `recalled`     | assessment | 2        | 1        |
| `forgot`       | assessment | 2        | -1       |

`edited`, `retired`, `restored`, `confirmed` and `contradicted` are the brain's own: they record
what the owner did to an item, with `subject_item` naming it. `contradicted` makes the
`contradicts` relation when the owner marks two claims as disagreeing, and is neutral: it says
the two disagree and of neither that it is wrong, so it is evidence on neither.

`recalled` and `forgot` are assessments, the owner tested on a topic. Review sends `forgot` for
its Again grade and `recalled` for Hard, Good and Easy, with the grade in the payload.

## The memory file

One account's whole memory as one JSON document, what `brain export` writes and `brain import`
reads back, see "Export and import" in `Brain/README.md`. It is **format 3**, and
`brain.memory_file.TABLES` is its definition.

- **The document:** `format`, the integer 3; `exported_at`, when it was written, with a zone;
  `account_id`; then one array per table, in this order: `topics`, `topic_relations`, `entities`,
  `events`, `items`, `item_subjects`, `item_relations`, `item_evidence`. Nothing else.
- **Each row** holds every column of its table except the generated ones, the two `search` columns,
  which Postgres computes again on import. `verbs` is not in it: it is global and comes from the
  migrations, so an import refuses an event whose verb the brain does not know.
- **So two exports compare equal:** rows ordered by id, and `item_subjects`, which has none, by
  item, topic and named thing; every key in a row sorted, those nested in a `payload` or `details`
  included; times in UTC; two space indent and a trailing newline. An export, an import into a
  fresh brain and an export at the same `exported_at` give back the same bytes.
- **The import inserts the tables in the file's order**, each table in one statement, inside one
  transaction. A reference within a table, an alias to its topic or a version to the first of its
  lineage, is checked once the whole table is in. Events and items name each other, an item the
  event that made it and an event about an item that item, so `events`' reference to `items` is
  deferrable, `migrations/0006_deferrable_event_item.sql`: checked at once for every other write,
  and at the end of the import, which defers it.

A change to a table or a column is a new format version. A test compares `TABLES` with the schema,
so a migration that adds either fails it until the format is decided again. An import refuses a
file of a newer format than its own. Format 2 added `agent_key_id` to `events` and `items`, the
mark of what came through an agent, `migrations/0010_through_an_agent.sql`; a format 1 file still
imports, each of its rows read with a null `agent_key_id`, as the migration left every earlier row.
Format 3 added `retired_at` and `retired_agent_key_id` to `topics`,
`migrations/0011_retired_topics.sql`; a format 2 file still imports, every topic in it listed.

## What is computed, never stored

Confidence and currency are not columns, as "Confidence, currency and status are three different
things" in `trust-model.md` requires. What a read returns is the facts they would be computed from:
how many events support and contradict an item, of which kinds, and when the newest support
happened. No score is derived from those yet. The weights wait until the evaluation cases can test
them.
