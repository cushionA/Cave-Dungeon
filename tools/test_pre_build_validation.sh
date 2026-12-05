#!/usr/bin/env bash
# Exercise the production shell entry in an isolated Unity project.
set -euo pipefail

HOOK="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.claude/hooks" && pwd)/pre-build-validate.sh"
PROJECT="$(mktemp -d)"
trap 'rm -rf -- "$PROJECT"' EXIT
cd "$PROJECT"
git init -q
mkdir -p Assets/{Scenes,Prefabs} ProjectSettings
export UNITY_CLI_BACKEND=shell
cat > ProjectSettings/EditorBuildSettings.asset <<'SETTINGS'
EditorBuildSettings:
  m_Scenes:
  - enabled: 1
    path: Assets/Scenes/Production.unity
  - enabled: 0
    path: Assets/Scenes/Mock.unity
SETTINGS

yaml() { printf '%%YAML 1.1\n%s\n' "$2" > "$1"; }
mark() { printf 'fileFormatVersion: 2\nguid: %s\n' "$2" > "$1.meta"; }
expect_failure() { if bash "$HOOK" "$@"; then echo "Unexpected success: $*" >&2; exit 1; fi; }
production=Assets/Scenes/Production.unity
mock=Assets/Scenes/Mock.unity
nested=Assets/Prefabs/Nested.prefab
outer=Assets/Prefabs/Outer.prefab
guid_outer=1234567890abcdef1234567890abcdef
guid_nested=abcdef1234567890abcdef1234567890
yaml "$production" '  m_Name: Production'
yaml "$mock" "  m_Name: '[PLACEHOLDER] Mock'"
yaml "$outer" "  m_SourcePrefab: {fileID: 100100000, guid: $guid_nested, type: 3}"
yaml "$nested" "  m_Name: '[PLACEHOLDER] Target'"
mark "$outer" "$guid_outer"
mark "$nested" "$guid_nested"

bash "$HOOK" --release
expect_failure --release --scene "$mock"
expect_failure --release --scene "$production" --scene "$mock"
bash "$HOOK" --dev --scene "$mock"
expect_failure --release --scene Assets/Scenes/Missing.unity
expect_failure --typo
yaml "$production" "  m_SourcePrefab: {fileID: 100100000, guid: $guid_outer, type: 3}"
expect_failure --release
bash "$HOOK" --dev
yaml "$nested" '  m_Name: Target'
bash "$HOOK" --release
yaml "$outer" "      propertyPath: m_Name
      value: '[PLACEHOLDER] Prefab override'"
expect_failure --release
bootstrap=Assets/Scenes/ExpeditionBootstrap.unity
catalog=Assets/AddressableAssetsData
group="$catalog/Group.asset"
schema="$catalog/Schema.asset"
guid_group=0123456789abcdef0123456789abcdef
guid_schema=fedcba9876543210fedcba9876543210
mkdir -p "$catalog"
yaml "$bootstrap" '  m_Name: Bootstrap'
yaml "$catalog/AddressableAssetSettings.asset" "  m_GroupAssets:
  - {fileID: 11400000, guid: $guid_group, type: 2}
  m_BuildSettings:"
yaml "$group" "  m_SerializeEntries:
  - m_GUID: $guid_outer
  m_SchemaSet:
    m_Schemas:
    - {fileID: 11400000, guid: $guid_schema, type: 2}"
mark "$group" "$guid_group"
mark "$schema" "$guid_schema"
yaml "$schema" '  m_IncludeInBuild: 1'
expect_failure --release --scene "$bootstrap"
bash "$HOOK" --dev --scene "$bootstrap"
yaml "$schema" '  m_IncludeInBuild: 0'
bash "$HOOK" --release --scene "$bootstrap"
echo "Build scene placeholder checks passed."
