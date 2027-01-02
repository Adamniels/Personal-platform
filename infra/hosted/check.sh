#!/usr/bin/env bash
# Proves the hosted stack works, end to end, on a throwaway copy: with secrets made for this run, it
# starts the compose project hostedcheck the way the real copy is released, by
# scripts/deploy/release.sh --local, puts a test HTTPS front before the proxy and a stand in bucket
# beside the backup job, checks what the cases
# below say through it, runs tests/backup.test.sh and the acceptance suite in e2e/ against it and
# devflow/tests/image/base-image.test.sh on the worker's base image, and
# takes the project down again, volumes included, whatever happened.
# It runs agree.test.sh and root-processes.test.sh first. It needs Docker and jq, and for the suite
# uv and Playwright's Chromium, which it never installs; it works while the dev stack is up, since
# it uses neither its ports nor its project.
# See infra/hosted/README.md.
#
# Run from the repository root: bash infra/hosted/check.sh
# HOSTED_PROJECT names the project, hostedcheck unless set. It is never platform-hosted, the
# real copy, and the script refuses that before running any docker command.
# HOSTED_SUITE says how much of the acceptance suite runs: whole, every test but those marked
# dev_stack_only, or short, the files short_suite names below, still without dev_stack_only. whole
# when unset, so a run by hand is the whole suite; CI runs short, see "In CI" in the README. Any
# other value is refused before running any docker command.
# HOSTED_CHECK_LOGS, when set, names a directory: if a case has failed, the project's compose logs
# and its containers' states are written there before the teardown, as CI's hosted job uploads them.
#
# Each case prints `ok <name>` or `FAIL <name>`, and the script exits non zero if any failed.
# Written for bash 3.2, the one macOS ships.
set -uo pipefail

project="${HOSTED_PROJECT:-hostedcheck}"
if [ "$project" = platform-hosted ]; then
  echo "check.sh: refusing to run as platform-hosted, the real copy's project" >&2
  exit 2
fi
case "$project" in
  "" | *[!a-z0-9_-]* | [!a-z0-9]*)
    echo "check.sh: HOSTED_PROJECT '$project' is not a compose project name" >&2
    exit 2
    ;;
esac

# The short suite: tests/test_look.py opens every page, tests/test_front_page.py renders every
# feature's card and holds the hosted_only tests, which only this copy can run. One line, which
# tests/agree.test.sh reads and holds to that.
short_suite="tests/test_look.py tests/test_front_page.py"

suite_kind="${HOSTED_SUITE:-whole}"
case "$suite_kind" in
  whole) selection="" ;;
  short) selection="$short_suite" ;;
  *)
    echo "check.sh: HOSTED_SUITE '$suite_kind' is neither whole nor short" >&2
    exit 2
    ;;
esac

here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd -P)"
tmp="$(mktemp -d)"
env_file="$tmp/env"
results="$tmp/results"
: > "$results"

# The address the test front answers on. --resolve sends platform.test to 127.0.0.1, where the
# front is published, on any machine, whether or not its hosts file names it.
origin="https://platform.test:9443"
resolve="platform.test:9443:127.0.0.1"

ok() { echo "ok $1"; echo "ok $1" >> "$results"; }
bad() {
  echo "FAIL $1"
  [ -n "${2:-}" ] && printf '     %s\n' "$2"
  echo "FAIL $1" >> "$results"
}

# Every compose command names the project and this run's env file, so neither the caller's
# environment nor an infra/hosted/.env written for the real copy reaches it. The front's file adds
# the test HTTPS front, and the tests' file the stand in bucket, neither part of the hosted copy.
compose() {
  docker compose -p "$project" --env-file "$env_file" \
    -f "$here/compose.yaml" -f "$here/front/compose.yaml" -f "$here/tests/compose.yaml" "$@"
}

# The one thing ever removed: this project's containers, networks and volumes.
teardown() {
  compose --profile migrate down -v --remove-orphans > "$tmp/down.log" 2>&1 ||
    { echo "check.sh: docker compose down failed:" >&2; tail -n 20 "$tmp/down.log" >&2; }
}

