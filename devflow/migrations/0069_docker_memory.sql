-- Docker's memory on a machine: its MemTotal in bytes, as the machine program last said in hello,
-- null before its first hello and whenever Docker was not running then, so it could not say. The
-- Machines tab sets it against the memory placed on the machine. See "Machines" in
-- devflow/README.md.

-- The check repeats the route's rule, in src/DevFlow/Machines/MachineEndpoints.cs, for a row
-- written around the route.
ALTER TABLE machines
    ADD COLUMN docker_memory_bytes bigint CHECK (docker_memory_bytes > 0);
