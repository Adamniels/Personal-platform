-- A card whose CI failed goes back to its developer: when CI failed for good on an approved card's
-- head and the failed jobs' logs were read, 0092's ci_failures row, the card gets a fix round, one of
-- the project's fix_rounds_card, with those jobs in its brief. The row the round answers is recorded
-- beside fix_recheck_id, 0077's: set as the card moves to fixing and copied onto the fix's run when
-- it is handed out, so the brief carries the jobs, the check of the replies knows the F labels and
-- the re-review's earlier rounds list them. Null for a round a review or a recheck started, for the
-- owner's comment, and for a run that is not a fix. No key, as fix_recheck_id has none. A fix that
-- answered a row is what keeps that head's CI from being handed to an agent again. See "Fixing" and
-- "The merge check" in devflow/README.md and in devflow/docs/devflow-architecture.md.
ALTER TABLE cards ADD COLUMN fix_ci_failure_id uuid;
ALTER TABLE runs ADD COLUMN fix_ci_failure_id uuid;

-- The merge check asks whether a head's failure was already answered by a fix.
CREATE INDEX runs_fix_ci_failure_id ON runs (fix_ci_failure_id) WHERE fix_ci_failure_id IS NOT NULL;

-- The CI wait the round answers, as the merge check worded it, such as "CI failed: ci-ok", kept
-- beside fix_ci_failure_id while the card is fixing, since a card that leaves waiting_for_owner keeps
-- no ci_wait (0091's trigger). A fix that changed nothing has the card wait on CI at that head again
-- with it, read each minute, and merged only once CI has passed there.
ALTER TABLE cards ADD COLUMN fix_ci_wait text;
