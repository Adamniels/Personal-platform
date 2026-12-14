#!/usr/bin/env bash
# The nightly full run's two steps of its own, for .github/workflows/nightly.yml. Run in a clone of
# main, with gh logged in by GITHUB_TOKEN.
#
#   nightly.sh decide   whether tonight runs: prints `runs: ...` or `nothing to run: ...`, and
#                       writes run=true or run=false to GITHUB_OUTPUT when it is set. A night runs
#                       when main is at another commit than the last night ran on, when there is no
#                       earlier night, and when it was started by hand. The last night is the
#                       nightly's last finished run on main, whether it passed or failed: a night
#                       with nothing new ran on the same commit as the one before it. Fails when
#                       the earlier nights cannot be read, which the report tells as a failure.
#   nightly.sh report   tells how the night went, in one issue: a failure opens it, or comments on
#                       the one open; a pass comments naming the commit and closes it; a night that
#                       ran nothing writes nothing.
#
# The environment:
#   REPO        owner/name                RUN_ID      this run's id
#   HEAD_SHA    the commit tonight ran on EVENT       decide: the event that started the run
#   SERVER_URL  https://github.com        OWNER       report: whom the issue is assigned to
#   LANDED_RESULT, RUN, FULL_RESULT       report: the result of the job `landed`, its output run,
#                                         and the result of the job `full`
#
# The issue is the nightly's when its author is github-actions[bot] and its body starts with the
# marker below, which also keeps the commit of the last night that passed, so each comment on it
# lists the merges since the same commit. At most one is open: the oldest is used if there are
# more. It carries no label, so nothing starts on it, and Dev flow ignores a card a bot wrote.
#
# What comes from a log or a commit, its failing lines and the merges' subjects, is quoted only
# inside fenced code blocks, each fence longer than any run of backticks in what it holds, so a line
# can neither end its quote nor mention anyone or link an issue.
#
# Written for bash 3.2.
set -uo pipefail

title="The nightly full run on main failed"
marker="<!-- nightly-full-run last-passed="
bot="github-actions[bot]"
most_lines=60
most_line_chars=300
most_merges=100

# The failing lines, some of those devflow/src/DevFlow.Protocol/CheckFailures.cs knows: GitHub's
# own error annotation, which every failed step ends in, xUnit's and dotnet test's, pytest's,
# Vitest's and a shell test's FAIL, cargo test's, and a compiler's error with its code.
failing='##\[error\]|\[FAIL\][[:space:]]*$|^[[:space:]]*Failed[[:space:]]+[^[:space:]].*\[[^]]*[0-9][^]]*\][[:space:]]*$|^(FAILED|ERROR)[[:space:]]+[^[:space:]]+(::|\.py)|^E[[:space:]]{2,}[^[:space:]]|^[[:space:]]*FAIL([^A-Za-z0-9_]|$)|^test result: FAILED|panicked at|^error\[E[0-9]+\]:|error [A-Z]{2,}[0-9]+:'

die() { echo "nightly.sh: $*" >&2; exit 1; }
need() { [ -n "${!1:-}" ] || die "$1 is not set"; }

# nights: the nightly's finished runs on main, other than this one, newest first, as JSON lines.
nights() {
  local json
  json="$(gh run list --repo "$REPO" --workflow nightly.yml --branch main --limit 50 \
    --json databaseId,headSha,status,conclusion,createdAt)" || return 1
  printf '%s' "$json" | jq -c --argjson run "$RUN_ID" \
    'if type == "array" then . else error("not a list") end
     | map(select(.databaseId != $run and .status == "completed")) | sort_by(.databaseId) | reverse | .[]'
}

