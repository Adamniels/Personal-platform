-- How each worker slot stands on its machine, as the machine program last reported it in sync:
-- starting, building, running, waiting or failed, and what is wrong, for the owner to read, such
-- as a recipe Dev flow refused or a container in the way. Both null until the machine first
-- reports the slot, and kept when a sync says nothing of it. The Workers card shows them. See
-- "Machines" and "The machine program" in devflow/README.md.

-- The checks repeat the route's rules, in src/DevFlow/Machines/MachineEndpoints.cs, for a row
-- written around the route.
ALTER TABLE worker_slots
    ADD COLUMN state text CHECK (state IN ('starting', 'building', 'running', 'waiting', 'failed')),
    ADD COLUMN problem text CHECK (char_length(problem) BETWEEN 1 AND 500 AND btrim(problem) <> '');
