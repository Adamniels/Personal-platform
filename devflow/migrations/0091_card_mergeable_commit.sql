-- A card is merged only on the commit that passed: the merge check decides CI before what is the
-- owner's to judge, and keeps the head on which everything that must have passed held. Merge is
-- offered, on "Waiting for you", on the board and by the merge route, only on that commit. How it is
-- done is "The merge check" in devflow/README.md, and why it is built so "The merge check" in
-- devflow/docs/devflow-architecture.md.

-- The pull request's head on which the merge check last read the rows up to its head holding its
-- base's tip and CI as held, whatever a later row said; null when they did not, or no check has read
-- them since the card came to wait. Checked as features.ci_passed_commit is.
ALTER TABLE cards ADD COLUMN mergeable_commit text CHECK (mergeable_commit ~ '^([0-9a-f]{40}|[0-9a-f]{64})$');

-- The head a card waits on because CI failed, did not report or ran nothing on it, with that
-- reason as MergeCheck.Ci answered it, null otherwise. CI on it is read again each minute, and once
-- it runs, has passed or answers otherwise, the card is due for the merge check again.
ALTER TABLE cards ADD COLUMN ci_wait_commit text CHECK (ci_wait_commit ~ '^([0-9a-f]{40}|[0-9a-f]{64})$');
ALTER TABLE cards ADD COLUMN ci_wait text;
ALTER TABLE cards ADD CONSTRAINT cards_ci_wait_check CHECK ((ci_wait_commit IS NULL) = (ci_wait IS NULL));

-- Both are a waiting card's alone: a card that leaves waiting_for_owner, or whose pull request
-- changes, keeps neither, whichever path moved it.
CREATE FUNCTION clear_card_merge_facts() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = public, pg_temp
AS $$
BEGIN
    IF NEW.state <> 'waiting_for_owner' OR NEW.pull_request_number IS DISTINCT FROM OLD.pull_request_number THEN
        NEW.mergeable_commit := NULL;
        NEW.ci_wait_commit := NULL;
        NEW.ci_wait := NULL;
    END IF;
    RETURN NEW;
END;
$$;

REVOKE ALL ON FUNCTION clear_card_merge_facts() FROM PUBLIC;

CREATE TRIGGER cards_merge_facts
    BEFORE UPDATE ON cards
    FOR EACH ROW EXECUTE FUNCTION clear_card_merge_facts();

-- Every card waiting with its pull request is checked again, so none is left without its Merge:
-- all but those whose conflict is an agent's, those with a run under way, and those whose branch is
-- at a clean bring in of Dev flow's that no recheck has passed yet, which their recheck makes due.
-- The rows are every user's, which the policies hide even from the owner while they are forced;
-- they are lifted for this transaction's own statement and forced again before it ends.
ALTER TABLE cards NO FORCE ROW LEVEL SECURITY;
ALTER TABLE runs NO FORCE ROW LEVEL SECURITY;
ALTER TABLE merges_made NO FORCE ROW LEVEL SECURITY;

UPDATE cards SET merge_check_due = true
WHERE state = 'waiting_for_owner' AND pull_request_number IS NOT NULL AND resolving_at IS NULL
  AND NOT EXISTS (SELECT 1 FROM runs u WHERE u.project_id = cards.project_id AND u.card_number = cards.number AND u.finished_at IS NULL)
  AND NOT EXISTS (
      SELECT 1 FROM merges_made m
      JOIN LATERAL (SELECT b.branch, b.finished_at FROM runs b
                    WHERE b.project_id = cards.project_id AND b.card_number = cards.number
                      AND b.kind IN ('build', 'fix', 'conflict') AND b.head_commit IS NOT NULL
                    ORDER BY b.started_at DESC, b.id DESC LIMIT 1) r ON true
      WHERE m.project_id = cards.project_id AND m.number IS NULL AND m.parent_commit IS NOT NULL
        AND m.branch = r.branch AND m.merged_at >= r.finished_at
        AND m.commit IS DISTINCT FROM (SELECT h.head_commit FROM runs h
                                       WHERE h.project_id = cards.project_id AND h.card_number = cards.number
                                         AND h.kind IN ('build', 'fix', 'conflict', 'recheck') AND h.result = 'succeeded'
                                       ORDER BY h.started_at DESC, h.id DESC LIMIT 1));

ALTER TABLE cards FORCE ROW LEVEL SECURITY;
ALTER TABLE runs FORCE ROW LEVEL SECURITY;
ALTER TABLE merges_made FORCE ROW LEVEL SECURITY;