# save_logs <dir>: the project's containers, with their states, and every container's log, written
# to <dir>, made if missing, so they outlive the teardown.
save_logs() {
  mkdir -p "$1" || return 0
  compose ps -a > "$1/ps.log" 2>&1
  compose logs --no-color --timestamps > "$1/compose.log" 2>&1
}

# leftovers: prints what of the project still exists, nothing when it is all gone.
leftovers() {
  local label="label=com.docker.compose.project=$project"
  docker ps -a --filter "$label" --format 'container {{.Names}}'
  docker network ls --filter "$label" --format 'network {{.Name}}'
  docker volume ls --filter "$label" --format 'volume {{.Name}}'
}

# --- Secrets for this run only. ------------------------------------------------------------------

# Every variable .env.example lists is unset here, so none set by the caller overrides the env
# file. Each password, Dev flow's vault key and the notification service's keys are made the way
# .env.example says, and Dev flow's code host is the fake rather than the github .env.example
# names, with placeholders for its GitHub App's settings and an empty file for its key, which the
# fake never reads; the signing key is made by the core's own keygen once its image is built, and
# the backup's recipient by age-keygen in the backup image.
# The bucket is tests/s3_stub.py, which checks no signature, so its key is any random one.
vars="$(sed -nE 's/^(# )?([A-Z_][A-Z0-9_]*)=.*/\2/p' "$here/.env.example")"
for var in $vars; do unset "$var"; done
{
  for var in $(printf '%s\n' "$vars" | grep '_PASSWORD$'); do
    echo "$var=$(openssl rand -hex 24)"
  done
  echo "DEVFLOW_VAULT_KEY=k1:$(openssl rand -base64 32)"
  # The notification service's sources' keys and its VAPID key, made as .env.example says.
  for var in NOTIFICATIONS_KEY_DEVFLOW NOTIFICATIONS_KEY_BACKUP NOTIFICATIONS_KEY_RELEASE; do
    echo "$var=ntf_$(openssl rand -hex 24)"
  done
  echo "NOTIFICATIONS_VAPID_KEY=$(openssl ecparam -name prime256v1 -genkey -noout -outform DER | base64 | tr -d '\n')"
  # The fake code host, as on the dev stack: a throwaway copy holds no real data, and the suite
  # stages its repositories in the fake.
  echo "DEVFLOW_CODE_HOST=fake"
  # The GitHub App's settings, placeholders the fake mode never reads, and for its key an empty
  # throwaway file, mounted as the real key is.
  echo "DEVFLOW_GITHUB_CLIENT_ID=Iv23licheck$(openssl rand -hex 4)"
  echo "DEVFLOW_GITHUB_CLIENT_SECRET=$(openssl rand -hex 20)"
  : > "$tmp/github-app.pem"
  echo "DEVFLOW_GITHUB_PRIVATE_KEY_FILE=$tmp/github-app.pem"
  echo "DEVFLOW_GITHUB_APP_SLUG=platform-devflow-check"
  echo "PLATFORM_PUBLIC_ORIGIN=$origin"
  echo "BACKUP_S3_ENDPOINT=http://s3stub:9000"
  echo "BACKUP_S3_REGION=eu-north-1"
  echo "BACKUP_S3_BUCKET=$project"
  echo "BACKUP_S3_KEY_ID=$(openssl rand -hex 10)"
  echo "BACKUP_S3_KEY=$(openssl rand -hex 20)"
  echo "HOSTED_HTTP_BIND=127.0.0.1:9081"
  # Its own tag, so a check never retags an image the real copy runs.
  echo "PLATFORM_RELEASE=check"
  # Its own releases folder, so the suite never writes a request for the real release program.
  echo "PLATFORM_RELEASES_HOST_DIR=$tmp/releases"
} > "$env_file"
# Made here, so Docker does not make it as root, and open to every user, since the core's user in
# its container is not this one.
mkdir "$tmp/releases"
chmod 0777 "$tmp/releases"

trap 'rm -rf "$tmp"' EXIT
trap 'exit 130' INT TERM

# --- agree.test.sh, first. -----------------------------------------------------------------------

if bash "$here/tests/agree.test.sh" > "$tmp/agree.log" 2>&1; then
  ok agree_test
