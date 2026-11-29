-- Two more states a slot is reported in, as the machine program replaces a worker that is not
-- current, on another recipe, base image or memory than its slot's: rebuilding, while the image of
-- the new one builds and the old worker still runs, and replacing, while the old worker finishes
-- the run it holds before it is removed and started again. See "Replacing" under "The machine
-- program" in devflow/README.md.

-- The check repeats SlotStates in src/DevFlow.Protocol/MachineApi.cs, for a row written around
-- the route.
ALTER TABLE worker_slots
    DROP CONSTRAINT worker_slots_state_check,
    ADD CONSTRAINT worker_slots_state_check
        CHECK (state IN ('starting', 'building', 'rebuilding', 'replacing', 'running', 'waiting', 'failed'));
