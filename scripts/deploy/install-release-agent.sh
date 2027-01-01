#!/usr/bin/env bash
# Installs the release program, scripts/deploy/release-agent.sh, on the Mac mini that runs the
# hosted copy, as the LaunchAgent platform.release of the user who runs this, or removes it. See
# "Releasing from a page" in infra/hosted/README.md.
#
#   bash scripts/deploy/install-release-agent.sh install
#   bash scripts/deploy/install-release-agent.sh uninstall
#
# install makes the shared folder, ~/platform-releases/ unless PLATFORM_RELEASES_DIR says another,
# with mode 700, and writes ~/Library/LaunchAgents/platform.release.plist: /bin/bash running the
# clone's scripts/deploy/release-agent.sh, the clone ~/platform unless PLATFORM_CLONE says another,
# started at load, when the folder's `request` changes and every 60 seconds, with this shell's PATH,
# so docker and git are found as they are here, and its output in
# ~/Library/Logs/platform-release.log. It loads it as devflow-machine's install does, launchctl
# bootout, its failure ignored, then launchctl bootstrap gui/<uid>, so running it again replaces
# it. uninstall unloads and removes the LaunchAgent, and leaves the folder and the log.
#
# Written for bash 3.2, the one macOS ships.
set -uo pipefail

label=platform.release

usage() {
  echo "usage: bash scripts/deploy/install-release-agent.sh install | uninstall" >&2
  exit 2
}

fail() {
  echo "install-release-agent: $*" >&2
  exit 1
}

say() { echo "install-release-agent: $*"; }

# The text, escaped for an XML string, a plist's.
xml() { printf '%s' "$1" | sed -e 's/&/\&amp;/g' -e 's/</\&lt;/g' -e 's/>/\&gt;/g'; }

[ "$#" -eq 1 ] || usage
case "$1" in install | uninstall) ;; *) usage ;; esac

case "${HOME:-}" in
  /*) ;;
  *) fail "HOME is not set to a full path, and the LaunchAgent and its folder are under it" ;;
esac
command -v launchctl > /dev/null 2>&1 ||
  fail "launchctl is not on PATH: the release program is installed on macOS, on the Mac mini that runs the hosted copy"

dir="${PLATFORM_RELEASES_DIR:-$HOME/platform-releases}"
clone="${PLATFORM_CLONE:-$HOME/platform}"
plist="$HOME/Library/LaunchAgents/$label.plist"
log="$HOME/Library/Logs/platform-release.log"
domain="gui/$(id -u)"

if [ "$1" = uninstall ]; then
  launchctl bootout "$domain/$label" > /dev/null 2>&1 || true
  rm -f "$plist"
  say "removed the LaunchAgent $label, $plist"
  say "left $dir, the files the platform and the program shared, and the log, $log"
  exit 0
fi

case "$dir" in /*) ;; *) fail "PLATFORM_RELEASES_DIR, $dir, is not a full path" ;; esac
case "$clone" in /*) ;; *) fail "PLATFORM_CLONE, $clone, is not a full path" ;; esac
program="$clone/scripts/deploy/release-agent.sh"
[ -f "$program" ] || fail "$program does not exist: PLATFORM_CLONE, or ~/platform, must be the hosted copy's clone"

mkdir -p "$dir" || fail "could not make $dir"
chmod 700 "$dir" || fail "could not make $dir mode 700"
mkdir -p "$(dirname "$plist")" "$(dirname "$log")" || fail "could not make the folders of $plist and $log"

tmp_plist="$(mktemp "$plist.XXXXXX")" || fail "could not write $plist"
trap 'rm -f "$tmp_plist"' EXIT
cat > "$tmp_plist" << EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key>
  <string>$label</string>
  <key>ProgramArguments</key>
  <array>
    <string>/bin/bash</string>
    <string>$(xml "$program")</string>
  </array>
  <key>WatchPaths</key>
  <array>
    <string>$(xml "$dir/request")</string>
  </array>
  <key>StartInterval</key>
  <integer>60</integer>
  <key>RunAtLoad</key>
  <true/>
  <key>EnvironmentVariables</key>
  <dict>
    <key>PATH</key>
    <string>$(xml "$PATH")</string>
    <key>PLATFORM_RELEASES_DIR</key>
    <string>$(xml "$dir")</string>
    <key>PLATFORM_CLONE</key>
    <string>$(xml "$clone")</string>
  </dict>
  <key>StandardOutPath</key>
  <string>$(xml "$log")</string>
  <key>StandardErrorPath</key>
  <string>$(xml "$log")</string>
</dict>
</plist>
EOF
chmod 644 "$tmp_plist" || fail "could not write $plist"

launchctl bootout "$domain/$label" > /dev/null 2>&1 || true
mv -f "$tmp_plist" "$plist" || fail "could not write $plist"
launchctl bootstrap "$domain" "$plist" || fail "launchctl could not load $plist"

say "installed the LaunchAgent $label, $plist, running $program"
say "it starts when $dir/request changes and every 60 seconds, and logs to $log"
