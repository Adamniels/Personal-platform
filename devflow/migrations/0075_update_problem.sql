-- Why a machine's program could not update itself to Dev flow's release, as it last said in hello,
-- at most 500 characters, and null when it did not say, so a hello without it clears it. The
-- Machines tab shows it beside the program's version. See "Machines" and "Updating itself" under
-- "The machine program" in devflow/README.md.

-- The check repeats the route's rule, in src/DevFlow/Machines/MachineEndpoints.cs, for a row
-- written around the route.
ALTER TABLE machines
    ADD COLUMN update_problem text CHECK (btrim(update_problem) <> '' AND length(update_problem) <= 500);
