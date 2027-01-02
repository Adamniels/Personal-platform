#!/usr/bin/env bash
# The backup job's acceptance tests, against a running throwaway copy: dumping, encrypting,
# uploading to the stand in bucket, the status file, local retention, restoring, the schedule, the
# backup role, and the notifications it sends. See "Backups" in infra/hosted/README.md.
#
# check.sh runs it once its project is up, with the backup service, the notification service and
# s3stub running:
#   HOSTED_PROJECT=<project> HOSTED_ENV_FILE=<its env file> bash infra/hosted/tests/backup.test.sh
# It refuses platform-hosted, the real copy, before running any docker command: it creates and
# drops databases and runs restores.
#
# It makes its own age key pair inside a container, keeps the private key in its temporary folder
# for the run, and removes it at exit. It creates the database probe and its roles, with a table
# under forced row level security, and restores each database it backs up under <name>_restored.
# It adds a recipient of its own to the notification service's database, so what the job sends to
# everyone is read back as that recipient's rows.
#
# Each case prints `ok <name>` or `FAIL <name>`, and the script exits non zero if any failed.
# Written for bash 3.2, the one macOS ships.
set -uo pipefail

project="${HOSTED_PROJECT:-}"
env_file="${HOSTED_ENV_FILE:-}"
if [ -z "$project" ] || [ -z "$env_file" ] || [ ! -f "$env_file" ]; then
  echo "backup.test.sh: set HOSTED_PROJECT and HOSTED_ENV_FILE, see check.sh" >&2
  exit 2
fi
if [ "$project" = platform-hosted ]; then
  echo "backup.test.sh: refusing to run as platform-hosted, the real copy's project" >&2
  exit 2
fi

here="$(cd "$(dirname "$0")" && pwd)"
hosted="$(cd "$here/.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
pass=0
fail=0

ok() { echo "ok   $1"; pass=$((pass + 1)); }
bad() { echo "FAIL $1"; [ -n "${2:-}" ] && printf '     %s\n' "$2"; fail=$((fail + 1)); }

compose() {
  docker compose -p "$project" --env-file "$env_file" \
    -f "$hosted/compose.yaml" -f "$hosted/front/compose.yaml" -f "$hosted/tests/compose.yaml" "$@"
}

# setting <name>: its value in the env file.
setting() { sed -n "s/^$1=//p" "$env_file" | tail -n 1; }

# sql <database>: the statements on stdin, as the superuser over the container's socket, unaligned.
sql() { compose exec -T postgres psql -U postgres -d "$1" -v ON_ERROR_STOP=1 -AtX -q; }

# as_role <role> <password> <database>: the statements on stdin as that role, over TCP, so its
# password and its CONNECT are what let it in.
as_role() {
  PGPASSWORD="$2" compose exec -T -e PGPASSWORD postgres \
    psql -h 127.0.0.1 -U "$1" -d "$3" -v ON_ERROR_STOP=1 -AtX -q
}

# in_backup <script>: bash in a one off container of the backup image, with the volumes. Its
# output is the script's alone: compose's own lines on stderr go to a log.
in_backup() { compose run --rm -T --no-deps --entrypoint bash backup -c "$1" 2>> "$tmp/compose.log"; }

# backup_now [<docker compose run option>...]: `backup now` with this run's recipient.
backup_now() {
  compose run --rm -T --no-deps -e "BACKUP_AGE_RECIPIENT=$recipient" "$@" backup now
}

# files: the dump files in the volume, one name per line, sorted.
files() { in_backup 'cd /backups && ls -1 -- *.dump.age 2>/dev/null | sort'; }

# new_files <before> <after>: the names in the second list and not the first.
new_files() { comm -13 <(printf '%s\n' "$1" | grep .) <(printf '%s\n' "$2" | grep .); }

status() { in_backup 'cat /status/backup.json'; }

# The recipient this script adds, so a notification to everyone has a row it can read.
listener=0000b4c0-0000-4000-8000-000000000827

# told: the backup job's notifications to the listener, one per line, oldest first, as
# source_id|state|slot|send_at in UTC|group|title|body|path.
told() {
  sql notifications << SQL
SELECT source_id, state, coalesce(slot, ''),
  to_char(send_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'), group_key, title, body, path
FROM notifications WHERE user_id = '$listener' AND source = 'backup'
ORDER BY accepted_at, source_id
SQL
}

# plus_26_hours <RFC 3339 time>: the same instant 26 hours later, as the job writes send_at.
plus_26_hours() {
  echo "SELECT to_char(('$1'::timestamptz + interval '26 hours') AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS\"Z\"')" |
    sql postgres
}

# local_time <RFC 3339 time>: that instant in the job's zone, as the warning's text says it, without
# the zone's abbreviation, which Postgres does not give for a named zone.
local_time() {
  echo "SELECT to_char('$1'::timestamptz AT TIME ZONE '$zone', 'YYYY-MM-DD HH24:MI')" | sql postgres
}

# warning_problems <attempt time> <the earlier attempt's time>: what is wrong with the warning
# after that attempt: the one waiting in the slot `missing` is the attempt's, due 26 hours after it
# began, with its fixed texts, and the earlier attempt's was replaced. Empty when it is right.
warning_problems() {
  local rows waiting line due
  rows="$(told 2>&1)"
  waiting="$(printf '%s\n' "$rows" | awk -F'|' '$2 == "waiting" && $3 == "missing"')"
  due="$(plus_26_hours "$1")"
  line="missing-$1|waiting|missing|$due|backup|No backup for 26 hours|The last attempt began $(local_time "$1") "
  if [ "$(printf '%s\n' "$waiting" | grep -c .)" != 1 ]; then
    echo "not one warning waits in the slot missing: $(printf '%s\n' "$waiting" | tr '\n' ';')"
  else
    case "$waiting" in
      "$line"*" Is Docker running on the Mac mini?|/settings") ;;
      *) echo "the warning waiting is '$waiting', expected one beginning '$line', due 26 hours after $1" ;;
    esac
  fi
  printf '%s\n' "$rows" | grep -q "^missing-$2|replaced|missing|" ||
    echo "the warning after $2 was not replaced: $(printf '%s\n' "$rows" | grep "^missing-$2|")"
}

