-- A notification's way to each device: one row a device, made when it is sent,
-- for each device of the user's that was on then. The loop takes a row with
-- FOR UPDATE SKIP LOCKED, so two loops never send one twice, and tries one
-- that failed again, after 1, 5, 15 and 60 minutes and then hourly until a day
-- has passed. See "Sending" in notifications/README.md.
--
-- Scoped to a user as every table is. Removed with its notification, which is
-- removed after 30 days, and with its device.
CREATE TABLE deliveries (
    user_id uuid NOT NULL,
    notification_id uuid NOT NULL REFERENCES notifications (id) ON DELETE CASCADE,
    device_id uuid NOT NULL REFERENCES devices (id) ON DELETE CASCADE,
    -- pending until a push service took it, sent, gone when its push service
    -- said the subscription is gone, or failed when it was given up.
    state text NOT NULL CHECK (state IN ('pending', 'sent', 'gone', 'failed')),
    -- How many times it was taken to be sent.
    attempts integer NOT NULL CHECK (attempts >= 0),
    created_at timestamptz NOT NULL,
    -- When it is next tried; a loop that takes it moves this two minutes on
    -- before sending, so another loop leaves it, and a loop that stopped
    -- half way has it tried again.
    next_at timestamptz NULL CHECK ((state = 'pending') = (next_at IS NOT NULL)),
    sent_at timestamptz NULL,
    -- Why the last try failed, from the push service's answer; never a key.
    last_error text NULL CHECK (char_length(last_error) <= 500),
    PRIMARY KEY (notification_id, device_id)
);

CREATE INDEX deliveries_due ON deliveries (user_id, next_at) WHERE state = 'pending';
CREATE INDEX deliveries_device ON deliveries (device_id);

ALTER TABLE deliveries ENABLE ROW LEVEL SECURITY;
ALTER TABLE deliveries FORCE ROW LEVEL SECURITY;
CREATE POLICY deliveries_user ON deliveries
    USING (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid)
    WITH CHECK (user_id = nullif(current_setting('notifications.user_id', true), '')::uuid);
