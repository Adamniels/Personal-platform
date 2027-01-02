#!/usr/bin/env bash
# Dev flow's start: the whole platform from this working copy, as e2e.yml starts it, behind a
# Caddy on port 8000, with a throwaway Postgres made fresh on every start, so only what the
# migrations create exists. Runs until it is ended, then stops what it started. Says
# `start: ready at <origin>` once it may be opened. Dev flow in it always fakes GitHub, as the end to
# end tests run it, whatever the environment says: no GitHub App, no request to GitHub.
#
#   bash .devflow/start.sh
#
# The origin. DEVFLOW_ORIGIN, when set, is the origin every service checks a change against, such
# as https://try.tailnet.ts.net, the address of a copy of a feature, and Caddy answers on port 8000
# for any host, since the copy's Tailscale node in front of it sends the address's own name. The
# core's cookies need https there, which the address has. Without it, http://localhost:8000 and
# only that host, as before, which project.json's url and the pictures use.
#
# The account, with DEVFLOW=1 only: login_user and login_password in lib.sh, demo@example.com, made
# with an invite from the core's own command and the registration the platform has, so whoever tries
# the copy logs in with it. Then demo/seed, when the file is there and may be run, fills it, see
# "Trying a feature" in devflow/README.md for what it is given. Both go through a Caddy of their own
# on port 8009, before the one on port 8000 starts, so the copy answers only once it is filled; a
# seed that fails fails the start, so nobody tries a half filled copy.
#
# Notifications. The notification service's sources' keys are made for each start, see
# write_infra_env in lib.sh, and demo/seed is given Dev flow's as DEMO_NOTIFICATIONS_KEY. With
# DEVFLOW=1 and an https origin the service sends real Web Push, NOTIFICATIONS_PUSH=web, signed with
# a VAPID key made for this start, so the copy can be tried on a phone; otherwise it fakes it.
#
# The first start on a worker compiles the core and the C# services, so it takes minutes; later
# ones reuse the builds in DEVFLOW_CACHE_DIR.
set -uo pipefail

cd "$(dirname "$0")/.." || exit 1
. .devflow/lib.sh

logs="$(mktemp -d /tmp/devflow-start.XXXXXX)"
finish() {
  stop_started
  pg_stop
}
trap finish EXIT
trap 'exit 0' INT TERM

local_url=http://localhost:8000
origin="${DEVFLOW_ORIGIN:-$local_url}"
site="$local_url"
if [ -n "${DEVFLOW_ORIGIN:-}" ]; then
  # The form the core accepts, so a wrong one fails here, saying so, rather than in its log.
  if ! [[ "$origin" =~ ^https?://[a-z0-9]([a-z0-9.-]*[a-z0-9])?(:[1-9][0-9]{0,4})?$ ]]; then
    echo "start: DEVFLOW_ORIGIN '$origin' is not an origin like https://try.example.ts.net"
    exit 1
  fi
  site="http://:8000"
fi
seeding=""
[ "${DEVFLOW:-}" = 1 ] && seeding=1
# Real Web Push only for a copy of a feature, with DEVFLOW=1 at an https origin, which a phone can
# subscribe from, signed with a key made for this start; everywhere else it is faked in memory. See
# "Settings" in notifications/README.md.
push=fake
[ -n "$seeding" ] && [[ "$origin" == https://* ]] && push=web

# The fake code host, and nothing of GitHub's, whatever the caller's environment holds.
export DEVFLOW_CODE_HOST=fake
for var in $(compgen -e | grep '^DEVFLOW_GITHUB_'); do unset "$var"; done

echo "start: logs in $logs, the origin $origin"
pg_stop
free_ports || exit 1
write_infra_env "$push" || exit 1
pg_start || { echo "start: Postgres did not start"; exit 1; }
if [ -n "$seeding" ]; then
  # The services and the seed's own Caddy, then the account and the seed, then Caddy on port 8000.
  platform_up "$origin" http://:8009 "$logs" --reach http://localhost:8009 || exit 1
  seed_caddy="${started[${#started[@]} - 1]}"
  make_account http://localhost:8009 "$origin" || exit 1
  if [ -x demo/seed ]; then
    echo "== demo/seed"
    DEMO_ORIGIN="$origin" DEMO_URL=http://localhost:8009 \
      DEMO_USER="$(login_user)" \
      DEMO_PASSWORD="$(login_password)" \
      DEMO_NOTIFICATIONS_KEY="$(infra_env_value NOTIFICATIONS_KEY_DEVFLOW)" \
      demo/seed || { echo "start: demo/seed failed, so the copy is not started"; exit 1; }
  fi
  kill -- "-$seed_caddy" 2> /dev/null
  caddy_up "$site" "$local_url" "$logs" || exit 1
else
  platform_up "$origin" "$site" "$logs" --reach "$local_url" || exit 1
fi
echo "start: ready at $origin"

# Until it is ended: wait returns early only for a trapped signal.
while :; do
  sleep 3600 &
  wait "$!"
done
