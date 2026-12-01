#!/usr/bin/env bash
# Offline tests for merge-gate.sh. A fake `gh` on PATH serves a canned pull request, its changed files, check
# runs, PR comments and slice issue, applying any --jq expression with jq as gh would, and logs every call, so no test touches GitHub.
# The real verdict.sh reads the fake comments; board.sh is faked (AGENT_SCRIPTS) and logs into the same log.
# Run: bash scripts/agent/merge-gate.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/bin" "$tmp/scripts" "$tmp/data"

# Fixtures in $FAKE_DATA: pr.json (gh pr view), files.json (the PR's changed files), checks-<sha>.json (check
# runs of that commit, default none), comments.json (PR comments), compare.json (the compare of main with the head,
# default behind by 0), issue-<n>.json (page 1 of the GraphQL issue
# read; a missing file is a GraphQL error) and issue-<n>-2.json (page 2, served only with --paginate). FAKE_FAIL=<pattern> makes any call whose
# arguments match the shell pattern fail; FAKE_MERGE_FAILS=1 makes the merge fail.
cat > "$tmp/bin/gh" <<'FAKE'
#!/usr/bin/env bash
echo "$*" >> "$FAKE_GH_LOG"
if [ -n "${FAKE_FAIL:-}" ]; then
  case "$*" in $FAKE_FAIL) echo "HTTP 502: Bad Gateway" >&2; exit 1 ;; esac
fi
jqexpr="" prev=""
for a in "$@"; do [ "$prev" = --jq ] && jqexpr="$a"; prev="$a"; done
serve() { if [ -n "$jqexpr" ]; then jq -r "$jqexpr" "$1"; else cat "$1"; fi; }
case "$*" in
  "pr view 7 "*) serve "$FAKE_DATA/pr.json" ;;
  "api repos/Adamniels/Personal-platform/commits/"*"/check-runs"*)
    sha="${2#repos/Adamniels/Personal-platform/commits/}"; sha="${sha%%/*}"
    f="$FAKE_DATA/checks-$sha.json"
    [ -f "$f" ] || { echo '{"total_count":0,"check_runs":[]}' > "$FAKE_DATA/nochecks.json"; f="$FAKE_DATA/nochecks.json"; }
    serve "$f" ;;
  "api repos/Adamniels/Personal-platform/issues/7/comments --paginate") cat "$FAKE_DATA/comments.json" ;;
  "api repos/Adamniels/Personal-platform/pulls/7/files --paginate "*) serve "$FAKE_DATA/files.json" ;;
  "api repos/Adamniels/Personal-platform/compare/main..."*)
    [ -f "$FAKE_DATA/compare.json" ] || echo '{"behind_by":0,"ahead_by":1}' > "$FAKE_DATA/compare.json"
    serve "$FAKE_DATA/compare.json" ;;
  "api graphql "*"issue(number:"*)
    n="$(printf '%s' "$*" | sed -n 's/.*issue(number:\([0-9]*\)).*/\1/p')"
    f="$FAKE_DATA/issue-$n.json"
    [ -f "$f" ] || { echo "GraphQL: Could not resolve to an issue with the number of $n." >&2; exit 1; }
    serve "$f"
    case " $* " in *" --paginate "*) [ ! -f "$FAKE_DATA/issue-$n-2.json" ] || serve "$FAKE_DATA/issue-$n-2.json" ;; esac ;;
  "pr merge "*)
    if [ "${FAKE_MERGE_FAILS:-0}" = 1 ]; then echo "Pull request is not mergeable" >&2; exit 1; fi ;;
  "issue close "*)
    if [ "${FAKE_CLOSE_FAILS:-0}" = 1 ]; then echo "HTTP 502: Bad Gateway" >&2; exit 1; fi ;;
  *) echo "unexpected gh call: $*" >&2; exit 9 ;;
esac
FAKE
cat > "$tmp/scripts/board.sh" <<'FAKE'
#!/usr/bin/env bash
echo "board.sh $*" >> "$FAKE_GH_LOG"
echo "#$2: $3"
FAKE
ln -s "$here/verdict.sh" "$tmp/scripts/verdict.sh"
ln -s "$here/pr-slice.sh" "$tmp/scripts/pr-slice.sh"
chmod +x "$tmp/bin/gh" "$tmp/scripts/board.sh"
export PATH="$tmp/bin:$PATH" FAKE_GH_LOG="$tmp/log" FAKE_DATA="$tmp/data" AGENT_SCRIPTS="$tmp/scripts"
# Never reach the real, logged-in gh: if the fake is not first on PATH, stop before any test runs.
[ "$(command -v gh)" = "$tmp/bin/gh" ] || { echo "the fake gh is not first on PATH" >&2; exit 1; }

