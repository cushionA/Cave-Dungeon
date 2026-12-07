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
expect_validation_error() {
    local message="$1" output status=0
    shift
    output=$(bash "$HOOK" "$@" 2>&1) || status=$?
    if [[ "$status" != 2 || "$output" != *"$message"* ]]; then
        printf 'Expected validation error: %s\nOutput: %s\n' "$message" "$output" >&2
        exit 1
    fi
}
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
travel=Assets/Scenes/Travel.unity
title=Assets/Scenes/Title.unity
qa=Assets/Scenes/QA.unity
catalog=Assets/AddressableAssetsData
group="$catalog/Group.asset"
schema="$catalog/Schema.asset"
scene_group="$catalog/Expedition_Scenes.asset"
scene_schema="$catalog/SceneSchema.asset"
qa_group="$catalog/QA_Scenes.asset"
guid_group=0123456789abcdef0123456789abcdef
guid_schema=fedcba9876543210fedcba9876543210
guid_scene_group=1123456789abcdef0123456789abcdef
guid_scene_schema=2123456789abcdef0123456789abcdef
guid_qa_group=3123456789abcdef0123456789abcdef
guid_travel=4123456789abcdef0123456789abcdef
guid_title=5123456789abcdef0123456789abcdef
guid_qa=6123456789abcdef0123456789abcdef
source=Assets/MyAsset/Runtime/Streaming/ExpeditionSceneLoading.cs
mkdir -p "$catalog" "$(dirname -- "$source")"
yaml "$bootstrap" '  m_Name: Bootstrap'
yaml "$travel" '  m_Name: Travel'
yaml "$title" '  m_Name: Title'
yaml "$qa" '  m_Name: QA'
mark "$travel" "$guid_travel"
mark "$title" "$guid_title"
mark "$qa" "$guid_qa"
cat > "$source" <<CS
internal const string TitlePath = "$title";
private static readonly string[] s_CatalogPaths = { "$travel", TitlePath, };
CS
yaml "$catalog/AddressableAssetSettings.asset" "  m_GroupAssets:
  - {fileID: 11400000, guid: $guid_group, type: 2}
  - {fileID: 11400000, guid: $guid_scene_group, type: 2}
  - {fileID: 11400000, guid: $guid_qa_group, type: 2}
  m_BuildSettings:"
yaml "$group" "  m_SerializeEntries:
  - m_GUID: $guid_outer
  m_SchemaSet:
    m_Schemas:
    - {fileID: 11400000, guid: $guid_schema, type: 2}"
mark "$group" "$guid_group"
mark "$schema" "$guid_schema"
mark "$scene_group" "$guid_scene_group"
mark "$scene_schema" "$guid_scene_schema"
mark "$qa_group" "$guid_qa_group"
scene_entries="  m_SerializeEntries:
  - m_GUID: $guid_travel
    m_Address: $travel
  - m_GUID: $guid_title
    m_Address: $title"
schema_ref="  m_SchemaSet:
    m_Schemas:
    - {fileID: 11400000, guid: $guid_scene_schema, type: 2}"
yaml "$scene_group" "$scene_entries
$schema_ref"
yaml "$qa_group" "  m_SerializeEntries:
  - m_GUID: $guid_qa
    m_Address: $qa
$schema_ref"
yaml "$scene_schema" '  m_IncludeInBuild: 1'
yaml "$schema" '  m_IncludeInBuild: 1'
expect_failure --release --scene "$bootstrap"
bash "$HOOK" --dev --scene "$bootstrap"
yaml "$schema" '  m_IncludeInBuild: 0'
bash "$HOOK" --release --scene "$bootstrap"
yaml "$scene_schema" '  m_IncludeInBuild: 0'
expect_validation_error "exactly one included catalog address" --dev --scene "$bootstrap"
yaml "$scene_schema" '  m_IncludeInBuild: 1
  m_IncludeAddressInCatalog: 0'
expect_validation_error "exactly one included catalog address" --dev --scene "$bootstrap"
yaml "$scene_schema" '  m_IncludeInBuild: 1'
yaml "$scene_group" "${scene_entries/$guid_title/$guid_qa}
$schema_ref"
expect_validation_error "resolves to $qa" --dev --scene "$bootstrap"
yaml "$scene_group" "$scene_entries
  - m_GUID: $guid_qa
    m_Address: $qa
$schema_ref"
expect_validation_error "is missing from s_CatalogPaths" --dev --scene "$bootstrap"
yaml "$scene_group" "$scene_entries
  - m_GUID: $guid_title
    m_Address: $title
$schema_ref"
expect_validation_error "found 2" --dev --scene "$bootstrap"
bash "$HOOK" --release --scene "$travel"

# #318: placeholder files are marked by the PLACEHOLDER_ prefix, not "[PLACEHOLDER]".
expect_placeholder() {
    local asset="$1" output status=0
    shift
    output=$(bash "$HOOK" "$@" 2>&1) || status=$?
    if [[ "$status" != 1 || "$output" != *"[PLACEHOLDER] $asset"* ]]; then
        printf 'Expected placeholder: %s\nOutput: %s\n' "$asset" "$output" >&2
        exit 1
    fi
}
music_scene=Assets/Scenes/Music.unity
audio=Assets/Audio/PLACEHOLDER_Theme.ogg
renamed_audio=Assets/Audio/Theme.ogg
info=Assets/Data/Info.asset
guid_audio=7123456789abcdef0123456789abcdef
guid_info=8123456789abcdef0123456789abcdef
mkdir -p Assets/Audio Assets/Data
# Audio is not YAML, so only the file name can mark it.
printf 'OggS\0placeholder' > "$audio"
mark "$audio" "$guid_audio"
yaml "$music_scene" "  m_Name: Music
  m_audioClip: {fileID: 8300000, guid: $guid_audio, type: 3}"
expect_placeholder "$audio" --release --scene "$music_scene"
bash "$HOOK" --dev --scene "$music_scene"
mv "$audio" "$renamed_audio"
mv "$audio.meta" "$renamed_audio.meta"
bash "$HOOK" --release --scene "$music_scene"

mark "$info" "$guid_info"
yaml "$music_scene" "  m_Name: Music
  m_Info: {fileID: 11400000, guid: $guid_info, type: 2}"
yaml "$info" '  m_Name: PLACEHOLDER_Info'
expect_placeholder "$info" --release --scene "$music_scene"
yaml "$info" '  m_Name: Info'
bash "$HOOK" --release --scene "$music_scene"
yaml "$music_scene" "      propertyPath: m_Name
      value: PLACEHOLDER_Override"
expect_placeholder "$music_scene" --release --scene "$music_scene"
echo "Build scene placeholder and expedition catalog checks passed."