else
  bad agree_test "$(grep -E '^FAIL|^     ' "$tmp/agree.log" | tr '\n' ' ')"
fi

# --- root-processes.test.sh, beside it: the reading no_container_runs_as_root uses. -------------

if bash "$here/tests/root-processes.test.sh" > "$tmp/root-processes.log" 2>&1; then
  ok root_processes_test
else
  bad root_processes_test "$(grep -E '^FAIL|^     ' "$tmp/root-processes.log" | tr '\n' ' ')"
fi

# --- it_refuses_the_real_project --------------------------------------------------------------

# Run again as the real copy, with a docker on PATH that only records that it was called.
mkdir -p "$tmp/fake"
cat > "$tmp/fake/docker" << 'EOF'
#!/bin/sh
echo "$*" >> "$(dirname "$0")/calls"
EOF
chmod +x "$tmp/fake/docker"
HOSTED_PROJECT=platform-hosted PATH="$tmp/fake:$PATH" bash "$here/check.sh" > "$tmp/refuse.log" 2>&1
code=$?
if [ "$code" -ne 0 ] && [ ! -e "$tmp/fake/calls" ]; then
  ok it_refuses_the_real_project
else
  bad it_refuses_the_real_project "exit $code, docker calls: $(cat "$tmp/fake/calls" 2>/dev/null | tr '\n' ';')"
fi

# --- The stack. ----------------------------------------------------------------------------------

# step <name> <command>...: runs a step of the stack, its output in its own log, and on failure
# prints the log's tail.
step() {
  local name="$1"
  shift
  echo "-- $name"
  if "$@" > "$tmp/$name.log" 2>&1; then return 0; fi
  echo "check.sh: $name failed:" >&2
  tail -n 30 "$tmp/$name.log" >&2
  return 1
}

# code <path>: the status the front answers for a path.
code() {
  curl -k -s -o /dev/null -w '%{http_code}' --max-time 10 --resolve "$resolve" "$origin$1"
}

keygen() {
  local line
  line="$(compose run --rm --no-deps -T core keygen 2> "$tmp/keygen.err")" || return 1
  case "$line" in CORE_SIGNING_KEY=?*) echo "$line" >> "$env_file" ;; *) return 1 ;; esac
}

# recipient: a recipient for the running backup job to encrypt to, whose private key is thrown
# away at once. tests/backup.test.sh makes its own pair for the backups it restores.
recipient() {
  local line
  line="$(compose run --rm --no-deps -T --entrypoint sh backup -c 'age-keygen 2> /dev/null | age-keygen -y')" || return 1
  case "$line" in age1?*) echo "BACKUP_AGE_RECIPIENT=$line" >> "$env_file" ;; *) return 1 ;; esac
}

# release: the release script in local mode, which builds the tree as it is, starts Postgres, runs
# the init scripts and the backup role's, takes a backup, runs every migration, starts the stack
# and waits for its health paths through the proxy, as a release of the real copy does. Its tag is
# this env file's PLATFORM_RELEASE, check, and it records nothing.
release() {
  HOSTED_PROJECT="$project" HOSTED_ENV_FILE="$env_file" bash "$repo/scripts/deploy/release.sh" --local
}

# wait_healthy: each health path the manifest lists answers 200 through the front, within 180
# seconds in all.
wait_healthy() {
  local deadline=$(($(date +%s) + 180)) health_path
  for health_path in $(bash "$repo/scripts/dev/services.sh" health); do
    until [ "$(code "$health_path")" = 200 ]; do
      if [ "$(date +%s)" -ge "$deadline" ]; then
        echo "$health_path answered $(code "$health_path") after 180 seconds"
        return 1
      fi
      sleep 2
    done
    echo "$health_path 200"
  done
}

