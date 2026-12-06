-- Whose head a re-run of failed CI was: the card whose merge check ran it again, or the feature
-- whose readiness did, recorded as the row is inserted, so a card's page and a feature's page list
-- their own re-runs. A head alone does not say: a card's head may be Dev flow's bringing in of its
-- base, and a feature's a push by the owner, which no run left. See "A card's page" and "A
-- feature's page" in devflow/README.md.
ALTER TABLE ci_reruns ADD COLUMN card_number int CHECK (card_number > 0);
ALTER TABLE ci_reruns ADD COLUMN feature_number int CHECK (feature_number > 0);
-- Every row inserted from now on names exactly one; a row from before this migration whose head
-- none of the rules below finds names neither, and shows on no page.
ALTER TABLE ci_reruns ADD CONSTRAINT ci_reruns_card_or_feature CHECK (card_number IS NULL OR feature_number IS NULL);

-- The rows below are every user's, which the policies hide even from the owner while they are
-- forced; they are lifted for this transaction's own statements and forced again before it ends.
ALTER TABLE ci_reruns NO FORCE ROW LEVEL SECURITY;
ALTER TABLE runs NO FORCE ROW LEVEL SECURITY;
ALTER TABLE merges_made NO FORCE ROW LEVEL SECURITY;
ALTER TABLE pushes_made NO FORCE ROW LEVEL SECURITY;
ALTER TABLE features NO FORCE ROW LEVEL SECURITY;
ALTER TABLE branch_watches NO FORCE ROW LEVEL SECURITY;

-- A head a run of the project left is that run's card's or feature's.
UPDATE ci_reruns c
SET card_number = r.card_number, feature_number = r.feature_number
FROM (SELECT DISTINCT ON (project_id, head_commit) project_id, head_commit, card_number, feature_number
      FROM runs WHERE head_commit IS NOT NULL
      ORDER BY project_id, head_commit, started_at DESC, id DESC) r
WHERE r.project_id = c.project_id AND r.head_commit = c.head_commit;

-- A head on a feature's branch that Dev flow merged or pushed there, or its watch named last, is
-- the feature's.
UPDATE ci_reruns c
SET feature_number = f.number
FROM features f
WHERE c.card_number IS NULL AND c.feature_number IS NULL
  AND f.project_id = c.project_id AND f.branch IS NOT NULL
  AND (EXISTS (SELECT 1 FROM merges_made m WHERE m.project_id = f.project_id AND m.branch = f.branch AND m.commit = c.head_commit)
       OR EXISTS (SELECT 1 FROM pushes_made p WHERE p.project_id = f.project_id AND p.branch = f.branch AND p.commit = c.head_commit)
       OR EXISTS (SELECT 1 FROM branch_watches b WHERE b.project_id = f.project_id AND b.feature_id = f.id AND b.last_commit = c.head_commit));

-- A head that is Dev flow's bringing in of a card's base, on a branch a run of that card ran on, is
-- the card's.
UPDATE ci_reruns c
SET card_number = r.card_number
FROM merges_made m
JOIN LATERAL (SELECT card_number FROM runs WHERE runs.project_id = m.project_id AND runs.branch = m.branch AND runs.card_number IS NOT NULL
              ORDER BY started_at DESC, id DESC LIMIT 1) r ON true
WHERE c.card_number IS NULL AND c.feature_number IS NULL
  AND m.project_id = c.project_id AND m.commit = c.head_commit AND m.number IS NULL;

ALTER TABLE ci_reruns FORCE ROW LEVEL SECURITY;
ALTER TABLE runs FORCE ROW LEVEL SECURITY;
ALTER TABLE merges_made FORCE ROW LEVEL SECURITY;
ALTER TABLE pushes_made FORCE ROW LEVEL SECURITY;
ALTER TABLE features FORCE ROW LEVEL SECURITY;
ALTER TABLE branch_watches FORCE ROW LEVEL SECURITY;
