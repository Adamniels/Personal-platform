-- What Dev flow told the owner of what waits for him, so each thing is told once: the items of
-- the one list of what waits, GET /devflow/api/waiting, as the loop last saw them, each by the key
-- Needs you names it by and its group, and whether it was told. How the loop reads and writes it is
-- "Telling the owner" in devflow/README.md.

-- One per item and group that waits for the user, from the look that first saw it until one no
-- longer sees it, when it is forgotten, so it is told again if it comes back.
CREATE TABLE told_items (
    user_id uuid NOT NULL,
    -- The item's key, as /devflow?item=<key> names it, such as card/<project>/<number>.
    item_key text NOT NULL CHECK (item_key <> '' AND length(item_key) <= 200),
    -- The group it is told in: a card's key is the same waiting to be merged and stopped, and each
    -- is told.
    item_group text NOT NULL CHECK (item_group IN ('stopped', 'ready', 'answer', 'step', 'decision')),
    -- When a look first saw it.
    first_seen_at timestamptz NOT NULL,
    -- The id it is sent with, made from the key, the group and first_seen_at, so a request repeated
    -- after a lost answer is one notification.
    notification_id text NOT NULL CHECK (notification_id <> '' AND length(notification_id) <= 200),
    -- When the service took it, or when the user's first look saw it, which records what already
    -- waited without sending it; null until then.
    told_at timestamptz,
    PRIMARY KEY (user_id, item_key, item_group)
);

ALTER TABLE told_items ENABLE ROW LEVEL SECURITY;
ALTER TABLE told_items FORCE ROW LEVEL SECURITY;
CREATE POLICY told_items_user ON told_items
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);

-- One per user the loop has looked at, so the first look is known even when nothing waited then:
-- it records what waits as told without sending it, so turning telling on never gives a heap.
CREATE TABLE told_looks (
    user_id uuid PRIMARY KEY,
    first_looked_at timestamptz NOT NULL
);

ALTER TABLE told_looks ENABLE ROW LEVEL SECURITY;
ALTER TABLE told_looks FORCE ROW LEVEL SECURITY;
CREATE POLICY told_looks_user ON told_looks
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);
