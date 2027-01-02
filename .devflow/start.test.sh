#!/usr/bin/env bash
# Tests of Dev flow's start, .devflow/start.sh, the way a copy of a feature runs it: the whole
# platform started from this working copy, in an environment built from nothing as the worker
# builds it, once with DEVFLOW=1 and an origin of its own and once as before. A shell test rather
# than a browser test in e2e/, since each starts the platform itself, on the ports the suite's own
# platform holds; .devflow/check.sh runs it after its lanes, whenever e2e runs its whole suite.
#
# The copy's Tailscale node is played by a Caddy of the test's own, https://try.test:8443 with
# Caddy's local CA, which sends the address's own name on to port 8000 as the node does, and the
# browser and curl reach try.test at 127.0.0.1. Each start takes minutes: the frontends are built
# and every service migrated anew.
#
#   bash .devflow/start.test.sh
#
# Exit codes: 0 every test passed, 1 one failed.
set -uo pipefail

cd "$(dirname "$0")/.." || exit 1
. .devflow/lib.sh

work="$(mktemp -d /tmp/devflow-start-test.XXXXXX)"
user="$(login_user)"
password="$(login_password)"
host=try.test:8443
origin="https://$host"
failures=0
current=""
start_pid=""
seed_stub=""

cleanup() {
  stop_platform
  stop_started
  [ -z "$seed_stub" ] || rm -rf demo
}
trap cleanup EXIT
trap 'exit 1' INT TERM

fail() {
  echo "FAIL $current: $*"
  failures=$((failures + 1))
}
pass() { echo "ok   $current: $*"; }

# start_platform <log> [NAME=value...]: .devflow/start.sh in the background, in an environment of
# only the agent's home, PATH, LANG and the cache, as the worker runs it, with the values given;
# waits until it says it is ready, and fails when it exits first or takes 20 minutes.
start_platform() {
  local log="$1"
  shift
  setsid env -i HOME="$HOME" PATH="$PATH" LANG=C.UTF-8 DEVFLOW_CACHE_DIR="$cache" "$@" \
    bash .devflow/start.sh > "$log" 2>&1 < /dev/null &
  start_pid="$!"
  for _ in $(seq 1 1200); do
    grep -q '^start: ready at ' "$log" && return 0
    if ! kill -0 "$start_pid" 2> /dev/null; then
      echo "the start exited before it was ready; its log ends:"
      tail -n 60 "$log"
      start_pid=""
      return 1
    fi
    sleep 1
  done
  echo "the start was not ready within 20 minutes; its log ends:"
  tail -n 60 "$log"
  return 1
}

# stop_platform: ends the start as the worker does, SIGTERM to its whole group, and waits for it.
stop_platform() {
  [ -n "$start_pid" ] || return 0
  kill -TERM -- "-$start_pid" 2> /dev/null
  for _ in $(seq 1 60); do
    kill -0 "$start_pid" 2> /dev/null || break
    sleep 0.5
  done
  kill -KILL -- "-$start_pid" 2> /dev/null
  wait "$start_pid" 2> /dev/null
  start_pid=""
}

# log_in <url> <origin>: the account's login posted as the login form posts it; prints the status
# and the names of the cookies set, such as `303 __Host-access __Secure-refresh`.
log_in() {
  curl -ks --resolve "$host:127.0.0.1" -o /dev/null -D "$work/headers" -w '%{http_code}' \
    -X POST "$1/login" -H "Origin: $2" \
    --data-urlencode "email=$user" --data-urlencode "password=$password"
  sed -n -E 's/^[Ss]et-[Cc]ookie: ([^=]+)=[^;]+.*/ \1/p' "$work/headers" | tr -d '\r\n'
}

# listener_env <port> <variable>: the variable's value in the environment of the process listening
# on the port, such as the notification service's on 8086, or nothing when it has none. Read from
# /proc, so only on Linux, where the worker runs; never printed by the caller.
listener_env() {
  local pid
  pid="$(lsof -ti "tcp:$1" -sTCP:LISTEN 2> /dev/null | head -n 1)"
  [ -n "$pid" ] || return 1
  tr '\0' '\n' < "/proc/$pid/environ" | sed -n "s/^$2=//p" | head -n 1
}

