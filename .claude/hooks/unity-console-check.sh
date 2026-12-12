#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
source scripts/unity-session.sh
unverified() {
    if [[ "${UNITY_HOOK_PHASE:-warn}" == error ]]; then
        echo "Unity Console: cannot verify changes ($1)." >&2
        exit 2
    fi
    exit 0
}
for py in python3 python; do
    if "$py" -c 'import sys; sys.exit(sys.version_info < (3, 8))' >/dev/null 2>&1; then
        exec "$py" .claude/hooks/unity-console-check.py "$@"
    fi
done
unverified "Python 3.8+ unavailable"
