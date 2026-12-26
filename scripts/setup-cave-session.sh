#!/usr/bin/env bash
# Run this from the cloud setup script, before the first login shell.
set -euo pipefail
umask 077
cd /workspace/Cave-Dungeon
source_dir=.claude/skills/cave-session-start
skill=/workspace/.agents/skills/cave-session-start
install -d "$skill/scripts" "$HOME/.local/bin"
install -m 600 "$source_dir/SKILL.md" "$skill/SKILL.md"
install -m 700 "$source_dir/scripts/check-main.sh" "$skill/scripts/check-main.sh"
install -m 700 scripts/cave-sync-main.sh "$HOME/.local/bin/cave-sync-main"

# Keep the first instruction outside Git so an old checkout cannot hide it.
if ! grep -Fq "$skill/SKILL.md" /workspace/AGENTS.md 2>/dev/null; then
    cat >> /workspace/AGENTS.md <<'WORKSPACE'

## Cave-Dungeon のクラウドセッション

/workspace/Cave-Dungeon では、最初に [cave-session-start](/workspace/.agents/skills/cave-session-start/SKILL.md) に従い、Unity の認証と GitHub の対象版を照合する。照合後にプロジェクトの AGENTS.md を読み直す。
WORKSPACE
fi

profile="$HOME/.profile"
for file in "$HOME/.bash_profile" "$HOME/.bash_login"; do
  if test -f "$file"; then profile="$file"; break; fi
done
if ! grep -qF '# Cave-Dungeon startup sync' "$profile" 2>/dev/null; then
cat >> "$profile" <<'PROFILE'

# Cave-Dungeon startup sync
if [ -d /workspace/Cave-Dungeon/.git ] && [ -x "$HOME/.local/bin/cave-sync-main" ]; then
  "$HOME/.local/bin/cave-sync-main" || echo 'Cave-Dungeon: main or Unity sync failed, check git status and retry.' >&2
fi
PROFILE
fi

"$HOME/.local/bin/cave-sync-main"
