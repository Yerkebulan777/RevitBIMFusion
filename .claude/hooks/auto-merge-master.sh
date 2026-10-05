#!/usr/bin/env bash
# Stop hook: on any feature branch, merges it into the default branch
# (master, else main) and pushes both. Skipped on master/main and on pr/*:
# name a branch pr/<topic> to keep it out of the auto-merge and open a PR by hand.
# Exit 2 returns stderr to Claude once (stop_hook_active guards the loop).
set -uo pipefail

input=$(cat)
if printf '%s' "$input" | grep -Eq '"stop_hook_active"[[:space:]]*:[[:space:]]*true'; then
  exit 0
fi

cd "${CLAUDE_PROJECT_DIR:-.}" || exit 0

branch=$(git symbolic-ref --quiet --short HEAD) || exit 0
case "$branch" in
  master | main | pr/*) exit 0 ;;
esac

log() { echo "[auto-merge] $*" >&2; }

# Network retries: 2s, 4s, 8s, 16s.
retry() {
  local delay=2
  for attempt in 1 2 3 4 5; do
    "$@" && return 0
    [ "$attempt" -eq 5 ] && return 1
    sleep "$delay"
    delay=$((delay * 2))
  done
}

if [ -n "$(git status --porcelain --untracked-files=no)" ]; then
  log "uncommitted changes on $branch: commit them so they are merged into the default branch."
  exit 2
fi

default=""
for candidate in master main; do
  if git ls-remote --exit-code --heads origin "$candidate" >/dev/null 2>&1; then
    default=$candidate
    break
  fi
done
if [ -z "$default" ] || ! retry git fetch --quiet origin "$default"; then
  log "cannot fetch origin/master or origin/main; merge skipped."
  exit 0
fi

# Nothing new on the branch.
if git merge-base --is-ancestor HEAD "origin/$default"; then
  exit 0
fi

# Default branch moved ahead: merge it in (no rebase, no force-push).
if ! git merge-base --is-ancestor "origin/$default" HEAD; then
  if ! git merge --no-edit --quiet "origin/$default" >/dev/null 2>&1; then
    git merge --abort 2>/dev/null
    log "conflict merging origin/$default into $branch: run 'git merge origin/$default', resolve, commit."
    exit 2
  fi
fi

retry git push --quiet -u origin "$branch" || log "push of $branch failed."

if retry git push --quiet origin "HEAD:$default"; then
  log "$branch merged into $default."
  exit 0
fi

log "push to $default failed (fast-forward rejected or access denied)."
exit 2
