#!/usr/bin/env bash
# Pushes main to novi-app-dev/NoviApp WITHOUT Metro's data (user's request): a fresh clone of this repository's main,
# rewritten by tools/novi-filter.py (git filter-branch, the same way every run), then pushed to the "novi" remote.
# Because the rewrite is deterministic, a run after new commits only adds commits on top (normal fast-forward push).
#
#   bash tools/push-novi.sh            # filter + push
#   bash tools/push-novi.sh --dry-run  # filter only, print where the filtered copy is (kept for checking)
#   bash tools/push-novi.sh --force    # filter + force push (only for the first run / after changing the filter)
set -euo pipefail

ROOT=$(git rev-parse --show-toplevel)
URL=$(git -C "$ROOT" remote get-url --push novi)
MODE=${1:-}
WORK=$(mktemp -d)
[[ "$MODE" == "--dry-run" ]] || trap 'rm -rf "$WORK"' EXIT

git clone -q --no-local --single-branch --branch main "$ROOT" "$WORK/repo"
cd "$WORK/repo"
export NOVI_FILTER_CACHE="$WORK/filter-cache.json"
FILTER_BRANCH_SQUELCH_WARNING=1 git filter-branch -f --index-filter "python \"$ROOT/tools/novi-filter.py\"" -- main >/dev/null
git for-each-ref --format='%(refname)' refs/original | xargs -r -n1 git update-ref -d

echo "Filtered main: $(git rev-parse --short main) ($(git rev-list --count main) commits)"
case "$MODE" in
  --dry-run) echo "Filtered copy kept in $WORK/repo" ;;
  --force)   git push --force "$URL" main:main ;;
  *)         git push "$URL" main:main ;;
esac
