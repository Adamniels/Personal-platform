-- A project's issues: every open issue and every one closed in the last 14 days, labelled or not,
-- as each read of the project found them, so the board can show a Backlog and a Done that miss
-- nothing. A read replaces the project's rows in the transaction that stores its cards. See "Cards"
-- under "What waits" in devflow/README.md.
CREATE TABLE project_issues (
    project_id uuid NOT NULL,
    user_id uuid NOT NULL,
    number int NOT NULL CHECK (number > 0),
    -- The issue's title and address as read; data, shown as text.
    title text NOT NULL,
    web_url text NOT NULL,
    open boolean NOT NULL,
    closed_at timestamptz,
    -- The number of the issue it is a sub-issue of, null when it is none's.
    parent_number int CHECK (parent_number > 0),
    -- How many sub-issues it has, open or closed.
    sub_issues int NOT NULL CHECK (sub_issues >= 0),
    labels text[] NOT NULL,
    assignees text[] NOT NULL,
    -- The numbers of the open issues of this repository it is blocked by, read only for an open
    -- issue carrying the project's owner_task_label; empty for every other.
    waits_for int[] NOT NULL DEFAULT '{}',
    read_at timestamptz NOT NULL,
    PRIMARY KEY (project_id, number),
    CHECK (open = (closed_at IS NULL)),
    CHECK (open OR waits_for = '{}'),
    -- Follows the project, as cards do.
    FOREIGN KEY (project_id, user_id) REFERENCES projects (id, user_id) ON DELETE CASCADE ON UPDATE CASCADE
);

ALTER TABLE project_issues ENABLE ROW LEVEL SECURITY;
ALTER TABLE project_issues FORCE ROW LEVEL SECURITY;
CREATE POLICY project_issues_user ON project_issues
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);
