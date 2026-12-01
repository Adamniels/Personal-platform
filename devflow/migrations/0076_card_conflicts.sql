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
