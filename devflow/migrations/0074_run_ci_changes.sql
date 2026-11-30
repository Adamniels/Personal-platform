-- Whether a run may push changes to its project's .github/workflows/, decided once when its job is
-- handed out, from "Agents may change CI" and whether GitHub has granted the app Workflows, and kept
-- for the run: allowed for both, not_granted for the setting on without the grant, off otherwise.
-- The push key route gives a run recorded allowed a key that may change workflows, and every other
-- run one that may not, by this record and never by the setting as it is now. Off for every run
-- handed out before it, as they were. See "Jobs" in devflow/README.md and "The program's own
-- writes" in devflow/docs/devflow-architecture.md.
ALTER TABLE runs ADD COLUMN ci_changes text NOT NULL DEFAULT 'off'
    CHECK (ci_changes IN ('allowed', 'not_granted', 'off'));
