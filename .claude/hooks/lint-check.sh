#!/usr/bin/env bash
# PostToolUse hook for Write|Edit|MultiEdit on .cs files
# stdin: Claude Code hook JSON
#
# error（既定）: error の検出があれば exit 2。PostToolUse は exit 2 のときだけ stderr を Claude に返すので、
#                編集した Claude に差し戻される（ツールは実行済み）。
# warn        : 常に exit 0。検出は stderr に出すだけ（Claude には返らない）。夜間バッチなどで使う。
# 検査の設定や入力の誤り（lint_check.py の終了コード 2）は差し戻さず exit 1（非ブロッキング）にする。
#
# 環境変数:
#   LINT_PHASE=error|warn  (デフォルト: error)

set -uo pipefail

REPO_ROOT="$(git rev-parse --show-toplevel 2>/dev/null || pwd)"
cd "$REPO_ROOT"

PHASE="${LINT_PHASE:-error}"

# 実行できる Python を選ぶ（python3 だけの Linux や、実行できない python3 スタブがある Windows に対応）
# post-edit-dispatch.sh が選んだ Python があればそれを使い、選び直さない
PYTHON_BIN="${PYTHON_BIN:-}"
if [ -n "$PYTHON_BIN" ] && ! "$PYTHON_BIN" -c '' >/dev/null 2>&1; then
    PYTHON_BIN=""
fi
for candidate in python3 python; do
    [ -n "$PYTHON_BIN" ] && break
    if command -v "$candidate" >/dev/null 2>&1 && "$candidate" -c '' >/dev/null 2>&1; then
        PYTHON_BIN="$candidate"
        break
    fi
done
if [ -z "$PYTHON_BIN" ]; then
    echo "[lint-check] 実行できる Python が見つからないため lint を検査していない" >&2
    exit 1
fi
"$PYTHON_BIN" tools/lint_check.py --hook-stdin --phase "$PHASE"
RC=$?

if [ "$PHASE" = "warn" ]; then
    exit 0
fi

case "$RC" in
    1) exit 2 ;;  # error の検出 → Claude に差し戻す
    2) exit 1 ;;  # 設定・入力の誤り → 差し戻さない
    0|3) exit 0 ;;  # 0: 検出なし、3: .cs 以外
    *)
        echo "[lint-check] lint_check.py が想定外の終了コード $RC で終わった（検査結果は不明）" >&2
        exit 1 ;;
esac
