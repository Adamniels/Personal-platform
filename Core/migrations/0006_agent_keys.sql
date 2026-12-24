-- Agent keys, in their final shape. See "Agent keys" in
-- docs/core-architecture.md. An agent holds a key of its own, pak_ and 32
-- random bytes, and exchanges it at POST /auth/agent-token for a five minute
-- access token carrying the key's level. The app role gets SELECT, INSERT and
-- UPDATE from 0001's default privileges, and no DELETE: taking a key away
-- marks its row, so a key taken away stays to show it was.
--
-- No defaults on ids or times: the core mints every UUIDv7 and passes its own
-- clock, so there is one source of each.

CREATE TABLE agent_keys (
    -- The akid claim of every token the key is exchanged for.
    id           uuid        PRIMARY KEY,
    account_id   uuid        NOT NULL REFERENCES accounts (id),
    -- What the owner called it, to tell his keys apart on the page.
    name         text        NOT NULL CHECK (name <> ''),
    -- A check rather than an enum, as accounts.status.
    level        text        NOT NULL CHECK (level IN ('read', 'change', 'everything')),
    -- SHA-256 of the key's 32 random bytes; keys are found by it.
    key_hash     bytea       NOT NULL UNIQUE CHECK (length(key_hash) = 32),
    created_at   timestamptz NOT NULL,
    -- Written on every exchange; null until the first.
    last_used_at timestamptz,
    -- When the owner took it away; null while it lives.
    revoked_at   timestamptz
);

-- The page lists an account's keys by this.
CREATE INDEX agent_keys_account_id ON agent_keys (account_id);
