-- The devices notifications are sent to: one browser's Web Push subscription
-- each, made when the owner turns notifications on on it. See "Devices" in
-- notifications/README.md.
--
-- Scoped to a user as every table is: user_id, row level security enabled
-- and forced, and the door's one policy. No id has a default: the service
-- mints every one, a UUIDv7, and passes every time in, from its clock.
CREATE TABLE devices (
    user_id uuid NOT NULL,
    id uuid PRIMARY KEY,
    -- Made from the browser and the system, such as "iPhone" or "Chrome on
    -- Mac", when it was turned on; it cannot be changed yet.
    name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 100),
    -- The push service's address for this subscription, RFC 8030. Only an
    -- https address on an allowed push service's host is accepted, which the
    -- service checks before storing it and again before sending.
    endpoint text NOT NULL CHECK (char_length(endpoint) BETWEEN 1 AND 2000 AND left(endpoint, 8) = 'https://'),
    -- The browser's P-256 public key and auth secret, base64url, RFC 8291,
    -- which a message is encrypted to.
    p256dh text NOT NULL CHECK (p256dh ~ '^[A-Za-z0-9_-]{87}$'),
    auth text NOT NULL CHECK (auth ~ '^[A-Za-z0-9_-]{22}$'),
    added_at timestamptz NOT NULL,
    last_sent_at timestamptz NULL,
    -- When its push service said the subscription is gone; null while it
    -- receives notifications. Turning it on again on that device clears it.
    off_at timestamptz NULL
);

-- One endpoint is one device: turning it on again finds this row.
CREATE UNIQUE INDEX devices_endpoint ON devices (user_id, endpoint);

ALTER TABLE devices ENABLE ROW LEVEL SECURITY;
ALTER TABLE devices FORCE ROW LEVEL SECURITY;
CREATE POLICY devices_user ON devices
    USING (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid);
