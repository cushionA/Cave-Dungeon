#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
source scripts/unity-session.sh
unset UNITY_TEST_FILTER UNITY_TEST_RUN_DIR
exec bash scripts/run-unity-tests.sh PlayMode
