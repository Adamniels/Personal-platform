-- A conflict job reads the app's Workflows grant when it is handed out and records base_only with
-- it: its merge may carry what the base changed in .github/workflows/, and nothing beyond, which the
-- worker's root compares before the push. The push key route gives such a run a key that may write
-- workflows, as it does one recorded allowed. Without the grant a conflict is recorded not_granted.
-- See "Jobs" and "A conflict" in devflow/README.md.
ALTER TABLE runs DROP CONSTRAINT runs_ci_changes_check;
ALTER TABLE runs ADD CONSTRAINT runs_ci_changes_check
    CHECK (ci_changes IN ('allowed', 'not_granted', 'off', 'base_only'));
