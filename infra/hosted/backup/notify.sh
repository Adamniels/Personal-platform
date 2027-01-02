# Telling the owner: a failed attempt at once, and after every attempt the warning that none was
# made, due 26 hours after it began, which the next attempt replaces. Sourced by main.sh after
# lib.sh and load_settings, never run. See "Backups" in infra/hosted/README.md, and "How a feature
# sends a notification" in notifications/README.md.
#
# Nothing here changes an attempt's result: each function returns 0 whatever the service answers,
# and a request that fails is one line in the log.

# How long the warning waits: the 26 hours of "The backup line on the front page" in
# Core/docs/core-architecture.md, after which that line turns amber too.
MISSING_AFTER_SECONDS=$((26 * 3600))
GROUPS_SAID=""

# notifications_on: whether both settings are there; load_settings has made sure it is both or
# neither.
notifications_on() { [ -n "$BACKUP_NOTIFICATIONS_KEY" ]; }

# tell <what> <method> <route> <json>: one request to the service, at most two tries of five
# seconds each. The key reaches curl as a config file on a file descriptor, written by printf, a
# bash builtin, so it is never in an argument list; the JSON holds no key. curl's own message is
# left out, so a failure is the one line below.
tell() {
  local what="$1" method="$2" route="$3" json="$4" code
  curl --fail --silent --output /dev/null --max-time 5 --retry 1 --retry-delay 1 --retry-connrefused \
    --config <(printf 'header = "Authorization: Bearer %s"\n' "$BACKUP_NOTIFICATIONS_KEY") \
    --header 'Content-Type: application/json' \
    --request "$method" --data "$json" \
    "${BACKUP_NOTIFICATIONS_URL%/}$route"
  code=$?
  if [ "$code" -ne 0 ]; then
    echo "backup: the notification service did not take $what, curl exited $code; the backup is not affected" >&2
    return 1
  fi
}

# say_groups: the source's one group, the whole list, safe to send again.
say_groups() {
  tell "the groups" PUT /notifications/api/source/groups \
    '{"name": "Platform", "groups": [{"key": "backup", "name": "Backups", "description": "When a backup failed or is missing", "on_by_default": true}]}' &&
    GROUPS_SAID=1
}

# notify_start: as the job starts, the groups, or the one line saying nothing is sent.
notify_start() {
  if ! notifications_on; then
    echo "backup: BACKUP_NOTIFICATIONS_URL and BACKUP_NOTIFICATIONS_KEY are not set, so no notification is sent"
    return 0
  fi
  say_groups || true
}

# notify_attempt <attempt time> <ok|dump|encrypt|upload>: after the status file is written, the
# failure when it failed, then the warning that none was made, in the slot `missing`. Each text is
# fixed, a step's fixed name or a time, so nothing in the JSON needs escaping.
notify_attempt() {
  local at="$1" outcome="$2" began due local_time
  notifications_on || return 0
  # Groups the service did not take as the job started, since it was not up yet, are said again
  # first, or it would refuse the notification's group.
  [ -n "$GROUPS_SAID" ] || say_groups || true
  began="$(date -u -d "$at" +%s)" || return 0
  due="$(date -u -d "@$((began + MISSING_AFTER_SECONDS))" +%Y-%m-%dT%H:%M:%SZ)"
  local_time="$(date -d "@$began" '+%Y-%m-%d %H:%M %Z')"
  if [ "$outcome" != ok ]; then
    tell "the failed backup" POST /notifications/api/source/notifications \
      "$(printf '{"id": "failed-%s", "group": "backup", "to": "everyone", "title": "Backup failed", "body": "It stopped at %s. The next one runs at %s.", "path": "/settings"}' \
        "$at" "$outcome" "$BACKUP_AT")" || true
  fi
  tell "the warning that none was made" POST /notifications/api/source/notifications \
    "$(printf '{"id": "missing-%s", "group": "backup", "to": "everyone", "slot": "missing", "send_at": "%s", "title": "No backup for 26 hours", "body": "The last attempt began %s. Is Docker running on the Mac mini?", "path": "/settings"}' \
      "$at" "$due" "$local_time")" || true
  return 0
}
