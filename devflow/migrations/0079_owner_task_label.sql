-- The owner's steps: an issue carrying owner_task_label is a step only the owner can do, never
-- built or handed out, stored in the cards' new state owner_step. It counts whoever put it on, as
-- the hold label does, since it only withholds work. See "Cards" in devflow/README.md and in
-- devflow/docs/devflow-architecture.md.

-- The fifth label, held to the rules of the other four, a different name from each whatever the
-- case. Outside every preset.
ALTER TABLE project_settings
    ADD COLUMN owner_task_label text NOT NULL DEFAULT 'owner-task' CHECK (owner_task_label <> '' AND length(owner_task_label) <= 50);

-- A project that already named one of its labels owner-task keeps it, and its owner step label gets
-- a name of its own, so the rule below holds for every row.
UPDATE project_settings SET owner_task_label = 'owner-task-1'
WHERE lower(owner_task_label) IN (lower(pickup_label), lower(hold_label), lower(attention_label), lower(review_label));

ALTER TABLE project_settings ADD CONSTRAINT project_settings_owner_task_label_differs
    CHECK (lower(owner_task_label) <> lower(pickup_label)
        AND lower(owner_task_label) <> lower(hold_label)
        AND lower(owner_task_label) <> lower(attention_label)
        AND lower(owner_task_label) <> lower(review_label));

-- A card carrying it is the owner's step: never queued, read or handed out.
ALTER TABLE cards DROP CONSTRAINT cards_state_check;
ALTER TABLE cards ADD CONSTRAINT cards_state_check
    CHECK (state IN ('queued', 'reading', 'needs_answers', 'building', 'checking', 'reviewing', 'fixing', 'waiting_for_owner',
                     'done', 'stopped', 'refused', 'held', 'ignored', 'owner_step'));
