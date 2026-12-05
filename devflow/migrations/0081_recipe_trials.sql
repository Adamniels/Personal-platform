-- Trying a recipe: a worker built from the .devflow/ of any commit, not only the default branch's,
-- that runs one check of that commit and is removed, so a recipe is tried before it is merged. How
-- a trial is asked for, built, handed its check and recorded is "Trying a recipe" in
-- devflow/README.md, and why a recipe is identified by its commit "Workers" in
-- devflow/docs/devflow-architecture.md.

-- A trial: (project, commit), one check of that commit on a worker built from that commit's
-- .devflow/. wanted while it waits, behind another trial of its project or for its machine;
-- building once its machine took its slot's key to build and start its worker; checking once its
-- worker was handed its check; then passed or failed by the check's exit code, failed too when its
-- image did not build, or lost when its check's run was lost or did not run. exit_code is the
-- check's, null for any other end; output the check's last 200 lines, the build's when it failed,
-- or why it was lost; worker the name its worker said hello with, once it was handed the check;
-- started_at when it began building, ended_at when it ended. asked_at says when it was asked for,
-- and asked, the order it was asked in, which two asked within one microsecond still have: the
-- oldest not ended is the one its project's trial slot is for.
CREATE TABLE recipe_trials (
    id uuid PRIMARY KEY,
    project_id uuid NOT NULL,
    user_id uuid NOT NULL,
    commit text NOT NULL CHECK (commit ~ '^([0-9a-f]{40}|[0-9a-f]{64})$'),
    state text NOT NULL CHECK (state IN ('wanted', 'building', 'checking', 'passed', 'failed', 'lost')),
    exit_code int,
    output text,
    worker text CHECK (worker <> '' AND length(worker) <= 255),
    asked_at timestamptz NOT NULL,
    asked bigint GENERATED ALWAYS AS IDENTITY,
    started_at timestamptz,
    ended_at timestamptz,
    CHECK ((state IN ('passed', 'failed', 'lost')) = (ended_at IS NOT NULL)),
    CHECK (state <> 'passed' OR exit_code = 0),
    CHECK (exit_code IS NULL OR state IN ('passed', 'failed')),
    CHECK (state <> 'checking' OR worker IS NOT NULL),
    CHECK (state NOT IN ('building', 'checking') OR started_at IS NOT NULL),
    UNIQUE (id, project_id),
    -- Follows the project, as its checks do.
    FOREIGN KEY (project_id, user_id) REFERENCES projects (id, user_id) ON DELETE CASCADE ON UPDATE CASCADE
);

-- One trial of a project under way at a time, whatever the code does: a second waits, wanted.
CREATE UNIQUE INDEX recipe_trials_one_under_way ON recipe_trials (project_id) WHERE state IN ('building', 'checking');

-- The trials of a project not ended, oldest first, which its trial slot reads.
CREATE INDEX recipe_trials_waiting ON recipe_trials (project_id, asked) WHERE ended_at IS NULL;

ALTER TABLE recipe_trials ENABLE ROW LEVEL SECURITY;
ALTER TABLE recipe_trials FORCE ROW LEVEL SECURITY;
CREATE POLICY recipe_trials_user ON recipe_trials
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);

-- A trial's worker runs in a slot of its own kind, trial, number 1, on its project's setup machine.
ALTER TABLE worker_slots DROP CONSTRAINT worker_slots_kind_check;
ALTER TABLE worker_slots ADD CONSTRAINT worker_slots_kind_check CHECK (kind IN ('worker', 'setup', 'trial'));

-- A trial's check is a run of its own kind, trial, of no card, feature or setup: it names its trial,
-- and the commit it checks in from_commit, and pushes nothing.
ALTER TABLE runs DROP CONSTRAINT runs_kind_check;
ALTER TABLE runs ADD CONSTRAINT runs_kind_check
    CHECK (kind IN ('build', 'review', 'fix', 'conflict', 'feature_review', 'feature_fix', 'read', 'check', 'setup', 'setup_review', 'recheck', 'trial'));
ALTER TABLE runs DROP CONSTRAINT runs_card_or_feature;
ALTER TABLE runs ADD CONSTRAINT runs_card_or_feature CHECK (
    CASE WHEN kind IN ('check', 'setup', 'setup_review', 'trial') THEN card_number IS NULL AND feature_number IS NULL
         ELSE (card_number IS NULL) <> (feature_number IS NULL) END);
ALTER TABLE runs ADD COLUMN trial_id uuid;
ALTER TABLE runs ADD CONSTRAINT runs_trial_fk FOREIGN KEY (trial_id, project_id) REFERENCES recipe_trials (id, project_id) ON DELETE CASCADE;
ALTER TABLE runs ADD CONSTRAINT runs_trial_names_its_trial CHECK ((kind = 'trial') = (trial_id IS NOT NULL));
ALTER TABLE runs ADD CHECK (kind <> 'trial' OR (from_commit IS NOT NULL AND head_commit IS NULL));

-- A trial's one check: a second run of it is never made.
CREATE UNIQUE INDEX runs_one_per_trial ON runs (trial_id) WHERE trial_id IS NOT NULL;
