#!/usr/bin/env bash
# pre-build-validate.sh — pre-build hook (P22-T2)
# 起動方法:
#   bash .claude/hooks/pre-build-validate.sh [--release | --dev] [--scene Assets/Scenes/Name.unity ...]
#
set -uo pipefail

HOOK_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)" || exit 1
PROJECT_ROOT="$(git rev-parse --show-toplevel)" || exit 1
cd "$PROJECT_ROOT" || exit 1

MODE=dev
if [[ ${1:-} == --release || ${1:-} == release ]]; then
  MODE=release
  shift
elif [[ ${1:-} == --dev || ${1:-} == dev ]]; then
  shift
fi

echo "=== pre-build validation ($MODE) ==="

PYTHON=python3
command -v "$PYTHON" >/dev/null 2>&1 || PYTHON=python
SCENES=()
while [[ $# -gt 0 ]]; do
  if [[ "$1" != --scene || $# -lt 2 || "$2" == --* ]]; then
    echo "Usage: bash .claude/hooks/pre-build-validate.sh [--release | --dev] [--scene PATH ...]" >&2
    exit 2
  fi
  SCENES+=(--scene "$2")
  shift 2
done
"$PYTHON" "$HOOK_DIR/../../tools/check_build_placeholders.py" --mode "$MODE" "${SCENES[@]}" || exit $?