# a_p256_key <base64>: whether it is a P-256 private key in SEC1 DER, as NOTIFICATIONS_VAPID_KEY is.
a_p256_key() {
  printf '%s' "$1" | base64 -d 2> /dev/null | openssl ec -inform DER -noout -text 2> /dev/null | grep -q 'prime256v1'
}

# --- The made up login, which needs no platform -----------------------------------------------

# project.json itself names the login the card "Try it" shows, so login_user and login_password
# read it from there, and lib.sh's fallback, set to something else here, is not what they give.
current=the_project_file_names_the_made_up_login
got="$(
  DEMO_LOGIN_USER=fallback@example.com
  DEMO_LOGIN_PASSWORD=fallback
  printf '%s %s' "$(login_user)" "$(login_password)"
)"
[ "$got" = "demo@example.com try-it-before-merging" ] \
  && pass "project.json names demo@example.com with try-it-before-merging" \
  || fail "login_user and login_password read '$got', not project.json's demo@example.com try-it-before-merging"

# --- With DEVFLOW=1 and an origin, as a copy starts -------------------------------------------

# A seed that says what it was given, unless the repository has its own, which then runs for real.
if [ ! -e demo/seed ]; then
  seed_stub=1
  mkdir -p demo
  cat > demo/seed << 'EOF'
#!/usr/bin/env bash
# The start test's stand in for the seed: it says what it was given, and the account's login works.
{
  echo "origin=$DEMO_ORIGIN"
  echo "url=$DEMO_URL"
  echo "user=$DEMO_USER"
  echo "password=$DEMO_PASSWORD"
  curl -s -o /dev/null -w 'login=%{http_code}\n' -X POST "$DEMO_URL/login" -H "Origin: $DEMO_ORIGIN" \
    --data-urlencode "email=$DEMO_USER" --data-urlencode "password=$DEMO_PASSWORD"
} > "$DEMO_TEST_OUT"
EOF
  chmod +x demo/seed
fi

cat > "$work/node.Caddyfile" << EOF
{
	admin off
	skip_install_trust
	storage file_system $work/caddy
	http_port 9081
	https_port 8443
	auto_https disable_redirects
}

$origin {
	tls internal
	reverse_proxy 127.0.0.1:8000
}
EOF
start_bg node "$work/node.log" caddy run --adapter caddyfile --config "$work/node.Caddyfile"

