# Shared by .devflow/check.sh and .devflow/start.sh, sourced from the repository's top: the tools'
# environment, a throwaway Postgres, and the platform started as e2e.yml starts it, behind Caddy,
# without containers. Every password here is a throwaway for a database that lives as long as the
# run. Needs bash, from the recipe, .devflow/Dockerfile.

root="$(pwd -P)"
cache="${DEVFLOW_CACHE_DIR:-$HOME/.cache/devflow}"
mkdir -p "$cache" || { echo "devflow: cannot create $cache" >&2; exit 1; }

# The recipe's tools, and every download and incremental build kept in the cache. The worker's
# environment is built from nothing, so each is set here rather than in the recipe.
export RUSTUP_HOME=/opt/rustup
export CARGO_HOME="$cache/cargo"
export CARGO_TARGET_DIR="$cache/cargo-target"
export UV_PYTHON_INSTALL_DIR=/opt/uv-python
export UV_CACHE_DIR="$cache/uv"
export UV_LOCKED=1
export npm_config_cache="$cache/npm"
export NUGET_PACKAGES="$cache/nuget"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export PLAYWRIGHT_BROWSERS_PATH="$cache/ms-playwright"
export PATH="$CARGO_HOME/bin:/opt/cargo/bin:/usr/lib/postgresql/18/bin:${PATH:-/usr/local/bin:/usr/bin:/bin}"

run_dir="$cache/run"
mkdir -p "$run_dir"
started=()

# run <command...>: logs the command line, then runs it. Never pass a secret as an argument.
run() { echo "== $* (in ${PWD#"$root"/})" >&2; "$@"; }

# pw <variable>: the throwaway password for one of infra/services.json's password variables.
pw() { printf 'ci-only-%s' "$(printf '%s' "$1" | tr '[:upper:]_' '[:lower:]-')"; }
SUPERUSER_PASSWORD=ci-only-superuser
admin_url() { printf 'postgres://postgres:%s@127.0.0.1:5432/postgres' "$SUPERUSER_PASSWORD"; }

# The ports the platform holds: Postgres, every service, and Caddy's.
platform_ports() { echo 5432; bash scripts/dev/services.sh ports; echo 9443 9080 8000; }

# free_ports: stops whatever of this user's still listens on a platform port, such as a start
# left running by the agent or a check that was ended, and fails when a port stays held.
free_ports() {
  local port pid
  for port in $(platform_ports); do
    for pid in $(lsof -ti "tcp:$port" -sTCP:LISTEN 2> /dev/null); do
      kill "$pid" 2> /dev/null
    done
    for _ in $(seq 1 20); do
      [ -z "$(lsof -ti "tcp:$port" -sTCP:LISTEN 2> /dev/null)" ] && break
      sleep 0.5
    done
    if [ -n "$(lsof -ti "tcp:$port" -sTCP:LISTEN 2> /dev/null)" ]; then
      echo "devflow: port $port is still held" >&2
      return 1
    fi
  done
}

# write_infra_env: infra/.env, which services.sh reads every database password from, as e2e.yml
# writes it, one throwaway per variable the manifest names.
write_infra_env() {
  local var
  {
    echo "POSTGRES_PASSWORD=$SUPERUSER_PASSWORD"
    for var in $(bash scripts/dev/services.sh password-vars); do
      echo "$var=$(pw "$var")"
    done
  } > infra/.env
}

