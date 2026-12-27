-- A copy of a feature runs: the worker of its try slot, built from the commit's own .devflow/, is
-- handed one job of kind try, starts the project and keeps it running until it is told to stop. How
-- it is handed out, run and ended is "Trying a feature" and "Jobs" in devflow/README.md.

-- Where the copy is opened, the origin people open, a scheme and a host with an optional port and no
-- path, given to the project as DEVFLOW_ORIGIN: set by its machine's address, the next card of "Try a
-- feature before it is merged", null until then, and its job is not handed out while it is null.
ALTER TABLE copies ADD COLUMN origin text CHECK (origin ~ '^https?://[^/\s?#@]+$' AND length(origin) <= 200);

-- The url its project answers at inside its container, from the commit's .devflow/project.json, set
-- when its run is handed out: its address once up is the origin with this url's path.
ALTER TABLE copies ADD COLUMN url text CHECK (url <> '' AND length(url) <= 255);

-- A copy's run is of its own kind, try, of no card, feature or setup: it names its copy, and the
-- commit it runs in from_commit, and pushes nothing. It ends ended, when it was told to stop,
-- failed, when the project did not start or stopped by itself, or lost, as every run whose worker
-- went quiet.
ALTER TABLE runs DROP CONSTRAINT runs_kind_check;
ALTER TABLE runs ADD CONSTRAINT runs_kind_check
    CHECK (kind IN ('build', 'review', 'fix', 'conflict', 'feature_review', 'feature_fix', 'read', 'check', 'setup', 'setup_review', 'recheck', 'trial', 'try'));
ALTER TABLE runs DROP CONSTRAINT runs_card_or_feature;
ALTER TABLE runs ADD CONSTRAINT runs_card_or_feature CHECK (
    CASE WHEN kind IN ('check', 'setup', 'setup_review', 'trial', 'try') THEN card_number IS NULL AND feature_number IS NULL
         ELSE (card_number IS NULL) <> (feature_number IS NULL) END);
ALTER TABLE runs DROP CONSTRAINT runs_result_check;
ALTER TABLE runs ADD CONSTRAINT runs_result_check CHECK (result IN ('succeeded', 'stopped', 'check_failed', 'failed_in_card',
                                                                    'failed_outside_card', 'report_invalid', 'lost',
                                                                    'stopped_by_owner', 'trying', 'ended', 'failed'));
ALTER TABLE runs ADD CONSTRAINT runs_ended_or_failed_is_a_copys CHECK (result NOT IN ('ended', 'failed') OR kind = 'try');
ALTER TABLE runs ADD COLUMN copy_id uuid;
ALTER TABLE runs ADD CONSTRAINT runs_copy_fk FOREIGN KEY (copy_id, project_id) REFERENCES copies (id, project_id) ON DELETE CASCADE;
ALTER TABLE runs ADD CONSTRAINT runs_try_names_its_copy CHECK ((kind = 'try') = (copy_id IS NOT NULL));
ALTER TABLE runs ADD CHECK (kind <> 'try' OR (from_commit IS NOT NULL AND head_commit IS NULL));

-- A copy's one run: a second is never made, so a copy whose run ended is not started again.
CREATE UNIQUE INDEX runs_one_per_copy ON runs (copy_id) WHERE copy_id IS NOT NULL;
