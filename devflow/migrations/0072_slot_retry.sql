-- "Try again" on a slot whose build or start failed: set by the owner's route, and answered once
-- by the machine's next sync as retry, which clears it in the same transaction, so the machine
-- program tries again at once what it would otherwise try only at the next version or base, or a
-- minute later. See "Replacing" under "The machine program" in devflow/README.md.
ALTER TABLE worker_slots
    ADD COLUMN retry boolean NOT NULL DEFAULT false;
