-- When a copy's feature branch has moved on: the commit its watch last recorded once it differed
-- from the copy's, and how many commits that commit is ahead of the copy's, as the code host
-- compares them, read on the project's minute so the feature's page, read every few seconds, asks
-- the code host nothing. The copy itself never moves: the page offers to start again with the
-- newer one. Both or neither. How it is shown is "Trying a feature" in devflow/README.md.
ALTER TABLE copies ADD COLUMN newer_commit text CHECK (newer_commit ~ '^([0-9a-f]{40}|[0-9a-f]{64})$');
ALTER TABLE copies ADD COLUMN newer_by int CHECK (newer_by >= 0);
ALTER TABLE copies ADD CONSTRAINT copies_newer_whole CHECK ((newer_commit IS NULL) = (newer_by IS NULL));
