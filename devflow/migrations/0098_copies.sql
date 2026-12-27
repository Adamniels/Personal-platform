-- Trying a feature: a copy of a feature's branch, at one commit, run on one of its user's machines,
-- where there is room for it, or in the place of one of its project's own workers, lent to it, when
-- no machine has room. This decides and stores where a copy runs; starting it is the machine's and
-- the worker's, in later cards. How a place is chosen, lent and given back is "Trying a feature" in
-- devflow/README.md, and why memory decides "Trying a feature" in
-- devflow/docs/devflow-architecture.md.

-- What a machine keeps free for other things than Dev flow's containers, which share Docker's
-- memory: what it has for a copy is Docker's memory less what is placed there and less this. Set on
-- the Machines page, "Keep free for other things, GB". The check repeats the route's range, in
-- src/DevFlow/Machines/MachineEndpoints.cs, for a row written around the route.
ALTER TABLE machines ADD COLUMN keep_free_gb int NOT NULL DEFAULT 2 CHECK (keep_free_gb BETWEEN 0 AND 64);

-- A copy runs in a slot of its own kind, try, number 1, on the machine chosen for it.
ALTER TABLE worker_slots DROP CONSTRAINT worker_slots_kind_check;
ALTER TABLE worker_slots ADD CONSTRAINT worker_slots_kind_check CHECK (kind IN ('worker', 'setup', 'trial', 'try'));

-- A copy: of the project's feature, at commit, the one the feature's branch was at as Dev flow last
-- recorded it when it was asked for, which never moves. machine is the one chosen, which stays
-- chosen, null only once it ended and its machine was removed; slot the worker slot it borrows,
-- null when it runs beside the workers, and once that slot is gone with its machine; place_free_at
-- when the borrowed slot's worker was gone from its machine, so the copy's own slot is wanted, null
-- before and for a copy that borrows nothing. Its states: waiting, for its place or its machine;
-- building and starting, as its machine builds and starts it; up, at address, from up_at, until
-- close_at; failed, why in problem; and ended, closed by its user, by a second copy asked for, or
-- with its machine removed, problem then saying so. ended_at is set with failed and ended, and a
-- copy not ended holds its place.
CREATE TABLE copies (
    id uuid PRIMARY KEY,
    project_id uuid NOT NULL,
    user_id uuid NOT NULL,
    feature_id uuid NOT NULL,
    commit text NOT NULL CHECK (commit ~ '^([0-9a-f]{40}|[0-9a-f]{64})$'),
    machine_id uuid,
    slot_id uuid,
    state text NOT NULL CHECK (state IN ('waiting', 'building', 'starting', 'up', 'failed', 'ended')),
    address text CHECK (address <> '' AND length(address) <= 255),
    problem text CHECK (char_length(problem) BETWEEN 1 AND 500 AND btrim(problem) <> ''),
    place_free_at timestamptz,
    asked_at timestamptz NOT NULL,
    asked bigint GENERATED ALWAYS AS IDENTITY,
    up_at timestamptz,
    close_at timestamptz,
    ended_at timestamptz,
    CHECK ((state IN ('failed', 'ended')) = (ended_at IS NOT NULL)),
    CHECK (state <> 'failed' OR problem IS NOT NULL),
    CHECK (state <> 'up' OR (address IS NOT NULL AND up_at IS NOT NULL AND close_at IS NOT NULL)),
    CHECK (ended_at IS NOT NULL OR machine_id IS NOT NULL),
    UNIQUE (id, project_id),
    FOREIGN KEY (project_id, user_id) REFERENCES projects (id, user_id) ON DELETE CASCADE,
    FOREIGN KEY (project_id, feature_id) REFERENCES features (project_id, id) ON DELETE CASCADE,
    -- A machine removed ends its copy first, in the same transaction, see MachineStore.Remove.
    FOREIGN KEY (machine_id, user_id) REFERENCES machines (id, user_id) ON DELETE SET NULL (machine_id),
    FOREIGN KEY (slot_id, project_id, user_id) REFERENCES worker_slots (id, project_id, user_id) ON DELETE SET NULL (slot_id)
);

-- One copy at a time for each user, whatever the code does: asking for a second ends the first.
CREATE UNIQUE INDEX copies_one_per_user ON copies (user_id) WHERE ended_at IS NULL;

-- A user's copies, newest first by the order they were asked in, which two asked within one
-- microsecond still have, as GET /devflow/api/copy reads them.
CREATE INDEX copies_of_user ON copies (user_id, asked DESC);

ALTER TABLE copies ENABLE ROW LEVEL SECURITY;
ALTER TABLE copies FORCE ROW LEVEL SECURITY;
CREATE POLICY copies_user ON copies
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);