decide() {
  need REPO; need RUN_ID; need HEAD_SHA
  local list last sha when answer
  if [ "${EVENT:-}" = workflow_dispatch ]; then
    answer="runs: started by hand"
  else
    list="$(nights)" || die "cannot read the earlier nights"
    last="$(printf '%s\n' "$list" | head -n 1)"
    if [ -z "$last" ]; then
      answer="runs: there is no earlier night"
    else
      sha="$(jq -r .headSha <<< "$last")"
      when="$(jq -r .createdAt <<< "$last")"
      if [ "$sha" = "$HEAD_SHA" ]; then
        answer="nothing to run: main is still at $HEAD_SHA, which the night of $when ran on"
      else
        answer="runs: main is at $HEAD_SHA, the night of $when ran on $sha"
      fi
    fi
  fi
  echo "$answer"
  if [ -n "${GITHUB_OUTPUT:-}" ]; then
    case "$answer" in
      runs:*) echo "run=true" >> "$GITHUB_OUTPUT" ;;
      *) echo "run=false" >> "$GITHUB_OUTPUT" ;;
    esac
  fi
}

# fenced < text: the text in a fenced code block, its fence one backtick longer than the longest run
# of backticks in it, and at least three.
fenced() {
  local text longest fence
  text="$(cat)"
  longest="$(printf '%s\n' "$text" | grep -o '`*' | awk '{ if (length($0) > n) n = length($0) } END { print n + 0 }')"
  [ "$longest" -ge 3 ] || longest=2
  fence="$(printf '%*s' "$((longest + 1))" '' | tr ' ' '`')"
  printf '%s\n%s\n%s\n' "$fence" "$text" "$fence"
}

# clean < log: a log's lines without GitHub's timestamp, colours and carriage returns, each cut to
# most_line_chars.
clean() {
  sed -E 's/^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]+Z //; s/\x1B\[[0-9;?]*[ -\/]*[@-~]//g; s/\r$//' |
    awk -v n="$most_line_chars" '{ if (length($0) > n) print substr($0, 1, n) "…"; else print }'
}

