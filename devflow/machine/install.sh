#!/bin/sh
# Installs Dev flow's machine program, devflow-machine, on this Mac, as the user
# who runs it, and has the system keep it running, also after a restart. "Add a machine" on Dev
# flow's Machines tab shows the command that runs it, with Dev flow's address and a one-time code:
#
#   curl -fsSL '<address>/devflow/machine/install.sh' | sh -s -- '<address>' '<code>'
#
# It refuses a machine without docker on PATH, downloads the program for this machine from Dev
# flow, checks its SHA-256 against the one Dev flow sends with it, signs it ad hoc on macOS, which
# kills an unsigned arm64 binary, enrols the machine with the code, and installs it as a
# LaunchAgent. A failure stops it with what failed and leaves nothing half installed.
#
# POSIX sh, since it is piped to sh on macOS and Linux alike. Everything runs from main, at the
# end, so sh has read the whole script before it runs any of it: a download cut short runs
# nothing, and no command it starts can read the rest of the script from standard input. See
# "Installing it" in devflow/README.md.
set -eu

# The LaunchAgent's label.
label=devflow.machine

usage() {
  cat >&2 <<'EOF'
Usage:
  sh install.sh <address> <code>   install the machine program and enrol this machine with a code from "Add a machine" in Dev flow
EOF
  exit 2
}

say() { printf '%s\n' "$*"; }

# Stops with what failed; the EXIT trap then undoes what this run did.
fail() {
  printf 'devflow-machine: %s\n' "$*" >&2
  exit 1
}

# os, runtime: this machine's, of the three the program is published for.
platform() {
  os=$(uname -s)
  arch=$(uname -m)
  case "$os/$arch" in
    Darwin/arm64) runtime=osx-arm64 ;;
    *) fail "this machine is $os $arch, and the program runs on macOS arm64" ;;
  esac
}

