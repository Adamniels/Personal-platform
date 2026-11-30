-- Agents may change CI: whether the owner lets agents push changes to the project's
-- .github/workflows/, a choice of its own, outside every preset. Nothing reads it yet; the push key
-- and the worker that will are a later slice. The route that changes it is "Settings" in
-- devflow/README.md, and why it is outside every preset "Projects" in
-- devflow/docs/devflow-architecture.md.

-- Off for a new project, and for every project there is, by the default.
ALTER TABLE project_settings ADD COLUMN agents_change_ci boolean NOT NULL DEFAULT false;
