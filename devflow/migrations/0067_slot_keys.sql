-- A key per worker: each worker slot, the place of one worker of a project on a machine, has a key
-- of its own, which the machine program asks for each time it starts the slot's worker, and which
-- replaces the slot's last. It replaces 0007_workers.sql's one key per project, shared by every
-- worker of it. How a key is made is "Workers" in devflow/README.md, and why "A key per worker,
-- minted at each start" in devflow/docs/devflow-architecture.md.

-- What a key references, so it can only name a slot of its own project and user.
ALTER TABLE worker_slots ADD UNIQUE (id, project_id, user_id);

-- Every project key goes, and its lookup with it, so a worker started by hand with one is refused
-- from its next request. Both tables are made again rather than changed: dropping a table fires
-- no trigger, and nothing of the old keys is worth keeping.
DROP TABLE worker_keys;
DROP TABLE worker_key_lookup;

-- A slot's key, as its SHA-256 and nothing that gives the key back: the key is answered once, to
-- the machine program that asked, and never again. One per slot; making a new one replaces the
-- row, so the old key stops working at once, and the slot going, when its machine reports its
-- container gone or the machine or the project is removed, takes its key with it. The project and
-- its user are kept beside the slot for the lookup and the policy.
CREATE TABLE worker_keys (
    slot_id uuid PRIMARY KEY,
    project_id uuid NOT NULL,
    user_id uuid NOT NULL,
    -- SHA-256 of the key as written, dfw_ and the base64url of 32 random bytes.
    key_hash bytea NOT NULL UNIQUE CHECK (octet_length(key_hash) = 32),
    created_at timestamptz NOT NULL,
    FOREIGN KEY (slot_id, project_id, user_id) REFERENCES worker_slots (id, project_id, user_id) ON DELETE CASCADE
);

ALTER TABLE worker_keys ENABLE ROW LEVEL SECURITY;
ALTER TABLE worker_keys FORCE ROW LEVEL SECURITY;
CREATE POLICY worker_keys_user ON worker_keys
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);

-- Which slot, project and user a key's hash belongs to, and nothing else. Without row level
-- security, as 0007_workers.sql made it and for the same reason: a worker's request carries no
-- user, so its key must lead to one; everything after the lookup runs through the door as that
-- user, and checks the hash again against worker_keys there. Only the trigger below writes it.
CREATE TABLE worker_key_lookup (
    key_hash bytea PRIMARY KEY CHECK (octet_length(key_hash) = 32),
    slot_id uuid NOT NULL UNIQUE,
    project_id uuid NOT NULL,
    user_id uuid NOT NULL
);

-- The app role reads it and never writes it; the default privileges of
-- 0001_default_privileges.sql granted all four.
REVOKE INSERT, UPDATE, DELETE ON worker_key_lookup FROM devflow_app;

-- Keeps worker_key_lookup in step with worker_keys, as 0007_workers.sql's did, now by slot: a row
-- for every key, with its own hash, slot, project and user, and none for a key replaced or a slot
-- gone. Runs as devflow_owner, for the reasons given there.
CREATE OR REPLACE FUNCTION sync_worker_key_lookup() RETURNS trigger
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = public, pg_temp
AS $$
BEGIN
    IF TG_OP IN ('UPDATE', 'DELETE') THEN
        DELETE FROM public.worker_key_lookup WHERE slot_id = OLD.slot_id;
    END IF;
    IF TG_OP IN ('INSERT', 'UPDATE') THEN
        INSERT INTO public.worker_key_lookup (key_hash, slot_id, project_id, user_id)
        VALUES (NEW.key_hash, NEW.slot_id, NEW.project_id, NEW.user_id);
    END IF;
    RETURN NULL;
END;
$$;

REVOKE ALL ON FUNCTION sync_worker_key_lookup() FROM PUBLIC;

CREATE TRIGGER worker_keys_lookup
    AFTER INSERT OR DELETE OR UPDATE OF key_hash, slot_id, project_id, user_id ON worker_keys
    FOR EACH ROW EXECUTE FUNCTION sync_worker_key_lookup();
