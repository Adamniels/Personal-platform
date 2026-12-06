-- Failed CI run again once: when CI fails on the head of a card's pull request or a feature's, Dev
-- flow runs the failed GitHub Actions workflow runs again, once per head, and records it here, so a
-- head is never run again twice and its outcome is kept. The row is inserted, in its own
-- transaction, before anything is posted, and only the caller whose insert made it posts. See
-- "Failed CI is run again once" in devflow/README.md, and "The merge check" in
-- devflow/docs/devflow-architecture.md for why once and per head.
CREATE TABLE ci_reruns (
    id uuid PRIMARY KEY,
    project_id uuid NOT NULL,
    user_id uuid NOT NULL,
    -- The head CI failed on, a full commit id.
    head_commit text NOT NULL CHECK (head_commit ~ '^([0-9a-f]{40}|[0-9a-f]{64})$'),
    -- The workflow runs run again, by their id on GitHub.
    run_ids bigint[] NOT NULL CHECK (cardinality(run_ids) > 0),
    -- The names of the checks and statuses that had failed, as the merge check read them.
    checks text[] NOT NULL CHECK (cardinality(checks) > 0),
    requested_at timestamptz NOT NULL,
    -- running until CI on the head is next decided final: passed, or failed again; not_run at once
    -- when GitHub refused a re-run or did not answer it.
    outcome text NOT NULL DEFAULT 'running' CHECK (outcome IN ('running', 'passed', 'failed', 'not_run')),
    decided_at timestamptz,
    CHECK ((outcome = 'running') = (decided_at IS NULL)),
    -- Once per head.
    UNIQUE (project_id, head_commit),
    -- Follows the project, as cards do.
    FOREIGN KEY (project_id, user_id) REFERENCES projects (id, user_id) ON DELETE CASCADE ON UPDATE CASCADE
);

ALTER TABLE ci_reruns ENABLE ROW LEVEL SECURITY;
ALTER TABLE ci_reruns FORCE ROW LEVEL SECURITY;
CREATE POLICY ci_reruns_user ON ci_reruns
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);

-- Whether a project runs its failed CI again: on for a new project and for every project there is,
-- by the default, outside every preset, as agents_change_ci is. Showing and saving it is a later
-- slice.
ALTER TABLE project_settings ADD COLUMN rerun_failed_ci boolean NOT NULL DEFAULT true;