# pg_start: a throwaway Postgres 18 on 127.0.0.1:5432, its superuser postgres, then every script of
# infra/postgres/initdb/ in order, as the postgres image runs them at its first start.
pg_dir=""
pg_start() {
  local script
  pg_dir="$(mktemp -d /tmp/devflow-pg.XXXXXX)" || return 1
  echo "$pg_dir" > "$run_dir/postgres"
  printf '%s\n' "$SUPERUSER_PASSWORD" > "$pg_dir/pw"
  initdb -D "$pg_dir/data" -U postgres --pwfile="$pg_dir/pw" --auth-local=trust \
    --auth-host=scram-sha-256 --encoding=UTF8 --locale=en_US.UTF-8 > "$pg_dir/initdb.log" 2>&1 \
    || { cat "$pg_dir/initdb.log"; return 1; }
  pg_ctl -D "$pg_dir/data" -l "$pg_dir/postgres.log" -w -t 60 \
    -o "-c listen_addresses=127.0.0.1 -c port=5432 -c unix_socket_directories=$pg_dir -c max_connections=200 -c fsync=off -c synchronous_commit=off -c full_page_writes=off" \
    start || { tail -n 40 "$pg_dir/postgres.log"; return 1; }
  for script in infra/postgres/initdb/*.sh; do
    echo "== $script"
    (
      set -a
      . infra/.env
      set +a
      export PGHOST=127.0.0.1 PGPORT=5432 PGPASSWORD="$SUPERUSER_PASSWORD" POSTGRES_USER=postgres POSTGRES_DB=postgres
      bash "$script"
    ) || return 1
  done
}

pg_stop() {
  local dir
  dir="${pg_dir:-$(cat "$run_dir/postgres" 2> /dev/null)}"
  if [ -n "$dir" ] && [ -d "$dir/data" ]; then
    pg_ctl -D "$dir/data" -m immediate stop > /dev/null 2>&1
    rm -rf "$dir"
  fi
  rm -f "$run_dir/postgres"
}

# caddyfile <site address> <file>: infra/Caddyfile for this machine, where Caddy runs beside the
# services rather than in a container: the services on 127.0.0.1, the design folder from the
# repository, no admin endpoint, unprivileged ports, and the site at the given address in place of
# platform.test. Fails when the Caddyfile no longer has the shape this rewrites.
caddyfile() {
  local site="$1" file="$2"
  sed -e 's#host\.docker\.internal#127.0.0.1#g' \
    -e "s#/srv#$root#g" \
    -e "s#^platform\\.test {#$site {#" \
    -e 's#^\([[:space:]]*\)skip_install_trust#\1skip_install_trust\n\1admin off\n\1http_port 9080\n\1https_port 9443\n\1auto_https disable_redirects#' \
    infra/Caddyfile > "$file" || return 1
  case "$site" in
    http://*) sed -i '/^[[:space:]]*tls internal[[:space:]]*$/d' "$file" ;;
  esac
  if ! grep -q "^$site {" "$file" || ! grep -q 'admin off' "$file" ||
    grep -q 'host\.docker\.internal\|^platform\.test' "$file"; then
    echo "devflow: infra/Caddyfile no longer has the shape .devflow/lib.sh rewrites" >&2
    return 1
  fi
}

# build_frontends: every frontend frontends.sh lists, installed and built, as e2e.yml does.
build_frontends() {
  local dir
  for dir in $(bash scripts/ci/frontends.sh); do
    (cd "$dir" && run npm ci && run npm run build) || return 1
  done
}

# start_bg <name> <log> <command...>: starts the command in its own session, so stop_started ends
# it and every process it starts.
start_bg() {
  local name="$1" log="$2"
  shift 2
  echo "== start $name, log $log"
  setsid "$@" > "$log" 2>&1 < /dev/null &
  started+=("$!")
}

stop_started() {
  local pid
  for pid in "${started[@]+"${started[@]}"}"; do
    kill -- "-$pid" 2> /dev/null || kill "$pid" 2> /dev/null
  done
  started=()
}

# all_answer <url...>: whether every url answers 200.
all_answer() {
  local url
  for url in "$@"; do
    [ "$(curl -ks -o /dev/null -w '%{http_code}' "$url")" = 200 ] || return 1
  done
}

# platform_up <origin> <site address> <log folder> [--built] [--migrated]: the platform as e2e.yml
# starts it, with Postgres already up: every frontend built (unless --built), Core/.env written with
# a fresh key, every service migrated (unless --migrated) and started in the background, every
# health path answering 200 on its service's own port within six minutes, the first start compiling
# the core and the C# services, and only then Caddy started and every health path answering 200
# through it. Caddy starts last so the origin answers nothing until every service does: Dev flow's
# worker takes its pictures once the origin's root answers, and with Caddy first the core answered
# while Dev flow still started, so a picture of /devflow was Caddy's empty 502. Fails with each
# service's log tail when one never answers.
platform_up() {
  local origin="$1" site="$2" logs="$3" built="" migrated="" var name health_path up port
  local -a direct proxied
  for var in "${@:4}"; do
    case "$var" in --built) built=1 ;; --migrated) migrated=1 ;; *) echo "platform_up: $var?" >&2; return 1 ;; esac
  done
  export SQLX_OFFLINE=true
  # Each service checks every change against the origin the browser sends, this one here.
  for var in $(jq -r '.services[] | .public_origin // empty' infra/services.json); do
    export "$var=$origin"
  done
  [ -n "$built" ] || build_frontends || return 1
  {
    echo CORE_LISTEN_ADDR=127.0.0.1:8080
    echo "CORE_PUBLIC_ORIGIN=$origin"
    echo "CORE_APP_DATABASE_URL=postgres://core_app:$(pw CORE_APP_PASSWORD)@127.0.0.1:5432/core"
  } > Core/.env
  (cd Core && run cargo run --locked -q -- keygen >> .env) || return 1
  caddyfile "$site" "$logs/Caddyfile" || return 1
  if [ -z "$migrated" ]; then
    for name in $(bash scripts/dev/services.sh names); do
      run bash scripts/dev/services.sh run "$name" migrate || return 1
    done
  fi
  for name in $(bash scripts/dev/services.sh names); do
    start_bg "$name" "$logs/service-$name.log" bash scripts/dev/services.sh run "$name" start
  done
  # Each health path on its service's own port, then the same paths through Caddy.
  direct=() proxied=()
  while read -r port health_path; do
    direct+=("http://127.0.0.1:$port$health_path")
    proxied+=("$origin$health_path")
  done < <(jq -r '.services[] | select(.health != null) | "\(.port) \(.health)"' infra/services.json)
  up=false
  for _ in $(seq 1 180); do
    all_answer "${direct[@]}" && up=true && break
    sleep 2
  done
  if [ "$up" = true ]; then
    start_bg caddy "$logs/caddy.log" caddy run --adapter caddyfile --config "$logs/Caddyfile"
    up=false
    for _ in $(seq 1 30); do
      all_answer "${proxied[@]}" && up=true && break
      sleep 1
    done
  fi
  if [ "$up" != true ]; then
    echo "the platform never answered 200 on every health path at $origin; the logs end:"
    for name in caddy $(bash scripts/dev/services.sh names); do
      echo "--- $name"
      tail -n 30 "$logs/service-$name.log" 2> /dev/null || tail -n 30 "$logs/$name.log" 2> /dev/null
    done
    return 1
  fi
  echo "== the platform is up at $origin"
}
