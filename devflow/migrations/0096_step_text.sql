-- One of the owner's own steps says on its page what to do: the text of its issue, kept for a card
-- in owner_step alone, so a card's own text is never in it, written at each read and set to null
-- when the card is no longer a step. At most 20,000 characters, the first of a longer one. Beside
-- it the logins that wrote it, its author first and then each account that edited it, oldest edit
-- first, so the page shows it only while every one of them is still a trusted account of the
-- project, judged as a card's are when the page asks: the owner runs commands he reads there.
-- Both are null together. See "Your step" in devflow/README.md and "Text read from a code host is
-- data" in devflow/docs/devflow-architecture.md.
ALTER TABLE cards ADD COLUMN step_text text CHECK (char_length(step_text) <= 20000);
ALTER TABLE cards ADD COLUMN step_writers text[];
ALTER TABLE cards ADD CONSTRAINT cards_step_text_writers CHECK ((step_text IS NULL) = (step_writers IS NULL));
