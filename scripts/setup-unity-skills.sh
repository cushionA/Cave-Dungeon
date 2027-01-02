#!/usr/bin/env bash
# Unity owns the Codex copies. The project workflows live with their Claude references.
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/unity-session.sh
official=(unity-cli unity-pipeline unity-package-management create-ui fix-3d-physics-collisions
          generate-editor-search-query light-scene urp-postprocessing project-auditor-fixes)
project=(cave-session-start run-tests validate-scene playtest build-game import-assets bind-assets manage-flags create-event
         game-design stress-testing-game-concepts level-design procedural-gen evaluate-gameplay action-feel
         create-combat-action create-character create-equipment create-tactics game-economy create-vfx
         edit-master-data create-feature consume-future-tasks writing-skills
         adversarial-review security-review-local handoff generate-assets)
names=$(IFS=,; echo "${official[*]}")
case "${1:-}" in
    --check) check_only=1 ;;
    "") check_only=0 ;;
    *) echo "Usage: bash scripts/setup-unity-skills.sh [--check]" >&2; exit 2 ;;
esac

# Git Bash may otherwise copy a directory when ln -s lacks privileges.
case "$OSTYPE" in
    msys*) export MSYS="${MSYS:-} winsymlinks:nativestrict" ;;
esac
for py in python3 python; do
    if "$py" -c 'import sys; sys.exit(sys.version_info < (3, 8))' >/dev/null 2>&1; then break; fi
    py=
done
[[ -n "$py" ]] || { echo "Python 3.8+ required" >&2; exit 1; }

# Never redirect CLI writes through an existing link or overwrite a private skill.
for folder in .agents .agents/skills .claude .claude/skills; do
    if [[ -L "$folder" ]]; then echo "Expected a real directory: $folder" >&2; exit 1; fi
done
verify_link() {
    local target=$1 link=$2
    if [[ -L "$target" ]]; then echo "Unexpected linked source: $target" >&2; exit 1; fi
    if [[ -L "$link" ]]; then
        [[ "$(readlink "$link")" == "../../$target" ]] || { echo "Unexpected link: $link" >&2; exit 1; }
    elif [[ -e "$link" ]]; then
        echo "Keeping existing file or directory at $link." >&2
        if [[ -f "$link" ]] && printf '%s' "../../$target" | cmp -s - "$link"; then
            echo "Git link checked out as text. Enable Windows Developer Mode and clone with -c core.symlinks=true. See .claude/skills/README.md." >&2
        fi
        exit 1
    fi
}
for skill in "${official[@]}"; do verify_link ".agents/skills/$skill" ".claude/skills/$skill"; done
for skill in "${project[@]}"; do verify_link ".claude/skills/$skill" ".agents/skills/$skill"; done

if (( ! check_only )); then
    unity skill install codex --local --skill "$names" --non-interactive --format json
fi
link_skill() {
    local target=$1 link=$2
    [[ -s "$target/SKILL.md" ]] || { echo "Missing $target/SKILL.md" >&2; exit 1; }
    if (( ! check_only )) && [[ ! -L "$link" ]]; then
        ln -s "../../$target" "$link"
    fi
    [[ -L "$link" && "$link/SKILL.md" -ef "$target/SKILL.md" ]] || { echo "Invalid link: $link" >&2; exit 1; }
}
for skill in "${official[@]}"; do link_skill ".agents/skills/$skill" ".claude/skills/$skill"; done
for skill in "${project[@]}"; do link_skill ".claude/skills/$skill" ".agents/skills/$skill"; done
unity skill install --list --local --format json | "$py" -c '
import json,sys
rows={r["key"]:r for r in json.load(sys.stdin)["data"]["items"]}
for client in ("codex","claude-code"):
    # Only Codex owns the install record. Claude Code reads it through verified links.
    valid={"installed"} if client=="codex" else {"installed","untracked"}
    found={s["skill"] for s in rows[client]["skills"] if s["status"] in valid}
    missing=set(sys.argv[1].split(","))-found
    if missing:
        raise SystemExit(f"{client} requires review: {sorted(missing)}")
    print(client, "verified", len(sys.argv[1].split(",")), "official Unity skills" if client=="codex" else "linked Unity skills")
' "$names"
echo "Shared project workflows verified: ${project[*]}"
