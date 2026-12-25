-- The mark of what came through an agent: the id of the agent key whose token
-- made an item or recorded an event, see "Through an agent" in
-- docs/trust-model.md. Null for what the owner's app did.
--
-- The brain writes it from the verified token, never from a body, and an
-- item's new version carries it over from the one it supersedes, so the mark
-- stays for good: the owner can find, and retire, everything that came
-- through one key, should an agent have been fooled by something it read.
-- The key itself lives in the core, which the brain does not read, so the
-- column names it by id alone and references nothing.
ALTER TABLE items ADD COLUMN agent_key_id uuid;
ALTER TABLE events ADD COLUMN agent_key_id uuid;

-- The events recorded through an agent before this migration carry the mark
-- in their source, `agent:<akid>`, which the brain wrote from the token.
-- Events are never changed by the app; this is the migration's owner filling
-- in, once, the column that says the same thing. Row security is forced on
-- the owner too, and the migration acts for no user, so it is lifted for the
-- one statement.
ALTER TABLE events NO FORCE ROW LEVEL SECURITY;
UPDATE events SET agent_key_id = substring(source FROM 7)::uuid
WHERE source ~ '^agent:[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$';
ALTER TABLE events FORCE ROW LEVEL SECURITY;

-- Listing what came through one key.
CREATE INDEX items_by_agent_key ON items (user_id, agent_key_id)
    WHERE agent_key_id IS NOT NULL;
CREATE INDEX events_by_agent_key ON events (user_id, agent_key_id)
    WHERE agent_key_id IS NOT NULL;

-- 0004 left brain_app able to update only an item's status and its reason,
-- and 0003 nothing of an event, so neither mark can be changed or removed
-- once written. Nothing to grant.
