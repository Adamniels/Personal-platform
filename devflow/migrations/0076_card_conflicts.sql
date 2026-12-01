-- A card kept current with its base before it merges: a card whose review approved its head and
-- whose check passed, but whose head lacks its base's tip, has the base, the default branch or its
-- feature's branch, brought into its branch by Dev flow as the app, as a feature's end brings the
-- default branch in. How is "The merge check" in devflow/README.md, and why it is built so "The
-- conditions, and why each fails closed" in devflow/docs/devflow-architecture.md.

-- The base's tip, as its watch named it, that the merge check last found the card's head holding
-- or brought into its branch: a card waiting for the owner is read again only once its base's
-- watch names another, so one the setting holds is still brought up to date. Null before the check
-- found one, which reads it again.
ALTER TABLE cards ADD COLUMN base_checked_at text CHECK (base_checked_at ~ '^([0-9a-f]{40}|[0-9a-f]{64})$');

-- The base's tip at which bringing it in was refused, or its conflict was not resolved: not tried
-- again until the base's watch names another, as a feature's bring_in_failed_at, 0029's.
ALTER TABLE cards ADD COLUMN bring_in_failed_at text CHECK (bring_in_failed_at ~ '^([0-9a-f]{40}|[0-9a-f]{64})$');

-- The base's tip a card's branch conflicts with, set when bringing it in answered a conflict: an
-- agent on a worker of the project resolves it, in a conflict run for the card, and it is null
-- again once that run ends. The card waits for the owner meanwhile, not due for the merge check, as
-- the page shows a card whose CI runs. How the job is handed out and judged is "A conflict" under
-- "The end of a feature" in devflow/README.md.
ALTER TABLE cards ADD COLUMN resolving_at text CHECK (resolving_at ~ '^([0-9a-f]{40}|[0-9a-f]{64})$');

-- A conflict run is a feature's or a card's: 0030's check required a feature, and it names one of
-- the two now, as runs_card_or_feature already holds, with the commit it starts from and the base's
-- commit it brings in, default_commit, the default branch's for a feature and the card's base's,
-- the default branch or its feature's branch, for a card.
ALTER TABLE runs DROP CONSTRAINT runs_check3;
ALTER TABLE runs ADD CONSTRAINT runs_conflict_commits CHECK (kind <> 'conflict' OR (from_commit IS NOT NULL AND default_commit IS NOT NULL));
