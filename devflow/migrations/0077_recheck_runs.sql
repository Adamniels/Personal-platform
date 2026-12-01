-- A card checked again once its base was brought in: after Dev flow brings a card's base into its
-- branch cleanly, a worker runs the project's check on the merge commit, without an agent, before
-- the card merges. A passed recheck makes the merge commit the card's checked head, and the
-- reviewer's approval of the commit the merge was made on carries over to it; a failed one gives
-- the card a fix round with the check's output. How is "Jobs" and "The merge check" in
-- devflow/README.md, and why "The conditions, and why each fails closed" in
-- devflow/docs/devflow-architecture.md.

-- The run kind recheck, a card's, never a feature's, which runs_card_or_feature already holds.
ALTER TABLE runs DROP CONSTRAINT runs_kind_check;
ALTER TABLE runs ADD CONSTRAINT runs_kind_check
    CHECK (kind IN ('build', 'review', 'fix', 'conflict', 'feature_review', 'feature_fix', 'read', 'check', 'setup', 'setup_review', 'recheck'));

-- A recheck names the commit it checks from the moment it is handed out, the merge commit, in
-- head_commit, as a review names the commit it reviews; it pushes nothing, so no result moves it.
ALTER TABLE runs ADD CONSTRAINT runs_recheck_names_its_commit CHECK (kind <> 'recheck' OR head_commit IS NOT NULL);

-- The recheck whose failed check started a card's fix round, by its run, beside fix_review_id,
-- 0018's: set as the card moves to fixing and copied onto the fix's run when it is handed out, so
-- the fix's brief carries the check's command, exit code and output. Null for a round a review
-- started, for the owner's comment, and for a run that is not a fix. No key, as fix_review_id has
-- none.
ALTER TABLE cards ADD COLUMN fix_recheck_id uuid;
ALTER TABLE runs ADD COLUMN fix_recheck_id uuid;
