#!/usr/bin/env bash
# Dev flow's start: the whole platform from this working copy, as e2e.yml starts it, behind a
# Caddy at http://localhost:8000, with a throwaway Postgres made fresh on every start, so only
# what the migrations create exists. Runs until it is ended, then stops what it started.
#
#   bash .devflow/start.sh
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

echo "start: logs in $logs"
pg_stop
free_ports || exit 1
write_infra_env || exit 1
pg_start || { echo "start: Postgres did not start"; exit 1; }
platform_up http://localhost:8000 http://localhost:8000 "$logs" || exit 1

# Until it is ended: wait returns early only for a trapped signal.
while :; do
  sleep 3600 &
  wait "$!"
done
