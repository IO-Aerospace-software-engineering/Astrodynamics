#!/usr/bin/env bash
# Whether the CI has already passed on the very files of a commit: on the commit itself, or on the pull request that it
# merges when both hold the same tree (nothing else had reached the branch meanwhile). Prints true or false; whatever
# cannot be told is false, and the tests run.
#
#   GH_TOKEN=... GITHUB_REPOSITORY=owner/name tools/ci/already-tested.sh <commit>
set -uo pipefail

commit=$1
api="repos/$GITHUB_REPOSITORY"

tree_of() { gh api "$api/commits/$1" --jq .commit.tree.sha; }
# The run in progress has no conclusion yet: it never counts for itself.
passed() {
  local count
  count=$(gh api "$api/actions/workflows/ci.yml/runs?head_sha=$1&status=success&per_page=1" --jq .total_count) || return 1
  [[ "$count" =~ ^[1-9][0-9]*$ ]]
}

if passed "$commit"; then
  echo "The CI passed on $commit." >&2
  echo true
  exit
fi
tree=$(tree_of "$commit") || tree=''
if [[ "$tree" =~ ^[0-9a-f]{40}$ ]]; then
  for head in $(gh api "$api/commits/$commit/pulls" --jq '.[] | select(.merged_at != null) | .head.sha'); do
    if [[ "$(tree_of "$head")" == "$tree" ]] && passed "$head"; then
      echo "The CI passed on $head, the head of its pull request, which holds the same files." >&2
      echo true
      exit
    fi
  done
fi
echo "The CI has not passed on these files yet." >&2
echo false
