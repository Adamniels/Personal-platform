-- What the sources say about themselves, what the owner chose of it, and who
-- has used notifications. See "How a feature sends a notification" in
-- notifications/README.md.

-- Each source's groups, as it last said them with PUT
-- /notifications/api/source/groups, in the order they are shown. Not scoped
-- to a user, on purpose: it is the sources' own lists and holds nothing about
-- a person, and a source with no user behind it writes it. IsolationTests
-- names it as one of the two exceptions.
CREATE TABLE groups (
    source text NOT NULL CHECK (source ~ '^[a-z0-9-]{1,40}$'),
    key text NOT NULL CHECK (key ~ '^[a-z0-9-]{1,40}$'),
    -- The source's display name, the same on each of its groups; two sources
    -- may share one, and their groups are then shown together under it.
    source_name text NOT NULL CHECK (char_length(source_name) BETWEEN 1 AND 60),
    name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 60),
    description text NOT NULL CHECK (char_length(description) BETWEEN 1 AND 200),
    on_by_default boolean NOT NULL,
    position integer NOT NULL CHECK (position BETWEEN 0 AND 19),
    PRIMARY KEY (source, key)
);

-- What the owner chose for a group, where he chose something other than its
-- default. Scoped as every table with a user. No reference to groups: a group
-- a source leaves out is no longer offered, and the choice is kept for when
-- it is offered again.
CREATE TABLE group_choices (
    user_id uuid NOT NULL,
    source text NOT NULL CHECK (source ~ '^[a-z0-9-]{1,40}$'),
    group_key text NOT NULL CHECK (group_key ~ '^[a-z0-9-]{1,40}$'),
    "on" boolean NOT NULL,
    chosen_at timestamptz NOT NULL,
    PRIMARY KEY (user_id, source, group_key)
);

ALTER TABLE group_choices ENABLE ROW LEVEL SECURITY;
ALTER TABLE group_choices FORCE ROW LEVEL SECURITY;
CREATE POLICY group_choices_user ON group_choices
    USING (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid);

-- The accounts that have used notifications: from the first time an account
-- opens a page of this service, turns on a device or asks for its number of
-- unread, or is sent a notification. Only the ids, which the loop reads with
-- no user to know whose notifications to look at, as Dev flow's poll_targets,
-- and everything after that runs as the user through the door; and who
-- `everyone` is. IsolationTests names it as the second exception.
--
-- Everyone may read it, but a row is added only as its own user, through the
-- door, and never changed or removed by the app.
CREATE TABLE recipients (
    user_id uuid PRIMARY KEY,
    first_seen_at timestamptz NOT NULL
);

REVOKE UPDATE, DELETE ON recipients FROM notifications_app;
ALTER TABLE recipients ENABLE ROW LEVEL SECURITY;
ALTER TABLE recipients FORCE ROW LEVEL SECURITY;
CREATE POLICY recipients_read ON recipients FOR SELECT USING (true);
CREATE POLICY recipients_add ON recipients FOR INSERT
    WITH CHECK (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid);