# notifications_up: waits until the notification service answers its health path, at most 60
# seconds.
notifications_up() {
  local i
  for i in $(seq 1 30); do
    [ "$(in_backup 'curl -s -o /dev/null -w %{http_code} http://notifications:8086/notifications/api/health' 2>&1)" = 200 ] &&
      return 0
    sleep 2
  done
  return 1
}

# databases: what a backup must hold, asked of Postgres the way the job asks it.
databases() {
  echo "SELECT datname FROM pg_database WHERE NOT datistemplate AND datname <> 'postgres' ORDER BY 1" |
    sql postgres
}

# fingerprint <database>: everything a restore must bring back, as the superuser: the database's
# owner and grants; each schema's owner and grants; each relation's kind, owner, grants and row
# level security; each policy; and each table's row count and a hash of its rows in primary key
# order, or in the order of the row's text where it has no primary key.
fingerprint() {
  sql "$1" << SQL
SELECT 'database', pg_get_userbyid(d.datdba),
  (SELECT string_agg(format('%s %s %s', a.grantee::regrole, a.privilege_type, a.is_grantable), ', '
     ORDER BY a.grantee::regrole::text, a.privilege_type)
   FROM aclexplode(d.datacl) a)
FROM pg_database d WHERE d.datname = '$1';
SELECT 'schema', n.nspname, pg_get_userbyid(n.nspowner), coalesce(n.nspacl::text, '')
FROM pg_namespace n
WHERE n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_toast%'
  AND n.nspname NOT LIKE 'pg\_temp%'
ORDER BY 2;
SELECT 'relation', n.nspname, c.relname, c.relkind, pg_get_userbyid(c.relowner),
  coalesce(c.relacl::text, ''), c.relrowsecurity, c.relforcerowsecurity
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_toast%'
  AND c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f')
ORDER BY 2, 3;
SELECT 'policy', schemaname, tablename, policyname, permissive, roles::text, cmd,
  coalesce(qual, ''), coalesce(with_check, '')
FROM pg_policies ORDER BY 2, 3, 4;
SELECT format(
  'SELECT %L, count(*), md5(coalesce(string_agg(t::text, E''\\n'' ORDER BY %s), '''')) FROM %I.%I t',
  n.nspname || '.' || c.relname,
  coalesce(
    (SELECT string_agg(format('t.%I', a.attname), ', ' ORDER BY k.ord)
     FROM pg_index i
     CROSS JOIN unnest(i.indkey) WITH ORDINALITY k(attnum, ord)
     JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.attnum
     WHERE i.indrelid = c.oid AND i.indisprimary),
    't::text'),
  n.nspname, c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_toast%'
  AND c.relkind IN ('r', 'p')
ORDER BY n.nspname, c.relname
\gexec
SQL
}

# --- Setup: a key pair, the probe database, and the backup role run again. -----------------------

echo "-- setup"
# The private key comes out on stdout, the recipient is derived from it; neither leaves $tmp.
if ! in_backup 'age-keygen 2> /dev/null' > "$tmp/identity" ||
  ! recipient="$(in_backup 'age-keygen -y' < "$tmp/identity")" ||
  [ "${recipient#age1}" = "$recipient" ]; then
  echo "backup.test.sh: could not make an age key pair in the backup image" >&2
  exit 1
fi
db_password="$(setting BACKUP_DB_PASSWORD)"
s3_key="$(setting BACKUP_S3_KEY)"
super_password="$(setting POSTGRES_PASSWORD)"
probe_password="$(openssl rand -hex 16)"
bucket_prefix="/$(setting BACKUP_S3_BUCKET)/platform"

# probe: an owner, an app role that logs in, and a table under forced row level security holding
# rows of two users, made as the superuser, with the database's grants in the style of the init
# scripts. Dropped first, with every copy, so the script can run again on the same project.
{
  for database in $(echo "SELECT datname FROM pg_database WHERE datname LIKE '%\_restored'" | sql postgres); do
    echo "DROP DATABASE $database WITH (FORCE);"
  done
  cat << SQL
DROP DATABASE IF EXISTS probe WITH (FORCE);
DROP ROLE IF EXISTS probe_app;
DROP ROLE IF EXISTS probe_owner;
CREATE ROLE probe_owner;
CREATE ROLE probe_app LOGIN PASSWORD '$probe_password';
CREATE DATABASE probe OWNER probe_owner;
REVOKE ALL ON DATABASE probe FROM PUBLIC;
GRANT CONNECT ON DATABASE probe TO probe_app;
SQL
} | sql postgres > "$tmp/probe.log" 2>&1 &&
  sql probe << 'SQL' >> "$tmp/probe.log" 2>&1
CREATE TABLE scoped (id integer PRIMARY KEY, user_id integer NOT NULL, note text NOT NULL);
ALTER TABLE scoped OWNER TO probe_owner;
ALTER TABLE scoped ENABLE ROW LEVEL SECURITY;
ALTER TABLE scoped FORCE ROW LEVEL SECURITY;
CREATE POLICY per_user ON scoped USING (user_id = current_setting('app.user_id')::integer);
GRANT SELECT, INSERT ON scoped TO probe_app;
INSERT INTO scoped VALUES (1, 1, 'the first user''s row'), (2, 2, 'the second user''s row');
SQL
[ $? -eq 0 ] || { echo "backup.test.sh: could not create probe:" >&2; cat "$tmp/probe.log" >&2; exit 1; }

# A database made after the volume was: the role's script grants CONNECT on it when run again.
if ! compose exec -T postgres bash /docker-entrypoint-initdb.d/zz-backup-role.sh > "$tmp/role.log" 2>&1; then
  echo "backup.test.sh: backup-role.sh failed:" >&2
  cat "$tmp/role.log" >&2
  exit 1
fi

# The listener, as the service records an account that has used notifications, so each
# notification to everyone from here on has a row of its own. Run again, it is there already.
if ! echo "INSERT INTO recipients (user_id, first_seen_at) VALUES ('$listener', now()) ON CONFLICT DO NOTHING" |
  sql notifications > "$tmp/listener.log" 2>&1; then
  echo "backup.test.sh: could not add the listener to the notification service's recipients:" >&2
  cat "$tmp/listener.log" >&2
  exit 1
fi
notifications_key="$(setting NOTIFICATIONS_KEY_BACKUP)"
# The zone and the time the job runs with: as compose passes them, one exported here over the env
# file, and otherwise the job's defaults.
zone="${TZ:-$(setting TZ)}"
zone="${zone:-Europe/Stockholm}"
backup_at="${BACKUP_AT:-$(setting BACKUP_AT)}"
backup_at="${backup_at:-03:00}"

# --- the_backup_role_can_read_and_cannot_write ----------------------------------------------------

got="$(echo 'SELECT count(*) FROM scoped' | as_role platform_backup "$db_password" probe 2>&1)"
refused="$(echo "INSERT INTO scoped VALUES (3, 1, 'written by the backup role')" |
  as_role platform_backup "$db_password" probe 2>&1)"
code=$?
attributes="$(echo "SELECT rolbypassrls, rolsuper, rolcreatedb, rolcreaterole, pg_has_role('platform_backup', 'pg_read_all_data', 'MEMBER') FROM pg_roles WHERE rolname = 'platform_backup'" | sql postgres)"
if [ "$got" = 2 ] && [ "$code" -ne 0 ] && printf '%s' "$refused" | grep -q 'permission denied' &&
  [ "$attributes" = "t|f|f|f|t" ]; then
  ok the_backup_role_can_read_and_cannot_write
else
  bad the_backup_role_can_read_and_cannot_write "select: $got; insert exit $code: $refused; bypassrls|super|createdb|createrole|pg_read_all_data: $attributes"
fi

# --- a_missing_setting_stops_the_job_naming_it ----------------------------------------------------

before="$(files)"
told_before="$(told 2>&1 | cut -d"|" -f1)"
problems=""
for var in BACKUP_DB_PASSWORD BACKUP_AGE_RECIPIENT BACKUP_S3_ENDPOINT BACKUP_S3_REGION \
  BACKUP_S3_BUCKET BACKUP_S3_KEY_ID BACKUP_S3_KEY; do
  out="$(compose run --rm -T --no-deps -e "$var=" backup now 2>&1)"
  code=$?
  if [ "$code" -eq 0 ] || ! printf '%s' "$out" | grep -q "$var"; then
    problems="$problems $var unset: exit $code, $(printf '%s' "$out" | tail -n 1);"
  fi
done
# Malformed: a recipient that is not one, and the settings with a format; and the notification
# service's address or key without the other, which stops the job as a malformed one does.
for pair in "BACKUP_AGE_RECIPIENT=AGE-SECRET-KEY-1QQQQ" "BACKUP_AT=25:00" \
  "BACKUP_KEEP_LOCAL_DAYS=seven" "TZ=Europe/Nowhere" \
  "BACKUP_NOTIFICATIONS_KEY=" "BACKUP_NOTIFICATIONS_URL=" \
  "BACKUP_NOTIFICATIONS_KEY=ntf_0123" "BACKUP_NOTIFICATIONS_URL=notifications:8086"; do
  var="${pair%%=*}"
  out="$(compose run --rm -T --no-deps -e "$pair" backup now 2>&1)"
  code=$?
  if [ "$code" -eq 0 ] || ! printf '%s' "$out" | grep -q "$var"; then
    problems="$problems $pair: exit $code, $(printf '%s' "$out" | tail -n 1);"
  fi
done
after="$(files)"
[ "$(told 2>&1 | cut -d"|" -f1)" = "$told_before" ] || problems="$problems a run stopped by its settings sent a notification;"
if [ -z "$problems" ] && [ "$before" = "$after" ]; then
  ok a_missing_setting_stops_the_job_naming_it
else
  bad a_missing_setting_stops_the_job_naming_it "${problems:-} files before: $(echo $before), after: $(echo $after)"
fi

# --- The first backup, so the second replaces a status file that exists. -------------------------

# With the notification service up, timed, so the second can be compared with it.
first_began=$(date +%s)
first_out="$(backup_now 2>&1)"
first_code=$?
first_seconds=$(($(date +%s) - first_began))
first_inode="$(in_backup 'stat -c %i /status/backup.json' 2>&1)"
status > "$tmp/first.json" 2>&1

# --- The second backup, through shims recording the arguments of each program it runs. ----------

# Dev flow reads every project on its own, once a minute, so its tables would move on between this
# dump and the comparison with its restored copy below. It is stopped until the comparison is done,
# so nothing writes in between; the acceptance suite before has already run with it. The
# notification service is stopped with it, since the job tells it of each attempt after its dump and
# its loop moves what it holds on; so the second backup is also the one made without it.
compose stop devflow notifications > "$tmp/devflow-stop.log" 2>&1

mkdir -p "$tmp/shim"
for program in curl pg_dump psql age; do
  cat > "$tmp/shim/$program" << 'EOF'
#!/bin/bash
# Records its arguments, then runs the real program of the same name.
printf '%s %s\n' "${0##*/}" "$*" >> /tmp/argv.log
PATH="${PATH#/shim:}" exec "${0##*/}" "$@"
EOF
  chmod 755 "$tmp/shim/$program"
done
before="$(files)"
second_began=$(date +%s)
compose run --rm -T --no-deps -e "BACKUP_AGE_RECIPIENT=$recipient" \
  -v "$tmp/shim:/shim:ro" --entrypoint bash backup -c '
    PATH="/shim:$PATH" /usr/local/lib/backup/main.sh now > /tmp/out.log 2>&1
    code=$?
    cat /tmp/out.log > /backups/.test-out.log
    cat /tmp/argv.log > /backups/.test-argv.log 2> /dev/null
    exit $code' > /dev/null 2>&1
second_code=$?
second_seconds=$(($(date +%s) - second_began))
in_backup 'cat /backups/.test-out.log; rm -f /backups/.test-out.log' > "$tmp/second.out" 2>&1
in_backup 'cat /backups/.test-argv.log; rm -f /backups/.test-argv.log' > "$tmp/argv.log" 2>&1
after="$(files)"
run_files="$(new_files "$before" "$after")"
status > "$tmp/status.json" 2>&1
second_inode="$(in_backup 'stat -c %i /status/backup.json' 2>&1)"
status_leftovers="$(in_backup 'ls -A /status | grep -vx backup.json' 2>&1)"

# --- a_backup_dumps_every_database_encrypted ------------------------------------------------------

expected="$(databases)"
stamps="$(printf '%s\n' "$run_files" | grep . | sed 's/-.*//' | sort -u)"
names="$(printf '%s\n' "$run_files" | grep . | sed -E 's/^[0-9]{8}T[0-9]{6}Z-(.*)\.dump\.age$/\1/' | sort)"
heads="$(in_backup "cd /backups && for f in $(echo $run_files); do
  printf '%s %s %s\n' \"\$f\" \"\$(stat -c %s \"\$f\")\" \"\$(head -c 21 \"\$f\")\"
done" 2>&1)"
problems=""
[ "$first_code" -eq 0 ] || problems="$problems the first backup exited $first_code;"
[ "$second_code" -eq 0 ] || problems="$problems the second backup exited $second_code: $(tail -n 3 "$tmp/second.out" | tr '\n' ' ');"
[ "$(printf '%s\n' "$stamps" | grep -c .)" = 1 ] || problems="$problems not one time stamp: $(echo $stamps);"
[ "$names" = "$expected" ] || problems="$problems databases $(echo $names), expected $(echo $expected);"
while read -r name size head; do
  [ -z "$name" ] && continue
  [ "$size" -gt 0 ] 2> /dev/null || problems="$problems $name is empty;"
  case "$head" in
    PGDMP*) problems="$problems $name begins with PGDMP;" ;;
    age-encryption.org/v1) ;;
    *) problems="$problems $name begins with '$head';" ;;
  esac
done <<< "$heads"
if [ -z "$problems" ] && [ -n "$names" ]; then
  ok a_backup_dumps_every_database_encrypted
else
  bad a_backup_dumps_every_database_encrypted "$problems"
fi

# --- every_dump_reaches_the_bucket ---------------------------------------------------------------

local_sums="$(in_backup "cd /backups && sha256sum $(echo $run_files)" 2>&1 | awk '{ print $2, $1 }' | sort)"
bucket_sums="$(compose exec -T s3stub sh -c "cd /tmp/s3/objects$bucket_prefix && sha256sum $(echo $run_files)" 2>&1 |
  awk '{ print $2, $1 }' | sort)"
requests="$(compose exec -T s3stub cat /tmp/s3/requests.jsonl 2>&1)"
problems=""
[ -n "$local_sums" ] && [ "$local_sums" = "$bucket_sums" ] ||
  problems="$problems local: $(echo $local_sums); bucket: $(echo $bucket_sums);"
for name in $run_files; do
  line="$(printf '%s\n' "$requests" | jq -c --arg p "$bucket_prefix/$name" 'select(.path == $p and .status == 200)' 2> /dev/null | tail -n 1)"
  if [ -z "$line" ]; then
    problems="$problems no stored request for $name;"
  elif [ "$(printf '%s' "$line" | jq -r '"\(.auth_scheme) \(.md5_ok)"')" != "AWS4-HMAC-SHA256 true" ]; then
    problems="$problems $name: $line;"
  fi
done
# The stub itself refuses an unsigned request and a wrong Content-MD5, so the case above cannot
# pass by a stub that stores anything.
unsigned="$(in_backup 'printf x > /tmp/x; curl -s -o /dev/null -w %{http_code} -T /tmp/x -H "Content-MD5: LZRhbDqmK6NNDuvMwGdiOw==" http://s3stub:9000/b/unsigned' 2>&1)"
wrong_md5="$(in_backup 'printf x > /tmp/x; curl -s -o /dev/null -w %{http_code} -T /tmp/x -H "Authorization: AWS4-HMAC-SHA256 Credential=x" -H "Content-MD5: AAAAAAAAAAAAAAAAAAAAAA==" http://s3stub:9000/b/wrong' 2>&1)"
[ "$unsigned $wrong_md5" = "403 403" ] || problems="$problems the stub answered $unsigned unsigned and $wrong_md5 with a wrong Content-MD5;"
if [ -z "$problems" ]; then
  ok every_dump_reaches_the_bucket
else
  bad every_dump_reaches_the_bucket "$problems"
fi

# --- a_successful_backup_writes_the_status --------------------------------------------------------

rfc3339='^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$'
problems=""
if ! jq -e . "$tmp/status.json" > /dev/null 2>&1; then
  problems="not JSON: $(cat "$tmp/status.json")"
else
  attempt="$(jq -r .last_attempt_at "$tmp/status.json")"
  [ "$(jq -r .last_attempt_ok "$tmp/status.json")" = true ] || problems="$problems last_attempt_ok is not true;"
  [ "$(jq -r .last_success_at "$tmp/status.json")" = "$attempt" ] || problems="$problems last_success_at differs from last_attempt_at;"
  [ "$(jq -r .last_error "$tmp/status.json")" = null ] || problems="$problems last_error is not null;"
  printf '%s' "$attempt" | grep -Eq "$rfc3339" || problems="$problems last_attempt_at '$attempt' is not RFC 3339 in UTC;"
  # The attempt's time is the run's, the stamp in every file name.
  [ "$(printf '%s' "$attempt" | tr -d ':-')" = "$stamps" ] || problems="$problems last_attempt_at $attempt is not the run's stamp $stamps;"
fi
# Replaced in one step: a rename gives the file a new inode, and leaves no temporary file behind.
case "$first_inode" in '' | *[!0-9]*) problems="$problems no status file after the first backup: $first_inode;" ;; esac
[ "$first_inode" != "$second_inode" ] || problems="$problems the status file kept its inode $first_inode, so it was written in place;"
[ -z "$status_leftovers" ] || problems="$problems /status also holds: $(echo $status_leftovers);"
if [ -z "$problems" ]; then
  ok a_successful_backup_writes_the_status
else
  bad a_successful_backup_writes_the_status "$problems"
fi

# --- no_secret_is_printed_or_passed_on_a_command_line ---------------------------------------------

problems=""
for secret_name in BACKUP_S3_KEY BACKUP_DB_PASSWORD; do
  secret="$s3_key"
  [ "$secret_name" = BACKUP_DB_PASSWORD ] && secret="$db_password"
  [ -n "$secret" ] || { problems="$problems $secret_name is empty in the env file;"; continue; }
  grep -qF -- "$secret" "$tmp/second.out" && problems="$problems the output holds $secret_name;"
  grep -qF -- "$secret" "$tmp/status.json" && problems="$problems the status file holds $secret_name;"
  grep -qF -- "$secret" "$tmp/argv.log" && problems="$problems an argument list holds $secret_name;"
done
curl_lines="$(grep -c '^curl ' "$tmp/argv.log")"
config_lines="$(grep '^curl ' "$tmp/argv.log" | grep -cE -- '--config /dev/fd/[0-9]+')"
[ "$curl_lines" -gt 0 ] && [ "$curl_lines" = "$config_lines" ] ||
  problems="$problems of $curl_lines curl runs, $config_lines read --config from a file descriptor;"
grep -q '^pg_dump ' "$tmp/argv.log" || problems="$problems no pg_dump run was recorded;"
grep -E '^curl ' "$tmp/argv.log" | grep -qE -- '(^| )(-u|--user)( |$)' && problems="$problems curl was given --user;"
if [ -z "$problems" ]; then
  ok no_secret_is_printed_or_passed_on_a_command_line
else
  bad no_secret_is_printed_or_passed_on_a_command_line "$problems"
fi

# --- a_backup_succeeds_with_the_notification_service_stopped --------------------------------------

# The second backup, made with the service stopped, against the first, made with it up: the same
# exit code, the same status file but for its times, and at most 15 seconds longer. Each request
# that finds no service is one line in the log.
problems=""
[ "$first_code" -eq 0 ] || problems="$problems with the service up it exited $first_code;"
[ "$second_code" = "$first_code" ] || problems="$problems with it stopped it exited $second_code, with it up $first_code;"
shape='{ok: .last_attempt_ok, error: .last_error, success_is_attempt: (.last_success_at == .last_attempt_at)}'
up_shape="$(jq -c "$shape" "$tmp/first.json" 2>&1)"
down_shape="$(jq -c "$shape" "$tmp/status.json" 2>&1)"
[ "$up_shape" = '{"ok":true,"error":null,"success_is_attempt":true}' ] ||
  problems="$problems with the service up the status is $up_shape;"
[ "$down_shape" = "$up_shape" ] || problems="$problems with it stopped the status is $down_shape, with it up $up_shape;"
[ "$second_seconds" -le $((first_seconds + 15)) ] ||
  problems="$problems it took $second_seconds seconds with the service stopped and $first_seconds with it up;"
not_taken="$(grep -c '^backup: the notification service did not take ' "$tmp/second.out")"
[ "$not_taken" -ge 1 ] || problems="$problems the log does not say the service did not take it: $(tail -n 3 "$tmp/second.out" | tr '\n' ' ');"
if [ -z "$problems" ]; then
  ok a_backup_succeeds_with_the_notification_service_stopped
else
  bad a_backup_succeeds_with_the_notification_service_stopped "$problems"
fi

# --- the_key_is_in_no_argument_list_and_no_log ----------------------------------------------------

# Each curl the job ran to the service, recorded by the shim, read its key from a file descriptor;
# the key is in no argument list, in neither backup's output, in the status file, and in neither
# the service's log nor the scheduled job's.
problems=""
if [ -z "$notifications_key" ]; then
  problems="NOTIFICATIONS_KEY_BACKUP is empty in the env file;"
else
  told_lines="$(grep '^curl ' "$tmp/argv.log" | grep -F -- '/notifications/api/source/')"
  [ "$(printf '%s\n' "$told_lines" | grep -c .)" -ge 2 ] ||
    problems="$problems the job made $(printf '%s\n' "$told_lines" | grep -c .) requests to the service, not its groups and the warning;"
  [ "$(printf '%s\n' "$told_lines" | grep -c .)" = "$(printf '%s\n' "$told_lines" | grep -cE -- '--config /dev/fd/[0-9]+')" ] ||
    problems="$problems a request to the service did not read its key from a file descriptor;"
  grep -qF -- "$notifications_key" "$tmp/argv.log" && problems="$problems an argument list holds the key;"
  grep -qF -- "$notifications_key" "$tmp/second.out" && problems="$problems the second backup's output holds the key;"
  printf '%s' "$first_out" | grep -qF -- "$notifications_key" && problems="$problems the first backup's output holds the key;"
  grep -qF -- "$notifications_key" "$tmp/status.json" && problems="$problems the status file holds the key;"
  compose logs --no-color notifications backup > "$tmp/service-logs.log" 2>&1
  grep -qF -- "$notifications_key" "$tmp/service-logs.log" && problems="$problems a service's log holds the key;"
fi
if [ -z "$problems" ]; then
  ok the_key_is_in_no_argument_list_and_no_log
else
  bad the_key_is_in_no_argument_list_and_no_log "$problems"
fi

# --- Restoring each database the second backup holds under <name>_restored. ----------------------

restore() {
  POSTGRES_PASSWORD="$super_password" compose run --rm -T --no-deps -e POSTGRES_PASSWORD \
    backup restore "$@" < "$tmp/identity"
}

problems=""
for file in $run_files; do
  database="$(printf '%s' "$file" | sed -E 's/^[0-9]{8}T[0-9]{6}Z-(.*)\.dump\.age$/\1/')"
  if ! restore "$database" "$file" --as "${database}_restored" > "$tmp/restore-$database.log" 2>&1; then
    problems="$problems $database: restore exited non zero: $(tail -n 3 "$tmp/restore-$database.log" | tr '\n' ' ');"
    continue
  fi
  fingerprint "$database" > "$tmp/$database.original" 2>&1
  fingerprint "${database}_restored" > "$tmp/$database.restored" 2>&1
  if [ ! -s "$tmp/$database.original" ]; then
    problems="$problems $database: no fingerprint;"
  elif ! diff "$tmp/$database.original" "$tmp/$database.restored" > "$tmp/$database.diff"; then
    problems="$problems $database differs from its copy: $(head -n 6 "$tmp/$database.diff" | tr '\n' ' ');"
  fi
done
restored_problems="$problems"
compose start devflow notifications > "$tmp/devflow-start.log" 2>&1

# --- each_backup_moves_the_warning_that_none_was_made ---------------------------------------------

# A third backup, with the service up again: after the first and this one, both of which told it,
# the warning that none was made waits in the slot `missing`, due 26 hours after this one began,
# and the first's was replaced. The second's never reached the service.
first_at="$(jq -r .last_attempt_at "$tmp/first.json" 2> /dev/null)"
problems=""
notifications_up || problems="$problems the notification service did not answer again within 60 seconds;"
third_out="$(backup_now 2>&1)"
third_code=$?
third_at="$(status 2> /dev/null | jq -r .last_attempt_at 2> /dev/null)"
[ "$third_code" -eq 0 ] || problems="$problems the third backup exited $third_code: $(printf '%s' "$third_out" | tail -n 2 | tr '\n' ' ');"
[ -n "$third_at" ] && [ "$third_at" != "$first_at" ] || problems="$problems the third backup wrote no new attempt time;"
problems="$problems$(warning_problems "$third_at" "$first_at")"
if [ -z "$problems" ]; then
  ok each_backup_moves_the_warning_that_none_was_made
else
  bad each_backup_moves_the_warning_that_none_was_made "$problems"
fi

# --- a_table_under_forced_row_level_security_is_in_the_dump --------------------------------------

got="$(sql probe_restored 2>&1 << 'SQL'
SELECT string_agg(id || ':' || user_id, ',' ORDER BY id) FROM scoped
SQL
)"
if [ "$got" = "1:1,2:2" ]; then
  ok a_table_under_forced_row_level_security_is_in_the_dump
else
  bad a_table_under_forced_row_level_security_is_in_the_dump "probe_restored.scoped holds: $got"
fi

# --- a_restore_brings_back_exactly_what_was_dumped ------------------------------------------------

# The app role logs in to the copy, and sees its own user's rows through the policy, as before.
app_sees="$(printf '%s\n' 'BEGIN;' "SET LOCAL app.user_id = '2';" 'SELECT count(*) FROM scoped;' 'COMMIT;' |
  as_role probe_app "$probe_password" probe_restored 2>&1)"
[ "$app_sees" = 1 ] || restored_problems="$restored_problems probe_app sees $app_sees rows of probe_restored, not 1;"
[ -n "$run_files" ] || restored_problems="$restored_problems no files to restore;"
if [ -z "$restored_problems" ]; then
  ok a_restore_brings_back_exactly_what_was_dumped
else
  bad a_restore_brings_back_exactly_what_was_dumped "$restored_problems"
fi

# --- a_restore_refuses_a_database_that_is_not_empty_without_replace ------------------------------

probe_file="$(printf '%s\n' "$run_files" | grep -- '-probe\.dump\.age$')"
echo "INSERT INTO scoped VALUES (3, 1, 'written after the backup')" | sql probe_restored > /dev/null 2>&1
fingerprint probe_restored > "$tmp/refuse.before" 2>&1
out="$(restore probe "$probe_file" --as probe_restored 2>&1)"
code=$?
fingerprint probe_restored > "$tmp/refuse.after" 2>&1
problems=""
[ "$code" -ne 0 ] || problems="$problems it exited 0;"
diff -q "$tmp/refuse.before" "$tmp/refuse.after" > /dev/null || problems="$problems probe_restored changed;"
printf '%s' "$out" | grep -q -- '--replace' || problems="$problems it does not name --replace: $out;"
# With --replace, the same restore brings back what was dumped, the row written since gone.
if restore probe "$probe_file" --as probe_restored --replace > "$tmp/replace.log" 2>&1; then
  fingerprint probe_restored > "$tmp/replace.after" 2>&1
  diff -q "$tmp/probe.original" "$tmp/replace.after" > /dev/null ||
    problems="$problems after --replace probe_restored differs from probe: $(diff "$tmp/probe.original" "$tmp/replace.after" | head -n 4 | tr '\n' ' ');"
else
  problems="$problems --replace exited non zero: $(tail -n 3 "$tmp/replace.log" | tr '\n' ' ');"
fi
if [ -z "$problems" ]; then
  ok a_restore_refuses_a_database_that_is_not_empty_without_replace
else
  bad a_restore_refuses_a_database_that_is_not_empty_without_replace "$problems"
fi

# --- a_failed_upload_is_a_failed_backup, and local_copies_older_than_the_limit_are_removed -------

# Two dated files, eight and six days old, which only retention removes.
old="$(in_backup 'date -u -d "8 days ago" +%Y%m%dT%H%M%SZ')-probe.dump.age"
recent="$(in_backup 'date -u -d "6 days ago" +%Y%m%dT%H%M%SZ')-probe.dump.age"
in_backup "printf 'age-encryption.org/v1' > /backups/$old; printf 'age-encryption.org/v1' > /backups/$recent" > /dev/null 2>&1
earlier_success="$(status 2> /dev/null | jq -r .last_success_at 2> /dev/null)"
told_before="$(told 2>&1 | cut -d"|" -f1)"

compose exec -T s3stub touch /tmp/s3/refuse
before="$(files)"
out="$(backup_now -e BACKUP_KEEP_LOCAL_DAYS=7 2>&1)"
failed_code=$?
after_failure="$(files)"
status > "$tmp/failed.json" 2>&1
compose exec -T s3stub rm -f /tmp/s3/refuse

problems=""
[ "$failed_code" -ne 0 ] || problems="$problems it exited 0;"
if jq -e . "$tmp/failed.json" > /dev/null 2>&1; then
  [ "$(jq -r .last_attempt_ok "$tmp/failed.json")" = false ] || problems="$problems last_attempt_ok is not false;"
  [ "$(jq -r .last_error "$tmp/failed.json")" = upload ] || problems="$problems last_error is $(jq -c .last_error "$tmp/failed.json"), not \"upload\";"
  [ "$(jq -r .last_success_at "$tmp/failed.json")" = "$earlier_success" ] ||
    problems="$problems last_success_at is $(jq -r .last_success_at "$tmp/failed.json"), not the earlier $earlier_success;"
  [ "$(jq -r .last_attempt_at "$tmp/failed.json")" != "$earlier_success" ] || problems="$problems last_attempt_at did not move;"
else
  problems="$problems the status is not JSON: $(cat "$tmp/failed.json");"
fi
# The failed run's own dumps are kept, one per database.
[ "$(new_files "$before" "$after_failure" | grep -c .)" = "$(databases | grep -c .)" ] ||
  problems="$problems the failed run kept $(new_files "$before" "$after_failure" | grep -c .) files;"
if [ -z "$problems" ]; then
  ok a_failed_upload_is_a_failed_backup
else
  bad a_failed_upload_is_a_failed_backup "$problems ($(printf '%s' "$out" | tail -n 2 | tr '\n' ' '))"
fi

# --- a_failed_backup_is_told, and a_failed_backup_moves_the_warning_too ---------------------------

# The failed upload above: one notification of a failure, the attempt's, naming the step in its
# fixed text and nothing of a command's output, to everyone, and leading to Settings, where the
# backup line is.
failed_at="$(jq -r .last_attempt_at "$tmp/failed.json" 2> /dev/null)"
told_after="$(told 2>&1)"
new_failures="$(comm -13 <(printf '%s\n' "$told_before" | grep '^failed-' | cut -d'|' -f1 | sort) \
  <(printf '%s\n' "$told_after" | grep '^failed-' | cut -d'|' -f1 | sort))"
line="$(printf '%s\n' "$told_after" | grep "^failed-$failed_at|")"
problems=""
[ "$new_failures" = "failed-$failed_at" ] ||
  problems="$problems the failed backup at $failed_at gave the failures $(echo $new_failures);"
got="$(printf '%s' "$line" | cut -d'|' -f1,3,5-)"
want="failed-$failed_at||backup|Backup failed|It stopped at upload. The next one runs at $backup_at.|/settings"
[ "$got" = "$want" ] || problems="$problems it is '$got', not '$want';"
if [ -z "$problems" ]; then
  ok a_failed_backup_is_told
else
  bad a_failed_backup_is_told "$problems"
fi

# The warning that none was made is the failed attempt's now, the third backup's replaced.
problems="$(warning_problems "$failed_at" "$third_at")"
if [ -z "$problems" ]; then
  ok a_failed_backup_moves_the_warning_too
else
  bad a_failed_backup_moves_the_warning_too "$problems"
fi

backup_now -e BACKUP_KEEP_LOCAL_DAYS=7 > "$tmp/retention.log" 2>&1
retention_code=$?
after_success="$(files)"
problems=""
printf '%s\n' "$after_failure" | grep -qx "$old" || problems="$problems the failed run removed the eight day old file;"
printf '%s\n' "$after_failure" | grep -qx "$recent" || problems="$problems the failed run removed the six day old file;"
[ "$retention_code" -eq 0 ] || problems="$problems the successful run exited $retention_code: $(tail -n 2 "$tmp/retention.log" | tr '\n' ' ');"
printf '%s\n' "$after_success" | grep -qx "$old" && problems="$problems the eight day old file is still there;"
printf '%s\n' "$after_success" | grep -qx "$recent" || problems="$problems the six day old file is gone;"
if [ -z "$problems" ]; then
  ok local_copies_older_than_the_limit_are_removed
else
  bad local_copies_older_than_the_limit_are_removed "$problems"
fi

# --- with_neither_notification_setting_nothing_is_sent --------------------------------------------

# Both settings empty: the backup runs as before, the log says once that nothing is sent, and the
# service is told nothing.
told_before="$(told 2>&1 | cut -d"|" -f1)"
out="$(backup_now -e BACKUP_NOTIFICATIONS_URL= -e BACKUP_NOTIFICATIONS_KEY= 2>&1)"
code=$?
problems=""
[ "$code" -eq 0 ] || problems="$problems it exited $code: $(printf '%s' "$out" | tail -n 2 | tr '\n' ' ');"
said="$(printf '%s\n' "$out" | grep -c 'so no notification is sent')"
[ "$said" = 1 ] || problems="$problems the log says $said times that nothing is sent;"
printf '%s\n' "$out" | grep -q 'notification service' && problems="$problems it tried the notification service;"
[ "$(told 2>&1 | cut -d"|" -f1)" = "$told_before" ] || problems="$problems the service was told something;"
if [ -z "$problems" ]; then
  ok with_neither_notification_setting_nothing_is_sent
else
  bad with_neither_notification_setting_nothing_is_sent "$problems"
fi

# --- the_schedule_sleeps_until_the_next_time ------------------------------------------------------

# "<now, UTC> <BACKUP_AT> <TZ> <expected seconds>". Stockholm is UTC+1 in winter and UTC+2 in
# summer; in 2026 the clocks go forward at 01:00 UTC on 29 March and back at 01:00 UTC on
# 25 October.
cases="2026-11-15T01:59:59Z 03:00 Europe/Stockholm 1
2026-11-15T02:00:00Z 03:00 Europe/Stockholm 86400
2026-11-15T02:00:01Z 03:00 Europe/Stockholm 86399
2026-03-28T02:00:01Z 03:00 Europe/Stockholm 82799
2026-03-29T00:59:59Z 03:00 Europe/Stockholm 1
2026-10-24T01:00:01Z 03:00 Europe/Stockholm 89999
2026-10-25T01:59:59Z 03:00 Europe/Stockholm 1
2026-03-28T23:00:00Z 02:30 Europe/Stockholm 9000
2026-11-15T03:00:00Z 03:00 UTC 86400
2026-11-15T22:59:30Z 00:00 Europe/Stockholm 30"
got="$(printf '%s\n' "$cases" | in_backup '
  . /usr/local/lib/backup/lib.sh
  while read -r now at zone expected; do
    printf "%s %s %s %s\n" "$now" "$at" "$zone" "$(seconds_until_next "$(date -u -d "$now" +%s)" "$at" "$zone")"
  done' 2>&1)"
want="$(printf '%s\n' "$cases" | awk '{ print $1, $2, $3, $4 }')"
if [ "$got" = "$want" ]; then
  ok the_schedule_sleeps_until_the_next_time
else
  bad the_schedule_sleeps_until_the_next_time "$(diff <(printf '%s\n' "$want") <(printf '%s\n' "$got") | grep '^[<>]' | tr '\n' ';')"
fi

echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
