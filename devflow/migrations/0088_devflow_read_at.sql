-- When the read of .devflow/ on the default branch that devflow_valid holds asked the code host,
-- written with it. A setup merged at or after then is newer than the read, so no new setup is
-- handed out on devflow_valid until the default branch is read again: between a setup's merge and
-- that read, .devflow/ is still recorded as it was before the merge. Null before a read recorded
-- it, which counts every merged setup as newer, so each project waits for one read after this
-- migration. See "Setting up a project" in devflow/README.md.
ALTER TABLE projects ADD COLUMN devflow_read_at timestamptz;
