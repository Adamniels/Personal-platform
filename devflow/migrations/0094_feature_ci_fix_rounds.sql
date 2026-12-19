-- A feature whose CI failed goes back to its developer: when CI failed for good on the head of a
-- feature's pull request that its latest review of the whole feature approves, and the failed jobs'
-- logs were read, 0092's ci_failures row, the feature gets a fix round, one of the project's
-- fix_rounds_feature, with those jobs in its brief, as 0093 gives a card one. The row the round
-- answers is recorded beside fix_review_id: set as the feature moves to fixing and copied onto the
-- fix's run, runs.fix_ci_failure_id from 0093, when it is handed out, so the brief carries the jobs,
-- the check of the replies knows the F labels and the re-review's earlier rounds list them. Null for
-- a round a review started and for the owner's comment. No key, as on cards. See "Fixing a feature"
-- in devflow/README.md and in devflow/docs/devflow-architecture.md.
ALTER TABLE features ADD COLUMN fix_ci_failure_id uuid;

-- The CI wait the round answers, as the feature's readiness worded it, such as "CI failed: ci-ok",
-- kept while the feature is fixing, so a fix that changed nothing has the feature wait for the owner
-- saying what failed and that the developer changed nothing.
ALTER TABLE features ADD COLUMN fix_ci_wait text;
