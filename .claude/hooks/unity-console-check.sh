#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
source scripts/unity-session.sh
file=$(python3 -c 'import sys,json;print(json.load(sys.stdin).get("tool_input",{}).get("file_path",""))')
[[ "$file" == *.cs ]] || exit 0
if ! unity command console status --project-path "$PWD" --format json | python3 -c '
import json,sys
data=json.load(sys.stdin)
state=data.get("groundTruth") or {}
count=state.get("consoleErrors", (data.get("counts") or {}).get("error"))
sys.exit(0 if count == 0 and not state.get("isCompiling") and not state.get("compiling") else 1)
'; then
    echo "Unity Console is not confirmed clean for $file. Check Editor status and compilation." >&2
    if [[ "${UNITY_HOOK_PHASE:-warn}" == error ]]; then exit 2; fi
fi
