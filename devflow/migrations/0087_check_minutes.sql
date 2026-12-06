-- The longest a project's check may take: 5 to 120 whole minutes, 30 by default, which was the
-- fixed limit before, so every project there is keeps what it had. Every job carries it, and the
-- worker ends a check at it. How it is set is "Settings" under "Cards" in devflow/README.md, and
-- how the worker keeps to it "The worker" there.
ALTER TABLE project_settings
    ADD COLUMN check_minutes int NOT NULL DEFAULT 30 CHECK (check_minutes BETWEEN 5 AND 120);

-- A check, a trial and a recheck are handed out with the project's check minutes as their run's
-- minutes, which may now be as few as 5.
ALTER TABLE runs DROP CONSTRAINT runs_run_minutes_check;
ALTER TABLE runs ADD CONSTRAINT runs_run_minutes_check CHECK (run_minutes BETWEEN 5 AND 240);