echo "== start with DEVFLOW=1 and DEVFLOW_ORIGIN=$origin, log $work/copy.log"
# GitHub's settings, as a careless environment might leave them: the copy's Dev flow fakes GitHub
# all the same.
if start_platform "$work/copy.log" DEVFLOW=1 DEVFLOW_ORIGIN="$origin" DEMO_TEST_OUT="$work/seed.out" \
  DEVFLOW_CODE_HOST=github DEVFLOW_GITHUB_APP_SLUG=not-for-a-copy DEVFLOW_GITHUB_CLIENT_ID=Iv1.not-for-a-copy; then

  current=test_start_takes_another_origin
  # The page answers for that host, and logging in and changing something works, in a browser.
  if (cd e2e && uv run playwright install chromium > "$work/playwright-install.log" 2>&1 &&
    START_TEST_ORIGIN="$origin" START_TEST_USER="$user" START_TEST_PASSWORD="$password" \
      START_TEST_REQUESTS="$work/requests" uv run python - << 'EOF'
import os
import re

from playwright.sync_api import expect, sync_playwright

origin = os.environ["START_TEST_ORIGIN"]
requests: list[str] = []
with sync_playwright() as p:
    browser = p.chromium.launch(args=["--host-resolver-rules=MAP try.test 127.0.0.1"])
    context = browser.new_context(ignore_https_errors=True, base_url=origin)
    page = context.new_page()
    page.on("request", lambda request: requests.append(request.url))
    answer = page.goto("/login")
    assert answer is not None and answer.status == 200, answer
    page.fill("[name=email]", os.environ["START_TEST_USER"])
    page.fill("[name=password]", os.environ["START_TEST_PASSWORD"])
    page.click("button[type=submit]")
    expect(page).to_have_url(f"{origin}/")
    page.goto("/settings/agents")
    page.fill("[name=name]", "Tried in a copy")
    page.locator("input[name=level][value=read]").check()
    page.fill("[name=current_password]", os.environ["START_TEST_PASSWORD"])
    page.get_by_role("button", name="Make key").click()
    expect(page.locator("code.key")).to_have_text(re.compile(r"^pak_"))
    expect(page.locator(".key-row").filter(has_text="Tried in a copy")).to_be_visible()
    page.goto("/devflow")
    expect(page.get_by_text("Fake GitHub. Nothing here is real.")).to_be_visible()
    browser.close()
with open(os.environ["START_TEST_REQUESTS"], "w") as out:
    out.write("\n".join(requests) + "\n")
EOF
  ); then
    pass "the page answers at $origin, the account logs in and makes an agent key"
  else
    fail "the browser could not log in and change something at $origin"
  fi

  current=test_the_made_up_account_can_log_in
  got="$(log_in "$origin" "$origin")"
  case "$got" in
    "303 "*__Host-access*) pass "the start's account logs in: $got" ;;
    *) fail "logging in as $user answered $got, not 303 with the access cookie" ;;
  esac
  current=test_the_account_is_made_only_with_DEVFLOW_set
  # The start made the account itself, before the seed ran: the seed is given it, never makes it.
  made="$(grep -n "^== the account $user is made$" "$work/copy.log" | head -n 1 | cut -d: -f1)"
  seeded="$(grep -n '^== demo/seed$' "$work/copy.log" | head -n 1 | cut -d: -f1)"
  if [ -z "$made" ]; then
    fail "with DEVFLOW=1 the start's log never says it made the account $user"
  elif [ -n "$seeded" ] && [ "$made" -gt "$seeded" ]; then
    fail "with DEVFLOW=1 the account was made only after demo/seed ran"
  else
    pass "with DEVFLOW=1 the start makes the account $user before the seed runs"
  fi

  current=test_dev_flow_in_a_copy_is_the_fake_one
  cookie="$(sed -n -E 's/^[Ss]et-[Cc]ookie: (__Host-access=[^;]+).*/\1/p' "$work/headers" | tr -d '\r')"
  status="$(curl -ks --resolve "$host:127.0.0.1" -H "Cookie: $cookie" "$origin/devflow/api/status")"
  if [ "$(jq -r '.code_host' <<< "$status" 2> /dev/null)" = fake ]; then
    pass "Dev flow's code host is the fake, though the start was given DEVFLOW_CODE_HOST=github"
  else
    fail "Dev flow's status is $status, not the fake code host"
  fi
  if [ ! -s "$work/requests" ]; then
    fail "the browser's requests were not recorded"
  elif grep -v "^$origin/" "$work/requests" | grep -q .; then
    fail "the browser was sent outside the copy: $(grep -v "^$origin/" "$work/requests" | head -n 3 | tr '\n' ' ')"
  else
    pass "every request the browser made went to the copy, none to GitHub"
  fi
  if grep -qi 'api\.github\.com\|github\.com/login' "$work/copy.log"; then
    fail "the start's log names a request to GitHub"
  fi

  current=demo_seed
  if [ -n "$seed_stub" ]; then
    expected="origin=$origin
url=http://localhost:8009
user=$user
password=$password
login=303"
    if [ "$(cat "$work/seed.out" 2> /dev/null)" = "$expected" ]; then
      pass "demo/seed ran with the origin and the account, before the copy answered"
    else
      fail "demo/seed was given $(cat "$work/seed.out" 2> /dev/null || echo nothing), not $expected"
    fi
  else
    pass "the repository's own demo/seed ran and passed"
  fi

  current="a copy with an https origin sends real Web Push"
  push="$(listener_env 8086 NOTIFICATIONS_PUSH)"
  vapid="$(listener_env 8086 NOTIFICATIONS_VAPID_KEY)"
  if [ "$push" != web ]; then
    fail "the notification service was given NOTIFICATIONS_PUSH=${push:-nothing}, not web"
  elif ! a_p256_key "$vapid"; then
    fail "the notification service's NOTIFICATIONS_VAPID_KEY is not a P-256 key in SEC1 DER"
  elif git grep -qF "$vapid" -- . 2> /dev/null; then
    fail "the VAPID key is one the repository holds, not one made at this start"
  else
    pass "the notification service sends real Web Push, with a VAPID key made at this start"
  fi
  # The key Dev flow was given is the one the service knows it by, and ntf_ and 48 hex characters.
  key="$(listener_env 8084 DEVFLOW_NOTIFICATIONS_KEY)"
  if [[ "$key" =~ ^ntf_[0-9a-f]{48}$ ]] && [ "$key" = "$(listener_env 8086 NOTIFICATIONS_KEY_DEVFLOW)" ]; then
    pass "Dev flow is given its key, the notification service's NOTIFICATIONS_KEY_DEVFLOW"
  else
    fail "Dev flow's DEVFLOW_NOTIFICATIONS_KEY is not the notification service's NOTIFICATIONS_KEY_DEVFLOW"
  fi
