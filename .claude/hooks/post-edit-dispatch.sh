#!/usr/bin/env bash
# PostToolUse dispatcher
# stdin を 1 度だけ読んで複数 hook に渡す。
# jq が PATH にない Windows 環境を考慮し、Python で JSON パース。
#
# 統合している hook:
#   1. lint-check (CS ファイルのみ)
#   2. test-tip (CS 実装ファイル編集時に /run-tests を促す)
#   3. phase-boundary-commit (designs/pipeline-state.json 更新時の checkpoint tag)

set -uo pipefail

STDIN=$(cat)
REPO_ROOT="$(git rev-parse --show-toplevel 2>/dev/null || pwd)"
cd "$REPO_ROOT"

# ファイルパスを JSON から抽出（Python で）
# 実行できる Python を選ぶ（python3 だけの Linux や、実行できない python3 スタブがある Windows に対応）
PYTHON_BIN=""
for candidate in python3 python; do
    if command -v "$candidate" >/dev/null 2>&1 && "$candidate" -c '' >/dev/null 2>&1; then
        PYTHON_BIN="$candidate"
        break
    fi
done
export PYTHON_BIN
FILE_PATH=""
if [ -z "$PYTHON_BIN" ]; then
    # ファイルパスを読めないので、ファイルに応じたフックは動かない。最後に exit 1 で利用者に知らせる
    echo "[post-edit] 実行できる Python が見つからないため、lint などのフックを実行していない" >&2
else
    FILE_PATH=$(printf '%s' "$STDIN" | "$PYTHON_BIN" -c \
        'import sys, json; d=json.load(sys.stdin); print(d.get("tool_input",{}).get("file_path",""))' \
        2>/dev/null || echo "")
fi

# 1. lint check（.cs ファイルのみ）。exit 2（error の検出）は最後に返して Claude に差し戻す
LINT_RC=0
if [[ "$FILE_PATH" == *.cs ]]; then
    printf '%s' "$STDIN" | bash .claude/hooks/lint-check.sh
    LINT_RC=$?
fi

# 2. test-tip: 実装系 C# ファイル編集時に /run-tests を促す
# （テストファイル自体は除外）
if [ -n "$FILE_PATH" ] && \
   [[ "$FILE_PATH" == *.cs ]] && \
   ! echo "$FILE_PATH" | grep -qiE "test"; then
    echo "[HOOK] C# implementation file modified: $FILE_PATH — consider running /run-tests"
fi

# 3. phase-boundary-commit: pipeline-state.json 更新時の checkpoint tag (Wave 5 Phase 7)
if [[ "$FILE_PATH" == *pipeline-state.json ]]; then
    printf '%s' "$STDIN" | bash .claude/hooks/phase-boundary-commit.sh || true
fi

if [ "$LINT_RC" -eq 2 ]; then
    exit 2
fi
# lint 自体の失敗（設定や入力の誤り、Python なし）は差し戻さず、exit 1 で利用者に表示する
if [ "$LINT_RC" -ne 0 ] || [ -z "$PYTHON_BIN" ]; then
    exit 1
fi
exit 0
