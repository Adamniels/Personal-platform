-- A topic nothing is about can be retired, see the `topics` table and "Nothing
-- is deleted by the service" in docs/data-model.md. The row stays: retired_at
-- says when it left every list and search of topics, and null is a topic in
-- use. Whatever names its slug again, an event, an entry or a new topic,
-- brings it back, with the same id, by setting retired_at to null.
--
-- retired_agent_key_id is the mark of an agent's retiring, as items and
-- events carry theirs, migrations/0010_through_an_agent.sql: the id of the
-- agent key whose token retired it, written from the verified token, never
-- from a body, and null when the owner's app did. It is left in place when
-- the topic comes back, so what an agent once retired can still be found.
ALTER TABLE topics ADD COLUMN retired_at timestamptz;
ALTER TABLE topics ADD COLUMN retired_agent_key_id uuid;
ALTER TABLE topics ADD CONSTRAINT topics_retired_after_created
    CHECK (retired_at IS NULL OR retired_at >= created_at);

-- 0002 let brain_app update a topic's state and alias_of only. Retiring and
-- bringing back write these two columns, and nothing else changes.
GRANT UPDATE (retired_at, retired_agent_key_id) ON topics TO brain_app;
