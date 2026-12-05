-- The setup run tried before review: once what a setup pushed is valid, a trial of its head runs
-- the project's check on a worker built from that commit's .devflow/, and only a head whose trial
-- passed opens its pull request or goes to review. How it is asked for and what each end of it does
-- is "Setting up a project" in devflow/README.md, and why "Setting up a project" in
-- devflow/docs/devflow-architecture.md.

-- trying: its run succeeded and what it pushed is valid, and the trial of its head is under way.
ALTER TABLE setups DROP CONSTRAINT setups_state_check;
ALTER TABLE setups ADD CONSTRAINT setups_state_check
    CHECK (state IN ('queued', 'trying', 'checking', 'reviewing', 'fixing', 'waiting_for_owner', 'stopped', 'done'));

-- The setup's newest trial, kept once it ended so its step shows how it went; a setup trying names
-- the trial it waits for. Gone with its project, as the setup is.
ALTER TABLE setups ADD COLUMN trial_id uuid;
ALTER TABLE setups ADD CONSTRAINT setups_trial_fk FOREIGN KEY (trial_id, project_id) REFERENCES recipe_trials (id, project_id);
ALTER TABLE setups ADD CONSTRAINT setups_trying_names_its_trial CHECK (state <> 'trying' OR trial_id IS NOT NULL);
