-- What a copy of a feature shows of itself on the feature's page once it is up, kept when it is
-- asked for, so a page read every two seconds asks the code host nothing: which commit it is, by its
-- title and when it was committed, and the made up account its project's start creates, from the
-- commit's .devflow/project.json. How the page shows them is "A feature's page" in
-- devflow/README.md.

-- The first line of the commit's message and its committer's date, null when the code host did not
-- answer them; the page then names the commit by its id alone.
ALTER TABLE copies ADD COLUMN commit_title text CHECK (commit_title <> '' AND length(commit_title) <= 500);
ALTER TABLE copies ADD COLUMN commit_at timestamptz;

-- The login of .devflow/project.json at the commit, both or neither: made up data, written in the
-- repository, which the page shows with "Copy" so the owner signs in to the copy.
ALTER TABLE copies ADD COLUMN login_user text CHECK (login_user <> '' AND length(login_user) <= 200);
ALTER TABLE copies ADD COLUMN login_password text CHECK (login_password <> '' AND length(login_password) <= 200);
ALTER TABLE copies ADD CONSTRAINT copies_login_whole CHECK ((login_user IS NULL) = (login_password IS NULL));
