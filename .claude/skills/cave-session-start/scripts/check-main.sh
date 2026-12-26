#!/usr/bin/env bash
set -euo pipefail
fail() { printf 'Cave-Dungeon: %s\n' "$1" >&2; exit 1; }
cd /workspace/Cave-Dungeon
[[ "$(git rev-parse --show-toplevel)" == "$PWD" ]] || fail 'プロジェクトの場所が違います'
case "$(git remote get-url origin)" in
  https://github.com/cushionA/Cave-Dungeon.git|git@github.com:cushionA/Cave-Dungeon.git) ;;
  *) fail 'origin が違います' ;;
esac
sync="$HOME/.local/bin/cave-sync-main"
ref=refs/remotes/origin/main
if [[ $# == 0 ]]; then
  [[ -x "$sync" ]] || fail 'cave-sync-main が未導入です。setup-cave-session.sh を確認してください'
  # The profile may have synced already. A cached session must still check the live ref.
  marker=$(git rev-parse --git-path cave-sync/session)
  key="unity-v1:$(cat /proc/sys/kernel/random/boot_id):${CODEX_SESSION_ID:-${CODEX_THREAD_ID:-shell}}"
  if [[ -f "$marker" && $(cat "$marker") == "$key" ]]; then
    GIT_TERMINAL_PROMPT=0 timeout 60 git fetch --quiet --no-tags origin "refs/heads/main:$ref" ||
      fail 'Git 取得失敗。GitHub 連携から main を直接照合してください'
  else
    "$sync" || fail '同期失敗。Git の取得エラー時は GitHub 連携から main を照合してください'
  fi
elif [[ $# == 2 && $1 == --github-main && $2 =~ ^[0-9a-f]{40}$ ]]; then
  [[ $(git rev-parse --verify "$ref") == "$2" ]] || fail 'GitHub の main とローカルの参照が一致しません'
else
  fail 'usage: check-main.sh [--github-main SHA]'
fi
base=$(git rev-parse --verify "$ref^{commit}")
head=$(git rev-parse --verify HEAD)
counts=$(git rev-list --left-right --count "$head...$base")
read -r ahead behind <<< "$counts"
git status --short --branch
printf 'project=%s\nHEAD=%s\norigin/main=%s\nahead=%s behind=%s\n' "$PWD" "$head" "$base" "$ahead" "$behind"
[[ "$behind" == 0 ]] || fail 'main より古い作業コピーです。変更を保護し、最新の版で再確認してください'