# open_issue: the number and body of the nightly's open issue, as JSON, or nothing.
open_issue() {
  local json
  json="$(gh api --paginate "repos/$REPO/issues?state=open&creator=github-actions%5Bbot%5D&per_page=100")" ||
    die "cannot read the open issues"
  printf '%s' "$json" | jq -cs --arg bot "$bot" --arg marker "$marker" \
    'map(if type == "array" then .[] else error("not a list") end)
     | map(select(.pull_request == null and .user.login == $bot and ((.body // "") | startswith($marker))))
     | sort_by(.number) | .[0] // empty' || die "cannot read the open issues"
}

# write <method> <path> < body JSON
write() {
  gh api --method "$1" "$2" --input - > /dev/null || die "cannot write $2"
}

comment() { # <issue number> <body>
  jq -n --arg body "$2" '{body: $body}' | write POST "repos/$REPO/issues/$1/comments"
}

# last_passed <open issue JSON>: the commit of the last night that passed, `none` when there is
# none. Kept by the open issue's marker; with none open the last night passed, so it is the commit
# the last night ran on.
last_passed() {
  local sha
  if [ -n "$1" ]; then
    sha="$(jq -r .body <<< "$1" | head -n 1 | sed -n 's/^<!-- nightly-full-run last-passed=\([0-9a-f]\{7,40\}\) -->$/\1/p')"
  else
    sha="$(nights 2> /dev/null | head -n 1 | jq -r '.headSha // empty' 2> /dev/null)"
    printf '%s' "$sha" | grep -qE '^[0-9a-f]{7,40}$' || sha=""
  fi
  echo "${sha:-none}"
}

# what_failed <last passed>: the content of the issue or its comment.
what_failed() {
  local since="$1" run_url jobs failed budget id name url log lines count shown left merges
  run_url="$SERVER_URL/$REPO/actions/runs/$RUN_ID"
  echo "The nightly full run on \`main\` failed on \`$HEAD_SHA\`."
  echo
  echo "The run: $run_url"
  echo
  echo "### The jobs that failed"
  echo
  jobs="$(gh run view "$RUN_ID" --repo "$REPO" --json jobs 2> /dev/null)" || jobs=""
  failed="$(printf '%s' "$jobs" | jq -c '.jobs[]? | select(.status == "completed" and (.conclusion | IN("success", "skipped", "neutral") | not))' 2> /dev/null)"
  if [ -z "$failed" ]; then
    if [ -z "$jobs" ]; then
      echo "The run's jobs could not be read: see the run."
    else
      echo "No job failed on its own: the night was cancelled or could not start. See the run."
    fi
  else
    while IFS= read -r job; do
      name="$(jq -r .name <<< "$job" | tr -d '`[]')"
      echo "- [\`$name\`]($(jq -r .url <<< "$job")), $(jq -r .conclusion <<< "$job" | tr -cd 'a-z_')"
    done <<< "$failed"
    echo
    echo "### The failing lines"
    echo
    echo "At most $most_lines for all the jobs together."
    budget="$most_lines"
    left=0
    while IFS= read -r job; do
      id="$(jq -r .databaseId <<< "$job" | tr -cd '0-9')"
      name="$(jq -r .name <<< "$job" | tr -d '`[]')"
      echo
      if ! log="$(gh api "repos/$REPO/actions/jobs/$id/logs" 2> /dev/null)"; then
        echo "\`$name\`: its log could not be read."
        continue
      fi
      lines="$(printf '%s\n' "$log" | clean | grep -E -- "$failing")"
      count="$(printf '%s' "$lines" | grep -c '^')"
      if [ "$count" = 0 ]; then
        echo "\`$name\`: no failing line recognised, see its log."
        continue
      fi
      shown="$count"
      [ "$shown" -le "$budget" ] || shown="$budget"
      left=$((left + count - shown))
      if [ "$shown" = 0 ]; then
        continue
      fi
      echo "\`$name\`:"
      echo
      printf '%s\n' "$lines" | head -n "$shown" | fenced
      budget=$((budget - shown))
    done <<< "$failed"
    if [ "$left" -gt 0 ]; then
      echo
      echo "$left more failing lines are left out: see the jobs' logs."
    fi
  fi
  echo
  if [ "$since" = none ]; then
    echo "### Merged since the last night that passed"
    echo
    echo "No night has passed before this one."
  else
    echo "### Merged since the last night that passed, on \`$since\`"
    echo
    if ! merges="$(git log --first-parent --format='%h %s' "$since..$HEAD_SHA" 2> /dev/null)"; then
      echo "The commits since it cannot be read in this clone."
    elif [ -z "$merges" ]; then
      echo "Nothing: the same commit as that night."
    else
      count="$(printf '%s\n' "$merges" | grep -c '^')"
      printf '%s\n' "$merges" | head -n "$most_merges" | clean | fenced
      if [ "$count" -gt "$most_merges" ]; then
        echo
        echo "And $((count - most_merges)) more."
      fi
    fi
  fi
}

report() {
  need REPO; need RUN_ID; need HEAD_SHA; need SERVER_URL; need OWNER
  local landed="${LANDED_RESULT:-}" run="${RUN:-}" full="${FULL_RESULT:-}" issue number since content
  if [ "$landed" = success ] && [ "$run" = false ]; then
    echo "report: nothing ran tonight, so nothing is written"
    return 0
  fi
  issue="$(open_issue)" || exit 1
  number=""
  [ -z "$issue" ] || number="$(jq -r '.number // empty' <<< "$issue" | tr -cd '0-9')"

  if [ "$landed" = success ] && [ "$run" = true ] && [ "$full" = success ]; then
    if [ -z "$number" ]; then
      echo "report: the night passed, and no issue is open"
      return 0
    fi
    comment "$number" "The nightly full run passed on \`$HEAD_SHA\`: $SERVER_URL/$REPO/actions/runs/$RUN_ID"
    jq -n '{state: "closed", state_reason: "completed"}' | write PATCH "repos/$REPO/issues/$number"
    echo "report: the night passed, issue $number is closed"
    return 0
  fi

  since="$(last_passed "$issue")"
  content="$(what_failed "$since")"
  if [ -n "$number" ]; then
    comment "$number" "$content"
    echo "report: the night failed, issue $number has a comment"
  else
    jq -n --arg title "$title" --arg body "$marker$since -->
$content" --arg owner "$OWNER" '{title: $title, body: $body, assignees: [$owner]}' |
      write POST "repos/$REPO/issues"
    echo "report: the night failed, an issue is opened"
  fi
}

case "${1:-}" in
  decide) decide ;;
  report) report ;;
  *) die "usage: nightly.sh decide|report" ;;
esac
