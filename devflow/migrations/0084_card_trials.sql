-- A card that changes .devflow/ is checked on its own recipe: its build, fix or recheck still runs on
-- the project's normal worker, but when the card's diff against its base touches .devflow/, the
-- worker's own check is set aside and a trial of the head runs the card's check instead. How it is
-- read and judged is "The worker" and "The merge check" in devflow/README.md.

-- trying: the run did its work and its head waits for the trial named in recipe_trial_id, whose
-- result then becomes the run's check and is judged as the worker's would have been.
ALTER TABLE runs DROP CONSTRAINT runs_result_check;
ALTER TABLE runs ADD CONSTRAINT runs_result_check CHECK (result IN ('succeeded', 'stopped', 'check_failed', 'failed_in_card',
                                                                    'failed_outside_card', 'report_invalid', 'lost',
                                                                    'stopped_by_owner', 'trying'));

-- The trial of the run's head that is its check, kept once it ended so the card's page and its pull
-- request say the check ran on the card's own recipe. Only a card's build, fix or recheck has one;
-- a trial's own run names its trial in trial_id.
ALTER TABLE runs ADD COLUMN recipe_trial_id uuid;
ALTER TABLE runs ADD CONSTRAINT runs_recipe_trial_fk FOREIGN KEY (recipe_trial_id, project_id) REFERENCES recipe_trials (id, project_id);
ALTER TABLE runs ADD CONSTRAINT runs_recipe_trial_of_a_card CHECK (recipe_trial_id IS NULL OR kind IN ('build', 'fix', 'recheck'));
ALTER TABLE runs ADD CONSTRAINT runs_trying_names_its_trial CHECK (result IS DISTINCT FROM 'trying' OR recipe_trial_id IS NOT NULL);

-- The runs of a project waiting for a trial, which every end of a trial reads.
CREATE INDEX runs_trying ON runs (project_id) WHERE result = 'trying';
