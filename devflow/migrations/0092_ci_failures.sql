-- Why CI failed for good on a head: when CI failed on the head of a card's pull request or a
-- feature's and is not run again, whatever the reason, Dev flow reads the logs of the GitHub
-- Actions jobs that failed and keeps here the lines that show what failed, one row per head, named
-- as ci_reruns names it. A log is a project's data: it is scrubbed of the project's values before it
-- is stored. See "Failed CI is run again once" in devflow/README.md and "The merge check" in
-- devflow/docs/devflow-architecture.md.
CREATE TABLE ci_failures (
    id uuid PRIMARY KEY,
    project_id uuid NOT NULL,
    user_id uuid NOT NULL,
    -- The head CI failed on, a full commit id.
    head_commit text NOT NULL CHECK (head_commit ~ '^([0-9a-f]{40}|[0-9a-f]{64})$'),
    -- Whose head it is: the card's whose merge check read it, or the feature's whose readiness did.
    card_number int CHECK (card_number > 0),
    feature_number int CHECK (feature_number > 0),
    CHECK ((card_number IS NULL) <> (feature_number IS NULL)),
    -- reading while a log could not be read, tried again each minute; read once the jobs are kept,
    -- and unread when ten minutes passed without, each final.
    state text NOT NULL CHECK (state IN ('reading', 'read', 'unread')),
    -- Each job that failed, recognised lines first: {"name", "address", "recognised", "lines"},
    -- the lines that show what failed, or the log's last lines when none is recognised. Written
    -- once, when it is read.
    jobs jsonb NOT NULL DEFAULT '[]' CHECK (jsonb_typeof(jobs) = 'array'),
    first_tried_at timestamptz NOT NULL,
    decided_at timestamptz,
    CHECK ((state = 'reading') = (decided_at IS NULL)),
    CHECK (state = 'read' OR jobs = '[]'),
    -- Once per head.
    UNIQUE (project_id, head_commit),
    -- Follows the project, as cards do.
    FOREIGN KEY (project_id, user_id) REFERENCES projects (id, user_id) ON DELETE CASCADE ON UPDATE CASCADE
);

ALTER TABLE ci_failures ENABLE ROW LEVEL SECURITY;
ALTER TABLE ci_failures FORCE ROW LEVEL SECURITY;
CREATE POLICY ci_failures_user ON ci_failures
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);
