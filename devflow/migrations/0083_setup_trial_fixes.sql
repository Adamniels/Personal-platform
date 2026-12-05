-- A failed trial is a fix round of its setup: the fix answers the trial, whose check's exit code and
-- last 200 lines its brief quotes, as a card's fix answers the recheck that failed. How it is
-- counted and what a lost trial does is "Setting up a project" in devflow/README.md.

-- The trial the setup's next fix answers, beside fix_review_id and fix_comments; cleared once a fix
-- succeeded, or when a review or the owner's comment starts the next one.
ALTER TABLE setups ADD COLUMN fix_trial_id uuid;
ALTER TABLE setups ADD CONSTRAINT setups_fix_trial_fk FOREIGN KEY (fix_trial_id, project_id) REFERENCES recipe_trials (id, project_id);
