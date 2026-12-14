#!/usr/bin/env bash
# Prints what kind of run CI makes, `full` or `scoped`, from EVENT, HEAD_REF and BASE_REF in the
# environment: the event's name and, for a pull request, its head's and its base's branch names.
#
#   full    every area, every C# service and hosted, without reading the diff: a feature's pull
#           request into main, so a whole feature runs everything before it merges, and a run
#           started by hand
#   scoped  the areas the diff reaches, by changed-areas.sh: every other pull request, a card's
#           among them, and a push
#
# A feature's branch is the one Dev flow names, FeatureBranchStore in devflow/src/DevFlow/Jobs/:
# feature-<number> or feature-<number>-<words>. What cannot be read is full: an event this script
# does not know, and a pull request without its head or its base.
#
# The head's name is chosen by whoever opened the pull request, so it comes in through the
# environment and is only ever compared, never put into a command.
#
# Used by the `changes` job in ci.yml. Written for bash 3.2.
set -uo pipefail

event="${EVENT:-}"
head="${HEAD_REF:-}"
base="${BASE_REF:-}"

# is_feature <name>: whether the name is a feature's branch, its words a slug by JobStore.Slug's
# rules: lower case letters and digits, one hyphen between words. A name on more than one line is
# not one.
is_feature() {
  case "$1" in *$'\n'* | *$'\r'*) return 1 ;; esac
  [[ "$1" =~ ^feature-[0-9]+(-[a-z0-9]+)*$ ]]
}

case "$event" in
  pull_request)
    if [ -z "$head" ] || [ -z "$base" ]; then
      echo full
    elif [ "$base" = main ] && is_feature "$head"; then
      echo full
    else
      echo scoped
    fi
    ;;
  push) echo scoped ;;
  *) echo full ;;
esac
