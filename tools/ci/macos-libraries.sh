#!/usr/bin/env bash
# The run of macos.yml whose macOS libraries the CD can pack for a commit: a run of this repository (never a fork's) that
# passed on the very files of the commit, the same git tree, and kept its libraries as the artifact native-osx-<tree>.
# Prints the id of the run, or nothing; whatever cannot be told prints nothing, and the CD builds the libraries itself.
#
#   GH_TOKEN=... GITHUB_REPOSITORY=owner/name tools/ci/macos-libraries.sh <tree>
set -uo pipefail

tree=$1
api="repos/$GITHUB_REPOSITORY"
[[ "$tree" =~ ^[0-9a-f]{40}$ ]] || { echo "Not a git tree: $tree" >&2; exit 0; }

# The name of an artifact proves nothing by itself, any workflow run can choose it: the run must be of macos.yml, from a
# branch of this repository, and successful as a whole.
runs=$(gh api "$api/actions/artifacts?name=native-osx-$tree&per_page=100" --jq '
  .artifacts[] | select(.expired == false)
  | select(.workflow_run.head_repository_id == .workflow_run.repository_id) | .workflow_run.id') || runs=''
for run in $runs; do
  [[ "$run" =~ ^[0-9]+$ ]] || continue
  state=$(gh api "$api/actions/runs/$run" --jq '"\(.path) \(.status) \(.conclusion)"') || continue
  if [[ "$state" == ".github/workflows/macos.yml completed success" ]]; then
    echo "macos.yml passed on the same files: run $run." >&2
    echo "$run"
    exit 0
  fi
done
echo "No successful run of macos.yml keeps the libraries of the tree $tree." >&2
