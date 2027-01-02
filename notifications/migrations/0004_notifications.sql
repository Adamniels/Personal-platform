-- The notifications sources sent, one row for each user it is for: those
-- waiting for their time, those sent, which are the owner's list, and those
-- that were replaced, taken back or in a group that was off when they were
-- due. See "How a feature sends a notification" in notifications/README.md.
--
-- Scoped to a user as every table is. No id has a default: the service mints
-- every one, a UUIDv7, and passes every time in, from its clock.
CREATE TABLE notifications (
    user_id uuid NOT NULL,
    id uuid PRIMARY KEY,
    -- Who sent it, the name its key gives, and the id it chose: the same id
    -- twice from one source to one user is one notification.
    source text NOT NULL CHECK (source ~ '^[a-z0-9-]{1,40}$'),
    source_id text NOT NULL CHECK (char_length(source_id) BETWEEN 1 AND 200),
    -- One of the source's groups when it was accepted; whether the owner
    -- wants it is judged when it is due.
    group_key text NOT NULL CHECK (group_key ~ '^[a-z0-9-]{1,40}$'),
    -- Plain text, never markup.
    title text NOT NULL CHECK (char_length(title) BETWEEN 1 AND 120),
    body text NOT NULL CHECK (char_length(body) BETWEEN 1 AND 300),
    -- Where a press leads: a path on the platform, beginning with exactly one
    -- /, with no backslash, whitespace or control character, so never an
    -- address elsewhere. The service checks it first, and this again.
    path text NOT NULL CHECK (
        char_length(path) BETWEEN 1 AND 2000
        AND left(path, 1) = '/' AND substr(path, 2, 1) <> '/'
        AND strpos(path, E'\\') = 0 AND path !~ '[[:space:][:cntrl:]]'),
    -- At most one waiting notification of a source's is in a slot, and a new
    -- one in it replaces the one waiting.
    slot text NULL CHECK (char_length(slot) BETWEEN 1 AND 200),
    send_at timestamptz NOT NULL,
    accepted_at timestamptz NOT NULL,
    state text NOT NULL CHECK (state IN ('waiting', 'sent', 'off', 'replaced', 'withdrawn')),
    -- When it was sent, or found off, replaced or taken back; null while it
    -- waits.
    settled_at timestamptz NULL CHECK ((state = 'waiting') = (settled_at IS NULL))
);

CREATE UNIQUE INDEX notifications_source_id ON notifications (user_id, source, source_id);
CREATE UNIQUE INDEX notifications_slot ON notifications (user_id, source, slot) WHERE state = 'waiting';
CREATE INDEX notifications_due ON notifications (user_id, send_at) WHERE state = 'waiting';

ALTER TABLE notifications ENABLE ROW LEVEL SECURITY;
ALTER TABLE notifications FORCE ROW LEVEL SECURITY;
CREATE POLICY notifications_user ON notifications
    USING (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid);
