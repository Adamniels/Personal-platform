-- When a card landed, in its feature's branch or, on its own, in the default branch, and when a
-- feature merged into the default branch: set only as it lands or merges, so that nothing done to
-- the card or feature after, its issue opened and closed again, or its parent no longer found,
-- moves it, as each moves changed_at. Home's "Since yesterday" and its week count by it. A card
-- or feature done before this is taken as landed at its changed_at, the best record there is.
-- See GET /devflow/api/display under "What it serves" in devflow/README.md.
ALTER TABLE cards ADD COLUMN merged_at timestamptz;
ALTER TABLE features ADD COLUMN merged_at timestamptz;
UPDATE cards SET merged_at = changed_at WHERE state = 'done' AND pull_request_number IS NOT NULL;
UPDATE features SET merged_at = changed_at WHERE state = 'merged';
