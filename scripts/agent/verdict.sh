#!/usr/bin/env bash
# Prints the reviewer's latest verdict on a pull request.
#
#   bash scripts/agent/verdict.sh <pr-number> [<head sha>]
#
# One line: `<approve|changes|none> <sha|0> <count of changes verdicts> <created_at|->`.
# A verdict is a PR comment by mac-mini-agent whose first line is exactly the marker
#   <!-- verdict: approve sha=<40 lowercase hex> -->   or   <!-- verdict: changes sha=<40 lowercase hex> -->
# and the newest such comment (by created_at) is the verdict, printed with its sha and its created_at exactly as
# GitHub returns it. Anything else is ignored: other authors, a marker on a later line (a quoting reply), a
# different word, a malformed sha, extra spaces or text, a trailing carriage return, and any comment that was
# edited (updated_at differs from created_at), since an edited verdict is not the one the reviewer wrote for
# that commit. With no verdict it prints `none 0 <count> -`. The count is every valid changes marker by mac-mini-agent, whatever its sha.
#
# An approve carries to the head given, which is then printed as the verdict's sha, when every commit from the head
# back along first parents to the approved commit is a clean merge of main: a merge with exactly two parents, whose
# first parent is the approved commit or a commit carried so, whose second parent is an ancestor of origin/main,
# and whose tree is exactly what `git merge-tree --write-tree <first> <second>` gives, with no conflict. The merge
# is recomputed, never trusted, so an edited merge, a resolved conflict, a merge of anything but main, or any
# commit of one parent carries nothing, and the approve keeps its own sha. The lines such a merge brings are
# main's, already merged there, and CI judges the combination on the merge commit. A changes verdict never
# carries. This runs in the git repository of the current directory, through its `origin`: a head it does not
# have is fetched from refs/pull/<pr>/head, and origin/main is fetched again only when a second parent is not on
# the copy it has, since main is never rewritten. Without a head, nothing is carried and git is not read.
# This line is what lets merge-gate.sh merge, so it fails closed: anything unreadable is an error, never a verdict.
# Exit codes: 0 ok, 1 GitHub or git error or unreadable response (nothing on stdout), 2 usage error.
set -euo pipefail

OWNER="Adamniels"
REPO_NAME="Personal-platform"
BOT="mac-mini-agent"
REMOTE="origin"
MAIN="refs/remotes/origin/main"

{ [ $# -eq 1 ] || [ $# -eq 2 ]; } && [[ "$1" =~ ^[1-9][0-9]*$ ]] && { [ $# -eq 1 ] || [[ "$2" =~ ^[0-9a-f]{40}$ ]]; } \
  || { echo "usage: verdict.sh <pr-number> [<head sha>]" >&2; exit 2; }
pr="$1"
head="${2:-}"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

fail() { echo "pr #$pr: $*" >&2; exit 1; }
# Git without the repository's hooks, as the runner calls it.
g() { git -c core.hooksPath=/dev/null "$@"; }

# --paginate prints one JSON array per page; jq -s joins them.
gh api "repos/$OWNER/$REPO_NAME/issues/$pr/comments" --paginate > "$tmp/comments.json" \
  || { echo "pr #$pr: could not read the comments" >&2; exit 1; }

# Captured before printing, so a jq failure prints nothing on stdout.
line="$(jq -s -r --arg bot "$BOT" '
  [ .[][]
    | select(.user.login == $bot and .updated_at != null and .updated_at == .created_at)
    | ((.body // "") | split("\n")[0]) as $first
    | ($first | capture("\\A<!-- verdict: (?<kind>approve|changes) sha=(?<sha>[0-9a-f]{40}) -->\\z")?) as $m
    | select($m != null)
    | {kind: $m.kind, sha: $m.sha, created_at, id} ]
  | sort_by([.created_at, .id]) as $v
  | ([$v[] | select(.kind == "changes")] | length) as $count
  | if ($v | length) == 0 then "none 0 \($count) -"
    else ($v[-1] | "\(.kind) \(.sha) \($count) \(.created_at)") end' "$tmp/comments.json")" \
  || { echo "pr #$pr: could not read the comments" >&2; exit 1; }

# on_main <sha>: true when the commit is an ancestor of origin/main, fetching main once when the copy here does not
# say so. Exits 1 when git cannot tell.
fetched_main=0
on_main() {
  local rc=0
  g merge-base --is-ancestor "$1" "$MAIN" 2> /dev/null || rc=$?
  [ "$rc" = 0 ] && return 0
  [ "$fetched_main" = 1 ] && { [ "$rc" = 1 ] && return 1; fail "git cannot tell whether $1 is on main"; }
  fetched_main=1
  g fetch -q --no-tags "$REMOTE" "+refs/heads/main:$MAIN" 2> "$tmp/fetch.err" || fail "could not fetch main: $(head -c 300 "$tmp/fetch.err")"
  on_main "$1"
}

# carried <approved sha> <head sha>: true when the approve carries to the head by the rule in the header, false when
# it does not. Exits 1 on any git error.
carried() {
  local approved="$1" c="$2" parents p1 p2 extra out rc tree
  if ! g cat-file -e "$c^{commit}" 2> /dev/null; then
    g fetch -q --no-tags "$REMOTE" "refs/pull/$pr/head" 2> "$tmp/fetch.err" \
      || fail "could not fetch the head of the pull request: $(head -c 300 "$tmp/fetch.err")"
    g cat-file -e "$c^{commit}" 2> /dev/null || fail "head $c is not in the repository after fetching the pull request"
  fi
  while [ "$c" != "$approved" ]; do
    parents="$(g rev-list --parents -n 1 "$c")" || fail "could not read the parents of $c"
    p1="" p2="" extra=""
    read -r _ p1 p2 extra <<<"$parents"
    [ -n "$p2" ] && [ -z "$extra" ] || return 1
    on_main "$p2" || return 1
    rc=0
    out="$(g merge-tree --write-tree "$p1" "$p2")" || rc=$?
    [ "$rc" = 1 ] && return 1
    [ "$rc" = 0 ] || fail "git merge-tree failed on $p1 and $p2 (exit $rc)"
    tree="$(g rev-parse "$c^{tree}")" || fail "could not read the tree of $c"
    [ "${out%%$'\n'*}" = "$tree" ] || return 1
    c="$p1"
  done
}

read -r kind sha count at <<<"$line"
if [ -n "$head" ] && [ "$kind" = approve ] && [ "$sha" != "$head" ] && carried "$sha" "$head"; then
  line="approve $head $count $at"
fi
echo "$line"
