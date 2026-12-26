#!/usr/bin/env bash
set -euo pipefail
cd /workspace/Cave-Dungeon
case "$(git remote get-url origin)" in
  https://github.com/cushionA/Cave-Dungeon.git|git@github.com:cushionA/Cave-Dungeon.git) ;;
  *) echo "Cave-Dungeon: unexpected origin" >&2; exit 1 ;;
esac
state=$(git rev-parse --git-path cave-sync)
mkdir -p "$state"
exec 9>"$state/lock"
flock -w 3700 9 || exit 1
session="unity-v1:$(cat /proc/sys/kernel/random/boot_id):${CODEX_SESSION_ID:-${CODEX_THREAD_ID:-shell}}"
if [[ -f "$state/session" && $(cat "$state/session") == "$session" ]]; then exit 0; fi
GIT_TERMINAL_PROMPT=0 timeout 60 git fetch --quiet --no-tags origin refs/heads/main:refs/remotes/origin/main
branch=$(git branch --show-current)
changes=$(git status --porcelain --untracked-files=normal)
if [[ "$branch" != work && "$branch" != main ]] || [[ -n "$changes" ]] || ! git merge-base --is-ancestor HEAD origin/main; then
  echo "Cave-Dungeon: fetched origin/main, preserved current checkout" >&2
else
  git merge --quiet --ff-only --no-overwrite-ignore origin/main
fi
# Read only version metadata from the fetched commit, even on a dirty branch.
metadata=$(git show refs/remotes/origin/main:ProjectSettings/ProjectVersion.txt | python3 -c '
import re, sys
text = sys.stdin.read()
versions = re.findall(r"^m_EditorVersion:[ \t]*([0-9]+\.[0-9]+\.[0-9]+[abfp][0-9]+)[ \t]*$", text, re.M)
revisions = re.findall(r"^m_EditorVersionWithRevision:[ \t]*(\S+) \(([0-9a-fA-F]{12,40})\)[ \t]*$", text, re.M)
if len(versions) != 1 or len(revisions) != 1 or versions[0] != revisions[0][0]:
    sys.exit("Invalid or inconsistent origin/main ProjectVersion.txt")
print(*revisions[0])
')
read -r version revision <<< "$metadata"
root=/workspace/.cave-dungeon/unity
cli="$root/official-cli/bin/unity"
if [[ ! -x "$cli" ]]; then
  mkdir -p "$root"
  installer=$(mktemp "$root/install-cli.XXXXXX")
  trap 'rm -f "$installer"' EXIT
  curl -fsSL --proto '=https' --proto-redir '=https' https://unity.com/install.sh -o "$installer"
  UNITY_CLI_HOME="$root/official-cli" UNITY_CLI_SKIP_SETUP=1 bash "$installer" >&2
fi
args=("$version" --architecture x86_64 --format json)
if ! "$cli" editors path "${args[@]}" >/dev/null; then
  echo "Cave-Dungeon: installing Unity $version ($revision) from origin/main" >&2
  mkdir -p "$root/editors"
  "$cli" editors install-path --set "$root/editors" --format json >/dev/null
  "$cli" install "${args[@]}" --changeset "$revision" --yes --non-interactive --timeout 3600 >&2
fi
"$cli" editors verify "${args[@]}" >/dev/null || {
  echo "Unity $version verification failed" >&2
  exit 1
}
printf '%s\n' "$session" > "$state/session"
