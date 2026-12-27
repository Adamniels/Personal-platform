-- A decision is written as a question the owner can answer without having read the code, as the
-- report's decisions now carry it, `question`. A decision issue keeps the question its newest run
-- wrote, which heads the issue and the decision on "Waiting for you"; null for a decision recorded
-- before decisions had one, or whose report wrote none, where what was chosen heads it. The reports
-- themselves are not migrated. See "A decision is a question" in devflow/README.md.
ALTER TABLE decision_issues ADD COLUMN question text CHECK (question <> '');
