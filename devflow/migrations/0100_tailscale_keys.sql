-- The Tailscale key: the secret of an OAuth client the owner makes in Tailscale, tagged tag:try,
-- which a machine is given to join the Tailscale node beside a copy of a feature to his network, so
-- the copy has an address of its own. Given once under Connections on the Projects page, as
-- "Tailscale, for trying features". The secret itself is in the vault, secrets, under the purpose
-- tailscale-key, and nowhere else; this table says only that there is one and when it was given.
-- How it is set and handed to a machine is "The vault" and "Trying a feature" in devflow/README.md,
-- and what the tag's rule stops "Trying a feature" in devflow/docs/devflow-architecture.md.

-- One per user, as the API key is: one owner's network holds every copy of his.
CREATE TABLE tailscale_keys (
    user_id uuid PRIMARY KEY,
    -- The vault's id of the sealed secret, with user_id: always tailscale-key.
    secret_purpose text NOT NULL CHECK (secret_purpose = 'tailscale-key'),
    -- When the owner gave it.
    given_at timestamptz NOT NULL,
    FOREIGN KEY (user_id, secret_purpose) REFERENCES secrets (user_id, purpose) ON DELETE CASCADE
);

ALTER TABLE tailscale_keys ENABLE ROW LEVEL SECURITY;
ALTER TABLE tailscale_keys FORCE ROW LEVEL SECURITY;
CREATE POLICY tailscale_keys_user ON tailscale_keys
    USING (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('devflow.user_id', true), '')::uuid);
