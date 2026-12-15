#!/usr/bin/env bash
# Tests of root-processes.sh, the reading behind check.sh's no_container_runs_as_root, with a fake
# `docker` on PATH that answers `docker top <id>` from prepared readings, one file per reading. It
# needs no Docker; check.sh runs it after agree.test.sh.
# Run: bash infra/hosted/tests/root-processes.test.sh
# Each case prints `ok <name>` or `FAIL <name>`, and the script exits non zero if any failed.
# Written for bash 3.2, the one macOS ships.
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
pass=0
fail=0

ok() { echo "ok   $1"; pass=$((pass + 1)); }
bad() { echo "FAIL $1"; [ -n "${2:-}" ] && echo "     $2"; fail=$((fail + 1)); }

# The fake docker: `docker top <id> ...` prints readings/<id>.<n>, n counting that id's calls from
# 1, and exits 1 when there is no such file; every call is logged in calls.
mkdir -p "$tmp/bin"
cat > "$tmp/bin/docker" << 'EOF'
#!/usr/bin/env bash
echo "$*" >> "$FAKE_DOCKER/calls"
[ "${1:-}" = top ] || exit 2
n=$(($(grep -c "^top $2 " "$FAKE_DOCKER/calls")))
[ -f "$FAKE_DOCKER/readings/$2.$n" ] || { echo "Error: No such container: $2"; exit 1; }
cat "$FAKE_DOCKER/readings/$2.$n"
EOF
chmod +x "$tmp/bin/docker"

# reading <id> <n> <"pid uid" lines...>: the n-th reading of a container, under docker top's header.
reading() {
  local id="$1" n="$2"
  shift 2
  mkdir -p "$FAKE_DOCKER/readings"
  { echo "PID UID"; for line in "$@"; do echo "$line"; done; } > "$FAKE_DOCKER/readings/$id.$n"
}

# fresh: an empty fake docker for one case.
fresh() {
  FAKE_DOCKER="$(mktemp -d "$tmp/case.XXXXXX")"
  export FAKE_DOCKER
  : > "$FAKE_DOCKER/calls"
}

# check <services...>: runs the reading with the fake docker and no wait, its stdout in $out, its
# exit code in $code.
check() {
  out="$(PATH="$tmp/bin:$PATH" ROOT_PROCESSES_WAIT=0 bash "$here/root-processes.sh" "$@" 2> "$FAKE_DOCKER/stderr")"
  code=$?
}

reads() { grep -c "^top $1 " "$FAKE_DOCKER/calls"; }

fresh
reading pg 1 "100 999" "101 999" "250 0"
reading pg 2 "100 999" "101 999"
check postgres=pg
if [ "$code" = 0 ] && [ -z "$out" ] && [ "$(reads pg)" = 2 ]; then
  ok "a root process seen once is no failure"
else
  bad "a root process seen once is no failure" "exit $code, out '$out', $(reads pg) readings"
fi

fresh
reading pg 1 "100 999" "250 0"
reading pg 2 "100 999" "250 0"
check postgres=pg
if [ "$code" = 1 ] && [ "$out" = "postgres:uid-0-pid-250" ]; then
  ok "a root process that stays fails"
else
  bad "a root process that stays fails" "exit $code, out '$out'"
fi

fresh
reading pg 1 "100 999" "250 0"
reading pg 2 "100 999" "260 0"
check postgres=pg
if [ "$code" = 0 ] && [ -z "$out" ]; then
  ok "another root process in the second reading is no failure"
else
  bad "another root process in the second reading is no failure" "exit $code, out '$out'"
fi

fresh
reading core 1
check core=core
if [ "$code" = 1 ] && [ "$out" = "core:no-process" ]; then
  ok "a container with no process fails"
else
  bad "a container with no process fails" "exit $code, out '$out'"
fi

fresh
reading core 1 "300 1000" "301 1000"
check core=core
if [ "$code" = 0 ] && [ -z "$out" ] && [ "$(reads core)" = 1 ] && grep -q "core runs as uid 1000" "$FAKE_DOCKER/stderr"; then
  ok "a service with no root process is read once"
else
  bad "a service with no root process is read once" "exit $code, out '$out', $(reads core) readings"
fi

fresh
reading core 1 "300 1000"
check core=core brain= review=gone
if [ "$code" = 1 ] && [ "$out" = "brain:not-running review:Error:_No_such_container:_gone_" ]; then
  ok "a service not running or not read fails, and the others are still read"
else
  bad "a service not running or not read fails, and the others are still read" "exit $code, out '$out'"
fi

echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
