-- Dev flow no longer reads the runner, which retired with "Dev flow: the runner retires": the
-- items it read from the runner's pull requests go, and with them the bot whose pull requests
-- were read. How a project's reads went stays in project_reads, which every read still records.
-- "What exists" in devflow/docs/devflow-architecture.md says when it went.
DROP TABLE waiting_items;

ALTER TABLE projects DROP COLUMN bot_login;
