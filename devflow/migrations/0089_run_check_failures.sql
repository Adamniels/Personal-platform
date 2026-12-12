-- The lines of a failed check's whole output that show what failed, which its worker found and
-- sent with the check's last lines: each place with some lines around it, at most a fixed size,
-- and how many places were left out. Empty when nothing in the output was recognised as a failure,
-- null for a check that passed or did not run and for every run before this migration. The next
-- try of a card or a setup is told them under "The earlier try", and the card's page shows them
-- above the check's output. See "The worker" and "The brief" in devflow/README.md.
ALTER TABLE runs ADD COLUMN check_failures text;
