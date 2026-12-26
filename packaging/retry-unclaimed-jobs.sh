#!/usr/bin/env bash
# Re-runs a workflow run's jobs that GitHub never gave a machine to (macOS arm64 has been short of them since November 2026).
#
#   packaging/retry-unclaimed-jobs.sh <run id>            re-run until it passes, fails for a real reason, or MAX_ATTEMPTS is reached
#   packaging/retry-unclaimed-jobs.sh <run id> --check    only say what it would do
#
# GitHub cancels such a job 15 minutes after queueing it, before any step runs, so nothing inside the job (timeout-minutes, a
# retry step, continue-on-error) can catch it. "Re-run failed jobs" keeps the packages the other platforms already uploaded.
#
# Needs gh, signed in (actions: write, checks: read), and GITHUB_REPOSITORY (owner/name).
set -euo pipefail

run="$1"
mode="${2:-}"
repo="repos/$GITHUB_REPOSITORY"
max_attempts="${MAX_ATTEMPTS:-8}"
delay="${RETRY_DELAY:-600}" # an immediate retry meets the same shortage

# A failed call to GitHub is tried again, so a blip does not end the watch.
api() {
  local out
  for _ in 1 2 3 4 5; do
    if out=$(gh api "$@"); then printf '%s\n' "$out"; return 0; fi
    sleep "${API_RETRY_DELAY:-15}"
  done
  return 1
}

# Succeeds when every job that did not pass is one GitHub never gave a machine to.
only_unclaimed() {
  local attempt="$1" jobs id name runner found=0
  jobs=$(api "$repo/actions/runs/$run/attempts/$attempt/jobs?per_page=100" \
    --jq '.jobs[] | select(.conclusion != "success" and .conclusion != "skipped") | "\(.id)\t\(.runner_id // 0)\t\(.name)"') || return 2
  while IFS=$'\t' read -r id runner name; do
    [ -n "$id" ] || continue
    found=1
    # The annotation, not just "cancelled with no runner": a job someone cancels while it is queued looks the same otherwise.
    if [ "$runner" != 0 ] || ! api "$repo/check-runs/$id/annotations" --jq '.[].message' | grep 'was not acquired by Runner of type hosted' > /dev/null; then
      echo "'$name' did not fail for want of a machine."
      return 1
    fi
    echo "'$name' never got a machine."
  done <<< "$jobs"
  [ "$found" = 1 ]
}

while true; do
  state=$(api "$repo/actions/runs/$run" --jq '"\(.status) \(.conclusion) \(.run_attempt)"')
  read -r status conclusion attempt <<< "$state"
  if [ "$status" != completed ]; then sleep 60; continue; fi
  if [ "$conclusion" != failure ]; then echo "Attempt $attempt ended in '$conclusion': nothing to retry."; exit 0; fi
  if ! only_unclaimed "$attempt"; then echo "Attempt $attempt needs a person: not retried."; exit 0; fi
  if (( attempt >= max_attempts )); then
    echo "::error::GitHub had no machine for this run in $attempt attempts. Re-run its failed jobs later."
    exit 1
  fi
  if [ "$mode" = --check ]; then echo "Would re-run the failed jobs of attempt $attempt."; exit 0; fi

  echo "Attempt $attempt got no machine; trying again in $delay seconds."
  sleep "$delay"
  # Someone may have re-run it by hand meanwhile.
  now=$(api "$repo/actions/runs/$run" --jq .run_attempt)
  if [ "$now" = "$attempt" ]; then
    gh api -X POST "$repo/actions/runs/$run/rerun-failed-jobs" > /dev/null
    # The run can still read "completed" for a moment; wait for the new attempt.
    for _ in $(seq 20); do
      now=$(api "$repo/actions/runs/$run" --jq .run_attempt)
      [ "$now" = "$attempt" ] || break
      sleep "${API_RETRY_DELAY:-15}"
    done
    if [ "$now" = "$attempt" ]; then echo "::error::The re-run did not start."; exit 1; fi
  fi
done