pass=0 fail=0
check() { # name, condition result
  if [ "$2" = 0 ]; then pass=$((pass + 1)); echo "ok   $1"; else fail=$((fail + 1)); echo "FAIL $1"; fi
}

# The head and an older commit are real, in a repository the gate runs inside, since verdict.sh walks from the
# head to an approved commit: $HEAD has one parent, $OLD, so it is not a clean merge of main. $CARRIED is a clean
# merge of main ($MAIN2) into $OLD.
printf '[init]\n\tdefaultBranch = main\n[user]\n\tname = t\n\temail = t@example.com\n[commit]\n\tgpgsign = false\n' > "$tmp/gitconfig"
export GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL="$tmp/gitconfig"
repo="$tmp/repo"
git init -q --bare -b main "$tmp/origin.git"; git init -q -b main "$repo"; git -C "$repo" remote add origin "$tmp/origin.git"
echo base > "$repo/a"; git -C "$repo" add a; git -C "$repo" commit -q -m base
git -C "$repo" switch -q -c 11-copy-change
echo slice > "$repo/b"; git -C "$repo" add b; git -C "$repo" commit -q -m slice; OLD="$(git -C "$repo" rev-parse HEAD)"
echo fix > "$repo/b"; git -C "$repo" commit -q -am fix; HEAD="$(git -C "$repo" rev-parse HEAD)"
git -C "$repo" switch -q main
echo main > "$repo/c"; git -C "$repo" add c; git -C "$repo" commit -q -m "main moves"; MAIN2="$(git -C "$repo" rev-parse HEAD)"
git -C "$repo" push -q origin main
CARRIED="$(git -C "$repo" commit-tree "$(git -C "$repo" merge-tree --write-tree "$OLD" "$MAIN2" | head -n1)" -p "$OLD" -p "$MAIN2" -m "Merge main into 11-copy-change")"
cd "$repo" || exit 1
SLICE=11

