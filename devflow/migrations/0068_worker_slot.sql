-- A worker is its slot's: the slot whose key it said hello with, so a machine's sync can say
-- whether a worker of a slot holds a run in progress, and the project's page which machine and
-- slot each worker is. See "Workers" in devflow/README.md.

-- Null for a worker that said hello before slots had keys, and once its slot is gone: the worker
-- is kept, since its runs reference it, and only its slot is cleared. The reference carries the
-- project and its user, so a worker can only be under a slot of its own project.
ALTER TABLE workers ADD COLUMN slot_id uuid;
ALTER TABLE workers ADD FOREIGN KEY (slot_id, project_id, user_id)
    REFERENCES worker_slots (id, project_id, user_id) ON DELETE SET NULL (slot_id);

-- The workers of a slot, which a sync reads for each slot of its machine.
CREATE INDEX workers_slot ON workers (slot_id) WHERE slot_id IS NOT NULL;