else
  current=test_start_takes_another_origin
  fail "the start with DEVFLOW=1 and an origin never was ready"
fi
stop_platform
stop_started

# --- A seed that fails fails the start --------------------------------------------------------
if [ -n "$seed_stub" ]; then
  current=a_seed_that_fails_fails_the_start
  printf '#!/usr/bin/env bash\necho "the seed fails"\nexit 3\n' > demo/seed
  echo "== start with DEVFLOW=1 and a seed that fails, log $work/failing-seed.log"
  setsid env -i HOME="$HOME" PATH="$PATH" LANG=C.UTF-8 DEVFLOW_CACHE_DIR="$cache" DEVFLOW=1 \
    DEVFLOW_ORIGIN="$origin" bash .devflow/start.sh > "$work/failing-seed.log" 2>&1 < /dev/null &
  start_pid="$!"
  timeout 1200 tail --pid="$start_pid" -f /dev/null
  wait "$start_pid"
  code=$?
  start_pid=""
  if [ "$code" != 0 ] && grep -q 'the seed fails' "$work/failing-seed.log" &&
    ! grep -q '^start: ready at ' "$work/failing-seed.log"; then
    pass "the start exited with $code and never said it was ready"
  else
    fail "the start exited with $code; its log ends: $(tail -n 5 "$work/failing-seed.log")"
  fi
  rm -rf demo
  seed_stub=""
fi

# --- Without DEVFLOW and without an origin, as before ---------------------------------------
echo "== start as before, log $work/before.log"
if start_platform "$work/before.log"; then
  current=test_start_without_an_origin_is_as_before
  if grep -q '^start: ready at http://localhost:8000$' "$work/before.log" &&
    [ "$(curl -s -o /dev/null -w '%{http_code}' http://localhost:8000/login)" = 200 ]; then
    pass "the platform answers at http://localhost:8000"
  else
    fail "http://localhost:8000/login did not answer 200"
  fi
  # The services check against http://localhost:8000, so a post from it gets past the origin check
  # to the login itself, and one from the copy's origin does not.
  got="$(log_in http://localhost:8000 http://localhost:8000)"
  [ "${got%% *}" != 403 ] && pass "a post from http://localhost:8000 passes the origin check" \
    || fail "a post from http://localhost:8000 was refused: $got"
  got="$(log_in http://localhost:8000 "$origin")"
  [ "${got%% *}" = 403 ] && pass "a post from another origin is refused" \
    || fail "a post from $origin answered $got, not 403"
  if grep -q '^== start .*seed\|demo/seed' "$work/before.log"; then
    fail "the seed ran without DEVFLOW=1"
  fi

  current=test_the_account_is_made_only_with_DEVFLOW_set
  if grep -q '^== the account ' "$work/before.log"; then
    fail "without DEVFLOW=1 the start's log says it made an account"
  fi
  got="$(log_in http://localhost:8000 http://localhost:8000)"
  case "$got" in
    "303 "*) fail "without DEVFLOW=1 there is an account $user" ;;
    *) pass "without DEVFLOW=1 logging in as $user answers $got" ;;
  esac

  current="a copy with an https origin sends real Web Push"
  push="$(listener_env 8086 NOTIFICATIONS_PUSH)"
  if [ "$push" = fake ] && [ -z "$(listener_env 8086 NOTIFICATIONS_VAPID_KEY)" ]; then
    pass "without an https origin the notification service fakes Web Push, with no VAPID key"
  else
    fail "without an https origin the notification service was given NOTIFICATIONS_PUSH=${push:-nothing}, not fake"
  fi
else
  current=test_start_without_an_origin_is_as_before
  fail "the start as before never was ready"
fi
stop_platform

echo
if [ "$failures" = 0 ]; then
  echo "start.test.sh: passed"
  exit 0
fi
echo "start.test.sh: $failures failed"
exit 1