# pr [labels, comma separated] [slice, empty for none]: bot PR 7 into main, head $HEAD on branch "11-copy-change",
# linked by GitHub to the slice, whose body says "Closes #<slice>" (or closes nothing, without a slice).
pr() {
  jq -n -c --arg sha "$HEAD" --arg labels "${1:-}" --arg slice "${2-$SLICE}" \
    '{number: 7, state: "OPEN", headRefOid: $sha, headRefName: "11-copy-change", baseRefName: "main", isDraft: false,
      body: (if $slice == "" then "## Summary\n\nNo issue." else "## Summary\n\nCloses #\($slice)\n\n## Tasks" end),
      isCrossRepository: false, author: {login: "mac-mini-agent"}, changedFiles: 1,
      labels: [$labels | split(",")[] | select(. != "") | {name: .}],
      closingIssuesReferences: [$slice | select(. != "") |
        {number: tonumber, repository: {name: "Personal-platform", owner: {login: "Adamniels"}}}]}' > "$FAKE_DATA/pr.json"
}
# edit <file> <jq expression>: rewrites a fixture.
edit() { jq -c "$2" "$FAKE_DATA/$1" > "$FAKE_DATA/edit.tmp" && mv "$FAKE_DATA/edit.tmp" "$FAKE_DATA/$1"; }
# files <path>...: the PR's changed files (one entry per path; `old=>new` is a rename); sets changedFiles to match.
files() {
  local list='[]' f
  for f in "$@"; do
    case "$f" in
      *"=>"*) list="$(jq -c --arg o "${f%%=>*}" --arg n "${f#*=>}" '. + [{filename: $n, previous_filename: $o, status: "renamed"}]' <<<"$list")" ;;
      *) list="$(jq -c --arg n "$f" '. + [{filename: $n, status: "modified"}]' <<<"$list")" ;;
    esac
  done
  echo "$list" > "$FAKE_DATA/files.json"
  edit pr.json ".changedFiles = $#"
}
# checks <sha> [<name> <status> <conclusion> [--app <slug>]]...: the check runs of a commit, by GitHub Actions
# unless --app follows a run.
checks() {
  local sha="$1"; shift
  local runs='[]'
  while [ $# -ge 3 ]; do
    runs="$(jq -c --arg n "$1" --arg s "$2" --arg c "$3" --arg app github-actions \
      '. + [{name: $n, status: $s, conclusion: (if $c == "null" then null else $c end), app: {slug: $app}}]' <<<"$runs")"
    shift 3; [ $# -ge 1 ] && [ "$1" = --app ] && { runs="$(jq -c --arg app "$2" '.[-1].app.slug = $app' <<<"$runs")"; shift 2; }
  done
  jq -n -c --argjson r "$runs" '{total_count: ($r | length), check_runs: $r}' > "$FAKE_DATA/checks-$sha.json"
}
# verdict <approve|changes> <sha>: one verdict comment by the bot.
verdict() {
  jq -n -c --arg b "<!-- verdict: $1 sha=$2 -->
Review text." '[{id: 1, user: {login: "mac-mini-agent"}, created_at: "2026-11-01T10:00:00Z",
                 updated_at: "2026-11-01T10:00:00Z", body: $b}]' > "$FAKE_DATA/comments.json"
}
# risk <body of the slice issue>: an open issue written by the owner and never edited.
risk() {
  jq -n -c --arg b "$1" '{data: {repository: {issue: {state: "OPEN", body: $b, author: {login: "Adamniels"},
    userContentEdits: {pageInfo: {hasNextPage: false, endCursor: null}, nodes: []}}}}}' > "$FAKE_DATA/issue-$SLICE.json"
}
# history <page 1 editors> [page 2 editors]: the slice's edit history, editors comma separated, `ghost` for a
# null editor. With a second page, page 1 says there is a next page.
history() {
  local more=false; [ $# -ge 2 ] && more=true
  local set='.data.repository.issue.userContentEdits = {pageInfo: {hasNextPage: $more, endCursor: "c"},
    nodes: [$e | split(",")[] | select(. != "") | {editor: (if . == "ghost" then null else {login: .} end)}]}'
  jq -c --arg e "$1" --argjson more "$more" "$set" "$FAKE_DATA/issue-$SLICE.json" > "$FAKE_DATA/h.tmp" \
    && mv "$FAKE_DATA/h.tmp" "$FAKE_DATA/issue-$SLICE.json"
  [ $# -lt 2 ] || jq -c --arg e "$2" --argjson more false "$set" "$FAKE_DATA/issue-$SLICE.json" > "$FAKE_DATA/issue-$SLICE-2.json"
}
body_low="## What

A slice.

## Risk

low, a copy change

## Notes

none"

# good: every condition holds.
good() {
  rm -f "$FAKE_DATA"/*.json
  pr; files docs/README.md; checks "$HEAD" ci-ok completed success; verdict approve "$HEAD"; risk "$body_low"
}
run() { : > "$FAKE_GH_LOG"; out="$(bash "$here/merge-gate.sh" "$@" 2>"$tmp/err")"; code=$?; err="$(cat "$tmp/err")"; }
merged() { grep -q 'pr merge' "$FAKE_GH_LOG"; }
# not_eligible <reason>...: exit 3, stdout is exactly these reason lines, and nothing was merged or moved.
not_eligible() {
  local want; want="$(printf '%s\n' "$@")"
  [ "$code" = 3 ] && [ "$out" = "${want%$'\n'}" ] && ! merged && ! grep -q 'board.sh' "$FAKE_GH_LOG"
}

# Usage.
run; [ "$code" = 2 ] && [ ! -s "$FAKE_GH_LOG" ]
check "no PR number is a usage error" $?
run 7x; [ "$code" = 2 ] && [ ! -s "$FAKE_GH_LOG" ]
check "a non-numeric PR number is a usage error" $?

# Every condition holds.
good
run 7
[ "$code" = 0 ] && grep -q "^pr merge 7 --merge" "$FAKE_GH_LOG" && grep -q -- "--match-head-commit $HEAD" "$FAKE_GH_LOG" \
  && grep -qx "board.sh status $SLICE Done" "$FAKE_GH_LOG"
check "every condition holds: merges against the head commit and moves the slice to Done" $?
[ "$(grep -n 'pr merge' "$FAKE_GH_LOG" | cut -d: -f1)" -lt "$(grep -n 'board.sh' "$FAKE_GH_LOG" | cut -d: -f1)" ]
check "the board moves only after the merge" $?
grep -q "commits/$HEAD/check-runs.* --paginate" "$FAKE_GH_LOG" && grep -q "issue(number:$SLICE)" "$FAKE_GH_LOG" \
  && grep -q "pulls/7/files --paginate" "$FAKE_GH_LOG"
check "reads the head commit's check runs (paginated), the PR's files (paginated) and the slice issue" $?

# Verdict.
good; verdict approve "$OLD"
run 7; not_eligible "verdict is not for the head commit"
check "an approve for an older commit exits 3: not for the head commit" $?
good; edit pr.json ".headRefOid = \"$CARRIED\""; checks "$CARRIED" ci-ok completed success; verdict approve "$OLD"
run 7; [ "$code" = 0 ] && grep -q -- "--match-head-commit $CARRIED" "$FAKE_GH_LOG"
check "an approve carried to a clean merge of main is for the head commit" $?
good; verdict changes "$HEAD"
run 7; not_eligible "verdict is not approve"
check "a changes verdict exits 3: not approve" $?
good; verdict changes "$OLD"
run 7; not_eligible "verdict is not approve" "verdict is not for the head commit"
check "a changes verdict for an older commit gives both verdict reasons" $?
good; echo '[]' > "$FAKE_DATA/comments.json"
run 7; [ "$code" = 3 ] && grep -qx "verdict is not approve" <<<"$out" && ! merged
check "no verdict exits 3: not approve" $?
good; jq -n -c --arg b "> <!-- verdict: approve sha=$HEAD -->" \
  '[{id: 1, user: {login: "mac-mini-agent"}, created_at: "2026-11-01T10:00:00Z", body: $b}]' > "$FAKE_DATA/comments.json"
run 7; [ "$code" = 3 ] && grep -qx "verdict is not approve" <<<"$out" && ! merged
check "a malformed approve marker is no verdict" $?
good; jq -n -c --arg b "<!-- verdict: approve sha=$HEAD -->" \
  '[{id: 1, user: {login: "Adamniels"}, created_at: "2026-11-01T10:00:00Z", body: $b}]' > "$FAKE_DATA/comments.json"
run 7; [ "$code" = 3 ] && grep -qx "verdict is not approve" <<<"$out" && ! merged
check "an approve marker by another author is no verdict" $?

# Behind main.
good; echo '{"behind_by":2,"ahead_by":1}' > "$FAKE_DATA/compare.json"
run 7; not_eligible "branch is behind main"
check "a head behind main exits 3: branch is behind main" $?
good; echo '{"behind_by":0,"ahead_by":3}' > "$FAKE_DATA/compare.json"
run 7; [ "$code" = 0 ] && merged && ! grep -qx "branch is behind main" <<<"$out"
check "a head containing main's tip gives no behind reason" $?
grep -q "^api repos/Adamniels/Personal-platform/compare/main...$HEAD" "$FAKE_GH_LOG"
check "compares main with the head commit" $?
good; FAKE_FAIL="api *compare*" run 7; [ "$code" = 1 ] && [ -z "$out" ] && [ -n "$err" ] && ! merged && ! grep -q board.sh "$FAKE_GH_LOG"
check "a failed compare read is an error, never a merge" $?
for bad in '{"ahead_by":1}' '{"behind_by":"2"}' '{"behind_by":-1}' 'not json'; do
  good; echo "$bad" > "$FAKE_DATA/compare.json"
  run 7; [ "$code" = 1 ] && [ -z "$out" ] && ! merged
  check "an unreadable compare is an error, never a merge: $bad" $?
done

# Risk.
for bad in \
  "## What

no risk section" \
  "## Risk

High" \
  "## Risk

high" \
  "## Risk

low-ish" \
  "## Risk

Low" \
  "## Risk

**low**" \
  "## Risk

lowest" \
  "## Risk

low; mostly" \
  "## Risk

## Notes

low" \
  "## Risk" \
  "### Risk

low" \
  "## Risks

low" \
  "## What

low

## Risk

medium" \
  "## Risk

low

## Risk

high" \
  "## What

\`\`\`
## Risk
low
\`\`\`" \
  "## Risk

\`\`\`
low
\`\`\`" \
  "## Risk

low

\`\`\`
## Risk
high
\`\`\`

## Risk

high"; do
  good; risk "$bad"
  run 7; not_eligible "risk is not low"; r=$?
  check "risk is not low: $(printf '%s' "$bad" | tr '\n' '|')" $r
done
for ok_body in \
  "$body_low" \
  "## Risk
low" \
  "## Risk

low." \
  "## Risk

   low because only docs change" \
  "## Risk

low
## Notes
high" \
  "$(printf '## What\r\n\r\nx\r\n\r\n## Risk\r\n\r\nlow, a copy change\r\n')"; do
  good; risk "$ok_body"
  run 7; [ "$code" = 0 ] && merged; r=$?
  check "risk is low: $(printf '%s' "$ok_body" | tr '\r\n' '~|')" $r
done
good; risk "## Risk

low

\`\`\`
## Notes
## Risk
\`\`\`
"
run 7; [ "$code" = 0 ] && merged
check "headings inside a fenced block neither end nor repeat the Risk section" $?
# A fence closes only on its own character with at least its opening length, and nothing after it.
fenced_ok=(
  "$(printf '## Risk\n\nlow\n\n```\n~~~\n## Risk\nhigh\n```\n')"
  "$(printf '## Risk\n\nlow\n\n````\n```\n## Risk\nhigh\n````\n')"
  "$(printf '## What\n\n~~~\n```\n~~~\n\n## Risk\n\nlow\n')"
  "$(printf '## What\n\n```\nx\n```   \n\n## Risk\n\nlow\n')"
)
for b in "${fenced_ok[@]}"; do
  good; risk "$b"
  run 7; [ "$code" = 0 ] && merged; r=$?
  check "fences close only on a matching fence (low): $(printf '%s' "$b" | tr '\n' '|')" $r
done
fenced_bad=(
  "$(printf '## What\n\n```\n~~~\n## Risk\n\nlow\n```\n')"
  "$(printf '## What\n\n````\n```\n## Risk\n\nlow\n````\n')"
  "$(printf '## What\n\n```\n``` not a close\n## Risk\n\nlow\n```\n')"
  "$(printf '## What\n\n~~~~\n~~~\n## Risk\n\nlow\n')"
)
for b in "${fenced_bad[@]}"; do
  good; risk "$b"
  run 7; not_eligible "risk is not low"; r=$?
  check "a Risk heading inside an unclosed or mismatched fence is no section: $(printf '%s' "$b" | tr '\n' '|')" $r
done

# The slice is the one closing issue in this repository whose number starts the head branch name.
good; pr "" ""
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "a PR without a closing issue: slice is not the branch's planned issue" $?
grep -q 'issue(number' "$FAKE_GH_LOG"; [ $? != 0 ]
check "a PR without a planned slice reads no issue" $?
good; edit pr.json '.closingIssuesReferences += [{number: 12, repository: {name: "Personal-platform", owner: {login: "Adamniels"}}}]'
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "two closing issues: slice is not the branch's planned issue" $?
good; edit pr.json '.headRefName = "12-copy-change"'
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "a closing issue other than the branch's number is refused" $?
for branch in copy-change 011-copy-change 11copy 11 x11-copy; do
  good; edit pr.json ".headRefName = \"$branch\""
  run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"; r=$?
  check "a branch name without a leading <n>- is refused: $branch" $r
done
good; edit pr.json '.closingIssuesReferences[0].repository.name = "Other"'
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "a closing issue in another repository is refused" $?
good; edit pr.json '.closingIssuesReferences[0].repository.owner.login = "someone"'
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "a closing issue under another owner is refused" $?
good
run 7; [ "$code" = 0 ] && ! grep -q '^issue close' "$FAKE_GH_LOG"
check "a slice GitHub linked is merged and left for GitHub to close" $?

# GitHub missed the link (#471, 2026-11-25): the body's "Closes #<n>" for the branch's number is the slice, and the
# gate closes it after the merge, since GitHub will not.
good; edit pr.json '.closingIssuesReferences = []'
run 7
[ "$code" = 0 ] && merged && grep -q "^issue close $SLICE --repo Adamniels/Personal-platform --reason completed --comment Closed by the merge gate: its pull request #7 is merged" "$FAKE_GH_LOG" \
  && grep -qx "board.sh status $SLICE Done" "$FAKE_GH_LOG" && grep -qx "closed #$SLICE" <<<"$out"
check "GitHub missed the link and the body closes the slice: merged, the slice closed and moved to Done" $?
[ "$(grep -n 'pr merge' "$FAKE_GH_LOG" | cut -d: -f1)" -lt "$(grep -n '^issue close' "$FAKE_GH_LOG" | cut -d: -f1)" ] \
  && [ "$(grep -n '^issue close' "$FAKE_GH_LOG" | cut -d: -f1)" -lt "$(grep -n 'board.sh' "$FAKE_GH_LOG" | cut -d: -f1)" ]
check "the slice is closed after the merge and before the board" $?
good; edit pr.json '.closingIssuesReferences = [] | .body = "Closes #12"'
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "no link and a body closing another issue is refused" $?
good; edit pr.json '.closingIssuesReferences = [] | .body = "Closes #11\nFixes #12"'
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "no link and a body closing two issues is refused" $?
good; edit pr.json '.closingIssuesReferences = [] | .body = "```\nCloses #11\n```"'
run 7; not_eligible "slice is not the branch's planned issue" "risk is not low"
check "no link and the keyword only inside a code fence is refused" $?
good; edit pr.json '.closingIssuesReferences = []'; edit "issue-$SLICE.json" '.data.repository.issue.author.login = "mac-mini-agent"'
run 7; not_eligible "risk record is not the owner's"
check "a slice found by the body still needs the owner's risk record" $?
good; edit pr.json '.closingIssuesReferences = []'; export FAKE_CLOSE_FAILS=1
run 7; unset FAKE_CLOSE_FAILS
[ "$code" = 1 ] && merged && ! grep -q 'board.sh' "$FAKE_GH_LOG" && grep -q "closing slice #$SLICE failed" <<<"$err"
check "a failed close after the merge exits 1 and leaves the board" $?

# The risk record must be the owner's: written by the owner and only ever edited by the owner.
good; edit "issue-$SLICE.json" '.data.repository.issue.author.login = "mac-mini-agent"'
run 7; not_eligible "risk record is not the owner's"
check "a slice written by someone else: risk record is not the owner's" $?
good; edit "issue-$SLICE.json" '.data.repository.issue.author = null'
run 7; not_eligible "risk record is not the owner's"
check "a slice with no author: risk record is not the owner's" $?
good; history "mac-mini-agent"
run 7; not_eligible "risk record is not the owner's"
check "a slice edited by someone else: risk record is not the owner's" $?
good; history "mac-mini-agent,Adamniels"
run 7; not_eligible "risk record is not the owner's"
check "a bot edit followed by an owner edit: risk record is not the owner's" $?
good; history "Adamniels,ghost"
run 7; not_eligible "risk record is not the owner's"
check "an edit by a ghost (null) editor: risk record is not the owner's" $?
good; history "Adamniels,Adamniels"
run 7; [ "$code" = 0 ] && merged
check "a slice edited only by the owner passes" $?
good; history "Adamniels" "Adamniels,Adamniels"
run 7; [ "$code" = 0 ] && merged && grep -q 'api graphql.*--paginate' "$FAKE_GH_LOG"
check "owner-only edits across two pages pass" $?
good; history "Adamniels" "Adamniels,mac-mini-agent"
run 7; not_eligible "risk record is not the owner's"
check "a non-owner edit on the second page: risk record is not the owner's" $?
good; edit "issue-$SLICE.json" '.data.repository.issue.userContentEdits.pageInfo.hasNextPage = true'
run 7; [ "$code" = 1 ] && [ -z "$out" ] && ! merged
check "an edit history that claims more pages than were read exits 1 without merging" $?
good; edit "issue-$SLICE.json" 'del(.data.repository.issue.userContentEdits)'
run 7; [ "$code" = 1 ] && ! merged
check "a missing edit history exits 1 without merging" $?

# The slice must be open.
good; edit "issue-$SLICE.json" '.data.repository.issue.state = "CLOSED"'
run 7; not_eligible "slice is not open"
check "a closed slice: slice is not open" $?
good; edit "issue-$SLICE.json" 'del(.data.repository.issue.state)'
run 7; not_eligible "slice is not open"
check "a slice without a state: slice is not open" $?

# Protected paths.
for f in .github/workflows/ci.yml scripts/agent/merge-gate.sh scripts/ci/ci-ok.sh .claude/skills/x/SKILL.md \
  ".github/x=>docs/x" "docs/x=>scripts/x" Scripts/x .Claude/y .GITHUB/z "docs/x=>SCRIPTS/x" AGENTS.md CLAUDE.md \
  claude.md Agents.Md "AGENTS.md=>docs/agents.md"; do
  good; files docs/README.md "$f"
  run 7; not_eligible "touches protected paths"; r=$?
  check "touches protected paths: $f" $r
done
for f in docs/scripts/x.md core/.github.md src/claude/x github/x agithub/x xscripts/x a.claude/x docs/AGENTS.md \
  docs/CLAUDE.md CLAUDE.md.bak AGENTSXmd; do
  good; files "$f"
  run 7; [ "$code" = 0 ] && merged; r=$?
  check "not a protected path: $f" $r
done
good; files docs/a.md; edit pr.json '.changedFiles = 2'
run 7; [ "$code" = 1 ] && [ -z "$out" ] && ! merged
check "a file list shorter than changedFiles exits 1 without merging" $?

# The pull request itself.
good; edit pr.json '.author.login = "Adamniels"'
run 7; not_eligible "author is not the bot"
check "a PR by someone else: author is not the bot" $?
good; edit pr.json '.baseRefName = "release"'
run 7; not_eligible "base is not main"
check "a PR into another branch: base is not main" $?
good; edit pr.json '.isDraft = true'
run 7; not_eligible "pull request is a draft"
check "a draft PR: pull request is a draft" $?
good; edit pr.json '.isCrossRepository = true'
run 7; not_eligible "head is from another repository"
check "a fork PR: head is from another repository" $?
good; edit pr.json 'del(.isDraft)'
run 7; [ "$code" = 1 ] && ! merged
check "a missing draft flag exits 1 without merging" $?

# ci-ok.
good; checks "$HEAD" ci-ok completed failure
run 7; not_eligible "ci-ok failed"
check "ci-ok failure exits 3: ci-ok failed" $?
for c in cancelled timed_out skipped neutral action_required stale; do
  good; checks "$HEAD" ci-ok completed "$c"
  run 7; not_eligible "ci-ok failed"
  check "ci-ok $c exits 3: ci-ok failed" $?
done
good; rm -f "$FAKE_DATA/checks-$HEAD.json"
run 7; not_eligible "ci-ok is pending"
check "ci-ok missing exits 3: ci-ok is pending" $?
good; checks "$HEAD" ci-ok in_progress null
run 7; not_eligible "ci-ok is pending"
check "ci-ok in progress exits 3: ci-ok is pending" $?
good; checks "$HEAD" ci-ok queued null
run 7; not_eligible "ci-ok is pending"
check "ci-ok queued exits 3: ci-ok is pending" $?
good; checks "$HEAD" scripts completed success
run 7; not_eligible "ci-ok is pending"
check "other checks passing without ci-ok exits 3: ci-ok is pending" $?
good; rm -f "$FAKE_DATA/checks-$HEAD.json"; checks "$OLD" ci-ok completed success
run 7; not_eligible "ci-ok is pending"
check "ci-ok success on another commit does not count" $?
good; checks "$HEAD" ci-ok completed success --app someone-elses-app
run 7; not_eligible "ci-ok is pending"
check "a ci-ok check run from another app does not count" $?
good; checks "$HEAD" ci-ok completed success ci-ok completed failure
run 7; not_eligible "ci-ok failed"
check "any failed ci-ok run on the head commit fails" $?
good; checks "$HEAD" ci-ok completed success ci-ok in_progress null
run 7; not_eligible "ci-ok is pending"
check "any unfinished ci-ok run on the head commit is pending" $?

# The owner labels: each of the three keeps the pull request for the owner.
for label in owner-merge owner-decision owner-blocked; do
  good; pr "$label"
  run 7; not_eligible "an owner label is set"
  check "$label exits 3" $?
done
# has-decision, the implementer's mark, is refused like an owner label, with the same reason line.
good; pr "has-decision"
run 7; not_eligible "an owner label is set"
check "the gate refuses on has-decision" $?
good; pr "in-review,has-decision"
run 7; not_eligible "an owner label is set"
check "has-decision beside in-review gives the reason once" $?
good; pr "in-review"
run 7; [ "$code" = 0 ] && merged
check "the gate does not refuse on in-review" $?
good; pr "needs-owner"
run 7; [ "$code" = 0 ] && merged
check "needs-owner is no longer read: it is a label like any other" $?
good; pr "ready,owner-decision"
run 7; not_eligible "an owner label is set"
check "an owner label among other labels exits 3" $?
good; pr "owner-decision,owner-blocked"
run 7; not_eligible "an owner label is set"
check "two owner labels give the reason once" $?
good; pr "owner-merge-later,owner,has-decision-later"
run 7; [ "$code" = 0 ] && merged
check "a label that only starts with an owner label is not one" $?

# A merged pull request: one reason, alone, whatever else would be unmet, and nothing more is read.
good; edit pr.json '.state = "MERGED"'
run 7; not_eligible "pull request is already merged"
check "the gate says already merged for a merged pull request" $?
[ "$(grep -c '' "$FAKE_GH_LOG")" = 1 ] && grep -q '^pr view 7 ' "$FAKE_GH_LOG"
check "a merged pull request is answered from the pull request alone, with no other read" $?
# What a merged pull request looks like afterwards: its slice closed, an owner label left on it, ci-ok gone.
rm -f "$FAKE_DATA"/*.json
pr owner-blocked; files .github/x; checks "$HEAD" ci-ok completed failure; verdict changes "$OLD"; risk "## Risk

high"
edit pr.json '.state = "MERGED"'
edit "issue-$SLICE.json" '.data.repository.issue.state = "CLOSED"'
run 7; not_eligible "pull request is already merged"
check "already merged is the only reason, with no other reason beside it" $?
good; edit pr.json '.state = "CLOSED"'
FAKE_MERGE_FAILS=1 run 7; [ "$code" = 1 ] && ! grep -q 'already merged' <<<"$out"
check "a closed, unmerged pull request is not called merged" $?
good; edit pr.json 'del(.state)'
run 7; [ "$code" = 1 ] && [ -z "$out" ] && ! merged
check "a missing state exits 1 without merging" $?

# Every unmet condition is reported, in a stable order.
rm -f "$FAKE_DATA"/*.json
pr owner-decision; files .github/x; checks "$HEAD" ci-ok completed failure; verdict changes "$OLD"; risk "## Risk

high"
edit pr.json '.author.login = "x" | .baseRefName = "dev" | .isDraft = true | .isCrossRepository = true'
edit "issue-$SLICE.json" '.data.repository.issue.author.login = "x" | .data.repository.issue.state = "CLOSED"'
echo '{"behind_by":1}' > "$FAKE_DATA/compare.json"
run 7; not_eligible "author is not the bot" "base is not main" "pull request is a draft" \
  "head is from another repository" "touches protected paths" "ci-ok failed" "verdict is not approve" \
  "verdict is not for the head commit" "branch is behind main" "slice is not open" "risk is not low" "risk record is not the owner's" \
  "an owner label is set"
check "every unmet condition is reported" $?
good; edit pr.json '.headRefName = "x"'; checks "$HEAD" ci-ok in_progress null
run 7; not_eligible "ci-ok is pending" "slice is not the branch's planned issue" "risk is not low"
check "the slice reason sits between the verdict and the risk reasons" $?

# GitHub failures exit 1, never a merge.
for pattern in "pr view *" "api *check-runs*" "api *comments*" "api graphql *" "api *pulls/7/files*" "api *compare*"; do
  good
  FAKE_FAIL="$pattern" run 7; [ "$code" = 1 ] && [ -z "$out" ] && [ -n "$err" ] && ! merged && ! grep -q board.sh "$FAKE_GH_LOG"
  check "a failing read ($pattern) exits 1 without merging" $?
done
good; rm -f "$FAKE_DATA/issue-$SLICE.json"
run 7; [ "$code" = 1 ] && ! merged
check "an unreadable slice issue exits 1 without merging" $?
good; echo 'not json' > "$FAKE_DATA/pr.json"
run 7; [ "$code" = 1 ] && [ -z "$out" ] && ! merged
check "an unreadable pull request exits 1 without merging" $?
good; jq -c '.headRefOid = "not-a-sha"' "$FAKE_DATA/pr.json" > "$FAKE_DATA/p" && mv "$FAKE_DATA/p" "$FAKE_DATA/pr.json"
run 7; [ "$code" = 1 ] && ! merged
check "a malformed head sha exits 1 without merging" $?

# A failing merge exits 1 and leaves the board alone.
good
FAKE_MERGE_FAILS=1 run 7; [ "$code" = 1 ] && grep -q 'pr merge' "$FAKE_GH_LOG" && ! grep -q board.sh "$FAKE_GH_LOG"
check "a failing merge exits 1 and does not touch the board" $?

echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
