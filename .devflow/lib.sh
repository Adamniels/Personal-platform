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

# The ports the platform holds: Postgres, every service, and Caddy's, 8009 the one a start makes
# its account through.
platform_ports() { echo 5432; bash scripts/dev/services.sh ports; echo 9443 9080 8000 8009; }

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

# write_infra_env [web]: infra/.env, which services.sh reads every database password and setting
# from, as e2e.yml writes it, one throwaway per password variable the manifest names; and the
# notification service's settings, see "Settings" in notifications/README.md: each source's key,
# made for this run alone, since a copy of a feature can be reached by others, and which services.sh
# also gives Dev flow as its own; and how it pushes, fake, in memory, or with `web` real Web Push,
# signed with a VAPID key made for this run alone.
write_infra_env() {
  local var push="${1:-fake}"
  {
    echo "POSTGRES_PASSWORD=$SUPERUSER_PASSWORD"
    for var in $(bash scripts/dev/services.sh password-vars); do
      echo "$var=$(pw "$var")"
    done
    for var in NOTIFICATIONS_KEY_DEVFLOW NOTIFICATIONS_KEY_BACKUP NOTIFICATIONS_KEY_RELEASE; do
      echo "$var=ntf_$(openssl rand -hex 24)"
    done
    echo "NOTIFICATIONS_PUSH=$push"
    if [ "$push" = web ]; then
      echo "NOTIFICATIONS_VAPID_KEY=$(openssl ecparam -name prime256v1 -genkey -noout -outform DER | base64 | tr -d '\n')"
    fi
  } > infra/.env
}

# infra_env_value <variable>: its value in infra/.env, for a caller to hand on, never print.
infra_env_value() { grep "^$1=" infra/.env | tail -n 1 | cut -d= -f2-; }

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

# platform_up <origin> <site address> <log folder> [--built] [--migrated] [--reach <url>]: the
# platform as e2e.yml starts it, with Postgres already up: every frontend built (unless --built),
# Core/.env written with a fresh key, every service migrated (unless --migrated) and started in the
# background, every health path answering 200 on its service's own port within six minutes, the
# first start compiling the core and the C# services, and only then Caddy started at the site
# address, see caddy_up. Every service checks a change against the origin, which is the site
# address too unless Caddy answers there for any host, such as http://:8000 behind a copy's
# Tailscale node; --reach is then where this machine reaches that Caddy, the origin by default.
# Caddy starts last so the origin answers nothing until every service does: Dev flow's worker takes
# its pictures once the origin's root answers, and with Caddy first the core answered while Dev flow
# still started, so a picture of /devflow was Caddy's empty 502. Fails with each service's log tail
# when one never answers.
platform_up() {
  local origin="$1" site="$2" logs="$3" built="" migrated="" reach="$1" var name health_path up port
  local -a direct
  shift 3
  while [ "$#" -gt 0 ]; do
    case "$1" in
      --built) built=1 ;;
      --migrated) migrated=1 ;;
      --reach) reach="${2:?platform_up: --reach needs a url}"; shift ;;
      *) echo "platform_up: $1?" >&2; return 1 ;;
    esac
    shift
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
  if [ -z "$migrated" ]; then
    for name in $(bash scripts/dev/services.sh names); do
      run bash scripts/dev/services.sh run "$name" migrate || return 1
    done
  fi
  for name in $(bash scripts/dev/services.sh names); do
    start_bg "$name" "$logs/service-$name.log" bash scripts/dev/services.sh run "$name" start
  done
  # Each health path on its service's own port, then, in caddy_up, the same paths through Caddy.
  direct=()
  while read -r port health_path; do
    direct+=("http://127.0.0.1:$port$health_path")
  done < <(jq -r '.services[] | select(.health != null) | "\(.port) \(.health)"' infra/services.json)
  up=false
  for _ in $(seq 1 180); do
    all_answer "${direct[@]}" && up=true && break
    sleep 2
  done
  if [ "$up" != true ]; then
    platform_logs "$logs" "at $origin"
    return 1
  fi
  caddy_up "$site" "$reach" "$logs" || return 1
  echo "== the platform is up at $origin"
}

# caddy_up <site address> <url> <log folder>: Caddy started at the site address, in front of the
# services already up, until every health path answers 200 through it at the url, where this
# machine reaches it, within 30 seconds. Its Caddyfile and log are named for the site's port, such
# as caddy-8000.log, so a start may run two.
caddy_up() {
  local site="$1" reach="$2" logs="$3" health_path up name
  local -a proxied
  name="caddy-${site##*:}"
  caddyfile "$site" "$logs/$name.Caddyfile" || return 1
  start_bg "$name" "$logs/$name.log" caddy run --adapter caddyfile --config "$logs/$name.Caddyfile"
  proxied=()
  while read -r health_path; do
    proxied+=("$reach$health_path")
  done < <(jq -r '.services[] | select(.health != null) | .health' infra/services.json)
  up=false
  for _ in $(seq 1 30); do
    all_answer "${proxied[@]}" && up=true && break
    sleep 1
  done
  if [ "$up" != true ]; then
    platform_logs "$logs" "through Caddy at $reach"
    return 1
  fi
}

# platform_logs <log folder> <where>: says the platform never answered there, then the tail of
# each Caddy's log and each service's.
platform_logs() {
  local logs="$1" name file
  echo "the platform never answered 200 on every health path $2; the logs end:"
  for file in "$logs"/caddy-*.log; do
    [ -f "$file" ] || continue
    echo "--- ${file##*/}"
    tail -n 30 "$file"
  done
  for name in $(bash scripts/dev/services.sh names); do
    echo "--- $name"
    tail -n 30 "$logs/service-$name.log" 2> /dev/null
  done
}

# The made up account a start with DEVFLOW=1 makes, which a copy of a feature is tried with: no
# secret, and never one, since it is shown to whoever tries the copy. It lives in
# .devflow/project.json's login, which the card "Try it" shows; these are the fallback
# login_user and login_password give for a project.json that names none.
DEMO_LOGIN_USER=demo@example.com
DEMO_LOGIN_PASSWORD=try-it-before-merging
login_user() { jq -r --arg d "$DEMO_LOGIN_USER" '.login.user // $d' .devflow/project.json; }
login_password() { jq -r --arg d "$DEMO_LOGIN_PASSWORD" '.login.password // $d' .devflow/project.json; }

# make_account <url> <origin>: login_user's account, with login_password, made an account of the
# platform, as a person makes one: an invite from the core's own command, then the registration
# form posted from the origin to the platform at the url. For a start with DEVFLOW=1 only, whose
# Postgres is fresh. The code reaches curl on its stdin, never as an argument; the password is made
# up and no secret.
make_account() {
  local url="$1" origin="$2" user password code answer
  user="$(login_user)" && password="$(login_password)" || return 1
  code="$(cd Core && cargo run --locked -q -- invite 2> /dev/null)" || {
    echo "devflow: the core made no invite" >&2
    return 1
  }
  answer="$(printf '%s' "$code" | curl -s -o /dev/null -w '%{http_code} %{redirect_url}' -X POST "$url/register" \
    -H "Origin: $origin" --data-urlencode code@- --data-urlencode "email=$user" --data-urlencode "password=$password")"
  case "$answer" in
    "303 "*/login) echo "== the account $user is made" ;;
    *) echo "devflow: registering $user answered $answer, not 303 to /login" >&2; return 1 ;;
  esac
}