# suite: one `backup now`, then the acceptance suite in e2e/ against the front, its output shown as
# it runs. Invite codes and reset tokens are made in the core's container, through E2E_CORE_COMMAND,
# and the backup status file is read and replaced in the backup's container, through
# E2E_BACKUP_STATUS_READ and E2E_BACKUP_STATUS_WRITE, and the release page's files are written in
# the core's releases folder, this run's own, through E2E_RELEASES_DIR; a test that sends a notification
# as Dev flow does is given Dev flow's key as E2E_NOTIFICATIONS_KEY, and one that says the platform's
# groups the backup job's as E2E_NOTIFICATIONS_KEY_BACKUP, see e2e/README.md.
# It installs nothing: uv and Chromium must be there, as the dev gate expects them, and a missing
# one is written to suite.reason. A test marked dev_stack_only is left out, and with HOSTED_SUITE
# short every file but those short_suite names.
suite() {
  if ! command -v uv > /dev/null 2>&1; then
    echo "uv is not on PATH, see e2e/README.md" > "$tmp/suite.reason"
    return 1
  fi
  if ! (cd "$repo/e2e" && UV_LOCKED=1 uv run python -c '
import os, sys
from playwright.sync_api import sync_playwright
with sync_playwright() as p:
    sys.exit(0 if os.path.exists(p.chromium.executable_path) else 1)
') > "$tmp/chromium.log" 2>&1; then
    echo "Playwright's Chromium is not installed: from e2e/, uv run playwright install chromium" \
      > "$tmp/suite.reason"
    return 1
  fi
  # One backup first, so the status file the home page's backup line reads exists and is fresh.
  if ! step backup_now compose run --rm -T --no-deps backup now; then
    echo "backup now failed, its log is above" > "$tmp/suite.reason"
    return 1
  fi
  echo "-- the acceptance suite, $suite_kind, against $origin"
  local exec="docker compose -p $project --env-file '$env_file' -f infra/hosted/compose.yaml exec -T"
  if ! (cd "$repo/e2e" &&
    E2E_CORE_COMMAND="$exec core platform_core" \
      E2E_BACKUP_STATUS_READ="$exec backup cat /status/backup.json" \
      E2E_BACKUP_STATUS_WRITE="$exec backup sh -c 'cat > /status/backup.json.tmp && mv /status/backup.json.tmp /status/backup.json'" \
      E2E_RELEASES_DIR="$tmp/releases" \
      E2E_NOTIFICATIONS_KEY="$(grep "^NOTIFICATIONS_KEY_DEVFLOW=" "$env_file" | cut -d= -f2-)" \
      E2E_NOTIFICATIONS_KEY_BACKUP="$(grep "^NOTIFICATIONS_KEY_BACKUP=" "$env_file" | cut -d= -f2-)" \
      UV_LOCKED=1 uv run pytest --base-url "$origin" -m "not dev_stack_only" $selection); then
    echo "uv run pytest exited non zero, its output is above" > "$tmp/suite.reason"
    return 1
  fi
}

# The cases that need the stack up. A step that fails ends the run, and every case it did not
# reach fails.
stack() {
  trap 'if [ -n "${HOSTED_CHECK_LOGS:-}" ] && grep -q "^FAIL " "$results"; then save_logs "$HOSTED_CHECK_LOGS"; fi; teardown' EXIT
  trap 'exit 130' INT TERM
  local reached=0 released=0 got service id line published ports bad_lines pairs

  # A run killed before its trap ran leaves the project behind; start from nothing.
  teardown

  # The core's and the backup's images first, since the signing key and the backup's recipient
  # are made in them and the release's preflight refuses an env file without either; the release
  # builds every image again, from Docker's cache. The stand in bucket runs before it, so the
  # release's backup can upload.
  if step build compose build core backup &&
    step keygen keygen &&
    step recipient recipient &&
    step s3stub compose up -d s3stub; then
    # a_release_brings_the_stack_up: release.sh --local exits 0, so every step of a release passed
    # on this copy, its health paths through the proxy among them.
    if step release release; then
      released=1
      ok a_release_brings_the_stack_up
    else
      bad a_release_brings_the_stack_up "release.sh --local failed, its log is above"
    fi
  else
    bad a_release_brings_the_stack_up "not reached, a step above failed"
  fi
  if [ "$released" -eq 1 ] &&
    step front compose up -d --wait front &&
    step health wait_healthy; then
    reached=1
  fi
  if [ "$reached" -ne 1 ]; then
    for line in the_stack_builds_and_every_service_answers the_design_files_and_the_gallery_are_served \
      nothing_but_the_proxy_is_published the_worker_base_context_is_packed \
      no_container_runs_as_root the_acceptance_suite_passes_against_the_containers base_image_test \
      backup_test; do
      bad "$line" "not reached, a step above failed"
    done
    compose ps -a > "$tmp/ps.log" 2>&1
    compose logs --no-color --tail 20 > "$tmp/logs.log" 2>&1
    cat "$tmp/ps.log" "$tmp/logs.log" >&2
    return 1
  fi

  # the_stack_builds_and_every_service_answers: the build, the migrations and the health paths
  # are the steps above; canary has no health path, and its API answers 401 without a token.
  got="$(code /canary/api/whoami)"
  if [ "$got" = 401 ]; then
    ok the_stack_builds_and_every_service_answers
  else
    bad the_stack_builds_and_every_service_answers "/canary/api/whoami answered $got, not 401"
  fi

  # the_design_files_and_the_gallery_are_served, from the proxy's image, and nothing else under
  # /design/.
  got="tokens.css $(code /design/tokens.css), gallery $(code /design/gallery/), DESIGN.md $(code /design/DESIGN.md)"
  if [ "$got" = "tokens.css 200, gallery 200, DESIGN.md 404" ]; then
    ok the_design_files_and_the_gallery_are_served
  else
    bad the_design_files_and_the_gallery_are_served "$got"
  fi

  # nothing_but_the_proxy_is_published: of the project's containers only the proxy and the front
  # publish a port, both on 127.0.0.1. A port an image exposes without publishing it has no ->.
  bad_lines=""
  published=""
  while IFS='|' read -r service ports; do
    [ -z "$service" ] && continue
    for line in $(printf '%s' "$ports" | tr -d ' ' | tr ',' '\n' | grep -- '->'); do
      published="$published $service"
      case "$service" in
        proxy | front) case "$line" in 127.0.0.1:*) ;; *) bad_lines="$bad_lines $service:$line" ;; esac ;;
        *) bad_lines="$bad_lines $service:$line" ;;
      esac
    done
  done <<< "$(docker ps --filter "label=com.docker.compose.project=$project" \
    --format '{{.Label "com.docker.compose.service"}}|{{.Ports}}')"
  case "$published" in *proxy*) ;; *) bad_lines="$bad_lines proxy-unpublished" ;; esac
  case "$published" in *front*) ;; *) bad_lines="$bad_lines front-unpublished" ;; esac
  if [ -z "$bad_lines" ]; then
    ok nothing_but_the_proxy_is_published
  else
    bad nothing_but_the_proxy_is_published "$bad_lines"
  fi

  # the_worker_base_context_is_packed: Dev flow's image, as the release built it, holds the worker's
  # base image's build context with devflow/worker.Dockerfile in it, and building that from standard
  # input, as a machine does, gives an image whose worker runs, refusing to start without its
  # settings, exit 2. Dev flow's image is read from the compose file, so it is this run's; the
  # built image has a tag of its own, removed after, never the hosted copy's name.
  context_image="devflow-worker-contexttest:$project"
  got="$(docker compose -p "$project" --env-file "$env_file" -f "$here/compose.yaml" config --format json |
    jq -r '.services.devflow.image // empty')"
  if [ -z "$got" ]; then
    bad the_worker_base_context_is_packed "the compose file has no devflow image"
  elif ! docker run --rm --entrypoint cat "$got" /app/worker-context.tar.gz > "$tmp/worker-context.tar.gz" 2> "$tmp/context.err"; then
    bad the_worker_base_context_is_packed "$got holds no /app/worker-context.tar.gz: $(head -c 300 "$tmp/context.err")"
  elif ! tar -tzf "$tmp/worker-context.tar.gz" 2> /dev/null | grep -qx devflow/worker.Dockerfile; then
    bad the_worker_base_context_is_packed "the context holds no devflow/worker.Dockerfile"
  elif ! docker build -f devflow/worker.Dockerfile -t "$context_image" - < "$tmp/worker-context.tar.gz" > "$tmp/context-build.log" 2>&1; then
    tail -n 30 "$tmp/context-build.log" >&2
    bad the_worker_base_context_is_packed "building the context failed, its log is above"
  else
    got="$(docker run --rm "$context_image" 2>&1)"
    code=$?
    if [ "$code" -eq 2 ] && printf '%s' "$got" | grep -q 'DEVFLOW_URL is not set'; then
      ok the_worker_base_context_is_packed
    else
      bad the_worker_base_context_is_packed "the built worker exited $code: $got"
    fi
  fi
  docker image rm -f "$context_image" > /dev/null 2>&1

  # no_container_runs_as_root: every process of each service of the hosted compose file that has
  # replicas, the front not among them, runs as a user id other than 0. A worker runs as root by
  # design, outside this project, started by a machine program; see "The base image" in
  # devflow/README.md. tests/root-processes.sh reads each with docker top, and a service with a
  # process of uid 0 again after 2 seconds, failing for a pid of uid 0 in both: Postgres's health
  # check runs as root for a moment. A container it lists no process for fails, so the case cannot
  # pass by reading nothing.
  pairs=""
  for service in $(docker compose -p "$project" --env-file "$env_file" -f "$here/compose.yaml" config --format json |
    jq -r '.services | to_entries[] | select(.value.deploy.replicas != 0) | .key'); do
    pairs="$pairs $service=$(compose ps -q "$service")"
  done
  if bad_lines="$(bash "$here/tests/root-processes.sh" $pairs)"; then
    ok no_container_runs_as_root
  else
    bad no_container_runs_as_root "$bad_lines"
  fi

  # the_acceptance_suite_passes_against_the_containers: every e2e test HOSTED_SUITE selects passes
  # against the front, after the cases above, so they have the stack fresh.
  if suite; then
    ok the_acceptance_suite_passes_against_the_containers
  else
    bad the_acceptance_suite_passes_against_the_containers "$(cat "$tmp/suite.reason")"
  fi

  # base_image_test: devflow/tests/image/base-image.test.sh passes, its output shown as it runs. It
  # builds the worker's base image under a tag of its own, from the repository, so it never names
  # the hosted copy's image.
  echo "-- devflow/tests/image/base-image.test.sh"
  if bash "$repo/devflow/tests/image/base-image.test.sh" | tee "$tmp/base-image.log"; then
    ok base_image_test
  else
    bad base_image_test "$(grep -E '^FAIL' "$tmp/base-image.log" | tr '\n' ' ')"
  fi

  # backup_test: tests/backup.test.sh passes against this project, its output shown as it runs.
  # After the suite, so the databases it dumps and restores hold the suite's accounts and data
  # rather than only what the migrations wrote.
  echo "-- tests/backup.test.sh"
  if HOSTED_PROJECT="$project" HOSTED_ENV_FILE="$env_file" bash "$here/tests/backup.test.sh" |
    tee "$tmp/backup.log"; then
    ok backup_test
  else
    bad backup_test "$(grep -E '^FAIL' "$tmp/backup.log" | tr '\n' ' ')"
  fi
}