# state, program and the service's files, where the program's own StateFolder puts its state:
# ~/Library/Application Support/devflow-machine/ on macOS.
paths() {
  case "${HOME:-}" in
    /*) ;;
    *) fail "HOME is not set to a full path, and the program keeps its state under it" ;;
  esac
  case "$os" in
    Darwin)
      state="$HOME/Library/Application Support/devflow-machine"
      plist="$HOME/Library/LaunchAgents/$label.plist"
      log="$HOME/Library/Logs/devflow-machine.log"
      ;;
    *) fail "this machine runs $os, and the program runs on macOS" ;;
  esac
  program="$state/devflow-machine"
}

# The text, escaped for an XML string, a plist's.
xml() { printf '%s' "$1" | sed -e 's/&/\&amp;/g' -e 's/</\&lt;/g' -e 's/>/\&gt;/g'; }

# Stops the service and removes it, when there is one; each step's failure ignored, since there
# may be nothing to stop.
remove_service() {
  case "$os" in
    Darwin)
      launchctl bootout "gui/$(id -u)/$label" > /dev/null 2>&1 || true
      rm -f "$plist"
      ;;
  esac
}

# Writes the service and starts it: `run`, started again when it fails but not when it exits 0,
# as a machine removed in Dev flow does, with this shell's PATH, so docker and its credential
# helper are found as they are here.
install_service() {
  case "$os" in
    Darwin)
      mkdir -p "$(dirname "$plist")" "$(dirname "$log")"
      cat > "$plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key>
  <string>$label</string>
  <key>ProgramArguments</key>
  <array>
    <string>$(xml "$program")</string>
    <string>run</string>
  </array>
  <key>RunAtLoad</key>
  <true/>
  <key>KeepAlive</key>
  <dict>
    <key>SuccessfulExit</key>
    <false/>
  </dict>
  <key>EnvironmentVariables</key>
  <dict>
    <key>PATH</key>
    <string>$(xml "$PATH")</string>
  </dict>
  <key>StandardOutPath</key>
  <string>$(xml "$log")</string>
  <key>StandardErrorPath</key>
  <string>$(xml "$log")</string>
</dict>
</plist>
EOF
      launchctl bootstrap "gui/$(id -u)" "$plist" || fail "launchctl could not start $plist"
      ;;
  esac
}

# Runs on every exit. Removes the download, and after a failure undoes this run: everything once
# the machine was enrolled, since the key and the service then belong to no working install, and
# the state folder on a machine that had none; a run again that failed before enrolling leaves
# the earlier install as it was.
cleanup() {
  status=$?
  rm -f "$download" "$headers" 2> /dev/null || true
  [ "$status" -eq 0 ] && return 0
  if [ "$enrolled" = true ]; then
    remove_service
    rm -rf "$state" 2> /dev/null || true
    if [ "$os" = Darwin ]; then rm -f "$log" 2> /dev/null || true; fi
    say "devflow-machine: nothing was installed. Remove the machine it enrolled on the Machines tab in Dev flow, and run the command again with a new code." >&2
  elif [ "$fresh" = true ]; then
    rm -rf "$state" 2> /dev/null || true
    say "devflow-machine: nothing was installed." >&2
  else
    say "devflow-machine: the program, key and service installed before are as they were." >&2
  fi
  return 0
}

install_program() {
  address=${1%/}
  code=$2
  case "$address" in
    http://* | https://*) ;;
    *) usage ;;
  esac
  platform
  paths
  command -v docker > /dev/null 2>&1 \
    || fail "Docker is needed, since the program runs the workers in it: install Docker Desktop on a Mac or Docker Engine on Linux, start it, and run this again"

  download=""
  headers=""
  enrolled=false
  fresh=true
  if [ -d "$state" ]; then fresh=false; fi
  trap cleanup EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM

  mkdir -p "$state"
  chmod 700 "$state"
  download=$(mktemp "$state/devflow-machine.XXXXXX")
  headers=$(mktemp "$state/headers.XXXXXX")
  url="$address/devflow/machine/devflow-machine-$runtime"
  say "Downloading the program for $runtime from $url"
  curl -fsSL -D "$headers" -o "$download" "$url" \
    || fail "could not download $url: check the address and that Dev flow answers there"

  # The last response's header, after any redirect, its name in any case.
  expected=$(tr -d '\r' < "$headers" | tr '[:upper:]' '[:lower:]' | sed -n 's/^x-devflow-sha256:[[:space:]]*//p' | tail -n 1)
  case "$expected" in
    "" | *[!0-9a-f]*) fail "Dev flow sent no SHA-256 with the program, so it cannot be checked" ;;
  esac
  [ "${#expected}" -eq 64 ] || fail "Dev flow sent no SHA-256 with the program, so it cannot be checked"
  actual=$(shasum -a 256 "$download" | cut -d ' ' -f 1)
  [ "$actual" = "$expected" ] \
    || fail "the program downloaded has the SHA-256 $actual, not the $expected Dev flow sent, so it was not run"

  chmod 755 "$download"
  if [ "$os" = Darwin ]; then
    codesign --force --sign - "$download" || fail "codesign could not sign the program"
  fi

  # Enrolled from the download, before it replaces anything, so a refused code leaves an earlier
  # install as it was. The program writes the key to machine.json beside it, mode 600.
  "$download" enroll "$address" "$code" < /dev/null \
    || fail "enrolling this machine failed, as said above"
  enrolled=true

  remove_service
  mv -f "$download" "$program"
  download=""
  install_service

  say "Installed the machine program in $program, enrolled with Dev flow at $address."
  case "$os" in
    Darwin)
      say "It runs as the LaunchAgent $label, $plist, started at login, and logs to $log."
      ;;
  esac
}

main() {
  case "${1:-}" in
    *)
      [ "$#" -eq 2 ] || usage
      install_program "$1" "$2"
      ;;
  esac
}

main "$@"
