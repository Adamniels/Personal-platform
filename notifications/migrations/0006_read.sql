-- When the owner read a notification: when he opened the list that showed it,
-- or opened the notification itself, on a device or in the list. Null while it
-- is new. Set once and never moved: reading it again keeps the first time. See
-- "The list" in notifications/README.md.
ALTER TABLE notifications ADD COLUMN read_at timestamptz NULL
    CHECK (read_at IS NULL OR state = 'sent');

-- The list, newest first, and the number of unread, for one user.
CREATE INDEX notifications_list ON notifications (user_id, settled_at DESC, id DESC) WHERE state = 'sent';