( stack )
after_run="$(leftovers)"

# The same teardown when a step fails: start Postgres, fail, and see what is left. The logs are
# saved first, as a failed case in stack has them saved.
( trap 'save_logs "$tmp/failed-logs"; teardown' EXIT; compose up -d --wait postgres > "$tmp/failing.log" 2>&1; exit 1 )
after_failure="$(leftovers)"

# it_saves_the_logs_of_a_failed_run: the failed run above left Postgres's log and its container's
# state behind, after the teardown removed the container.
if grep -q '^postgres-1 ' "$tmp/failed-logs/compose.log" 2>/dev/null &&
  grep -q 'postgres' "$tmp/failed-logs/ps.log" 2>/dev/null; then
  ok it_saves_the_logs_of_a_failed_run
else
  bad it_saves_the_logs_of_a_failed_run "compose.log: $(head -c 200 "$tmp/failed-logs/compose.log" 2>/dev/null | tr '\n' ' ')"
fi

if [ -z "$after_run" ] && [ -z "$after_failure" ]; then
  ok it_leaves_nothing_behind
else
  bad it_leaves_nothing_behind "after the run: $(echo $after_run); after a failed step: $(echo $after_failure)"
fi

failed="$(grep -c '^FAIL ' "$results")"
echo "$(grep -c '^ok ' "$results") passed, $failed failed"
[ "$failed" -eq 0 ]
