#!/usr/bin/env bash
# Succeeds only when the whole test suite (ci.yml) passed for a commit. While it is still running, this waits for it.
#
#   packaging/require-green-ci.sh <commit sha>
#
# Needs gh, signed in, and GITHUB_REPOSITORY (owner/name).
set -euo pipefail

sha="$1"
runs="repos/$GITHUB_REPOSITORY/actions/workflows/ci.yml/runs"
started=$SECONDS

while true; do
  # Not pull request runs: those leave out the Slow tests. The newest run counts; re-running its failed jobs keeps it the same run.
  # A failed call to GitHub is tried again on the next round.
  if run=$(gh api "$runs?head_sha=$sha&per_page=100" \
      --jq '[.workflow_runs[] | select(.event == "push" or .event == "workflow_dispatch")] | max_by(.created_at) // empty | "\(.status) \(.conclusion) \(.html_url)"'); then
    read -r status conclusion url <<< "$run" || true
    if [ "$status" = "completed" ]; then
      if [ "$conclusion" = "success" ]; then
        echo "All tests passed for $sha: $url"
        exit 0
      fi
      echo "::error::Not released: the tests ended in '$conclusion' for $sha. Fix main, or re-run the failed jobs if they are not at fault, then release again. $url"
      exit 1
    fi
    # A release started right after a merge can get here before GitHub lists the test run.
    if [ -z "$run" ] && (( SECONDS - started > 120 )); then
      echo "::error::Not released: the whole test suite never ran for $sha. Start it with Actions > CI > Run workflow on that branch, then release again."
      exit 1
    fi
    echo "Waiting for the tests of $sha: ${run:-no run yet}"
  fi
  sleep 30
done
